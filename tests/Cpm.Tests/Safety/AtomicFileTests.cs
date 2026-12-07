// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Safety;
using Xunit;

namespace Cpm.Tests.Safety;

public class AtomicFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cpm-atomic-" + Guid.NewGuid().ToString("N"));

    public AtomicFileTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Atomic_write_keeps_bak_and_leaves_no_partial_on_error()
    {
        var file = Path.Combine(_dir, "settings.json");
        File.WriteAllText(file, "{\"old\":true}");
        AtomicFile.WriteAllText(file, "{\"new\":true}", keepBak: true, validateJson: true);
        Assert.Equal("{\"new\":true}", File.ReadAllText(file));
        Assert.Equal("{\"old\":true}", File.ReadAllText(file + ".bak"));

        var blocked = Path.Combine(_dir, "is-a-folder.json");
        Directory.CreateDirectory(blocked);
        Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(blocked, "{}", keepBak: false, validateJson: true));
        Assert.True(Directory.Exists(blocked));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp*"));
    }

    [Fact]
    public void Atomic_write_rejects_invalid_json_and_keeps_original()
    {
        var file = Path.Combine(_dir, "config.json");
        File.WriteAllText(file, "{\"keep\":1}");
        Assert.ThrowsAny<JsonException>(() => AtomicFile.WriteAllText(file, "{broken", keepBak: true, validateJson: true));
        Assert.Equal("{\"keep\":1}", File.ReadAllText(file));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp*"));
    }
}
