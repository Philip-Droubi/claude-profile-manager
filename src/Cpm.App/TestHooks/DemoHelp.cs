// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.App.Services;
using Cpm.Core.Localization;
using Cpm.Core.Safety;
using Cpm.Core.Update;

namespace Cpm.App.TestHooks;

public static partial class DemoData
{
    /// <summary>Help &amp; About in demo mode: made-up history (log lines, so not translated) and quarantine; nothing on this
    /// PC is read or written.</summary>
    public static IHelpBackend HelpBackend() => new DemoHelp();

    private sealed class DemoHelp : IHelpBackend
    {
        private readonly List<QuarantineEntry> _entries = new()
        {
            new("d1", @"C:\Users\Alex\AppData\Roaming\Claude-old", @"C:\q\d1\Claude-old", "Profile Old work", DateTime.UtcNow.AddDays(-2), 1_340_000_000),
            new("d2", @"C:\Users\Alex\.claude-work\projects\shop\a1b2.jsonl", @"C:\q\d2\a1b2.jsonl", "Session Fix the checkout", DateTime.UtcNow.AddDays(-5), 24_000_000),
        };

        public string Version => Services.HelpBackend.AppVersion;
        public string RunningFrom => @"C:\Users\Alex\Downloads\ClaudeProfileManager.exe";
        public bool IsInstalled => false;
        public bool CanInstall => true;
        public string InstallDir => @"C:\Users\Alex\AppData\Local\Programs\Claude Profile Manager";
        public void Install() => throw new InvalidOperationException(L.T("Demo mode: the data shown is made up. Nothing on this PC is read or changed."));
        public void StartUninstall() { }
        public bool AutoUpdate { get; set; } = true;
        public Task<ReleaseInfo?> CheckAsync(bool manual) => Task.FromResult<ReleaseInfo?>(null);
        public string? UpdateProblem => null;
        public bool CanSelfUpdate => OperatingSystem.IsWindows();
        public Task<string?> DownloadAsync(ReleaseInfo r, IProgress<double> p) => Task.FromResult<string?>(null);
        public bool InstallUpdate(string exe, string version) => false;

        public IReadOnlyList<string> Activity(int max) => new[]
        {
            DateTime.Now.AddMinutes(-12).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "  " + "Backed up Work – Acme",
            DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "  " + "Cleaned 1.20 GB",
            DateTime.Now.AddDays(-3).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "  " + "Added the profile Client – Lina",
        };

        public void OpenLogFolder() { }
        public IReadOnlyList<QuarantineEntry> Quarantine() => _entries;
        public void Undo(QuarantineEntry e) => _entries.Remove(e);
        public int DeleteQuarantine() { var n = _entries.Count; _entries.Clear(); return n; }
        public void Open(string target) { }
        public void OpenGuide() { }   // demo mode writes nothing
        public string? LicenseFile => null;
        public string? NoticeFile => null;
    }
}
