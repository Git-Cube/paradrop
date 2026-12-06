using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace paradrop.Services;

internal static class StreamUtil
{
    /// <summary>读取恰好 <paramref name="buffer"/>.Length 字节；连接提前关闭时返回 false。</summary>
    public static async Task<bool> ReadExactAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], ct).ConfigureAwait(false);
            if (read == 0)
                return false;
            offset += read;
        }

        return true;
    }

    /// <summary>读取以 '\n' 结尾的一行（UTF-8），返回时不含换行符。流结束时返回已读取内容或 null。</summary>
    public static async Task<string?> ReadLineAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[Math.Min(maxBytes, 4096)];
        var length = 0;
        var single = new byte[1];

        while (true)
        {
            var read = await stream.ReadAsync(single.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0)
                return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : null;

            if (single[0] == (byte)'\n')
                return Encoding.UTF8.GetString(buffer, 0, length);

            if (single[0] == (byte)'\r')
                continue;

            if (length >= maxBytes)
                throw new InvalidDataException(Loc.T("Str.ErrHeaderTooLong"));

            if (length == buffer.Length)
                Array.Resize(ref buffer, Math.Min(maxBytes, buffer.Length * 2));

            buffer[length++] = single[0];
        }
    }

    /// <summary>把源流复制到目标流，最多复制 <paramref name="maxBytes"/> 字节，并按节流后的进度回调。</summary>
    public static async Task<long> CopyAsync(Stream source, Stream destination, long maxBytes, Action<long>? report, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(Protocol.CopyBufferSize);
        try
        {
            long total = 0;
            var sw = Stopwatch.StartNew();

            while (total < maxBytes)
            {
                var toRead = (int)Math.Min(buffer.Length, maxBytes - total);
                var read = await source.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
                if (read <= 0)
                    break;

                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                total += read;

                if (report is not null && (sw.ElapsedMilliseconds >= 100 || total >= maxBytes))
                {
                    sw.Restart();
                    report(total);
                }
            }

            return total;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>把对端传来的文件名清洗为安全的本地文件名。</summary>
    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Loc.T("Str.UnnamedFile");

        var fileName = Path.GetFileName(name.Trim());
        foreach (var invalid in Path.GetInvalidFileNameChars())
            fileName = fileName.Replace(invalid, '_');

        fileName = fileName.Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(fileName))
            return Loc.T("Str.UnnamedFile");

        if (fileName.Length > 200)
        {
            var extension = Path.GetExtension(fileName);
            var stem = Path.GetFileNameWithoutExtension(fileName);
            if (stem.Length > 180)
                stem = stem[..180];
            fileName = stem + extension;
        }

        return fileName;
    }

    /// <summary>若同名文件已存在，则生成 "名称 (1).扩展名" 形式的唯一路径。</summary>
    public static string GetUniquePath(string directory, string fileName)
    {
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
            return path;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(directory, $"{stem} ({i}){extension}");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    /// <summary>若同名目录已存在，则生成 "名称 (1)" 形式的唯一目录路径。</summary>
    public static string GetUniqueDirectory(string parent, string name)
    {
        var path = Path.Combine(parent, name);
        if (!Directory.Exists(path))
            return path;

        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(parent, $"{name} ({i})");
            if (!Directory.Exists(candidate))
                return candidate;
        }
    }

    /// <summary>
    /// 把对端传来的相对路径清洗为安全的本地相对路径；含 "." / ".." / 盘符等可疑片段时返回 null，
    /// 用于防止路径穿越。分隔符统一按 '/' 与 '\' 切分。
    /// </summary>
    public static string? SanitizeRelativePath(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return null;

        var segments = relative.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return null;

        var parts = new string[segments.Length];
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i].Trim();
            if (segment is "" or "." or "..")
                return null;
            if (segment.Contains(':'))
                return null;

            parts[i] = SanitizeFileName(segment);
        }

        return Path.Combine(parts);
    }

    // ---- 文件夹传输的分帧读写（统一小端序）----

    /// <summary>写入一个 int32（小端序）。</summary>
    public static async Task WriteInt32Async(Stream stream, int value, CancellationToken ct)
    {
        var buffer = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        await stream.WriteAsync(buffer, ct).ConfigureAwait(false);
    }

    /// <summary>写入一个 int64（小端序）。</summary>
    public static async Task WriteInt64Async(Stream stream, long value, CancellationToken ct)
    {
        var buffer = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
        await stream.WriteAsync(buffer, ct).ConfigureAwait(false);
    }

    /// <summary>读取一个 int32（小端序）；连接提前结束时返回 null。</summary>
    public static async Task<int?> ReadInt32Async(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[4];
        if (!await ReadExactAsync(stream, buffer, ct).ConfigureAwait(false))
            return null;
        return BinaryPrimitives.ReadInt32LittleEndian(buffer);
    }

    /// <summary>读取一个 int64（小端序）；连接提前结束时返回 null。</summary>
    public static async Task<long?> ReadInt64Async(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[8];
        if (!await ReadExactAsync(stream, buffer, ct).ConfigureAwait(false))
            return null;
        return BinaryPrimitives.ReadInt64LittleEndian(buffer);
    }
}
