// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Cpm.Core.Claude;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;
using Cpm.Core.Sessions;
using Cpm.Core.Settings;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Sessions;

public class SessionIndexTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 21, 12, 0, 0, DateTimeKind.Utc);
    private const string Acct = "omair-account-0001", Org = "omair-org-0001";
    private readonly FakeHome h = FakeHome.ThisPc();
    private readonly FakePlatform platform = new();

    public void Dispose() => h.Dispose();

    private Profile Omair() =>
        new ProfileDiscovery(h.Roots, platform, new ProfileRegistry(new AppPaths(h.Roots, OsKind.Windows).RegistryFile)).Discover()
            .Profiles.Single(p => p.Id == "omair");

    private string Data => h.ExtraDesktopData("omair");
    private string Config => h.ExtraConfig("omair");

    private IReadOnlyList<SessionInfo> Build()
    {
        var p = Omair();
        return new SessionIndex(h.Roots, () => Now).Build(p, AccountReader.Read(p), new CancelFlag());
    }

    private string Folder(string name)
    {
        var dir = Path.Combine(h.Roots.Home, "work", name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string L(JsonObject o) => o.ToJsonString();

    private static string UserLine(string cwd, string id, string entry, string text, string ts = "2026-11-01T10:00:00Z") =>
        L(new JsonObject { ["type"] = "user", ["cwd"] = cwd, ["sessionId"] = id, ["entrypoint"] = entry, ["timestamp"] = ts,
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = text } });

    [Fact]
    public void Index_links_records_to_transcripts_and_flags_missing()
    {
        var one = Folder("one");
        h.AddDesktopRecord(Data, Acct, Org, "r1", "c1", one, title: "First session");
        var transcript = h.AddTranscript(Config, one, "c1");
        h.AddDesktopRecord(Data, Acct, Org, "r2", "c2", one, title: "No transcript");

        var all = Build();
        var r1 = all.Single(s => s.Id == "local_r1");
        Assert.Equal(SessionKind.DesktopCode, r1.Kind);
        Assert.Equal("omair", r1.ProfileId);
        Assert.Equal("c1", r1.CliSessionId);
        Assert.Equal("First session", r1.Title);
        Assert.Equal(one, r1.Cwd);
        Assert.Equal(transcript, r1.TranscriptPath);
        Assert.True(r1.Bytes >= new FileInfo(transcript).Length);
        Assert.False(r1.TranscriptMissing);
        Assert.Equal("claude-opus-5-5", r1.Model);
        Assert.Equal(new DateTime(2026, 11, 1, 10, 0, 5, DateTimeKind.Utc), r1.LastActivityUtc);

        var r2 = all.Single(s => s.Id == "local_r2");
        Assert.True(r2.TranscriptMissing);
        Assert.Null(r2.TranscriptPath);
        Assert.DoesNotContain(all, s => s.Kind == SessionKind.Cli);
    }

    [Fact]
    public void Archived_and_tombstoned_records()
    {
        var one = Folder("one");
        h.AddDesktopRecord(Data, Acct, Org, "a1", "ca1", one);
        h.AddDesktopRecord(Data, Acct, Org, "a2", "ca2", one);
        h.Write(Path.Combine(Data, "claude-code-sessions", Acct, Org, "archived-sessions.idx"), "{\"v\":1,\"archived\":[\"local_a2\"]}");
        h.Write(Path.Combine(Data, "claude-code-sessions", Acct, Org, "deleted_0b1c"), "1763700000000");
        var all = Build();
        Assert.False(all.Single(s => s.Id == "local_a1").Archived);
        Assert.True(all.Single(s => s.Id == "local_a2").Archived);
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void Other_account_records_are_hidden()
    {
        var one = Folder("one");
        h.AddDesktopRecord(Data, Acct, Org, "mine", "cm", one);
        h.AddDesktopRecord(Data, "other-account", "other-org", "theirs", "ct", one);
        var all = Build();
        Assert.False(all.Single(s => s.Id == "local_mine").Hidden);
        var theirs = all.Single(s => s.Id == "local_theirs");
        Assert.True(theirs.Hidden);
        Assert.Equal(Path.Combine("other-account", "other-org"), theirs.AccountFolder);
    }

    [Fact]
    public void Cli_only_transcript_becomes_cli_session_with_first_cwd()
    {
        var y = Folder("y");
        var path = h.AddTranscript(Config, y, "cli-9",
            L(new JsonObject { ["type"] = "queue-operation", ["operation"] = "enqueue", ["sessionId"] = "cli-9" }),
            UserLine(y, "cli-9", "cli", "Fix the login bug: the session cookie is dropped after the redirect from the identity provider, which logs users out"),
            L(new JsonObject { ["type"] = "assistant", ["cwd"] = Folder("z"), ["sessionId"] = "cli-9", ["timestamp"] = "2026-11-02T08:00:00Z" }));
        var s = Assert.Single(Build());
        Assert.Equal(SessionKind.Cli, s.Kind);
        Assert.Equal("cli-9", s.Id);
        Assert.Equal(y, s.Cwd);
        Assert.Equal(path, s.TranscriptPath);
        Assert.Equal(80, s.Title!.Length);
        Assert.StartsWith("Fix the login bug", s.Title);
        Assert.Equal(new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc), s.CreatedUtc);
    }

    [Fact]
    public void Cli_title_prefers_custom_title_line_then_file()
    {
        var y = Folder("y");
        h.AddTranscript(Config, y, "t1", UserLine(y, "t1", "cli", "first words"),
            L(new JsonObject { ["type"] = "custom-title", ["customTitle"] = "Login fix" }));
        h.AddTranscript(Config, y, "t2", UserLine(y, "t2", "cli", "other words"));
        h.Write(Path.Combine(Config, "projects", ProjectFolderName.Encode(y), "t2", "custom-title.json"), "{\"customTitle\":\"From the file\"}");
        var all = Build();
        Assert.Equal("Login fix", all.Single(s => s.Id == "t1").Title);
        Assert.Equal("From the file", all.Single(s => s.Id == "t2").Title);
    }

    [Fact]
    public void Relocated_duplicate_is_listed_once_at_the_records_path()
    {
        var a = Folder("a");
        var b = Folder("b");
        h.AddDesktopRecord(Data, Acct, Org, "d1", "dup", a);
        var atRecord = h.AddTranscript(Config, a, "dup");
        h.AddTranscript(Config, b, "dup");
        var s = Assert.Single(Build());
        Assert.Equal(SessionKind.DesktopCode, s.Kind);
        Assert.Equal(atRecord, s.TranscriptPath);
    }

    [Fact]
    public void Transcript_found_by_name_when_not_under_the_records_folder()
    {
        var moved = Folder("moved");
        h.AddDesktopRecord(Data, Acct, Org, "m1", "cm1", Folder("original"));
        var elsewhere = h.AddTranscript(Config, moved, "cm1");
        Assert.Equal(elsewhere, Assert.Single(Build()).TranscriptPath);
    }

    [Fact]
    public void Missing_folder_is_flagged()
    {
        h.AddDesktopRecord(Data, Acct, Org, "gone", "cg", Path.Combine(h.Roots.Home, "work", "deleted-project"));
        Assert.True(Assert.Single(Build()).FolderMissing);
    }

    [Fact]
    public void Cli_session_25_days_old_deletes_in_5_days()
    {
        var y = Folder("y");
        var path = h.AddTranscript(Config, y, "old-cli", UserLine(y, "old-cli", "cli", "hello"));
        File.SetLastWriteTimeUtc(path, Now.AddDays(-25));
        var s = Assert.Single(Build());
        Assert.Equal(Now.AddDays(-25), s.LastActivityUtc);
        Assert.Equal(5, s.DeletesInDays);
    }

    [Fact]
    public void Desktop_session_never_deletes_by_default()
    {
        var one = Folder("one");
        h.AddDesktopRecord(Data, Acct, Org, "old", "cold", one, lastActivity: Now.AddDays(-60));
        h.AddTranscript(Config, one, "cold");
        Assert.Null(Assert.Single(Build()).DeletesInDays);

        h.Write(Path.Combine(Config, "settings.json"), "{\"desktopSessionCleanupPeriodDays\": 90}");
        Assert.Equal(30, Assert.Single(Build()).DeletesInDays);
    }

    [Fact]
    public void Prior_transcripts_are_grouped_under_their_record_not_listed_as_cli()
    {
        var one = Folder("one");
        var record = new JsonObject
        {
            ["sessionId"] = "local_g1", ["cliSessionId"] = "c-new", ["lastAssistantCliSessionId"] = "c-mid",
            ["priorCliSessionIds"] = new JsonArray("c-old"), ["cwd"] = one, ["originCwd"] = one, ["title"] = "Grouped",
            ["createdAt"] = 1763100000000, ["lastActivityAt"] = 1763700000000, ["model"] = "claude-opus-5-5", ["isArchived"] = false,
        };
        h.Write(Path.Combine(Data, "claude-code-sessions", Acct, Org, "local_g1.json"), record.ToJsonString());
        var sizes = new[] { "c-new", "c-mid", "c-old" }.Sum(id => new FileInfo(h.AddTranscript(Config, one, id)).Length);
        var s = Assert.Single(Build());
        Assert.Equal(SessionKind.DesktopCode, s.Kind);
        Assert.True(s.Bytes >= sizes);
    }

    [Fact]
    public void Unreferenced_transcript_with_desktop_entrypoint_is_exempt_from_retention()
    {
        var y = Folder("y");
        var path = h.AddTranscript(Config, y, "orphan-desktop");   // default lines carry "claude-desktop"
        File.SetLastWriteTimeUtc(path, Now.AddDays(-60));
        var s = Assert.Single(Build());
        Assert.Equal(SessionKind.Cli, s.Kind);
        Assert.Null(s.DeletesInDays);
    }

    [Fact]
    public void Cowork_records_are_read_tolerantly()
    {
        h.Write(Path.Combine(Data, "local-agent-mode-sessions", Acct, Org, "local_cw1.json"),
            "{\"sessionId\":\"local_cw1\",\"title\":\"Plan the trip\",\"createdAt\":1763100000000,\"lastActivityAt\":1763700000000,\"extra\":{\"x\":[1,2]}}");
        h.Write(Path.Combine(Data, "local-agent-mode-sessions", Acct, Org, "scheduled-tasks.json"), "{\"tasks\":[]}");
        h.Write(Path.Combine(Data, "local-agent-mode-sessions", Acct, Org, "broken.json"), "{not json");
        h.Write(Path.Combine(Data, "local-agent-mode-sessions", "skills-plugin", "a", "b", "local_skill.json"), "{\"sessionId\":\"local_skill\"}");
        var s = Assert.Single(Build());
        Assert.Equal(SessionKind.Cowork, s.Kind);
        Assert.Equal("Plan the trip", s.Title);
    }

    [Fact, Trait("Heavy", "1")]
    public void Index_of_huge_transcript_stays_under_300MB()
    {
        var y = Folder("y");
        var path = Path.Combine(Config, "projects", ProjectFolderName.Encode(y), "huge.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var fs = File.Create(path))
        {
            void W(string s) => fs.Write(Encoding.UTF8.GetBytes(s));
            W(UserLine(y, "huge", "cli", "start") + "\n");
            var chunk = new string('a', 1024 * 1024);
            W("{\"type\":\"user\",\"cwd\":\"x\",\"message\":{\"content\":\"");
            for (var i = 0; i < 200; i++) W(chunk);
            W("\"}}\n");
            var line = L(new JsonObject { ["type"] = "assistant", ["text"] = new string('b', 1000) }) + "\n";
            var lineBytes = Encoding.UTF8.GetBytes(line);
            for (long written = 0; written < 100L * 1024 * 1024; written += lineBytes.Length) fs.Write(lineBytes);
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        var before = proc.WorkingSet64;
        var peakBefore = proc.PeakWorkingSet64;
        var s = Assert.Single(Build());
        proc.Refresh();
        var grew = Math.Max(proc.PeakWorkingSet64 - Math.Max(peakBefore, before), proc.WorkingSet64 - before);
        Assert.Equal("start", s.Title);
        Assert.True(grew < 300L * 1024 * 1024, $"working set grew by {grew / (1024 * 1024)} MB");
    }
}
