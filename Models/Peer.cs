using System;
using System.Collections.Generic;
using System.Linq;

namespace paradrop.Models;

/// <summary>局域网中的一台对端设备。</summary>
public sealed class Peer
{
    public required string Id { get; init; }
    public required string Name { get; set; }

    /// <summary>首选地址（界面展示与默认连接目标）；多网卡时由 DiscoveryService 做稳定选择。</summary>
    public required string Ip { get; set; }

    public required int Port { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// 同一台机器可能同时从有线 + Wi-Fi 发信标，来源地址会不同；这里记录所有观察到的地址
    /// （值 = 最近一次收到信标的时间）。
    /// </summary>
    public Dictionary<string, DateTime> Addresses { get; } = new(StringComparer.Ordinal);

    /// <summary>最近一次连接成功的地址（优先使用它）。</summary>
    public string? LastGoodIp { get; set; }

    /// <summary>候选连接地址：首选在前，其余按最近出现时间倒序。</summary>
    public IReadOnlyList<string> CandidateAddresses()
    {
        var result = new List<string> { Ip };
        foreach (var other in Addresses
                     .Where(p => !string.Equals(p.Key, Ip, StringComparison.Ordinal))
                     .OrderByDescending(p => p.Value))
            result.Add(other.Key);
        return result;
    }
}

/// <summary>UDP 广播的发现信标。</summary>
internal sealed class BeaconMessage
{
    public string App { get; set; } = "paradrop";
    public int V { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Port { get; set; }
    public string? Os { get; set; }
}
