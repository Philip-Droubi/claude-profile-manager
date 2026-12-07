// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text.Json;
using System.Text.Json.Nodes;
using Cpm.Core.Safety;

namespace Cpm.Core.Claude;

/// <summary>
/// Copies a Claude Code set-up to a new profile: settings.json (without credentials), CLAUDE.md, skills, agents and
/// commands. Sign-in files, history and sessions are never copied — only this allow-list is.
/// </summary>
public static class SettingsCopier
{
    private static readonly string[] Folders = { "skills", "agents", "commands" };
    private static readonly string[] SecretKeys = { "apiKeyHelper", "awsAuthRefresh", "awsCredentialExport", "otelHeadersHelper" };
    private static readonly string[] SecretEnv = { "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "GOOGLE_APPLICATION_CREDENTIALS" };
    private static readonly string[] SecretEnvPrefixes = { "AWS_", "AZURE_" };

    /// <summary>Copies the allow-list and returns the names of what was left out ("env.ANTHROPIC_API_KEY",
    /// "apiKeyHelper", …). Never values.</summary>
    public static IReadOnlyList<string> Copy(string fromConfig, string toConfig, PathGuard g, Action<string> createDirectory)
    {
        var leftOut = new List<string>();
        var settings = Path.Combine(fromConfig, "settings.json");
        if (File.Exists(settings))
        {
            var cleaned = Clean(settings, leftOut);
            if (cleaned != null) Write(Path.Combine(toConfig, "settings.json"), cleaned, g);
        }
        var notes = Path.Combine(fromConfig, "CLAUDE.md");
        if (File.Exists(notes)) CopyFile(notes, Path.Combine(toConfig, "CLAUDE.md"), g);
        foreach (var folder in Folders)
        {
            var from = Path.Combine(fromConfig, folder);
            if (Directory.Exists(from) && !SafeFs.IsReparsePoint(from)) CopyTree(from, Path.Combine(toConfig, folder), g, createDirectory);
        }
        return leftOut;
    }

    private static string? Clean(string path, List<string> leftOut)
    {
        JsonObject root;
        try { root = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? new JsonObject(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            leftOut.Add("settings.json");
            return null;
        }
        foreach (var key in SecretKeys)
            if (root.Remove(key)) leftOut.Add(key);
        if (root["env"] is JsonObject env)
            foreach (var key in env.Select(kv => kv.Key).ToList())
                if (SecretEnv.Contains(key, StringComparer.OrdinalIgnoreCase) || SecretEnvPrefixes.Any(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                {
                    env.Remove(key);
                    leftOut.Add("env." + key);
                }
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static void CopyTree(string from, string to, PathGuard g, Action<string> createDirectory)
    {
        Require(g, to);
        createDirectory(to);
        var opts = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(from, "*", opts))
            CopyFile(file, Path.Combine(to, Path.GetFileName(file)), g);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", opts))
            CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)), g, createDirectory);
    }

    private static void CopyFile(string from, string to, PathGuard g)
    {
        if (File.Exists(to)) return;   // a reused folder keeps what it has
        Require(g, to);
        File.Copy(from, to);
    }

    private static void Write(string path, string text, PathGuard g)
    {
        if (File.Exists(path)) return;
        Require(g, path);
        File.WriteAllText(path, text);
    }

    private static void Require(PathGuard g, string path)
    {
        var check = g.Check(path, GuardIntent.CreateProfile);
        if (!check.Allowed) throw new GuardRefusedException(path, check.Reason ?? "refused");
    }
}
