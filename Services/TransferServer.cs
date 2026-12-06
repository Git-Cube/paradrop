using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using paradrop.Models;

namespace paradrop.Services;

/// <summary>
/// 接收端：监听 TCP 端口，接收文本或文件并保存到接收目录。
/// </summary>
public sealed class TransferServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private TcpListener? _listener;
    private volatile string _receiveDirectory;
    private int _disposed;

    public TransferServer(string receiveDirectory)
    {
        _receiveDirectory = receiveDirectory;
    }

    public int Port { get; private set; }

    public string ReceiveDirectory => _receiveDirectory;

    public event Action<ReceiveStarted>? ReceiveStarted;
    public event Action<ReceiveProgress>? ReceiveProgress;
    public event Action<ReceiveCompleted>? ReceiveCompleted;

    public void SetReceiveDirectory(string path)
    {
        Directory.CreateDirectory(path);
        _receiveDirectory = path;
    }

    public void Start()
    {
        if (_listener is not null)
            throw new InvalidOperationException("接收服务已经启动。");

        Directory.CreateDirectory(_receiveDirectory);

        Exception? lastError = null;
        for (var port = Protocol.FirstTransferPort; port <= Protocol.LastTransferPort; port++)
        {
            TcpListener listener;
            try
            {
                listener = new TcpListener(IPAddress.Any, port);
                listener.Start();
            }
            catch (SocketException ex)
            {
                lastError = ex;
                continue;
            }

            _listener = listener;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token), CancellationToken.None);
            return;
        }

        // 整个端口段都不可用（例如被 Hyper-V / WSL / 安全软件整段保留）时，
        // 退化为让系统分配一个空闲端口：对端是从发现信标里拿到实际端口的，功能不受影响。
        try
        {
            var fallback = new TcpListener(IPAddress.Any, 0);
            fallback.Start();
            _listener = fallback;
            Port = ((IPEndPoint)fallback.LocalEndpoint).Port;
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token), CancellationToken.None);
            return;
        }
        catch (SocketException ex)
        {
            lastError ??= ex;
        }

        throw new IOException(
            Loc.F("Str.ErrNoPort", Protocol.FirstTransferPort, Protocol.LastTransferPort), lastError);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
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
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.NoDelay = true;
            NetworkStream stream;
            try
            {
                stream = client.GetStream();
            }
            catch
            {
                return;
            }

            var transferId = Guid.NewGuid();
            ReceiveStarted? started = null;
            var responded = false;

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromHours(6));
                var token = timeout.Token;

                var magic = new byte[Protocol.Magic.Length];
                if (!await StreamUtil.ReadExactAsync(stream, magic, token).ConfigureAwait(false))
                    return;
                if (Encoding.ASCII.GetString(magic) != Protocol.Magic)
                    return;

                var headerLine = await StreamUtil.ReadLineAsync(stream, Protocol.MaxHeaderBytes, token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(headerLine))
                    return;

                TransferHeader? header;
                try
                {
                    header = JsonSerializer.Deserialize(headerLine, ProtocolJsonContext.Default.TransferHeader);
                }
                catch (JsonException)
                {
                    responded = await TryRespondAsync(stream, false, null, Loc.T("Str.ErrInvalidHeader"), token).ConfigureAwait(false);
                    return;
                }

                if (header is null || header.Size < 0)
                {
                    responded = await TryRespondAsync(stream, false, null, Loc.T("Str.ErrInvalidRequest"), token).ConfigureAwait(false);
                    return;
                }

                var type = header.Type?.Trim() ?? string.Empty;
                var isText = type.Length == 0 || string.Equals(type, "text", StringComparison.OrdinalIgnoreCase);
                var isFolder = !isText && string.Equals(type, "dir", StringComparison.OrdinalIgnoreCase);
                var sender = string.IsNullOrWhiteSpace(header.Sender) ? Loc.T("Str.UnknownDevice") : header.Sender;
                var senderId = string.IsNullOrWhiteSpace(header.SenderId) ? "name:" + sender : header.SenderId;

                if (isText)
                {
                    if (header.Size > Protocol.MaxTextBytes)
                        throw new InvalidOperationException(Loc.T("Str.ErrTextTooLong"));

                    var buffer = new byte[header.Size];
                    if (!await StreamUtil.ReadExactAsync(stream, buffer, token).ConfigureAwait(false))
                        throw new IOException(Loc.T("Str.ErrConnectionLost"));

                    var text = Encoding.UTF8.GetString(buffer);
                    started = new ReceiveStarted(transferId, senderId, sender, null, header.Size, true);
                    ReceiveStarted?.Invoke(started);
                    ReceiveCompleted?.Invoke(new ReceiveCompleted(transferId, senderId, sender, null, header.Size, null, text, true, null));
                    responded = await TryRespondAsync(stream, true, null, null, token).ConfigureAwait(false);
                }
                else if (isFolder)
                {
                    var folderName = StreamUtil.SanitizeFileName(header.FileName);
                    var directory = ReceiveDirectory;
                    Directory.CreateDirectory(directory);
                    var targetDirectory = StreamUtil.GetUniqueDirectory(directory, folderName);
                    Directory.CreateDirectory(targetDirectory);

                    started = new ReceiveStarted(transferId, senderId, sender, folderName, header.Size, false, true);
                    ReceiveStarted?.Invoke(started);

                    long received = 0;
                    while (true)
                    {
                        // 条目头：[路径长度 int32]（0 = 结束）
                        var pathLength = await StreamUtil.ReadInt32Async(stream, token).ConfigureAwait(false);
                        if (pathLength is null)
                            throw new IOException(Loc.T("Str.ErrConnectionLost"));

                        if (pathLength.Value == Protocol.FolderStreamEnd)
                            break;

                        if (pathLength.Value < 0 || pathLength.Value > Protocol.MaxFolderPathBytes)
                            throw new InvalidDataException(Loc.T("Str.ErrInvalidFolder"));

                        var pathBytes = new byte[pathLength.Value];
                        if (!await StreamUtil.ReadExactAsync(stream, pathBytes, token).ConfigureAwait(false))
                            throw new IOException(Loc.T("Str.ErrConnectionLost"));

                        var relativePath = StreamUtil.SanitizeRelativePath(Encoding.UTF8.GetString(pathBytes));
                        if (relativePath is null)
                            throw new InvalidDataException(Loc.T("Str.ErrInvalidFolder"));

                        var entrySize = await StreamUtil.ReadInt64Async(stream, token).ConfigureAwait(false);
                        if (entrySize is null)
                            throw new IOException(Loc.T("Str.ErrConnectionLost"));

                        var destination = Path.Combine(targetDirectory, relativePath);

                        // -1 = 空目录标记
                        if (entrySize.Value == Protocol.FolderEntryDirectory)
                        {
                            Directory.CreateDirectory(destination);
                            continue;
                        }

                        if (entrySize.Value < 0)
                            throw new InvalidDataException(Loc.T("Str.ErrInvalidFolder"));

                        var parent = Path.GetDirectoryName(destination);
                        if (!string.IsNullOrEmpty(parent))
                            Directory.CreateDirectory(parent);

                        await using (var file = new FileStream(
                            destination,
                            FileMode.Create,
                            FileAccess.Write,
                            FileShare.None,
                            Protocol.CopyBufferSize,
                            FileOptions.Asynchronous | FileOptions.SequentialScan))
                        {
                            var baseOffset = received;
                            var copied = await StreamUtil.CopyAsync(
                                stream,
                                file,
                                entrySize.Value,
                                done => ReceiveProgress?.Invoke(new ReceiveProgress(transferId, baseOffset + done, header.Size)),
                                token).ConfigureAwait(false);

                            if (copied < entrySize.Value)
                                throw new IOException(Loc.F("Str.ErrIncompleteFile", copied, entrySize.Value));

                            received += copied;
                        }
                    }

                    ReceiveCompleted?.Invoke(new ReceiveCompleted(
                        transferId, senderId, sender, folderName, received, targetDirectory, null, false, null, true));
                    responded = await TryRespondAsync(stream, true, targetDirectory, null, token).ConfigureAwait(false);
                }
                else
                {
                    var fileName = StreamUtil.SanitizeFileName(header.FileName);
                    var directory = ReceiveDirectory;
                    Directory.CreateDirectory(directory);
                    var targetPath = StreamUtil.GetUniquePath(directory, fileName);

                    started = new ReceiveStarted(transferId, senderId, sender, fileName, header.Size, false);
                    ReceiveStarted?.Invoke(started);

                    long copied;
                    await using (var file = new FileStream(
                        targetPath,
                        FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None,
                        Protocol.CopyBufferSize,
                        FileOptions.Asynchronous | FileOptions.SequentialScan))
                    {
                        copied = await StreamUtil.CopyAsync(
                            stream,
                            file,
                            header.Size,
                            received => ReceiveProgress?.Invoke(new ReceiveProgress(transferId, received, header.Size)),
                            token).ConfigureAwait(false);
                    }

                    if (copied < header.Size)
                        throw new IOException(Loc.F("Str.ErrIncompleteFile", copied, header.Size));

                    ReceiveCompleted?.Invoke(new ReceiveCompleted(transferId, senderId, sender, fileName, copied, targetPath, null, false, null));
                    responded = await TryRespondAsync(stream, true, targetPath, null, token).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                if (started is not null)
                {
                    ReceiveCompleted?.Invoke(new ReceiveCompleted(
                        transferId, started.SenderId, started.Sender, started.FileName, 0, null, null,
                        started.IsText, ex.Message, started.IsFolder));
                }

                if (!responded)
                {
                    await TryRespondAsync(stream, false, null, ex.Message, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task<bool> TryRespondAsync(Stream stream, bool ok, string? savedPath, string? error, CancellationToken ct)
    {
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(
                new TransferResponse { Ok = ok, SavedPath = savedPath, Error = error }, ProtocolJsonContext.Default.TransferResponse);
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
            await stream.WriteAsync(new byte[] { (byte)'\n' }, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cts.Cancel();
        try
        {
            _listener?.Stop();
        }
        catch
        {
            // 忽略关闭时的异常。
        }

        _listener = null;
        _cts.Dispose();
    }
}
