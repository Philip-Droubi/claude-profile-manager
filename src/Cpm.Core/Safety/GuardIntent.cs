// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Safety;

/// <summary>Why a path is about to be changed. Each intent has its own short list of allowed places (PLAN Task 3).</summary>
public enum GuardIntent { Clean, DeleteProfile, CreateProfile, Write, Restore, Install }

public sealed record GuardResult(bool Allowed, string? Reason)
{
    public static readonly GuardResult Ok = new(true, null);
    public static GuardResult No(string reason) => new(false, reason);
}

/// <summary>Thrown when an operation is asked to touch a path the guard refuses.</summary>
public sealed class GuardRefusedException : IOException
{
    public GuardRefusedException(string path, string reason) : base(Localization.L.F("Refused for safety: {0} ({1})", Localization.L.T(reason), path))
    {
        PathRefused = path;
        Reason = reason;
    }

    public string PathRefused { get; }
    public string Reason { get; }
}
