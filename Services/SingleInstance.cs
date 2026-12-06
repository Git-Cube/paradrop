using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace paradrop.Services;

/// <summary>
/// 单实例守卫：用命名互斥体保证同一时间只有一个实例在运行；
/// 同时开一个只绑定回环地址的小端口，让后启动的实例把已运行的窗口调到前台。
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private int _disposed;

    public SingleInstanceGuard(string name = "paradrop-single-instance")
    {
        _mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
        IsPrimary = createdNew;
    }

    /// <summary>是否是第一个（也是唯一允许运行的）实例。</summary>
    public bool IsPrimary { get; }

    /// <summary>收到第二个实例的唤醒请求时触发（可能在后台线程）。</summary>
    public event Action? ActivationRequested;

    /// <summary>开始监听唤醒请求；端口被占用时静默跳过（不影响单实例判断）。</summary>
    public void StartListening()
    {
        if (!IsPrimary || _listener is not null)
            return;

        try
        {
            var listener = new TcpListener(IPAddress.Loopback, Protocol.ActivationPort);
            listener.Start();
            _listener = listener;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => AcceptLoopAsync(listener, _cts.Token), CancellationToken.None);
        }
        catch (SocketException)
        {
            _listener = null;
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                ActivationRequested?.Invoke();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                // 单个连接异常不应终止监听循环。
            }
        }
    }

    /// <summary>由第二个实例调用：尽力唤起已运行的窗口，失败也不影响退出。</summary>
    public static void SignalPrimary(int timeoutMs = 800)
    {
        try
        {
            using var client = new TcpClient();
            var connect = client.ConnectAsync(IPAddress.Loopback, Protocol.ActivationPort);
            if (!connect.Wait(timeoutMs))
                return;

            using var stream = client.GetStream();
            stream.WriteByte(1);
            stream.Flush();
        }
        catch
        {
            // 端口未监听（例如第一实例尚未就绪）时忽略。
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cts?.Cancel();
        try
        {
            _listener?.Stop();
        }
        catch
        {
            // 忽略关闭异常。
        }

        _listener = null;
        _cts?.Dispose();

        if (IsPrimary)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 未持有互斥体（例如已被释放）时忽略。
            }
        }

        _mutex.Dispose();
    }
}
