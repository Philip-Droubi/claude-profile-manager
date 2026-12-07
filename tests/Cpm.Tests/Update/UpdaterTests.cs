// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Cpm.Core.Settings;
using Cpm.Core.Update;
using Xunit;

namespace Cpm.Tests.Update;

/// <summary>The update rules of Disk Cleanup Helper: a higher tag, the fixed asset name, a SHA-256 line, GitHub hosts
/// over https, 1 to 200 MB, the hash and the exe's own version checked before anything is swapped.</summary>
public sealed class UpdaterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cpm-upd-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _exe = Encoding.ASCII.GetBytes(new string('x', 2 * 1024 * 1024));   // 2 MB, inside 1-200 MB
    private const string AssetUrl = "https://github.com/owner/repo/releases/download/v1.1/ClaudeProfileManager.exe";

    public UpdaterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    /// <summary>Serves fixed answers by address; counts the requests.</summary>
    private sealed class FakeWeb : HttpMessageHandler
    {
        public readonly Dictionary<string, Func<HttpResponseMessage>> Routes = new(StringComparer.Ordinal);
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            var url = request.RequestUri!.ToString();
            var r = Routes.TryGetValue(url, out var make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound);
            r.RequestMessage = request;
            return Task.FromResult(r);
        }
    }

    private static string Feed(string tag, string body, string url, long size) =>
        "{\"tag_name\":\"" + tag + "\",\"body\":" + System.Text.Json.JsonSerializer.Serialize(body) +
        ",\"assets\":[{\"name\":\"ClaudeProfileManager.exe\",\"browser_download_url\":\"" + url + "\",\"size\":" + size + "}]}";

    private FakeWeb Web(string tag = "v1.1", string? body = null, string url = AssetUrl, long? size = null, byte[]? served = null)
    {
        var web = new FakeWeb();
        web.Routes[Updater.ApiUrl] = () => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(Feed(tag, body ?? "Fixes.\nSHA256 ClaudeProfileManager.exe: " + Sha(_exe), url, size ?? _exe.Length)) };
        web.Routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(served ?? _exe) };
        return web;
    }

    private Updater Make(HttpMessageHandler web, string current = "1.0", string? feed = null, string? productVersion = "1.1",
        Func<bool>? canRestart = null, string? runningExe = null, AppSettings? settings = null, List<(string, IReadOnlyList<string>)>? started = null) =>
        new(new UpdaterOptions
        {
            Current = VersionText.Parse(current)!,
            DownloadDir = Path.Combine(_dir, "updates"),
            Feed = feed,
            Handler = web,
            Settings = settings,
            ProductVersionOf = _ => productVersion,
            CanRestart = canRestart ?? (() => true),
            RunningExe = runningExe ?? Path.Combine(_dir, "app", "ClaudeProfileManager.exe"),
            Start = (exe, args) => { started?.Add((exe, args)); return true; },
        });

    [Fact]
    public async Task Only_higher_tag_counts()
    {
        Assert.Null(await Make(Web("v1.0")).CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.Null(await Make(Web("v0.9")).CheckAsync(true, TestContext.Current.CancellationToken));
        var r = await Make(Web("v1.1")).CheckAsync(true, TestContext.Current.CancellationToken);
        Assert.NotNull(r);
        Assert.Equal(new Version(1, 1), r!.Version);
        Assert.Equal(AssetUrl, r.AssetUrl);
        Assert.Equal(Sha(_exe), r.Sha256);
    }

    [Fact]
    public async Task Missing_sha_line_means_no_update()
    {
        var u = Make(Web(body: "Fixes, but no hash line."));
        Assert.Null(await u.CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.NotNull(u.Problem);   // a manual check always says what happened
    }

    [Fact]
    public async Task Wrong_host_refused()
    {
        Assert.Null(await Make(Web(url: "https://evil.example.com/ClaudeProfileManager.exe")).CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.Null(await Make(Web(url: "http://github.com/owner/repo/releases/download/v1.1/ClaudeProfileManager.exe")).CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.NotNull(await Make(Web(url: "https://objects.githubusercontent.com/x/ClaudeProfileManager.exe")).CheckAsync(true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Size_outside_1_to_200_MB_refused()
    {
        Assert.Null(await Make(Web(size: 500 * 1024)).CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.Null(await Make(Web(size: 201L * 1024 * 1024)).CheckAsync(true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Hash_mismatch_deletes_download()
    {
        var bad = (byte[])_exe.Clone();
        bad[0] = (byte)'y';
        var u = Make(Web(served: bad));
        var r = await u.CheckAsync(true, TestContext.Current.CancellationToken);
        Assert.Null(await u.DownloadAsync(r!, new Progress<double>(), TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_dir, "updates")));   // no .part and no exe left
    }

    [Fact]
    public async Task Version_mismatch_refused()
    {
        var u = Make(Web(), productVersion: "1.2");
        var r = await u.CheckAsync(true, TestContext.Current.CancellationToken);
        Assert.Null(await u.DownloadAsync(r!, new Progress<double>(), TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_dir, "updates")));

        var ok = Make(Web(), productVersion: "1.1+3f2a");
        var path = await ok.DownloadAsync((await ok.CheckAsync(true, TestContext.Current.CancellationToken))!, new Progress<double>(), TestContext.Current.CancellationToken);
        Assert.NotNull(path);
        Assert.Equal(_exe, File.ReadAllBytes(path!));
        Assert.False(File.Exists(path + ".part"));
    }

    [Fact]
    public void Version_with_commit_suffix_still_matches_tag()
    {
        Assert.Equal(VersionText.Parse("v1.0"), VersionText.Parse("1.0+3f2a"));
        Assert.Equal(new Version(1, 2), VersionText.Parse("V1.2.7"));
        Assert.Equal(new Version(2, 0), VersionText.Parse("2"));
        Assert.Null(VersionText.Parse("latest"));
    }

    [Fact]
    public async Task Developer_build_never_updates()
    {
        var repo = Path.Combine(_dir, "repo");
        var exe = Path.Combine(repo, "builds", "v1.0", "ClaudeProfileManager.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(Path.Combine(repo, "build.ps1"), "#");
        Assert.True(Updater.IsDeveloperBuild(exe));
        Assert.False(Updater.IsDeveloperBuild(Path.Combine(_dir, "Downloads", "ClaudeProfileManager.exe")));
        var web = Web();
        Assert.Null(await Make(web, runningExe: exe).CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.Equal(0, web.Requests);
    }

    [Fact]
    public async Task Http_feed_refused_https_and_local_allowed()
    {
        var http = Make(new FakeWeb(), feed: "http://example.com/feed.json");
        Assert.Null(await http.CheckAsync(true, TestContext.Current.CancellationToken));
        Assert.NotNull(http.Problem);

        // A local feed may point at a local file; an online feed may not.
        var asset = Path.Combine(_dir, "ClaudeProfileManager.exe");
        File.WriteAllBytes(asset, _exe);
        var local = Path.Combine(_dir, "feed.json");
        File.WriteAllText(local, Feed("v1.1", "SHA256 ClaudeProfileManager.exe: " + Sha(_exe), new Uri(asset).AbsoluteUri, _exe.Length));
        var u = Make(new FakeWeb(), feed: local);
        var r = await u.CheckAsync(true, TestContext.Current.CancellationToken);
        Assert.NotNull(r);
        Assert.NotNull(await u.DownloadAsync(r!, new Progress<double>(), TestContext.Current.CancellationToken));

        var web = new FakeWeb();
        web.Routes["https://example.com/feed.json"] = () => new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(Feed("v1.1", "SHA256 ClaudeProfileManager.exe: " + Sha(_exe), new Uri(asset).AbsoluteUri, _exe.Length)) };
        Assert.Null(await Make(web, feed: "https://example.com/feed.json").CheckAsync(true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Api_limit_falls_back_to_the_latest_redirect_and_release_notes()
    {
        var web = new FakeWeb();
        web.Routes[Updater.ApiUrl] = () => new HttpResponseMessage((HttpStatusCode)429);
        web.Routes[Updater.LatestUrl] = () =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://github.com/" + Updater.Repo + "/releases/tag/v1.1");
            return r;
        };
        web.Routes["https://github.com/" + Updater.Repo + "/releases/download/v1.1/release-notes.md"] = () =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Fixes.\nSHA256 ClaudeProfileManager.exe: " + Sha(_exe)) };
        var r = await Make(web).CheckAsync(true, TestContext.Current.CancellationToken);
        Assert.NotNull(r);
        Assert.Equal("https://github.com/" + Updater.Repo + "/releases/download/v1.1/ClaudeProfileManager.exe", r!.AssetUrl);
    }

    [Fact]
    public async Task Automatic_check_runs_at_most_daily_and_can_be_turned_off()
    {
        var settings = new AppSettings(Path.Combine(_dir, "settings.ini"));
        var web = Web();
        Assert.NotNull(await Make(web, settings: settings).CheckAsync(false, TestContext.Current.CancellationToken));
        Assert.Null(await Make(web, settings: settings).CheckAsync(false, TestContext.Current.CancellationToken));   // checked less than a day ago
        Assert.Equal(1, web.Requests);
        Assert.NotNull(await Make(web, settings: settings).CheckAsync(true, TestContext.Current.CancellationToken));  // a manual check always runs
        settings.Write("lastUpdateCheck", DateTime.UtcNow.AddDays(-2).ToString("o"));
        settings.Write("autoUpdate", "off");
        Assert.Null(await Make(web, settings: settings).CheckAsync(false, TestContext.Current.CancellationToken));
        Assert.Equal(2, web.Requests);
    }

    [Fact]
    public async Task A_real_built_file_goes_through_from_a_local_feed_to_the_swap()
    {
        // The app's own build (its version comes from version.txt), offered by a local feed, with the real version reader.
        var built = Path.Combine(AppContext.BaseDirectory, "ClaudeProfileManager.dll");
        var bytes = File.ReadAllBytes(built);
        var version = VersionText.Parse(System.Diagnostics.FileVersionInfo.GetVersionInfo(built).ProductVersion)!;
        var feed = Path.Combine(_dir, "feed.json");
        File.WriteAllText(feed, Feed("v" + version.ToString(2), "SHA256 ClaudeProfileManager.exe: " + Sha(bytes), new Uri(built).AbsoluteUri, bytes.Length));
        var running = Path.Combine(_dir, "app", "ClaudeProfileManager.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(running)!);
        File.WriteAllText(running, "old");
        var started = new List<IReadOnlyList<string>>();
        var u = new Updater(new UpdaterOptions
        {
            Current = new Version(0, 0),
            DownloadDir = Path.Combine(_dir, "updates"),
            Feed = feed,
            RunningExe = running,
            Start = (_, args) => { started.Add(args); return true; },
        });
        var r = await u.CheckAsync(true, TestContext.Current.CancellationToken);
        Assert.True(r != null, u.Problem);
        var path = await u.DownloadAsync(r!, new Progress<double>(), TestContext.Current.CancellationToken);
        Assert.True(path != null, u.Problem);
        Assert.True(u.InstallAndRestart(path!, version.ToString(2)));
        Assert.Equal(bytes, File.ReadAllBytes(running));
        Assert.Equal(new[] { "--updated", version.ToString(2) }, Assert.Single(started));
    }

    [Fact]
    public void Update_restart_waits_for_idle_job_runner()
    {
        var app = Path.Combine(_dir, "app");
        Directory.CreateDirectory(app);
        var running = Path.Combine(app, "ClaudeProfileManager.exe");
        File.WriteAllText(running, "old");
        var verified = Path.Combine(_dir, "updates", "ClaudeProfileManager.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(verified)!);
        File.WriteAllText(verified, "new");
        var started = new List<(string, IReadOnlyList<string>)>();

        var busy = true;
        var u = Make(new FakeWeb(), canRestart: () => !busy, runningExe: running, started: started);
        Assert.False(u.InstallAndRestart(verified, "1.1"));
        Assert.Equal("old", File.ReadAllText(running));
        Assert.Empty(started);

        busy = false;
        Assert.True(u.InstallAndRestart(verified, "1.1"));
        Assert.Equal("new", File.ReadAllText(running));
        Assert.Equal("old", File.ReadAllText(Path.Combine(app, "ClaudeProfileManager.old.exe")));
        var (exe, args) = Assert.Single(started);
        Assert.Equal(running, exe);
        Assert.Equal(new[] { "--updated", "1.1" }, args);

        Updater.DeleteOldCopy(running);   // the next start
        Assert.False(File.Exists(Path.Combine(app, "ClaudeProfileManager.old.exe")));
    }
}
