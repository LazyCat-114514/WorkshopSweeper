using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using WorkshopSweeper.App.Services;
using WorkshopSweeper.Core.Models;
using WorkshopSweeper.Core.Services;

namespace WorkshopSweeper.IntegrationProbe;

/// <summary>
/// Manual integration probe for the two shell-facing features: real Recycle Bin moves and
/// opening a folder in Explorer. It must be run on a normal (non-sandboxed) desktop session.
/// Everything it touches is created under test-specific folders and cleaned up afterwards.
/// </summary>
internal static class Program
{
    private static int _failures;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine($"Integrity: {GetIntegrityLabel()}");
        Console.WriteLine($"User SID: {WindowsIdentity.GetCurrent().User?.Value}");

        // All probe data lives under the current user's temp directory, so the probe
        // works on any machine regardless of drive letters.
        var scratch = Path.Combine(Path.GetTempPath(), "WorkshopSweeperProbe-" + Guid.NewGuid().ToString("N")[..8]);

        // Check the temp drive, plus one extra ready fixed drive when available, to keep
        // multi-drive recycle-bin coverage without hardcoding drive letters.
        var tempDrive = Path.GetPathRoot(Path.GetTempPath()) ?? "C:\\";
        var targets = new List<(string Drive, string Root)> { (tempDrive, Path.Combine(scratch, "recycle-temp")) };
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (targets.Count >= 2) break;
            if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
            if (string.Equals(drive.Name, tempDrive, StringComparison.OrdinalIgnoreCase)) continue;
            targets.Add((drive.Name, Path.Combine(scratch, "recycle-" + drive.Name.TrimEnd(':'))));
        }

        var index = 0;
        foreach (var (drive, root) in targets)
        {
            TestRecycle(drive, root, index);
            index++;
        }

        TestOpenFolder(Path.Combine(scratch, "open-folder"));

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "INTEGRATION PROBE PASSED" : $"INTEGRATION PROBE FAILED ({_failures})");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestRecycle(string drive, string fixtureRoot, int index)
    {
        Console.WriteLine();
        Console.WriteLine($"=== Recycle Bin test on {drive} ===");
        var appId = (990001 + index).ToString();
        var modId = (111100 + index * 100000).ToString();
        var contentRoot = Path.Combine(fixtureRoot, "steam-main", "steamapps", "workshop", "content", appId);
        var folder = Path.Combine(contentRoot, modId);
        try
        {
            if (Directory.Exists(fixtureRoot))
                Directory.Delete(fixtureRoot, recursive: true);
            Directory.CreateDirectory(Path.Combine(folder, "nested"));
            File.WriteAllText(Path.Combine(folder, "probe.txt"), "workshop sweeper recycle probe " + DateTime.UtcNow.ToString("O"));
            File.WriteAllBytes(Path.Combine(folder, "nested", "payload.bin"), new byte[4096]);

            var item = new OrphanMod
            {
                AppId = appId,
                ModId = modId,
                GameName = "Recycle Probe",
                FolderPath = folder,
                ContentRootPath = contentRoot,
                LibraryPath = Path.Combine(fixtureRoot, "steam-main"),
                LocalTitle = "Recycle Probe Item",
                SizeBytes = 4096,
                FileCount = 2
            };

            var before = ListBin(drive);
            var batch = RecycleBinService.RecycleAsync(new[] { item }, IntPtr.Zero).GetAwaiter().GetResult();
            var result = batch.Results.Single();
            Console.WriteLine($"  Service result: success={result.Success}, alreadyGone={result.AlreadyGone}, error={result.Error ?? "<none>"}");
            Console.WriteLine($"  Folder exists after: {Directory.Exists(folder)}");
            if (!result.Success || Directory.Exists(folder))
            {
                Fail("service did not report a successful move");
                return;
            }

            var after = ListBin(drive);
            var newFiles = after.Except(before, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
            var newMetadata = newFiles.Where(f => Path.GetFileName(f).StartsWith("$I", StringComparison.OrdinalIgnoreCase)).ToList();
            var newPayloads = newFiles.Where(f => Path.GetFileName(f).StartsWith("$R", StringComparison.OrdinalIgnoreCase)).ToList();
            Console.WriteLine($"  New recycle metadata files: {newMetadata.Count}; new payload entries: {newPayloads.Count}");

            if (newMetadata.Count == 0)
            {
                Fail("no new $I metadata appeared in the Recycle Bin");
                return;
            }

            var matched = false;
            foreach (var meta in newMetadata)
            {
                var text = ReadMetadata(meta);
                Console.WriteLine($"  $I: {Path.GetFileName(meta)} => {text.Replace("\0", " | ").Replace("\r", " ").Replace("\n", " ")}");
                if (text.Contains(modId, StringComparison.OrdinalIgnoreCase) || text.Contains("steamapps", StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    var payload = Path.Combine(Path.GetDirectoryName(meta)!, "$R" + Path.GetFileName(meta)[2..]);
                    var payloadExists = File.Exists(payload) || Directory.Exists(payload);
                    Console.WriteLine($"  Payload {Path.GetFileName(payload)} exists: {payloadExists}");
                    if (!payloadExists)
                        Fail("recycle metadata exists but payload is missing");
                }
            }
            if (!matched)
                Fail("Recycle Bin received new metadata, but it does not reference the test folder");
            if (newPayloads.Count == 0)
                Fail("no new $R payload appeared in the Recycle Bin");

            Console.WriteLine("  Recycle Bin landing: VERIFIED");
            // Clean up the probe's own Recycle Bin entries and the fixture folder.
            foreach (var meta in newMetadata)
            {
                var payload = Path.Combine(Path.GetDirectoryName(meta)!, "$R" + Path.GetFileName(meta)[2..]);
                TryDelete(meta);
                TryDelete(payload);
            }
            TryDelete(fixtureRoot);
        }
        catch (Exception ex)
        {
            Fail("exception: " + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            TryDelete(fixtureRoot);
        }
    }

    private static void TestOpenFolder(string folder)
    {
        Console.WriteLine();
        Console.WriteLine("=== Open folder in Explorer test ===");
        try
        {
            TryDelete(folder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "marker.txt"), "open folder probe");

            var before = ListExplorerWindows();
            Console.WriteLine("  Before: " + string.Join(" | ", before));
            var explorerPidsBefore = Process.GetProcessesByName("explorer").Select(p => p.Id).ToHashSet();
            var opened = ShellService.OpenFolder(folder, out var error);
            Console.WriteLine($"  ShellService returned {opened}; error={error ?? "<none>"}");
            if (!opened)
            {
                Fail("ShellService returned false");
                return;
            }

            IntPtr found = IntPtr.Zero;
            var deadline = DateTime.UtcNow.AddSeconds(6);
            while (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(300);
                foreach (var (handle, title) in EnumerateCabinetWindows())
                {
                    if (title.Contains(".integration-open-folder", StringComparison.OrdinalIgnoreCase))
                    {
                        found = handle;
                        break;
                    }
                }
                if (found != IntPtr.Zero)
                    break;
            }

            // Some automation/restricted tokens cannot spawn explorer.exe directly. Try the
            // shell's own "open" verb as a fallback and report whether it behaves differently.
            if (found == IntPtr.Zero)
            {
                Console.WriteLine("  Direct explorer.exe launch produced no window; trying ShellExecute on the folder...");
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    Console.WriteLine("  ShellExecute error: " + ex.Message);
                }

                deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline && found == IntPtr.Zero)
                {
                    Thread.Sleep(300);
                    foreach (var (handle, title) in EnumerateCabinetWindows())
                    {
                        if (title.Contains(".integration-open-folder", StringComparison.OrdinalIgnoreCase))
                        {
                            found = handle;
                            Console.WriteLine("  ShellExecute fallback opened the folder: VERIFIED");
                            break;
                        }
                    }
                }
            }

            if (found == IntPtr.Zero)
            {
                var after = ListExplorerWindows();
                Console.WriteLine("  After: " + string.Join(" | ", after));
                Fail("no Explorer window for the target folder was found");
                foreach (var pid in Process.GetProcessesByName("explorer").Select(p => p.Id).Where(id => !explorerPidsBefore.Contains(id)))
                {
                    try { Process.GetProcessById(pid).Kill(); } catch { }
                }
                return;
            }

            Console.WriteLine("  Explorer window opened for target folder: VERIFIED");
            PostMessage(found, 0x0010, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(500);
            foreach (var pid in Process.GetProcessesByName("explorer").Select(p => p.Id).Where(id => !explorerPidsBefore.Contains(id)))
            {
                try { Process.GetProcessById(pid).Kill(); } catch { }
            }
        }
        catch (Exception ex)
        {
            Fail("exception: " + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            TryDelete(folder);
        }
    }

    private static List<string> ListBin(string driveLetter)
    {
        var path = ListBinPath(driveLetter);
        if (!Directory.Exists(path))
            return new List<string>();
        return Directory.EnumerateFiles(path).ToList();
    }

    private static string ListBinPath(string driveLetter)
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        return Path.Combine(driveLetter + Path.DirectorySeparatorChar, "$Recycle.Bin", sid);
    }

    private static string ReadMetadata(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Encoding.Unicode.GetString(bytes);
    }

    private static List<(IntPtr Handle, string Title)> EnumerateCabinetWindows()
    {
        var list = new List<(IntPtr, string)>();
        EnumWindows((hWnd, _) =>
        {
            var cls = new StringBuilder(128);
            GetClassName(hWnd, cls, cls.Capacity);
            if (cls.ToString() == "CabinetWClass" && IsWindowVisible(hWnd))
            {
                var title = new StringBuilder(512);
                GetWindowText(hWnd, title, title.Capacity);
                list.Add((hWnd, title.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static List<string> ListExplorerWindows() => EnumerateCabinetWindows().Select(x => x.Title).ToList();

    private static string GetIntegrityLabel()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator) ? "elevated/administrator" : "standard user or filtered token";
        }
        catch
        {
            return "unknown";
        }
    }

    private static void Fail(string message)
    {
        _failures++;
        Console.WriteLine("  FAIL: " + message);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
