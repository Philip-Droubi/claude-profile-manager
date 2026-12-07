// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Health;

/// <summary>Ok; Attention (worth doing something); Problem (something does not work); Info (good to know).</summary>
public enum HealthStatus { Ok, Attention, Problem, Info }

/// <param name="FixId">What the Fix button does: the check's own id, "backup" (back up the profiles named), "reopen"
/// (reopen the app outside Claude), or null when there is nothing to press.</param>
public sealed record HealthCheck(string Id, HealthStatus Status, string Title, string Detail, string? FixId)
{
    /// <summary>The profiles a "backup" fix backs up.</summary>
    public IReadOnlyList<string> ProfileIds { get; init; } = Array.Empty<string>();
}

/// <summary>One check. Run only reads; Fix changes something and returns whether it worked (a refusal says why by
/// throwing InvalidOperationException with the text for the user).</summary>
public interface ICheck
{
    string Id { get; }
    HealthCheck Run(HealthContext ctx);
    bool Fix(HealthContext ctx);
}

/// <param name="Drives">Free space (the system drive check); null reads the drive itself.</param>
/// <param name="NowUtc">The clock (tests); null is now.</param>
/// <param name="ManagedSettingsPath">Claude Code's organisation settings file; null is its usual place.</param>
/// <param name="PolicyJson">Claude Code's organisation policy from the registry (HKLM), as JSON; null reads it.</param>
/// <param name="JournalDir">The restore journals: a fix never touches a profile a restore has not finished.</param>
public sealed record HealthContext(UserRoots Roots, IPlatform Platform, ClaudeInstall Install, DiscoveryResult Discovery,
    AppSettings Settings, string AppExe, IIconMaker Icons, PathGuard Guard, RunningDetector Running,
    IDriveFacts? Drives = null, DateTime? NowUtc = null, string? ManagedSettingsPath = null, Func<string?>? PolicyJson = null,
    string? JournalDir = null)
{
    public DateTime Now => NowUtc ?? DateTime.UtcNow;

    public Profile? Main => Discovery.Profiles.FirstOrDefault(p => p.Kind == ProfileKind.Main);

    /// <summary>A fix never writes into a profile a restore has not finished (its folders may be half moved).</summary>
    public void RequireNoRestore(Profile p)
    {
        if (JournalDir != null && Restore.RestoreJournal.IsBusy(JournalDir, p.Id))
            throw new InvalidOperationException(L.F("A restore into {0} has not finished. Finish or undo it first.", p.DisplayName));
    }
}
