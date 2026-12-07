// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using System.Text.Json.Serialization;
using Cpm.Core.Safety;

namespace Cpm.Core.Restore;

/// <summary>One file or folder move of a restore, written down before it happens.</summary>
public sealed class JournalMove
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    /// <summary>"in" (staging → live), "before" (an existing file set aside), "autobackup" (a replaced profile's folder).</summary>
    public string Kind { get; set; } = "";

    public bool Done { get; set; }

    /// <summary>Size and time of a restored file when the restore finished, so undo can list what changed since.</summary>
    public long? Size { get; set; }

    public DateTime? MtimeUtc { get; set; }
}

/// <summary>One entry a merge added: a key of an object (Key set) or an item of an array (Key null), with its value as
/// JSON, so undo after the restore takes out only what is still exactly as the restore left it.</summary>
public sealed class JournalAdded
{
    public string Prop { get; set; } = "";
    public string? Key { get; set; }
    public string Value { get; set; } = "null";
}

/// <summary>A file changed in place (an index file merged, the retention setting raised). Before is where the copy of
/// the old file goes (null when the file did not exist, so undo deletes it).</summary>
public sealed class JournalEdit
{
    public string Path { get; set; } = "";
    public string? Before { get; set; }

    /// <summary>The staged file merged in (null for the retention edit).</summary>
    public string? From { get; set; }

    /// <summary>projects, idx, tasks, backlog, worktrees or retention.</summary>
    public string Merge { get; set; } = "";

    public bool Done { get; set; }

    /// <summary>The file did not exist when this restore first wrote it, so undoing the restore removes it.</summary>
    public bool Created { get; set; }

    /// <summary>The size of the copy at Before, checked before it is put back.</summary>
    public long? BeforeSize { get; set; }

    public List<JournalAdded> Added { get; set; } = new();
}

/// <summary>The record of one restore into one profile (SPEC R7). Written before every step that changes something,
/// so an interrupted restore can be finished or undone at the next start.</summary>
public sealed class RestoreJournalData
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string? DisplayName { get; set; }
    public RestoreTarget Target { get; set; }

    /// <summary>The last step that completed (SPEC: 1 verify … 9 done).</summary>
    public int Step { get; set; }

    public string StagingDir { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    public List<JournalMove> Moves { get; set; } = new();
    public List<JournalEdit> Edits { get; set; } = new();

    /// <summary>Folders the commit creates, so undo can remove them again when they are empty.</summary>
    public List<string> CreatedDirs { get; set; } = new();

    /// <summary>What the last steps need: target folders, retention choice, colour and notes for the registry.</summary>
    public Dictionary<string, string> Data { get; set; } = new();
}

public static class RestoreJournal
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string PathFor(string journalDir, string id) => Path.Combine(journalDir, id + ".json");

    /// <summary>The append-only log of finished moves and edits ("m 12", "e 3"): one short line per item, so a commit
    /// of thousands of files never rewrites the journal.</summary>
    public static string ProgressPathFor(string journalDir, string id) => Path.Combine(journalDir, id + ".progress");

    /// <summary>The folder holding this restore's before\ copies and edit copies.</summary>
    public static string FolderFor(string journalDir, string id) => Path.Combine(journalDir, id);

    public static void Save(string journalDir, RestoreJournalData j)
    {
        Directory.CreateDirectory(journalDir);
        AtomicFile.WriteAllText(PathFor(journalDir, j.Id), JsonSerializer.Serialize(j, Json), keepBak: false, validateJson: true);
    }

    public static RestoreJournalData? Load(string path)
    {
        try { return JsonSerializer.Deserialize<RestoreJournalData>(File.ReadAllText(path), Json); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    public static IReadOnlyList<RestoreJournalData> LoadAll(string journalDir)
    {
        if (!Directory.Exists(journalDir)) return Array.Empty<RestoreJournalData>();
        return Directory.GetFiles(journalDir, "*.json").Select(Load).Where(j => j != null).Select(j => j!).OrderBy(j => j.CreatedUtc).ToList();
    }

    /// <summary>True while a restore into the profile, or the undo of one, has not finished: Claude must not start on
    /// half-moved files.</summary>
    public static bool IsBusy(string journalDir, string profileId) =>
        LoadAll(journalDir).Any(j => (j.FinishedUtc == null || IsUndoing(j)) && string.Equals(j.ProfileId, profileId, StringComparison.OrdinalIgnoreCase));

    /// <summary>An undo of this restore started and has not finished.</summary>
    public static bool IsUndoing(RestoreJournalData j) => j.Data.TryGetValue("undoing", out var u) && u == "1";
}
