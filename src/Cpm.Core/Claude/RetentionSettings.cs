// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;

namespace Cpm.Core.Claude;

/// <summary>How long Claude keeps sessions: CLI sessions for CleanupPeriodDays after their last activity; Desktop and
/// Cowork sessions only when DesktopSessionCleanupPeriodDays is above 0.</summary>
public sealed record Retention(int CleanupPeriodDays, int DesktopSessionCleanupPeriodDays)
{
    public static readonly Retention Default = new(30, 0);
}

public static class RetentionSettings
{
    /// <summary>Reads the two values from &lt;config&gt;\settings.json; a missing file, a bad value or bad JSON gives the default.</summary>
    public static Retention Read(string codeConfig)
    {
        var path = Path.Combine(codeConfig, "settings.json");
        int cli = Retention.Default.CleanupPeriodDays, desktop = Retention.Default.DesktopSessionCleanupPeriodDays;
        try
        {
            if (!File.Exists(path)) return Retention.Default;
            var reader = new Utf8JsonReader(File.ReadAllBytes(path), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return Retention.Default;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isCli = reader.ValueTextEquals("cleanupPeriodDays");
                var isDesktop = reader.ValueTextEquals("desktopSessionCleanupPeriodDays");
                reader.Read();
                if ((isCli || isDesktop) && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n) && n >= 0)
                {
                    if (isCli && n > 0) cli = n;
                    if (isDesktop) desktop = n;
                }
                else reader.Skip();
            }
        }
        catch (JsonException) { return Retention.Default; }
        catch (IOException) { return Retention.Default; }
        catch (UnauthorizedAccessException) { return Retention.Default; }
        return new Retention(cli, desktop);
    }
}
