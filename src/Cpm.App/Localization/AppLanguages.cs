// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Localization;

namespace Cpm.App;

/// <summary>The language files built into the app (Languages/*.lang, embedded as "lang/&lt;code&gt;.lang").</summary>
public static class AppLanguages
{
    private const string Prefix = "lang/";

    /// <summary>Opens "&lt;code&gt;.lang", or returns null when the app has no such language.</summary>
    public static Stream? Open(string fileName) =>
        typeof(AppLanguages).Assembly.GetManifestResourceStream(Prefix + fileName);

    /// <summary>Every language the app offers, English first, then by code: (code, name in that language).</summary>
    public static IReadOnlyList<(string Code, string Name)> Available()
    {
        var list = new List<(string, string)> { ("en", "English") };
        foreach (var res in typeof(AppLanguages).Assembly.GetManifestResourceNames()
                     .Where(r => r.StartsWith(Prefix, StringComparison.Ordinal) && r.EndsWith(".lang", StringComparison.Ordinal))
                     .OrderBy(r => r, StringComparer.Ordinal))
        {
            var code = res[Prefix.Length..^".lang".Length];
            using var s = Open(code + ".lang")!;
            using var reader = new StreamReader(s, Encoding.UTF8);
            list.Add((code, LangFile.Parse(reader.ReadToEnd()).Name ?? code));
        }
        return list;
    }
}
