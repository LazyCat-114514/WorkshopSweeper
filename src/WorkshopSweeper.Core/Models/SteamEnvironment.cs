namespace WorkshopSweeper.Core.Models;

/// <summary>
/// Describes which Steam installation and libraries a scan should use.
/// </summary>
public sealed class SteamEnvironment
{
    public bool FoundSteam { get; init; }

    /// <summary>True when the scan uses a user-supplied Steam/main-library folder.</summary>
    public bool IsCustomRoot { get; init; }

    /// <summary>The custom root that was accepted, or null for auto detection.</summary>
    public string? CustomRoot { get; init; }

    /// <summary>The primary Steam installation directory (for display).</summary>
    public string? PrimaryRoot { get; init; }

    /// <summary>Steam installation folder(s) discovered automatically.</summary>
    public IReadOnlyList<string> AutoRoots { get; init; } = Array.Empty<string>();

    /// <summary>Steam library folders (each contains a steamapps folder).</summary>
    public IReadOnlyList<string> Libraries { get; init; } = Array.Empty<string>();

    /// <summary>Steam roots whose userdata folder should be searched for subscriptions.</summary>
    public IReadOnlyList<string> UserDataRoots { get; init; } = Array.Empty<string>();

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
