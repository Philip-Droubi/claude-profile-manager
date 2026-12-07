// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Settings;
using Xunit;

namespace Cpm.Tests.Settings;

public class ProfileRegistryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cpm-reg-" + Guid.NewGuid().ToString("N"));
    private string File1 => Path.Combine(_dir, "profiles.json");

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Registry_round_trips_and_writes_atomically()
    {
        var reg = new ProfileRegistry(File1);
        var created = new DateTime(2026, 11, 21, 9, 0, 0, DateTimeKind.Utc);
        reg.Upsert(new RegisteredProfile("omair", "Omair", "#2563EB", "client", created, null, @"C:\a", @"C:\b"));
        reg.Upsert(new RegisteredProfile("philip", "Philip", null, null, created, null, null, null));
        reg.Upsert(new RegisteredProfile("OMAIR", "Omair Work", "#16A34A", null, created, created, @"C:\a", @"C:\b"));
        reg.Remove("philip");
        var again = new ProfileRegistry(File1).All();
        var only = Assert.Single(again);
        Assert.Equal("Omair Work", only.DisplayName);
        Assert.Equal(created, only.LastBackupUtc);
        using (JsonDocument.Parse(File.ReadAllText(File1))) { }
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp*"));
    }

    [Fact]
    public void Broken_registry_reads_as_empty()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File1, "{not json");
        Assert.Empty(new ProfileRegistry(File1).All());
    }
}
