// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Xunit;

namespace Cpm.Tests.Paths;

public class FmtTests
{
    [Fact]
    public void Size_formats_like_disk_cleanup_helper()
    {
        Assert.Equal("12.50 GB", Fmt.Size(13_421_772_800));
        Assert.Equal("< 1 MB", Fmt.Size(5000));
        Assert.Equal("340 MB", Fmt.Size(340L * 1024 * 1024));
        Assert.Equal("0", Fmt.Size(0));
        Assert.Equal("-", Fmt.Size(-1));
    }
}
