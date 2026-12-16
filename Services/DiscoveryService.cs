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
/// 支持多候选端口（48565 等被系统保留时依次退让）与指定网卡（只在一个局域网内发现与通信）。
/// </summary>
public sealed class DiscoveryService : IDisposable
{
    /// <summary>同一设备的某个来源地址多久没出现就视为失效。</summary>
    private static readonly TimeSpan AddressTtl = TimeSpan.FromSeconds(15);

    private readonly object _gate = new();
    private readonly Dictionary<string, Peer> _peers = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _cts = new();
    private readonly int[] _discoveryPorts;
    private readonly string? _pinnedIp;

    private Socket? _socket;        // 接收 socket（绑定 0.0.0.0，收所有网卡）
    private Socket? _sendSocket;    // 指定网卡时的发送 socket（绑定该网卡 IP，保证从这块网卡出去）
    private NetworkAdapter? _pinnedAdapter;
    private volatile string _deviceName;
    private int _listenPort;
    private int _interfaceLostRaised;
    private int _disposed;

    /// <param name="discoveryPort">指定单个发现端口（自检用）；传 null 用候选列表。</param>
    /// <param name="interfaceIp">指定通信所在的局域网（本机某块网卡的 IPv4）；null 表示自动（全部网卡都发、不做网段过滤）。</param>
    public DiscoveryService(
        int transferPort,
        string deviceName,
        string id,
        int? discoveryPort = null,
        string? interfaceIp = null)
    {
        TransferPort = transferPort;
        _deviceName = deviceName;
        Id = id;
        _pinnedIp = string.IsNullOrWhiteSpace(interfaceIp) ? null : interfaceIp.Trim();
        _discoveryPorts = discoveryPort is > 0
            ? new[] { discoveryPort.Value }
            : Protocol.DiscoveryPorts;
    }

    public string Id { get; }

    public int TransferPort { get; }

    /// <summary>实际绑定成功的接收端口；0 表示候选端口全不可用（只能发信标）。</summary>
    public int ListeningPort => _listenPort;

    /// <summary>是否能收到其它设备的信标。</summary>
    public bool IsReceiving => _listenPort > 0;

    /// <summary>当前绑定的局域网（网卡 IPv4）；自动模式为 null。</summary>
    public string? PinnedInterfaceIp => _pinnedAdapter?.Ipv4;

    public string DeviceName
    {
        get => _deviceName;
        set => _deviceName = value;
    }

    /// <summary>发现新设备或设备信息变化时触发（在后台线程）。</summary>
    public event Action<Peer>? PeerUpdated;

    /// <summary>设备离线时触发（在后台线程）。</summary>
    public event Action<Peer>? PeerLost;

    /// <summary>指定网卡模式下网卡消失（被禁用 / 换了网络）时触发一次（后台线程）。</summary>
    public event Action? InterfaceLost;

    public void Start()
    {
        if (_socket is not null)
            return;

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            EnableBroadcast = true,
        };
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

        // 按候选顺序尝试绑定：首选 48565，被系统保留（Hyper-V / WSL / Docker）或占用时依次退让
        _listenPort = 0;
        foreach (var port in _discoveryPorts)
        {
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Any, port));
                _listenPort = port;
                break;
            }
            catch (SocketException)
            {
                // 该端口不可用，试下一个候选
            }
        }

        if (_listenPort == 0)
        {
            // 全部不可用：退化为系统分配端口，仍能广播信标（只是收不到别人的信标）
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Any, 0));
            }
            catch (SocketException)
            {
                socket.Dispose();
                throw;
            }
        }

        _socket = socket;

        // 指定网卡：单独开一个绑定到该网卡 IP 的发送 socket，明确定义出口网卡
        if (_pinnedIp is not null)
        {
            _pinnedAdapter = NetworkInfo.FindAdapter(_pinnedIp);
            if (_pinnedAdapter is not null && IPAddress.TryParse(_pinnedAdapter.Ipv4, out var localAddress))
            {
                var send = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
                {
                    EnableBroadcast = true,
                };
                try
                {
                    send.Bind(new IPEndPoint(localAddress, 0));
                    _sendSocket = send;
                }
                catch (SocketException)
                {
                    // 绑定失败时退回用接收 socket 发送
                    send.Dispose();
                }
            }
        }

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
                await SendBeaconAsync().ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task SendBeaconAsync()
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

        Socket? sender;
        List<IPEndPoint> targets;

        if (_pinnedIp is not null)
        {
            // 指定网卡：网卡消失时不发（避免把信标泄漏到别的网络），并通知上层切回自动
            var adapter = NetworkInfo.FindAdapter(_pinnedIp);
            if (adapter is null)
            {
                RaiseInterfaceLost();
                return;
            }

            _pinnedAdapter = adapter;
            sender = _sendSocket ?? _socket;
            targets = BuildPinnedTargets(adapter, _discoveryPorts);
        }
        else
        {
            sender = _socket;
            targets = BuildBroadcastTargets(_discoveryPorts);
        }

        if (sender is null)
            return;

        foreach (var target in targets)
        {
            try
            {
                await sender.SendToAsync(payload, SocketFlags.None, target).ConfigureAwait(false);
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

    private void RaiseInterfaceLost()
    {
        if (Interlocked.Exchange(ref _interfaceLostRaised, 1) == 0)
            InterfaceLost?.Invoke();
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

            // 指定网卡：只接受来自所选局域网（同一网段）的信标，其它网段的一律忽略
            if (_pinnedIp is not null)
            {
                var adapter = _pinnedAdapter ?? NetworkInfo.FindAdapter(_pinnedIp);
                if (adapter is null || !adapter.Contains(ipText))
                    continue;
            }

            var now = DateTime.UtcNow;
            Peer peer;
            bool changed;
            lock (_gate)
            {
                if (_peers.TryGetValue(beacon.Id, out var existing))
                {
                    existing.Addresses[ipText] = now;
                    PruneAddresses(existing.Addresses, now);

                    var preferred = ChoosePreferredAddress(existing, _pinnedAdapter, now);
                    changed = existing.Name != beacon.Name || existing.Ip != preferred || existing.Port != beacon.Port;
                    existing.Name = beacon.Name;
                    existing.Ip = preferred;
                    existing.Port = beacon.Port;
                    existing.LastSeenUtc = now;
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
                    peer.Addresses[ipText] = now;
                    _peers[peer.Id] = peer;
                    changed = true;
                }
            }

            if (changed)
                PeerUpdated?.Invoke(peer);
        }
    }

    /// <summary>
    /// 选择该设备的首选地址：连接成功过的地址优先；其次（指定网卡时）同一局域网内的地址；
    /// 自动模式下优先与本机网卡同网段的地址；已选中的地址只要还新鲜就保持不变，避免多网卡时来回跳。
    /// </summary>
    private static string ChoosePreferredAddress(Peer peer, NetworkAdapter? pinned, DateTime now)
    {
        var fresh = peer.Addresses
            .Where(p => now - p.Value <= AddressTtl)
            .Select(p => p.Key)
            .ToList();

        if (fresh.Count == 0)
            return peer.Ip;

        if (!string.IsNullOrEmpty(peer.LastGoodIp) && fresh.Contains(peer.LastGoodIp))
            return peer.LastGoodIp;

        if (pinned is not null)
        {
            var inLan = fresh.Where(pinned.Contains).ToList();
            if (inLan.Count > 0)
                return inLan.Contains(peer.Ip) ? peer.Ip : MostRecent(peer, inLan);
            return peer.Ip;
        }

        var local = fresh.Where(ip => NetworkInfo.GetAdapters().Any(a => a.Contains(ip))).ToList();
        if (local.Count > 0)
            return local.Contains(peer.Ip) ? peer.Ip : MostRecent(peer, local);

        return fresh.Contains(peer.Ip) ? peer.Ip : MostRecent(peer, fresh);
    }

    private static string MostRecent(Peer peer, List<string> candidates)
        => candidates.OrderByDescending(c => peer.Addresses[c]).First();

    private static void PruneAddresses(Dictionary<string, DateTime> addresses, DateTime now)
    {
        foreach (var key in addresses
                     .Where(p => now - p.Value > AddressTtl)
                     .Select(p => p.Key)
                     .ToList())
        {
            addresses.Remove(key);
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

    /// <summary>
    /// 自动模式：全网广播 + 各网卡的定向广播地址，每个地址 × 每个候选端口各一份，
    /// 这样即使两端绑定在不同的候选端口上也能互相收到信标。
    /// </summary>
    internal static List<IPEndPoint> BuildBroadcastTargets(IReadOnlyList<int> discoveryPorts)
    {
        var addresses = new List<IPAddress> { IPAddress.Broadcast };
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

                    var broadcast = NetworkInfo.GetDirectedBroadcast(
                        unicast.Address.ToString(), unicast.IPv4Mask.ToString());
                    if (broadcast is not null && addresses.All(a => !a.Equals(broadcast)))
                        addresses.Add(broadcast);
                }
            }
        }
        catch
        {
            // 枚举网卡失败时只保留全网广播地址。
        }

        return Expand(addresses, discoveryPorts);
    }

    /// <summary>
    /// 指定网卡时的广播目标：该网卡所在网段的定向广播 + 全网广播（255.255.255.255）。
    /// </summary>
    /// <remarks>
    /// 两者都要发：Windows 防火墙默认会丢弃<strong>入站的定向广播</strong>（x.x.x.255），
    /// 只发定向广播会造成「我们能发现对方、对方发现不了我们」的单向发现；
    /// 而 255.255.255.255 由绑定到该网卡 IP 的发送 socket 发出，出口仍限定在这块网卡上。
    /// </remarks>
    internal static List<IPEndPoint> BuildPinnedTargets(NetworkAdapter adapter, IReadOnlyList<int> discoveryPorts)
    {
        var broadcast = NetworkInfo.GetDirectedBroadcast(adapter.Ipv4, adapter.Mask);
        var addresses = new List<IPAddress>();
        if (broadcast is not null)
            addresses.Add(broadcast);
        addresses.Add(IPAddress.Broadcast);

        return Expand(addresses, discoveryPorts);
    }

    private static List<IPEndPoint> Expand(List<IPAddress> addresses, IReadOnlyList<int> ports)
    {
        var targets = new List<IPEndPoint>(addresses.Count * ports.Count);
        foreach (var address in addresses)
        {
            foreach (var port in ports)
                targets.Add(new IPEndPoint(address, port));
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

        try
        {
            _sendSocket?.Close();
        }
        catch
        {
            // 忽略关闭时的异常。
        }

        _socket?.Dispose();
        _sendSocket?.Dispose();
        _cts.Dispose();
    }
}
