// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;

namespace Cpm.Core.Claude;

public enum AccountSource { CodeConfig, DesktopConfig, None }

/// <summary>Which account a profile is signed in to. Never holds a token: only names and ids.</summary>
public sealed record AccountInfo(string? Email, string? DisplayName, string? OrgName, string? AccountId, string? OrgId,
    AccountSource Source)
{
    public static readonly AccountInfo None = new(null, null, null, null, null, AccountSource.None);
}

/// <summary>
/// Reads the signed-in account without touching any token (SPEC D8, R8): the file is streamed with Utf8JsonReader,
/// only the oauthAccount name and id fields are read, and every other value is skipped unread.
/// </summary>
public static class AccountReader
{
    private static readonly JsonReaderOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static AccountInfo Read(Profile p)
    {
        if (p.Paths.CodeGlobalState != null)
        {
            var fromCode = FromGlobalState(p.Paths.CodeGlobalState);
            if (fromCode != null) return fromCode;
        }
        if (p.Paths.DesktopData != null)
        {
            var id = TopLevelString(Path.Combine(p.Paths.DesktopData, "config.json"), "lastKnownAccountUuid");
            if (!string.IsNullOrEmpty(id)) return new AccountInfo(null, null, null, id, null, AccountSource.DesktopConfig);
        }
        return AccountInfo.None;
    }

    /// <summary>The Claude Code account (oauthAccount in its .claude.json), or null.</summary>
    public static AccountInfo? CodeAccount(Profile p) => p.Paths.CodeGlobalState != null ? FromGlobalState(p.Paths.CodeGlobalState) : null;

    /// <summary>The desktop app's account id (lastKnownAccountUuid in config.json), or null.</summary>
    public static string? DesktopAccountId(Profile p) =>
        p.Paths.DesktopData != null ? TopLevelString(Path.Combine(p.Paths.DesktopData, "config.json"), "lastKnownAccountUuid") : null;

    /// <summary>True when Claude and Claude Code in the same profile are signed in to different accounts.</summary>
    public static bool Mismatch(Profile p)
    {
        var code = CodeAccount(p)?.AccountId;
        var desktop = DesktopAccountId(p);
        return !string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(desktop) && !string.Equals(code, desktop, StringComparison.OrdinalIgnoreCase);
    }

    private static AccountInfo? FromGlobalState(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var reader = new Utf8JsonReader(File.ReadAllBytes(path), Options);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isAccount = reader.ValueTextEquals("oauthAccount");
                reader.Read();
                if (!isAccount || reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                string? email = null, name = null, org = null, accountId = null, orgId = null;
                while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
                {
                    var field = reader.GetString();
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.String) { reader.Skip(); continue; }
                    switch (field)
                    {
                        case "emailAddress": email = reader.GetString(); break;
                        case "displayName": name = reader.GetString(); break;
                        case "organizationName": org = reader.GetString(); break;
                        case "accountUuid": accountId = reader.GetString(); break;
                        case "organizationUuid": orgId = reader.GetString(); break;
                        default: reader.Skip(); break;   // never read other values
                    }
                }
                return email == null && accountId == null ? null : new AccountInfo(email, name, org, accountId, orgId, AccountSource.CodeConfig);
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>One top-level string value; every other value (including oauth:* token caches) is skipped unread.</summary>
    private static string? TopLevelString(string path, string key)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var reader = new Utf8JsonReader(File.ReadAllBytes(path), Options);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var match = reader.ValueTextEquals(key);
                reader.Read();
                if (match && reader.TokenType == JsonTokenType.String) return reader.GetString();
                reader.Skip();
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}
