// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;

namespace Cpm.Core.Archive;

/// <summary>SessionsAndSettings and Move copy the same allow-list (the wizard's defaults differ). FullCopyThisPc takes
/// everything except caches, logs, programs, the VM and locks, sign-in included, and needs a password.</summary>
public enum BackupPreset { SessionsAndSettings, Move, FullCopyThisPc }

/// <param name="SkipDesktopParts">Leaves out the app data of every profile.</param>
/// <param name="PasswordHint">Kept unencrypted in the header of a password-protected backup, only when typed.</param>
/// <param name="SkipDesktopFor">Profile ids whose app data is left out (the ones open when the user chose to back up without them).</param>
public sealed record BackupRequest(IReadOnlyList<Profile> Profiles, BackupPreset Preset, IReadOnlyList<string>? OnlySessionIds,
    string DestinationFolder, string? Password, bool IncludeFileHistory, bool IncludeCoworkFiles, bool SkipDesktopParts,
    string? PasswordHint = null, IReadOnlyCollection<string>? SkipDesktopFor = null);

/// <param name="Root">desktopData, codeConfig, codeGlobalState or coworkFiles.</param>
/// <param name="Live">Copied with LiveCopy (a .jsonl Claude may still be writing).</param>
/// <param name="ProfileId">Null for shared files (the Cowork files folder), stored under shared/.</param>
public sealed record PlannedFile(string Source, string Root, string Rel, long Size, bool Live, bool DesktopPart, string? ProfileId = null)
{
    public string EntryPath => ProfileId != null ? "profiles/" + ProfileId + "/" + Root + "/" + Rel : "shared/" + Root + "/" + Rel;
}

public sealed record Exclusion(string Rule, int Count, long Bytes);

/// <param name="DesktopSkippedFor">Profiles that have app data the plan leaves out (SkipDesktopParts / SkipDesktopFor).</param>
public sealed record BackupPlan(IReadOnlyList<PlannedFile> Files, IReadOnlyList<Exclusion> Excluded, long Bytes,
    IReadOnlyList<string> Blockers, IReadOnlyList<string> Warnings,
    string SourceHome, IReadOnlyList<ManifestProfile> Profiles, IReadOnlyList<ManifestProject> Projects, IReadOnlyList<ManifestSession> Sessions,
    IReadOnlyList<string>? DesktopSkippedFor = null);

/// <param name="DesktopDropped">A profile's app data was left out because its Claude was opened during the backup.</param>
public sealed record BackupResult(string ArchivePath, long Bytes, IReadOnlyList<string> Skipped, IReadOnlyList<string> Warnings, bool DesktopDropped = false);
