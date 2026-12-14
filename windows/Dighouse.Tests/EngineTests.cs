using System.Text;
using System.Text.Json.Nodes;

namespace Dighouse.Tests;

public class EngineTests
{
    [Fact]
    public async Task TheEngineStartsListsModelsAndRunsATool()
    {
        using var home = new Home();
        var engine = new Engine();
        await engine.Start(Repo.StandIn, Repo.Tools, Environment.GetEnvironmentVariable("PATH") ?? "", []);
        try
        {
            Assert.Null(engine.Problem);
            Assert.True(engine.Ready);
            Assert.Equal("person@example.org", engine.Account);
            Assert.Equal("plus", engine.Plan);
            Assert.Contains(engine.Models, m => m.Id == "gpt-6.1-terra" && m.ReadsImages && m.Efforts.SequenceEqual(["low", "medium", "high"]));
            Assert.Equal("Careful work", engine.Models[0].EffortNotes["high"]);

            // A tool called with no agent: the stand-in passes it to the real tool server.
            var guide = await engine.CallTool("feature_guide", []);
            Assert.Contains("Charcoal hearth", guide);
            await engine.LoadConnections();
            Assert.Equal(70, engine.ToolCount);
            Assert.True(engine.ConnectionsRead);
            // A tool's failure comes back as its own sentence.
            var failed = await Assert.ThrowsAsync<EngineError>(() => engine.CallTool("run_status", new JsonObject { ["project"] = Path.Combine(home.Folder, "nothing-here") }));
            Assert.Contains("is not a Dighouse project", failed.Message);
        }
        finally { engine.Stop(); }
        Assert.False(engine.Ready);
        await Assert.ThrowsAsync<EngineError>(() => engine.Request("account/read"));
    }

    [Fact]
    public async Task ATurnsMessagesArriveInOrder()
    {
        using var home = new Home();
        var engine = new Engine();
        var heard = new List<(string method, JsonObject message)>();
        var ended = new TaskCompletionSource();
        engine.OnNotification = (method, message) =>
        {
            lock (heard) heard.Add((method, message));
            if (method == "turn/completed") ended.TrySetResult();
        };
        await engine.Start(Repo.StandIn, Repo.Tools, Environment.GetEnvironmentVariable("PATH") ?? "", []);
        try
        {
            var started = await engine.Request("thread/start", new JsonObject { ["cwd"] = Paths.General, ["approvalPolicy"] = "never", ["sandbox"] = "workspace-write" });
            var thread = started.Obj("thread").Str("id")!;
            Assert.Equal("workspaceWrite", started.Obj("sandbox").Str("type"));
            await engine.Request("turn/start", new JsonObject
            {
                ["threadId"] = thread,
                ["input"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Where is Poverty Point? It is 3 m × 20 m." }),
            });
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(30));
            List<(string method, JsonObject message)> mine;
            lock (heard) mine = heard.Where(h => h.message.Str("threadId") == thread).ToList();
            var completed = mine.Where(h => h.method == "item/completed").Select(h => h.message.Obj("item")!).ToList();
            Assert.Equal(["userMessage", "agentMessage", "mcpToolCall", "reasoning", "agentMessage"], completed.Select(i => i.Str("type")));
            Assert.Equal("Where is Poverty Point? It is 3 m × 20 m.", completed[0].Objs("content").First().Str("text"));   // UTF-8 both ways
            Assert.Equal("find_place", completed[2].Str("tool"));
            var pieces = string.Concat(mine.Where(h => h.method == "item/agentMessage/delta" && h.message.Str("itemId") == completed[4].Str("id")).Select(h => h.message.Str("delta")));
            Assert.Equal(completed[4].Str("text"), pieces);
            Assert.Equal("turn/completed", mine.Last().method);
        }
        finally { engine.Stop(); }
    }

    [Fact]
    public void TheEngineIsStartedWithTheMacsSettingsAndThreeMoreForWindows()
    {
        using var home = new Home();
        var args = Engine.Arguments(@"C:\Users\A Person\AppData\Local\Dighouse\tools-env\Scripts\dighouse-tools.exe",
                                    [new ToolServer("My Maps!", "\"C:\\Program Files\\maps\\server.exe\" --port 9")]);
        Assert.Equal("app-server", args[0]);
        var set = args.Where((_, i) => i > 0 && args[i - 1] == "-c").ToList();
        Assert.Contains("features.memories=false", set);
        Assert.Contains(@"mcp_servers.dighouse.command=""C:\\Users\\A Person\\AppData\\Local\\Dighouse\\tools-env\\Scripts\\dighouse-tools.exe""", set);
        Assert.Contains("mcp_servers.dighouse.default_tools_approval_mode=\"approve\"", set);
        Assert.Contains("mcp_servers.dighouse.tool_timeout_sec=1200", set);
        Assert.Contains("windows.sandbox=\"unelevated\"", set);
        var env = set.Single(s => s.StartsWith("mcp_servers.dighouse.env="));
        foreach (var name in new[] { "DIGHOUSE_PROJECTS_HOME=", "DIGHOUSE_GITHUB_HOME=", "DIGHOUSE_CACHE=", "DIGHOUSE_KEYS=", "PYTHONUTF8=\"1\"" })
            Assert.Contains(name, env);
        Assert.DoesNotContain("DIGHOUSE_CLAUDE", env);
        // A tool server the person added: its name made safe, its command split with quoted paths kept whole.
        Assert.Contains(@"mcp_servers.my_maps_.command=""C:\\Program Files\\maps\\server.exe""", set);
        Assert.Contains("mcp_servers.my_maps_.args=[\"--port\",\"9\"]", set);
    }

    [Fact]
    public void LongPicturesAreDroppedFromToolResultsAndLinesMayArriveInPieces()
    {
        var parser = new LineParser();
        var picture = new string('A', 5000);
        var line = Encoding.UTF8.GetBytes("""{"method":"item/completed","params":{"item":{"result":{"content":[{"type":"image","data":"PICTURE"},{"type":"text","text":"3 m × 20 m","data":"short"}]}}}}""".Replace("PICTURE", picture) + "\n{\"id\":7,\"result\":{}}\nnot json\n{\"id\":8");
        var first = parser.Feed(line.AsSpan(0, 40));
        Assert.Empty(first);
        var rest = parser.Feed(line.AsSpan(40));
        Assert.Equal(2, rest.Count);
        var content = rest[0].Obj("params").Obj("item").Obj("result").Objs("content").ToList();
        Assert.Equal("", content[0].Str("data"));
        Assert.Equal("short", content[1].Str("data"));
        Assert.Equal("3 m × 20 m", content[1].Str("text"));
        Assert.Equal(7, rest[1].Int("id"));
        Assert.Equal(8, parser.Feed("}\n"u8).Single().Int("id"));
    }

    [Fact]
    public void SmallHelpers()
    {
        Assert.Equal(["C:\\Program Files\\x.exe", "--flag", "two words"], Engine.Words("\"C:\\Program Files\\x.exe\"  --flag \"two words\""));
        Assert.Equal(2, Engine.Rows("[{\"a\":1},{\"a\":2}]").Count);
        Assert.Single(Engine.Rows("{\"a\":1}"));
        Assert.Empty(Engine.Rows("nothing"));
        Assert.Equal("an OpenAI API key", Engine.Who(new JsonObject { ["type"] = "apiKey" }));
        Assert.Equal("a@b.org", Engine.Who(new JsonObject { ["type"] = "chatgpt", ["email"] = "a@b.org" }));
        Assert.Equal("Too many requests", EngineError.Plain("{\"error\":{\"message\":\"Too many requests\"}}"));
        Assert.Equal("plain words", EngineError.Plain("plain words"));
    }
}
