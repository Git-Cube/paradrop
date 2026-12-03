using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using paradrop.Models;

namespace paradrop.Services;

/// <summary>
/// 通过 UDP 广播在局域网内发现其它 Paradrop 实例。
/// 每 2 秒广播一次信标，5 秒未收到信标的设备会被移除。
/// </summary>
public sealed class DiscoveryService : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Peer> _peers = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cts = new();
    private Socket? _socket;
    private volatile string _deviceName;
    private readonly int _discoveryPort;
    private int _disposed;

    public DiscoveryService(int transferPort, string deviceName, string id, int discoveryPort = Protocol.DiscoveryPort)
    {
        TransferPort = transferPort;
        _deviceName = deviceName;
        Id = id;
        _discoveryPort = discoveryPort;
    }

    public string Id { get; }

    public int TransferPort { get; }

    public string DeviceName
    {
        get => _deviceName;
        set => _deviceName = value;
    }

    /// <summary>发现新设备或设备信息变化时触发（在后台线程）。</summary>
    public event Action<Peer>? PeerUpdated;

    /// <summary>设备离线时触发（在后台线程）。</summary>
    public event Action<Peer>? PeerLost;

    public void Start()
    {
        if (_socket is not null)
            return;

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            EnableBroadcast = true,
        };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Bind(new IPEndPoint(IPAddress.Any, _discoveryPort));
        _socket = socket;

        var token = _cts.Token;
        _ = Task.Run(() => ReceiveLoopAsync(token), CancellationToken.None);
        _ = Task.Run(() => BeaconLoopAsync(token), CancellationToken.None);
        _ = Task.Run(() => ExpiryLoopAsync(token), CancellationToken.None);
    }

    private async Task BeaconLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            do
            {
                var name = string.IsNullOrWhiteSpace(DeviceName) ? "Paradrop" : DeviceName.Trim();
                var beacon = new BeaconMessage
                {
                    Id = Id,
                    Name = name,
                    Port = TransferPort,
                    Os = Environment.OSVersion.Platform.ToString(),
                };
                var payload = JsonSerializer.SerializeToUtf8Bytes(beacon, ProtocolJsonContext.Default.BeaconMessage);

                foreach (var target in BuildBroadcastTargets(_discoveryPort))
                {
                    try
                    {
                        await _socket!.SendToAsync(payload, SocketFlags.None, target).ConfigureAwait(false);
                    }
                    catch (SocketException)
                    {
                        // 某些网卡不允许定向广播，忽略即可。
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                }
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[8192];
        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);

        while (!ct.IsCancellationRequested)
        {
            SocketReceiveFromResult result;
            try
            {
                result = await _socket!.ReceiveFromAsync(buffer, SocketFlags.None, remote, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                continue;
            }

            if (result.ReceivedBytes == 0)
                continue;

            BeaconMessage? beacon;
            try
            {
                beacon = JsonSerializer.Deserialize(buffer.AsSpan(0, result.ReceivedBytes), ProtocolJsonContext.Default.BeaconMessage);
            }
            catch (JsonException)
            {
                continue;
            }

            if (beacon is null || beacon.App != "paradrop" || beacon.Id == Id)
                continue;
            if (string.IsNullOrWhiteSpace(beacon.Name) || beacon.Port is <= 0 or > 65535)
                continue;
            if (result.RemoteEndPoint is not IPEndPoint remoteEndPoint)
                continue;

            var ip = remoteEndPoint.Address;
            var ipText = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();

            Peer peer;
            bool changed;
            lock (_gate)
            {
                if (_peers.TryGetValue(beacon.Id, out var existing))
                {
                    changed = existing.Name != beacon.Name || existing.Ip != ipText || existing.Port != beacon.Port;
                    existing.Name = beacon.Name;
                    existing.Ip = ipText;
                    existing.Port = beacon.Port;
                    existing.LastSeenUtc = DateTime.UtcNow;
                    peer = existing;
                }
                else
                {
                    peer = new Peer
                    {
                        Id = beacon.Id,
                        Name = beacon.Name,
                        Ip = ipText,
                        Port = beacon.Port,
                    };
                    _peers[peer.Id] = peer;
                    changed = true;
                }
            }

            if (changed)
                PeerUpdated?.Invoke(peer);
        }
    }

    private async Task ExpiryLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                List<Peer> expired = new();
                lock (_gate)
                {
                    var cutoff = DateTime.UtcNow.AddSeconds(-5);
                    foreach (var id in _peers.Where(kv => kv.Value.LastSeenUtc < cutoff).Select(kv => kv.Key).ToList())
                    {
                        expired.Add(_peers[id]);
                        _peers.Remove(id);
                    }
                }

                foreach (var peer in expired)
                    PeerLost?.Invoke(peer);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static List<IPEndPoint> BuildBroadcastTargets(int discoveryPort)
    {
        var targets = new List<IPEndPoint> { new(IPAddress.Broadcast, discoveryPort) };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null)
                        continue;

                    var ip = unicast.Address.GetAddressBytes();
                    var mask = unicast.IPv4Mask.GetAddressBytes();
                    if (mask.Length != 4)
                        continue;

                    var broadcast = new byte[4];
                    for (var i = 0; i < 4; i++)
                        broadcast[i] = (byte)(ip[i] | ~mask[i]);

                    var endpoint = new IPEndPoint(new IPAddress(broadcast), discoveryPort);
                    if (targets.All(t => !t.Address.Equals(endpoint.Address)))
                        targets.Add(endpoint);
                }
            }
        }
        catch
        {
            // 枚举网卡失败时只保留全网广播地址。
        }

        return targets;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cts.Cancel();
        try
        {
            _socket?.Close();
        }
        catch
        {
            // 忽略关闭时的异常。
        }

        _socket?.Dispose();
        _cts.Dispose();
    }
}
