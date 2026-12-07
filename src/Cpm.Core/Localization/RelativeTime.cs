// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;

namespace Cpm.Core.Localization;

/// <summary>"just now", "5 minutes ago", "yesterday", "3 days ago", then a date such as "3 Oct 2026".</summary>
public static class RelativeTime
{
    private static readonly string[] Months = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

    public static string Ago(DateTime whenUtc, DateTime nowUtc)
    {
        var d = nowUtc - whenUtc;
        if (d.TotalMinutes < 1) return L.T("just now");
        if (d.TotalHours < 1) return L.P((long)d.TotalMinutes, "{0} minute ago", "{0} minutes ago");
        if (d.TotalDays < 1) return L.P((long)d.TotalHours, "{0} hour ago", "{0} hours ago");
        if (d.TotalDays < 2) return L.T("yesterday");
        if (d.TotalDays < 14) return L.P((long)d.TotalDays, "{0} day ago", "{0} days ago");
        return Date(whenUtc);
    }

    /// <summary>A date in local time, "3 Oct 2026", with the month name translated and Western digits.</summary>
    public static string Date(DateTime whenUtc)
    {
        var local = whenUtc.Kind == DateTimeKind.Local ? whenUtc : whenUtc.ToLocalTime();
        return local.Day.ToString(CultureInfo.InvariantCulture) + " " + L.T(Months[local.Month - 1]) + " " +
               local.Year.ToString(CultureInfo.InvariantCulture);
    }
}
