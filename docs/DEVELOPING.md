# Profile Manager for Claude — developer guide

A desktop app for Windows 10/11 (and a Mac preview) that manages several Claude accounts on one computer. C# on
.NET 10 with Avalonia 12. Unofficial, not made by Anthropic.

`README.md` in the project root is the page visitors see on GitHub. Using an AI assistant on this code? Point it at
this file.

## Build

You need the .NET SDK 10.0.404 (`global.json` pins it). On the owner's PC it is in `D:\dotnet`, and `build.ps1` uses
it from there, because the machine PATH still has an old .NET 5 `dotnet.exe`. Elsewhere, set `CPM_DOTNET` to your
`dotnet.exe`, or have a .NET 10 SDK first on your PATH.

| Command | Result |
|---|---|
| `build.cmd -Rebuild` | builds the current version (from `version.txt`) into `builds\v<version>\`: the exe, `Docs/` (all guides and license files), and `Packages/` (Windows and Mac ZIPs). It prints the SHA-256. **Use this one for your own builds.** |
| `build.cmd` | builds the next version (0.1, 0.2 ...) and writes it to `version.txt` |
| `build.cmd -Major` | builds the next major version |

The build compiles, runs the tests (except the Heavy ones), publishes one self-contained, untrimmed exe, and then
checks the published exe itself: it must answer `--list --json` and carry the version from `version.txt`. Close the
app before building: an open exe cannot be replaced.

**The Mac app (preview) is built on this PC too**, with no Mac and no GitHub Actions. The build publishes the app for
`osx-arm64` (Apple Silicon) and `osx-x64` (Intel), makes a `.app` bundle of each (the publish output in
`Contents/MacOS`, `build/mac/Info.plist` with the version, the icon as `app.icns`), signs each bundle ad-hoc, and zips
both apps into `…-mac.zip` with Unix file modes (`--make-mac-zip`), so the Mac keeps the executables executable.
Signing uses [rcodesign](https://github.com/indygreg/apple-platform-rs) (apple-codesign 0.29.0, Windows x64), unpacked
into `tools\rcodesign\` (not in git). Without it the build skips the Mac zip and says so. An ad-hoc signed app is not
notarized: on the Mac, open it once with Privacy & Security > Open Anyway.

Tests on their own:

```
dotnet test tests/Cpm.Tests -m:1 --filter "Heavy!=1"
```

The developer's laptop has 8 GB of memory: run one heavy thing at a time (`-m:1`, no parallel builds).

## Folders

```
build.cmd, build.ps1     build (version number in version.txt)
global.json              SDK version
nuget.config             package source (nuget.org only)
Directory.Build.props    shared settings and package versions
LICENSE, NOTICE          GNU GPL v3; copyright, additional terms, unofficial notice, third-party notices
src/Cpm.Core/            all logic and platform code, no UI
src/Cpm.App/             the Avalonia app (exe: ClaudeProfileManager.exe)
tests/Cpm.Tests/         xunit v3 tests, including Avalonia headless UI tests
legacy/                  the two PowerShell scripts this app replaces (unchanged)
builds/, obj/, bin/      build output (not in git; safe to delete)
```

## Command-line switches

| Switch | What it does |
|---|---|
| `--list --json` | prints the profiles as JSON and exits (redirect or pipe it: the app is a GUI program) |
| `--sandbox <dir>` | uses `<dir>` as a fake user profile, so the real Claude data is never touched |

| `--uninstall` | removes the installed app (Settings > Apps runs it): asks first, keeps the profiles and Claude's data |
| `--updatefeed <https address or file>` | checks this release feed (GitHub's JSON) instead of GitHub; a local feed may point at a local file. For testing updates in a scratch folder with `--sandbox`. |

Only one copy of the app runs at a time (`Local\ClaudeProfileManager`); a second start brings the first window forward.
`--launch`, `--list`, `--uninstall` and `--snapshot` run beside it. A copy under `builds\` next to `build.ps1` never
updates itself. With `--sandbox`, the installer writes a `registry.json` in the sandbox instead of the real registry.

## Languages

The app has 18 languages (SPEC D5), the same as Disk Cleanup Helper: English (the code itself) and 17 language files
in `src/Cpm.App/Languages/`: `ar de es fa fr id it ja ko pl pt-BR ru tr uk ur vi zh-Hans`. Each language has a user guide,
`src/Cpm.App/ReadMe/README.<code>.txt` (English uses `README.txt`). The build copies the guides into `Docs/` beside the exe.

**Format of a `.lang` file** (UTF-8):
- header lines: `@name =` the language's own name; `@rtl = yes` for Arabic, Persian and Urdu; `@font =` the fonts it
  needs first (Japanese `Segoe UI, Yu Gothic UI`, Korean `Segoe UI, Malgun Gothic`, Chinese
  `Segoe UI, Microsoft YaHei UI`), so Han characters take that language's shapes;
- then pairs: an `en:` line with the exact English of the code, and a `<code>:` line with its translation;
- `=` as the whole translation keeps the English; `<br>` is a line break; `<ltr>…</ltr>` keeps a path or command left
  to right inside right-to-left text;
- a plural (`L.P`) lists every form the language needs, split by ` | `: Arabic zero | one | two | few | many | other;
  Russian, Ukrainian and Polish one | few | many; French, Brazilian Portuguese and Persian one (0 and 1) | other; the
  others one | other (`PluralRules`).

**Rules** (Disk Cleanup Helper's): placeholders `{0}` stay exactly; Western digits only; units stay in English (KB,
MB, GB, TB); "Claude", "Claude Code", "Cowork", "Windows" and other names, paths, commands and file names stay as
written; never soften a warning; do not add or drop information; the app's own names (tabs, buttons) are translated
the same everywhere; short labels.

**Checks.** `tests/Cpm.Tests/Localization/LanguageFileTests.cs` runs Disk Cleanup Helper's lang-check for every
language: every text has its translation, placeholders, digits, units, plural forms, nothing unused, and each user
guide keeps its names, links and numbers. When texts are missing it writes `obj/lang-todo-<code>.lang`, ready to fill
in and paste into the language file. The layout tests (`TestLangs`) render every tab, wizard step and dialog in English
and Arabic in both themes and widths, and in the other 16 once each (light, 960 px); no text may be cut off.

**A new or changed text** is added to every language file in the same change. Changing the English makes the old
pair "not used" and the new text "missing". Use localized bindings or `{l:T '…'}` for visible XAML text and
accessibility labels. Run `dotnet test tests/Cpm.Tests -m:1 --filter FullyQualifiedName~LanguageFileTests` for a
quick check. The full test suite and release build also exercise these checks.

**When the English user guide changes**, update each localized guide and review it against `README.txt`. Record the
source revision next to its language code in `tests/Cpm.Tests/Localization/guide-sources.txt` after reviewing that
guide. The test prints the expected line for each outdated guide. It uses SHA-256 of the English UTF-8 text with LF
line endings, so Windows and macOS checkouts agree. Code-only changes leave guide reviews valid.

## Backup speed (Task 15)

Measured with the heavy test `Backup_of_huge_transcript_stays_under_400MB` (`test.ps1 -Filter Heavy=1`) on the owner's PC
(8 GB RAM), 2026-11-21: a 300 MB transcript with one 200 MB line, `CompressionLevel.Optimal`.

| Fixture | Time | Archive | Working set grew |
|---|---|---|---|
| 300 MB synthetic transcript (repeated characters) | 2.9 s | < 1 MB | 207 MB |

The fixture is repetitive, so its ratio (over 300:1) says nothing about real transcripts; real JSONL text usually
compresses 5–10×. Re-measure on a real profile before the 1.0 release and add a row here.
