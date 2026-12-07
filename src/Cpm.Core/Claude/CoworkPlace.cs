// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;

namespace Cpm.Core.Claude;

/// <summary>Where this PC keeps the Cowork files: shared by every profile, read from their own settings.</summary>
public static class CoworkPlace
{
    /// <summary>coworkUserFilesPath from the first of these profiles' claude_desktop_config.json that sets it, else
    /// %USERPROFILE%\Claude.</summary>
    public static string Folder(IEnumerable<Profile> profiles, string home)
    {
        foreach (var p in profiles)
        {
            if (p.Paths.DesktopData == null) continue;
            var cfg = Path.Combine(p.Paths.DesktopData, "claude_desktop_config.json");
            try
            {
                if (!File.Exists(cfg)) continue;
                var r = new Utf8JsonReader(File.ReadAllBytes(cfg), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (!r.Read() || r.TokenType != JsonTokenType.StartObject) continue;
                while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
                {
                    var isPath = r.ValueTextEquals("coworkUserFilesPath");
                    r.Read();
                    if (isPath && r.TokenType == JsonTokenType.String && r.GetString() is { Length: > 0 } path) return path;
                    r.Skip();
                }
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return Path.Combine(home, "Claude");
    }
}
