// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Safety;

namespace Cpm.Core.Archive;

/// <summary>
/// backup-checks.json: what the last check of each backup found (SPEC §7: the list shows whether a backup was checked).
/// A result counts only while the file keeps the size and time it had when checked, so a file changed since shows as
/// not checked again. The check made right after writing counts too. At most 1000 entries; a broken file is empty.
/// </summary>
public sealed class BackupChecks
{
    private const int Max = 1000;
    private readonly string _file;
    private readonly object _lock = new();

    public BackupChecks(string file) => _file = file;

    private sealed record Check(string Path, long Size, DateTime MtimeUtc, bool Ok, DateTime CheckedUtc);

    public void Record(string path, bool ok, DateTime nowUtc)
    {
        lock (_lock)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return;
                var full = Path.GetFullPath(path);
                // Checks of files that cannot be seen now stay: their drive may be unplugged or offline. The cap trims the oldest.
                var all = Load().Where(c => !Same(c.Path, full)).ToList();
                all.Add(new Check(full, fi.Length, fi.LastWriteTimeUtc, ok, nowUtc));
                if (all.Count > Max) all = all.OrderByDescending(c => c.CheckedUtc).Take(Max).ToList();
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                AtomicFile.WriteAllText(_file, JsonSerializer.Serialize(new { version = 1, checks = all }, Json), keepBak: false, validateJson: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* a convenience: the list just shows "not checked" */ }
        }
    }

    /// <summary>The entries with "checked" or "damaged" where a check of the file as it is now is on record.</summary>
    public IReadOnlyList<BackupEntry> Apply(IReadOnlyList<BackupEntry> entries)
    {
        List<Check> all;
        lock (_lock) all = Load();
        if (all.Count == 0) return entries;
        return entries.Select(e =>
        {
            if (e.Automatic || e.Status is not (BackupCatalog.Ok or BackupCatalog.Locked)) return e;
            var full = Path.GetFullPath(e.Path);
            var c = all.LastOrDefault(x => Same(x.Path, full));
            if (c == null) return e;
            try
            {
                var fi = new FileInfo(e.Path);
                if (!fi.Exists || fi.Length != c.Size || fi.LastWriteTimeUtc != c.MtimeUtc) return e;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return e; }
            return e with { Status = c.Ok ? BackupCatalog.Checked : BackupCatalog.Damaged };
        }).ToList();
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private List<Check> Load()
    {
        try
        {
            if (!File.Exists(_file)) return new List<Check>();
            using var doc = JsonDocument.Parse(File.ReadAllText(_file));
            if (!doc.RootElement.TryGetProperty("checks", out var arr) || arr.ValueKind != JsonValueKind.Array) return new List<Check>();
            var list = new List<Check>();
            foreach (var x in arr.EnumerateArray())
            {
                if (x.ValueKind != JsonValueKind.Object) continue;
                if (x.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String
                    && x.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var size)
                    && x.TryGetProperty("mtimeUtc", out var m) && m.ValueKind == JsonValueKind.String && m.TryGetDateTime(out var mtime)
                    && x.TryGetProperty("ok", out var ok) && ok.ValueKind is JsonValueKind.True or JsonValueKind.False
                    && x.TryGetProperty("checkedUtc", out var at) && at.ValueKind == JsonValueKind.String && at.TryGetDateTime(out var when))
                    list.Add(new Check(p.GetString()!, size, DateTime.SpecifyKind(mtime.ToUniversalTime(), DateTimeKind.Utc), ok.GetBoolean(), when));
            }
            return list;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            return new List<Check>();
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
