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
}
