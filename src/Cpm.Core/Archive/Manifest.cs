// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cpm.Core.Archive;

/// <summary>manifest.json of a .cpm backup (SPEC §10). Unknown fields are ignored when reading.</summary>
public sealed record Manifest
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Format { get; init; } = "cpm";
    public string FormatVersion { get; init; } = "1.0";
    public string BackupId { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
    public ManifestApp App { get; init; } = new("");
    public ManifestSource? Source { get; init; }
    public string Preset { get; init; } = "";
    public bool SessionSelection { get; init; }
    public string Consistency { get; init; } = "";
    public bool IncludesSignIn { get; init; }
    public List<ManifestProfile> Profiles { get; init; } = new();
    public List<ManifestProject> Projects { get; init; } = new();
    public List<ManifestSession> Sessions { get; init; } = new();
    public List<ManifestFile> Files { get; init; } = new();
    public List<Exclusion> Excluded { get; init; } = new();
    public List<ManifestSkipped> Skipped { get; init; } = new();
    public List<string> Warnings { get; init; } = new();

    /// <summary>The major number of FormatVersion ("1.0" → 1), or -1 when it cannot be read.</summary>
    [JsonIgnore]
    public int Major => int.TryParse(FormatVersion.Split('.')[0], out var m) ? m : -1;
}

public sealed record ManifestApp(string Version);

public sealed record ManifestSource(string Os, string OsVersion, string Machine, string Home, string PathStyle,
    ManifestClaudeDesktop? ClaudeDesktop, ManifestClaudeCode? ClaudeCode);

public sealed record ManifestClaudeDesktop(string Kind, string? Version, string? PackageFamily);

public sealed record ManifestClaudeCode(string? Version);

public sealed record ManifestAccount(string? Email, string? Org, string? AccountId, string? OrgId);

public sealed record ManifestRoots(string? DesktopData, string? CodeConfig, string? CodeGlobalState, string? CoworkFiles);

public sealed record ManifestProfile(string Id, string DisplayName, bool IsMain, string? Color, string? Notes, ManifestAccount? Account,
    ManifestRoots Roots, int RetentionDays);

public sealed record ManifestProject(string Profile, string Cwd, string Folder, int Sessions, long Bytes);

public sealed record ManifestSession(string Profile, string Kind, string Id, string? CliSessionId, string? Cwd, string? Title, DateTime? LastActivityUtc);

/// <param name="Path">The entry name in the zip.</param>
/// <param name="Root">desktopData, codeConfig, codeGlobalState or coworkFiles.</param>
public sealed record ManifestFile(string Path, string Root, string Rel, long Size, DateTime MtimeUtc, string Sha256, bool Live);

public sealed record ManifestSkipped(string Rel, string Reason);

public sealed class UnsupportedFormatException : Exception
{
    public UnsupportedFormatException(string message) : base(message) { }
}

public sealed class WrongPasswordException : Exception
{
    public WrongPasswordException(string message) : base(message) { }
}

public sealed class DamagedArchiveException : Exception
{
    public DamagedArchiveException(string message, Exception? inner = null) : base(message, inner) { }

    public DamagedArchiveException(string message, int chunk) : base(message) => Chunk = chunk;

    /// <summary>The damaged part (1-based) of a password-protected backup, when known.</summary>
    public int? Chunk { get; }
}
