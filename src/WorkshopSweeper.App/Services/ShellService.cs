using System.Diagnostics;
using System.IO;

namespace WorkshopSweeper.App.Services;

public static class ShellService
{
    public static bool OpenFolder(string path, out string? error)
    {
        error = null;
        try
        {
            if (!Directory.Exists(path))
            {
                error = "文件夹已不存在，可能已被移动或删除。";
                return false;
            }

            var target = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var errors = new List<string>();

            // Preferred: ask the shell to "open" the folder (the same action as double-clicking
            // the folder in Explorer). On this machine this reliably hands off to the running
            // Explorer shell; launching explorer.exe directly from a WPF app only started a
            // windowless explorer process.
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = target,
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                errors.Add("ShellExecute: " + ex.Message);
            }

            // Fallback: launch explorer.exe explicitly.
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{target}\"",
                    UseShellExecute = true
                });
                return true;
            }
            catch (Exception ex)
            {
                errors.Add("explorer.exe: " + ex.Message);
            }

            error = "无法打开文件夹：" + string.Join("；", errors);
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
