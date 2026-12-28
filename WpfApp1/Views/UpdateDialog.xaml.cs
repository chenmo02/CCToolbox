using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using WpfApp1.Services;

namespace WpfApp1.Views;

public partial class UpdateDialog : Window
{
    private readonly ReleaseInfo _release;
    private CancellationTokenSource? _download;
    private bool _manualDownload;
    private bool _ready;

    public UpdateDialog(UpdateCheckResult result)
    {
        InitializeComponent();
        _release = result.Release!;
        TxtVersion.Text = $"v{_release.Version}";
        TxtSubTitle.Text = $"当前版本 {VersionInfo.DisplayVersion}";
        if (_release.Package is { Size: > 0 } package)
            TxtSubTitle.Text += $"   |   {package.Size / 1048576d:F1} MB";
        TxtDate.Text = _release.PublishedAt?.ToLocalTime().ToString("yyyy-MM-dd");
        TxtNotes.Text = string.IsNullOrWhiteSpace(_release.Body) ? "本次更新未提供说明。" : _release.Body.Trim();
        _manualDownload = !UpdateInstaller.CanInstall(_release);
        ShowPrompt();
        Closed += (_, _) => _download?.Cancel();
    }

    private void ShowPrompt()
    {
        TxtTitle.Text = "发现新版本";
        Notes.Visibility = BtnDownload.Visibility = Visibility.Visible;
        ProgressPanel.Visibility = Visibility.Collapsed;
        BtnSkip.Visibility = Visibility.Visible;
        BtnLater.Content = "稍后提醒";
        ActionLabel.Text = _manualDownload ? "前往下载" : "立即更新";
        DownloadIcon.Visibility = _manualDownload ? Visibility.Collapsed : Visibility.Visible;
    }

    public static async Task CheckAndShowAsync(bool manual)
    {
        var check = await Task.Run(() => UpdateService.CheckAsync(manual));
        var app = Application.Current;
        if (app?.MainWindow?.IsVisible != true || app.Dispatcher.HasShutdownStarted) return;

        if (check.Status == UpdateCheckStatus.Available)
        {
            if (app.Windows.OfType<UpdateDialog>().Any()) return;
            if (!manual && !UpdateSettingsService.Load().AutoCheck) return;
            var owner = app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible) ?? app.MainWindow;
            new UpdateDialog(check) { Owner = owner }.ShowDialog();
        }
        else if (manual)
        {
            AppMessageBox.Show(check.Message, "检查更新");
        }
    }

    private async void BtnDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_manualDownload)
        {
            try { Process.Start(new ProcessStartInfo(VersionInfo.DefaultDownloadUrl) { UseShellExecute = true }); }
            catch (Exception ex) { AppMessageBox.Show(ex.Message, "无法打开下载页面"); }
            return;
        }

        try
        {
            if (_ready)
            {
                UpdateInstaller.Start(_release);
                Application.Current.Shutdown();
                return;
            }

            _download = new CancellationTokenSource();
            var token = _download.Token;
            Notes.Visibility = BtnSkip.Visibility = BtnDownload.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;
            BtnLater.Content = "取消下载";
            TxtTitle.Text = "正在更新";
            TxtProgress.Text = "正在准备下载…";
            DownloadProgress.Value = 0;
            var watch = Stopwatch.StartNew();
            long size = _release.Package!.Size;
            var progress = new Progress<long>(bytes =>
            {
                if (_download == null || token.IsCancellationRequested || _ready) return;
                DownloadProgress.Value = bytes * 100d / size;
                var mb = bytes / 1048576d;
                TxtProgress.Text = bytes == size ? "正在校验更新包…"
                    : $"{DownloadProgress.Value:F0}%    {mb:F1} / {size / 1048576d:F1} MB    {mb / Math.Max(0.1, watch.Elapsed.TotalSeconds):F1} MB/s";
            });
            await Task.Run(() => UpdateInstaller.DownloadAsync(_release, progress, token), token);
            token.ThrowIfCancellationRequested();
            _ready = true;
            TxtTitle.Text = "准备安装";
            DownloadProgress.Value = 100;
            TxtProgress.Text = "下载校验完成。重启前请保存正在处理的文件。";
            BtnLater.Content = "稍后安装";
            ActionLabel.Text = "重启并更新";
            DownloadIcon.Visibility = Visibility.Collapsed;
            BtnDownload.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) when (_download?.IsCancellationRequested == true)
        {
            ShowPrompt();
        }
        catch (Exception ex)
        {
            UpdateLogger.Warn($"更新失败：{ex.Message}");
            _manualDownload = true;
            ShowPrompt();
            if (IsVisible) AppMessageBox.Show($"{ex.Message}\n可点击「前往下载」手动更新。", "更新失败");
        }
        finally
        {
            _download?.Dispose();
            _download = null;
        }
    }

    private void BtnSkip_Click(object sender, RoutedEventArgs e)
    {
        var settings = UpdateSettingsService.Load();
        settings.SkippedVersion = _release.Version;
        UpdateSettingsService.Save(settings);
        UpdateLogger.Info($"跳过版本 v{settings.SkippedVersion}");
        Close();
    }

    private void BtnLater_Click(object sender, RoutedEventArgs e)
    {
        if (_download != null) _download.Cancel();
        else Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        BtnLater_Click(sender, e);
    }
}
