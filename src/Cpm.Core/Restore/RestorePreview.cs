// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Restore;

/// <summary>
/// What the Restore wizard shows before anything changes. Blockers stop the restore; the rest are facts the user decides
/// on: project folders missing on this PC, sessions Claude's retention would delete (SPEC R13), settings that run
/// programs from a foreign backup (R9, each with the id to tick), and files that exist on both sides and differ.
/// </summary>
public sealed record RestorePreview(IReadOnlyList<string> Blockers, IReadOnlyList<(string Project, bool Found)> Folders,
    int OldSessions, IReadOnlyList<RunningSetting> RunningSettings, IReadOnlyList<string> Conflicts, long BytesNeeded, bool Foreign);
