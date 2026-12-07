// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Cpm.Core.Install;

/// <summary>The current user's registry (HKCU), as the installer needs it; tests keep it in memory.</summary>
public interface IRegistry
{
    /// <summary>The key's values, or null when it does not exist. The key is relative to HKCU.</summary>
    IReadOnlyDictionary<string, object>? ReadKey(string key);

    /// <summary>Creates the key if needed and sets these values (string or int).</summary>
    void WriteKey(string key, IReadOnlyDictionary<string, object> values);

    void DeleteKey(string key);
}

/// <summary>A registry kept in a JSON file: --sandbox runs never write the real HKCU.</summary>
public sealed class FileRegistry(string path) : IRegistry
{
    private Dictionary<string, Dictionary<string, System.Text.Json.JsonElement>> Load() =>
        File.Exists(path)
            ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, System.Text.Json.JsonElement>>>(File.ReadAllText(path)) ?? new()
            : new();

    public IReadOnlyDictionary<string, object>? ReadKey(string key) =>
        Load().TryGetValue(key, out var v)
            ? v.ToDictionary(kv => kv.Key, kv => kv.Value.ValueKind == System.Text.Json.JsonValueKind.Number ? (object)kv.Value.GetInt32() : kv.Value.GetString() ?? "")
            : null;

    public void WriteKey(string key, IReadOnlyDictionary<string, object> values)
    {
        var all = Load();
        all[key] = values.ToDictionary(kv => kv.Key, kv => System.Text.Json.JsonSerializer.SerializeToElement(kv.Value));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(all));
    }

    public void DeleteKey(string key)
    {
        var all = Load();
        if (all.Remove(key)) File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(all));
    }
}

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistry : IRegistry
{
    public IReadOnlyDictionary<string, object>? ReadKey(string key)
    {
        using var k = Registry.CurrentUser.OpenSubKey(key);
        if (k == null) return null;
        var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in k.GetValueNames())
            if (k.GetValue(name) is { } v) d[name] = v;
        return d;
    }

    public void WriteKey(string key, IReadOnlyDictionary<string, object> values)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key, writable: true);
        foreach (var (name, value) in values)
            k.SetValue(name, value, value is int ? RegistryValueKind.DWord : RegistryValueKind.String);
    }

    public void DeleteKey(string key) => Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
}
