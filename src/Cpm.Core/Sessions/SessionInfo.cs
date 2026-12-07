// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Sessions;

/// <summary>DesktopCode: a Code-tab session (a local_*.json record). Cli: a transcript no record points to. Cowork:
/// a Cowork session record.</summary>
public enum SessionKind { DesktopCode, Cli, Cowork }

/// <summary>One session as the Sessions tab lists it.</summary>
/// <param name="Hidden">The record belongs to another account than the one signed in (Claude does not show it now).</param>
/// <param name="AccountFolder">"&lt;account&gt;\&lt;org&gt;" of the record's folder.</param>
/// <param name="Bytes">The transcripts (main and earlier ones) and their session folders.</param>
/// <param name="DeletesInDays">Days until Claude's retention deletes it, or null when it is exempt.</param>
public sealed record SessionInfo(string ProfileId, SessionKind Kind, string Id, string? CliSessionId, string? Cwd, string? Title,
    DateTime? CreatedUtc, DateTime? LastActivityUtc, string? Model, bool Archived, bool Hidden, string? AccountFolder,
    string? TranscriptPath, long Bytes, bool TranscriptMissing, bool FolderMissing, int? DeletesInDays, IReadOnlyList<string>? TranscriptIds = null)
{
    public string? RecordPath { get; init; }
    public IReadOnlyList<string> TranscriptPaths { get; init; } = Array.Empty<string>();
}
