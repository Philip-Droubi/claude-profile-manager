// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Remap;

namespace Cpm.Core.Restore;

/// <summary>NewProfile makes a new profile; AddTo adds into an existing one; Replace swaps an extra profile's folders
/// for the backup's (never the main profile: its folder must not move).</summary>
public enum RestoreTarget { NewProfile, AddTo, Replace }

/// <param name="TargetProfileId">The new profile's id (NewProfile) or the existing profile's id.</param>
public sealed record RestoreChoice(RestoreTarget Target, string TargetProfileId, string? NewDisplayName);

/// <summary>What to do about restored sessions older than Claude's retention limit (SPEC R13).</summary>
public enum RetentionFix { None, KeepLonger, MarkAsNew }

/// <summary>When a session exists on both sides with different content.</summary>
public enum ConflictPolicy { KeepBoth, KeepThisPc, UseBackup }

/// <param name="PerProfile">Backup profile id → where it goes.</param>
/// <param name="AllowedRunningSettings">Ids of running settings (RunningSettingsFilter) the user ticked to keep.</param>
public sealed record RestoreRequest(string ArchivePath, string? Password, IReadOnlyDictionary<string, RestoreChoice> PerProfile,
    PathMap Map, IReadOnlySet<string> AllowedRunningSettings, RetentionFix Retention, ConflictPolicy Conflicts);

public sealed record PendingRestore(string JournalPath, string ProfileId, int LastStep);

public sealed record FinishedRestore(string JournalPath, string ProfileId, RestoreTarget Target, DateTime FinishedUtc, IReadOnlyList<string> ChangedSince,
    string? ArchiveName = null, string? SourceLabel = null, int? RemainingFiles = null, int PutBack = 0);
