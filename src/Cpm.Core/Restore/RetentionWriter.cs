// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using System.Text.Json.Nodes;
using Cpm.Core.Claude;
using Cpm.Core.Localization;
using Cpm.Core.Safety;

namespace Cpm.Core.Restore;

/// <summary>
/// "Keep longer" (SPEC R13): raises cleanupPeriodDays in the profile's Claude Code settings so restored sessions are
/// not deleted by Claude's retention. Never lowers it, never writes 0 (which some versions read as "delete at once"),
/// caps it at ten years, keeps every other key, and only writes while Claude and Claude Code are closed (R5).
/// </summary>
public static class RetentionWriter
{
    public const int Cap = 3650;

    public static void KeepLonger(Profile p, int oldestAgeDays, RunningDetector run, PathGuard g)
    {
        if (p.Paths.CodeConfig == null) throw new InvalidOperationException(L.T("This profile has no Claude Code folder."));
        if (run.GetState(p) != RunState.Closed)
            throw new InvalidOperationException(L.F("Close Claude and Claude Code in {0} first, then try again.", p.DisplayName));
        var path = Path.Combine(p.Paths.CodeConfig, "settings.json");
        var check = g.Check(path, GuardIntent.Write);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");

        JsonObject root;
        try { root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new JsonObject() : new JsonObject(); }
        catch (JsonException) { throw new InvalidOperationException(L.T("The profile's settings.json cannot be read, so it was not changed.")); }

        var current = root["cleanupPeriodDays"] is JsonValue v && v.TryGetValue<int>(out var days) && days > 0 ? days : Retention.Default.CleanupPeriodDays;
        root["cleanupPeriodDays"] = Math.Clamp(Math.Max(current, oldestAgeDays + 30), 1, Cap);
        Directory.CreateDirectory(p.Paths.CodeConfig);
        AtomicFile.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), keepBak: true, validateJson: true);
    }
}
