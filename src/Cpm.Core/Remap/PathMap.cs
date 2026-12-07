// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Paths;

namespace Cpm.Core.Remap;

/// <summary>
/// The old → new folder table of a move (SPEC §11). A path is recognised in its three spellings — C:\x, C:/x and the
/// Git-Bash /c/x — and the longest mapped prefix wins, on a folder boundary (C:\Users\Al never matches
/// C:\Users\Alice). Matching ignores case (a Windows source). Only the matched prefix is replaced; the rest of the
/// value keeps its own case and slashes, and the new prefix is written in the value's spelling. Windows paths only in
/// 1.0; Windows ↔ Mac comes in 1.1.
/// </summary>
public sealed class PathMap
{
    private enum Style { Back, Forward, GitBash }

    private sealed record Entry(string From, string To);   // canonical "C:\x\y" (root "C:"), no trailing separator

    private readonly List<Entry> _entries = new();          // longest From first

    public bool IsEmpty => _entries.Count == 0;

    public void Add(string from, string to)
    {
        if (!TryAdd(from, to)) throw new ArgumentException("Only Windows paths can be mapped in this version: " + from + " → " + to);
    }

    private bool TryAdd(string from, string to)
    {
        var f = Canon(from, out _);
        var t = Canon(to, out _);
        if (f == null || t == null) return false;
        f = TrimEnd(f);
        t = TrimEnd(t);
        _entries.RemoveAll(e => e.From.Equals(f, StringComparison.OrdinalIgnoreCase));
        _entries.Add(new Entry(f, t));
        _entries.Sort((a, b) => b.From.Length.CompareTo(a.From.Length));
        return true;
    }

    /// <summary>&lt;oldConfig&gt;\projects\&lt;oldFolder&gt; → &lt;newConfig&gt;\projects\&lt;newFolder&gt;: a project's folder name follows its new cwd.</summary>
    public void AddProjectFolderRename(string oldConfig, string oldFolder, string newConfig, string newFolder) =>
        Add(TrimEnd(oldConfig.Replace('/', '\\')) + "\\projects\\" + oldFolder, TrimEnd(newConfig.Replace('/', '\\')) + "\\projects\\" + newFolder);

    /// <summary>The value with its mapped prefix replaced, or null when the value is not a path under a mapped folder.
    /// A value under an identity entry (the same folder on both sides) comes back exactly as written.</summary>
    public string? Map(string value)
    {
        var r = MapPrefix(value);
        if (r == null) return null;
        var (consumed, prefix) = r.Value;
        return consumed < 0 ? value : prefix + value[consumed..];
    }

    /// <summary>How many characters of <paramref name="value"/> the mapped prefix covers and what replaces them, so a
    /// caller can keep the rest of the value byte for byte. Consumed is -1 for an identity entry (nothing changes).</summary>
    internal (int Consumed, string Prefix)? MapPrefix(string value)
    {
        var canon = Canon(value, out var style);
        if (canon == null) return null;
        foreach (var e in _entries)
        {
            if (canon.Length < e.From.Length || !canon.StartsWith(e.From, StringComparison.OrdinalIgnoreCase)) continue;
            if (canon.Length > e.From.Length && canon[e.From.Length] != '\\') continue;
            if (e.From.Equals(e.To, StringComparison.OrdinalIgnoreCase)) return (-1, "");
            var consumed = e.From.Length;
            var prefix = Render(e.To, style);
            var rest = value.Length - consumed;
            // A root is "D:\", never the drive-relative "D:"; and "C:\" mapped to a folder loses its trailing separator.
            if (IsRoot(e.To) && rest == 0 && style != Style.GitBash) prefix += Sep(style);
            if (IsRoot(e.From) && !IsRoot(e.To) && rest == 1) consumed++;
            return (consumed, prefix);
        }
        return null;
    }

    /// <summary>Every path inside a longer text mapped, on boundaries ("Edited C:\React\a.ts" → "Edited D:\Code\a.ts").</summary>
    public string MapInText(string text)
    {
        if (IsEmpty || text.Length < 2) return text;
        StringBuilder? sb = null;
        var copied = 0;
        for (var i = 0; i < text.Length - 1; i++)
        {
            var style = StartAt(text, i);
            if (style == null) continue;
            foreach (var e in _entries)
            {
                var spelled = Render(e.From, style.Value);
                var length = MatchLength(text, i, spelled, out var width);
                if (length < 0) continue;
                var end = i + length;
                if (end < text.Length && !IsBoundary(text, end)) continue;
                if (!e.From.Equals(e.To, StringComparison.OrdinalIgnoreCase))   // an identity entry leaves the text alone
                {
                    var to = Render(e.To, style.Value);
                    if (IsRoot(e.To) && style != Style.GitBash && (end == text.Length || text[end] is not ('\\' or '/'))) to += Sep(style.Value);
                    if (width == 2) to = to.Replace("\\", "\\\\");
                    sb ??= new StringBuilder(text.Length + 32);
                    sb.Append(text, copied, i - copied).Append(to);
                    copied = end;
                }
                i = end - 1;
                break;
            }
        }
        if (sb == null) return text;
        sb.Append(text, copied, text.Length - copied);
        return sb.ToString();
    }

    /// <summary>
    /// The table for restoring a backup: old home → new home, each profile's old desktop and Claude Code folders → the
    /// target's, each moved project folder → the chosen one, and the project's folder under projects\ renamed to match
    /// its new cwd. Non-Windows paths are skipped (Windows ↔ Mac comes in 1.1).
    /// </summary>
    /// <param name="projectChoices">Old project folder → the folder chosen on this PC (Found or Choose…).</param>
    /// <param name="targetRoots">Profile id → (desktop data, Claude Code folder) on this PC.</param>
    public static PathMap FromManifest(Manifest m, UserRoots target, IReadOnlyDictionary<string, string> projectChoices,
        IReadOnlyDictionary<string, (string desktop, string config)> targetRoots)
    {
        var map = new PathMap();
        if (m.Source?.Home is { Length: > 0 } home) map.TryAdd(home, target.Home);
        foreach (var p in m.Profiles)
        {
            if (!targetRoots.TryGetValue(p.Id, out var roots)) continue;
            if (p.Roots.DesktopData != null) map.TryAdd(p.Roots.DesktopData, roots.desktop);
            if (p.Roots.CodeConfig != null) map.TryAdd(p.Roots.CodeConfig, roots.config);
        }
        // Choices may list one folder in two spellings (C:\React and C:\react): the first one counts.
        var choices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (oldCwd, chosen) in projectChoices) choices.TryAdd(oldCwd.TrimEnd('\\', '/'), chosen);
        foreach (var (oldCwd, chosen) in choices) map.TryAdd(oldCwd, chosen);
        foreach (var project in m.Projects)
        {
            // Every project whose cwd moves (chosen, or carried by the home or a root) gets its folder renamed.
            var newCwd = choices.TryGetValue(project.Cwd.TrimEnd('\\', '/'), out var picked) ? picked : map.Map(project.Cwd);
            if (newCwd == null || ProjectFolderName.Encode(newCwd) == project.Folder) continue;
            var profile = m.Profiles.FirstOrDefault(x => x.Id == project.Profile);
            if (profile?.Roots.CodeConfig == null || !targetRoots.TryGetValue(profile.Id, out var roots)) continue;
            if (Canon(profile.Roots.CodeConfig, out _) == null || Canon(roots.config, out _) == null) continue;
            map.AddProjectFolderRename(profile.Roots.CodeConfig, project.Folder, roots.config, ProjectFolderName.Encode(newCwd));
        }
        return map;
    }

    // "C:\x", "C:/x" (same length, separators made "\") or "/c/x" → "c:\x"; null when the value is not such a path.
    private static string? Canon(string value, out Style style)
    {
        style = Style.Back;
        if (value.Length >= 2 && char.IsAsciiLetter(value[0]) && value[1] == ':' && (value.Length == 2 || value[2] is '\\' or '/'))
        {
            style = value.Length > 2 && value[2] == '/' ? Style.Forward : Style.Back;
            return value.Replace('/', '\\');
        }
        if (value.Length >= 3 && value[0] == '/' && char.IsAsciiLetter(value[1]) && value[2] == '/')
        {
            style = Style.GitBash;
            return value[1] + ":" + value[2..].Replace('/', '\\');
        }
        return null;
    }

    private static string Render(string canonical, Style style) => style switch
    {
        Style.Forward => canonical.Replace('\\', '/'),
        Style.GitBash => "/" + char.ToLowerInvariant(canonical[0]) + canonical[2..].Replace('\\', '/'),
        _ => canonical,
    };

    private static bool IsRoot(string canonical) => canonical.Length == 2;

    private static string Sep(Style style) => style == Style.Back ? "\\" : "/";

    private static string TrimEnd(string canonical)
    {
        var t = canonical.TrimEnd('\\');
        return t.Length < 2 ? canonical : t;
    }

    // A path starts here: a drive letter or Git-Bash drive that is not glued to a word or a longer path.
    private static Style? StartAt(string text, int i)
    {
        var prev = i == 0 ? ' ' : text[i - 1];
        if (char.IsLetterOrDigit(prev) || prev is '_' or '\\' or '/' or '.' or '-') return null;
        if (char.IsAsciiLetter(text[i]) && text[i + 1] == ':' && i + 2 < text.Length && text[i + 2] is '\\' or '/')
            return text[i + 2] == '/' ? Style.Forward : Style.Back;
        if (text[i] == '/' && char.IsAsciiLetter(text[i + 1]) && i + 2 < text.Length && text[i + 2] == '/')
            return Style.GitBash;
        return null;
    }

    // The length of the text that spells `spelled` at `at` (separators may be "\\", "/" or a doubled "\\\\" as in JSON
    // printed inside text), or -1. Width is 2 when the text doubles its backslashes.
    private static int MatchLength(string text, int at, string spelled, out int width)
    {
        width = 0;
        var t = at;
        foreach (var b in spelled)
        {
            if (t >= text.Length) return -1;
            if (b is '\\' or '/')
            {
                if (text[t] == '/') { t++; continue; }
                if (text[t] != '\\') return -1;
                var run = t + 1 < text.Length && text[t + 1] == '\\' ? 2 : 1;
                if (width == 0) width = run;
                if (run < width) return -1;
                t += width;
                continue;
            }
            if (char.ToUpperInvariant(text[t]) != char.ToUpperInvariant(b)) return -1;
            t++;
        }
        if (width == 0) width = 1;
        return t - at;
    }

    // After a matched prefix: a separator, or the end of the path (space, quote, bracket, punctuation before a space).
    private static bool IsBoundary(string text, int at)
    {
        var c = text[at];
        if (c is '\\' or '/' || char.IsWhiteSpace(c) || "\"'`()[]{}<>,;|".Contains(c)) return true;
        if (c is '.' or ':' or '!' or '?') return at + 1 == text.Length || char.IsWhiteSpace(text[at + 1]) || "\"')]}".Contains(text[at + 1]);
        return false;
    }
}
