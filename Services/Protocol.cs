namespace paradrop.Services;

/// <summary>传输协议的常量定义。</summary>
internal static class Protocol
{
    /// <summary>连接开头的魔数，用于快速识别非本程序的数据。</summary>
    public const string Magic = "PDP1";

    /// <summary>UDP 设备发现首选端口。</summary>
    public const int DiscoveryPort = 48565;

    /// <summary>
    /// UDP 设备发现的候选端口：首选 48565；若被系统整段保留（Hyper-V / WSL / Docker 的端口排除段），
    /// 依次退让到后面的端口。信标会发往全部候选端口，因此两端绑定在不同候选端口时也能互相发现。
    /// </summary>
    public static readonly int[] DiscoveryPorts = { 48565, 48575, 48585, 49565 };

    /// <summary>文件/文本接收端口的尝试范围。</summary>
    public const int FirstTransferPort = 48600;
    public const int LastTransferPort = 48699;

    /// <summary>单实例唤醒端口（仅绑定回环地址，用于唤起已运行的窗口）。</summary>
    public const int ActivationPort = 48566;

    /// <summary>JSON 头部最大字节数。</summary>
    public const int MaxHeaderBytes = 64 * 1024;

    /// <summary>单条文本消息大小上限。</summary>
    public const int MaxTextBytes = 16 * 1024 * 1024;

    /// <summary>文件夹传输中单条相对路径的最大字节数。</summary>
    public const int MaxFolderPathBytes = 4096;

    /// <summary>文件夹传输：条目头部的「路径长度」为 0 表示传输结束。</summary>
    public const int FolderStreamEnd = 0;

    /// <summary>文件夹传输：条目大小为 -1 表示这是一个（空）目录。</summary>
    public const long FolderEntryDirectory = -1;

    public const int CopyBufferSize = 96 * 1024;
}

/// <summary>一次传输的请求头，以一行 JSON 的形式在连接开头发送。</summary>
internal sealed class TransferHeader
{
    public string Type { get; set; } = "text";
    public string SenderId { get; set; } = "";
    public string Sender { get; set; } = "";
    public string? FileName { get; set; }
    public long Size { get; set; }
}

/// <summary>接收方的响应。</summary>
internal sealed class TransferResponse
{
    public bool Ok { get; set; }
    public string? SavedPath { get; set; }
    public string? Error { get; set; }
}
