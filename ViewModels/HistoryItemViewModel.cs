using System;
using paradrop.Helpers;
using paradrop.Models;
using paradrop.Services;

namespace paradrop.ViewModels;

/// <summary>历史记录面板中的一行。</summary>
public sealed class HistoryItemViewModel : ObservableObject
{
    private bool _isSelected;

    public HistoryItemViewModel(HistoryRecord record)
    {
        Record = record;
    }

    public HistoryRecord Record { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string PeerName => Record.PeerName;

    public bool IsText => Record.IsText;

    public bool HasPath => !Record.IsText && !string.IsNullOrEmpty(Record.Path);

    public string TimeText => Record.TimestampUtc.ToLocalTime().ToString("MM-dd HH:mm");

    public string Preview
    {
        get
        {
            if (!Record.IsText)
            {
                var size = MainViewModel.FormatSize(Record.Size);
                return $"{Record.FileName} · {size}";
            }

            var text = (Record.Text ?? string.Empty)
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Trim();

            return text.Length > 60 ? text[..60] + "…" : text;
        }
    }
}
