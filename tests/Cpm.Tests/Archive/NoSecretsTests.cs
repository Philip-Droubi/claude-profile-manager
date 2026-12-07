// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using Cpm.Core.Archive;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Archive;

public class NoSecretsTests : ArchiveTestBase
{
    [Theory]
    [InlineData(BackupPreset.SessionsAndSettings)]
    [InlineData(BackupPreset.Move)]
    public void Archive_contains_no_token_or_identity_markers(BackupPreset preset)
    {
        var req = Req(preset, "main", "omair") with { IncludeFileHistory = true, IncludeCoworkFiles = true };
        var result = Backup(req);
        var markers = new[]
        {
            "sk-ant-", "accessToken", "refreshToken", "mcpOAuth", "djEw", "\"oauthAccount\"", "\"userID\"", "\"machineID\"",
            FakeHome.FakeApiKey, FakeHome.FakeOauthToken, FakeHome.FakeRefreshToken, "fake-device-id", "RFBBUEk",
        };
        foreach (var (name, bytes) in Entries(result.ArchivePath))
        {
            var text = Encoding.UTF8.GetString(bytes);
            foreach (var m in markers) Assert.False(text.Contains(m, StringComparison.Ordinal), $"{m} found in {name}");
        }
        var raw = Encoding.Latin1.GetString(File.ReadAllBytes(result.ArchivePath));
        Assert.DoesNotContain(FakeHome.FakeApiKey, raw);
    }

    [Fact]
    public void A_main_profile_session_backup_holds_no_global_state_and_no_secrets()
    {
        // The main profile's .claude.json is outside its .claude folder: a session backup must not take it whole.
        h.AddDesktopRecord(h.MainDesktopData, "main-account-0001", "main-org-0001", "m1", "cm1", projectDir, title: "Main session");
        h.AddTranscript(h.MainConfig, projectDir, "cm1");
        var result = Backup(Req(BackupPreset.SessionsAndSettings, "main") with { OnlySessionIds = new[] { "local_m1" } });
        var entries = Entries(result.ArchivePath);
        Assert.Contains(entries.Keys, e => e.EndsWith("cm1.jsonl", StringComparison.Ordinal));
        Assert.DoesNotContain(entries.Keys, e => e.Contains("/codeGlobalState/", StringComparison.Ordinal));
        var markers = new[] { "\"oauthAccount\"", "\"userID\"", "\"machineID\"", FakeHome.FakeApiKey, FakeHome.FakeOauthToken };
        foreach (var (name, bytes) in entries)
        {
            var text = Encoding.UTF8.GetString(bytes);
            foreach (var m in markers) Assert.False(text.Contains(m, StringComparison.Ordinal), $"{m} found in {name}");
        }
    }
}
