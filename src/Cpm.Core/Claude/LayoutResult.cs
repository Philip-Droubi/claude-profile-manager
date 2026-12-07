// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Claude;

/// <summary>Where Claude keeps its main profile on this computer.</summary>
public enum LayoutKind
{
    /// <summary>%LOCALAPPDATA%\Claude-Data\&lt;package family&gt; (current non-Store MSIX builds).</summary>
    ClaudeData,
    /// <summary>%APPDATA%\Claude (Store build, older builds, Mac).</summary>
    AppDataRoaming,
    /// <summary>Inside Claude's package folder (LocalCache\Roaming\Claude).</summary>
    Virtualized,
    /// <summary>%LOCALAPPDATA%\Claude-3p: a third-party deployment; read-only here.</summary>
    ThirdParty,
    /// <summary>Claude is installed but has not created its main folder yet (a new PC).</summary>
    InstalledNotStarted,
    NotInstalled,
    /// <summary>A layout this app does not know: safe mode.</summary>
    Unknown,
}

public sealed record LayoutResult(LayoutKind Kind, string? MainDesktopData, bool SafeMode, string? Reason);
