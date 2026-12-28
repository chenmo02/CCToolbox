using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length != 4 || !int.TryParse(args[0], out int pid) ||
            !Version.TryParse(args[2], out Version version) || args[3].Length != 64)
            return 1;

        string target = args[1];
        string stage = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string backup = stage + ".bak";
        bool replaced = false;
        try
        {
            try
            {
                using (var parent = Process.GetProcessById(pid))
                {
                    if (!parent.WaitForExit(30000))
                        throw new IOException("原程序尚未退出，请关闭后重试。");
                }
            }
            catch (ArgumentException) { } // 主进程可能已经退出。

            var old = FileVersionInfo.GetVersionInfo(target);
            if (old.ProductName != "CCToolbox" || Version.Parse(old.FileVersion) >= version)
                throw new InvalidDataException("当前程序或版本已变化，请重新检查更新。");

            string package = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "CCToolbox.new.exe");
            File.Copy(package, stage);
            using (var sha = SHA256.Create())
            using (var input = File.OpenRead(stage))
            {
                string hash = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                var info = FileVersionInfo.GetVersionInfo(stage);
                if (!hash.Equals(args[3], StringComparison.OrdinalIgnoreCase) ||
                    info.ProductName != "CCToolbox" || info.FileVersion != version + ".0")
                    throw new InvalidDataException("更新包校验失败。");
            }

            // 在目标所在卷原子替换，保留备份，直到新程序首次显示主窗口。
            File.Replace(stage, target, backup);
            replaced = true;
            string signal = "CCToolbox.Ready." + Guid.NewGuid().ToString("N");
            using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, signal))
            using (var app = Start(target, signal))
            {
                for (int i = 0; !ready.WaitOne(200); i++)
                {
                    if (app.HasExited && !ready.WaitOne(0))
                        throw new IOException("新版在主窗口显示前退出。");
                    if (i >= 149) return 0; // 不终止仍在启动的进程，保留备份。
                }
            }
            TryDelete(backup);
            TryDelete(package);
            return 0;
        }
        catch (Exception ex)
        {
            string message = ex.Message;
            if (replaced)
            {
                try
                {
                    File.Replace(backup, target, null);
                    using (Start(target)) { }
                    message += "\n已恢复旧版本。";
                }
                catch (Exception rollback)
                {
                    message += "\n恢复或启动旧版失败：" + rollback.Message + "\n备份路径：" + backup;
                }
            }
            MessageBox.Show(message, "CC 实施工具箱更新失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        finally { TryDelete(stage); }
    }

    private static Process Start(string path, string signal = null)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) };
        if (signal != null) info.EnvironmentVariables["CCTOOLBOX_UPDATE_READY"] = signal;
        return Process.Start(info);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
