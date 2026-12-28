using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace WpfApp1.Services;

internal static class UpdateInstaller
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(5) };

    // 仅单文件版可原地替换。调试版或缺少可信校验信息时只打开发布页。
    public static bool CanInstall(ReleaseInfo release) =>
#pragma warning disable IL3000 // 单文件发布时 Location 为空，正是这里需要的判断。
        typeof(UpdateInstaller).Assembly.Location.Length == 0 &&
#pragma warning restore IL3000
        Environment.ProcessPath != null &&
        !release.Draft && !release.Prerelease &&
        Version.TryParse(release.Version, out var version) && version > VersionInfo.CurrentVersion &&
        version.Build >= 0 && release.Version == version.ToString(3) &&
        release.Package is { Size: > 0 and <= 536870912, Sha256: { Length: 64 } hash } package &&
        hash.All(Uri.IsHexDigit) &&
        package.Url == $"https://github.com/chenmo02/CCToolbox/releases/download/{release.Tag}/CCToolbox.exe";

    private static string Cache(ReleaseInfo release) =>
        Path.Combine(UpdateSettingsService.DataDirectory, "Updates", release.Package!.Sha256!);

    public static async Task DownloadAsync(ReleaseInfo release, IProgress<long> progress, CancellationToken token)
    {
        if (!CanInstall(release)) throw new InvalidDataException("此版本不支持自动安装。");
        var package = release.Package!;
        var directory = Directory.CreateDirectory(Cache(release)).FullName;
        var destination = Path.Combine(directory, "CCToolbox.new.exe");
        if (File.Exists(destination) && await VerifyAsync(destination, release, token)) return;

        var temp = Path.Combine(directory, Path.GetRandomFileName());
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var ct = timeout.Token;
        using var response = await Client.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var uri = response.RequestMessage!.RequestUri!;
        if (uri.Scheme != "https" || uri.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
            throw new InvalidDataException("下载地址不属于 GitHub 发布服务。");
        if (response.Content.Headers.ContentLength is long length && length != package.Size)
            throw new InvalidDataException("更新包大小与 GitHub 标注的大小不符。");

        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                byte[] buffer = new byte[81920];
                long received = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, ct)) > 0)
                {
                    received += count;
                    if (received > package.Size) throw new InvalidDataException("更新包超出 GitHub 标注的大小。");
                    await output.WriteAsync(buffer.AsMemory(0, count), ct);
                    progress.Report(received);
                }
            }
            if (!await VerifyAsync(temp, release, ct))
                throw new InvalidDataException("更新包大小、SHA-256 或版本校验失败。");
            ct.ThrowIfCancellationRequested();
            File.Move(temp, destination, true);
        }
        finally { File.Delete(temp); }
    }

    private static async Task<bool> VerifyAsync(string path, ReleaseInfo release, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length != release.Package!.Size) return false;
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        var info = FileVersionInfo.GetVersionInfo(path);
        return hash.Equals(release.Package.Sha256, StringComparison.OrdinalIgnoreCase)
            && info.ProductName == VersionInfo.ProductId && info.FileVersion == release.Version + ".0";
    }

    public static void Start(ReleaseInfo release)
    {
        if (!CanInstall(release)) throw new InvalidDataException("此版本不支持自动安装。");
        var target = Environment.ProcessPath!;
        // 在退出前确认当前目录可写，避免只读目录导致程序白白退出。
        using (new FileStream(Path.Combine(Path.GetDirectoryName(target)!, Path.GetRandomFileName()),
                              FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }

        var directory = Cache(release);
        const string name = "CCToolbox.Updater.exe";
        var helper = Path.Combine(directory, name);
        using var resource = typeof(UpdateInstaller).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException("找不到内嵌更新器。");
        using (var file = File.Create(helper)) resource.CopyTo(file);
        using var process = Process.Start(new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            WorkingDirectory = directory,
            ArgumentList = { Environment.ProcessId.ToString(), target, release.Version, release.Package!.Sha256! }
        }) ?? throw new IOException("更新器未能启动。");
    }
}
