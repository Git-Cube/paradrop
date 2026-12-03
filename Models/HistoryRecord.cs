using System;
using System.Collections.Generic;

namespace paradrop.Models;

/// <summary>一条持久化的通信记录（文本或文件）。</summary>
public sealed class HistoryRecord
{
    public string Id { get; set; } = "";
    public string PeerId { get; set; } = "";
    public string PeerName { get; set; } = "";
    public bool IsOutgoing { get; set; }
    public bool IsText { get; set; }
    public string? Text { get; set; }
    public string? FileName { get; set; }
    public long Size { get; set; }
    /// <summary>文件路径（发送方为源文件，接收方为保存路径）。</summary>
    public string? Path { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>history.json 的根对象。</summary>
public sealed class HistoryFile
{
    public List<HistoryRecord> Records { get; set; } = new();
}
