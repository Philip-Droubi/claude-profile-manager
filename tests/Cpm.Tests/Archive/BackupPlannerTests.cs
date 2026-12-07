// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Xunit;

namespace Cpm.Tests.Archive;

public class BackupPlannerTests : ArchiveTestBase
{
    [Theory]
    [InlineData(BackupPreset.SessionsAndSettings)]
    [InlineData(BackupPreset.Move)]
    public void Normal_presets_exclude_sign_in_identity_config_and_state_copies(BackupPreset preset)
    {
        var plan = Plan(preset, "main", "omair");
        var names = plan.Files.Select(f => f.Root + "/" + f.Rel).ToList();
        foreach (var bad in new[] { "Local State", "Network/", "config.json", ".credentials.json", "ant-did", "ssh-remote-server-state.json",
                     "link-key", ".claude.json", "backups/", "sessions/", "Cache/", "vm_bundles/", "claude-code/", "shell-snapshots/",
                     "telemetry/", "skills-plugin/", "plugin-directory-cache", "file-history/" })
            Assert.DoesNotContain(names, n => ("/" + n).Contains("/" + bad, StringComparison.OrdinalIgnoreCase));   // on a name boundary
        Assert.Contains(plan.Excluded, e => e.Count > 0);
        Assert.Empty(plan.Blockers);
    }

    [Fact]
    public void Move_preset_includes_transcripts_subagents_memory_records_settings_skills()
    {
        var names = Plan(BackupPreset.Move).Files.Select(f => f.Root + "/" + f.Rel).ToList();
        var folder = Cpm.Core.Claude.ProjectFolderName.Encode(projectDir);
        foreach (var good in new[]
                 {
                     "codeConfig/projects/" + folder + "/c1.jsonl", "codeConfig/projects/" + folder + "/c1/subagents/agent-0123456789abcdef0.jsonl",
                     "codeConfig/projects/" + folder + "/memory/MEMORY.md", "codeConfig/settings.json", "codeConfig/CLAUDE.md",
                     "codeConfig/skills/my-skill/SKILL.md", "codeConfig/history.jsonl", "codeConfig/plugins/installed_plugins.json",
                     "desktopData/claude-code-sessions/" + Acct + "/" + Org + "/local_r1.json", "desktopData/side-session-notes/n1.md",
                     "desktopData/git-worktrees.json", "desktopData/claude_desktop_config.json", "codeGlobalState/projects.json",
                 })
            Assert.Contains(good, names);
        Assert.True(Plan(BackupPreset.Move).Files.Single(f => f.Rel.EndsWith("c1.jsonl")).Live);
    }

    [Fact]
    public void Undo_history_only_when_ticked()
    {
        var req = Req(BackupPreset.SessionsAndSettings, "omair") with { IncludeFileHistory = true };
        Assert.Contains(Planner().Plan(req).Files, f => f.Rel == "file-history/s1/f1");
    }

    [Fact]
    public void Global_state_goes_only_as_profiles_id_codeGlobalState_projects_json()
    {
        var plan = Plan(BackupPreset.SessionsAndSettings, "main", "omair");
        var states = plan.Files.Where(f => f.Root == "codeGlobalState").ToList();
        Assert.Equal(2, states.Count);
        Assert.All(states, f => Assert.Equal("projects.json", f.Rel));
        Assert.DoesNotContain(plan.Files, f => f.Rel.EndsWith(".claude.json", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Cowork_files_only_when_ticked_and_stored_once_under_shared()
    {
        h.Write(Path.Combine(h.Roots.Home, "Claude", "trip.md"), "plan");
        Assert.DoesNotContain(Plan(BackupPreset.Move, "main", "omair").Files, f => f.Root == "coworkFiles");
        var req = Req(BackupPreset.Move, "main", "omair") with { IncludeCoworkFiles = true };
        var cowork = Planner().Plan(req).Files.Where(f => f.Root == "coworkFiles").ToList();
        var file = Assert.Single(cowork);
        Assert.Null(file.ProfileId);
        Assert.Equal("trip.md", file.Rel);
    }

    [Fact]
    public void Manifest_has_source_home_projects_and_sessions()
    {
        var plan = Plan(BackupPreset.Move);
        Assert.Equal(h.Roots.Home, plan.SourceHome);
        var p = Assert.Single(plan.Profiles);
        Assert.Equal("omair", p.Id);
        Assert.Equal("omair@example.com", p.Account!.Email);
        Assert.Equal(h.ExtraConfig("omair"), p.Roots.CodeConfig);
        Assert.Equal(30, p.RetentionDays);
        var project = Assert.Single(plan.Projects);
        Assert.Equal(projectDir, project.Cwd);
        Assert.Equal(Cpm.Core.Claude.ProjectFolderName.Encode(projectDir), project.Folder);
        Assert.Contains(plan.Sessions, s => s.Id == "local_r1" && s.CliSessionId == "c1" && s.Title == "Shop checkout");
    }

    [Fact]
    public void Desktop_parts_blocked_while_running()
    {
        StartClaude("omair");
        Assert.NotEmpty(Plan(BackupPreset.SessionsAndSettings).Blockers);
    }

    [Fact]
    public void Skip_desktop_parts_still_backs_up_transcripts()
    {
        StartClaude("omair");
        var plan = Planner().Plan(Req(BackupPreset.SessionsAndSettings, "omair") with { SkipDesktopParts = true });
        Assert.Empty(plan.Blockers);
        Assert.DoesNotContain(plan.Files, f => f.DesktopPart);
        Assert.Contains(plan.Files, f => f.Rel.EndsWith("c1.jsonl"));
    }

    [Fact]
    public void Full_copy_without_password_is_blocked()
    {
        var plan = Plan(BackupPreset.FullCopyThisPc);
        Assert.NotEmpty(plan.Blockers);
        Assert.Contains(plan.Files, f => f.Rel == "Local State");          // a full copy does take the sign-in
        Assert.DoesNotContain(plan.Files, f => f.Rel.StartsWith("Cache/"));
        Assert.DoesNotContain(plan.Files, f => f.Rel.StartsWith("claude-code/"));
        Assert.Empty(Planner().Plan(Req(BackupPreset.FullCopyThisPc, "omair") with { Password = "correct horse" }).Blockers);
    }
}
