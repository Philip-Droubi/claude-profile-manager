// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Reflection;
using Cpm.Core.Claude;
using Cpm.Core.Install;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Restore;
using Cpm.Core.Safety;
using Cpm.Core.Update;

namespace Cpm.App.Services;

/// <summary>What Help &amp; About needs: the version, install and uninstall, updates, the activity history, the
/// quarantine and the license files.</summary>
public interface IHelpBackend
{
    string Version { get; }
    string RunningFrom { get; }
    bool IsInstalled { get; }

    /// <summary>Windows, and not already running from the install folder.</summary>
    bool CanInstall { get; }
    string InstallDir { get; }
    void Install();

    /// <summary>Starts "--uninstall" (which asks this window to close).</summary>
    void StartUninstall();

    bool AutoUpdate { get; set; }
    Task<ReleaseInfo?> CheckAsync(bool manual);
    string? LastCheck => null;
    string? UpdateProblem { get; }

    /// <summary>False on Mac in 1.0: an update is a link to the release.</summary>
    bool CanSelfUpdate { get; }
    Task<string?> DownloadAsync(ReleaseInfo r, IProgress<double> p);
    bool InstallUpdate(string exe, string version);

    IReadOnlyList<string> Activity(int max);
    void OpenLogFolder();
    IReadOnlyList<QuarantineEntry> Quarantine();
    void Undo(QuarantineEntry e);
    int DeleteQuarantine();

    /// <summary>Opens a file or a web address with the system.</summary>
    void Open(string target);

    /// <summary>Opens the user guide in the current language (built into the app; written to the data folder first).</summary>
    void OpenGuide();
    bool HasLicenseFiles => LicenseFile != null;
    string? LicenseFile { get; }
    string? NoticeFile { get; }
}

/// <summary>Help &amp; About on this PC's real data.</summary>
public sealed class HelpBackend : IHelpBackend
{
    private readonly AppServices _s;
    private readonly DiscoveryResult _found;
    private readonly string _exe = Environment.ProcessPath ?? Installer.ExeName;
    private readonly Updater _updater;

    public HelpBackend(AppServices s, DiscoveryResult found)
    {
        _s = s;
        _found = found;
        _updater = new Updater(new UpdaterOptions
        {
            Current = VersionText.Parse(Version) ?? new Version(0, 0),
            DownloadDir = Path.Combine(s.Paths.DataDir, "updates"),
            Feed = App.Options.UpdateFeed,
            Settings = s.Settings,
            CanRestart = () => !s.Jobs.IsBusy && RestoreEngine.FindUnfinished(s.Paths.JournalDir) == null,
        });
    }

    public static string AppVersion =>
        VersionText.Parse(typeof(HelpBackend).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)?.ToString(2) ?? "0.0";

    public string Version => AppVersion;
    public string? LastCheck => _s.Settings.Read("lastUpdateCheck");
    public string RunningFrom => _exe;
    private PathGuard Guard() => _s.Guard(_found, _exe);
    private Installer MakeInstaller() => new(_s.Hkcu, _s.Roots, _s.Paths, _s.Platform, Guard(), _s.Jobs);
    public bool IsInstalled => MakeInstaller().IsInstalled;
    public bool CanInstall => _s.Platform.Os == OsKind.Windows && !Path.GetFullPath(_exe).StartsWith(Path.GetFullPath(_s.Paths.InstallDir), StringComparison.OrdinalIgnoreCase);
    public string InstallDir => _s.Paths.InstallDir;
    public void Install()
    {
        var guard = Guard();
        foreach (var resource in typeof(HelpBackend).Assembly.GetManifestResourceNames())
            if (resource.StartsWith("readme/", StringComparison.Ordinal) || resource.StartsWith("legal/", StringComparison.Ordinal))
                WriteDocument(resource, InstallDir, guard, GuardIntent.Install);
        MakeInstaller().Install(_exe, Version);
    }

    public void StartUninstall()
    {
        var exe = IsInstalled ? MakeInstaller().InstalledExe : _exe;
        _s.Platform.StartProcess(exe, new[] { "--uninstall" }, new Dictionary<string, string?>());
    }

    public bool AutoUpdate
    {
        get => _s.Settings.Read("autoUpdate") != "off";
        set => _s.Settings.Write("autoUpdate", value ? "on" : "off");
    }

    public Task<ReleaseInfo?> CheckAsync(bool manual) => _updater.CheckAsync(manual, CancellationToken.None);
    public string? UpdateProblem => _updater.Problem;
    public bool CanSelfUpdate => _s.Platform.Os == OsKind.Windows;
    public Task<string?> DownloadAsync(ReleaseInfo r, IProgress<double> p) => _updater.DownloadAsync(r, p, CancellationToken.None);
    public bool InstallUpdate(string exe, string version) => _updater.InstallAndRestart(exe, version);

    public IReadOnlyList<string> Activity(int max)
    {
        var file = _s.Paths.ActivityLogFile;
        if (!File.Exists(file)) return Array.Empty<string>();
        try { return File.ReadLines(file).Where(l => l.Length > 0).TakeLast(max).Reverse().ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    public void OpenLogFolder()
    {
        Directory.CreateDirectory(_s.Paths.LogsDir);
        _s.Platform.OpenFolder(_s.Paths.LogsDir);
    }

    private Quarantine Q()
    {
        var g = Guard();
        g.AllowForClean(_s.Paths.DataDir, new[] { "quarantine/*" });
        return new Quarantine(_s.Paths, g);
    }

    public IReadOnlyList<QuarantineEntry> Quarantine() => Q().List()
        .GroupBy(e => e.GroupId ?? e.Id)
        .Select(g => g.First() with { Bytes = g.Sum(e => e.Bytes) }).ToList();
    public void Undo(QuarantineEntry e) => Q().Undo(e);
    public int DeleteQuarantine() => Q().PurgeAll();

    public void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException) { }
    }

    public void OpenGuide()
    {
        var name = L.Code == "en" ? "README.txt" : "README." + L.Code + ".txt";
        var asm = typeof(HelpBackend).Assembly;
        if (asm.GetManifestResourceInfo("readme/" + name) == null) name = "README.txt";
        Open(Document("readme/" + name));
    }

    private string Document(string resource)
    {
        var dir = Path.GetDirectoryName(_exe) ?? AppContext.BaseDirectory;
        if (Path.GetFullPath(dir).Equals(Path.GetFullPath(InstallDir), StringComparison.OrdinalIgnoreCase))
            return WriteDocument(resource, InstallDir, Guard(), GuardIntent.Install);

        var name = Path.GetFileName(resource);
        foreach (var file in new[] { Path.Combine(dir, "Docs", name), Path.Combine(dir, name) })
            if (File.Exists(file)) return file;
        return WriteDocument(resource, _s.Paths.DataDir, Guard(), GuardIntent.Write);
    }

    internal static string WriteDocument(string resource, string root, PathGuard guard, GuardIntent intent)
    {
        using var source = typeof(HelpBackend).Assembly.GetManifestResourceStream(resource)
            ?? throw new FileNotFoundException(resource);
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var folder = Path.Combine(root, "Docs");
        var file = Path.Combine(folder, Path.GetFileName(resource));
        var check = guard.Check(file, intent);
        if (!check.Allowed) throw new GuardRefusedException(file, check.Reason ?? "refused");
        if (File.Exists(file) && new FileInfo(file).Length == bytes.Length && File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes))
            return file;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes);
            File.Move(temp, file, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return file;
    }

    public bool HasLicenseFiles => true;
    public string LicenseFile => Document("legal/LICENSE.txt");
    public string NoticeFile => Document("legal/NOTICE.txt");
}
