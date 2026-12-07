// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;

namespace Cpm.Core.Settings;

/// <summary>
/// settings.ini: "key=value" lines. Settings are a convenience: a missing or broken file is treated as empty and a
/// failed write is ignored, so they can never stop the app.
/// </summary>
public sealed class AppSettings
{
    private readonly string _path;
    private readonly object _lock = new();

    public AppSettings(string iniPath) => _path = iniPath;

    public string? Read(string key)
    {
        lock (_lock) return Load().TryGetValue(key, out var v) ? v : null;
    }

    public void Write(string key, string value)
    {
        lock (_lock)
        {
            try
            {
                var all = Load();
                all[key] = value.Replace("\r", "").Replace("\n", " ");
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, string.Join("\n", all.Select(kv => kv.Key + "=" + kv.Value)) + "\n", new UTF8Encoding(false));
                File.Move(tmp, _path, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private Dictionary<string, string> Load()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(_path)) return d;
            foreach (var raw in File.ReadAllLines(_path))
            {
                var line = raw.Trim();
                var i = line.IndexOf('=');
                if (i <= 0) continue;
                var key = line[..i].Trim();
                if (key.Length == 0 || key.Any(ch => char.IsControl(ch))) continue;
                d[key] = line[(i + 1)..].Trim();
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return d;
    }
}
