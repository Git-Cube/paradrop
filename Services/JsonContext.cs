using System.Text.Json.Serialization;
using paradrop.Models;

namespace paradrop.Services;

/// <summary>
/// 传输协议用到的 JSON 类型元数据（源生成，裁剪安全）。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BeaconMessage))]
[JsonSerializable(typeof(TransferHeader))]
[JsonSerializable(typeof(TransferResponse))]
internal sealed partial class ProtocolJsonContext : JsonSerializerContext;

/// <summary>配置文件用到的 JSON 类型元数据，保持与旧版一致的属性名与缩进格式。</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppConfig))]
[JsonSerializable(typeof(HistoryFile))]
internal sealed partial class ConfigJsonContext : JsonSerializerContext;
