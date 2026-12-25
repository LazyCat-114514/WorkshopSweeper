namespace WorkshopSweeper.Core.Models;

/// <summary>A single workshop folder that exists on disk but is not present in local subscription records.</summary>
public sealed class OrphanMod
{
    public required string AppId { get; init; }
    public required string ModId { get; init; }
    public required string GameName { get; init; }
    public required string FolderPath { get; init; }
    public required string ContentRootPath { get; init; }
    public required string LibraryPath { get; init; }
    public string? LocalTitle { get; init; }
    public long SizeBytes { get; init; }
    public int FileCount { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }

    public bool HasLocalTitle => !string.IsNullOrWhiteSpace(LocalTitle);

    public string DisplayTitle => HasLocalTitle ? LocalTitle! : $"工坊项目 {ModId}";
}

/// <summary>The complete result of one read-only workshop scan.</summary>
public sealed class ScanResult
{
    public IReadOnlyList<OrphanMod> Items { get; init; } = Array.Empty<OrphanMod>();
    public int LibrariesScanned { get; init; }
    public int AppsScanned { get; init; }
    public int ContentAppsCount { get; init; }
    public int ContentFoldersChecked { get; init; }
    public int SubscriptionCachesRead { get; init; }
    public int ManifestsRead { get; init; }
    public int FallbackAppsCount { get; init; }
    public int IgnoredSystemApps { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public DateTime ScannedAtUtc { get; init; }
    public TimeSpan Duration { get; init; }

    public bool HasWorkshopContent => ContentAppsCount > 0;
    public bool HasWarnings => Warnings.Count > 0;
    public long TotalBytes => Items.Sum(i => i.SizeBytes);
}
