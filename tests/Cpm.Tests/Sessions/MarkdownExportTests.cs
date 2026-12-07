// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Text;
using System.Text.Json.Nodes;
using Cpm.Core.Sessions;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Sessions;

public class MarkdownExportTests : IDisposable
{
    private const string Base64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private readonly FakeHome h = FakeHome.ThisPc();

    public void Dispose() => h.Dispose();

    private static string L(JsonObject o) => o.ToJsonString();

    private string Export(bool mask, params string[] lines)
    {
        var path = h.AddTranscript(h.MainConfig, @"C:\work\app", "md1", lines);
        using var ms = new MemoryStream();
        MarkdownExport.Write(path, ms, mask, h.Roots);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    [Fact]
    public void Markdown_has_no_base64_and_folds_tools()
    {
        var file = Path.Combine(h.Roots.Home, "app", "login.ts");
        var md = Export(true,
            L(new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = "Please fix the login" } }),
            L(new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = new JsonArray(
                new JsonObject { ["type"] = "thinking", ["thinking"] = "secret reasoning" },
                new JsonObject { ["type"] = "text", ["text"] = "Looking at it." },
                new JsonObject { ["type"] = "tool_use", ["name"] = "Edit", ["input"] = new JsonObject { ["file_path"] = file, ["old_string"] = "a", ["new_string"] = "b" } }) } }),
            L(new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = new JsonArray(
                new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = "t1", ["content"] = "The file was edited." }) } }),
            L(new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = new JsonArray(
                new JsonObject { ["type"] = "tool_use", ["name"] = "Bash", ["input"] = new JsonObject { ["command"] = "npm test" } }) } }),
            L(new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = new JsonArray(
                new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = Base64 } },
                new JsonObject { ["type"] = "text", ["text"] = "See the screenshot" }) } }),
            L(new JsonObject { ["type"] = "user", ["isMeta"] = true, ["message"] = new JsonObject { ["role"] = "user", ["content"] = "<command-name>/clear</command-name>" } }),
            L(new JsonObject { ["type"] = "assistant", ["isSidechain"] = true, ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "subagent chatter" } }),
            L(new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = new JsonArray(
                new JsonObject { ["type"] = "text", ["text"] = "Done." }) } }));

        Assert.DoesNotContain(Base64[..20], md);
        Assert.DoesNotContain("secret reasoning", md);
        Assert.DoesNotContain("The file was edited.", md);
        Assert.DoesNotContain("subagent chatter", md);
        Assert.DoesNotContain("/clear", md);
        Assert.Contains("## You\n\nPlease fix the login", md);
        Assert.Contains("## Claude\n\nLooking at it.", md);
        Assert.Contains("Used Edit · " + Path.Combine("~", "app", "login.ts"), md);
        Assert.Contains("Used Bash · npm test", md);
        Assert.Contains("[image]", md);
        Assert.Contains("See the screenshot", md);
        Assert.EndsWith("Done.\n", md);
        Assert.DoesNotContain(h.Roots.Home, md);
        // One heading per turn: Claude lines in a row (a skipped tool result between them) share one heading.
        var claudeHeadings = md.Split("## Claude").Length - 1;
        Assert.Equal(2, claudeHeadings);
    }

    [Fact]
    public void Home_is_kept_when_not_masked()
    {
        var file = Path.Combine(h.Roots.Home, "app", "a.ts");
        var md = Export(false, L(new JsonObject { ["type"] = "assistant", ["message"] = new JsonObject { ["content"] = new JsonArray(
            new JsonObject { ["type"] = "tool_use", ["name"] = "Read", ["input"] = new JsonObject { ["file_path"] = file } }) } }));
        Assert.Contains("Used Read · " + file, md);
    }
}
