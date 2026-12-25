using System.Diagnostics;
using System.Security;
using WorkshopSweeper.Core.Models;

namespace WorkshopSweeper.Core.Services;

/// <summary>
/// Read-only workshop scanner.
///
/// A folder <c>steamapps\workshop\content\&lt;app&gt;\&lt;item&gt;</c> is reported only when its ID
/// is absent from BOTH the local subscription cache and every local workshop manifest for the
/// app. Subscription caches are authoritative, but manifests are included as a conservative
/// second source so an unread or stale cache can never turn into a false positive.
/// </summary>
public sealed class SteamScanner
{
    public const string SteamInputConfigsAppId = "241100";

    private static readonly Dictionary<string, string> IgnoredSystemApps = new(StringComparer.OrdinalIgnoreCase)
    {
        [SteamInputConfigsAppId] = "Steam 输入配置"
    };

    public ScanResult Scan(SteamEnvironment environment, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var stopwatch = Stopwatch.StartNew();
        var warnings = new List<string>();
        var warningSet = new HashSet<string>(StringComparer.Ordinal);

        void AddWarning(string message)
        {
            if (!string.IsNullOrWhiteSpace(message) && warningSet.Add(message))
                warnings.Add(message);
        }

        foreach (var warning in environment.Warnings)
            AddWarning(warning);

        progress?.Report("正在读取本机订阅缓存…");
        var (cacheApps, cacheItems, cacheErrors, cacheFilesRead) = ReadSubscriptionCaches(environment, cancellationToken);

        progress?.Report("正在读取 Steam 工坊清单…");
        var catalog = new Dictionary<string, AppEntry>(StringComparer.Ordinal);
        var appNames = ReadAppNames(environment);
        var manifestsRead = 0;

        AppEntry GetEntry(string appId)
        {
            if (!catalog.TryGetValue(appId, out var entry))
            {
                entry = new AppEntry(appId);
                catalog[appId] = entry;
            }
            return entry;
        }

        foreach (var library in environment.Libraries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var workshopDir = Path.Combine(library, "steamapps", "workshop");
            if (!Directory.Exists(workshopDir))
                continue;

            foreach (var manifestPath in EnumerateFiles(workshopDir, "appworkshop_*.acf"))
            {
                var appId = ExtractId(manifestPath, "appworkshop_", ".acf");
                if (!ContentPathValidator.IsDigits(appId))
                    continue;

                var entry = GetEntry(appId!);
                entry.Manifests.Add(manifestPath);

                try
                {
                    var document = VdfParser.ParseFile(manifestPath);
                    var workshop = VdfParser.GetObject(document, "AppWorkshop")
                        ?? throw new VdfParseException("缺少 AppWorkshop 节。");

                    AddKeySet(entry.AcfIds, VdfParser.GetObject(workshop, "WorkshopItemsInstalled"));
                    AddKeySet(entry.AcfIds, VdfParser.GetObject(workshop, "WorkshopItemDetails"));
                    manifestsRead++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    entry.ManifestErrors.Add($"{Path.GetFileName(manifestPath)}：{ex.Message}");
                }
            }

            var contentDir = Path.Combine(workshopDir, "content");
            if (!Directory.Exists(contentDir))
                continue;

            var appDirs = EnumerateDirectories(contentDir, out var contentDirError);
            foreach (var appDir in appDirs)
            {
                var appId = Path.GetFileName(appDir);
                if (!ContentPathValidator.IsDigits(appId))
                    continue;

                var entry = GetEntry(appId);
                if (!entry.ContentRoots.Contains(appDir, StringComparer.OrdinalIgnoreCase))
                    entry.ContentRoots.Add(appDir);
            }

            if (contentDirError != null)
                AddWarning($"无法完整读取 {contentDir}：{contentDirError}");
        }

        progress?.Report("正在比对工坊目录与订阅记录…");
        var candidateDirs = new List<CandidateFolder>();
        var appsScanned = 0;
        var contentAppsCount = 0;
        var contentFoldersChecked = 0;
        var fallbackApps = 0;
        var ignoredSystemApps = 0;

        foreach (var entry in catalog.Values.OrderBy(e => e.AppId, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var hasAnyContentRoot = entry.ContentRoots.Count > 0;
            if (IgnoredSystemApps.ContainsKey(entry.AppId))
            {
                if (hasAnyContentRoot || entry.Manifests.Count > 0)
                    ignoredSystemApps++;
                continue;
            }

            if (!hasAnyContentRoot && entry.Manifests.Count == 0)
                continue;

            appsScanned++;
            var gameName = appNames.GetValueOrDefault(entry.AppId) ?? $"Steam 应用 {entry.AppId}";

            // Enumerate numeric child folders of every content root for this app.
            var modDirs = new List<(string ContentRoot, string ModId, string FolderPath)>();
            foreach (var contentRoot in entry.ContentRoots)
            {
                var childDirs = EnumerateDirectories(contentRoot, out var contentRootError);
                foreach (var dir in childDirs)
                {
                    var name = Path.GetFileName(dir);
                    if (ContentPathValidator.IsDigits(name))
                        modDirs.Add((contentRoot, name, dir));
                }

                if (contentRootError != null)
                    AddWarning($"无法完整读取 {contentRoot}：{contentRootError}");
            }

            contentFoldersChecked += modDirs.Count;
            if (modDirs.Count > 0)
                contentAppsCount++;

            if (modDirs.Count == 0)
                continue;

            if (cacheErrors.TryGetValue(entry.AppId, out var cacheError))
            {
                AddWarning($"《{gameName}》的订阅缓存无法读取，已跳过该游戏（{cacheError}）。");
                continue;
            }

            if (entry.ManifestErrors.Count > 0)
            {
                AddWarning($"《{gameName}》的工坊清单无法读取，已跳过该游戏（{entry.ManifestErrors[0]}）。");
                continue;
            }

            var hasCache = cacheApps.Contains(entry.AppId);
            var hasManifest = entry.Manifests.Count > 0;
            if (!hasCache && !hasManifest)
            {
                AddWarning($"《{gameName}》没有可用的订阅记录，已跳过该游戏。");
                continue;
            }

            var subscribed = new HashSet<string>(StringComparer.Ordinal);
            if (cacheItems.TryGetValue(entry.AppId, out var cachedIds))
                subscribed.UnionWith(cachedIds);
            subscribed.UnionWith(entry.AcfIds);
            if (!hasCache)
                fallbackApps++;

            foreach (var (contentRoot, modId, folderPath) in modDirs)
            {
                if (subscribed.Contains(modId))
                    continue;

                candidateDirs.Add(new CandidateFolder(entry.AppId, modId, gameName, folderPath, contentRoot));
            }
        }

        progress?.Report("正在统计残留大小并读取本地名称…");
        var items = new List<OrphanMod>(candidateDirs.Count);
        for (var i = 0; i < candidateDirs.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = candidateDirs[i];
            var (size, files) = MeasureFolder(candidate.FolderPath, out var measureError);
            if (measureError != null)
                AddWarning($"无法完整统计 {candidate.FolderPath} 的大小：{measureError}");

            DateTime lastWrite;
            try { lastWrite = Directory.GetLastWriteTimeUtc(candidate.FolderPath); }
            catch { lastWrite = DateTime.MinValue; }

            items.Add(new OrphanMod
            {
                AppId = candidate.AppId,
                ModId = candidate.ModId,
                GameName = candidate.GameName,
                FolderPath = candidate.FolderPath,
                ContentRootPath = candidate.ContentRoot,
                LibraryPath = Path.GetFullPath(Path.Combine(candidate.ContentRoot, "..", "..", "..", "..")),
                LocalTitle = LocalMetadataReader.TryReadTitle(candidate.FolderPath),
                SizeBytes = size,
                FileCount = files,
                LastWriteTimeUtc = lastWrite
            });

            if (i % 4 == 3)
                progress?.Report($"正在统计残留大小… {i + 1}/{candidateDirs.Count}");
        }

        items.Sort((a, b) =>
        {
            var bySize = b.SizeBytes.CompareTo(a.SizeBytes);
            if (bySize != 0) return bySize;
            var byGame = StringComparer.OrdinalIgnoreCase.Compare(a.GameName, b.GameName);
            if (byGame != 0) return byGame;
            return StringComparer.Ordinal.Compare(a.ModId, b.ModId);
        });

        stopwatch.Stop();
        return new ScanResult
        {
            Items = items,
            LibrariesScanned = environment.Libraries.Count,
            AppsScanned = appsScanned,
            ContentAppsCount = contentAppsCount,
            ContentFoldersChecked = contentFoldersChecked,
            SubscriptionCachesRead = cacheFilesRead,
            ManifestsRead = manifestsRead,
            FallbackAppsCount = fallbackApps,
            IgnoredSystemApps = ignoredSystemApps,
            Warnings = warnings,
            ScannedAtUtc = DateTime.UtcNow,
            Duration = stopwatch.Elapsed
        };
    }

    private static (HashSet<string> Apps, Dictionary<string, HashSet<string>> Items, Dictionary<string, string> Errors, int FilesRead)
        ReadSubscriptionCaches(SteamEnvironment environment, CancellationToken cancellationToken)
    {
        var apps = new HashSet<string>(StringComparer.Ordinal);
        var items = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var filesRead = 0;
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in environment.UserDataRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var userData = Path.Combine(root, "userdata");
            if (!Directory.Exists(userData))
                continue;

            foreach (var userDir in EnumerateDirectories(userData, out _))
            {
                var ugc = Path.Combine(userDir, "ugc");
                if (!Directory.Exists(ugc))
                    continue;

                foreach (var file in EnumerateFiles(ugc, "*_subscriptions.vdf"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seenFiles.Add(file))
                        continue;

                    var appId = ExtractId(file, string.Empty, "_subscriptions.vdf");
                    if (!ContentPathValidator.IsDigits(appId))
                        continue;

                    apps.Add(appId!);
                    try
                    {
                        var document = VdfParser.ParseFile(file);
                        var subscribedFiles = VdfParser.GetObject(document, "subscribedfiles")
                            ?? throw new VdfParseException("缺少 subscribedfiles 节。");

                        if (!items.TryGetValue(appId!, out var ids))
                        {
                            ids = new HashSet<string>(StringComparer.Ordinal);
                            items[appId!] = ids;
                        }

                        foreach (var value in subscribedFiles.Values)
                        {
                            if (value is Dictionary<string, object> entry
                                && VdfParser.GetString(entry, "publishedfileid") is { } id
                                && ContentPathValidator.IsDigits(id))
                            {
                                ids.Add(id);
                            }
                        }

                        filesRead++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        errors.TryAdd(appId!, $"{Path.GetFileName(file)}：{ex.Message}");
                    }
                }
            }
        }

        return (apps, items, errors, filesRead);
    }

    private static Dictionary<string, string> ReadAppNames(SteamEnvironment environment)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var library in environment.Libraries)
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps))
                continue;

            foreach (var manifestPath in EnumerateFiles(steamApps, "appmanifest_*.acf"))
            {
                var appId = ExtractId(manifestPath, "appmanifest_", ".acf");
                if (!ContentPathValidator.IsDigits(appId))
                    continue;

                try
                {
                    var document = VdfParser.ParseFile(manifestPath);
                    var state = VdfParser.GetObject(document, "AppState");
                    var name = state != null ? VdfParser.GetString(state, "name") : null;
                    if (!string.IsNullOrWhiteSpace(name))
                        names[appId!] = name.Trim();
                }
                catch
                {
                    // Some library folders keep manifests for apps that are no longer installed.
                    // A missing/corrupt name only means we fall back to "Steam 应用 <id>".
                }
            }
        }

        return names;
    }

    private static void AddKeySet(HashSet<string> target, Dictionary<string, object>? section)
    {
        if (section == null)
            return;
        foreach (var key in section.Keys)
        {
            if (ContentPathValidator.IsDigits(key))
                target.Add(key);
        }
    }

    private static string? ExtractId(string path, string prefix, string suffix)
    {
        var name = Path.GetFileName(path);
        if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            name = name[prefix.Length..];
        if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            name = name[..^suffix.Length];
        return name.Length == 0 ? null : name;
    }

    private static List<string> EnumerateDirectories(string path, out string? error)
    {
        error = null;
        try
        {
            return Directory.EnumerateDirectories(path).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            error = ex.Message;
            return new List<string>();
        }
    }

    private static List<string> EnumerateFiles(string path, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(path, pattern).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new List<string>();
        }
    }

    private static (long Size, int Files) MeasureFolder(string path, out string? error)
    {
        error = null;
        long size = 0;
        var files = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false
        };

        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", options))
            {
                try
                {
                    size += new FileInfo(file).Length;
                    files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
                {
                    error ??= ex.Message;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            error = ex.Message;
        }

        return (size, files);
    }

    private sealed class AppEntry
    {
        public AppEntry(string appId) => AppId = appId;
        public string AppId { get; }
        public List<string> ContentRoots { get; } = new();
        public List<string> Manifests { get; } = new();
        public HashSet<string> AcfIds { get; } = new(StringComparer.Ordinal);
        public List<string> ManifestErrors { get; } = new();
    }

    private sealed record CandidateFolder(string AppId, string ModId, string GameName, string FolderPath, string ContentRoot);
}
