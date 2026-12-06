using System;
using Avalonia.Layout;
using paradrop.Helpers;
using paradrop.Services;

namespace paradrop.ViewModels;

/// <summary>会话中的一条消息（文本 / 文件 / 文件夹）。</summary>
public sealed class ChatMessage : ObservableObject
{
    private double _progress;
    private string _status;
    private bool _isCompleted;
    private bool _isFailed;
    private string? _savedPath;
    private string? _localPath;
    private string _sizeText = string.Empty;

    private ChatMessage(bool isOutgoing, bool isFile, bool isFolder, DateTime? timestamp = null)
    {
        IsOutgoing = isOutgoing;
        IsFile = isFile;
        IsFolder = isFolder;
        TimeText = (timestamp ?? DateTime.Now).ToString("HH:mm");
        _status = !isFile
            ? string.Empty
            : isFolder
                ? (isOutgoing ? Loc.T("Str.FolderWaiting") : Loc.T("Str.FolderReceiving"))
                : (isOutgoing ? Loc.T("Str.FileWaiting") : Loc.T("Str.FileReceiving"));
    }

    public static ChatMessage CreateText(bool isOutgoing, string text, DateTime? timestamp = null)
        => new(isOutgoing, false, false, timestamp) { Text = text };

    public static ChatMessage CreateFile(bool isOutgoing, string fileName, long size, DateTime? timestamp = null)
        => new(isOutgoing, true, false, timestamp) { FileName = fileName, SizeText = MainViewModel.FormatSize(size) };

    public static ChatMessage CreateFolder(bool isOutgoing, string folderName, long size, DateTime? timestamp = null)
        => new(isOutgoing, true, true, timestamp) { FileName = folderName, SizeText = MainViewModel.FormatSize(size) };

    public bool IsOutgoing { get; }

    public bool IsFile { get; }

    /// <summary>是否为文件夹消息（仍按文件卡片渲染）。</summary>
    public bool IsFolder { get; }

    public bool IsText => !IsFile;

    public string TypeText => IsText
        ? Loc.T("Str.TypeText")
        : IsFolder
            ? Loc.T("Str.TypeFolder")
            : Loc.T("Str.TypeFile");

    /// <summary>气泡首行右侧的状态符号：✔ 完成 / ✖ 失败 / ⋯ 进行中。</summary>
    public string StatusGlyph => IsFailed ? "✖" : IsCompleted ? "✔" : "⋯";

    public HorizontalAlignment Alignment => IsOutgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public string TimeText { get; }

    public string Text { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    /// <summary>大小文本（文件夹在枚举完目录后才知道总大小，可再次赋值）。</summary>
    public string SizeText
    {
        get => _sizeText;
        set => SetProperty(ref _sizeText, value);
    }

    public string? SavedPath
    {
        get => _savedPath;
        set
        {
            if (SetProperty(ref _savedPath, value))
            {
                OnPropertyChanged(nameof(HasSavedPath));
                OnPropertyChanged(nameof(CanOpenFolder));
            }
        }
    }

    /// <summary>发送方本地文件路径（用于打开所在目录）。</summary>
    public string? LocalPath
    {
        get => _localPath;
        set
        {
            if (SetProperty(ref _localPath, value))
            {
                OnPropertyChanged(nameof(HasLocalPath));
                OnPropertyChanged(nameof(CanOpenFolder));
            }
        }
    }

    public bool HasSavedPath => !string.IsNullOrEmpty(_savedPath);

    public bool HasLocalPath => !string.IsNullOrEmpty(_localPath);

    public bool CanOpenFolder => IsFile && (HasSavedPath || HasLocalPath);

    public double Progress
    {
        get => _progress;
        set => SetProperty(ref _progress, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (SetProperty(ref _isCompleted, value))
            {
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(StatusGlyph));
            }
        }
    }

    public bool IsActive => !_isCompleted;

    public bool IsFailed
    {
        get => _isFailed;
        set
        {
            if (SetProperty(ref _isFailed, value))
                OnPropertyChanged(nameof(StatusGlyph));
        }
    }

    public void Complete(string status)
    {
        Progress = 100;
        Status = status;
        IsCompleted = true;
    }

    public void Fail(string error)
    {
        Status = Loc.F("Str.Failed", error);
        IsFailed = true;
        IsCompleted = true;
    }
}
