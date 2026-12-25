using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using WorkshopSweeper.Core.Models;
using WorkshopSweeper.Core.Services;

namespace WorkshopSweeper.App.Services;

public sealed record RecycleItemResult(OrphanMod Item, bool Success, bool AlreadyGone, string? Error);

public sealed record RecycleBatchResult(IReadOnlyList<RecycleItemResult> Results)
{
    public int SuccessCount => Results.Count(r => r.Success);
    public int FailureCount => Results.Count(r => !r.Success);
    public bool AllSucceeded => FailureCount == 0;
}

/// <summary>
/// Moves folders to the Windows Recycle Bin through the shell-backed Visual Basic
/// <see cref="FileSystem.DeleteDirectory(string, UIOption, RecycleOption, UICancelOption)"/>
/// helper. This is the same SHFileOperation path Explorer uses and was verified to land folders
/// in the real Recycle Bin on this machine; the raw IFileOperation/FOFX_RECYCLEONDELETE call
/// could fall back to a permanent delete in some environments.
///
/// Every target is validated again immediately before deletion. A tiny sentinel directory is
/// recycled first and checked for new $I/$R metadata in this user's Recycle Bin; targets are
/// only touched if the sentinel really landed in the bin. The batch runs on a dedicated STA
/// thread so the WPF UI stays responsive.
/// </summary>
public static class RecycleBinService
{
    private const string RestrictedIntegrityMessage =
        "当前程序运行在受限权限下，Windows 不允许访问回收站。请从桌面或文件资源管理器直接启动工坊清道夫后再试。";

    public static Task<RecycleBatchResult> RecycleAsync(
        IReadOnlyList<OrphanMod> items,
        IntPtr ownerWindowHandle,
        IProgress<(int Index, int Total, OrphanMod? Item)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var tcs = new TaskCompletionSource<RecycleBatchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var results = new List<RecycleItemResult>(items.Count);
                var preflightByVolume = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

                for (var i = 0; i < items.Count; i++)
                {
                    if (cancellationToken.IsCancellationRequested)
                        break;

                    var item = items[i];
                    progress?.Report((i + 1, items.Count, item));

                    var validation = ContentPathValidator.Validate(item.FolderPath, item.ContentRootPath, item.AppId, item.ModId);
                    if (validation.IsMissing)
                    {
                        results.Add(new RecycleItemResult(item, true, true, null));
                        continue;
                    }
                    if (!validation.IsSafe)
                    {
                        results.Add(new RecycleItemResult(item, false, false, validation.Error));
                        continue;
                    }

                    if (IsRestrictedIntegrity())
                    {
                        results.Add(new RecycleItemResult(item, false, false, RestrictedIntegrityMessage));
                        continue;
                    }

                    var volume = Path.GetPathRoot(Path.GetFullPath(item.FolderPath)) ?? string.Empty;
                    if (!preflightByVolume.TryGetValue(volume, out var preflightError))
                    {
                        preflightError = VerifyRecycleBin(item);
                        preflightByVolume[volume] = preflightError;
                    }

                    if (preflightError != null)
                    {
                        results.Add(new RecycleItemResult(item, false, false, preflightError));
                        continue;
                    }

                    var recycleError = TryRecyclePath(item.FolderPath);
                    results.Add(recycleError == null
                        ? new RecycleItemResult(item, true, false, null)
                        : new RecycleItemResult(item, false, false, recycleError));
                }

                tcs.SetResult(new RecycleBatchResult(results));
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "WorkshopSweeper.Recycle"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    /// <summary>
    /// Recycles a tiny sentinel directory in the same volume and verifies that new $I/$R metadata
    /// actually appears in this user's Recycle Bin. This catches environments where Windows would
    /// silently turn a "recycle" into a permanent delete. The sentinel's own bin entry is removed
    /// again immediately; real targets are never touched unless this succeeds.
    /// </summary>
    private static string? VerifyRecycleBin(OrphanMod anchor)
    {
        string? sentinel = null;
        try
        {
            var volumeRoot = Path.GetPathRoot(Path.GetFullPath(anchor.FolderPath));
            if (string.IsNullOrEmpty(volumeRoot))
                return "回收站自检未通过：无法识别目标所在的磁盘卷。";

            var parent = anchor.ContentRootPath;
            if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent))
                parent = Path.GetDirectoryName(anchor.FolderPath) ?? string.Empty;
            if (!Directory.Exists(parent))
                return "回收站自检未通过：目标所在的工坊目录不存在。";

            var probeName = ".workshop-sweeper-probe-" + Guid.NewGuid().ToString("N")[..10];
            sentinel = Path.Combine(parent, probeName);
            try
            {
                Directory.CreateDirectory(sentinel);
                File.WriteAllText(Path.Combine(sentinel, "probe.txt"), "Workshop Sweeper recycle availability probe");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "回收站自检未通过：无法在目标所在目录创建测试文件（" + ex.Message + "）。未移动任何 Mod。";
            }

            var bin = GetRecycleBinDirectory(volumeRoot);
            if (bin == null || !Directory.Exists(bin))
                return "回收站自检未通过：找不到当前用户的回收站目录。未移动任何 Mod。";

            HashSet<string> before;
            try
            {
                before = ListRecycleMetadata(bin);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "回收站自检未通过：无法读取回收站（" + ex.Message + "）。未移动任何 Mod。";
            }

            var shellError = TryRecyclePath(sentinel);
            if (shellError != null)
                return "回收站自检未通过：" + shellError + " 未移动任何 Mod。";
            if (Directory.Exists(sentinel))
                return "回收站自检未通过：系统没有移动测试目录。未移动任何 Mod。";

            sentinel = null; // The probe has left its temporary location.

            HashSet<string> after;
            try
            {
                after = ListRecycleMetadata(bin);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "回收站自检未通过：无法确认回收站内容（" + ex.Message + "）。未移动任何 Mod。";
            }

            string? matchedMetadata = null;
            foreach (var meta in after.Where(f => !before.Contains(f)))
            {
                try
                {
                    if (ReadMetadata(meta).Contains(probeName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedMetadata = meta;
                        break;
                    }
                }
                catch
                {
                    // If one unrelated entry cannot be read, keep checking the others.
                }
            }

            if (matchedMetadata == null)
                return "回收站自检未通过：测试目录没有被实际放入回收站（回收站可能已禁用，或当前运行环境受限）。未移动任何 Mod。";

            // Remove only our own sentinel entry from the Recycle Bin.
            TryRemoveRecycledEntry(matchedMetadata);
            return null;
        }
        catch (Exception ex)
        {
            return "回收站自检未通过：" + ex.Message + " 未移动任何 Mod。";
        }
        finally
        {
            if (sentinel != null)
                TryDeleteDirectory(sentinel);
        }
    }

    private static string? TryRecyclePath(string path)
    {
        try
        {
            // This is the shell-backed recycle operation (SHFileOperation with FOF_ALLOWUNDO).
            // It was verified on this machine to create real $I/$R entries; our previous raw
            // IFileOperation call did not actually recycle in this environment.
            FileSystem.DeleteDirectory(
                path,
                UIOption.OnlyErrorDialogs,
                RecycleOption.SendToRecycleBin,
                UICancelOption.ThrowException);

            return Directory.Exists(path) ? "文件夹仍存在，可能正被其他程序占用。" : null;
        }
        catch (Exception ex)
        {
            return FriendlyErrorMessage(ex);
        }
    }

    private static string FriendlyErrorMessage(Exception ex)
    {
        if (ex is OperationCanceledException)
            return "回收站操作已取消。";
        if (ex is UnauthorizedAccessException)
            return "没有权限移动该文件夹。";
        if (ex is IOException)
            return "文件夹中的文件可能正被占用：" + ex.Message;
        return ex.Message;
    }

    private static string? GetRecycleBinDirectory(string volumeRoot)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        return string.IsNullOrEmpty(sid) ? null : Path.Combine(volumeRoot, "$Recycle.Bin", sid);
    }

    private static HashSet<string> ListRecycleMetadata(string binDirectory)
        => Directory.EnumerateFiles(binDirectory, "$I*").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string ReadMetadata(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Encoding.Unicode.GetString(bytes);
    }

    private static void TryRemoveRecycledEntry(string metadataPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(metadataPath);
            if (directory == null)
                return;
            var payload = Path.Combine(directory, "$R" + Path.GetFileName(metadataPath)[2..]);
            TryDeleteFile(metadataPath);
            if (Directory.Exists(payload))
                TryDeleteDirectory(payload);
            else
                TryDeleteFile(payload);
        }
        catch
        {
            // A leftover sentinel in the Recycle Bin is harmless; never mask the verification result.
        }
    }

    private static bool IsRestrictedIntegrity()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.Groups == null)
                return false;
            foreach (var group in identity.Groups)
            {
                // S-1-16-0 = untrusted, S-1-16-4096 = low mandatory level.
                if (group.Value is "S-1-16-0" or "S-1-16-4096")
                    return true;
            }
        }
        catch
        {
            // If the token cannot be inspected, let the shell operation decide.
        }
        return false;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch { }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch { }
    }
}
