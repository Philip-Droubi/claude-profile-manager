// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Restore;
using Cpm.Core.Sessions;

namespace Cpm.Core.Health.Checks;

/// <summary>
/// Sessions Claude's retention deletes within 7 days (SPEC R13). An organisation setting (Claude Code's
/// managed-settings.json, or its policy in the registry) can set the retention: then it is said, and there is no Fix.
/// Otherwise Fix raises the affected profiles' cleanupPeriodDays through RetentionWriter (never 0, never lower, and only
/// while the profile and its Claude Code are closed).
/// </summary>
public sealed class RetentionCheck : ICheck
{
    public string Id => "retention";

    public static string DefaultManagedPath => OperatingSystem.IsWindows()
        ? @"C:\Program Files\ClaudeCode\managed-settings.json"
        : "/Library/Application Support/ClaudeCode/managed-settings.json";

    /// <summary>The organisation's cleanupPeriodDays, or null.</summary>
    public static int? Managed(HealthContext ctx)
    {
        var file = ctx.ManagedSettingsPath ?? DefaultManagedPath;
        try
        {
            if (File.Exists(file) && Days(File.ReadAllText(file)) is { } d) return d;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        string? policy;
        try { policy = (ctx.PolicyJson ?? ReadPolicy)(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or PlatformNotSupportedException) { policy = null; }
        return policy != null ? Days(policy) : null;
    }

    private static int? Days(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("cleanupPeriodDays", out var v)
                   && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;
        }
        catch (JsonException) { return null; }
    }

    // HKLM\SOFTWARE\Policies\ClaudeCode: a JSON value (the managed settings) or a cleanupPeriodDays number.
    private static string? ReadPolicy()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\ClaudeCode");
        if (key == null) return null;
        foreach (var name in key.GetValueNames())
        {
            var value = key.GetValue(name);
            if (value is int n && name.Equals("cleanupPeriodDays", StringComparison.OrdinalIgnoreCase)) return "{\"cleanupPeriodDays\":" + n + "}";
            if (value is string s && s.TrimStart().StartsWith('{') && Days(s) != null) return s;
        }
        return null;
    }

    private sealed record Near(Profile Profile, IReadOnlyList<SessionInfo> Sessions, int Count);

    private static List<Near> Find(HealthContext ctx)
    {
        var index = new SessionIndex(ctx.Roots, () => ctx.Now);
        var list = new List<Near>();
        foreach (var p in ctx.Discovery.Profiles.Where(p => p.Paths.CodeConfig != null))
        {
            IReadOnlyList<SessionInfo> all;
            try { all = index.Build(p, AccountReader.Read(p), new CancelFlag()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var near = all.Count(s => s.DeletesInDays is >= 0 and <= 7);
            if (near > 0) list.Add(new Near(p, all, near));
        }
        return list;
    }

    public HealthCheck Run(HealthContext ctx)
    {
        var title = L.T("Sessions Claude will delete soon");
        var near = Find(ctx);
        var managed = Managed(ctx);
        if (managed is { } days)
            return new HealthCheck(Id, near.Count > 0 ? HealthStatus.Attention : HealthStatus.Info, title,
                L.F("Your organisation sets how long Claude Code keeps sessions ({0} days). This app cannot change it.", days)
                + (near.Count > 0 ? " " + L.F("{0} sessions will be deleted within 7 days: back them up.", near.Sum(n => n.Count)) : ""), null);
        if (near.Count == 0) return new HealthCheck(Id, HealthStatus.Ok, title, L.T("None within the next 7 days."), null);
        return new HealthCheck(Id, HealthStatus.Attention, title,
            L.F("{0} sessions of {1} will be deleted by Claude within 7 days. Keep longer raises how long Claude keeps sessions for those profiles.",
                near.Sum(n => n.Count), string.Join(", ", near.Select(n => n.Profile.DisplayName))), Id);
    }

    public bool Fix(HealthContext ctx)
    {
        if (Managed(ctx) != null) throw new InvalidOperationException(L.T("Your organisation sets how long Claude Code keeps sessions. This app cannot change it."));
        var found = Find(ctx);
        // Every profile is checked first: one that is open (or being restored) changes nothing of the others either.
        foreach (var n in found)
        {
            ctx.RequireNoRestore(n.Profile);
            if (ctx.Running.GetState(n.Profile) != RunState.Closed)
                throw new InvalidOperationException(L.F("Close Claude and Claude Code in {0} first, then try again.", n.Profile.DisplayName));
        }
        foreach (var n in found)
            RetentionWriter.KeepLonger(n.Profile, PendingKeepLonger.OldestAgeDays(n.Sessions, ctx.Now), ctx.Running, ctx.Guard);
        return true;
    }
}
