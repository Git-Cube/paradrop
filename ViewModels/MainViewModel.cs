using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using paradrop.Helpers;
using paradrop.Models;
using paradrop.Services;

namespace paradrop.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxMessagesPerConversation = 300;

    private readonly AppConfig _config;
    private readonly Dictionary<string, PeerItem> _peerItems = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, (string PeerId, ChatMessage Message)> _pendingFiles = new();
    private readonly HistoryStore _history = new();

    private TransferServer? _server;
    private DiscoveryService? _discovery;
    private bool _started;
    private bool _disposed;

    private PeerItem? _selectedPeer;
    private string _deviceName;
    private string _localAddress = "—";
    private string _textToSend = string.Empty;
    private string _receiveDirectory;
    private ObservableCollection<ChatMessage> _messages = new();
    private IReadOnlyList<string> _pendingSendFiles = Array.Empty<string>();
    private bool _isConfirmSendOpen;
    private string _toastText = string.Empty;
    private bool _isToastVisible;
    private DispatcherTimer? _toastTimer;
    private List<NetworkAdapter> _networkAdapters = new();
    private int _networkInterfaceIndex;

    public MainViewModel()
    {
        _config = ConfigStore.Load();
        LocalId = string.IsNullOrWhiteSpace(_config.DeviceId) ? Guid.NewGuid().ToString("N") : _config.DeviceId;
        _deviceName = _config.DeviceName;
        _receiveDirectory = _config.ReceiveDirectory;
        _messages.CollectionChanged += OnMessagesChanged;

        Peers.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasNoPeers));
            OnPropertyChanged(nameof(OnlineDevicesTitle));
        };

        SendTextCommand = new AsyncRelayCommand(
            SendTextAsync,
            () => SelectedPeer is not null && !string.IsNullOrWhiteSpace(TextToSend));
        ClearCommand = new RelayCommand(RequestClearConversation, () => SelectedPeer is not null);
        ConfirmClearCommand = new RelayCommand(ClearConversation);
        CancelClearCommand = new RelayCommand(() => IsConfirmClearOpen = false);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
        ConfirmSendCommand = new AsyncRelayCommand(ConfirmSendAsync);
        CancelSendCommand = new RelayCommand(CancelPendingSend);
        OpenHistoryCommand = new RelayCommand(OpenHistory);
        CloseHistoryCommand = new RelayCommand(() => IsHistoryOpen = false);
        DeleteSelectedHistoryCommand = new RelayCommand(DeleteSelectedHistory);
        SelectAllHistoryCommand = new RelayCommand(ToggleSelectAllHistory);

        ReloadNetworkInterfaces(notifyLost: false);
        Loc.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>本机实例 ID（持久化），同时用于 UDP 信标与传输头，便于对端把消息归到正确的会话。</summary>
    public string LocalId { get; }

    /// <summary>程序版本（取自程序集版本，即 csproj 的 &lt;Version&gt;）。</summary>
    public static string AppVersion { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var version = typeof(MainViewModel).Assembly.GetName().Version;
        if (version is null)
            return "1.0.0";

        return version.Revision > 0 ? version.ToString() : version.ToString(3);
    }

    /// <summary>设置浮层底部显示的版本文本。</summary>
    public string VersionText => Loc.F("Str.VersionFormat", AppVersion);

    /// <summary>窗口标题（带版本号）。</summary>
    public string WindowTitle => $"{Loc.T("Str.AppTitle")}  v{AppVersion}";

    public ObservableCollection<PeerItem> Peers { get; } = new();

    /// <summary>当前选中设备的会话消息。</summary>
    public ObservableCollection<ChatMessage> Messages
    {
        get => _messages;
        private set
        {
            _messages.CollectionChanged -= OnMessagesChanged;
            _messages = value;
            _messages.CollectionChanged += OnMessagesChanged;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasNoMessages));
        }
    }

    public AsyncRelayCommand SendTextCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand ConfirmClearCommand { get; }

    public RelayCommand CancelClearCommand { get; }

    private bool _isConfirmClearOpen;

    /// <summary>清空会话确认浮层是否显示。</summary>
    public bool IsConfirmClearOpen
    {
        get => _isConfirmClearOpen;
        set => SetProperty(ref _isConfirmClearOpen, value);
    }

    public string ClearConfirmMessage => SelectedPeer is null
        ? string.Empty
        : Loc.F("Str.ClearConfirmMessage", SelectedPeer.Name);

    public RelayCommand OpenSettingsCommand { get; }

    public RelayCommand CloseSettingsCommand { get; }

    public AsyncRelayCommand ConfirmSendCommand { get; }

    public RelayCommand CancelSendCommand { get; }

    public RelayCommand OpenHistoryCommand { get; }

    public RelayCommand CloseHistoryCommand { get; }

    public RelayCommand DeleteSelectedHistoryCommand { get; }

    public RelayCommand SelectAllHistoryCommand { get; }

    public ObservableCollection<HistoryItemViewModel> HistoryItems { get; } = new();

    private bool _isHistoryOpen;

    /// <summary>历史记录浮层是否显示。</summary>
    public bool IsHistoryOpen
    {
        get => _isHistoryOpen;
        set => SetProperty(ref _isHistoryOpen, value);
    }

    public bool HasNoHistory => HistoryItems.Count == 0;

    /// <summary>当前是否所有历史记录都已勾选。</summary>
    public bool IsAllHistorySelected => HistoryItems.Count > 0 && HistoryItems.All(i => i.IsSelected);

    public string SelectAllButtonText => IsAllHistorySelected ? Loc.T("Str.UnselectAll") : Loc.T("Str.SelectAll");

    /// <summary>底部临时提示条文字。</summary>
    public string ToastText
    {
        get => _toastText;
        private set => SetProperty(ref _toastText, value);
    }

    /// <summary>临时提示条是否显示。</summary>
    public bool IsToastVisible
    {
        get => _isToastVisible;
        private set => SetProperty(ref _isToastVisible, value);
    }

    /// <summary>显示一条自动消失的提示。</summary>
    public void ShowToast(string message, double seconds = 3)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        ToastText = message;
        IsToastVisible = true;

        _toastTimer ??= new DispatcherTimer();
        _toastTimer.Stop();
        _toastTimer.Tick -= ToastTimer_Tick;
        _toastTimer.Tick += ToastTimer_Tick;
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        _toastTimer.Start();
    }

    private void ToastTimer_Tick(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        IsToastVisible = false;
    }

    /// <summary>拖放/选择文件后的确认浮层是否显示。</summary>
    public bool IsConfirmSendOpen
    {
        get => _isConfirmSendOpen;
        set => SetProperty(ref _isConfirmSendOpen, value);
    }

    public string ConfirmSendMessage => Loc.F("Str.ConfirmSendItems", _pendingSendFiles.Count, SelectedPeer?.Name ?? string.Empty);

    public string ConfirmFileList => string.Join(Environment.NewLine, _pendingSendFiles.Select(DescribePendingItem));

    /// <summary>确认浮层里的一行：文件夹会在名字后标注。</summary>
    private static string DescribePendingItem(string path)
    {
        if (!Directory.Exists(path))
            return Path.GetFileName(path);

        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return name + Loc.T("Str.FolderSuffix");
    }

    private bool _isSettingsOpen;

    /// <summary>设置浮层是否显示（不另开窗口）。</summary>
    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set => SetProperty(ref _isSettingsOpen, value);
    }

    /// <summary>需要把消息列表滚动到底部时触发（由界面层响应）。</summary>
    public event EventHandler? ScrollToEndRequested;

    public string DeviceName
    {
        get => _deviceName;
        set
        {
            if (!SetProperty(ref _deviceName, value))
                return;

            _config.DeviceName = value;
            ConfigStore.Save(_config);

            if (_discovery is not null)
                _discovery.DeviceName = value;
        }
    }

    public string LocalAddress
    {
        get => _localAddress;
        private set => SetProperty(ref _localAddress, value);
    }

    public string ReceiveDirectory
    {
        get => _receiveDirectory;
        private set => SetProperty(ref _receiveDirectory, value);
    }

    public bool HasNoPeers => Peers.Count == 0;

    /// <summary>是否已选中接收设备（未选中时禁用输入、发送文件与拖拽）。</summary>
    public bool HasSelectedPeer => SelectedPeer is not null;

    public bool HasNoMessages => Messages.Count == 0;

    public string OnlineDevicesTitle => Loc.F("Str.OnlineDevicesFormat", Peers.Count);

    public PeerItem? SelectedPeer
    {
        get => _selectedPeer;
        set
        {
            var previous = _selectedPeer;
            if (!SetProperty(ref _selectedPeer, value))
                return;

            if (previous is not null)
                previous.IsOpen = false;
            if (value is not null)
            {
                value.IsOpen = true;
                value.ClearUnread();
            }

            SendTextCommand.RaiseCanExecuteChanged();
            ClearCommand.RaiseCanExecuteChanged();

            OnPropertyChanged(nameof(HasSelectedPeer));
            OnPropertyChanged(nameof(ChatTitle));
            OnPropertyChanged(nameof(ChatSubtitle));
            OnPropertyChanged(nameof(ChatEmptyText));
            OnPropertyChanged(nameof(ClearConfirmMessage));

            IsConfirmClearOpen = false;

            LoadConversation();
        }
    }

    /// <summary>关闭某个设备的会话窗口（暂时取消选中）。</summary>
    public void CloseConversation(PeerItem peer)
    {
        if (ReferenceEquals(SelectedPeer, peer))
            SelectedPeer = null;
    }

    public string ChatTitle => SelectedPeer?.Name ?? Loc.T("Str.Messages");

    public string ChatSubtitle => SelectedPeer?.Address ?? Loc.T("Str.SelectDeviceHint");

    public string ChatEmptyText => SelectedPeer is null
        ? Loc.T("Str.EmptyChatNoSelection")
        : Loc.F("Str.EmptyChat");

    /// <summary>语言选择：0 = 中文，1 = English。</summary>
    public int LanguageIndex
    {
        get => Loc.IsEnglish ? 1 : 0;
        set
        {
            var language = value == 1 ? "en" : "zh";
            if (language == Loc.Language)
                return;

            _config.Language = language;
            ConfigStore.Save(_config);
            Loc.SetLanguage(language);
            OnPropertyChanged();
        }
    }

    /// <summary>主题选择：0 = 跟随系统，1 = 浅色，2 = 深色。</summary>
    public int ThemeIndex
    {
        get => _config.Theme switch
        {
            "Light" => 1,
            "Dark" => 2,
            _ => 0,
        };
        set
        {
            var theme = value switch
            {
                1 => "Light",
                2 => "Dark",
                _ => "Default",
            };
            if (theme == _config.Theme)
                return;

            _config.Theme = theme;
            ConfigStore.Save(_config);
            ThemeService.Apply(theme);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsThemeSystem));
            OnPropertyChanged(nameof(IsThemeLight));
            OnPropertyChanged(nameof(IsThemeDark));
        }
    }

    public bool IsThemeSystem
    {
        get => ThemeIndex == 0;
        set { if (value) ThemeIndex = 0; }
    }

    public bool IsThemeLight
    {
        get => ThemeIndex == 1;
        set { if (value) ThemeIndex = 1; }
    }

    public bool IsThemeDark
    {
        get => ThemeIndex == 2;
        set { if (value) ThemeIndex = 2; }
    }

    /// <summary>「网络接口」下拉的选项：第一项固定是「自动」，后面是各块可用网卡。</summary>
    public ObservableCollection<string> NetworkInterfaceOptions { get; } = new();

    /// <summary>当前选中的网络接口序号：0 = 自动，i>0 = 第 i 块网卡。</summary>
    public int NetworkInterfaceIndex
    {
        get => _networkInterfaceIndex;
        set
        {
            if (value < 0 || _networkInterfaceIndex == value)
                return;

            _networkInterfaceIndex = value;
            OnPropertyChanged();

            var adapter = value > 0 && value - 1 < _networkAdapters.Count ? _networkAdapters[value - 1] : null;
            var ip = adapter?.Ipv4 ?? string.Empty;
            if (string.Equals(ip, _config.NetworkInterface, StringComparison.Ordinal))
                return;

            _config.NetworkInterface = ip;
            ConfigStore.Save(_config);

            if (adapter is null)
                ShowToast(Loc.T("Str.NetworkAuto"));
            else
                ShowToast(Loc.F("Str.NetworkPinnedFormat", adapter.SubnetText));

            RestartDiscovery();
        }
    }

    /// <summary>重新枚举网卡并刷新下拉选项；保存的网卡不存在时回退到自动。</summary>
    private void ReloadNetworkInterfaces(bool notifyLost)
    {
        _networkAdapters = NetworkInfo.GetAdapters(forceRefresh: true).ToList();

        NetworkInterfaceOptions.Clear();
        NetworkInterfaceOptions.Add(Loc.T("Str.NetworkAuto"));
        foreach (var adapter in _networkAdapters)
            NetworkInterfaceOptions.Add(adapter.DisplayName);

        var index = _networkAdapters.FindIndex(a =>
            string.Equals(a.Ipv4, _config.NetworkInterface, StringComparison.Ordinal));
        if (index < 0 && !string.IsNullOrEmpty(_config.NetworkInterface))
        {
            // 之前选的网卡不在了（被禁用 / 换了网络）→ 回退自动
            _config.NetworkInterface = string.Empty;
            ConfigStore.Save(_config);
            if (notifyLost)
                ShowToast(Loc.T("Str.NetworkInterfaceLost"));
        }

        _networkInterfaceIndex = index + 1;
        OnPropertyChanged(nameof(NetworkInterfaceIndex));
    }

    private void OpenSettings()
    {
        ReloadNetworkInterfaces(notifyLost: true);
        IsSettingsOpen = true;
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(ChatTitle));
        OnPropertyChanged(nameof(ChatSubtitle));
        OnPropertyChanged(nameof(ChatEmptyText));
        OnPropertyChanged(nameof(ConfirmSendMessage));
        OnPropertyChanged(nameof(ClearConfirmMessage));
        OnPropertyChanged(nameof(OnlineDevicesTitle));
        OnPropertyChanged(nameof(SelectAllButtonText));
        OnPropertyChanged(nameof(LanguageIndex));
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(WindowTitle));
        ReloadNetworkInterfaces(notifyLost: false);
    }

    public string TextToSend
    {
        get => _textToSend;
        set
        {
            if (!SetProperty(ref _textToSend, value))
                return;

            SendTextCommand.RaiseCanExecuteChanged();
        }
    }

    public async Task StartAsync()
    {
        if (_started)
            return;
        _started = true;

        try
        {
            try
            {
                Directory.CreateDirectory(ReceiveDirectory);
            }
            catch
            {
                // 配置里的目录不可用时回退到默认目录。
                ReceiveDirectory = AppConfig.DefaultReceiveDirectory;
                Directory.CreateDirectory(ReceiveDirectory);
            }

            _server = new TransferServer(ReceiveDirectory);
            _server.ReceiveStarted += OnReceiveStarted;
            _server.ReceiveProgress += OnReceiveProgress;
            _server.ReceiveCompleted += OnReceiveCompleted;
            _server.Start();

            UpdateLocalAddress();
            StartDiscovery();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Failed to start: " + ex);
            ShowToast($"{Loc.T("Str.StartFailed")}: {ex.Message}");
        }

        await Task.CompletedTask;
    }

    private void StartDiscovery()
    {
        if (_server is null)
            return;

        try
        {
            _discovery = new DiscoveryService(_server.Port, DeviceName, LocalId, null, EffectiveInterfaceIp);
            _discovery.PeerUpdated += peer => Dispatcher.UIThread.Post(() => UpsertPeer(peer));
            _discovery.PeerLost += peer => Dispatcher.UIThread.Post(() => RemovePeer(peer));
            _discovery.InterfaceLost += () => Dispatcher.UIThread.Post(OnInterfaceLost);
            _discovery.Start();

            // 候选发现端口全被系统保留时只能发不能收，提示用户
            if (!_discovery.IsReceiving)
            {
                Debug.WriteLine("LAN discovery is send-only (all discovery ports blocked)");
                ShowToast(Loc.T("Str.DiscoverySendOnly"), 6);
            }
        }
        catch (Exception ex)
        {
            _discovery?.Dispose();
            _discovery = null;
            Debug.WriteLine("LAN discovery unavailable: " + ex);
            ShowToast($"{Loc.T("Str.DiscoveryFailed")}: {ex.Message}");
        }
    }

    private void DetachDiscovery()
    {
        _discovery?.Dispose();
        _discovery = null;
    }

    /// <summary>切换网络接口后重建发现服务：清空旧列表，只在新选的局域网里重新搜索。</summary>
    private void RestartDiscovery()
    {
        if (_server is null)
            return;

        DetachDiscovery();

        _peerItems.Clear();
        Peers.Clear();
        SelectedPeer = null;
        OnPropertyChanged(nameof(HasNoPeers));
        OnPropertyChanged(nameof(OnlineDevicesTitle));

        UpdateLocalAddress();
        StartDiscovery();
    }

    /// <summary>指定的网卡消失了：切回自动并提示。</summary>
    private void OnInterfaceLost()
    {
        _config.NetworkInterface = string.Empty;
        ConfigStore.Save(_config);
        ReloadNetworkInterfaces(notifyLost: false);
        ShowToast(Loc.T("Str.NetworkInterfaceLost"));
        RestartDiscovery();
    }

    private void UpdateLocalAddress()
    {
        // 选中的网卡已不存在时回落到默认出口网卡，避免顶栏停在旧地址上
        var ip = NetworkInfo.FindAdapter(EffectiveInterfaceIp)?.Ipv4 ?? NetworkInfo.GetPrimaryIpv4();
        LocalAddress = _server is null ? ip : $"{ip}:{_server.Port}";
    }

    /// <summary>
    /// 当前实际使用的局域网（网卡 IPv4）：
    /// 指定的网卡优先；否则（自动）跟随默认出口网卡——保证“本机地址”与设备列表始终在同一网段。
    /// </summary>
    private string EffectiveInterfaceIp
        => !string.IsNullOrEmpty(_config.NetworkInterface)
            ? _config.NetworkInterface
            : NetworkInfo.GetPrimaryAdapter()?.Ipv4 ?? string.Empty;

    private void UpsertPeer(Peer peer)
    {
        if (_peerItems.TryGetValue(peer.Id, out var item))
        {
            item.Refresh();
            return;
        }

        item = new PeerItem(peer);
        _peerItems[peer.Id] = item;
        Peers.Add(item);
    }

    private void RemovePeer(Peer peer)
    {
        if (!_peerItems.Remove(peer.Id, out var item))
            return;

        Peers.Remove(item);

        if (ReferenceEquals(SelectedPeer, item))
            SelectedPeer = null;
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => OnPropertyChanged(nameof(HasNoMessages));

    private void LoadConversation()
    {
        var messages = new ObservableCollection<ChatMessage>();
        if (SelectedPeer is not null)
        {
            foreach (var record in _history.GetForPeer(SelectedPeer.Model.Id, 6))
                messages.Add(CreateChatMessage(record));
        }

        Messages = messages;
        RequestScrollToEnd();
    }

    private static ChatMessage CreateChatMessage(HistoryRecord record)
    {
        var time = record.TimestampUtc.ToLocalTime();

        if (record.IsText)
        {
            var text = ChatMessage.CreateText(record.IsOutgoing, record.Text ?? string.Empty, time);
            text.Complete(string.Empty);
            return text;
        }

        var file = record.IsFolder
            ? ChatMessage.CreateFolder(record.IsOutgoing, record.FileName ?? string.Empty, record.Size, time)
            : ChatMessage.CreateFile(record.IsOutgoing, record.FileName ?? string.Empty, record.Size, time);
        if (record.IsOutgoing)
            file.LocalPath = record.Path;
        else
            file.SavedPath = record.Path;

        var completedKey = record.IsFolder
            ? (record.IsOutgoing ? "Str.FolderSent" : "Str.FolderReceived")
            : (record.IsOutgoing ? "Str.FileSent" : "Str.FileReceived");
        file.Complete(Loc.T(completedKey));
        return file;
    }

    private void AddMessage(string peerId, ChatMessage message)
    {
        var isCurrent = SelectedPeer is not null &&
                        string.Equals(SelectedPeer.Model.Id, peerId, StringComparison.Ordinal);

        if (isCurrent)
        {
            Messages.Add(message);
            while (Messages.Count > MaxMessagesPerConversation)
                Messages.RemoveAt(0);

            RequestScrollToEnd();
        }
        else if (_peerItems.TryGetValue(peerId, out var peerItem))
        {
            peerItem.UnreadCount++;
        }
    }

    private void RequestScrollToEnd() => ScrollToEndRequested?.Invoke(this, EventArgs.Empty);

    private void OnReceiveStarted(ReceiveStarted e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            // 文本消息在 Completed 事件里一次性添加；文件/文件夹先建消息以便展示进度。
            if (e.IsText)
                return;

            var message = e.IsFolder
                ? ChatMessage.CreateFolder(false, e.FileName ?? Loc.T("Str.UnnamedFolder"), e.Size)
                : ChatMessage.CreateFile(false, e.FileName ?? Loc.T("Str.UnnamedFile"), e.Size);
            AddMessage(e.SenderId, message);
            _pendingFiles[e.Id] = (e.SenderId, message);
        });
    }

    private void OnReceiveProgress(ReceiveProgress e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_pendingFiles.TryGetValue(e.Id, out var pending) && e.Total > 0)
                pending.Message.Progress = Math.Clamp(e.Received * 100.0 / e.Total, 0, 100);
        });
    }

    private void OnReceiveCompleted(ReceiveCompleted e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (e.IsText)
            {
                if (e.Error is not null)
                {
                    Debug.WriteLine("Text receive failed: " + e.Error);
                    return;
                }

                var message = ChatMessage.CreateText(false, e.Text ?? string.Empty);
                message.Complete(string.Empty);
                AddMessage(e.SenderId, message);
                AddHistory(new HistoryRecord
                {
                    PeerId = e.SenderId,
                    PeerName = e.Sender,
                    IsText = true,
                    Text = e.Text ?? string.Empty,
                    TimestampUtc = DateTime.UtcNow,
                });
                return;
            }

            if (!_pendingFiles.Remove(e.Id, out var pending))
                return;

            if (e.Error is not null)
            {
                pending.Message.Fail(e.Error);
                return;
            }

            pending.Message.SavedPath = e.SavedPath;
            pending.Message.Complete(Loc.T(pending.Message.IsFolder ? "Str.FolderReceived" : "Str.FileReceived"));
            AddHistory(new HistoryRecord
            {
                PeerId = pending.PeerId,
                PeerName = e.Sender,
                IsFolder = pending.Message.IsFolder,
                FileName = e.FileName,
                Size = e.Size,
                Path = e.SavedPath,
                TimestampUtc = DateTime.UtcNow,
            });
        });
    }

    private async Task SendTextAsync()
    {
        var peer = SelectedPeer?.Model;
        if (peer is null)
            return;

        var text = TextToSend;
        if (string.IsNullOrWhiteSpace(text))
            return;

        var message = ChatMessage.CreateText(true, text);
        AddMessage(peer.Id, message);

        try
        {
            var outcome = await TransferClient.SendTextAsync(peer, text, DeviceName, LocalId, null, default);
            if (outcome.Success)
            {
                message.Complete(string.Empty);
                TextToSend = string.Empty;
                AddHistory(new HistoryRecord
                {
                    PeerId = peer.Id,
                    PeerName = peer.Name,
                    IsOutgoing = true,
                    IsText = true,
                    Text = text,
                    TimestampUtc = DateTime.UtcNow,
                });
            }
            else
            {
                message.Fail(outcome.Error ?? Loc.T("Str.PeerRefused"));
            }
        }
        catch (Exception ex)
        {
            message.Fail(ex.Message);
        }
    }

    /// <summary>拖放或选择文件后先请求确认，确认后才真正发送。</summary>
    public void RequestSendFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || SelectedPeer is null)
            return;

        _pendingSendFiles = paths;
        OnPropertyChanged(nameof(ConfirmSendMessage));
        OnPropertyChanged(nameof(ConfirmFileList));
        IsConfirmSendOpen = true;
    }

    private async Task ConfirmSendAsync()
    {
        var files = _pendingSendFiles;
        _pendingSendFiles = Array.Empty<string>();
        IsConfirmSendOpen = false;
        await SendFilesAsync(files);
    }

    private void CancelPendingSend()
    {
        _pendingSendFiles = Array.Empty<string>();
        IsConfirmSendOpen = false;
    }

    /// <summary>把一组本地路径依次发送给当前选中的设备；目录按文件夹传输，其余按文件传输。</summary>
    public async Task SendFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;

        var peer = SelectedPeer?.Model;
        if (peer is null)
            return;

        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                await SendFolderAsync(peer, path);
            else if (File.Exists(path))
                await SendFileAsync(peer, path);
        }
    }

    private async Task SendFileAsync(Peer peer, string path)
    {
        var info = new FileInfo(path);

        var message = ChatMessage.CreateFile(true, info.Name, info.Length);
        message.LocalPath = path;
        message.Status = Loc.T("Str.FileSending");
        AddMessage(peer.Id, message);

        try
        {
            var outcome = await TransferClient.SendFileAsync(
                peer,
                path,
                DeviceName,
                LocalId,
                progress => Dispatcher.UIThread.Post(
                    () => message.Progress = Math.Clamp(progress * 100, 0, 100)),
                default);

            if (outcome.Success)
            {
                message.Complete(Loc.T("Str.FileSent"));
                AddHistory(new HistoryRecord
                {
                    PeerId = peer.Id,
                    PeerName = peer.Name,
                    IsOutgoing = true,
                    FileName = info.Name,
                    Size = info.Length,
                    Path = path,
                    TimestampUtc = DateTime.UtcNow,
                });
            }
            else
            {
                message.Fail(outcome.Error ?? Loc.T("Str.PeerRefused"));
            }
        }
        catch (Exception ex)
        {
            message.Fail(ex.Message);
        }
    }

    private async Task SendFolderAsync(Peer peer, string path)
    {
        var info = new DirectoryInfo(path);
        var message = ChatMessage.CreateFolder(true, info.Name, 0);
        message.LocalPath = path;
        message.Status = Loc.T("Str.FolderSending");
        AddMessage(peer.Id, message);

        long totalBytes = 0;
        try
        {
            var outcome = await TransferClient.SendFolderAsync(
                peer,
                path,
                DeviceName,
                LocalId,
                total => Dispatcher.UIThread.Post(() =>
                {
                    totalBytes = total;
                    message.SizeText = FormatSize(total);
                }),
                progress => Dispatcher.UIThread.Post(
                    () => message.Progress = Math.Clamp(progress * 100, 0, 100)),
                default);

            if (outcome.Success)
            {
                message.Complete(Loc.T("Str.FolderSent"));
                AddHistory(new HistoryRecord
                {
                    PeerId = peer.Id,
                    PeerName = peer.Name,
                    IsOutgoing = true,
                    IsFolder = true,
                    FileName = info.Name,
                    Size = totalBytes,
                    Path = path,
                    TimestampUtc = DateTime.UtcNow,
                });
            }
            else
            {
                message.Fail(outcome.Error ?? Loc.T("Str.PeerRefused"));
            }
        }
        catch (Exception ex)
        {
            message.Fail(ex.Message);
        }
    }

    public void SetReceiveDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Cannot use receive folder: " + ex);
            ShowToast($"{Loc.T("Str.CannotUseReceiveFolder")}: {ex.Message}");
            return;
        }

        ReceiveDirectory = path;
        _config.ReceiveDirectory = path;
        ConfigStore.Save(_config);
        _server?.SetReceiveDirectory(path);
    }

    public void OpenReceiveFolder()
    {
        try
        {
            Directory.CreateDirectory(ReceiveDirectory);
            Process.Start(new ProcessStartInfo(ReceiveDirectory) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Cannot open receive folder: " + ex);
            ShowToast($"{Loc.T("Str.CannotOpenReceiveFolder")}: {ex.Message}");
        }
    }

    /// <summary>在文件管理器中定位文件 / 文件夹；目标已不存在时只提示，不打开目录。</summary>
    public void OpenFileLocation(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                if (OperatingSystem.IsWindows())
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                else
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                return;
            }

            if (!File.Exists(path))
            {
                Debug.WriteLine("File no longer exists: " + path);
                ShowToast(Loc.T("Str.FileDeleted"));
                return;
            }

            var directory = Path.GetDirectoryName(path);
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else if (!string.IsNullOrEmpty(directory))
            {
                Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Cannot open file location: " + ex);
            ShowToast(Loc.T("Str.CannotOpenLocation"));
        }
    }

    private void RequestClearConversation()
    {
        if (SelectedPeer is null)
            return;

        OnPropertyChanged(nameof(ClearConfirmMessage));
        IsConfirmClearOpen = true;
    }

    private void ClearConversation()
    {
        IsConfirmClearOpen = false;
        Messages.Clear();
    }

    private void AddHistory(HistoryRecord record) => _history.Add(record);

    private void OpenHistory()
    {
        HistoryItems.Clear();
        foreach (var record in _history.All)
        {
            var item = new HistoryItemViewModel(record);
            item.PropertyChanged += HistoryItem_PropertyChanged;
            HistoryItems.Add(item);
        }

        OnPropertyChanged(nameof(HasNoHistory));
        RaiseSelectAllChanged();
        IsHistoryOpen = true;
    }

    private void HistoryItem_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HistoryItemViewModel.IsSelected))
            RaiseSelectAllChanged();
    }

    private void RaiseSelectAllChanged()
    {
        OnPropertyChanged(nameof(IsAllHistorySelected));
        OnPropertyChanged(nameof(SelectAllButtonText));
    }

    private void DeleteSelectedHistory()
    {
        var ids = HistoryItems.Where(i => i.IsSelected).Select(i => i.Record.Id).ToList();
        if (ids.Count == 0)
            return;

        _history.Remove(ids);
        OpenHistory();
    }

    private void ToggleSelectAllHistory()
    {
        var selectAll = !IsAllHistorySelected;
        foreach (var item in HistoryItems)
            item.IsSelected = selectAll;

        RaiseSelectAllChanged();
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:0.#} KB";
        if (bytes < 1024L * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024):0.#} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):0.##} GB";
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _toastTimer?.Stop();
        Loc.LanguageChanged -= OnLanguageChanged;
        _discovery?.Dispose();
        _server?.Dispose();
    }
}
