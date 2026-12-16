using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace paradrop.Services;

public static class NetworkInfo
{
    /// <summary>获取本机在局域网中的首选 IPv4 地址。</summary>
    public static string GetPrimaryIpv4()
    {
        // 通过 UDP "连接" 一个外部地址来确定默认出口网卡（不会真的发送数据）。
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint endPoint)
                return endPoint.Address.ToString();
        }
        catch
        {
            // 无默认路由时继续枚举网卡。
        }

        var candidates = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;
                    var ip = address.Address.ToString();
                    if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                        continue;
                    candidates.Add(ip);
                }
            }
        }
        catch
        {
            // 枚举失败时返回回环地址。
        }

        return candidates.FirstOrDefault(IsPrivateAddress)
               ?? candidates.FirstOrDefault()
               ?? "127.0.0.1";
    }

    private static bool IsPrivateAddress(string ip)
        => ip.StartsWith("192.168.", StringComparison.Ordinal)
           || ip.StartsWith("10.", StringComparison.Ordinal)
           || ip.StartsWith("172.", StringComparison.Ordinal);

    // ---- 网卡枚举与网段判断（选择"通信所在的局域网"用）----

    private static readonly object AdapterGate = new();
    private static List<NetworkAdapter>? _adapters;
    private static DateTime _adaptersAt;

    /// <summary>枚举本机可用于局域网通信的 IPv4 网卡（10 秒缓存，可强制刷新）。</summary>
    public static IReadOnlyList<NetworkAdapter> GetAdapters(bool forceRefresh = false)
    {
        lock (AdapterGate)
        {
            if (!forceRefresh && _adapters is not null && DateTime.UtcNow - _adaptersAt < TimeSpan.FromSeconds(10))
                return _adapters;

            var list = new List<NetworkAdapter>();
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

                        var ip = unicast.Address.ToString();
                        if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                            continue;

                        list.Add(new NetworkAdapter(nic.Id, nic.Name, ip, unicast.IPv4Mask.ToString()));
                    }
                }
            }
            catch
            {
                // 枚举失败时返回空列表。
            }

            _adapters = list;
            _adaptersAt = DateTime.UtcNow;
            return list;
        }
    }

    /// <summary>按本机 IPv4 找网卡；找不到返回 null（例如网卡被禁用或换了网络）。</summary>
    public static NetworkAdapter? FindAdapter(string? localIp)
    {
        if (string.IsNullOrWhiteSpace(localIp))
            return null;

        return GetAdapters().FirstOrDefault(a => string.Equals(a.Ipv4, localIp, StringComparison.Ordinal));
    }

    /// <summary>
    /// 取默认出口网卡（即"自动"模式下使用的局域网）：
    /// 先按默认路由的源地址匹配，匹配不上则取第一块私有地址网卡，再无则取第一块。
    /// </summary>
    public static NetworkAdapter? GetPrimaryAdapter()
    {
        var adapters = GetAdapters();
        if (adapters.Count == 0)
            return null;

        var primaryIp = GetPrimaryIpv4();
        return adapters.FirstOrDefault(a => string.Equals(a.Ipv4, primaryIp, StringComparison.Ordinal))
               ?? adapters.FirstOrDefault(a => IsPrivateAddress(a.Ipv4))
               ?? adapters[0];
    }

    /// <summary>计算某网段的定向广播地址（如 192.168.1.5/24 -> 192.168.1.255）。</summary>
    public static IPAddress? GetDirectedBroadcast(string ipv4, string mask)
    {
        if (!IPAddress.TryParse(ipv4, out var address) || !IPAddress.TryParse(mask, out var maskAddress))
            return null;

        var ipBytes = address.GetAddressBytes();
        var maskBytes = maskAddress.GetAddressBytes();
        if (ipBytes.Length != 4 || maskBytes.Length != 4)
            return null;

        var broadcast = new byte[4];
        for (var i = 0; i < 4; i++)
            broadcast[i] = (byte)(ipBytes[i] | ~maskBytes[i]);

        return new IPAddress(broadcast);
    }

    /// <summary>判断两个 IPv4 是否在同一网段（前者为网卡地址，后两者为 地址/掩码）。</summary>
    internal static bool IsInSameSubnet(string adapterIp, string adapterMask, string candidateIp)
    {
        if (!IPAddress.TryParse(adapterIp, out var a) ||
            !IPAddress.TryParse(adapterMask, out var m) ||
            !IPAddress.TryParse(candidateIp, out var c))
            return false;

        var ab = a.GetAddressBytes();
        var mb = m.GetAddressBytes();
        var cb = c.GetAddressBytes();
        if (ab.Length != 4 || mb.Length != 4 || cb.Length != 4)
            return false;

        for (var i = 0; i < 4; i++)
        {
            if ((ab[i] & mb[i]) != (cb[i] & mb[i]))
                return false;
        }

        return true;
    }

    /// <summary>把 地址 + 掩码 转成 "192.168.1.0/24" 形式的网段文本（供界面展示）。</summary>
    public static string ToSubnetText(string ipv4, string mask)
    {
        if (!IPAddress.TryParse(ipv4, out var address) || !IPAddress.TryParse(mask, out var maskAddress))
            return $"{ipv4}/{mask}";

        var ipBytes = address.GetAddressBytes();
        var maskBytes = maskAddress.GetAddressBytes();
        if (ipBytes.Length != 4 || maskBytes.Length != 4)
            return $"{ipv4}/{mask}";

        var prefix = 0;
        foreach (var b in maskBytes)
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                if ((b & (1 << bit)) != 0)
                    prefix++;
            }
        }

        var network = new byte[4];
        for (var i = 0; i < 4; i++)
            network[i] = (byte)(ipBytes[i] & maskBytes[i]);

        return $"{new IPAddress(network)}/{prefix}";
    }
}

/// <summary>一块可用的 IPv4 网卡。</summary>
public sealed record NetworkAdapter(string Id, string Name, string Ipv4, string Mask)
{
    /// <summary>该网卡是否包含某个对端地址（即对方与我们在同一个局域网）。</summary>
    public bool Contains(string candidateIp) => NetworkInfo.IsInSameSubnet(Ipv4, Mask, candidateIp);

    /// <summary>网段文本，如 192.168.1.0/24。</summary>
    public string SubnetText => NetworkInfo.ToSubnetText(Ipv4, Mask);

    /// <summary>界面显示名，如 "以太网 (192.168.1.5)"。</summary>
    public string DisplayName => $"{Name} ({Ipv4})";
}
