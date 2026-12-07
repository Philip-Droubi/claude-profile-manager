// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.RegularExpressions;

namespace Cpm.Core.Localization;

/// <summary>
/// A language file (the Disk Cleanup Helper format): "@name", "@rtl" and "@font" header lines, then pairs of an "en:" line (the
/// exact English) and a "&lt;code&gt;:" line (its translation). "=" keeps the English; plural forms are split by " | ";
/// "&lt;br&gt;" is a line break and "&lt;ltr&gt;…&lt;/ltr&gt;" keeps a command or path left to right.
/// </summary>
public sealed partial class LangFile
{
    public const string LtrStart = "⁦", LtrEnd = "⁩";   // left-to-right isolate ... pop directional isolate

    public Dictionary<string, string> Map { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Head { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool Rtl => Head.TryGetValue("rtl", out var v) && v == "yes";
    public string? Name => Head.TryGetValue("name", out var v) ? v : null;
    /// <summary>"@font": the fonts a language needs before the default one (Chinese, Japanese, Korean).</summary>
    public string? Font => Head.TryGetValue("font", out var v) && v.Length > 0 ? v : null;

    public static LangFile Parse(string text)
    {
        var f = new LangFile();
        string? pending = null;
        foreach (var raw in text.Split('\n'))
        {
            var t = raw.TrimEnd('\r').Trim();
            if (t.Length == 0 || t.StartsWith('#')) continue;
            if (t.StartsWith('@'))
            {
                var eq = t.IndexOf('=');
                if (eq > 1) f.Head[t[1..eq].Trim()] = t[(eq + 1)..].Trim();
                continue;
            }
            var colon = t.IndexOf(':');
            if (colon < 2 || colon > 8) continue;
            var tag = t[..colon];
            var value = t[(colon + 1)..];
            if (value.StartsWith(' ')) value = value[1..];
            value = value.Replace("<br>", "\n");
            if (tag == "en") { pending = value.Replace("<ltr>", "").Replace("</ltr>", ""); continue; }
            value = value.Replace("<ltr>", LtrStart).Replace("</ltr>", LtrEnd);
            if (f.Rtl) value = TypedValue().Replace(value, m => LtrStart + m.Value + LtrEnd);
            if (pending != null && value.Length > 0) f.Map[pending] = value;
            pending = null;
        }
        return f;
    }

    // A number with a unit typed into a right-to-left translation ("16 GB"), which would otherwise show as "GB 16".
    // Placeholders ({0} GB) and text already inside an isolate are skipped.
    [GeneratedRegex(@"(?<![\w⁦{.,\-–])\d+(?:[.,]\d+)?(?:%| (?:MB/s|KB/s|GB|MB|KB|TB)(?![A-Za-z/]))")]
    private static partial Regex TypedValue();
}
