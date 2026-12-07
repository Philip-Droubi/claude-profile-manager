// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cpm.Core.Archive;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Xunit;

namespace Cpm.Tests.Archive;

public class ArchiveWriterTests : ArchiveTestBase
{
    /// <summary>A stream that fails like a full disk after a number of bytes.</summary>
    private sealed class FullDiskStream : FileStream
    {
        private long _left;
        public FullDiskStream(string path, long bytes) : base(path, FileMode.Create, FileAccess.ReadWrite) => _left = bytes;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if ((_left -= buffer.Length) < 0) throw new IOException("There is not enough space on the disk.");
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    }

    [Fact]
    public void Write_then_verify_is_ok_and_hashes_match()
    {
        var result = Backup(Req(BackupPreset.Move, "omair"));
        Assert.True(File.Exists(result.ArchivePath));
        Assert.Matches(@"^omair \d{4}-\d{2}-\d{2} \d{4}\.cpm$", Path.GetFileName(result.ArchivePath));
        Assert.Empty(Directory.GetFiles(dest, "*.partial", SearchOption.AllDirectories));

        using (var reader = ArchiveReader.Open(result.ArchivePath, null))
        {
            Assert.True(reader.Verify(new CancelFlag(), new Sink()).Ok);
            var m = reader.Manifest;
            Assert.Equal("cpm", m.Format);
            Assert.Equal("1.0", m.FormatVersion);
            Assert.Equal("Move", m.Preset);
            Assert.False(m.IncludesSignIn);
            var transcript = m.Files.Single(f => f.Rel.EndsWith("c1.jsonl"));
            Assert.True(transcript.Live);
            Assert.StartsWith("profiles/omair/codeConfig/projects/", transcript.Path);
            using var s = reader.OpenEntry(transcript.Path);
            Assert.Equal(transcript.Sha256, Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant());
        }
        var entries = Entries(result.ArchivePath);
        Assert.Contains("manifest.json", entries.Keys);
        Assert.Contains("README.txt", entries.Keys);
        var projects = JsonDocument.Parse(entries["profiles/omair/codeGlobalState/projects.json"]);
        Assert.Equal(JsonValueKind.Object, projects.RootElement.ValueKind);
        Assert.NotNull(reg.Find("omair")!.LastBackupUtc);
        Assert.Contains(reader_Id(result.ArchivePath), File.ReadAllText(Path.Combine(app.DataDir, "backups-written.json")));
    }

    [Fact]
    public void Single_session_backup_uses_the_session_title()
    {
        var req = Req(BackupPreset.SessionsAndSettings, "omair") with { OnlySessionIds = new[] { "c1" } };
        Assert.StartsWith("Shop checkout ", Path.GetFileName(Backup(req).ArchivePath));
    }

    [Fact]
    public void Deleting_one_session_can_be_undone_without_touching_project_memory()
    {
        var profile = P("omair");
        var index = new Cpm.Core.Sessions.SessionIndex(h.Roots);
        var session = index.Build(profile, AccountReader.Read(profile), new CancelFlag()).Single(s => s.CliSessionId == "c1");
        var guard = Cpm.Core.Safety.PathGuard.Create(h.Roots, app, h.MainDesktopData, h.MainConfig, h.PackageFamily, "manager.exe");
        var q = new Cpm.Core.Safety.Quarantine(app, guard);
        Cpm.Core.Sessions.SessionRemoval.Remove(profile, session, index, Run(), guard, q, new CancelFlag());
        Assert.False(File.Exists(session.RecordPath));
        Assert.False(File.Exists(session.TranscriptPath));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(session.TranscriptPath!)!, "memory", "MEMORY.md")));
        q.Undo(q.List().First());
        Assert.Empty(q.List());
        Assert.True(File.Exists(session.RecordPath));
        Assert.True(File.Exists(session.TranscriptPath));
    }

    private static string reader_Id(string archive)
    {
        using var r = ArchiveReader.Open(archive, null);
        return r.Manifest.BackupId;
    }

    [Fact]
    public void Second_backup_in_the_same_minute_gets_a_number()
    {
        var first = Backup(Req(BackupPreset.SessionsAndSettings, "omair"));
        var second = Backup(Req(BackupPreset.SessionsAndSettings, "omair"));
        Assert.NotEqual(first.ArchivePath, second.ArchivePath);
        Assert.True(File.Exists(first.ArchivePath) && File.Exists(second.ArchivePath));
        var several = Backup(Req(BackupPreset.SessionsAndSettings, "main", "omair"));
        Assert.StartsWith("Profiles ", Path.GetFileName(several.ArchivePath));
    }

    [Fact]
    public void Profile_started_during_backup_drops_desktop_parts_with_warning()
    {
        var sink = new Sink();
        sink.On = p =>
        {
            if (p.Detail != null && p.Detail.Contains("claude-code-sessions") && platform.Processes.Count == 0) StartClaude("omair");
        };
        var result = Backup(Req(BackupPreset.SessionsAndSettings, "omair"), sink);
        Assert.NotEmpty(result.Warnings);
        var entries = Entries(result.ArchivePath).Keys.ToList();
        Assert.DoesNotContain(entries, e => e.Contains("/desktopData/"));
        Assert.Contains(entries, e => e.EndsWith("c1.jsonl"));
        using var r = ArchiveReader.Open(result.ArchivePath, null);
        Assert.DoesNotContain(r.Manifest.Files, f => f.Root == "desktopData");
        Assert.Equal(result.Warnings, r.Manifest.Warnings);
    }

    [Fact]
    public void Cancel_midway_leaves_no_cpm_and_no_partial()
    {
        var cancel = new CancelFlag();
        var sink = new Sink { On = _ => cancel.Set() };
        Assert.Throws<OperationCanceledException>(() => Backup(Req(BackupPreset.Move, "omair"), sink, cancel));
        Assert.Empty(Directory.GetFiles(dest, "*", SearchOption.AllDirectories));
        Assert.Null(reg.Find("omair")?.LastBackupUtc);
    }

    [Fact]
    public void Disk_full_midway_leaves_no_cpm()
    {
        var req = Req(BackupPreset.Move, "omair");
        var plan = Planner().Plan(req);
        var writer = new ArchiveWriter(reg, platform, Run(), app, path => new FullDiskStream(path, 2000)) { MemorySource = () => (8000, 100) };
        Assert.ThrowsAny<IOException>(() => writer.Write(req, plan, new CancelFlag(), new Sink()));
        Assert.Empty(Directory.GetFiles(dest, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Blocked_plan_is_refused_by_the_writer()
    {
        StartClaude("omair");
        var req = Req(BackupPreset.SessionsAndSettings, "omair");
        Assert.Throws<InvalidOperationException>(() => Writer().Write(req, Planner().Plan(req), new CancelFlag(), new Sink()));
    }

    [Fact, Trait("Heavy", "1")]
    public void Backup_of_huge_transcript_stays_under_400MB()
    {
        var path = Path.Combine(h.ExtraConfig("omair"), "projects", ProjectFolderName.Encode(projectDir), "huge.jsonl");
        using (var fs = File.Create(path))
        {
            void W(string s) => fs.Write(Encoding.UTF8.GetBytes(s));
            W("{\"type\":\"user\",\"cwd\":\"x\",\"entrypoint\":\"cli\",\"message\":{\"content\":\"start\"}}\n");
            var chunk = new string('a', 1024 * 1024);
            W("{\"type\":\"user\",\"message\":{\"content\":\"");
            for (var i = 0; i < 200; i++) W(chunk);
            W("\"}}\n");
            var line = Encoding.UTF8.GetBytes("{\"type\":\"assistant\",\"text\":\"" + new string('b', 1000) + "\"}\n");
            for (long written = 0; written < 100L * 1024 * 1024; written += line.Length) fs.Write(line);
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        var before = proc.WorkingSet64;
        var peakBefore = proc.PeakWorkingSet64;
        var watch = Stopwatch.StartNew();
        var result = Backup(Req(BackupPreset.Move, "omair"));
        watch.Stop();
        proc.Refresh();
        var grew = Math.Max(proc.PeakWorkingSet64 - Math.Max(peakBefore, before), proc.WorkingSet64 - before);
        Assert.True(grew < 400L * 1024 * 1024, $"working set grew by {grew / (1024 * 1024)} MB");
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "cpm-backup-timing.txt"),
            $"{DateTime.Now:s} 300 MB fixture: {watch.Elapsed.TotalSeconds:F1} s, archive {new FileInfo(result.ArchivePath).Length / (1024 * 1024)} MB, grew {grew / (1024 * 1024)} MB{Environment.NewLine}");
    }
}
