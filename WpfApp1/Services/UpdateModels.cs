using System.Text.Json;
using System.Text.Json.Serialization;

namespace WpfApp1.Services;

public sealed class ReleaseInfo
{
    [JsonPropertyName("tag_name")]
    public string Tag { get; init; } = "";

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; init; }

    public bool Draft { get; init; }
    public bool Prerelease { get; init; }
    public string? Body { get; init; }
    public List<ReleaseAsset>? Assets { get; init; }

    public string Version => Tag.StartsWith('v') || Tag.StartsWith('V') ? Tag[1..] : Tag;
    public ReleaseAsset? Package => Assets?.FirstOrDefault(asset => asset.Name == "CCToolbox.exe");
}

public sealed class ReleaseAsset
{
    public string? Name { get; init; }
    public long Size { get; init; }
    public string? Digest { get; init; }

    [JsonPropertyName("browser_download_url")]
    public string? Url { get; init; }

    public string? Sha256 => Digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true
        ? Digest[7..] : null;
}

/// <summary>更新相关用户设置，独立于 settings.json 存储。</summary>
public sealed class UpdateSettings
{
    public bool AutoCheck { get; set; } = true;
    public string? SkippedVersion { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
}

public enum UpdateCheckStatus
{
    UpToDate,
    Available,
    Failed,
    Disabled
}

public sealed class UpdateCheckResult
{
    public UpdateCheckStatus Status { get; set; }
    public ReleaseInfo? Release { get; set; }
    public string Message { get; set; } = string.Empty;
}

internal static class UpdateJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };
}
