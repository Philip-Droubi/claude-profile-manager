// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Platform;
using Xunit;

namespace Cpm.Tests.Platform;

public class CommandLineTests
{
    [Fact]
    public void Parses_quoted_user_data_dir() => Assert.Equal(@"C:\Users\Test User\AppData\Roaming\Claude-omair",
        CommandLine.UserDataDir(@"""C:\Program Files\WindowsApps\Claude_6\app\Claude.exe"" --type=renderer ""--user-data-dir=C:\Users\Test User\AppData\Roaming\Claude-omair"" --lang=en"));

    [Fact]
    public void Parses_unquoted_user_data_dir_with_space() => Assert.Equal(@"C:\Users\Test User\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc",
        CommandLine.UserDataDir(@"crashpad_handler.exe --user-data-dir=C:\Users\Test User\AppData\Local\Claude-Data\claude_pzs8sxrjxfjjc --monitor-self"));

    [Fact]
    public void Parses_separated_form() => Assert.Equal(@"D:\x y", CommandLine.UserDataDir(@"Claude.exe --user-data-dir ""D:\x y"""));

    [Fact]
    public void Parses_equals_then_quoted_value() => Assert.Equal(@"D:\x y", CommandLine.UserDataDir(@"Claude.exe --user-data-dir=""D:\x y"" --a"));

    [Fact]
    public void No_flag_gives_null() => Assert.Null(CommandLine.UserDataDir(@"""C:\x\claude.exe"" --resume abc"));

    [Fact]
    public void Split_follows_windows_argv_rules()
    {
        Assert.Equal(new[] { @"C:\Program Files\a.exe", "--x", "a b", @"c""d" },
            CommandLine.Split(@"""C:\Program Files\a.exe"" --x ""a b"" ""c\""d"""));
    }
}
