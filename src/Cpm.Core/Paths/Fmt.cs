// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;

namespace Cpm.Core.Paths;

/// <summary>Sizes as Disk Cleanup Helper shows them. Always Western digits and English units, in every language.</summary>
public static class Fmt
{
    private const double Mb = 1024d * 1024;
    private const double Gb = Mb * 1024;
    private const double Tb = Gb * 1024;

    public static string Size(long bytes)
    {
        var c = CultureInfo.InvariantCulture;
        if (bytes < 0) return "-";
        if (bytes == 0) return "0";
        if (bytes < Mb) return "< 1 MB";
        if (bytes < Gb) return (bytes / Mb).ToString("N0", c) + " MB";
        if (bytes < Tb) return (bytes / Gb).ToString("N2", c) + " GB";
        return (bytes / Tb).ToString("N2", c) + " TB";
    }
}
