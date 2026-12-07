// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Claude;

/// <summary>
/// Folder names that look like a profile but are not one. "Claude-Data" would read as a profile called "Data" and is
/// the main profile itself; "claude-cli-nodejs" is Claude Code's MCP log cache (research/1), not a deleted profile's logs;
/// ".cpm-" names are the app's own staging folders.
/// </summary>
public static class ReservedNames
{
    public static bool IsReservedDesktopFolder(string name) =>
        name.Equals("Claude", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Claude-Data", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Claude-3p", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("claude-cli-nodejs", StringComparison.OrdinalIgnoreCase) ||
        name.Contains(".cpm-", StringComparison.OrdinalIgnoreCase);
}
