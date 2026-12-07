// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Claude;
using Xunit;

namespace Cpm.Tests.Claude;

public class SlugRulesTests
{
    [Theory]
    [InlineData("Client A", "client-a")]
    [InlineData("أحمد", "أحمد")]
    [InlineData("Work_2026", "work-2026")]
    [InlineData("  Two   Spaces  ", "two-spaces")]
    [InlineData("A-_-B", "a-b")]
    public void Slug(string name, string slug) => Assert.Equal(slug, SlugRules.ToSlug(name));

    [Fact]
    public void Data_and_3p_are_reserved()
    {
        Assert.True(SlugRules.IsReserved("data"));
        Assert.True(SlugRules.IsReserved("DATA"));
        Assert.True(SlugRules.IsReserved("3p"));
        Assert.True(SlugRules.IsReserved(""));
        Assert.False(SlugRules.IsReserved("omair"));
        Assert.NotNull(SlugRules.ValidateName("Data"));
        Assert.NotNull(SlugRules.ValidateName("3P"));
    }

    [Fact]
    public void Rejects_punctuation_names()
    {
        Assert.NotNull(SlugRules.ValidateName("Work!"));
        Assert.NotNull(SlugRules.ValidateName("a/b"));
        Assert.NotNull(SlugRules.ValidateName("-start"));
        Assert.NotNull(SlugRules.ValidateName(" lead"));
        Assert.NotNull(SlugRules.ValidateName(""));
        Assert.NotNull(SlugRules.ValidateName(new string('x', 41)));
        Assert.Null(SlugRules.ValidateName(new string('x', 40)));
        Assert.Null(SlugRules.ValidateName("Client A"));
        Assert.Null(SlugRules.ValidateName("أحمد"));
        Assert.Null(SlugRules.ValidateName("Work_2026-b"));
    }
}
