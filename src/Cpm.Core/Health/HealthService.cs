// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Cpm.Core.Health.Checks;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Safety;

namespace Cpm.Core.Health;

/// <summary>One row of the data map: a profile's part, where it is and how big.</summary>
public sealed record DataMapRow(string ProfileId, string ProfileName, string Part, string Path, long Bytes);

/// <summary>
/// The Health tab's checks (SPEC §7 Health): each runs on its own (one that throws reports itself as a problem, the
/// others still run), Fix runs one check's fix, Report writes everything as text for a support request.
/// </summary>
public sealed class HealthService
{
    public static IReadOnlyList<ICheck> Checks { get; } = new ICheck[]
    {
        new ClaudeInstalledCheck(), new LayoutKnownCheck(), new InsideClaudeCheck(), new ProfileInPackageFolderCheck(),
        new LauncherBrokenCheck(), new ShortcutMissingCheck(), new UserConfigDirCheck(), new SessionsInWrongConfigCheck(),
        new RetentionCheck(), new LowDiskCheck(), new ClaudeUpdatedCheck(),
    };

    /// <summary>Why the last Fix did not work (for the user), or null.</summary>
    public string? LastFixError { get; private set; }

    public IReadOnlyList<HealthCheck> RunAll(HealthContext ctx)
    {
        var list = new List<HealthCheck>();
        foreach (var check in Checks)
        {
            try { list.Add(check.Run(ctx)); }
            catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
            {
                list.Add(new HealthCheck(check.Id, HealthStatus.Problem, check.Id, L.F("This check could not run: {0}", e.Message), null));
            }
        }
        // The first run remembers Claude's version, so the next one can say it changed.
        if (ctx.Install.Version is { } v && ctx.Settings.Read(ClaudeUpdatedCheck.Key) == null) ctx.Settings.Write(ClaudeUpdatedCheck.Key, v);
        return list;
    }

    public bool Fix(string checkId, HealthContext ctx)
    {
        LastFixError = null;
        var check = Checks.FirstOrDefault(c => c.Id == checkId);
        if (check == null) return false;
        try { return check.Fix(ctx); }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            LastFixError = e.Message;   // GuardRefusedException is an IOException: said too
            return false;
        }
    }

    /// <summary>Every profile's parts, with their sizes (folders measured, links not followed).</summary>
    public static IReadOnlyList<DataMapRow> DataMap(HealthContext ctx, CancelFlag c)
    {
        var rows = new List<DataMapRow>();
        void Add(Profile p, string part, string? path)
        {
            if (path == null) return;
            long bytes = 0;
            try
            {
                if (File.Exists(path)) bytes = new FileInfo(path).Length;
                else if (Directory.Exists(path)) bytes = SafeFs.SizeOf(path, c);
                else return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            rows.Add(new DataMapRow(p.Id, p.DisplayName, part, path, bytes));
        }
        foreach (var p in ctx.Discovery.Profiles)
        {
            c.ThrowIfSet();
            Add(p, L.T("App data"), p.Paths.DesktopData);
            Add(p, L.T("Claude Code"), p.Paths.CodeConfig);
            // The main profile's .claude.json sits in the home folder; an extra profile's inside its Claude Code folder.
            if (p.Paths.CodeGlobalState is { } g && (p.Paths.CodeConfig == null || !g.StartsWith(p.Paths.CodeConfig, StringComparison.OrdinalIgnoreCase)))
                Add(p, L.T("Claude Code settings file"), g);
            foreach (var logs in p.Paths.LogDirs) Add(p, L.T("Logs"), logs);
        }
        return rows;
    }

    public string Report(HealthContext ctx, bool maskPersonal) => Health.Report.Build(ctx, RunAll(ctx), maskPersonal);
}
