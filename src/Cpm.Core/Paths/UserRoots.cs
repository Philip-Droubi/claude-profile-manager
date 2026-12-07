// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Paths;

public enum OsKind { Windows, Mac }

/// <summary>
/// The user folders the app works in. Everything that reads or writes user data takes these roots instead of asking
/// the system, so tests (and the --sandbox switch) can point the whole app at a fake user profile.
/// </summary>
public sealed record UserRoots(string Home, string RoamingAppData, string LocalAppData, string Temp,
    string Desktop, string StartMenuPrograms, string LocalPrograms)
{
    public static UserRoots FromSystem()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
        {
            var support = Path.Combine(home, "Library", "Application Support");
            return new UserRoots(home, support, support, Path.GetTempPath(),
                Path.Combine(home, "Desktop"), "", Path.Combine(home, "Applications"));
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new UserRoots(home,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            local,
            Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Path.Combine(local, "Programs"));
    }

    /// <summary>A fake user profile under <paramref name="dir"/>, laid out like a real one, folders created.</summary>
    public static UserRoots Sandbox(string dir, OsKind os = OsKind.Windows)
    {
        var home = Path.Combine(dir, "home");
        UserRoots r;
        if (os == OsKind.Mac)
        {
            var support = Path.Combine(home, "Library", "Application Support");
            r = new UserRoots(home, support, support, Path.Combine(dir, "tmp"),
                Path.Combine(home, "Desktop"), "", Path.Combine(home, "Applications"));
        }
        else
        {
            var roaming = Path.Combine(home, "AppData", "Roaming");
            var local = Path.Combine(home, "AppData", "Local");
            r = new UserRoots(home, roaming, local, Path.Combine(local, "Temp"),
                Path.Combine(home, "Desktop"),
                Path.Combine(roaming, "Microsoft", "Windows", "Start Menu", "Programs"),
                Path.Combine(local, "Programs"));
        }
        foreach (var d in new[] { r.Home, r.RoamingAppData, r.LocalAppData, r.Temp, r.Desktop, r.StartMenuPrograms, r.LocalPrograms })
            if (d.Length > 0) Directory.CreateDirectory(d);
        return r;
    }
}
