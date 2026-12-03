using System;
using Avalonia.Layout;
using paradrop.Helpers;
using paradrop.Services;

namespace paradrop.ViewModels;

/// <summary>会话中的一条消息（文本或文件）。</summary>
public sealed class ChatMessage : ObservableObject
{
    private double _progress;
    private string _status;
    private bool _isCompleted;
    private bool _isFailed;
    private string? _savedPath;
    private string? _localPath;

    private ChatMessage(bool isOutgoing, bool isFile, DateTime? timestamp = null)
    {
        IsOutgoing = isOutgoing;
        IsFile = isFile;
        TimeText = (timestamp ?? DateTime.Now).ToString("HH:mm");
        _status = isFile ? (isOutgoing ? Loc.T("Str.FileWaiting") : Loc.T("Str.FileReceiving")) : string.Empty;
    }

    public static ChatMessage CreateText(bool isOutgoing, string text, DateTime? timestamp = null)
        => new(isOutgoing, false, timestamp) { Text = text };

    public static ChatMessage CreateFile(bool isOutgoing, string fileName, long size, DateTime? timestamp = null)
        => new(isOutgoing, true, timestamp) { FileName = fileName, SizeText = MainViewModel.FormatSize(size) };

    public bool IsOutgoing { get; }

    public bool IsFile { get; }

    public bool IsText => !IsFile;

    public string TypeText => IsText ? Loc.T("Str.TypeText") : Loc.T("Str.TypeFile");

    /// <summary>气泡首行右侧的状态符号：✔ 完成 / ✖ 失败 / ⋯ 进行中。</summary>
    public string StatusGlyph => IsFailed ? "✖" : IsCompleted ? "✔" : "⋯";

    public HorizontalAlignment Alignment => IsOutgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public string TimeText { get; }

    public string Text { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    public string SizeText { get; init; } = string.Empty;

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
