// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Platform;
using Cpm.Core.Platform.Mac;
using Xunit;

namespace Cpm.Tests.Platform;

/// <summary>The Mac process list: "ps -axo pid=,ppid=,lstart=,command=". The command joins the arguments with spaces,
/// so a path with a space ("Application Support") is not quoted.</summary>
public class PsParserTests
{
    private const string Lines =
        "  412     1 Sat Nov 29 14:10:22 2026     /Applications/Claude.app/Contents/MacOS/Claude --user-data-dir=/Users/alex/Library/Application Support/Claude-work\n" +
        "  413   412 Sat Nov 29 14:10:23 2026     /Applications/Claude.app/Contents/Frameworks/Claude Helper (Renderer).app/Contents/MacOS/Claude Helper (Renderer) --type=renderer --user-data-dir=/Users/alex/Library/Application Support/Claude-work\n" +
        "  520     1 Sat Nov 29 15:00:00 2026     /Users/alex/Library/Application Support/Claude/claude-code/2.1.326/claude --resume\n" +
        "  900     1 Fri Nov 28 09:00:00 2026     /usr/sbin/cfprefsd agent\n" +
        "garbage line\n";

    [Fact]
    public void Ps_line_with_spaces_in_path_parses()
    {
        var all = PsParser.Parse(Lines);
        Assert.Equal(4, all.Count);   // the line that is not a process is skipped

        var main = all[0];
        Assert.Equal(412, main.Pid);
        Assert.Equal(1, main.ParentPid);
        Assert.Equal("/Applications/Claude.app/Contents/MacOS/Claude", main.ExePath);
        Assert.Equal(new DateTime(2026, 11, 29, 14, 10, 22, DateTimeKind.Local).ToUniversalTime(), main.StartUtc);
        Assert.Equal("/Users/alex/Library/Application Support/Claude-work", CommandLine.UserDataDir(main.CommandLine));

        var helper = all[1];
        Assert.Equal(412, helper.ParentPid);
        Assert.Equal("/Applications/Claude.app/Contents/Frameworks/Claude Helper (Renderer).app/Contents/MacOS/Claude Helper (Renderer)", helper.ExePath);

        Assert.Equal("/Users/alex/Library/Application Support/Claude/claude-code/2.1.326/claude", all[2].ExePath);
        Assert.Equal("/usr/sbin/cfprefsd", all[3].ExePath);
    }

    [Fact]
    public void Only_claude_processes_are_kept()
    {
        var claude = PsParser.ClaudeOnly(PsParser.Parse(Lines));
        Assert.Equal(new[] { 412, 413, 520 }, claude.Select(p => p.Pid));
    }
}
