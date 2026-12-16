using System;
using System.IO;
using System.Text.Json;

namespace paradrop.Services;

/// <summary>持久化到 %AppData%\Paradrop\settings.json 的配置。</summary>
public sealed class AppConfig
{
    public string DeviceName { get; set; } = Environment.MachineName;

    /// <summary>稳定的本机实例 ID（重启后保持不变），用于避免对方把自己当成新设备。</summary>
    public string DeviceId { get; set; } = "";

    public string ReceiveDirectory { get; set; } = DefaultReceiveDirectory;

    /// <summary>界面语言：zh / en。</summary>
    public string Language { get; set; } = "zh";

    /// <summary>主题：Default（跟随系统）/ Light / Dark。</summary>
    public string Theme { get; set; } = "Default";

    /// <summary>
    /// 通信所在的局域网（本机某块网卡的 IPv4）；空字符串表示自动（全部网卡）。
    /// 指定后只在该网卡的网段内发现与通信。
    /// </summary>
    public string NetworkInterface { get; set; } = "";

    public static string DefaultReceiveDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Paradrop");
}

public static class ConfigStore
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Paradrop", "settings.json");

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var config = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.AppConfig);
                if (config is not null)
                {
                    config.DeviceName = string.IsNullOrWhiteSpace(config.DeviceName)
                        ? Environment.MachineName
                        : config.DeviceName;
                    config.ReceiveDirectory = string.IsNullOrWhiteSpace(config.ReceiveDirectory)
                        ? AppConfig.DefaultReceiveDirectory
                        : config.ReceiveDirectory;
                    config.Language = Loc.Normalize(config.Language);
                    config.Theme = ThemeService.Normalize(config.Theme);
                    config.NetworkInterface = config.NetworkInterface?.Trim() ?? "";
                    EnsureDeviceId(config);
                    return config;
                }
            }
        }
        catch
        {
            // 配置损坏时回退到默认值。
        }

        var fallback = new AppConfig();
        EnsureDeviceId(fallback);
        return fallback;
    }

    private static void EnsureDeviceId(AppConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.DeviceId))
            return;

        config.DeviceId = Guid.NewGuid().ToString("N");
        Save(config);
    }

    public static void Save(AppConfig config)
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(config, ConfigJsonContext.Default.AppConfig));
        }
        catch
        {
            // 保存失败不影响功能。
        }
    }
}
