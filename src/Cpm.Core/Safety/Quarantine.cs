// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text.Json;
using Cpm.Core.Jobs;
using Cpm.Core.Paths;

namespace Cpm.Core.Safety;

public sealed record QuarantineEntry(string Id, string OriginalPath, string StoredPath, string Label, DateTime MovedUtc, long Bytes, string? GroupId = null);

/// <summary>Thrown when an item is on another drive than the quarantine, so it cannot be moved instantly.</summary>
public sealed class QuarantineVolumeException : IOException
{
    public QuarantineVolumeException(string path) : base(Localization.L.F("This item is on another drive than the app's data folder: {0}", path)) { }
}

/// <summary>
/// SPEC D9: deleted profiles and sessions are moved here for 7 days, so Undo really works, even for big folders the
/// Recycle Bin would delete for good. The folder is the app's own (never next to the item: a folder inside
/// Claude's projects would look like a project to Claude). Moves are instant renames on the same drive.
/// </summary>
public sealed class Quarantine
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly object Lock = new();
    private readonly AppPaths _app;
    private readonly PathGuard _g;
    private readonly Func<string, string> _volumeOf;
    private readonly Func<DateTime> _clock;

    public Quarantine(AppPaths app, PathGuard g, Func<string, string>? volumeOf = null, Func<DateTime>? clock = null)
    {
        _app = app;
        _g = g;
        _volumeOf = volumeOf ?? (p => Path.GetPathRoot(Path.GetFullPath(p)) ?? "");
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>True when the path is on the quarantine folder's drive, so Move can take it.</summary>
    public bool CanTake(string path) =>
        string.Equals(_volumeOf(Path.GetFullPath(path)), _volumeOf(_app.QuarantineDir), StringComparison.OrdinalIgnoreCase);

    public QuarantineEntry Move(string path, string label, GuardIntent intent, bool allowBackupFileCopy = false, string? groupId = null)
    {
        var check = _g.Check(path, intent);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");
        var full = Path.GetFullPath(path);
        if (!File.Exists(full) && !Directory.Exists(full)) throw new FileNotFoundException("Nothing to move", full);
        var copyBackup = !CanTake(full);
        if (copyBackup && !(allowBackupFileCopy && File.Exists(full) && Path.GetExtension(full).Equals(".cpm", StringComparison.OrdinalIgnoreCase)))
            throw new QuarantineVolumeException(full);

        var bytes = SafeFs.SizeOf(full, new CancelFlag());
        var now = _clock();
        var id = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        var holder = Path.Combine(_app.QuarantineDir, id);
        Directory.CreateDirectory(holder);
        var stored = Path.Combine(holder, Path.GetFileName(full));
        // On another drive, keep the original until the complete backup is durable and registered for undo.
        if (copyBackup)
        {
            var copied = new QuarantineEntry(id, full, stored, label, now, new FileInfo(full).Length);
            var registered = false;
            try
            {
                using var input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                using (var output = new FileStream(stored, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                lock (Lock)
                {
                    Save(Load().Append(copied).ToList());
                    registered = true;
                    File.Delete(full);
                }
                return copied;
            }
            catch
            {
                // The original still exists on copy, index or removal failure.
                if (File.Exists(full))
                {
                    if (registered) lock (Lock) Save(Load().Where(e => e.Id != id).ToList());
                    File.Delete(stored);
                    Directory.Delete(holder);
                }
                throw;
            }
        }
        if (Directory.Exists(full)) Directory.Move(full, stored); else File.Move(full, stored);

        var entry = new QuarantineEntry(id, full, stored, label, now, bytes, groupId);
        try
        {
            lock (Lock) Save(Load().Append(entry).ToList());
        }
        catch
        {
            if (Directory.Exists(stored)) Directory.Move(stored, full); else File.Move(stored, full);
            Directory.Delete(holder);
            throw;
        }
        return entry;
    }

    public void Undo(QuarantineEntry e)
    {
        lock (Lock)
        {
            var entries = e.GroupId == null ? new[] { e } : Load().Where(x => x.GroupId == e.GroupId).Reverse().ToArray();
            foreach (var item in entries)
            {
                if (File.Exists(item.OriginalPath) || Directory.Exists(item.OriginalPath))
                    throw new IOException(Localization.L.F("Something is already at the original place: {0}", item.OriginalPath));
                if (!File.Exists(item.StoredPath) && !Directory.Exists(item.StoredPath)) throw new FileNotFoundException(null, item.StoredPath);
            }
            foreach (var item in entries) UndoOne(item);
        }
    }

    private void UndoOne(QuarantineEntry e)
    {
        if (File.Exists(e.OriginalPath) || Directory.Exists(e.OriginalPath))
            throw new IOException(Localization.L.F("Something is already at the original place: {0}", e.OriginalPath));
        Directory.CreateDirectory(Path.GetDirectoryName(e.OriginalPath)!);
        if (Directory.Exists(e.StoredPath)) Directory.Move(e.StoredPath, e.OriginalPath); else File.Move(e.StoredPath, e.OriginalPath);
        var holder = Path.GetDirectoryName(e.StoredPath)!;
        if (Directory.Exists(holder) && !Directory.EnumerateFileSystemEntries(holder).Any()) Directory.Delete(holder);
        lock (Lock) Save(Load().Where(x => x.Id != e.Id).ToList());
    }

    /// <summary>Deletes entries older than <paramref name="age"/> for good. Returns how many were removed.</summary>
    public int PurgeOlderThan(TimeSpan age)
    {
        var cutoff = _clock() - age;
        return Purge(e => e.MovedUtc < cutoff);
    }

    /// <summary>Deletes every entry for good now ("Deleted items kept for undo"). Returns how many were removed.</summary>
    public int PurgeAll() => Purge(_ => true);

    private int Purge(Func<QuarantineEntry, bool> which)
    {
        int removed = 0;
        lock (Lock)
        {
            var keep = new List<QuarantineEntry>();
            foreach (var e in Load())
            {
                if (!which(e)) { keep.Add(e); continue; }
                var holder = Path.GetDirectoryName(e.StoredPath)!;
                SafeFs.RemoveTree(holder, _g, GuardIntent.Clean, everything: true);
                if (!Directory.Exists(holder)) removed++;
                else keep.Add(e);   // something is still there (in use?): try again next time
            }
            Save(keep);
        }
        return removed;
    }

    public IReadOnlyList<QuarantineEntry> List()
    {
        lock (Lock) return Load();
    }

    private IReadOnlyList<QuarantineEntry> Load()
    {
        try
        {
            if (!File.Exists(_app.QuarantineIndex)) return Array.Empty<QuarantineEntry>();
            return JsonSerializer.Deserialize<List<QuarantineEntry>>(File.ReadAllText(_app.QuarantineIndex)) ?? new List<QuarantineEntry>();
        }
        catch (JsonException) { return Array.Empty<QuarantineEntry>(); }
        catch (IOException) { return Array.Empty<QuarantineEntry>(); }
    }

    private void Save(IReadOnlyList<QuarantineEntry> all) =>
        AtomicFile.WriteAllText(_app.QuarantineIndex, JsonSerializer.Serialize(all, Json), keepBak: false, validateJson: false);
}
