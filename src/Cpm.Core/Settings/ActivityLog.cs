// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Cpm.Core.Paths;

namespace Cpm.Core.Settings;

/// <summary>
/// The human-readable history of what the app did. Personal details never reach it: the home folder becomes
/// %USERPROFILE%, other user folders and e-mail addresses are masked. Callers never pass file contents or titles.
/// </summary>
public sealed partial class ActivityLog
{
    private const long MaxBytes = 10L * 1024 * 1024;
    private readonly string _path;
    private readonly UserRoots _roots;
    private static readonly object Lock = new();

    public ActivityLog(string path, UserRoots roots)
    {
        _path = path;
        _roots = roots;
    }

    public void Add(string action, string detail)
    {
        var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + Mask(action) + "  " + Mask(detail);
        lock (Lock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes) File.Move(_path, _path + ".old", true);
                File.AppendAllText(_path, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public string Mask(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var home = _roots.Home.TrimEnd('\\', '/');
        if (home.Length > 0) text = text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        text = WindowsUserFolder().Replace(text, "%USERPROFILE%");
        text = UnixUserFolder().Replace(text, "%USERPROFILE%");
        return Email().Replace(text, "***@***");
    }

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\/\r\n""]+", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserFolder();

    [GeneratedRegex(@"/(?:Users|home)/[^/\r\n""]+")]
    private static partial Regex UnixUserFolder();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();
}
