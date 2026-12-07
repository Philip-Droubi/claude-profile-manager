// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Cpm.Core.Restore;

/// <summary>One setting that runs a program or grants rights. Id is "&lt;root&gt;/&lt;file&gt;:&lt;key path&gt;" or the file's own path.</summary>
public sealed record RunningSetting(string Id, string Kind, string Command)
{
    /// <summary>What the user ticks to keep this item: the id plus the SHA-256 of its exact value (or file bytes), so a
    /// tick never carries over to another value under the same id.</summary>
    public string Tick { get; init; } = "";
}

/// <summary>
/// SPEC R9: from a backup this app did not write, nothing that runs programs or grants rights comes back unless the user
/// ticks it item by item:
/// <list type="bullet">
/// <item>Claude Code settings: hooks, MCP servers (and "enable all project MCP servers"), the status line, fileSuggestion,
/// credential helpers, environment variables, plugins, "allow" permission rules, the permission mode and extra
/// directories; hooks/ and plugins/ files; skills, agents and commands whose front matter is anything but a few plain
/// harmless keys, or that run shell lines ("!`…`");</item>
/// <item>the projects map: allowed tools, MCP servers, folder trust;</item>
/// <item>the desktop side: MCP servers, the Cowork folder, preferences that unlock bypass mode or scheduled tasks, session
/// records' permission modes, permission updates and MCP servers, scheduled tasks, auto-trusted worktrees;</item>
/// <item>Cowork files that run programs, and Claude, git or editor settings in the Cowork folder.</item>
/// </list>
/// Deny rules only take rights away and stay. Runs on the staged files (laid out as &lt;root&gt;/&lt;rel&gt;) before anything
/// goes live. A file that cannot be read, cannot be written back unchanged or is too big to check stays out unless
/// ticked as a whole. What it takes out is listed in a ".restored-disabled.json" file that goes live too, so the user can
/// put an item back by hand.
/// </summary>
public static class RunningSettingsFilter
{
    /// <summary>A kind of setting, as the restore wizard shows it (translated there): marked so the language check finds it.</summary>
    internal static string Kind(string english) => english;

    private const string Settings = "codeConfig/settings.json";
    private const string DesktopConfig = "desktopData/claude_desktop_config.json";
    private const string Projects = "codeGlobalState/projects.json";
    private const string Worktrees = "desktopData/git-worktrees.json";
    private const string CoworkFolder = "coworkFiles";

    /// <summary>Where what is taken out of session records and scheduled tasks is listed: one file at the top of the
    /// desktop folder, away from the folders where Claude reads every "local_*.json".</summary>
    private const string DesktopRecord = "desktopData/claude-code-sessions.restored-disabled.json";

    /// <summary>Settings files and Markdown bigger than this are not read (R10): they are held back whole.</summary>
    private const long MaxRead = 16L << 20;

    private static readonly string[] Helpers = { "apiKeyHelper", "awsAuthRefresh", "awsCredentialExport", "otelHeadersHelper" };
    private static readonly string[] ProgramFolders = { "codeConfig/hooks", "codeConfig/plugins" };
    private static readonly string[] MarkdownFolders = { "codeConfig/skills", "codeConfig/agents", "codeConfig/commands" };
    private static readonly string[] RecordGrants =
    {
        "permissionMode", "chromePermissionMode", "sessionPermissionUpdates", "alwaysAllowedReasons", "remoteMcpServersConfig", "mcpServers",
        "allowedTools", "additionalDirectories", "enabledMcpjsonServers",
    };
    private static readonly string[] PreferenceGrants =
    {
        "bypassPermissionsGateByAccount", "ccdScheduledTasksEnabled", "coworkScheduledTasksEnabled", "launchPreviewAllowedOrigins", "coworkBrowserToolsEnabled",
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".rst", ".pdf", ".doc", ".docx", ".odt", ".rtf", ".xls", ".xlsx", ".ods", ".csv", ".tsv", ".ppt", ".pptx", ".odp",
        ".key", ".pages", ".numbers", ".epub", ".json", ".jsonl", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".svg", ".ico", ".tif", ".tiff",
        ".heic", ".heif", ".avif", ".psd", ".ai", ".eps", ".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg", ".mp4", ".mov", ".avi", ".mkv", ".webm",
        ".m4v", ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".html", ".htm", ".log", ".tex", ".bib", ".srt", ".vtt", ".ics", ".vcf",
        ".eml", ".drawio", ".fig", ".sketch", ".dwg", ".dxf", ".stl", ".obj", ".gltf", ".glb", ".woff", ".woff2", ".ttf", ".otf", ".sqlite", ".db",
        ".parquet",
    };

    // .json files that tools run commands from or build with, in a project kept in the Cowork folder.
    private static readonly HashSet<string> BuildFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "package.json", "package-lock.json", "global.json", "tsconfig.json", "jsconfig.json", "composer.json", "deno.json", "launchSettings.json",
        "project.json", "bower.json", "lerna.json", "nx.json", "turbo.json", "angular.json", "vercel.json", "netlify.json", "devcontainer.json",
    };

    /// <summary>Front-matter keys known to be harmless; anything else (hooks, allowed-tools, permissionMode, keys spelled
    /// with quotes, escapes, anchors, tags or nested values) means the file is held back.</summary>
    private static readonly HashSet<string> SafeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "description", "model", "color", "argument-hint", "license", "version", "when_to_use", "when-to-use",
        "disable-model-invocation", "author", "tags", "category", "title", "icon", "tools",
    };

    // A fenced block that Claude runs as shell when the skill or command is used: ```! or ~~~! (any length, anywhere).
    private static readonly Regex ShellFence = new(@"(`{3,}|~{3,})[ \t]*!", RegexOptions.CultureInvariant);

    private static readonly Regex PlainKey = new(@"^([A-Za-z][A-Za-z0-9_-]*)[ \t]*:(?:[ \t]+(.*))?$", RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, MaxDepth = 2048 };
    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 1000,
        AllowDuplicateProperties = false,   // JSON.parse keeps the last copy; this filter would see another one
    };

    private sealed record Item(RunningSetting Setting, JsonNode? Value, Action Remove);

    private sealed record JsonFile(string Rel, Func<JsonObject, string, List<Item>> Items, string? RecordAt);

    public static IReadOnlyList<RunningSetting> Find(string stagedDir) => Scan(stagedDir, null);

    /// <summary>Takes out every running setting whose tick is not in <paramref name="allowed"/>; returns what was taken out.</summary>
    public static IReadOnlyList<RunningSetting> Apply(string stagedDir, IReadOnlySet<string> allowed) => Scan(stagedDir, allowed);

    private static IEnumerable<JsonFile> JsonFiles(string dir)
    {
        yield return new JsonFile(Settings, SettingsItems, null);
        yield return new JsonFile(DesktopConfig, DesktopItems, null);
        yield return new JsonFile(Projects, ProjectItems, null);
        yield return new JsonFile(Worktrees, WorktreeItems, null);
        var desktop = Path.Combine(dir, "desktopData");
        foreach (var top in new[] { "claude-code-sessions", "local-agent-mode-sessions" })
        {
            var root = Path.Combine(desktop, top);
            if (!Directory.Exists(root)) continue;
            foreach (var f in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(f);
                var rel = "desktopData/" + Path.GetRelativePath(desktop, f).Replace('\\', '/');
                if (name.StartsWith("local_", StringComparison.OrdinalIgnoreCase)) yield return new JsonFile(rel, RecordItems, DesktopRecord);
                else if (name.Equals("scheduled-tasks.json", StringComparison.OrdinalIgnoreCase)) yield return new JsonFile(rel, TaskItems, DesktopRecord);
            }
        }
    }

    private static IReadOnlyList<RunningSetting> Scan(string dir, IReadOnlySet<string>? allowed)
    {
        var result = new List<RunningSetting>();
        var records = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        void Note(string at, JsonObject what)
        {
            if (!records.TryGetValue(at, out var list)) records[at] = list = new JsonArray();
            list.Add(what);
        }

        foreach (var file in JsonFiles(dir).ToList())
        {
            var path = Path.Combine(dir, file.Rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            var recordAt = file.RecordAt ?? file.Rel + ".restored-disabled.json";
            JsonObject? root = null;
            List<Item>? found = null;
            if (new FileInfo(path).Length <= MaxRead)
                try
                {
                    root = JsonNode.Parse(File.ReadAllText(path), documentOptions: Options) as JsonObject;
                    if (root != null)
                    {
                        found = file.Items(root, file.Rel);
                        _ = root.ToJsonString(Indented);   // it can be written back (no lone surrogates and the like)
                    }
                }
                catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or FormatException)
                {
                    root = null;
                }
            if (root == null || found == null)
            {
                var whole = WholeFile(file.Rel, path, Kind("settings file that cannot be checked"));
                if (allowed == null) result.Add(whole);
                else if (!allowed.Contains(whole.Tick))
                {
                    File.Delete(path);
                    Note(recordAt, new JsonObject { ["removedFile"] = file.Rel, ["reason"] = "the file cannot be read, written back or is too big, so it could not be checked" });
                    result.Add(whole);
                }
                continue;
            }
            if (allowed == null)
            {
                result.AddRange(found.Select(f => f.Setting));
                continue;
            }
            var removed = found.Where(f => !allowed.Contains(f.Setting.Tick)).ToList();
            if (removed.Count == 0) continue;
            var list = new JsonArray();
            foreach (var r in removed)
            {
                list.Add(new JsonObject { ["id"] = r.Setting.Id, ["kind"] = r.Setting.Kind, ["command"] = r.Setting.Command, ["value"] = r.Value?.DeepClone() });
                r.Remove();
                result.Add(r.Setting);
            }
            WriteDurable(path, root.ToJsonString(Indented));
            Note(recordAt, new JsonObject { ["file"] = file.Rel, ["removed"] = list });
        }

        foreach (var folder in ProgramFolders.Concat(MarkdownFolders).Append(CoworkFolder))
        {
            var path = Path.Combine(dir, folder.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(path)) continue;
            var deleted = new JsonArray();
            foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(path, file).Replace('\\', '/');
                var kind = folder switch
                {
                    "codeConfig/hooks" => Kind("hook file"),
                    "codeConfig/plugins" => Kind("plugin file"),
                    CoworkFolder => CoworkKind(rel),
                    _ => MarkdownKind(file),
                };
                if (kind == null) continue;
                var id = folder + "/" + rel;
                var setting = WholeFile(id, file, kind);
                if (allowed == null) { result.Add(setting); continue; }
                if (allowed.Contains(setting.Tick)) continue;
                File.Delete(file);
                deleted.Add(id);
                result.Add(setting);
            }
            // The Cowork folder's list goes with the Claude Code settings: the user's documents get no extra file.
            if (deleted.Count > 0) Note(folder == CoworkFolder ? "codeConfig/coworkFiles.restored-disabled.json" : folder + ".restored-disabled.json",
                new JsonObject { ["removedFiles"] = deleted });
        }

        foreach (var (at, list) in records)
        {
            var path = Path.Combine(dir, at.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WriteDurable(path, (list.Count == 1 ? list[0]!.DeepClone() : new JsonObject { ["files"] = list.DeepClone() }).ToJsonString(Indented));
        }
        return result;
    }

    // On the disk before the step that depends on it is written down.
    private static void WriteDurable(string path, string text)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(new UTF8Encoding(false).GetBytes(text));
        fs.Flush(true);
    }

    private static RunningSetting WholeFile(string id, string file, string kind)
    {
        using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new RunningSetting(id, kind, id) { Tick = id + "#" + Convert.ToHexString(SHA256.HashData(s)) };
    }

    private static Item Make(string id, string kind, string command, JsonNode? value, Action remove) =>
        new(new RunningSetting(id, kind, command) { Tick = id + "#" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value?.ToJsonString(Indented) ?? "null"))) },
            value, remove);

    // JavaScript's idea of "true": anything but null, false, 0 and "".
    private static bool Truthy(JsonNode? n) => n switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    // Truthy, and not an empty list, nor a map whose every value is false: what grants something.
    private static bool Granting(JsonNode? n) => n switch
    {
        JsonArray a => a.Count > 0,
        JsonObject o => o.Any(kv => Truthy(kv.Value)),
        _ => Truthy(n),
    };

    /// <summary>True when two session records are the same once the grants this filter takes out are left aside on
    /// both: the backup's copy of a session this PC already has.</summary>
    internal static bool SameRecordApartFromGrants(string live, string staged)
    {
        JsonObject? Read(string path)
        {
            try { return new FileInfo(path).Length <= MaxRead ? JsonNode.Parse(File.ReadAllText(path), documentOptions: Options) as JsonObject : null; }
            catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or IOException) { return null; }
        }
        var a = Read(live);
        var b = Read(staged);
        if (a == null || b == null) return false;
        // Only the grants the backup's copy no longer has (held back) are left aside; one it still has (ticked, or in one's
        // own backup) is compared like any other value.
        foreach (var key in RecordGrants)
            if (!b.ContainsKey(key)) a.Remove(key);
        try { return JsonNode.DeepEquals(a, b); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException) { return false; }
    }

    // Cowork files from a foreign backup come back without a tick only when they are a known kind of document, picture,
    // media, archive or plain data (not source code, build or config files, which a build in a project there would run),
    // in folders with ordinary names (no hidden ".x" folders, where Claude,
    // git or an editor keep their settings, and no "NAME~1" short names). Everything else is held back for ticking.
    internal static string? CoworkKind(string rel)
    {
        var segments = rel.Split('/');
        if (segments.Any(s => s.StartsWith('.') || s.Contains('~'))) return Kind("hidden or settings file in the Cowork folder");
        var ext = Path.GetExtension(segments[^1]);
        if (BuildFileNames.Contains(segments[^1])) return Kind("build or tool settings in the Cowork folder");
        return ext.Length > 0 && DocumentExtensions.Contains(ext) ? null : Kind("file of a kind that may run programs, in the Cowork folder");
    }

    // Skills, agents and commands are text, but their front matter can add hooks, pre-approve tools or set a permission
    // mode, and "!`…`" lines run shell commands when they are used.
    private static string? MarkdownKind(string file)
    {
        if (!file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return null;
        if (new FileInfo(file).Length > MaxRead) return Kind("Markdown too big to check");
        // Read as Claude reads it: UTF-8, whatever byte-order mark the file starts with. Zero bytes mean another encoding.
        var bytes = File.ReadAllBytes(file);
        if (bytes.Contains((byte)0)) return Kind("text in an encoding that was not checked");
        var text = new UTF8Encoding(false, false).GetString(bytes).Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.StartsWith('﻿')) text = text[1..];
        var front = FrontMatter(text);
        if (front != null && !SafeFrontMatter(front)) return Kind("skill, agent or command with settings beyond name and description");
        return text.Contains("!`", StringComparison.Ordinal) || ShellFence.IsMatch(text) ? Kind("skill, agent or command that runs programs") : null;
    }

    // The front matter from a first line "---" up to the next line that is "---" itself (all the rest when it never
    // closes). No parser reads less than that, so nothing it reads goes unchecked; "..." is not taken as an end.
    private static string? FrontMatter(string text)
    {
        var lines = text.Split('\n');
        var i = 0;
        while (i < lines.Length && Visible(lines[i]).Length == 0) i++;
        if (i >= lines.Length || !Visible(lines[i]).StartsWith("---", StringComparison.Ordinal)) return null;
        var end = i + 1;
        while (end < lines.Length && lines[end].TrimEnd() != "---") end++;
        return string.Join('\n', lines[(i + 1)..end]);
    }

    // A line without blanks and invisible format characters (byte-order marks, zero-width spaces), so neither can hide
    // an opening "---".
    private static string Visible(string line) =>
        new(line.Where(c => !char.IsWhiteSpace(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray());

    // Allow-list, so no YAML spelling can hide a key: only plain top-level keys from SafeKeys, each with a plain value
    // (which may go on over indented lines), a quoted value closed on its line, or a "|"/">" block of text.
    private static bool SafeFrontMatter(string front)
    {
        var block = false;
        var plain = false;
        foreach (var raw in front.Split('\n'))
        {
            var line = raw.TrimEnd();
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            if (char.IsWhiteSpace(line[0]))
            {
                if (block) continue;
                if (plain && !trimmed.Contains(": ", StringComparison.Ordinal) && !trimmed.EndsWith(':') && !trimmed.StartsWith("- ", StringComparison.Ordinal)
                    && trimmed != "-" && !trimmed.StartsWith("? ", StringComparison.Ordinal) && trimmed[0] is not ('&' or '*' or '!' or '{' or '[' or '"' or '\''))
                    continue;
                return false;
            }
            block = plain = false;
            var m = PlainKey.Match(line);
            if (!m.Success || !SafeKeys.Contains(m.Groups[1].Value)) return false;
            var value = m.Groups[2].Success ? m.Groups[2].Value.Trim() : "";
            if (value.Length == 0 || value[0] is '&' or '*' or '!' or '{' or '[' or '?' or '@' or '`' or '%') return false;
            if (value[0] is '|' or '>') { block = true; continue; }
            if (value[0] is '"' or '\'')
            {
                if (!ClosedOnLine(value)) return false;
                continue;
            }
            plain = true;
        }
        return true;
    }

    // A quoted value that ends on its own line (only spaces or a comment after the closing quote).
    private static bool ClosedOnLine(string value)
    {
        var q = value[0];
        for (var i = 1; i < value.Length; i++)
        {
            if (q == '"' && value[i] == '\\') { i++; continue; }
            if (value[i] != q) continue;
            if (q == '\'' && i + 1 < value.Length && value[i + 1] == '\'') { i++; continue; }
            var rest = value[(i + 1)..].Trim();
            return rest.Length == 0 || rest.StartsWith('#');
        }
        return false;
    }

    private static List<Item> SettingsItems(JsonObject root, string rel)
    {
        var list = new List<Item>();
        if (root["hooks"] is JsonObject hooks)
            foreach (var (ev, value) in hooks.ToList())
                list.Add(Make(rel + ":hooks." + ev, Kind("hook"), Commands(value), value, () =>
                {
                    hooks.Remove(ev);
                    if (hooks.Count == 0) root.Remove("hooks");
                }));
        else if (root["hooks"] is { } other)
            list.Add(Make(rel + ":hooks", Kind("hook"), Commands(other), other, () => root.Remove("hooks")));
        foreach (var key in new[] { "statusLine", "fileSuggestion" })
            if (root[key] is { } node)
                list.Add(Make(rel + ":" + key, key == "statusLine" ? Kind("status line") : Kind("file suggestion"), Commands(node), node, () => root.Remove(key)));
        foreach (var key in Helpers)
            if (root[key] is { } node)
                list.Add(Make(rel + ":" + key, Kind("credential helper"), Commands(node), node, () => root.Remove(key)));
        if (root["env"] is { } env)   // names only: the values may be tokens (R8)
            list.Add(Make(rel + ":env", Kind("environment variables"), Names(env), env, () => root.Remove("env")));
        if (root["permissions"] is JsonObject perms)
            foreach (var (key, kind) in new[] { ("allow", Kind("permission rule")), ("defaultMode", Kind("permission mode")), ("additionalDirectories", Kind("permission rule")) })
                if (perms[key] is { } node)
                    list.Add(Make(rel + ":permissions." + key, kind, Commands(node), node, () => perms.Remove(key)));
        foreach (var key in new[] { "enabledPlugins", "enabledMcpjsonServers", "enableAllProjectMcpServers" })
            if (root[key] is { } node)
                list.Add(Make(rel + ":" + key, key == "enabledPlugins" ? Kind("plugin") : Kind("MCP server"), key == "enableAllProjectMcpServers" ? key : Names(node), node,
                    () => root.Remove(key)));
        list.AddRange(Servers(root, rel + ":", ""));
        return list;
    }

    private static List<Item> DesktopItems(JsonObject root, string rel)
    {
        var list = Servers(root, rel + ":", "");
        if (root["coworkUserFilesPath"] is { } cowork)   // which folder Cowork may read and write
            list.Add(Make(rel + ":coworkUserFilesPath", Kind("Cowork folder"), Commands(cowork), cowork, () => root.Remove("coworkUserFilesPath")));
        if (root["preferences"] is JsonObject prefs)
            foreach (var key in PreferenceGrants)
                if (prefs[key] is { } node && Granting(node))
                    list.Add(Make(rel + ":preferences." + key, key.Contains("Scheduled", StringComparison.Ordinal) ? Kind("scheduled tasks") : Kind("permission mode"),
                        key, node, () => prefs.Remove(key)));
        return list;
    }

    private static List<Item> ProjectItems(JsonObject root, string rel)
    {
        var list = new List<Item>();
        foreach (var (key, value) in root.ToList())
        {
            if (value is not JsonObject project) continue;
            foreach (var field in new[] { "allowedTools", "enabledMcpjsonServers", "enableAllProjectMcpServers" })
                if (project[field] is { } node)
                    list.Add(Make(rel + ":" + key + "." + field, field == "allowedTools" ? Kind("permission rule") : Kind("MCP server"), Commands(node), node, () => project.Remove(field)));
            // Trusting a folder lets its own .claude settings (hooks included) run without asking.
            foreach (var field in new[] { "hasTrustDialogAccepted", "hasClaudeMdExternalIncludesApproved" })
                if (project[field] is { } node && Truthy(node))
                    list.Add(Make(rel + ":" + key + "." + field, Kind("folder trust"), key, node, () => project.Remove(field)));
            list.AddRange(Servers(project, rel + ":", key + "."));
        }
        return list;
    }

    private static List<Item> WorktreeItems(JsonObject root, string rel)
    {
        var list = new List<Item>();
        if (root["worktrees"] is not JsonObject worktrees) return list;
        foreach (var (name, value) in worktrees.ToList())
            if (value is JsonObject wt && wt["autoTrusted"] is { } node && Truthy(node))
                list.Add(Make(rel + ":worktrees." + name + ".autoTrusted", Kind("folder trust"), Commands(wt["path"]) is { Length: > 0 } p ? p : name, node,
                    () => wt.Remove("autoTrusted")));
        return list;
    }

    // A session record: resumed, it would run with the permission mode, rules and MCP servers it carries.
    private static List<Item> RecordItems(JsonObject root, string rel)
    {
        var list = new List<Item>();
        foreach (var key in RecordGrants)
        {
            if (root[key] is not { } node || !Granting(node)) continue;
            if (key.EndsWith("ermissionMode", StringComparison.Ordinal) && node is JsonValue v && v.TryGetValue<string>(out var mode) && mode == "default") continue;
            list.Add(Make(rel + ":" + key, key == "permissionMode" ? Kind("permission mode") : key.Contains("Mcp", StringComparison.Ordinal) ? Kind("MCP server") : Kind("permission rule"),
                Commands(node), node, () => root.Remove(key)));
        }
        return list;
    }

    // Scheduled tasks run a prompt on their own, on their schedule.
    private static List<Item> TaskItems(JsonObject root, string rel)
    {
        var list = new List<Item>();
        if (root["scheduledTasks"] is not JsonArray tasks) return list;
        var i = 0;
        foreach (var task in tasks.ToList())
        {
            var id = (task as JsonObject)?["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "#" + i;
            i++;
            var shown = Text((task as JsonObject)?["prompt"]) ?? Text((task as JsonObject)?["name"]) ?? Commands(task);
            list.Add(Make(rel + ":scheduledTasks." + id, Kind("scheduled task"), shown, task, () => tasks.Remove(task)));
        }
        return list;
    }

    // Each entry of an "mcpServers" object: "command arg1 arg2 …" (or its url).
    private static List<Item> Servers(JsonObject owner, string idPrefix, string keyPrefix)
    {
        var list = new List<Item>();
        if (owner["mcpServers"] is not { } any) return list;
        if (any is not JsonObject servers)
        {
            list.Add(Make(idPrefix + keyPrefix + "mcpServers", Kind("MCP server"), Commands(any), any, () => owner.Remove("mcpServers")));
            return list;
        }
        foreach (var (name, value) in servers.ToList())
        {
            var command = value is JsonObject s
                ? string.Join(" ", new[] { Text(s["command"]) ?? Text(s["url"]) }.Concat(s["args"] is JsonArray args ? args.Select(Text) : Array.Empty<string?>()).Where(x => !string.IsNullOrEmpty(x)))
                : Commands(value);
            list.Add(Make(idPrefix + keyPrefix + "mcpServers." + name, Kind("MCP server"), command, value, () =>
            {
                servers.Remove(name);
                if (servers.Count == 0) owner.Remove("mcpServers");
            }));
        }
        return list;
    }

    // Every "command" string under a node (or the node itself when it is a string), for the user to read.
    private static string Commands(JsonNode? node)
    {
        var found = new List<string>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonValue v when v.TryGetValue<string>(out var s): found.Add(s); break;
                case JsonValue v: found.Add(v.ToJsonString()); break;
                case JsonObject o:
                    if (o["command"] is JsonValue c && c.TryGetValue<string>(out var cmd)) { found.Add(cmd); break; }
                    foreach (var (_, child) in o) Walk(child);
                    break;
                case JsonArray a:
                    foreach (var child in a) Walk(child);
                    break;
            }
        }
        Walk(node);
        return string.Join("; ", found);
    }

    private static string Names(JsonNode? node) => node is JsonObject o ? string.Join(", ", o.Select(kv => kv.Key)) : Commands(node);

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
