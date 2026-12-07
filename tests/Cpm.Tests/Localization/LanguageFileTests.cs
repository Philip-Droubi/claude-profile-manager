// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Cpm.Core.Localization;
using Xunit;

namespace Cpm.Tests.Localization;

/// <summary>
/// The language checks (Disk Cleanup Helper's lang-check, as tests), for each of the 17 translations: every text of the
/// app has its translation, the translations keep the placeholders, use Western digits, keep the units in English,
/// give every plural form the language needs, and nothing in the file is left over. When texts are missing,
/// obj/lang-todo-&lt;code&gt;.lang lists them, ready to fill. Each language also has its user guide.
/// </summary>
public partial class LanguageFileTests
{
    public static TheoryData<string> Languages() => new(TestLangs.Translated);

    /// <summary>Keys the code builds at run time (L.T of a constant or a value), so no literal names them.</summary>
    private static readonly string[] DynamicKeys =
    {
        Cpm.Core.Jobs.JobRunner.BusyMessageEn,
        Cpm.Core.Archive.ExclusionRules.NotAllowed, Cpm.Core.Archive.ExclusionRules.UndoHistory, Cpm.Core.Archive.ExclusionRules.NotSelected,
        "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",   // RelativeTime's months
        "cache",                                                                             // the demo's exclusion rule
        "refused",                                                                           // the guard's fallback reason
    };

    /// <summary>The backup's rule names, shown in its Customize step (L.T of the rule).</summary>
    private static IEnumerable<string> RuleNames => Cpm.Core.Archive.BackupAllowList.Never.Select(n => n.Rule);

    private static readonly Lazy<string> Root = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Cpm.App", "Languages", "ar.lang"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The repository was not found above " + AppContext.BaseDirectory);
    });

    private static string LangPath(string code) => Path.Combine(Root.Value, "src", "Cpm.App", "Languages", code + ".lang");

    private static string GuidePath(string code) => Path.Combine(Root.Value, "src", "Cpm.App", "ReadMe", "README." + code + ".txt");

    private static readonly Lazy<(SortedSet<string> Texts, SortedDictionary<string, string> Plurals)> Extracted = new(Extract);

    /// <summary>Every text of the app: L.T/L.F literals and L.P's plural text (with its singular) from the code, and
    /// {l:T '…'} from the XAML.</summary>
    internal static (SortedSet<string> Texts, SortedDictionary<string, string> Plurals) Extract()
    {
        var texts = new SortedSet<string>(StringComparer.Ordinal);
        var plurals = new SortedDictionary<string, string>(StringComparer.Ordinal);   // plural → singular
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root.Value, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
            var code = StripComments(File.ReadAllText(file));
            // Texts translated where they are shown: a running setting's kind, the guard's reasons.
            foreach (Match m in Marked().Matches(code)) texts.Add(Regex.Unescape(m.Groups[1].Value));
            foreach (Match m in Call().Matches(code))
            {
                var at = m.Index + m.Length;
                if (m.Groups[1].Value == "P")
                {
                    // L.P(n, "one", "other"): skip the count (it may hold parentheses), then two literals.
                    if (!SkipArgument(code, ref at) || !ReadLiteral(code, ref at, out var one) || !Comma(code, ref at) || !ReadLiteral(code, ref at, out var other)) continue;
                    plurals[other] = one;
                }
                else if (ReadLiteral(code, ref at, out var text)) texts.Add(text);
            }
        }
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root.Value, "src"), "*.axaml", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
            foreach (Match m in Xaml().Matches(File.ReadAllText(file))) texts.Add(m.Groups[1].Value);
        }
        foreach (var k in DynamicKeys.Concat(RuleNames)) texts.Add(k);
        foreach (var p in plurals.Keys) texts.Remove(p);   // a plural text is only a plural
        return (texts, plurals);
    }

    [GeneratedRegex(@"\bL\.(T|F|P)\(")]
    private static partial Regex Call();

    [GeneratedRegex(@"\b(?:Kind|GuardResult\.No)\(""((?:[^""\\]|\\.)*)""\)")]
    private static partial Regex Marked();

    [GeneratedRegex(@"\{l:T '([^']*)'\}")]
    private static partial Regex Xaml();

    // Line and block comments out (doc comments quote calls), strings kept.
    private static string StripComments(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '"')
            {
                var verbatim = i > 0 && s[i - 1] == '@';
                sb.Append(s[i++]);
                while (i < s.Length)
                {
                    if (!verbatim && s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[i]).Append(s[i + 1]); i += 2; continue; }
                    if (s[i] == '"')
                    {
                        if (verbatim && i + 1 < s.Length && s[i + 1] == '"') { sb.Append("\"\""); i += 2; continue; }
                        break;
                    }
                    sb.Append(s[i++]);
                }
                if (i < s.Length) sb.Append('"');
                continue;
            }
            if (s[i] == '\'' && i + 2 < s.Length)
            {
                // a char literal ('"', '\'', 'x'): copied whole, so its quote is not taken for a string
                var end = s[i + 1] == '\\' ? s.IndexOf('\'', i + 3) : (s[i + 2] == '\'' ? i + 2 : -1);
                if (end > i) { sb.Append(s, i, end - i + 1); i = end; continue; }
            }
            if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; sb.Append('\n'); continue; }
            if (s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*') { var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal); i = end < 0 ? s.Length : end + 1; continue; }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static void SkipSpace(string s, ref int i)
    {
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
    }

    private static bool ReadLiteral(string s, ref int i, out string value)
    {
        value = "";
        SkipSpace(s, ref i);
        if (i >= s.Length || s[i] != '"') return false;
        var sb = new StringBuilder();
        i++;
        while (i < s.Length && s[i] != '"')
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                var c = s[i + 1];
                sb.Append(c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', _ => c });
                if (c == 'u' && i + 5 < s.Length)
                {
                    sb.Length--;
                    sb.Append((char)Convert.ToInt32(s.Substring(i + 2, 4), 16));
                    i += 6;
                    continue;
                }
                i += 2;
                continue;
            }
            sb.Append(s[i++]);
        }
        i++;
        // A literal continued with + is not one key: not counted.
        var j = i;
        SkipSpace(s, ref j);
        if (j < s.Length && s[j] == '+') return false;
        value = sb.ToString();
        return true;
    }

    private static bool Comma(string s, ref int i)
    {
        SkipSpace(s, ref i);
        if (i >= s.Length || s[i] != ',') return false;
        i++;
        return true;
    }

    private static bool SkipArgument(string s, ref int i)
    {
        var depth = 0;
        for (; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '(') depth++;
            else if (c == ')') { if (depth == 0) return false; depth--; }
            else if (c == ',' && depth == 0) { i++; return true; }
            else if (c == '"') return false;   // the count is never a string
        }
        return false;
    }

    private static LangFile File_(string code) => LangFile.Parse(File.ReadAllText(LangPath(code), Encoding.UTF8));

    // The translation as written in the file (before <ltr> becomes isolates), for the checks on what the translator typed.
    private static Dictionary<string, string> Raw(string code)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        string? pending = null;
        foreach (var raw in File.ReadAllLines(LangPath(code), Encoding.UTF8))
        {
            var t = raw.Trim();
            if (t.StartsWith("en:", StringComparison.Ordinal)) { pending = t[3..].TrimStart(' ').Replace("<br>", "\n").Replace("<ltr>", "").Replace("</ltr>", ""); continue; }
            if (t.StartsWith(code + ":", StringComparison.Ordinal) && pending != null) { map.Add(pending, t[(code.Length + 1)..].TrimStart(' ')); pending = null; }
        }
        return map;
    }

    /// <summary>The plural forms a language lists, for the todo file.</summary>
    private static string FormNames(string code) => code switch
    {
        "ar" => "zero | one | two | few (3-10) | many (11-99) | other (100+)",
        "ru" or "uk" => "one (1, 21, 31 ...) | few (2-4, 22-24 ...) | many (0, 5-20, 25-30 ...)",
        "pl" => "one (1) | few (2-4, 22-24 ...) | many (0, 5-21, 25-31 ...)",
        "fr" or "pt-BR" or "fa" => "one (0 and 1) | other",
        _ => "one (1) | other",
    };

    /// <summary>A form used for one number only (Arabic's zero, one and two; "one" where it means just 1) may say the
    /// number in words and leave out {0}; the others must keep it.</summary>
    private static bool SingleNumber(string code, int form) => Enumerable.Range(0, 1000).Count(n => PluralRules.Index(code, n) == form) == 1;

    private static string Esc(string s) => s.Replace("\r\n", "\n").Replace("\n", "<br>");

    [Fact]
    public void All_eighteen_languages_and_guides_are_available_in_the_built_app()
    {
        Assert.Equal(18, TestLangs.All.Distinct().Count());
        var files = Directory.EnumerateFiles(Path.Combine(Root.Value, "src", "Cpm.App", "Languages"), "*.lang")
            .Select(f => Path.GetFileNameWithoutExtension(f)).OrderBy(c => c, StringComparer.Ordinal);
        Assert.Equal(TestLangs.Translated.OrderBy(c => c, StringComparer.Ordinal), files);
        Assert.Equal(TestLangs.All, Cpm.App.AppLanguages.Available().Select(l => l.Code));

        var guides = TestLangs.All.Select(c => c == "en" ? "readme/README.txt" : "readme/README." + c + ".txt");
        var resources = typeof(Cpm.App.AppLanguages).Assembly.GetManifestResourceNames()
            .Where(r => r.StartsWith("readme/", StringComparison.Ordinal));
        Assert.Equal(guides.Order(StringComparer.Ordinal), resources.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Visible_Xaml_text_and_accessibility_names_use_localization()
    {
        // These literals are proper names, addresses, filenames and a brand logo in the About view.
        string[] aboutLiterals = { "Profile Manager for Claude", "philip-droubi.github.io", "Philip Droubi | LinkedIn",
            "in", "linkedin.com/in/philip-droubi", "Philip Droubi | GitHub", "github.com/Philip-Droubi", "LICENSE.txt", "NOTICE.txt" };
        var bad = new List<string>();
        var app = Path.Combine(Root.Value, "src", "Cpm.App");
        foreach (var path in Directory.EnumerateFiles(app, "*.axaml", SearchOption.AllDirectories))
        {
            if (Path.GetRelativePath(app, path).Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin")) continue;
            var name = Path.GetFileName(path);
            foreach (var node in XDocument.Load(path).Descendants())
            {
                var values = node.Attributes().Where(a => a.Name.LocalName is "Text" or "Content" or "Title" or "Header"
                    or "Watermark" or "PlaceholderText" or "ToolTip.Tip" or "AutomationProperties.Name" or "AutomationProperties.HelpText")
                    .Select(a => a.Value);
                if (node.Name.LocalName is "TextBlock" or "Run" or "Span" or "Label" or "Button" or "ToolTip.Tip")
                    values = values.Concat(node.Nodes().OfType<XText>().Select(t => t.Value));
                foreach (var value in values.Select(v => v.Trim()))
                {
                    if (value.StartsWith('{') || !value.Any(char.IsLetter)) continue;
                    if (name == "HelpAboutView.axaml" && aboutLiterals.Contains(value)) continue;
                    bad.Add(name + " → " + value);
                }
            }
        }
        Assert.True(bad.Count == 0, "Use {l:T '...'} or a localized binding for these texts:\n" + string.Join("\n", bad));
    }

    [Theory, MemberData(nameof(Languages))]
    public void Each_language_file_has_its_name_direction_and_font(string code)
    {
        var f = File_(code);
        Assert.False(string.IsNullOrWhiteSpace(f.Name) || f.Name == code, code + " has no @name in its own language");
        Assert.Equal(TestLangs.Rtl.Contains(code), f.Rtl);
        Assert.Equal(code switch { "ja" => "Segoe UI, Yu Gothic UI", "ko" => "Segoe UI, Malgun Gothic", "zh-Hans" => "Segoe UI, Microsoft YaHei UI", _ => null }, f.Font);
    }

    [Theory, MemberData(nameof(Languages))]
    public void Every_ui_text_has_a_translation(string code)
    {
        var (texts, plurals) = Extracted.Value;
        var map = Raw(code);
        bool Missing(string key) => !map.TryGetValue(key, out var translation) || string.IsNullOrWhiteSpace(translation);
        var missing = texts.Where(Missing).ToList();
        var missingPlurals = plurals.Keys.Where(Missing).ToList();
        var todo = Path.Combine(Root.Value, "obj", "lang-todo-" + code + ".lang");
        if (missing.Count + missingPlurals.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Texts that " + code + ".lang does not have yet. Fill in each \"" + code + ":\" line and add the pairs to src/Cpm.App/Languages/" + code + ".lang.");
            sb.AppendLine("# Plurals (marked) list these forms: " + FormNames(code) + ".");
            foreach (var t in missing) sb.AppendLine("en: " + Esc(t)).AppendLine(code + ": ").AppendLine();
            foreach (var p in missingPlurals) sb.AppendLine("# plural (one: " + Esc(plurals[p]) + ")").AppendLine("en: " + Esc(p)).AppendLine(code + ": ").AppendLine();
            Directory.CreateDirectory(Path.Combine(Root.Value, "obj"));
            File.WriteAllText(todo, sb.ToString(), new UTF8Encoding(true));
        }
        else if (File.Exists(todo)) File.Delete(todo);
        Assert.True(missing.Count + missingPlurals.Count == 0,
            (missing.Count + missingPlurals.Count) + " texts have no " + code + " translation; obj/lang-todo-" + code + ".lang lists them. First: " + string.Join(" | ", missing.Concat(missingPlurals).Take(5)));
    }

    [GeneratedRegex(@"\{\d+(?:[,:][^}]*)?\}")]
    private static partial Regex Placeholder();

    [Theory, MemberData(nameof(Languages))]
    public void Commands_paths_and_filenames_stay_usable(string code)
    {
        string[] literals = ["CLAUDE_CONFIG_DIR", "CLAUDE.md", "claude.ai/download", "/resume",
            "Claude-*-OldBackup-*", "manifest.json", "settings.json", @"%LOCALAPPDATA%\ClaudeProfileManager", "SHA-256", "SHA256"];
        foreach (var (english, translation) in Raw(code))
        {
            if (translation == "=") continue;
            foreach (var literal in literals.Where(s => english.Contains(s, StringComparison.Ordinal)))
                Assert.True(translation.Contains(literal, StringComparison.Ordinal), $"{code}: {english} must retain {literal}");
        }
    }

    private static List<string> Holders(string s) => Placeholder().Matches(s).Select(m => Regex.Replace(m.Value, @"[,:].*\}", "}")).OrderBy(x => x).ToList();

    [Theory, MemberData(nameof(Languages))]
    public void Translations_keep_placeholders(string code)
    {
        var (_, plurals) = Extracted.Value;
        var bad = new List<string>();
        foreach (var (en, tr) in Raw(code))
        {
            if (tr == "=") continue;
            if (plurals.ContainsKey(en))
            {
                var forms = tr.Split(" | ");
                var allowed = Holders(en).ToHashSet();
                for (var i = 0; i < forms.Length; i++)
                {
                    var h = Holders(forms[i]);
                    if (h.Any(x => !allowed.Contains(x)) || (!SingleNumber(code, i) && !allowed.All(h.Contains))) bad.Add(en + " → " + forms[i]);
                }
                continue;
            }
            if (!Holders(en).SequenceEqual(Holders(tr))) bad.Add(en + " → " + tr);
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(20)));
    }

    private static bool NonWestern(char c) => c is >= '٠' and <= '٩' or >= '۰' and <= '۹' or >= '０' and <= '９' or >= '०' and <= '९';

    [Theory, MemberData(nameof(Languages))]
    public void No_non_western_digits(string code)
    {
        var bad = Raw(code).Where(kv => kv.Value.Any(NonWestern)).Select(kv => kv.Key).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(20)));
    }

    /// <summary>Unit words a translator might write instead of KB, MB, GB and TB (lang-check's list: Arabic, Persian,
    /// Urdu, Japanese, Korean, Chinese, Russian and Ukrainian, French).</summary>
    [GeneratedRegex(@"بايت|بایت|بائٹ|ك\.ب|م\.ب|ج\.ب|バイト|바이트|字节|байт|(?<!\p{L})(?:КБ|МБ|ГБ|ТБ)(?!\p{L})")]
    private static partial Regex TranslatedUnit();

    [GeneratedRegex(@"(?<!\p{L})(?:Ko|Mo|Go|To)(?!\p{L})")]
    private static partial Regex FrenchUnit();

    private static bool HasTranslatedUnit(string code, string text) => TranslatedUnit().IsMatch(text) || (code == "fr" && FrenchUnit().IsMatch(text));

    [Theory, MemberData(nameof(Languages))]
    public void Units_are_not_translated(string code)
    {
        var bad = new List<string>();
        foreach (var (en, tr) in Raw(code))
        {
            if (HasTranslatedUnit(code, tr)) bad.Add(en + " → " + tr);
            foreach (Match u in Unit().Matches(en))
                if (!tr.Contains(u.Value, StringComparison.Ordinal) && tr != "=") bad.Add(en + " → " + tr + " (no " + u.Value + ")");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(20)));
    }

    [GeneratedRegex(@"(?<![A-Za-z])(?:KB|MB|GB|TB)(?![A-Za-z])")]
    private static partial Regex Unit();

    [Theory, MemberData(nameof(Languages))]
    public void Plural_entries_have_every_form(string code)
    {
        var (_, plurals) = Extracted.Value;
        var raw = Raw(code);
        var bad = plurals.Keys.Where(p => raw.TryGetValue(p, out var t) && (t.Split(" | ").Length != PluralRules.FormCount(code) || t.Split(" | ").Any(string.IsNullOrWhiteSpace))).ToList();
        Assert.True(bad.Count == 0, PluralRules.FormCount(code) + " forms (" + FormNames(code) + ") needed:\n" + string.Join("\n", bad));
    }

    [Theory, MemberData(nameof(Languages))]
    public void No_unused_translations(string code)
    {
        var (texts, plurals) = Extracted.Value;
        var unused = Raw(code).Keys.Where(k => !texts.Contains(k) && !plurals.ContainsKey(k)).ToList();
        Assert.True(unused.Count == 0, unused.Count + " translations are not used: " + string.Join(" | ", unused.Take(10)));
    }

    [Theory, MemberData(nameof(Languages))]
    public void Each_language_has_its_user_guide(string code)
    {
        Assert.True(File.Exists(GuidePath(code)), "src/Cpm.App/ReadMe/README." + code + ".txt is missing");
        var guide = File.ReadAllText(GuidePath(code), Encoding.UTF8);
        var english = File.ReadAllText(Path.Combine(Root.Value, "src", "Cpm.App", "ReadMe", "README.txt"), Encoding.UTF8);
        var sourceHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(english.ReplaceLineEndings("\n"))));
        var reviews = File.ReadAllLines(Path.Combine(Root.Value, "tests", "Cpm.Tests", "Localization", "guide-sources.txt"));
        Assert.True(reviews.Contains(code + " " + sourceHash, StringComparer.Ordinal),
            "Review README." + code + ".txt against README.txt, then set its guide-sources.txt entry to: " + code + " " + sourceHash);
        Assert.NotEqual(english.Trim(), guide.Trim());
        // Names, paths, links and sizes stay as they are; digits stay Western.
        foreach (var kept in new[] { "Profile Manager for Claude", "https://github.com/Philip-Droubi", @"%LOCALAPPDATA%\ClaudeProfileManager", "LICENSE.txt", "NOTICE.txt", ".cpm", "Claude Code", "200 MB", "GNU" })
        {
            Assert.Contains(kept, english);
            Assert.True(guide.Contains(kept, StringComparison.Ordinal), "README." + code + ".txt lost \"" + kept + "\"");
        }
        Assert.False(guide.Any(NonWestern), "README." + code + ".txt has non-Western digits");
        Assert.False(HasTranslatedUnit(code, guide), "README." + code + ".txt translates a unit");
        Assert.True(guide.Split('\n').Length >= english.Split('\n').Length * 2 / 3, "README." + code + ".txt is much shorter than README.txt");
    }

    [Fact]
    public void The_extractor_finds_calls_across_lines_and_skips_comments()
    {
        var (texts, plurals) = Extracted.Value;
        Assert.Contains("{0} files changed since then. Undo moves them to the quarantine with the rest.", plurals.Keys);   // a call on two lines
        Assert.Contains("Measure sizes", texts);    // from the XAML
        Assert.DoesNotContain("text", texts);        // L.T("text") in a comment
        Assert.Contains(JobRunner(), texts);
    }

    private static string JobRunner() => Cpm.Core.Jobs.JobRunner.BusyMessageEn;
}
