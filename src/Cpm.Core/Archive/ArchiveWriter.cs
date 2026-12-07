// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;
using Cpm.Core.Paths;
using Cpm.Core.Platform;
using Cpm.Core.Safety;
using Cpm.Core.Settings;

namespace Cpm.Core.Archive;

/// <summary>
/// Writes a planned backup as a .cpm (SPEC §10): "&lt;dest&gt;\.&lt;name&gt;.cpm.partial" first, the SHA-256 of every file
/// computed while writing, transcripts copied live, the desktop parts staged between two "is Claude closed?" checks
/// (SPEC R4), README.txt and manifest.json last. The file is checked before it gets its real name; on cancel or
/// error the partial file is deleted, so a half-written backup never looks like a real one.
/// </summary>
public sealed class ArchiveWriter
{
    private readonly ProfileRegistry _reg;
    private readonly IPlatform _platform;
    private readonly RunningDetector _run;
    private readonly AppPaths _app;
    private readonly Func<string, Stream> _open;

    public ArchiveWriter(ProfileRegistry reg, IPlatform platform, RunningDetector run, AppPaths app, Func<string, Stream>? openOutput = null)
    {
        _reg = reg;
        _platform = platform;
        _run = run;
        _app = app;
        _open = openOutput ?? (path => new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16));
    }

    /// <summary>The file a backup holds open, for itself alone, in its staging folder while it writes.</summary>
    public const string StagingLockName = ".writing";

    /// <summary>Deletes backup staging folders nobody is writing (left by a stopped app); one whose lock file is held
    /// open (by this copy of the app or another) stays.</summary>
    public static int RemoveStaleStaging(AppPaths app)
    {
        if (!Directory.Exists(app.BackupStagingDir)) return 0;
        var removed = 0;
        foreach (var d in Directory.GetDirectories(app.BackupStagingDir))
        {
            try
            {
                var lockFile = Path.Combine(d, StagingLockName);
                if (File.Exists(lockFile))
                    using (new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                Directory.Delete(d, true);
                removed++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* being written */ }
        }
        return removed;
    }

    /// <summary>The machine name recorded in the manifest (golden samples use a neutral one).</summary>
    public string MachineName { get; set; } = Environment.MachineName;

    /// <summary>Memory reading for the pause between files (tests give a calm one).</summary>
    public Func<(long freeMb, long appMb)>? MemorySource { get; set; }

    public BackupResult Write(BackupRequest req, BackupPlan plan, CancelFlag c, IProgressSink p)
    {
        if (plan.Blockers.Count > 0) throw new InvalidOperationException(plan.Blockers[0]);

        Directory.CreateDirectory(req.DestinationFolder);
        var name = req.Profiles.Count == 1 ? req.Profiles[0].DisplayName : "Profiles";
        if (req.OnlySessionIds is { Count: 1 } && plan.Sessions is [var session])
            name = string.IsNullOrWhiteSpace(session.Title) ? session.Id : session.Title;
        var stem = SafeName(name) + " " +
                   DateTime.Now.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture);
        var partial = Path.Combine(req.DestinationFolder, "." + stem + "." + Guid.NewGuid().ToString("N")[..6] + ".cpm.partial");
        var backupId = Guid.NewGuid().ToString("N");
        var staging = Path.Combine(_app.BackupStagingDir, backupId);
        var written = new List<ManifestFile>();
        var skipped = new List<ManifestSkipped>();
        var warnings = plan.Warnings.ToList();
        var droppedDesktop = false;
        FileStream? stagingLock = null;
        try
        {
            Directory.CreateDirectory(staging);
            stagingLock = new FileStream(Path.Combine(staging, StagingLockName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            using (var output = _open(partial))
            {
                // With a password the zip goes through AES-256-GCM chunks; disposing the encrypting stream seals the last one.
                using (var encrypted = req.Password != null ? CpmCrypto.EncryptTo(output, req.Password, req.PasswordHint) : null)
                using (var zip = new ZipArchive(encrypted ?? output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
                {
                    var total = plan.Files.Count;
                    var done = 0;
                    foreach (var f in plan.Files.Where(f => !f.DesktopPart))
                    {
                        c.ThrowIfSet();
                        Add(zip, f, f.Source, written, skipped);
                        p.Report(new JobProgress(L.T("Backing up"), ++done, total, f.Rel));
                        MemoryGuard.PauseWhileHeavy(c, MemorySource);
                    }

                    // The desktop parts of each profile: copied aside, then added only if Claude stayed closed meanwhile.
                    foreach (var group in plan.Files.Where(f => f.DesktopPart).GroupBy(f => f.ProfileId))
                    {
                        var profile = req.Profiles.First(x => x.Id == group.Key);
                        var staged = new List<(PlannedFile File, string Copy)>();
                        // Not known to be closed before copying (open, or the process list could not be read): nothing
                        // is copied, and that is a drop like one found after copying, never a silent gap.
                        var stateBefore = _run.GetState(profile);
                        var closedBefore = stateBefore is RunState.Closed or RunState.CodeRunning;
                        if (closedBefore)
                            foreach (var f in group)
                            {
                                c.ThrowIfSet();
                                var copy = Path.Combine(staging, profile.Id, f.Rel.Replace('/', Path.DirectorySeparatorChar));
                                try
                                {
                                    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                                    using (var src = SafeFs.OpenShared(f.Source))
                                    using (var dst = File.Create(copy))
                                        src.CopyTo(dst);
                                    File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(f.Source));
                                    staged.Add((f, copy));
                                }
                                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped.Add(new ManifestSkipped(f.Rel, e.Message)); }
                                p.Report(new JobProgress(L.T("Backing up"), ++done, total, f.Rel));
                            }
                        var stateAfter = closedBefore ? _run.GetState(profile) : stateBefore;
                        if (!closedBefore || stateAfter is not (RunState.Closed or RunState.CodeRunning))
                        {
                            droppedDesktop = true;
                            warnings.Add(stateBefore == RunState.Unknown || stateAfter == RunState.Unknown
                                ? L.F("Could not check whether Claude ({0}) is closed, so its app data was left out. The Claude Code sessions are in the backup. Back up again to include the rest.", profile.DisplayName)
                                : L.F("Claude ({0}) was opened during the backup, so its app data was left out. The Claude Code sessions are in the backup. Back up again with Claude closed to include the rest.", profile.DisplayName));
                            continue;
                        }
                        foreach (var (f, copy) in staged)
                        {
                            c.ThrowIfSet();
                            Add(zip, f, copy, written, skipped);
                            MemoryGuard.PauseWhileHeavy(c, MemorySource);
                        }
                    }

                    var manifest = new Manifest
                    {
                        BackupId = backupId,
                        CreatedUtc = DateTime.UtcNow,
                        App = new ManifestApp(typeof(ArchiveWriter).Assembly.GetName().Version?.ToString(2) ?? "0"),
                        Source = Source(plan),
                        Preset = req.Preset.ToString(),
                        SessionSelection = req.OnlySessionIds != null,
                        Consistency = req.SkipDesktopParts || droppedDesktop || plan.DesktopSkippedFor is { Count: > 0 } ? "transcripts-only" : "app-closed",
                        IncludesSignIn = req.Preset == BackupPreset.FullCopyThisPc,
                        Profiles = plan.Profiles.ToList(),
                        Projects = plan.Projects.ToList(),
                        Sessions = plan.Sessions.ToList(),
                        Files = written,
                        Excluded = plan.Excluded.ToList(),
                        Skipped = skipped,
                        Warnings = warnings,
                    };
                    Text(zip, "README.txt", Readme(manifest));
                    Text(zip, "manifest.json", JsonSerializer.Serialize(manifest, Manifest.Json));
                }
                output.Flush();
                if (output is FileStream fs) fs.Flush(true);
            }

            using (var check = ArchiveReader.Open(partial, req.Password))
            {
                var v = check.Verify(c, p);
                if (!v.Ok) throw new DamagedArchiveException(L.F("The new backup did not pass its check ({0}). It was not kept.", string.Join(", ", v.Damaged)));
            }
            var final = Unique(req.DestinationFolder, stem);
            File.Move(partial, final);
            // A backup of chosen sessions does not hold the profile: its "last backup" stays as it was.
            if (req.OnlySessionIds == null) MarkBackedUp(req.Profiles);
            RecordWritten(backupId);
            return new BackupResult(final, new FileInfo(final).Length, skipped.Select(s => s.Rel + ": " + s.Reason).ToList(), warnings, droppedDesktop);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
        finally
        {
            stagingLock?.Dispose();
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // One file into the zip. A source that cannot be opened is skipped (listed); a failing output stops the backup.
    private static void Add(ZipArchive zip, PlannedFile f, string source, List<ManifestFile> written, List<ManifestSkipped> skipped)
    {
        try { using (SafeFs.OpenShared(source)) { } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            skipped.Add(new ManifestSkipped(f.Rel, e.Message));
            return;
        }
        var mtime = File.GetLastWriteTimeUtc(source);
        var entry = zip.CreateEntry(f.EntryPath, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(Clamp(mtime));
        using var es = entry.Open();
        using var hs = new HashingStream(es);
        if (f.Root == "codeGlobalState" && f.Rel == "projects.json") WriteProjectsMap(source, hs);
        else if (f.Live) LiveCopy.CopyCompleteLines(source, hs);
        else
        {
            using var src = SafeFs.OpenShared(source);
            src.CopyTo(hs);
        }
        written.Add(new ManifestFile(f.EntryPath, f.Root, f.Rel, hs.Length, mtime, hs.Hash(), f.Live));
    }

    /// <summary>Only the "projects" map of .claude.json; oauthAccount, userID and machineID are skipped, never copied.</summary>
    private static void WriteProjectsMap(string globalState, Stream output)
    {
        // Opened shared, so Claude Code can go on saving it meanwhile (R6), and read in blocks whatever its size (R10).
        using var s = SafeFs.OpenShared(globalState);
        CopyProjectsMap(s, output);
    }

    /// <summary>Only the "projects" map of .claude.json; oauthAccount, userID and machineID are skipped, never copied.</summary>
    internal static void ProjectsMap(byte[] bytes, Stream output) => CopyProjectsMap(new MemoryStream(bytes, writable: false), output);

    /// <summary>Writes only the "projects" object of a .claude.json (or "{}"), byte for byte. The file is read in blocks
    /// to find where that object starts and ends, then that range is copied: every other value is skipped unread.</summary>
    internal static void CopyProjectsMap(Stream input, Stream output, int bufferSize = 1 << 16)
    {
        var (start, end) = FindProjects(input, Math.Max(bufferSize, 16));
        if (start < 0)
        {
            output.Write("{}"u8);
            return;
        }
        input.Position = start;
        var buf = new byte[Math.Max(bufferSize, 16)];
        for (var left = end - start; left > 0;)
        {
            var n = input.Read(buf, 0, (int)Math.Min(buf.Length, left));
            if (n <= 0) throw new EndOfStreamException();
            output.Write(buf, 0, n);
            left -= n;
        }
    }

    // The byte range of the top-level "projects" object, or (-1, -1).
    private static (long Start, long End) FindProjects(Stream input, int bufferSize)
    {
        var options = new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var state = new JsonReaderState(options);
        var buffer = new byte[bufferSize];
        input.Position = 0;
        Span<byte> bom = stackalloc byte[3];
        long offset = input.ReadAtLeast(bom, 3, throwOnEndOfStream: false) == 3 && bom.SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0;
        input.Position = offset;
        var filled = 0;
        var final = false;
        var nextIsProjects = false;
        long start = -1;
        var first = true;
        while (true)
        {
            if (!final)
            {
                var n = input.Read(buffer, filled, buffer.Length - filled);
                if (n == 0) final = true;
                filled += n;
            }
            var reader = new Utf8JsonReader(buffer.AsSpan(0, filled), final, state);
            while (reader.Read())
            {
                if (first)
                {
                    first = false;
                    if (reader.TokenType != JsonTokenType.StartObject) return (-1, -1);
                    continue;
                }
                if (start >= 0)
                {
                    if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 1) return (start, offset + reader.BytesConsumed);
                    continue;
                }
                if (reader.CurrentDepth != 1) continue;
                if (reader.TokenType == JsonTokenType.PropertyName) nextIsProjects = reader.ValueTextEquals("projects");
                else if (nextIsProjects)
                {
                    if (reader.TokenType == JsonTokenType.StartObject) start = offset + reader.TokenStartIndex;
                    else return (-1, -1);   // "projects" is not an object
                }
            }
            if (final) return (-1, -1);
            var used = (int)reader.BytesConsumed;
            state = reader.CurrentState;
            if (used == 0 && filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);   // one token longer than the buffer
            Buffer.BlockCopy(buffer, used, buffer, 0, filled - used);
            filled -= used;
            offset += used;
        }
    }

    private ManifestSource Source(BackupPlan plan)
    {
        var install = _platform.DetectClaude();
        return new ManifestSource(_platform.Os.ToString(), Environment.OSVersion.VersionString, MachineName, plan.SourceHome,
            _platform.Os == OsKind.Windows ? "windows" : "posix",
            new ManifestClaudeDesktop(install.Kind.ToString(), install.Version, install.PackageFamily), new ManifestClaudeCode(null));
    }

    private static string Readme(Manifest m) =>
        "Profile Manager for Claude backup" + Environment.NewLine + Environment.NewLine +
        "This file is a backup of Claude profiles, made by Profile Manager for Claude (an unofficial tool, not made by Anthropic)." + Environment.NewLine +
        "To restore it, open the app and choose Backup & move > Restore from file." + Environment.NewLine + Environment.NewLine +
        "Made: " + m.CreatedUtc.ToString("u") + Environment.NewLine +
        "Kind: " + m.Preset + Environment.NewLine +
        "Profiles: " + string.Join(", ", m.Profiles.Select(p => p.DisplayName)) + Environment.NewLine +
        "Files: " + m.Files.Count + Environment.NewLine;

    private static void Text(ZipArchive zip, string name, string text)
    {
        using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        s.Write(Encoding.UTF8.GetBytes(text));
    }

    private void MarkBackedUp(IReadOnlyList<Profile> profiles)
    {
        var now = DateTime.UtcNow;
        foreach (var p in profiles)
        {
            var e = _reg.Find(p.Id) ?? p.Registered ??
                    new RegisteredProfile(p.Id, p.DisplayName, ProfileColors.Default(p.Id), null, now, null, p.Paths.DesktopData, p.Paths.CodeConfig);
            _reg.Upsert(e with { LastBackupUtc = now });
        }
    }

    /// <summary>backups-written.json: the ids of backups this app wrote here (Task 18 trusts sign-in data only from these).</summary>
    private void RecordWritten(string backupId)
    {
        var path = Path.Combine(_app.DataDir, "backups-written.json");
        var ids = ReadWritten(_app);
        ids.Add(backupId);
        Directory.CreateDirectory(_app.DataDir);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(new { version = 1, ids }), keepBak: false, validateJson: true);
    }

    public static List<string> ReadWritten(AppPaths app)
    {
        var path = Path.Combine(app.DataDir, "backups-written.json");
        try
        {
            if (!File.Exists(path)) return new List<string>();
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("ids", out var arr) && arr.ValueKind == JsonValueKind.Array
                ? arr.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                : new List<string>();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new List<string>(); }
    }

    private static string Unique(string folder, string stem)
    {
        var path = Path.Combine(folder, stem + ".cpm");
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, stem + " (" + i + ").cpm");
        return path;
    }

    private static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(@"<>:""/\|?*").ToHashSet();
        var clean = new string(name.Select(ch => bad.Contains(ch) || char.IsControl(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
        // Leave room for the timestamp and partial-file suffix on both NTFS and APFS.
        var bounded = new System.Text.StringBuilder();
        var bytes = 0;
        foreach (var rune in clean.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 180) break;
            bounded.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        var result = bounded.ToString().TrimEnd(' ', '.');
        if (System.Text.RegularExpressions.Regex.IsMatch(result, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\.", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            result = "_" + result;
        return result.Length == 0 ? "Session" : result;
    }

    private static DateTime Clamp(DateTime utc)
    {
        var min = new DateTime(1980, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var max = new DateTime(2107, 12, 30, 0, 0, 0, DateTimeKind.Utc);
        return (utc < min ? min : utc > max ? max : utc).ToLocalTime();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Hashes and counts what is written through it.</summary>
    private sealed class HashingStream : Stream
    {
        private readonly Stream _inner;
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _length;

        public HashingStream(Stream inner) => _inner = inner;

        public string Hash() => Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _hash.AppendData(buffer);
            _inner.Write(buffer);
            _length += buffer.Length;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _hash.Dispose();
            base.Dispose(disposing);
        }
    }
}
