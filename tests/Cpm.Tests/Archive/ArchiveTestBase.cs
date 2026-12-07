// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using Cpm.Core.Archive;
using Cpm.Core.Backup;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Sessions;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;

namespace Cpm.Tests.Archive;

/// <summary>ThisPc with a Code-tab session, a transcript, a subagent file and project memory in omair.</summary>
public abstract class ArchiveTestBase : IDisposable
{
    protected const string ClaudeExe = @"C:\Program Files\WindowsApps\Claude_6.6395.0.0_x64__pzs8sxrjxfjjc\app\claude.exe";
    protected const string Acct = "omair-account-0001", Org = "omair-org-0001";
    protected readonly FakeHome h = FakeHome.ThisPc();
    protected readonly FakePlatform platform = new();
    protected readonly AppPaths app;
    protected readonly ProfileRegistry reg;
    protected readonly FakeDrives drives = new();
    protected readonly string dest;
    protected readonly string projectDir;

    protected ArchiveTestBase()
    {
        app = new AppPaths(h.Roots, OsKind.Windows);
        reg = new ProfileRegistry(app.RegistryFile);
        dest = Path.Combine(h.Roots.Home, "Backups");
        Directory.CreateDirectory(dest);
        projectDir = Path.Combine(h.Roots.Home, "work", "shop");
        Directory.CreateDirectory(projectDir);
        var omairData = h.ExtraDesktopData("omair");
        var omairConfig = h.ExtraConfig("omair");
        h.AddDesktopRecord(omairData, Acct, Org, "r1", "c1", projectDir, title: "Shop checkout");
        h.AddTranscript(omairConfig, projectDir, "c1");
        var folder = Path.Combine(omairConfig, "projects", ProjectFolderName.Encode(projectDir));
        h.Write(Path.Combine(folder, "c1", "subagents", "agent-0123456789abcdef0.jsonl"), "{\"type\":\"user\"}\n");
        h.Write(Path.Combine(folder, "memory", "MEMORY.md"), "# memory");
        h.Write(Path.Combine(omairData, "side-session-notes", "n1.md"), "note");
        h.Write(Path.Combine(omairData, "git-worktrees.json"), "{}");
        h.Write(Path.Combine(omairData, "local-agent-mode-sessions", "skills-plugin", "x", "y", "SKILL.md"), "skill cache");
        h.Write(Path.Combine(omairConfig, "plugins", "installed_plugins.json"), "{}");
        h.Write(Path.Combine(omairConfig, "plugins", "plugin-directory-cache.json"), "{}");
        h.Write(Path.Combine(omairConfig, "file-history", "s1", "f1"), "undo");
        h.Write(Path.Combine(omairConfig, "history.jsonl"), "{\"display\":\"hi\"}\n");
    }

    public void Dispose() => h.Dispose();

    protected Profile P(string id) => new ProfileDiscovery(h.Roots, platform, reg).Discover().Profiles.Single(p => p.Id == id);
    protected RunningDetector Run() => new(platform, h.MainDesktopData);
    protected BackupPlanner Planner() => new(h.Roots, Run(), new SessionIndex(h.Roots), drives);

    protected BackupRequest Req(BackupPreset preset, params string[] ids) =>
        new(ids.Select(P).ToList(), preset, null, dest, null, false, false, false);

    protected BackupPlan Plan(BackupPreset preset, params string[] ids) => Planner().Plan(Req(preset, ids.Length == 0 ? new[] { "omair" } : ids));

    protected ArchiveWriter Writer(Func<string, Stream>? open = null) =>
        new(reg, platform, Run(), app, open) { MemorySource = () => (8000, 100) };

    protected BackupResult Backup(BackupRequest req, IProgressSink? sink = null, CancelFlag? cancel = null)
    {
        var plan = Planner().Plan(req);
        return Writer().Write(req, plan, cancel ?? new CancelFlag(), sink ?? new Sink());
    }

    protected void StartClaude(string id) =>
        platform.Processes.Add(new ProcInfo(500, 1, ClaudeExe, "\"" + ClaudeExe + "\" --user-data-dir=\"" + h.ExtraDesktopData(id) + "\"", null));

    /// <summary>Every entry of a plain archive, decompressed.</summary>
    protected static Dictionary<string, byte[]> Entries(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        });
    }

    public sealed class FakeDrives : IDriveFacts
    {
        public DriveFact Fact { get; set; } = new(@"X:\", 500L << 30, DriveType.Fixed, "NTFS");
        public bool Sync { get; set; }
        public DriveFact For(string folder) => Fact;
        public bool IsInSyncFolder(string folder) => Sync;
    }

    public sealed class Sink : IProgressSink
    {
        public Action<JobProgress>? On { get; set; }
        public void Report(JobProgress p) => On?.Invoke(p);
    }
}
