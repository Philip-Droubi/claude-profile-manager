// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using Cpm.Core.Safety;

namespace Cpm.Core.Settings;

/// <summary>What the app remembers about a profile that Claude's folders do not hold.</summary>
public sealed record RegisteredProfile(string Id, string DisplayName, string? Color, string? Notes, DateTime CreatedUtc,
    DateTime? LastBackupUtc, string? DesktopData, string? CodeConfig);

/// <summary>profiles.json in the app's data folder. Written atomically; a broken file reads as empty.</summary>
public sealed class ProfileRegistry
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly object Lock = new();
    private readonly string _path;

    public ProfileRegistry(string jsonPath) => _path = jsonPath;

    public IReadOnlyList<RegisteredProfile> All()
    {
        lock (Lock) return Load();
    }

    public RegisteredProfile? Find(string id) =>
        All().FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public void Upsert(RegisteredProfile p)
    {
        lock (Lock)
        {
            var all = Load().Where(x => !x.Id.Equals(p.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            all.Add(p);
            Save(all);
        }
    }

    public void Remove(string id)
    {
        lock (Lock) Save(Load().Where(x => !x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    private List<RegisteredProfile> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new List<RegisteredProfile>();
            var file = JsonSerializer.Deserialize<RegistryFile>(File.ReadAllText(_path));
            return file?.Profiles ?? new List<RegisteredProfile>();
        }
        catch (JsonException) { return new List<RegisteredProfile>(); }
        catch (IOException) { return new List<RegisteredProfile>(); }
    }

    private void Save(List<RegisteredProfile> all) =>
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(new RegistryFile(1, all), Json), keepBak: false, validateJson: false);

    private sealed record RegistryFile(int Version, List<RegisteredProfile> Profiles);
}
