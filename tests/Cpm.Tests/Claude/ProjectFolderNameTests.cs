// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Xunit;

namespace Cpm.Tests.Claude;

public class ProjectFolderNameTests
{
    [Theory]
    [InlineData(@"E:\Work\Freelance\Marah", "E--Work-Freelance-Marah")]
    [InlineData(@"D:\Claude Profile Manager", "D--Claude-Profile-Manager")]
    [InlineData(@"C:\xampp4\htdocs\titan_724", "C--xampp4-htdocs-titan-724")]
    [InlineData(@"C:\React\little-robot\.claude\worktrees\nervous-meninsky-f4f7bd", "C--React-little-robot--claude-worktrees-nervous-meninsky-f4f7bd")]
    [InlineData("/Users/alex/code/app", "-Users-alex-code-app")]
    public void Encodes_like_claude(string cwd, string folder) => Assert.Equal(folder, ProjectFolderName.Encode(cwd));

    [Fact]
    public void Non_ascii_letters_become_dashes_until_E7_says_otherwise()
    {
        Assert.Equal("C--Users-----", ProjectFolderName.Encode(@"C:\Users\أحمد"));
        Assert.Equal("D--caf-", ProjectFolderName.Encode(@"D:\café"));
    }

    [Fact]
    public void Long_paths_are_flagged()
    {
        Assert.False(ProjectFolderName.IsTooLong(@"C:\" + new string('a', 196)));   // 199 characters once encoded
        Assert.True(ProjectFolderName.IsTooLong(@"C:\" + new string('a', 198)));
    }
}
