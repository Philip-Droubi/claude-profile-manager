// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.ViewModels;
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Restore;

namespace Cpm.App.TestHooks;

/// <summary>
/// Made-up data for --demo and the snapshot tests, so screenshots never show anyone's real profiles, e-mails or
/// paths. Later tasks add demo sessions and backups here.
/// </summary>
public static partial class DemoData
{
    private const long Gb = 1L << 30, Mb = 1L << 20;

    public static void Fill(MainViewModel vm)
    {
        var now = DateTime.UtcNow;
        var main = Card(vm, Profile.MainId, "Main", true, ProfileColors.Palette[0], "alex@example.com", StatusKind.Running,
            new ProfileSize(11 * Gb + 300 * Mb, 1 * Gb + 120 * Mb, 86), null, now);
        var work = Card(vm, "work-acme", "Work – Acme", false, ProfileColors.Palette[1], "alex@example.com", StatusKind.Closed,
            new ProfileSize(5 * Gb + 600 * Mb, 520 * Mb, 41), now.AddDays(-2), now, org: "Acme");
        var client = Card(vm, "client-lina", "Client – Lina", false, ProfileColors.Palette[7], L.T("Not signed in"), StatusKind.CodeRunning,
            new ProfileSize(1 * Gb + 900 * Mb, 164 * Mb, 9), now.AddDays(-9), now);
        vm.Profiles.ShowDemo(new[] { main, work, client }, leftovers: 1);
        vm.Sessions.SetSessions(Sessions(now));
        _ = vm.Backup.LoadAsync();
        _ = vm.Cleanup.MeasureAsync();

        vm.InfoBars.Add(new InfoBarViewModel(L.T("Demo mode: the data shown is made up. Nothing on this PC is read or changed.")));
        vm.AddLog(L.T("Demo mode started."));
        vm.AddLog(L.P(3, "Found {0} profile.", "Found {0} profiles."));
    }

    /// <summary>Made-up sessions across the three demo profiles, with every kind of chip.</summary>
    public static IReadOnlyList<(Cpm.Core.Sessions.SessionInfo, string)> Sessions(DateTime now)
    {
        Cpm.Core.Sessions.SessionInfo S(string profile, Cpm.Core.Sessions.SessionKind kind, string id, string title, string project,
            double ageDays, long kb, bool archived = false, bool hidden = false, bool missing = false, bool folderGone = false, int? deletes = null) =>
            new(profile, kind, id, id, @"C:\Users\Alex\Projects\" + project, title, now.AddDays(-ageDays - 2), now.AddDays(-ageDays), "claude-opus-5-5",
                archived, hidden, hidden ? @"other-account\other-org" : null,
                missing ? null : @"C:\Users\Alex\.claude\projects\C--Users-Alex-Projects-" + project + @"\" + id + ".jsonl",
                kb * 1024, missing, folderGone, deletes);
        var k = Cpm.Core.Sessions.SessionKind.DesktopCode;
        var c = Cpm.Core.Sessions.SessionKind.Cli;
        return new (Cpm.Core.Sessions.SessionInfo, string)[]
        {
            (S("main", k, "local_1", "Shop checkout: fix the coupon total", "shop", 0.2, 4200), "Main"),
            (S("main", k, "local_2", "Add dark mode to the dashboard", "dashboard", 1.5, 2600), "Main"),
            (S("main", c, "c3", "Write tests for the invoice parser", "invoices", 25, 900, deletes: 5), "Main"),
            (S("main", k, "local_4", "Plan the database migration", "shop", 9, 7300, archived: true), "Main"),
            (S("work-acme", k, "local_5", "Release notes for 2.4", "acme-web", 2, 1300), "Work – Acme"),
            (S("work-acme", k, "local_6", "Old account: onboarding flow", "acme-web", 40, 640, hidden: true), "Work – Acme"),
            (S("work-acme", c, "c7", "Speed up the CI pipeline", "acme-ci", 12, 300, deletes: 18), "Work – Acme"),
            (S("client-lina", k, "local_8", "Landing page copy review", "lina-site", 3, 210, folderGone: true), "Client – Lina"),
            (S("client-lina", k, "local_9", "Contact form spam filter", "lina-site", 6, 0, missing: true), "Client – Lina"),
            (S("client-lina", c, "c10", "Image resize script", "lina-tools", 28, 120, deletes: 2), "Client – Lina"),
        };
    }

    /// <summary>The backups list and the back-up wizard in demo mode: made-up backups; nothing is read or written.</summary>
    public static IBackupBackend BackupBackend() => new DemoBackup();

    private sealed class DemoBackup : IBackupBackend
    {
        private const string Folder = @"D:\Claude Backups";
        private static readonly DateTime Now = DateTime.UtcNow;
        private readonly FinishedRestore _restore = new(@"C:\Users\Alex\AppData\Local\ClaudeProfileManager\journal\demo.json", "work-acme",
            RestoreTarget.Replace, Now.AddHours(-3), new[] { @"C:\Users\Alex\.claude-work-acme\CLAUDE.md" });
        private readonly HashSet<string> _running = new() { Profile.MainId };

        public IReadOnlyList<BackupProfileChoice> Profiles { get; } = new[]
        {
            new BackupProfileChoice(Profile.MainId, "Main"), new BackupProfileChoice("work-acme", "Work – Acme"), new BackupProfileChoice("client-lina", "Client – Lina"),
        };
        public string BackupFolder => Folder;
        public bool PasswordByDefault => true;
        public IDriveFacts Drives { get; } = new DemoDrives();
        public string ClaudeDriveRoot => @"C:\";
        public IReadOnlyList<string> FolderSuggestions { get; } = new[] { Folder, @"E:\Claude Backups" };
        public void SaveFolder(string folder) { }

        public Task<BackupPlan> PlanAsync(BackupOptions o, CancelFlag? c = null)
        {
            var files = new List<PlannedFile>();
            foreach (var id in o.ProfileIds)
            {
                files.Add(new(@"C:\demo\" + id + @"\a.json", "desktopData", "claude-code-sessions/local_1.json", 380 * Mb, false, true, id));
                files.Add(new(@"C:\demo\" + id + @"\b.jsonl", "codeConfig", "projects/C--Users-Alex-Projects-shop/local_1.jsonl", 640 * Mb, true, false, id));
                files.Add(new(@"C:\demo\" + id + @"\c", "codeConfig", "file-history/s1/f1", 120 * Mb, false, false, id));
            }
            files.Add(new(@"C:\demo\cowork\notes.docx", "coworkFiles", "notes.docx", 45 * Mb, false, false, null));
            var keep = files.Where(f => (o.IncludeFileHistory || !f.Rel.StartsWith("file-history/", StringComparison.Ordinal))
                                        && (o.IncludeCoworkFiles || f.Root != "coworkFiles")
                                        && !(f.DesktopPart && o.SkipDesktopFor != null && o.SkipDesktopFor.Contains(f.ProfileId!))).ToList();
            var blockers = new List<string>();
            if (o.Preset == BackupPreset.FullCopyThisPc && string.IsNullOrEmpty(o.Password))
                blockers.Add(L.T("A full copy holds your sign-in, so it needs a password."));
            foreach (var p in Profiles.Where(p => _running.Contains(p.Id) && o.ProfileIds.Contains(p.Id) && !(o.SkipDesktopFor?.Contains(p.Id) ?? false)))
                blockers.Add(L.F("Close Claude ({0}) to back up its app data, or choose to back up only the Claude Code sessions.", p.Name));
            var excluded = new[] { new Exclusion("cache", 1840, 2 * Gb + 300 * Mb), new Exclusion("sign-in", 12, 40 * Mb) };
            var warnings = new[] { L.T("This folder is synced to the cloud (OneDrive, Dropbox or Google Drive). The backup will be uploaded there too; use a password if that matters.") };
            return Task.FromResult(new BackupPlan(keep, excluded, keep.Sum(f => f.Size), blockers, warnings, @"C:\Users\Alex",
                Array.Empty<ManifestProfile>(), Array.Empty<ManifestProject>(), Array.Empty<ManifestSession>()));
        }

        public Task<IReadOnlyList<BackupProfileChoice>> RunningAsync(IReadOnlyList<string> ids) =>
            Task.FromResult<IReadOnlyList<BackupProfileChoice>>(Profiles.Where(p => _running.Contains(p.Id) && ids.Contains(p.Id)).ToList());

        public Task<bool> CloseAsync(string id)
        {
            _running.Remove(id);
            return Task.FromResult(true);
        }

        public Task<JobResult> WriteAsync(BackupOptions o, IProgressSink sink) =>
            Task.FromResult(new JobResult(JobOutcome.Done, null, new BackupResult(Folder + @"\Work – Acme 2026-11-23 1030.cpm", 1 * Gb + 200 * Mb,
                o.OnlySessionIds != null ? Array.Empty<string>()
                    : new[] { "claude-code-sessions/local_7.json: The process cannot access the file because another process is using it." },
                Array.Empty<string>())));

        public void Cancel() { }

        public Task<JobResult> CheckAsync(string path, string? password, IProgressSink sink) =>
            Task.FromResult(new JobResult(JobOutcome.Done, null, new VerifyResult(true, Array.Empty<string>())));

        public void ShowInFolder(string path) { }

        public Task<IReadOnlyList<BackupEntry>> ListAsync() => Task.FromResult<IReadOnlyList<BackupEntry>>(new[]
        {
            new BackupEntry(@"C:\Users\Alex\AppData\Local\ClaudeProfileManager\automatic-backups\20261123-093000-work-acme", "work-acme",
                Now.AddHours(-3), 6 * Gb + 100 * Mb, false, BackupCatalog.AutomaticStatus, true),
            new BackupEntry(Folder + @"\Work – Acme 2026-11-21 1830.cpm", null, Now.AddDays(-2), 1 * Gb + 200 * Mb, true, BackupCatalog.Locked, false),
            new BackupEntry(Folder + @"\Profiles 2026-11-14 0900.cpm", "Main, Work – Acme, Client – Lina", Now.AddDays(-9), 3 * Gb + 700 * Mb, false, BackupCatalog.Ok, false),
            new BackupEntry(Folder + @"\Client – Lina 2026-10-02 1215.cpm", null, Now.AddDays(-52), 210 * Mb, false, BackupCatalog.Damaged, false),
        });

        public Task<IReadOnlyList<FinishedRestore>> UndoableAsync() => Task.FromResult<IReadOnlyList<FinishedRestore>>(new[] { _restore });
        public FinishedRestore? RestoreOf(BackupEntry automatic, IReadOnlyList<FinishedRestore> undoable) => undoable.FirstOrDefault();
        public Task<string?> UndoAsync(FinishedRestore f) => Task.FromResult<string?>(null);
        public long? LowMemoryFreeMb() => null;
        public bool FolderExists(string path) => true;
        public string? HintOf(string path) => path.EndsWith("1830.cpm", StringComparison.Ordinal) ? "the usual one" : null;
    }

    /// <summary>The demo backup the restore wizard opens: protected, from another PC, with settings that run programs,
    /// sessions that already exist and old sessions, so every step shows.</summary>
    public const string DemoBackupPath = @"D:\Claude Backups\Work – Acme 2026-11-21 1830.cpm";

    /// <summary>The restore wizard in demo mode (and the snapshot tests): every step works, nothing is read or written.</summary>
    public static IRestoreBackend RestoreBackend() => new DemoRestore();

    private sealed class DemoRestore : IRestoreBackend
    {
        private static readonly DateTime Now = DateTime.UtcNow;

        private static readonly Manifest Backup = new()
        {
            BackupId = "demo",
            CreatedUtc = Now.AddDays(-2),
            App = new ManifestApp("1.0"),
            Source = new ManifestSource("Windows", "11", "OLD-LAPTOP", @"C:\Users\alex.old", "windows", new ManifestClaudeDesktop("Msix", "1.2", null), new ManifestClaudeCode(null)),
            Profiles = new()
            {
                new ManifestProfile("work-acme", "Work – Acme", false, ProfileColors.Palette[1], null, new ManifestAccount("alex@example.com", "Acme", "acc-demo", "org-demo"),
                    new ManifestRoots(@"C:\Users\alex.old\AppData\Roaming\Claude-work-acme", @"C:\Users\alex.old\.claude-work-acme", null, null), 30),
            },
            Projects = new()
            {
                new ManifestProject("work-acme", @"C:\Users\alex.old\Projects\shop", "C--Users-alex-old-Projects-shop", 12, 300 * Mb),
                new ManifestProject("work-acme", @"D:\work\api", "D--work-api", 4, 80 * Mb),
            },
            Sessions = new()
            {
                new ManifestSession("work-acme", "DesktopCode", "local_1", "c1", @"C:\Users\alex.old\Projects\shop", "Checkout page", Now.AddDays(-3)),
                new ManifestSession("work-acme", "Cli", "c2", "c2", @"D:\work\api", "Rate limits", Now.AddDays(-40)),
            },
        };

        public IReadOnlyList<RestoreProfileTarget> Profiles { get; } = new[]
        {
            new RestoreProfileTarget(Profile.MainId, "Main", true), new RestoreProfileTarget("work-acme", "Work – Acme", false),
            new RestoreProfileTarget("client-lina", "Client – Lina", false),
        };

        public Task<IReadOnlyList<BackupEntry>> ListAsync() => new DemoBackup().ListAsync();
        public bool IsEncrypted(string path) => path.EndsWith("1830.cpm", StringComparison.Ordinal);
        public string? HintOf(string path) => IsEncrypted(path) ? "the usual one" : null;

        public Task<OpenResult> OpenAsync(string path, string? password) => Task.FromResult(IsEncrypted(path) && password == null
            ? new OpenResult(null, OpenProblem.NeedsPassword, null) : new OpenResult(Backup, OpenProblem.None, null));

        public string MapFolder(RestoreDraft d, string cwd) => d.FolderChoices.TryGetValue(cwd, out var c) ? c
            : cwd.Replace(@"C:\Users\alex.old", @"C:\Users\Alex", StringComparison.OrdinalIgnoreCase);

        public bool FolderExists(string path) => true;

        public Task<RestorePreview> PreviewAsync(RestoreDraft d) => Task.FromResult(new RestorePreview(Array.Empty<string>(),
            new[] { (@"C:\Users\Alex\Projects\shop", true), (@"D:\work\api", true) }, 4,
            new[]
            {
                new RunningSetting("codeConfig/settings.json:hooks.PostToolUse[0]", L.T("Hook"), "npm run lint") { Tick = "work-acme/hook-1" },
                new RunningSetting("codeConfig/.mcp.json:mcpServers.files", L.T("MCP server"), "npx @example/files-server") { Tick = "work-acme/mcp-1" },
            },
            new[] { @"C:\Users\Alex\.claude-work-acme\projects\C--Users-Alex-Projects-shop\c1.jsonl", @"C:\Users\Alex\.claude-work-acme\CLAUDE.md" },
            1 * Gb + 200 * Mb, true));

        public Task<JobResult> ApplyAsync(RestoreDraft d, IProgressSink sink) => Task.FromResult(new JobResult(JobOutcome.Done, null));
        public void Cancel() { }
        public Task<string?> FinishNewProfileAsync(string id, bool shortcuts) => Task.FromResult<string?>(null);

        public Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string id) =>
            Task.FromResult<IReadOnlyList<(string, string)>>(new[] { (Profile.MainId, "Main") });
        public Task<bool> CloseAsync(string id) => Task.FromResult(true);
        public string? Open(string id) => null;
        public Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, CancelFlag c) =>
            Task.FromResult<(SignInOutcome, AccountInfo?)>((SignInOutcome.SignedIn, new AccountInfo("alex@example.com", null, null, "acc-demo", null, AccountSource.CodeConfig)));
    }

    /// <summary>The Clean up tab in demo mode: made-up sizes for every item, one row waiting for Claude to close.</summary>
    public static ICleanupBackend CleanupBackend() => new DemoCleanup();

    private sealed class DemoCleanup : ICleanupBackend
    {
        private readonly Dictionary<string, int> _days = new();
        private static readonly string[] Ids = { Profile.MainId, "work-acme", "client-lina" };

        public IReadOnlyList<(string Id, string Name)> Profiles { get; } =
            new[] { (Profile.MainId, "Main"), ("work-acme", "Work – Acme"), ("client-lina", "Client – Lina") };

        public Task<JobResult> MeasureAsync(IReadOnlyList<Cpm.Core.Cleanup.CleanupItem> items, IReadOnlyDictionary<string, int> days, IProgressSink sink)
        {
            var list = new List<Cpm.Core.Cleanup.ItemMeasure>();
            var n = 0;
            foreach (var item in items)
            {
                n++;
                var owners = item.Scope == Cpm.Core.Cleanup.CleanupScope.Global ? new string?[] { null }
                    : item.Id is "cowork-vm" ? new string?[] { Profile.MainId } : Ids.Take(item.Id is "partial-downloads" ? 1 : item.Id is "old-sessions" ? 2 : 3).Cast<string?>().ToArray();
                foreach (var who in owners)
                {
                    if (_cleaned.Contains(item.Id + "|" + who)) continue;   // cleaned in this demo run
                    var bytes = item.Id switch
                    {
                        "cowork-vm" => 9 * Gb,
                        "claude-code-current" => 360 * Mb,
                        "old-claude-code" => 285 * Mb,
                        "desktop-caches" => 460 * Mb,
                        "largest-sessions" => 1 * Gb + 300 * Mb,
                        "old-sessions" => 820 * Mb,
                        _ => (n * 7 + 3) * Mb,
                    };
                    // Work – Acme's Claude is open: what needs it closed waits.
                    var gated = who == "work-acme" && item.NeedsProfileClosed ? L.F("Close Claude ({0}) first", "Work – Acme") : null;
                    list.Add(new Cpm.Core.Cleanup.ItemMeasure(item, who, bytes, (int)(bytes / (64 * 1024)), gated,
                        days.TryGetValue(item.Id, out var d) ? d : item.DefaultDays));
                }
            }
            return Task.FromResult(new JobResult(JobOutcome.Done, null, (IReadOnlyList<Cpm.Core.Cleanup.ItemMeasure>)list));
        }

        private readonly HashSet<string> _cleaned = new();

        public Task<JobResult> CleanAsync(IReadOnlyList<Cpm.Core.Cleanup.ItemMeasure> selected, string? archivePassword, IProgressSink sink)
        {
            foreach (var m in selected) _cleaned.Add(m.Item.Id + "|" + m.ProfileId);
            return Task.FromResult(new JobResult(JobOutcome.Done, null, new Cpm.Core.Safety.OpCounter { Ok = selected.Count, Bytes = selected.Sum(m => m.Bytes) }));
        }

        public void Cancel() { }

        // Made-up places of the demo's own profiles, each in its own folder.
        public IReadOnlyList<string> PathsOf(Cpm.Core.Cleanup.ItemMeasure m)
        {
            var data = m.ProfileId is null or Profile.MainId ? @"C:\Users\Alex\AppData\Local\Claude-Data\claude_demo" : @"C:\Users\Alex\AppData\Roaming\Claude-" + m.ProfileId;
            var code = m.ProfileId is null or Profile.MainId ? @"C:\Users\Alex\.claude" : @"C:\Users\Alex\.claude-" + m.ProfileId;
            return m.Item.Id switch
            {
                "desktop-caches" => new[] { data + @"\Cache", data + @"\Code Cache", data + @"\GPUCache" },
                "cowork-vm" => new[] { data + @"\vm_bundles" },
                "claude-code-current" or "old-claude-code" or "partial-downloads" => new[] { data + @"\claude-code\2.1.309" },
                _ => new[] { code + @"\" + m.Item.Id },
            };
        }

        public void OpenLocation(string path) { }
        public string? OpenClaude(string profileId) => null;
        public Task<bool> CloseAsync(string profileId) => Task.FromResult(true);
        public int? SavedDays(string itemId) => _days.TryGetValue(itemId, out var d) ? d : null;
        public void SaveDays(string itemId, int days) => _days[itemId] = days;
        public bool PasswordByDefault => true;
        // The demo Profiles cards: 11.3 + 5.6 + 1.9 GB of app data, 1.12 GB + 520 MB + 164 MB of Claude Code.
        public (long Desktop, long Code)? ProfileBytes => (18 * Gb + 800 * Mb, 1 * Gb + 804 * Mb);
    }

    /// <summary>The Health tab in demo mode: made-up results, one of each kind; nothing on this PC is read.</summary>
    public static IHealthBackend HealthBackend() => new DemoHealth();

    private sealed class DemoHealth : IHealthBackend
    {
        private bool _shortcutsMade;

        public Task<IReadOnlyList<Cpm.Core.Health.HealthCheck>> RunAsync()
        {
            Cpm.Core.Health.HealthCheck C(string id, Cpm.Core.Health.HealthStatus s, string title, string detail, string? fix = null) => new(id, s, title, detail, fix);
            var list = new List<Cpm.Core.Health.HealthCheck>
            {
                C("claude-installed", Cpm.Core.Health.HealthStatus.Ok, L.T("Claude Desktop"), L.F("{0} · {1}", L.T("Microsoft Store"), L.Ltr("6.6395.0.0"))),
                C("layout-known", Cpm.Core.Health.HealthStatus.Ok, L.T("How Claude keeps its files"), L.F("Known: {0}", "ClaudeData")),
                C("inside-claude", Cpm.Core.Health.HealthStatus.Ok, L.T("Opened inside Claude"), L.T("No: the app sees your real files.")),
                C("shortcut-missing", _shortcutsMade ? Cpm.Core.Health.HealthStatus.Ok : Cpm.Core.Health.HealthStatus.Attention, L.T("Profile shortcuts"),
                    _shortcutsMade ? L.T("Every extra profile has a shortcut.") : L.F("No shortcut for {0}. Fix makes one on the desktop and in the Start menu.", "Client – Lina"),
                    _shortcutsMade ? null : "shortcut-missing"),
                C("retention", Cpm.Core.Health.HealthStatus.Attention, L.T("Sessions Claude will delete soon"),
                    L.F("{0} sessions of {1} will be deleted by Claude within 7 days. Keep longer raises how long Claude keeps sessions for those profiles.", 3, "Work – Acme"), "retention"),
                C("low-disk", Cpm.Core.Health.HealthStatus.Ok, L.T("Free space on the system drive"), L.F("{0} GB free on {1}", "186.4", L.Ltr(@"C:\"))),
                C("user-config-dir", Cpm.Core.Health.HealthStatus.Info, L.T("CLAUDE_CONFIG_DIR for your user"), L.T("Not set: each profile uses its own Claude Code folder.")),
            };
            return Task.FromResult<IReadOnlyList<Cpm.Core.Health.HealthCheck>>(list);
        }

        public Task<string?> FixAsync(string checkId)
        {
            if (checkId == "shortcut-missing") _shortcutsMade = true;
            return Task.FromResult<string?>(checkId == "retention" ? L.F("Close Claude and Claude Code in {0} first, then try again.", "Work – Acme") : null);
        }

        public Task<string> ReportAsync(bool mask) => Task.FromResult("Profile Manager for Claude - health report (demo)");

        public Task<IReadOnlyList<Cpm.Core.Health.DataMapRow>> DataMapAsync() => Task.FromResult<IReadOnlyList<Cpm.Core.Health.DataMapRow>>(new[]
        {
            new Cpm.Core.Health.DataMapRow(Profile.MainId, "Main", L.T("App data"), @"C:\Users\Alex\AppData\Local\Claude-Data\claude_demo", 11 * Gb + 300 * Mb),
            new Cpm.Core.Health.DataMapRow(Profile.MainId, "Main", L.T("Claude Code"), @"C:\Users\Alex\.claude", 1 * Gb + 120 * Mb),
            new Cpm.Core.Health.DataMapRow("work-acme", "Work – Acme", L.T("App data"), @"C:\Users\Alex\AppData\Roaming\Claude-work-acme", 5 * Gb + 600 * Mb),
            new Cpm.Core.Health.DataMapRow("work-acme", "Work – Acme", L.T("Claude Code"), @"C:\Users\Alex\.claude-work-acme", 520 * Mb),
            new Cpm.Core.Health.DataMapRow("client-lina", "Client – Lina", L.T("App data"), @"C:\Users\Alex\AppData\Roaming\Claude-client-lina", 1 * Gb + 900 * Mb),
            new Cpm.Core.Health.DataMapRow("client-lina", "Client – Lina", L.T("Logs"), @"C:\Users\Alex\AppData\Local\Claude-client-lina\logs", 4 * Mb),
        });

        public void Open(string path) { }
    }

    private sealed class DemoDrives : IDriveFacts
    {
        public DriveFact For(string folder) => new(@"D:\", 523 * Gb, DriveType.Fixed, "NTFS");
        public bool IsInSyncFolder(string folder) => false;
    }

    /// <summary>The add-profile wizard in demo mode: every step works, nothing is made.</summary>
    public static IAddProfileBackend AddProfileBackend() => new DemoAddProfile();

    private sealed class DemoAddProfile : IAddProfileBackend
    {
        public IReadOnlyList<(string Id, string Name)> Profiles { get; } =
            new[] { (Profile.MainId, "Main"), ("work-acme", "Work – Acme"), ("client-lina", "Client – Lina") };
        public IReadOnlyList<string> LeftOut => Array.Empty<string>();
        public string? ShortcutNote => null;
        public Task<string> CreateAsync(CreateOptions o) => Task.FromResult(SlugRules.ToSlug(o.DisplayName));
        public Task<IReadOnlyList<(string Id, string Name)>> GetRunningOthersAsync(string newId) =>
            Task.FromResult<IReadOnlyList<(string, string)>>(new[] { (Profile.MainId, "Main") });
        public Task<bool> CloseAsync(string id) => Task.FromResult(true);
        public string? Open(string id) => null;
        public Task<(SignInOutcome, AccountInfo?)> WaitForSignInAsync(string id, Cpm.Core.Jobs.CancelFlag c) =>
            Task.FromResult<(SignInOutcome, AccountInfo?)>((SignInOutcome.SignedIn, new AccountInfo("alex@example.com", null, null, "demo", null, AccountSource.CodeConfig)));
    }

    /// <summary>First run in demo mode (and in tests): made-up findings; records what would be saved or imported.</summary>
    public sealed class DemoFirstRun : IFirstRunBackend
    {
        public bool Inside { get; set; }
        public List<ImportRow> Imported { get; } = new();
        public Dictionary<string, string> Saved { get; } = new();

        public Task<FirstRunScan> ScanAsync()
        {
            static Profile Extra(string id, string name) => new(id, name, ProfileKind.Extra,
                new ProfileLocation(@"C:\Users\Alex\AppData\Roaming\Claude-" + id, @"C:\Users\Alex\.claude-" + id, null, Array.Empty<string>(), false),
                new[] { new LauncherRef(@"C:\Users\Alex\AppData\Local\ClaudeProfileShortcuts\Launch-Claude-" + id + ".vbs", LauncherKind.OldVbs, null, null, false, null) },
                Array.Empty<string>(), null);
            var work = Extra("work-acme", "Work – Acme");
            var client = Extra("client-lina", "Client – Lina");
            var rows = new[]
            {
                new ImportRow(work, true, true, work.Launchers[0], true, true),
                new ImportRow(client, true, false, client.Launchers[0], true, true),
            };
            var checklist = new[]
            {
                new ChecklistItem(L.T("Claude Desktop"), true, L.T("Microsoft Store") + " · " + L.Ltr("6.6395")),
                new ChecklistItem(L.T("Claude Code"), true, L.T("Found")),
                new ChecklistItem(L.T("Main profile"), true, L.T("Found")),
                new ChecklistItem(L.T("Profiles made with the old scripts"), true, L.F("{0}: {1}", 2, "Work – Acme, Client – Lina")),
                new ChecklistItem(L.T("Leftovers of deleted profiles"), true, L.F("{0}: {1}", 1, "Old")),
            };
            var accounts = new Dictionary<string, string> { ["work-acme"] = "alex@example.com" };
            var profiles = new[] { (Profile.MainId, "Main"), ("work-acme", "Work – Acme"), ("client-lina", "Client – Lina") };
            return Task.FromResult(new FirstRunScan(checklist, rows, accounts, profiles, Inside, @"D:\Claude Backups"));
        }

        public Task ImportAsync(IReadOnlyList<ImportRow> rows)
        {
            Imported.AddRange(rows);
            return Task.CompletedTask;
        }

        public void Save(string key, string value) => Saved[key] = value;
        public void Reopen() { }
    }

    private static ProfileCardViewModel Card(MainViewModel vm, string id, string name, bool isMain, string color, string account,
        StatusKind status, ProfileSize size, DateTime? lastBackup, DateTime now, string? org = null)
    {
        var c = new ProfileCardViewModel(id, name, isMain, color, null, () => vm.CanWrite, vm.Profiles.Actions)
        {
            AccountLine = account,
            OrgLine = org,
            Status = status,
            Size = size,
        };
        c.SetLastBackup(lastBackup, now);
        return c;
    }
}
