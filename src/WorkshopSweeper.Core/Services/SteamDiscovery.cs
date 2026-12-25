using System.Text.RegularExpressions;
using Microsoft.Win32;
using WorkshopSweeper.Core.Models;

namespace WorkshopSweeper.Core.Services;

/// <summary>
/// Finds Steam installations and their library folders. Works read-only and never launches Steam.
/// </summary>
public static class SteamDiscovery
{
    private static readonly Regex UserDataSuffix = new(@"[\\/]+$", RegexOptions.Compiled);

    public static SteamEnvironment Discover(string? customRoot = null)
    {
        var warnings = new List<string>();
        var autoRoots = FindAutoRoots();
        var autoLibraries = new List<string>();
        foreach (var root in autoRoots)
            AddLibrariesForRoot(root, autoLibraries, warnings);

        if (!string.IsNullOrWhiteSpace(customRoot))
        {
            var normalized = NormalizeCandidateRoot(customRoot);
            if (normalized != null)
            {
                var libraries = new List<string>();
                AddLibrariesForRoot(normalized, libraries, warnings);
                var userDataRoots = HasUserData(normalized) ? new List<string> { normalized } : autoRoots.ToList();

                return new SteamEnvironment
                {
                    FoundSteam = true,
                    IsCustomRoot = true,
                    CustomRoot = normalized,
                    PrimaryRoot = normalized,
                    AutoRoots = autoRoots,
                    Libraries = libraries,
                    UserDataRoots = userDataRoots,
                    Warnings = warnings
                };
            }

            // An explicitly chosen root is never silently replaced with a different Steam
            // installation. Surface the problem and let the user pick again or restore auto.
            warnings.Add("指定的 Steam 目录无效或不存在，已停止使用该目录。");
            return new SteamEnvironment
            {
                FoundSteam = false,
                IsCustomRoot = true,
                CustomRoot = customRoot.Trim().Trim('"'),
                PrimaryRoot = customRoot.Trim().Trim('"'),
                AutoRoots = autoRoots,
                Libraries = Array.Empty<string>(),
                UserDataRoots = Array.Empty<string>(),
                Warnings = warnings
            };
        }

        if (autoRoots.Count == 0)
        {
            return new SteamEnvironment
            {
                FoundSteam = false,
                AutoRoots = Array.Empty<string>(),
                Libraries = Array.Empty<string>(),
                UserDataRoots = Array.Empty<string>(),
                Warnings = warnings
            };
        }

        return new SteamEnvironment
        {
            FoundSteam = true,
            IsCustomRoot = false,
            PrimaryRoot = autoLibraries.FirstOrDefault(l => l.Equals(autoRoots[0], StringComparison.OrdinalIgnoreCase)) ?? autoRoots[0],
            AutoRoots = autoRoots,
            Libraries = autoLibraries,
            UserDataRoots = autoRoots,
            Warnings = warnings
        };
    }

    /// <summary>
    /// Accepts a Steam installation, a library folder, or a path inside one, and returns the
    /// library/main root (the folder that contains <c>steamapps</c>). Returns null if invalid.
    /// </summary>
    public static string? NormalizeCandidateRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        string full;
        try
        {
            var cleaned = path.Trim().Trim('"');
            if (cleaned.Length == 0)
                return null;
            full = Path.GetFullPath(cleaned);
        }
        catch
        {
            return null;
        }

        full = UserDataSuffix.Replace(full, string.Empty);
        if (full.Length == 0 || !Directory.Exists(full))
            return null;

        var current = full;
        for (var i = 0; i < 4 && !string.IsNullOrEmpty(current); i++)
        {
            if (Directory.Exists(Path.Combine(current, "steamapps")))
                return current;

            var name = Path.GetFileName(current);
            if (name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
                || name.Equals("workshop", StringComparison.OrdinalIgnoreCase)
                || name.Equals("content", StringComparison.OrdinalIgnoreCase))
            {
                current = Path.GetDirectoryName(current);
                continue;
            }

            break;
        }

        return null;
    }

    public static IReadOnlyList<string> FindAutoRoots()
    {
        var candidates = new List<string?>();

        try
        {
            candidates.Add(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
        }
        catch { /* Registry unavailable or unreadable: fall through to defaults. */ }

        try
        {
            candidates.Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string);
        }
        catch { }

        try
        {
            candidates.Add(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string);
        }
        catch { }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var systemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";

        if (!string.IsNullOrWhiteSpace(programFilesX86))
            candidates.Add(Path.Combine(programFilesX86, "Steam"));
        if (!string.IsNullOrWhiteSpace(programFiles))
            candidates.Add(Path.Combine(programFiles, "Steam"));
        candidates.Add(Path.Combine(systemDrive + Path.DirectorySeparatorChar, "Steam"));

        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            var normalized = NormalizeCandidateRoot(candidate);
            if (normalized != null && seen.Add(normalized))
                roots.Add(normalized);
        }

        return roots;
    }

    private static void AddLibrariesForRoot(string root, List<string> libraries, List<string> warnings)
    {
        var seen = new HashSet<string>(libraries, StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();

        void AddCandidate(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return;

            try
            {
                var full = Path.GetFullPath(candidate.Trim().Trim('"'));
                full = UserDataSuffix.Replace(full, string.Empty);
                if (Directory.Exists(Path.Combine(full, "steamapps")))
                    candidates.Add(full);
            }
            catch
            {
                // Ignore malformed library paths from a VDF file.
            }
        }

        var vdfPath = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                var document = VdfParser.ParseFile(vdfPath);
                var libraryFolders = VdfParser.GetObject(document, "libraryfolders");
                if (libraryFolders != null)
                {
                    foreach (var value in libraryFolders.Values)
                    {
                        if (value is string legacyPath)
                        {
                            AddCandidate(legacyPath);
                        }
                        else if (value is Dictionary<string, object> entry)
                        {
                            AddCandidate(VdfParser.GetString(entry, "path"));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"无法读取 {vdfPath}：{ex.Message}");
            }
        }

        // Prefer the spelling from libraryfolders.vdf (e.g. "C:\Program Files (x86)\Steam")
        // over the lower-cased path the registry sometimes returns.
        var canonicalRoot = candidates.FirstOrDefault(c => c.Equals(root, StringComparison.OrdinalIgnoreCase)) ?? root;
        if (seen.Add(canonicalRoot))
            libraries.Add(canonicalRoot);

        foreach (var candidate in candidates)
        {
            if (candidate.Equals(canonicalRoot, StringComparison.OrdinalIgnoreCase))
                continue;
            if (seen.Add(candidate))
                libraries.Add(candidate);
        }
    }

    private static bool HasUserData(string root)
    {
        var userData = Path.Combine(root, "userdata");
        try
        {
            return Directory.Exists(userData) && Directory.EnumerateDirectories(userData).Any();
        }
        catch
        {
            return false;
        }
    }
}
