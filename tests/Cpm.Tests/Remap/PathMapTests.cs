// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Archive;
using Cpm.Core.Paths;
using Cpm.Core.Remap;
using Xunit;

namespace Cpm.Tests.Remap;

public class PathMapTests
{
    private static PathMap Map(params (string From, string To)[] pairs)
    {
        var m = new PathMap();
        foreach (var (f, t) in pairs) m.Add(f, t);
        return m;
    }

    [Fact]
    public void Respects_folder_boundary()
    {
        var m = Map((@"C:\Users\Al", @"D:\Al"));
        Assert.Null(m.Map(@"C:\Users\Alice\x"));
        Assert.Null(m.Map(@"C:\Users\Al-old"));
        Assert.Equal(@"D:\Al\x", m.Map(@"C:\Users\Al\x"));
        Assert.Equal(@"D:\Al", m.Map(@"C:\Users\Al"));
        Assert.Equal(@"D:\Al\", m.Map(@"C:\Users\Al\"));
        Assert.Null(m.Map("not a path"));
        Assert.Null(m.Map(""));
    }

    [Fact]
    public void Longest_prefix_wins()
    {
        var m = Map((@"C:\Users\Alex", @"D:\Home"), (@"C:\Users\Alex\Projects\shop", @"E:\Code\shop"));
        Assert.Equal(@"E:\Code\shop\src", m.Map(@"C:\Users\Alex\Projects\shop\src"));
        Assert.Equal(@"D:\Home\Projects\other", m.Map(@"C:\Users\Alex\Projects\other"));
    }

    [Fact]
    public void Drive_letter_case_insensitive()
    {
        var m = Map((@"C:\React", @"D:\Code"));
        Assert.Equal(@"D:\Code\x\File.TS", m.Map(@"c:\react\x\File.TS"));   // the rest keeps its own spelling
        Assert.Equal(@"D:\Code\x", m.Map(@"C:\REACT\x"));
    }

    [Fact]
    public void Git_bash_spelling_maps()
    {
        var m = Map((@"C:\React", @"D:\Code"));
        Assert.Equal("/d/Code/x", m.Map("/c/React/x"));
        Assert.Equal("D:/Code/x", m.Map("C:/React/x"));
        Assert.Equal("/d/Code", m.Map("/c/React"));
        Assert.Null(m.Map("/cc/React/x"));
    }

    [Fact]
    public void Maps_home_with_space_and_arabic_target()
    {
        var m = Map((@"C:\Users\Test User", @"C:\Users\أحمد"));
        Assert.Equal(@"C:\Users\أحمد\p", m.Map(@"C:\Users\Test User\p"));
        Assert.Equal("/c/Users/أحمد/p", m.Map("/c/Users/Test User/p"));
    }

    [Fact]
    public void Text_occurrences_map_on_boundaries_only()
    {
        var m = Map((@"C:\React", @"D:\Code"));
        Assert.Equal(@"Edited D:\Code\x\a.ts and /d/Code/y, not C:\Reactor\z", m.MapInText(@"Edited C:\React\x\a.ts and /c/React/y, not C:\Reactor\z"));
        Assert.Equal(@"see (D:/Code/x).", m.MapInText(@"see (C:/React/x)."));
        Assert.Equal("nothing here", m.MapInText("nothing here"));
        Assert.Equal(@"xC:\React\a", m.MapInText(@"xC:\React\a"));   // glued to a word: not a path start
    }

    [Fact]
    public void Transcript_dir_inside_renamed_project_folder_maps_to_new_folder()
    {
        var m = Map((@"C:\Users\Alex", @"D:\Users\Sam"));
        m.AddProjectFolderRename(@"C:\Users\Alex\.claude", "C--Users-Alex-Projects-shop", @"D:\Users\Sam\.claude", "D--Code-shop");
        Assert.Equal(@"D:\Users\Sam\.claude\projects\D--Code-shop\s1\subagents",
            m.Map(@"C:\Users\Alex\.claude\projects\C--Users-Alex-Projects-shop\s1\subagents"));
        Assert.Equal(@"D:\Users\Sam\.claude\projects\C--Other\x", m.Map(@"C:\Users\Alex\.claude\projects\C--Other\x"));
    }

    [Fact]
    public void Identity_and_empty_maps()
    {
        Assert.True(new PathMap().IsEmpty);
        var same = Map((@"C:\Users\Alex", @"C:\Users\Alex"));
        Assert.False(same.IsEmpty);
        Assert.Equal(@"C:\Users\Alex\p", same.Map(@"C:\Users\Alex\p"));
        Assert.Equal(@"c:\users\alex\p", same.Map(@"c:\users\alex\p"));   // the same folder: written exactly as it was
        Assert.Equal("/c/users/alex/p", same.Map("/c/users/alex/p"));
    }

    [Fact]
    public void Built_from_a_manifest_with_project_choices()
    {
        var m = new Manifest
        {
            Source = new ManifestSource("Windows", "10", "SAMPLE-PC", @"C:\Users\Alex", "windows", null, null),
            Profiles = new()
            {
                new ManifestProfile("work", "Work", false, null, null, null,
                    new ManifestRoots(@"C:\Users\Alex\AppData\Roaming\Claude-work", @"C:\Users\Alex\.claude-work", @"C:\Users\Alex\.claude-work\.claude.json", null), 30),
            },
            Projects = new() { new ManifestProject("work", @"E:\Repos\shop", "E--Repos-shop", 2, 100) },
        };
        var target = UserRoots.Sandbox(Path.Combine(Path.GetTempPath(), "cpm-map-" + Guid.NewGuid().ToString("N")));
        var newConfig = Path.Combine(target.Home, ".claude-work");
        var map = PathMap.FromManifest(m, target,
            new Dictionary<string, string> { [@"E:\Repos\shop"] = @"D:\Code\shop" },
            new Dictionary<string, (string desktop, string config)> { ["work"] = (Path.Combine(target.RoamingAppData, "Claude-work"), newConfig) });
        Assert.Equal(Path.Combine(target.Home, "Documents"), map.Map(@"C:\Users\Alex\Documents"));
        Assert.Equal(@"D:\Code\shop\src", map.Map(@"E:\Repos\shop\src"));
        Assert.Equal(Path.Combine(newConfig, "projects", "D--Code-shop", "s1"), map.Map(@"C:\Users\Alex\.claude-work\projects\E--Repos-shop\s1"));
        Assert.Equal(Path.Combine(target.RoamingAppData, "Claude-work", "x.json"), map.Map(@"C:\Users\Alex\AppData\Roaming\Claude-work\x.json"));
    }

    [Fact]
    public void Drive_root_mappings_keep_a_proper_root()
    {
        var toRoot = Map((@"C:\React", @"D:\"));
        Assert.Equal(@"D:\", toRoot.Map(@"C:\React"));
        Assert.Equal("D:/", toRoot.Map("C:/React"));
        Assert.Equal(@"D:\x", toRoot.Map(@"C:\React\x"));
        var fromRoot = Map((@"C:\", @"D:\Code"));
        Assert.Equal(@"D:\Code", fromRoot.Map(@"C:\"));
        Assert.Equal("D:/Code", fromRoot.Map("C:/"));
        Assert.Equal(@"D:\Code\x", fromRoot.Map(@"C:\x"));
        var drives = Map((@"C:\", @"D:\"));
        Assert.Equal(@"D:\", drives.Map(@"C:\"));
        Assert.Equal(@"D:\x", drives.Map(@"C:\x"));
        Assert.Equal("/d/x", drives.Map("/c/x"));
    }

    [Fact]
    public void Git_bash_drive_alone_is_not_a_path()
    {
        var m = Map((@"C:\", @"D:\"));
        Assert.Null(m.Map("/c"));                     // cmd's switch, not drive C
        Assert.Null(m.Map("/C"));
        Assert.Equal("cmd /c npx", m.MapInText("cmd /c npx"));
        Assert.Equal("run cmd /c", m.MapInText("run cmd /c"));
        Assert.Equal("cd /d/x", m.MapInText("cd /c/x"));
    }

    [Fact]
    public void Identity_entries_leave_text_alone()
    {
        var m = Map((@"C:\Users\Alex", @"C:\Users\Alex"));
        const string text = @"Edited c:\users\alex\a.ts and /C/Users/Alex/x";
        Assert.Same(text, m.MapInText(text));
    }

    [Fact]
    public void Text_with_doubled_backslashes_maps_and_keeps_them()
    {
        var m = Map((@"C:\React", @"D:\Code"));
        Assert.Equal(@"{""file_path"":""D:\\Code\\a.ts""} and D:/Code/b.ts", m.MapInText(@"{""file_path"":""C:\\React\\a.ts""} and C:/React/b.ts"));
        Assert.Equal(@"x C:\\Reactor\\a", m.MapInText(@"x C:\\Reactor\\a"));
    }

    [Fact]
    public void Manifest_choices_differing_only_in_case_and_home_moved_projects()
    {
        var m = new Manifest
        {
            Source = new ManifestSource("Windows", "10", "SAMPLE-PC", @"C:\Users\Alex", "windows", null, null),
            Profiles = new()
            {
                new ManifestProfile("main", "Main", true, null, null, null, new ManifestRoots(null, @"C:\Users\Alex\.claude", @"C:\Users\Alex\.claude.json", null), 30),
            },
            Projects = new()
            {
                new ManifestProject("main", @"C:\React", "C--React", 1, 10),
                new ManifestProject("main", @"C:\Users\Alex\Projects\shop", "C--Users-Alex-Projects-shop", 1, 10),
            },
        };
        var target = UserRoots.Sandbox(Path.Combine(Path.GetTempPath(), "cpm-map-" + Guid.NewGuid().ToString("N")));
        var config = Path.Combine(target.Home, ".claude");
        var choices = new Dictionary<string, string>(StringComparer.Ordinal) { [@"C:\React"] = @"D:\Code", [@"C:\react"] = @"D:\Code" };
        var map = PathMap.FromManifest(m, target, choices, new Dictionary<string, (string desktop, string config)> { ["main"] = ("", config) });
        Assert.Equal(@"D:\Code\x", map.Map(@"C:\react\x"));
        // Not in the choices, but moved by the home mapping: its folder under projects\ follows the new cwd.
        var newShop = Path.Combine(target.Home, "Projects", "shop");
        Assert.Equal(Path.Combine(config, "projects", Cpm.Core.Claude.ProjectFolderName.Encode(newShop), "s1"),
            map.Map(@"C:\Users\Alex\.claude\projects\C--Users-Alex-Projects-shop\s1"));
    }
}
