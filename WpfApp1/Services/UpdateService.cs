using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace WpfApp1.Services;

/// <summary>
/// 读取 GitHub 最新正式版、比较版本。包下载和安装由 UpdateInstaller 处理。
/// 所有异常在本类型内部收敛并写日志，绝不把未观察异常抛给 App.TaskScheduler_UnobservedTaskException。
/// </summary>
public static class UpdateService
{
    private static readonly HttpClient HttpClient = CreateClient();
    private static readonly SemaphoreSlim CheckGate = new(1, 1);
    private static readonly object StateSync = new();
    private static UpdateCheckResult? _lastResult;

    /// <summary>检查完成通知。事件可能在后台线程触发，订阅方须自行封送到 UI 线程。</summary>
    public static event EventHandler<UpdateCheckResult>? CheckCompleted;

    public static UpdateCheckResult? LastResult
    {
        get
        {
            lock (StateSync) return _lastResult;
        }
    }

    public static async Task<UpdateCheckResult> CheckAsync(bool manual, CancellationToken cancellationToken = default)
    {
        if (!await CheckGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return new UpdateCheckResult
            {
                Status = UpdateCheckStatus.Failed,
                Message = "正在检查更新，请稍候。"
            };
        }

        try
        {
            var settings = UpdateSettingsService.Load();
            if (!manual && !settings.AutoCheck)
            {
                return Finish(new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.Disabled,
                    Message = "自动检查更新已关闭。"
                }, notify: false);
            }

            using var response = await HttpClient.GetAsync(VersionInfo.LatestReleaseApi, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize<ReleaseInfo>(json, UpdateJson.Options)
                          ?? throw new InvalidDataException("GitHub 返回的版本信息为空。");
            settings = UpdateSettingsService.Load();
            var result = Evaluate(release, settings, VersionInfo.CurrentVersion);

            settings.LastCheckedAt = DateTimeOffset.Now;
            UpdateSettingsService.Save(settings);
            UpdateLogger.Info($"检查更新：{result.Status} · {result.Message}");
            return Finish(result, notify: true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var result = Failed("连接 GitHub 超时（10 秒），请稍后重试。");
            UpdateLogger.Warn(result.Message);
            return Finish(result, notify: true);
        }
        catch (OperationCanceledException)
        {
            return Finish(Failed("检查已取消。"), notify: false);
        }
        catch (Exception ex)
        {
            var result = Failed(Describe(ex));
            UpdateLogger.Warn($"检查更新失败：{ex.GetType().Name} · {ex.Message}");
            return Finish(result, notify: true);
        }
        finally
        {
            CheckGate.Release();
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"CCToolbox/{VersionInfo.DisplayVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return client;
    }

    internal static UpdateCheckResult Evaluate(ReleaseInfo release, UpdateSettings settings, Version current)
    {
        if (release.Draft || release.Prerelease || string.IsNullOrWhiteSpace(release.Tag) ||
            !Version.TryParse(release.Version, out var latest) || latest.Build < 0 ||
            latest.Revision >= 0 || latest.ToString(3) != release.Version)
            return Failed("GitHub 未返回有效的正式版本号。");

        if (latest <= current)
        {
            return new UpdateCheckResult
            {
                Status = UpdateCheckStatus.UpToDate,
                Release = release,
                Message = $"当前 v{current} 已是最新版本。"
            };
        }

        if (settings.SkippedVersion == release.Version)
        {
            return new UpdateCheckResult
            {
                Status = UpdateCheckStatus.UpToDate,
                Release = release,
                Message = $"已跳过 v{release.Version}。"
            };
        }

        return new UpdateCheckResult
        {
            Status = UpdateCheckStatus.Available,
            Release = release,
            Message = $"发现新版本 v{release.Version}。"
        };
    }

    private static UpdateCheckResult Failed(string message) =>
        new() { Status = UpdateCheckStatus.Failed, Message = message };

    private static UpdateCheckResult Finish(UpdateCheckResult result, bool notify)
    {
        lock (StateSync) _lastResult = result;
        if (notify) CheckCompleted?.Invoke(null, result);
        return result;
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "GitHub 上未找到已发布的正式版本。",
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } =>
            "GitHub 暂时限制了本次请求，请稍后重试。",
        HttpRequestException { StatusCode: { } status } => $"GitHub 返回 HTTP {(int)status}，请稍后重试。",
        HttpRequestException => "无法连接 GitHub，请检查网络后重试。",
        JsonException => "GitHub 返回的版本信息格式不正确。",
        _ => $"检查更新失败：{ex.Message}"
    };
}
