using paradrop.Helpers;
using paradrop.Models;

namespace paradrop.ViewModels;

/// <summary>设备列表中的一项。</summary>
public sealed class PeerItem : ObservableObject
{
    private int _unreadCount;
    private bool _isOpen;

    public PeerItem(Peer peer)
    {
        Model = peer;
    }

    public Peer Model { get; }

    public string Name => Model.Name;

    public string Address => $"{Model.Ip}:{Model.Port}";

    /// <summary>未读消息数（当前未选中该设备时收到消息会累加）。</summary>
    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (SetProperty(ref _unreadCount, value))
                OnPropertyChanged(nameof(HasUnread));
        }
    }

    public bool HasUnread => _unreadCount > 0;

    /// <summary>该设备的会话窗口当前是否打开（即被选中）。</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set => SetProperty(ref _isOpen, value);
    }

    public void ClearUnread() => UnreadCount = 0;

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Address));
    }
}
