// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Cpm.Core.Localization;

/// <summary>
/// Every text the user sees goes through here, with the English as the key: T (a text), F (a text with {0}
/// placeholders), P (a count). Ported from Disk Cleanup Helper. Numbers always use Western digits; in right-to-left
/// languages every inserted value (path, size, name) is wrapped in a left-to-right isolate so it stays in order.
/// </summary>
public static partial class L
{
    private sealed record Catalog(string Code, string? Name, bool Rtl, IReadOnlyDictionary<string, string> Map, string? Font = null);

    private static volatile Catalog _cat = new("en", "English", false, new Dictionary<string, string>());

    public static string Code => _cat.Code;
    public static string? Name => _cat.Name;
    public static bool IsRtl => _cat.Rtl;
    /// <summary>The fonts the language needs first ("@font"), or null for the app's default font.</summary>
    public static string? Font => _cat.Font;

    /// <param name="lang">The language for this run (switch or saved choice), or null for Windows' display language.</param>
    /// <param name="openLangFile">Opens "&lt;code&gt;.lang", or returns null when there is no such language.</param>
    public static void Init(string? lang, Func<string, Stream?> openLangFile)
    {
        _cat = Load(lang, openLangFile);
    }

    private static Catalog Load(string? lang, Func<string, Stream?> openLangFile)
    {
        var english = new Catalog("en", "English", false, new Dictionary<string, string>());
        var code = string.IsNullOrWhiteSpace(lang) ? FromCulture(openLangFile) : lang!;
        if (code == "en") return english;
        using var stream = openLangFile(code + ".lang");
        if (stream == null) return english;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var file = LangFile.Parse(reader.ReadToEnd());
        return new Catalog(code, file.Name, file.Rtl, file.Map, file.Font);
    }

    /// <summary>The translation of an English text, or the English text when there is none.</summary>
    public static string T(string en)
    {
        var cat = _cat;
        if (cat.Code == "en" || cat.Map.Count == 0) return en;
        var crlf = en.Contains("\r\n");
        var key = crlf ? en.Replace("\r\n", "\n") : en;
        if (!cat.Map.TryGetValue(key, out var tr) || tr == "=") return en;
        return crlf ? tr.Replace("\n", "\r\n") : tr;
    }

    /// <summary>T plus {0} {1} … (values kept left to right in right-to-left languages).</summary>
    public static string F(string en, params object[] args) => Fill(T(en), args, wrap: true);

    /// <summary>A count: one = the English singular, other = the English plural with {0}. The translation of "other"
    /// lists every form the language needs, split by " | ".</summary>
    public static string P(long n, string one, string other)
    {
        var cat = _cat;
        var fmt = n == 1 ? one : other;
        if (cat.Code != "en")
        {
            var tr = T(other);
            if (!ReferenceEquals(tr, other))
            {
                var forms = tr.Split(" | ");
                fmt = forms[Math.Min(forms.Length - 1, PluralRules.Index(cat.Code, n))];
            }
        }
        // A bare count reads correctly in right-to-left text; it is not wrapped.
        return Fill(fmt, new object[] { n.ToString("N0", CultureInfo.InvariantCulture) }, wrap: false);
    }

    /// <summary>Keeps a value in left-to-right order inside right-to-left text.</summary>
    /// <summary>A path or file name, shown left to right in a right-to-left language even when it holds right-to-left
    /// letters (a folder or profile with an Arabic name): its separators would be reordered otherwise.</summary>
    public static string LtrPath(string value) =>
        _cat.Rtl && !string.IsNullOrEmpty(value) ? LangFile.LtrStart + value + LangFile.LtrEnd : value;

    public static string Ltr(string value)
    {
        if (!_cat.Rtl || string.IsNullOrEmpty(value) || HasRtlLetters(value)) return value;
        return LangFile.LtrStart + value + LangFile.LtrEnd;
    }

    public static bool HasRtlLetters(string s)
    {
        foreach (var c in s)
            if ((c >= '֐' && c <= 'ࣿ') || (c >= 'יִ' && c <= '﷿') || (c >= 'ﹰ' && c <= '﻿')) return true;
        return false;
    }

    private static string Fill(string fmt, object[] args, bool wrap)
    {
        if (args.Length == 0) return fmt;
        return Holder().Replace(fmt, m =>
        {
            if (m.Value == "{{") return "{";
            if (m.Value == "}}") return "}";
            var i = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (i >= args.Length) return m.Value;
            var spec = m.Groups[2].Success ? m.Groups[2].Value : null;
            var s = args[i] is IFormattable f ? f.ToString(spec, CultureInfo.InvariantCulture) : Convert.ToString(args[i], CultureInfo.InvariantCulture) ?? "";
            var withUnit = s + m.Groups[3].Value;
            return wrap ? Ltr(withUnit) : withUnit;
        });
    }

    private static string FromCulture(Func<string, Stream?> open)
    {
        var ui = CultureInfo.CurrentUICulture;
        var traditional = false;
        for (var c = ui; !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            if (c.Name == "zh-Hant") traditional = true;
            if (c.Name.Equals("en", StringComparison.OrdinalIgnoreCase)) return "en";
            using var s = open(c.Name + ".lang");
            if (s != null) return c.Name;
        }
        if (traditional) return "en";
        using var two = open(ui.TwoLetterISOLanguageName + ".lang");
        return two != null ? ui.TwoLetterISOLanguageName : "en";
    }

    // {0}, {0:N1}, and a unit or % written right after it ("{0} GB", "{0}%"), which stays with the value.
    [GeneratedRegex(@"\{\{|\}\}|\{(\d+)(?::([^}]*))?\}(%| (?:MB/s|KB/s|GB|MB|KB|TB)(?![A-Za-z/]))?")]
    private static partial Regex Holder();
}
