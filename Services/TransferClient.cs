using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using paradrop.Models;

namespace paradrop.Services;

public sealed record SendOutcome(bool Success, string? SavedPath, string? Error);

/// <summary>发送端：把文本或文件推送到对端。</summary>
public static class TransferClient
{
    public static async Task<SendOutcome> SendTextAsync(
        Peer peer,
        string text,
        string senderName,
        string senderId,
        Action<double>? progress,
        CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(text);

        using var client = await ConnectAsync(peer, ct).ConfigureAwait(false);
        await using var stream = client.GetStream();

        await WriteHeaderAsync(stream, new TransferHeader
        {
            Type = "text",
            Sender = senderName,
            SenderId = senderId,
            Size = payload.Length,
        }, ct).ConfigureAwait(false);

        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        progress?.Invoke(1);

        return await ReadResponseAsync(stream, ct).ConfigureAwait(false);
    }

    public static async Task<SendOutcome> SendFileAsync(
        Peer peer,
        string path,
        string senderName,
        string senderId,
        Action<double>? progress,
        CancellationToken ct)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            return new SendOutcome(false, null, Loc.T("Str.ErrFileNotFound"));

        await using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            Protocol.CopyBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        using var client = await ConnectAsync(peer, ct).ConfigureAwait(false);
        await using var stream = client.GetStream();

        var size = file.Length;
        await WriteHeaderAsync(stream, new TransferHeader
        {
            Type = "file",
            Sender = senderName,
            SenderId = senderId,
            FileName = info.Name,
            Size = size,
        }, ct).ConfigureAwait(false);

        await StreamUtil.CopyAsync(
            file,
            stream,
            size,
            copied => progress?.Invoke(size <= 0 ? 1 : (double)copied / size),
            ct).ConfigureAwait(false);

        progress?.Invoke(1);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        return await ReadResponseAsync(stream, ct).ConfigureAwait(false);
    }

    private static async Task<TcpClient> ConnectAsync(Peer peer, CancellationToken ct)
    {
        var client = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await client.ConnectAsync(peer.Ip, peer.Port, timeout.Token).ConfigureAwait(false);
            client.NoDelay = true;
            return client;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException(Loc.F("Str.ErrConnectTimeout", peer.Ip, peer.Port));
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task WriteHeaderAsync(Stream stream, TransferHeader header, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Protocol.Magic), ct).ConfigureAwait(false);
        await stream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(header, ProtocolJsonContext.Default.TransferHeader), ct).ConfigureAwait(false);
        await stream.WriteAsync(new byte[] { (byte)'\n' }, ct).ConfigureAwait(false);
    }

    private static async Task<SendOutcome> ReadResponseAsync(Stream stream, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));

        var line = await StreamUtil.ReadLineAsync(stream, 16 * 1024, timeout.Token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line))
            return new SendOutcome(true, null, null);

        TransferResponse? response;
        try
        {
            response = JsonSerializer.Deserialize(line, ProtocolJsonContext.Default.TransferResponse);
        }
        catch (JsonException)
        {
            return new SendOutcome(true, null, null);
        }

        return response is null
            ? new SendOutcome(true, null, null)
            : new SendOutcome(response.Ok, response.SavedPath, response.Error);
    }
}
