using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using paradrop.Models;

namespace paradrop.Services;

/// <summary>
/// 通信历史的持久化存储：最多保留 <see cref="MaxRecords"/> 条，按时间倒序保存。
/// </summary>
public sealed class HistoryStore
{
    public const int MaxRecords = 100;

    private readonly object _gate = new();
    private readonly List<HistoryRecord> _records = new();

    public HistoryStore()
    {
        Load();
    }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Paradrop", "history.json");

    /// <summary>全部记录，最新在前。</summary>
    public IReadOnlyList<HistoryRecord> All
    {
        get
        {
            lock (_gate)
                return _records.ToList();
        }
    }

    /// <summary>某台设备最近的记录，按时间正序返回（用于填充会话）。</summary>
    public IReadOnlyList<HistoryRecord> GetForPeer(string peerId, int max)
    {
        lock (_gate)
        {
            var latest = _records
                .Where(r => string.Equals(r.PeerId, peerId, StringComparison.Ordinal))
                .Take(Math.Max(0, max))
                .ToList();

            latest.Reverse();
            return latest;
        }
    }

    public void Add(HistoryRecord record)
    {
        if (string.IsNullOrEmpty(record.Id))
            record.Id = Guid.NewGuid().ToString("N");

        lock (_gate)
        {
            _records.Insert(0, record);
            if (_records.Count > MaxRecords)
                _records.RemoveRange(MaxRecords, _records.Count - MaxRecords);

            SaveLocked();
        }
    }

    public void Remove(IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids, StringComparer.Ordinal);
        if (set.Count == 0)
            return;

        lock (_gate)
        {
            _records.RemoveAll(r => set.Contains(r.Id));
            SaveLocked();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return;

            var json = File.ReadAllText(FilePath);
            var file = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.HistoryFile);
            if (file?.Records is null)
                return;

            _records.AddRange(file.Records
                .Where(r => !string.IsNullOrEmpty(r.Id))
                .OrderByDescending(r => r.TimestampUtc)
                .Take(MaxRecords));
        }
        catch
        {
            // 历史文件损坏时从空记录开始，不影响程序运行。
        }
    }

    private void SaveLocked()
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);

            var file = new HistoryFile { Records = _records.ToList() };
            File.WriteAllText(FilePath, JsonSerializer.Serialize(file, ConfigJsonContext.Default.HistoryFile));
        }
        catch
        {
            // 保存失败不影响当前会话。
        }
    }
}
