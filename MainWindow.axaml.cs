using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using paradrop.ViewModels;

namespace paradrop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        // 隧道事件：先于 TextBox 自身处理 Enter，实现 Enter 发送 / Ctrl+Enter 换行
        MessageBox.AddHandler(KeyDownEvent, MessageTextBox_KeyDown, RoutingStrategies.Tunnel);

        _viewModel.ScrollToEndRequested += OnScrollToEndRequested;

        // 单实例：响应第二个实例的唤醒请求，把窗口调到前台
        if (App.InstanceGuard is { } guard)
        {
            guard.StartListening();
            guard.ActivationRequested += OnActivationRequested;
        }
    }

    private void OnActivationRequested()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;

            Show();
            Activate();

            // 部分窗口管理器不会因 Activate 前置，借 Topmost 抖动强制置顶
            Topmost = true;
            Topmost = false;
        });
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        await _viewModel.StartAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (App.InstanceGuard is { } guard)
            guard.ActivationRequested -= OnActivationRequested;

        _viewModel.ScrollToEndRequested -= OnScrollToEndRequested;
        _viewModel.Dispose();
        base.OnClosed(e);
    }

    private void OnScrollToEndRequested(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(() => ChatScroll.ScrollToEnd(), DispatcherPriority.Background);

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasPeer = _viewModel.HasSelectedPeer;
        e.DragEffects = hasPeer && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;

        if (!_viewModel.HasSelectedPeer)
            return;

        var files = e.DataTransfer.TryGetFiles();
        if (files is null || files.Length == 0)
            return;

        var paths = files
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .ToList();

        if (paths.Count > 0)
            _viewModel.RequestSendFiles(paths);
    }

    private async void PickFiles_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Services.Loc.T("Str.SelectFilesTitle"),
            AllowMultiple = true,
        });

        var paths = files
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .ToList();

        if (paths.Count > 0)
            _viewModel.RequestSendFiles(paths);
    }

    private async void PickFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Services.Loc.T("Str.SelectFolderToSendTitle"),
            AllowMultiple = true,
        });

        var paths = folders
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .ToList();

        if (paths.Count > 0)
            _viewModel.RequestSendFiles(paths);
    }

    private void MessageTextBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box)
            return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            // Ctrl+Enter：在光标处插入换行
            var text = box.Text ?? string.Empty;
            var index = Math.Clamp(box.CaretIndex, 0, text.Length);
            var newLine = Environment.NewLine;
            box.Text = text.Insert(index, newLine);
            box.CaretIndex = index + newLine.Length;
        }
        else
        {
            // Enter：直接发送
            if (_viewModel.SendTextCommand.CanExecute(null))
                _viewModel.SendTextCommand.Execute(null);
        }

        e.Handled = true;
    }

    private void OpenSavedFile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ChatMessage message }
            && (message.SavedPath ?? message.LocalPath) is { } path)
        {
            _viewModel.OpenFileLocation(path);
        }
    }

    private void ClosePeer_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PeerItem peer })
            _viewModel.CloseConversation(peer);
    }

    private async void CopyMessage_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ChatMessage { IsText: true } message })
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(message.Text);
    }

    private async void CopyHistory_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: HistoryItemViewModel { IsText: true } item })
            return;

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(item.Record.Text ?? string.Empty);
    }

    private void OpenHistoryFile_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: HistoryItemViewModel { Record.Path: { Length: > 0 } path } })
            _viewModel.OpenFileLocation(path);
    }

    private async void BrowseReceiveFolder_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Services.Loc.T("Str.SelectFolderTitle"),
            AllowMultiple = false,
        });

        var path = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(path))
            _viewModel.SetReceiveDirectory(path);
    }
}
