using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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

    /// <summary>
    /// 发送整个文件夹：先发一行目录头（<c>type=dir</c>），再按
    /// <c>[路径长度 int32][相对路径 UTF8][文件大小 int64][内容]</c> 的顺序流式发送每个条目，
    /// 以「路径长度 = 0」结束。大小为 -1 的条目表示一个空目录。
    /// </summary>
    public static async Task<SendOutcome> SendFolderAsync(
        Peer peer,
        string path,
        string senderName,
        string senderId,
        Action<long>? totalSize,
        Action<double>? progress,
        CancellationToken ct)
    {
        var root = new DirectoryInfo(path);
        if (!root.Exists)
            return new SendOutcome(false, null, Loc.T("Str.ErrFolderNotFound"));

        var plan = FolderPlan.Create(root);
        totalSize?.Invoke(plan.TotalBytes);

        using var client = await ConnectAsync(peer, ct).ConfigureAwait(false);
        await using var stream = client.GetStream();

        await WriteHeaderAsync(stream, new TransferHeader
        {
            Type = "dir",
            Sender = senderName,
            SenderId = senderId,
            FileName = root.Name,
            Size = plan.TotalBytes,
        }, ct).ConfigureAwait(false);

        // 先发空目录，保证接收端能还原目录结构
        foreach (var directory in plan.EmptyDirectories)
        {
            var directoryBytes = Encoding.UTF8.GetBytes(directory);
            await StreamUtil.WriteInt32Async(stream, directoryBytes.Length, ct).ConfigureAwait(false);
            await stream.WriteAsync(directoryBytes, ct).ConfigureAwait(false);
            await StreamUtil.WriteInt64Async(stream, Protocol.FolderEntryDirectory, ct).ConfigureAwait(false);
        }

        long sent = 0;
        foreach (var (relativePath, file) in plan.Files)
        {
            var pathBytes = Encoding.UTF8.GetBytes(relativePath);
            await StreamUtil.WriteInt32Async(stream, pathBytes.Length, ct).ConfigureAwait(false);
            await stream.WriteAsync(pathBytes, ct).ConfigureAwait(false);
            await StreamUtil.WriteInt64Async(stream, file.Length, ct).ConfigureAwait(false);

            await using var source = new FileStream(
                file.FullName,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                Protocol.CopyBufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var total = plan.TotalBytes;
            var baseOffset = sent;
            sent += await StreamUtil.CopyAsync(
                source,
                stream,
                file.Length,
                copied => progress?.Invoke(total <= 0 ? 1 : Math.Clamp((double)(baseOffset + copied) / total, 0, 1)),
                ct).ConfigureAwait(false);
        }

        // 结束标记
        await StreamUtil.WriteInt32Async(stream, Protocol.FolderStreamEnd, ct).ConfigureAwait(false);
        progress?.Invoke(1);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        return await ReadResponseAsync(stream, ct).ConfigureAwait(false);
    }

    /// <summary>文件夹的发送计划：文件列表（相对路径 + 文件信息）、空目录、总字节数。</summary>
    private sealed class FolderPlan
    {
        private FolderPlan(List<(string RelativePath, FileInfo File)> files, List<string> emptyDirectories)
        {
            Files = files;
            EmptyDirectories = emptyDirectories;
            TotalBytes = files.Sum(f => f.File.Length);
        }

        public List<(string RelativePath, FileInfo File)> Files { get; }

        public List<string> EmptyDirectories { get; }

        public long TotalBytes { get; }

        /// <summary>递归枚举目录，跳过符号链接 / 联接点以避免循环与重复计入。</summary>
        public static FolderPlan Create(DirectoryInfo root)
        {
            var files = new List<(string, FileInfo)>();
            var directories = new List<string>();

            void Walk(DirectoryInfo directory, string relative)
            {
                foreach (var file in directory.EnumerateFiles())
                {
                    var path = relative.Length == 0 ? file.Name : relative + "/" + file.Name;
                    files.Add((path, file));
                }

                foreach (var sub in directory.EnumerateDirectories())
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;

                    var subRelative = relative.Length == 0 ? sub.Name : relative + "/" + sub.Name;
                    directories.Add(subRelative);
                    Walk(sub, subRelative);
                }
            }

            Walk(root, "");

            // 没有任何下级文件 / 子目录的目录需要单独发送，否则接收端无法还原
            var emptyDirectories = directories
                .Where(directory => !directories.Any(other =>
                    other.Length > directory.Length + 1 &&
                    other.StartsWith(directory + "/", StringComparison.Ordinal)))
                .Where(directory => !files.Any(f => f.Item1.StartsWith(directory + "/", StringComparison.Ordinal)))
                .ToList();

            return new FolderPlan(files, emptyDirectories);
        }
    }

    /// <summary>
    /// 连接对端。同一设备可能有多块网卡（有线 + Wi-Fi），按候选地址逐个尝试；
    /// 成功一次后记下该地址（<see cref="Peer.LastGoodIp"/>），下次优先使用。
    /// </summary>
    private static async Task<TcpClient> ConnectAsync(Peer peer, CancellationToken ct)
    {
        var candidates = peer.CandidateAddresses();
        if (candidates.Count == 0)
            candidates = new[] { peer.Ip };

        Exception? lastError = null;
        foreach (var ip in candidates)
        {
            var client = new TcpClient();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(candidates.Count > 1 ? 5 : 10));
                await client.ConnectAsync(ip, peer.Port, timeout.Token).ConfigureAwait(false);
                client.NoDelay = true;
                peer.LastGoodIp = ip;
                return client;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                client.Dispose();
                lastError = new TimeoutException(Loc.F("Str.ErrConnectTimeout", ip, peer.Port));
            }
            catch (Exception ex)
            {
                client.Dispose();
                lastError = ex;
            }
        }

        throw lastError ?? new TimeoutException(Loc.F("Str.ErrConnectTimeout", peer.Ip, peer.Port));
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
