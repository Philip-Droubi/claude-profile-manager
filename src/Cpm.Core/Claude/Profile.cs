// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Settings;

namespace Cpm.Core.Claude;

public enum ProfileKind { Main, Extra, CodeOnly }

/// <summary>The folders of one profile. Any of them may be missing (a profile not started yet, a Code-only profile).</summary>
public sealed record ProfileLocation(string? DesktopData, string? CodeConfig, string? CodeGlobalState,
    IReadOnlyList<string> LogDirs, bool DesktopDataVirtualized);

/// <summary>One Claude account set-up: a desktop data folder plus a Claude Code config folder.</summary>
public sealed record Profile(string Id, string DisplayName, ProfileKind Kind, ProfileLocation Paths,
    IReadOnlyList<LauncherRef> Launchers, IReadOnlyList<string> Shortcuts, RegisteredProfile? Registered)
{
    public const string MainId = "main";
}

/// <summary>Folders of a deleted profile that are still on disk (logs, empty config).</summary>
public sealed record Leftover(string Label, IReadOnlyList<string> Paths, long Bytes, string Why);

public sealed record DiscoveryResult(LayoutResult Layout, IReadOnlyList<Profile> Profiles, IReadOnlyList<Leftover> Leftovers,
    IReadOnlyList<LauncherRef> OrphanLaunchers);
