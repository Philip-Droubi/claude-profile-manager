// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Paths;
using Cpm.Core.Platform;

namespace Cpm.Core.Cleanup;

/// <summary>SPEC §6: Safe (nothing of value), Your call (the user decides what they lose), Only shown (never cleaned here).</summary>
public enum CleanupGroup { Safe, YourCall, OnlyShown }

/// <summary>DeleteFiles deletes for good; Quarantine keeps 7 days for undo; ArchiveThenQuarantine backs up first; Info only measures.</summary>
public enum CleanupMode { DeleteFiles, Quarantine, ArchiveThenQuarantine, Info }

/// <summary>Per desktop data folder, per Claude Code config folder, or once for the PC.</summary>
public enum CleanupScope { PerProfile, PerConfig, Global }

/// <summary>
/// One thing the Clean up tab can free. Find returns the top-level paths to act on (files or folders), never anything
/// inside a folder it also returns. Patterns are the anchored patterns registered with PathGuard under each root that
/// Roots returns (by default the profile's desktop data folder or Claude Code folder, by scope); a Global item relies on
/// the guard's own places (Temp\claude, the launcher folders, the app's folders, ...).
/// </summary>
public sealed record CleanupItem(string Id, CleanupGroup Group, CleanupScope Scope, CleanupMode Mode, string Title, string Keeps,
    string Loses, bool NeedsProfileClosed, bool NeedsNoCliForConfig, bool NeedsNothingRunning, int DefaultDays,
    IReadOnlyList<string> Patterns, Func<CleanupContext, IEnumerable<string>> Find)
{
    /// <summary>The folders Patterns are relative to (null: the scope's folder of the profile).</summary>
    public Func<CleanupContext, IEnumerable<string>>? Roots { get; init; }

    /// <summary>Shown under the row (the Cowork VM's way out, the other apps' note).</summary>
    public string? Note { get; init; }
}

/// <param name="Profile">The profile for a PerProfile or PerConfig item; null for a Global one.</param>
/// <param name="OlderThanDays">The item's age limit (its default or the user's); 0 for items without one.</param>
/// <param name="NowUtc">The clock for age limits (tests); null is now.</param>
/// <param name="App">The app's own folders (automatic backups, quarantine).</param>
/// <param name="Platform">Reads shortcuts (which launchers our shortcuts replaced); without it those are not offered.</param>
public sealed record CleanupContext(UserRoots Roots, Profile? Profile, DiscoveryResult Discovery, RunningDetector Running, int OlderThanDays,
    DateTime? NowUtc = null, AppPaths? App = null, IPlatform? Platform = null)
{
    public DateTime Now => NowUtc ?? DateTime.UtcNow;
}

/// <param name="GatedReason">Why it cannot be cleaned now (for example "Close Claude (omair) first"), or null.</param>
/// <param name="OlderThanDays">The age limit this measure used: Clean acts with the same one.</param>
public sealed record ItemMeasure(CleanupItem Item, string? ProfileId, long Bytes, int Files, string? GatedReason, int OlderThanDays = 0);
