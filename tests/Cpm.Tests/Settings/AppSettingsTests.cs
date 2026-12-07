// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Settings;
using Xunit;

namespace Cpm.Tests.Settings;

public class AppSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cpm-settings-" + Guid.NewGuid().ToString("N"));
    private string Ini => Path.Combine(_dir, "settings.ini");

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Read_missing_key_returns_null() => Assert.Null(new AppSettings(Ini).Read("lang"));

    [Fact]
    public void Write_keeps_other_keys()
    {
        var s = new AppSettings(Ini);
        s.Write("lang", "ar");
        s.Write("theme", "dark");
        s.Write("lang", "en");
        var again = new AppSettings(Ini);
        Assert.Equal("en", again.Read("lang"));
        Assert.Equal("dark", again.Read("theme"));
    }

    [Fact]
    public void Corrupt_ini_is_ignored_not_thrown()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Ini, new byte[] { 0, 255, 13, 10, 61, 61, 0 });
        var s = new AppSettings(Ini);
        Assert.Null(s.Read("lang"));
        s.Write("lang", "ar");
        Assert.Equal("ar", new AppSettings(Ini).Read("lang"));
    }
}
