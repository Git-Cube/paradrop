using System;

namespace paradrop.Models;

/// <summary>局域网中的一台对端设备。</summary>
public sealed class Peer
{
    public required string Id { get; init; }
    public required string Name { get; set; }
    public required string Ip { get; set; }
    public required int Port { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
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
