// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cpm.Core.Localization;
using Cpm.Core.Settings;

namespace Cpm.Core.Update;

/// <summary>What the updater needs from outside: everything a test replaces.</summary>
public sealed class UpdaterOptions
{
    public required Version Current { get; init; }

    /// <summary>Where the new exe is downloaded and checked (the app's data folder, "updates").</summary>
    public required string DownloadDir { get; init; }

    /// <summary>--updatefeed: an https address or a local file holding a release in GitHub's JSON. Not kept over a restart.</summary>
    public string? Feed { get; init; }

    public HttpMessageHandler? Handler { get; init; }

    /// <summary>"lastUpdateCheck" and "autoUpdate=off"; null: no daily limit (tests, --demo).</summary>
    public AppSettings? Settings { get; init; }

    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;
    public Func<string, string?> ProductVersionOf { get; init; } = p => FileVersionInfo.GetVersionInfo(p).ProductVersion;

    /// <summary>True when no task runs and no restore journal is open: only then is the exe swapped.</summary>
    public Func<bool> CanRestart { get; init; } = () => true;

    public string? RunningExe { get; init; } = Environment.ProcessPath;

    /// <summary>Starts the updated app with these arguments.</summary>
    public Func<string, IReadOnlyList<string>, bool> Start { get; init; } = (exe, args) =>
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return Process.Start(psi) != null;
    };
}

/// <summary>
/// Updates from GitHub releases, with Disk Cleanup Helper's rules: a higher tag; the fixed asset name; a
/// "SHA256 ClaudeProfileManager.exe: &lt;64 hex&gt;" line in the notes; https from github.com or *.githubusercontent.com;
/// 1 to 200 MB; the download's hash and the exe's own version checked before it is used. A copy built here never updates.
/// </summary>
public sealed partial class Updater
{
    public const string Repo = "Philip-Droubi/claude-profile-manager";
    public const string AssetName = "ClaudeProfileManager.exe";
    public static string ApiUrl => "https://api.github.com/repos/" + Repo + "/releases/latest";
    public static string LatestUrl => "https://github.com/" + Repo + "/releases/latest";
    private const long MinBytes = 1L << 20, MaxBytes = 200L << 20;

    private readonly UpdaterOptions _o;
    private readonly HttpClient _http;
    private bool _localFeed;

    public Updater(UpdaterOptions o)
    {
        _o = o;
        _http = new HttpClient(o.Handler ?? new HttpClientHandler(), disposeHandler: o.Handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ProfileManagerForClaude/" + o.Current.ToString(2));
    }

    /// <summary>Why the last check or download gave nothing, in the user's language; null when it simply found no
    /// newer version. Automatic checks stay quiet; a manual check shows it.</summary>
    public string? Problem { get; private set; }

    /// <summary>A newer release, or null. An automatic check runs at most once a day, and not when turned off.</summary>
    public async Task<ReleaseInfo?> CheckAsync(bool manual, CancellationToken ct)
    {
        Problem = null;
        if (IsDeveloperBuild(_o.RunningExe))
        {
            Problem = L.T("This copy was built on this PC, so it does not update itself.");
            return null;
        }
        if (!manual && _o.Settings is { } s)
        {
            if (s.Read("autoUpdate") == "off") return null;
            if (DateTime.TryParse(s.Read("lastUpdateCheck"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last)
                && _o.UtcNow() - last.ToUniversalTime() < TimeSpan.FromDays(1)) return null;
        }
        _o.Settings?.Write("lastUpdateCheck", _o.UtcNow().ToString("o", CultureInfo.InvariantCulture));
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var feed = await ReadFeedAsync(timeout.Token);
            return feed == null ? null : Accept(feed.Value.Tag, feed.Value.Body, feed.Value.Url, feed.Value.Size);
        }
        // A time-out is an OperationCanceledException too; only the caller's own cancel is passed on.
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or JsonException
                                       or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException or OperationCanceledException)
        {
            Problem = L.F("Could not check for updates: {0}", e.Message);
            return null;
        }
    }

    private async Task<(string Tag, string Body, string Url, long Size)?> ReadFeedAsync(CancellationToken ct)
    {
        _localFeed = false;
        string json;
        if (_o.Feed != null)
        {
            if (Uri.TryCreate(_o.Feed, UriKind.Absolute, out var u) && !u.IsFile)
            {
                if (u.Scheme != Uri.UriSchemeHttps)
                {
                    Problem = L.T("The update feed must be an https address or a file on this PC.");
                    return null;
                }
                json = await _http.GetStringAsync(u, ct);
            }
            else
            {
                json = await File.ReadAllTextAsync(u?.IsFile == true ? u.LocalPath : _o.Feed, ct);
                _localFeed = true;
            }
            return ParseJson(json);
        }
        using var r = await _http.GetAsync(ApiUrl, ct);
        if (r.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429) return await ReadLatestRedirectAsync(ct);
        r.EnsureSuccessStatusCode();
        return ParseJson(await r.Content.ReadAsStringAsync(ct));
    }

    // GitHub's API limit: the "latest" page names the tag (redirect), and release-notes.md carries the SHA-256 line.
    private async Task<(string, string, string, long)?> ReadLatestRedirectAsync(CancellationToken ct)
    {
        using var r = await _http.GetAsync(LatestUrl, ct);
        var target = r.Headers.Location ?? (r.IsSuccessStatusCode ? r.RequestMessage?.RequestUri : null);
        var tag = target == null ? null : Uri.UnescapeDataString(target.AbsolutePath.TrimEnd('/').Split('/')[^1]);
        if (tag == null || VersionText.Parse(tag) == null) throw new InvalidOperationException(L.T("GitHub did not say which release is the latest."));
        var download = "https://github.com/" + Repo + "/releases/download/" + tag + "/";
        var notes = await _http.GetStringAsync(download + "release-notes.md", ct);
        return (tag, notes, download + AssetName, -1);
    }

    private static (string, string, string, long)? ParseJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        var body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        foreach (var a in root.TryGetProperty("assets", out var assets) ? assets.EnumerateArray() : default)
            if (a.GetProperty("name").GetString() == AssetName)
                return (tag, body, a.GetProperty("browser_download_url").GetString() ?? "", a.TryGetProperty("size", out var sz) ? sz.GetInt64() : -1);
        return (tag, body, "", -1);
    }

    [GeneratedRegex(@"SHA256 ClaudeProfileManager\.exe:\s*([0-9a-fA-F]{64})\b")]
    private static partial Regex ShaLine();

    private ReleaseInfo? Accept(string tag, string body, string url, long size)
    {
        var v = VersionText.Parse(tag);
        if (v == null || v <= _o.Current) return null;
        var sha = ShaLine().Match(body);
        if (!sha.Success)
        {
            Problem = L.F("Version {0} has no SHA-256 line, so it is not used.", tag);
            return null;
        }
        if (url.Length == 0 || !Allowed(url))
        {
            Problem = L.F("The download of version {0} is not on GitHub, so it is not used.", tag);
            return null;
        }
        if (size >= 0 && (size < MinBytes || size > MaxBytes))
        {
            Problem = L.F("The download of version {0} has an unexpected size, so it is not used.", tag);
            return null;
        }
        return new ReleaseInfo(tag, v, url, sha.Groups[1].Value.ToLowerInvariant(), body);
    }

    private bool Allowed(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u)
        && ((u.Scheme == Uri.UriSchemeHttps && (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                                                || u.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
            || (u.IsFile && _localFeed));

    /// <summary>Downloads to ".part", checks the SHA-256 and the exe's own version, then renames it. The checked path, or
    /// null (anything downloaded is deleted).</summary>
    public async Task<string?> DownloadAsync(ReleaseInfo r, IProgress<double> p, CancellationToken ct)
    {
        Problem = null;
        Directory.CreateDirectory(_o.DownloadDir);
        var final = Path.Combine(_o.DownloadDir, AssetName);
        var part = final + ".part";
        Delete(part);
        Delete(final);
        try
        {
            if (!Allowed(r.AssetUrl)) throw new InvalidOperationException(L.T("The download is not on GitHub."));
            var u = new Uri(r.AssetUrl);
            long total;
            Stream source;
            HttpResponseMessage? response = null;
            if (u.IsFile)
            {
                source = File.OpenRead(u.LocalPath);
                total = source.Length;
            }
            else
            {
                response = await _http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri is { } landed && !Allowed(landed.ToString()))
                    throw new InvalidOperationException(L.T("The download is not on GitHub."));
                total = response.Content.Headers.ContentLength ?? -1;
                source = await response.Content.ReadAsStreamAsync(ct);
            }
            using (response)
            await using (source)
            await using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
            {
                var buffer = new byte[81920];
                long done = 0;
                int n;
                while ((n = await source.ReadAsync(buffer, ct)) > 0)
                {
                    done += n;
                    if (done > MaxBytes) throw new InvalidOperationException(L.T("The download is larger than 200 MB."));
                    await file.WriteAsync(buffer.AsMemory(0, n), ct);
                    if (total > 0) p.Report((double)done / total);
                }
                if (done < MinBytes) throw new InvalidOperationException(L.T("The download is smaller than 1 MB."));
            }
            if (!Hash(part).Equals(r.Sha256, StringComparison.OrdinalIgnoreCase))
                return Refuse(part, L.T("The download does not match its SHA-256, so it was deleted."));
            if (VersionText.Parse(_o.ProductVersionOf(part)) != r.Version)
                return Refuse(part, L.F("The downloaded file is not version {0}, so it was deleted.", r.Tag));
            File.Move(part, final, overwrite: true);
            return final;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException
                                       or OperationCanceledException)
        {
            Delete(part);
            Problem = L.F("The update could not be downloaded: {0}", e.Message);
            return null;
        }
    }

    private string? Refuse(string part, string why)
    {
        Delete(part);
        Problem = why;
        return null;
    }

    private static string Hash(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    private static void Delete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Swaps the running exe for the checked one and restarts with --updated: only when no task runs and no
    /// restore journal is open (false: try again when they are done). Copies to ".new.exe" and checks it there, renames
    /// the running exe to ".old.exe" and the new one into its place, and puts the old one back if that fails.</summary>
    public bool InstallAndRestart(string verifiedExe, string version)
    {
        if (!_o.CanRestart() || _o.RunningExe is not { } running) return false;
        var dir = Path.GetDirectoryName(running)!;
        var name = Path.GetFileNameWithoutExtension(running);
        var fresh = Path.Combine(dir, name + ".new.exe");
        var old = Path.Combine(dir, name + ".old.exe");
        try
        {
            File.Copy(verifiedExe, fresh, overwrite: true);
            if (Hash(fresh) != Hash(verifiedExe)) { Delete(fresh); return false; }
            Delete(old);
            File.Move(running, old);
            try { File.Move(fresh, running); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                File.Move(old, running);
                Delete(fresh);
                return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Delete(fresh);
            Problem = L.F("The update could not be installed: {0}", e.Message);
            return false;
        }
        return _o.Start(running, new[] { "--updated", version });
    }

    /// <summary>Deletes the ".old.exe" a previous update left next to the exe (at start).</summary>
    public static void DeleteOldCopy(string? runningExe)
    {
        if (runningExe == null) return;
        Delete(Path.Combine(Path.GetDirectoryName(runningExe)!, Path.GetFileNameWithoutExtension(runningExe) + ".old.exe"));
    }

    /// <summary>An exe under "builds\" next to build.ps1: the developer's own build, which never updates.</summary>
    public static bool IsDeveloperBuild(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return false;
        for (var d = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(exePath))!); d != null; d = d.Parent)
            if (d.Name.Equals("builds", StringComparison.OrdinalIgnoreCase) && d.Parent != null && File.Exists(Path.Combine(d.Parent.FullName, "build.ps1")))
                return true;
        return false;
    }
}
