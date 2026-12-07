// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;

namespace Cpm.App.Cli;

/// <summary>
/// The command line. Public switches: --launch, --list [--json], --sandbox, --uninstall. Test switches: --snapshot,
/// --tab, --theme, --lang, --width, --layoutcheck, --demo, --updatefeed. Hidden: --diagnose-view, --relaunch-outside,
/// --updated, --make-icon, --make-mac-zip. An unknown switch, a missing value or a bad number is an ArgumentException naming it.
/// </summary>
public sealed record CliOptions(string? Launch, bool List, bool Json, string? Sandbox, string? Snapshot, int? Tab,
    string? Theme, string? Lang, int? Width, bool LayoutCheck, bool Demo, string? UpdateFeed, string? DiagnoseView,
    string? RelaunchOutside, string? Updated, bool Uninstall, string? MakeIcon, string? MakeMacZip = null)
{
    public static readonly CliOptions None = new(null, false, false, null, null, null, null, null, null, false, false,
        null, null, null, null, false, null);

    public static CliOptions Parse(string[] args)
    {
        var o = None;
        for (var i = 0; i < args.Length; i++)
        {
            var name = args[i];
            switch (name)
            {
                case "--list": o = o with { List = true }; break;
                case "--json": o = o with { Json = true }; break;
                case "--layoutcheck": o = o with { LayoutCheck = true }; break;
                case "--demo": o = o with { Demo = true }; break;
                case "--uninstall": o = o with { Uninstall = true }; break;
                case "--launch": o = o with { Launch = Value(args, ref i) }; break;
                case "--sandbox": o = o with { Sandbox = Value(args, ref i) }; break;
                case "--snapshot": o = o with { Snapshot = Value(args, ref i) }; break;
                case "--lang": o = o with { Lang = Value(args, ref i) }; break;
                case "--updatefeed": o = o with { UpdateFeed = Value(args, ref i) }; break;
                case "--diagnose-view": o = o with { DiagnoseView = Value(args, ref i) }; break;
                case "--updated": o = o with { Updated = Value(args, ref i) }; break;
                case "--make-icon": o = o with { MakeIcon = Value(args, ref i) }; break;
                case "--make-mac-zip": o = o with { MakeMacZip = Value(args, ref i) }; break;
                case "--relaunch-outside": o = o with { RelaunchOutside = Value(args, ref i, raw: true) }; break;
                case "--tab":
                    var tab = Number(args, ref i);
                    if (tab is < 0 or > 6) throw new ArgumentException($"--tab must be 0 to 6, not {tab}.");
                    o = o with { Tab = tab };
                    break;
                case "--width":
                    var width = Number(args, ref i);
                    if (width < 320) throw new ArgumentException($"--width must be at least 320, not {width}.");
                    o = o with { Width = width };
                    break;
                case "--theme":
                    var theme = Value(args, ref i).ToLowerInvariant();
                    if (theme is not ("light" or "dark" or "system"))
                        throw new ArgumentException($"--theme must be light, dark or system, not \"{theme}\".");
                    o = o with { Theme = theme };
                    break;
                default:
                    throw new ArgumentException($"Unknown switch: {name}");
            }
        }
        return o;
    }

    // The next token. --relaunch-outside carries a whole command line as one token, which may itself start with "--".
    private static string Value(string[] args, ref int i, bool raw = false)
    {
        var name = args[i];
        if (i + 1 >= args.Length || (!raw && args[i + 1].StartsWith("--", StringComparison.Ordinal)))
            throw new ArgumentException($"{name} needs a value.");
        return args[++i];
    }

    private static int Number(string[] args, ref int i)
    {
        var name = args[i];
        var text = Value(args, ref i);
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            throw new ArgumentException($"{name} needs a whole number, not \"{text}\".");
        return n;
    }
}
