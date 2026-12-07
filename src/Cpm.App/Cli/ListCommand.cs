// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Cpm.Core.Claude;

namespace Cpm.App.Cli;

/// <summary>"--list" (one "id, tab, name" line per profile) and "--list --json". No e-mails unless asked for.</summary>
public static class ListCommand
{
    public static string Json(DiscoveryResult d, bool withAccount)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartArray();
            foreach (var p in d.Profiles)
            {
                w.WriteStartObject();
                w.WriteString("id", p.Id);
                w.WriteString("name", p.DisplayName);
                w.WriteString("kind", p.Kind switch { ProfileKind.Main => "main", ProfileKind.CodeOnly => "code-only", _ => "extra" });
                w.WriteString("desktopData", p.Paths.DesktopData);
                w.WriteString("codeConfig", p.Paths.CodeConfig);
                w.WriteString("color", p.Registered?.Color ?? ProfileColors.Default(p.Id));
                if (p.Registered?.LastBackupUtc is { } backup) w.WriteString("lastBackupUtc", backup);
                else w.WriteNull("lastBackupUtc");
                if (withAccount)
                {
                    var a = AccountReader.Read(p);
                    w.WriteString("email", a.Email);
                    w.WriteString("org", a.OrgName);
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string Text(DiscoveryResult d) =>
        string.Concat(d.Profiles.Select(p => p.Id + "\t" + p.DisplayName + "\n"));
}
