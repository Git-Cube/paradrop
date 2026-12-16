using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;

namespace paradrop.Services;

/// <summary>
/// 极简本地化：语言字符串同时以资源字典（供 XAML DynamicResource 使用）
/// 和 <see cref="T"/> 方法（供代码使用）的形式提供，切换语言时界面即时刷新。
/// </summary>
public static class Loc
{
    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new(StringComparer.Ordinal)
    {
        ["zh"] = new(StringComparer.Ordinal)
        {
            ["Str.AppTitle"] = "Paradrop",
            ["Str.Tagline"] = "局域网内的文件与文本空投",
            ["Str.DeviceName"] = "设备名",
            ["Str.Settings"] = "设置",
            ["Str.OnlineDevicesFormat"] = "在线设备 ({0})",
            ["Str.History"] = "历史记录",
            ["Str.DeleteSelected"] = "删除选中",
            ["Str.SelectAll"] = "全选",
            ["Str.UnselectAll"] = "取消全选",
            ["Str.HistoryEmpty"] = "暂无历史记录",
            ["Str.FileDeleted"] = "文件已被删除",
            ["Str.CannotOpenLocation"] = "无法打开文件位置",
            ["Str.CannotOpenReceiveFolder"] = "无法打开接收目录",
            ["Str.CannotUseReceiveFolder"] = "无法使用该目录",
            ["Str.StartFailed"] = "启动失败",
            ["Str.DiscoveryFailed"] = "局域网发现不可用",
            ["Str.DiscoverySendOnly"] = "发现端口被系统保留，可能看不到其他设备",
            ["Str.Searching"] = "正在搜索局域网设备…",
            ["Str.Messages"] = "消息",
            ["Str.SelectDeviceHint"] = "请从左侧选择要聊天的设备",
            ["Str.ClearConversation"] = "清空会话",
            ["Str.ClearConfirmMessage"] = "确定要清空和 {0} 的会话吗？",
            ["Str.Clear"] = "清空",
            ["Str.EmptyChatNoSelection"] = "请从左侧选择一台在线设备，开始发送消息或文件",
            ["Str.EmptyChat"] = "暂无消息",
            ["Str.SendFile"] = "发送文件",
            ["Str.SendFolder"] = "发送文件夹",
            ["Str.SelectFilesTitle"] = "选择要发送的文件",
            ["Str.SelectFolderToSendTitle"] = "选择要发送的文件夹",
            ["Str.SelectFolderTitle"] = "选择接收目录",
            ["Str.DragHint"] = "支持把文件或文件夹拖到窗口发送",
            ["Str.InputPlaceholder"] = "输入消息，Enter 发送，Ctrl+Enter 换行…",
            ["Str.Send"] = "发送",
            ["Str.ShowInFolder"] = "打开所在目录",
            ["Str.Copy"] = "复制",
            ["Str.CloseChat"] = "关闭会话",
            ["Str.TypeText"] = "文本",
            ["Str.TypeFile"] = "文件",
            ["Str.TypeFolder"] = "文件夹",
            ["Str.ConfirmSendTitle"] = "确认发送",
            ["Str.ConfirmSendItems"] = "要发送 {0} 个项目给 {1} 吗？",
            ["Str.FolderSuffix"] = "（文件夹）",
            ["Str.Cancel"] = "取消",

            ["Str.SettingsTitle"] = "设置",
            ["Str.ReceiveFolder"] = "接收目录",
            ["Str.Browse"] = "浏览",
            ["Str.Language"] = "语言",
            ["Str.Theme"] = "主题",
            ["Str.ThemeSystem"] = "跟随系统",
            ["Str.ThemeLight"] = "浅色",
            ["Str.ThemeDark"] = "深色",
            ["Str.Close"] = "关闭",
            ["Str.VersionFormat"] = "版本 {0}",
            ["Str.NetworkInterface"] = "网络接口",
            ["Str.NetworkAuto"] = "自动（当前网络）",
            ["Str.NetworkPinnedFormat"] = "仅与 {0} 内的设备互通",
            ["Str.NetworkInterfaceLost"] = "所选网络接口不可用，已切回自动",

            ["Str.FileWaiting"] = "等待发送…",
            ["Str.FileReceiving"] = "正在接收…",
            ["Str.FileSending"] = "正在发送…",
            ["Str.FileSent"] = "已发送",
            ["Str.FileReceived"] = "已接收",
            ["Str.FolderWaiting"] = "等待发送…",
            ["Str.FolderReceiving"] = "正在接收文件夹…",
            ["Str.FolderSending"] = "正在发送文件夹…",
            ["Str.FolderSent"] = "文件夹已发送",
            ["Str.FolderReceived"] = "文件夹已接收",
            ["Str.Failed"] = "失败：{0}",
            ["Str.PeerRefused"] = "对端拒绝接收。",

            ["Str.ErrFileNotFound"] = "文件不存在",
            ["Str.ErrConnectTimeout"] = "连接 {0}:{1} 超时",
            ["Str.ErrTextTooLong"] = "文本过长（上限 16 MB）",
            ["Str.ErrHeaderTooLong"] = "请求头过长",
            ["Str.ErrIncompleteFile"] = "文件未接收完整（{0}/{1} 字节）",
            ["Str.ErrInvalidHeader"] = "请求头不是合法的 JSON",
            ["Str.ErrInvalidRequest"] = "无效的请求",
            ["Str.ErrConnectionLost"] = "连接中断，文本未接收完整",
            ["Str.ErrNoPort"] = "无法监听接收端口（{0}-{1} 均被占用）",
            ["Str.ErrFolderNotFound"] = "文件夹不存在",
            ["Str.ErrInvalidFolder"] = "文件夹内容不合法（包含非法路径）",
            ["Str.UnknownDevice"] = "未知设备",
            ["Str.UnnamedFile"] = "未命名文件",
            ["Str.UnnamedFolder"] = "未命名文件夹",
        },
        ["en"] = new(StringComparer.Ordinal)
        {
            ["Str.AppTitle"] = "Paradrop",
            ["Str.Tagline"] = "Drop files and text across your LAN",
            ["Str.DeviceName"] = "Device name",
            ["Str.Settings"] = "Settings",
            ["Str.OnlineDevicesFormat"] = "Online devices ({0})",
            ["Str.History"] = "History",
            ["Str.DeleteSelected"] = "Delete selected",
            ["Str.SelectAll"] = "Select all",
            ["Str.UnselectAll"] = "Unselect all",
            ["Str.HistoryEmpty"] = "No history yet",
            ["Str.FileDeleted"] = "The file has been deleted",
            ["Str.CannotOpenLocation"] = "Cannot open the file location",
            ["Str.CannotOpenReceiveFolder"] = "Cannot open the receive folder",
            ["Str.CannotUseReceiveFolder"] = "Cannot use this folder",
            ["Str.StartFailed"] = "Failed to start",
            ["Str.DiscoveryFailed"] = "LAN discovery unavailable",
            ["Str.DiscoverySendOnly"] = "Discovery ports are reserved by the system; other devices may not show up",
            ["Str.Searching"] = "Searching for devices on the LAN…",
            ["Str.Messages"] = "Messages",
            ["Str.SelectDeviceHint"] = "Select a device on the left to start chatting",
            ["Str.ClearConversation"] = "Clear chat",
            ["Str.ClearConfirmMessage"] = "Clear the chat with {0}?",
            ["Str.Clear"] = "Clear",
            ["Str.EmptyChatNoSelection"] = "Select an online device on the left to start sending messages or files",
            ["Str.EmptyChat"] = "No messages yet",
            ["Str.SendFile"] = "Send file…",
            ["Str.SendFolder"] = "Send folder…",
            ["Str.SelectFilesTitle"] = "Select files to send",
            ["Str.SelectFolderToSendTitle"] = "Select a folder to send",
            ["Str.SelectFolderTitle"] = "Choose receive folder",
            ["Str.DragHint"] = "You can also drag files or folders into this window",
            ["Str.InputPlaceholder"] = "Type a message — Enter to send, Ctrl+Enter for a new line…",
            ["Str.Send"] = "Send",
            ["Str.ShowInFolder"] = "Show in folder",
            ["Str.Copy"] = "Copy",
            ["Str.CloseChat"] = "Close chat",
            ["Str.TypeText"] = "Text",
            ["Str.TypeFile"] = "File",
            ["Str.TypeFolder"] = "Folder",
            ["Str.ConfirmSendTitle"] = "Confirm send",
            ["Str.ConfirmSendItems"] = "Send {0} item(s) to {1}?",
            ["Str.FolderSuffix"] = " (folder)",
            ["Str.Cancel"] = "Cancel",

            ["Str.SettingsTitle"] = "Settings",
            ["Str.ReceiveFolder"] = "Receive folder",
            ["Str.Browse"] = "Browse",
            ["Str.Language"] = "Language",
            ["Str.Theme"] = "Theme",
            ["Str.ThemeSystem"] = "System",
            ["Str.ThemeLight"] = "Light",
            ["Str.ThemeDark"] = "Dark",
            ["Str.Close"] = "Close",
            ["Str.VersionFormat"] = "Version {0}",
            ["Str.NetworkInterface"] = "Network adapter",
            ["Str.NetworkAuto"] = "Automatic (current network)",
            ["Str.NetworkPinnedFormat"] = "Only devices in {0} are reachable",
            ["Str.NetworkInterfaceLost"] = "Selected adapter is unavailable; switched to automatic",

            ["Str.FileWaiting"] = "Waiting…",
            ["Str.FileReceiving"] = "Receiving…",
            ["Str.FileSending"] = "Sending…",
            ["Str.FileSent"] = "Sent",
            ["Str.FileReceived"] = "Received",
            ["Str.FolderWaiting"] = "Waiting…",
            ["Str.FolderReceiving"] = "Receiving folder…",
            ["Str.FolderSending"] = "Sending folder…",
            ["Str.FolderSent"] = "Folder sent",
            ["Str.FolderReceived"] = "Folder received",
            ["Str.Failed"] = "Failed: {0}",
            ["Str.PeerRefused"] = "The peer refused the transfer",

            ["Str.ErrFileNotFound"] = "File not found",
            ["Str.ErrConnectTimeout"] = "Timed out connecting to {0}:{1}",
            ["Str.ErrTextTooLong"] = "Text message is too large (16 MB max)",
            ["Str.ErrHeaderTooLong"] = "The request header is too long",
            ["Str.ErrIncompleteFile"] = "File transfer incomplete ({0}/{1} bytes)",
            ["Str.ErrInvalidHeader"] = "The request header is not valid JSON",
            ["Str.ErrInvalidRequest"] = "Invalid request",
            ["Str.ErrConnectionLost"] = "Connection lost before the text was fully received",
            ["Str.ErrNoPort"] = "Cannot listen on a receive port ({0}-{1} are all in use)",
            ["Str.ErrFolderNotFound"] = "The folder does not exist",
            ["Str.ErrInvalidFolder"] = "The folder contains an invalid path",
            ["Str.UnknownDevice"] = "Unknown device",
            ["Str.UnnamedFile"] = "unnamed-file",
            ["Str.UnnamedFolder"] = "unnamed-folder",
        },
    };

    public static string Language { get; private set; } = "zh";

    public static bool IsEnglish => Language == "en";

    /// <summary>语言切换后触发（用于刷新代码中计算的文本）。</summary>
    public static event Action? LanguageChanged;

    public static string T(string key)
        => Translations[Language].TryGetValue(key, out var value) ? value : key;

    public static string F(string key, params object?[] args)
        => string.Format(T(key), args);

    public static string Normalize(string? language)
        => string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";

    /// <summary>应用语言并生成本地化资源字典（供 XAML 的 DynamicResource 使用）。</summary>
    public static void Initialize(string? language)
    {
        Language = Normalize(language);
        ApplyResources();
    }

    public static void SetLanguage(string? language)
    {
        var normalized = Normalize(language);
        if (normalized == Language)
            return;

        Language = normalized;
        ApplyResources();
        LanguageChanged?.Invoke();
    }

    private static void ApplyResources()
    {
        if (Application.Current is null)
            return;

        var dictionary = new ResourceDictionary();
        foreach (var pair in Translations[Language])
            dictionary[pair.Key] = pair.Value;

        var merged = Application.Current.Resources.MergedDictionaries;
        merged.Clear();
        merged.Add(dictionary);
    }
}
