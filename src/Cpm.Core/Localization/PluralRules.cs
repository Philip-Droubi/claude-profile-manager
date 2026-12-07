// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Localization;

/// <summary>Which plural form a number takes, following the standard (CLDR) rules. Ported from Disk Cleanup Helper.</summary>
public static class PluralRules
{
    public static int Index(string code, long n)
    {
        long a = Math.Abs(n), d10 = a % 10, d100 = a % 100;
        switch (code)
        {
            case "ar":   // zero | one | two | few | many | other
                if (a == 0) return 0;
                if (a == 1) return 1;
                if (a == 2) return 2;
                if (d100 >= 3 && d100 <= 10) return 3;
                if (d100 >= 11 && d100 <= 99) return 4;
                return 5;
            case "ru":
            case "uk":   // one | few | many
                if (d10 == 1 && d100 != 11) return 0;
                if (d10 >= 2 && d10 <= 4 && (d100 < 12 || d100 > 14)) return 1;
                return 2;
            case "fr":
            case "pt-BR":
            case "fa":   // one (0 and 1) | other
                return a <= 1 ? 0 : 1;
            case "pl":   // one | few | many
                if (a == 1) return 0;
                if (d10 >= 2 && d10 <= 4 && (d100 < 12 || d100 > 14)) return 1;
                return 2;
            default:     // one | other
                return a == 1 ? 0 : 1;
        }
    }

    /// <summary>How many forms a language's plural translation must list.</summary>
    public static int FormCount(string code) => code switch
    {
        "ar" => 6,
        "ru" or "uk" or "pl" => 3,
        _ => 2,
    };
}
