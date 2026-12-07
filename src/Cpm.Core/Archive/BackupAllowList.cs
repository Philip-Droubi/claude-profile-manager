// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Archive;

/// <summary>
/// SPEC §8 as data. Patterns are relative paths with "/" separators: "dir/**" is a folder and everything under it, "*"
/// matches inside one name. The never lists apply to every preset except where a full copy allows them.
/// </summary>
public static class BackupAllowList
{
    /// <summary>What the normal presets take from a Claude Code folder.</summary>
    public static readonly string[] CodeConfig =
    {
        "projects/**", "settings.json", "CLAUDE.md", "history.jsonl",
        "skills/**", "agents/**", "commands/**", "output-styles/**", "hooks/**", "plugins/*.json",
    };

    /// <summary>Only when "undo history" is ticked.</summary>
    public const string FileHistory = "file-history/**";

    /// <summary>What the normal presets take from a desktop data folder.</summary>
    public static readonly string[] DesktopData =
    {
        "claude-code-sessions/**", "local-agent-mode-sessions/**", "side-session-notes/**",
        "git-worktrees.json", "claude_desktop_config.json", "Custom Dictionary.txt", "ccd-session-presets.json",
    };

    /// <summary>Never in a normal backup, by rule name (the name shown in excluded[]).</summary>
    public static readonly (string Rule, string[] Patterns)[] Never =
    {
        ("sign-in", new[]
        {
            "config.json", "Local State", "Network/**", ".credentials.json", "sessions/**", "plugin-mcp-auth/**", "ccd-session-secrets/**",
            "host-creds-*", "ssh-remote-server-state.json", "spaces-present/**", "connectors/*/plugin-mcp/**", "ccd-environment-config.json",
            "cowork-enabled-cli-ops.json", "reset-app-data",
        }),
        ("global state copies", new[] { ".claude.json", ".claude.json.backup*", ".claude.json.tmp.*", "backups/**" }),
        ("identity", new[] { "ant-did", "ant-device-registry.json", "ccd-ids.json", "remote-control-state.json", "buddy-tokens.json" }),
        ("browser storage", new[] { "Local Storage/**", "IndexedDB/**", "Session Storage/**", "Partitions/**", "SharedStorage*", "DIPS*", "WebStorage/**", "Extension State/**" }),
        ("locks", new[] { "lockfile", "LOCK", "*.lock", "SingletonLock", "**/LOCK", "**/*.lock" }),
        ("app temp", new[]
        {
            "shell-snapshots/**", "session-env/**", "telemetry/**", "cache/**", "statsig/**", "debug/**", "ide/**", "spares/**", "todos/**",
            "mcp-needs-auth-cache.json", ".last-cleanup", "git-shadow/**", "scratch/**", "plugin-list/**", "sentry/**",
            "plugins/plugin-directory-cache*",
        }),
        ("caches and logs", new[]
        {
            "Cache/**", "Code Cache/**", "GPUCache/**", "GrShaderCache/**", "ShaderCache/**", "Dawn*/**", "GPUPersistentCache/**",
            "Crashpad/**", "logs/**", "*.log",
        }),
        ("programs and VM", new[] { "claude-code/**", "claude-code-vm/**", "vm_bundles/**", "rpm/**" }),
        ("Cowork skills cache", new[]
        {
            "local-agent-mode-sessions/skills-plugin/**", "local-agent-mode-sessions/rpm/**", "local-agent-mode-sessions/cowork_plugins/**",
            // per account and per session too: local-agent-mode-sessions\<acct>\<org>\rpm\, a session's cowork_plugins\
            "local-agent-mode-sessions/**/skills-plugin/**", "local-agent-mode-sessions/**/rpm/**", "local-agent-mode-sessions/**/cowork_plugins/**",
        }),
    };

    /// <summary>Rules a "Full copy for this PC" still leaves out.</summary>
    public static readonly string[] FullCopySkips = { "locks", "app temp", "caches and logs", "programs and VM", "Cowork skills cache" };
}
