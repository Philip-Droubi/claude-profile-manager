// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Jobs;

/// <summary>Set by Stop/Cancel; long work checks it between steps.</summary>
public sealed class CancelFlag
{
    private volatile bool _set;

    public bool IsSet => _set;

    public void Set() => _set = true;

    public void ThrowIfSet()
    {
        if (_set) throw new OperationCanceledException();
    }
}
