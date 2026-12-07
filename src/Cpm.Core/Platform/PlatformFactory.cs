// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Paths;
using Cpm.Core.Platform.Mac;
using Cpm.Core.Platform.Windows;

namespace Cpm.Core.Platform;

public static class PlatformFactory
{
    /// <summary>The platform for this computer: Windows, or the Mac (preview in 1.0).</summary>
    public static IPlatform Create(UserRoots roots)
    {
        if (OperatingSystem.IsWindows()) return new WindowsPlatform(roots);
        if (OperatingSystem.IsMacOS()) return new MacPlatform(roots);
        throw new PlatformNotSupportedException("This system is not supported yet.");
    }
}
