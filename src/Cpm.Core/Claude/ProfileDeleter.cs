// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Claude;

/// <summary>The parts of a profile, in the order they are deleted.</summary>
public enum ProfilePart { DesktopData, CodeConfig, Logs, Launchers, Shortcuts, Registration }

public sealed record DeletePlan(Profile Profile, IReadOnlyList<(ProfilePart Part, string Path, long Bytes)> Items, IReadOnlyList<string> Blockers);

/// <summary>
/// Deletes a profile part by part (SPEC P6) by moving each part to the quarantine, where Undo works for 7 days. Only a
/// profile whose state is exactly Closed is deleted, and the state is checked again before each part. If a part fails,
/// the parts already moved are moved back. The main profile is never deleted.
/// </summary>
public sealed class ProfileDeleter
{
    private readonly RunningDetector _run;
    private readonly Quarantine _q;
    private readonly PathGuard _g;
    private readonly ProfileRegistry _reg;
    private readonly UserRoots _r;

    public ProfileDeleter(RunningDetector run, Quarantine q, PathGuard g, ProfileRegistry reg, UserRoots r)
    {
        _run = run;
        _q = q;
        _g = g;
        _reg = reg;
        _r = r;
    }

    public DeletePlan Plan(Profile p, ISet<ProfilePart> parts)
    {
        var blockers = new List<string>();
        if (p.Kind == ProfileKind.Main)
            blockers.Add(L.T("The main profile can't be deleted here. To start it over, use Claude's Help > Troubleshooting > Reset App Data."));
        else if (Blocker(p) is { } why)
            blockers.Add(why);

        var items = new List<(ProfilePart, string, long)>();
        void Add(ProfilePart part, string? path)
        {
            if (path == null || !parts.Contains(part)) return;
            if (!Directory.Exists(path) && !File.Exists(path)) return;
            if (items.Any(i => string.Equals(i.Item2, path, StringComparison.OrdinalIgnoreCase))) return;
            items.Add((part, path, SafeFs.SizeOf(path, new CancelFlag())));
        }

        if (p.Kind != ProfileKind.Main)
        {
            Add(ProfilePart.DesktopData, p.Paths.DesktopData);
            Add(ProfilePart.CodeConfig, p.Paths.CodeConfig);
            foreach (var logs in p.Paths.LogDirs)
            {
                // "…\Claude-<slug>\logs": the Claude-<slug> folder only exists for the logs, so it goes as a whole.
                var parent = Path.GetDirectoryName(logs);
                var folder = parent != null && Path.GetFileName(parent).StartsWith("Claude-", StringComparison.OrdinalIgnoreCase)
                             && !string.Equals(parent, p.Paths.DesktopData, StringComparison.OrdinalIgnoreCase) ? parent : logs;
                Add(ProfilePart.Logs, folder);
            }
            foreach (var l in p.Launchers) Add(ProfilePart.Launchers, l.Path);
            foreach (var s in p.Shortcuts) Add(ProfilePart.Shortcuts, s);
            if (p.Registered != null && parts.Contains(ProfilePart.Registration)) items.Add((ProfilePart.Registration, "", 0));
        }
        return new DeletePlan(p, items, blockers);
    }

    public IReadOnlyList<QuarantineEntry> Apply(DeletePlan plan, CancelFlag c)
    {
        if (plan.Profile.Kind == ProfileKind.Main) throw new InvalidOperationException(L.T("The main profile is never deleted."));
        if (plan.Blockers.Count > 0) throw new InvalidOperationException(plan.Blockers[0]);
        var moved = new List<QuarantineEntry>();
        try
        {
            foreach (var (part, path, _) in plan.Items)
            {
                c.ThrowIfSet();
                // The registration is kept while the parts sit in the quarantine, so Undo brings the name and colour
                // back; ForgetUnused drops it once they are gone for good.
                if (part == ProfilePart.Registration) continue;
                if (Blocker(plan.Profile) is { } why) throw new InvalidOperationException(why);
                if (!Directory.Exists(path) && !File.Exists(path)) continue;
                moved.Add(_q.Move(path, L.F("{0}: {1}", plan.Profile.DisplayName, PartName(part)), GuardIntent.DeleteProfile));
            }
        }
        catch
        {
            foreach (var e in Enumerable.Reverse(moved))
            {
                try { _q.Undo(e); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
        return moved;
    }

    /// <summary>Drops registry entries of profiles that are neither on disk nor in the quarantine.</summary>
    public static void ForgetUnused(ProfileRegistry reg, DiscoveryResult d, Quarantine q)
    {
        var found = d.Profiles.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var held = q.List().Select(e => Path.GetFileName(e.OriginalPath.TrimEnd('\\', '/'))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var r in reg.All())
        {
            if (r.Id == Profile.MainId || found.Contains(r.Id)) continue;
            if (held.Contains("Claude-" + r.Id) || held.Contains(".claude-" + r.Id)) continue;
            reg.Remove(r.Id);
        }
    }

    public static string PartName(ProfilePart part) => part switch
    {
        ProfilePart.DesktopData => L.T("Claude data"),
        ProfilePart.CodeConfig => L.T("Claude Code data"),
        ProfilePart.Logs => L.T("Logs"),
        ProfilePart.Launchers => L.T("Old launchers"),
        ProfilePart.Shortcuts => L.T("Shortcuts"),
        _ => L.T("The app's record of the profile"),
    };

    private string? Blocker(Profile p) => _run.GetState(p) switch
    {
        RunState.Closed => null,
        RunState.Running => L.F("Close Claude ({0}) first.", p.DisplayName),
        RunState.CodeRunning => L.F("Claude Code is running in {0}. Close it first.", p.DisplayName),
        _ => L.T("The app can't tell whether Claude is running. Try again in a moment."),
    };
}
