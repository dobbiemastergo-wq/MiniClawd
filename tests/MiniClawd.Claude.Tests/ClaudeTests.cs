using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using MiniClawd.Brain;

namespace MiniClawd.Claude.Tests;

public class HookEventsTests
{
    private static HookCall Call(string evt, string? tool = null, string? notification = null, bool interrupted = false) =>
        new(evt, "s1", null, tool, null, notification, interrupted, null);

    [Theory]
    [InlineData("Read", "read")]
    [InlineData("Edit", "edit")]
    [InlineData("Write", "edit")]
    [InlineData("Bash", "command")]
    [InlineData("PowerShell", "command")]
    [InlineData("Grep", "search")]
    [InlineData("Glob", "search")]
    [InlineData("ToolSearch", "other")]
    [InlineData("WebFetch", "web")]
    [InlineData("WebSearch", "web")]
    [InlineData("mcp__Claude_Browser__navigate", "web")]
    [InlineData("Agent", "other")]
    [InlineData(null, "other")]
    public void Tools_sort_into_kinds(string? tool, string kind) => Assert.Equal(kind, HookEvents.ToolKind(tool));

    [Fact]
    public void Hook_events_become_pet_events()
    {
        Assert.Equal("claude.session.start", HookEvents.PetEventType(Call("SessionStart")));
        Assert.Equal("claude.prompt", HookEvents.PetEventType(Call("UserPromptSubmit")));
        Assert.Equal("claude.tool.edit", HookEvents.PetEventType(Call("PreToolUse", "Edit")));
        Assert.Equal("claude.tool.edit.done", HookEvents.PetEventType(Call("PostToolUse", "Edit")));
        Assert.Equal("claude.tool.other.done", HookEvents.PetEventType(Call("PostToolUse", "Agent")));
        Assert.Equal("claude.error", HookEvents.PetEventType(Call("PostToolUseFailure", "Bash")));
        Assert.Equal("claude.stopped", HookEvents.PetEventType(Call("PostToolUseFailure", "Bash", interrupted: true)));
        Assert.Equal("claude.waiting", HookEvents.PetEventType(Call("PermissionRequest", "Bash")));
        Assert.Equal("claude.waiting", HookEvents.PetEventType(Call("Notification", notification: "permission_prompt")));
        Assert.Null(HookEvents.PetEventType(Call("Notification", notification: "auth_success")));
        Assert.Equal("claude.done", HookEvents.PetEventType(Call("Stop")));
        Assert.Equal("claude.compact", HookEvents.PetEventType(Call("PreCompact")));
        Assert.Null(HookEvents.PetEventType(Call("InstructionsLoaded")));
    }

    [Fact]
    public void Every_pet_event_has_a_reaction_or_is_used_by_one()
    {
        var known = DefaultCatalogue.Create().EventTypes;
        foreach (var type in new[] { "claude.session.start", "claude.prompt", "claude.tool.read", "claude.tool.edit",
                     "claude.tool.command", "claude.tool.search", "claude.tool.web", "claude.tool.other", "claude.tool.read.done",
                     "claude.tool.other.done",
                     "claude.error", "claude.waiting", "claude.done", "claude.compact", "claude.compact.done" })
            Assert.Contains(type, known);
    }

    [Fact]
    public void Parse_reads_only_the_fields_it_needs()
    {
        var json = """
            {"session_id":"abc","transcript_path":"t.jsonl","hook_event_name":"PreToolUse","tool_name":"Bash",
             "tool_input":{"command":"secret stuff"},"agent_id":"sub1","model":"claude-sonnet-5-5"}
            """;
        var call = HookCall.Parse(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(call);
        Assert.Equal(("PreToolUse", "abc", "sub1", "Bash", "claude-sonnet-5-5"),
            (call.Event, call.SessionId, call.AgentId, call.ToolName, call.Model));
        Assert.DoesNotContain("secret", call.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"session_id":"abc"}""")]
    public void Parse_rejects_junk(string json) => Assert.Null(HookCall.Parse(Encoding.UTF8.GetBytes(json)));
}

public class ClaudeSessionsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 5, 14, 0, 0, TimeSpan.Zero);

    private static HookCall Call(string evt, string session, string? agent = null, string? model = null, string? tool = null) =>
        new(evt, session, agent, tool, model, null, false, null);

    [Fact]
    public void Follows_the_session_you_last_prompted_others_are_buddies()
    {
        var sessions = new ClaudeSessions();
        sessions.Record(Call("SessionStart", "a", model: "claude-opus-5-5"), T0);
        sessions.Record(Call("SessionStart", "b", model: "claude-haiku-5-5"), T0);
        sessions.Record(Call("UserPromptSubmit", "a"), T0);
        Assert.False(sessions.Record(Call("PreToolUse", "b", tool: "Read"), T0));

        Assert.True(sessions.Record(Call("UserPromptSubmit", "b"), T0.AddSeconds(5)));
        var p = sessions.Presence(T0.AddSeconds(5));
        Assert.Equal("claude-haiku-5-5", p.Model);
        var buddy = Assert.Single(p.Buddies);
        Assert.Equal(("a", "claude-opus-5-5"), (buddy.Id, buddy.Model));
        Assert.False(sessions.Record(Call("PreToolUse", "a", tool: "Read"), T0.AddSeconds(6)));
        Assert.Equal(WorkState.Working, sessions.Presence(T0.AddSeconds(6)).Buddies[0].State);
    }

    [Fact]
    public void Before_any_prompt_he_follows_the_latest_activity()
    {
        var sessions = new ClaudeSessions();
        sessions.Record(Call("SessionStart", "quiet"), T0);
        Assert.True(sessions.Record(Call("PreToolUse", "busy", tool: "Bash"), T0.AddSeconds(1)));
        Assert.Equal("quiet", Assert.Single(sessions.Presence(T0.AddSeconds(1)).Buddies).Id);

        sessions.Record(Call("UserPromptSubmit", "quiet"), T0.AddSeconds(2));
        Assert.False(sessions.Record(Call("PreToolUse", "busy", tool: "Bash"), T0.AddSeconds(3))); // a prompt pins him
    }

    [Fact]
    public void Subagents_are_clones_until_they_stop()
    {
        var sessions = new ClaudeSessions();
        sessions.Record(Call("UserPromptSubmit", "a"), T0);
        Assert.False(sessions.Record(Call("SubagentStart", "a", agent: "x"), T0));
        Assert.False(sessions.Record(Call("PreToolUse", "a", agent: "x", tool: "Grep"), T0)); // not his own step

        var clone = Assert.Single(sessions.Presence(T0).Clones);
        Assert.Equal(WorkState.Working, clone.State);

        sessions.Record(Call("SubagentStop", "a", agent: "x"), T0.AddSeconds(3));
        Assert.Empty(sessions.Presence(T0.AddSeconds(3)).Clones);
    }

    [Fact]
    public void Ended_or_silent_sessions_go_away()
    {
        var sessions = new ClaudeSessions();
        sessions.Record(Call("UserPromptSubmit", "a"), T0);
        sessions.Record(Call("SessionStart", "b"), T0);
        sessions.Record(Call("SessionEnd", "b"), T0.AddSeconds(1));
        Assert.Empty(sessions.Presence(T0.AddSeconds(1)).Buddies);

        Assert.Same(ClaudePresence.None, sessions.Presence(T0 + ClaudeSessions.Forget + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void Model_switch_changes_his_hat()
    {
        var sessions = new ClaudeSessions();
        sessions.Record(Call("SessionStart", "a", model: "claude-opus-5-5"), T0);
        sessions.Record(Call("PostModelSwitch", "a", model: "claude-fable-5-2"), T0.AddSeconds(1));
        Assert.Equal(ModelFamily.Fable, Models.Family(sessions.Presence(T0.AddSeconds(1)).Model));
    }
}

public class ClaudeHooksTests
{
    private const string Mine = """
        {
          // a comment
          "model": "opus",
          "hooks": {
            "Stop": [ { "hooks": [ { "type": "command", "command": "my-own-thing.exe" } ] } ]
          },
        }
        """;

    [Fact]
    public void Adding_keeps_everything_else_and_is_idempotent()
    {
        var once = ClaudeHooks.WithHooks(Mine);
        var twice = ClaudeHooks.WithHooks(once);
        Assert.Equal(once, twice);
        Assert.True(ClaudeHooks.HasHooks(once));

        var root = JsonNode.Parse(once)!;
        Assert.Equal("opus", (string?)root["model"]);
        var stop = root["hooks"]!["Stop"]!.AsArray();
        Assert.Equal(2, stop.Count); // yours and his
        Assert.Equal("my-own-thing.exe", (string?)stop[0]!["hooks"]![0]!["command"]);
        foreach (var evt in ClaudeHooks.Events)
        {
            var handler = root["hooks"]![evt]!.AsArray().Last()!["hooks"]![0]!;
            Assert.Equal(true, (bool?)handler["async"]);
            Assert.Equal(ClaudeHooks.Curl, (string?)handler["command"]);
        }
    }

    [Fact]
    public void Removing_takes_out_only_his_hooks()
    {
        var removed = JsonNode.Parse(ClaudeHooks.WithoutHooks(ClaudeHooks.WithHooks(Mine)))!;
        Assert.False(ClaudeHooks.HasHooks(removed.ToJsonString()));
        var hooks = removed["hooks"]!.AsObject();
        Assert.Equal(["Stop"], hooks.Select(h => h.Key));
        Assert.Single(hooks["Stop"]!.AsArray());
    }

    [Fact]
    public void Removing_from_a_file_that_had_no_hooks_leaves_no_hooks_key()
    {
        var plain = """{"theme":"dark"}""";
        var back = JsonNode.Parse(ClaudeHooks.WithoutHooks(ClaudeHooks.WithHooks(plain)))!.AsObject();
        Assert.Equal(["theme"], back.Select(p => p.Key));
    }

    [Fact]
    public void Write_keeps_a_backup_of_the_original()
    {
        var dir = Directory.CreateTempSubdirectory("miniclawd-test").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{"theme":"dark"}""");
            ClaudeHooks.Write(path, ClaudeHooks.WithHooks(ClaudeHooks.Read(path)));
            ClaudeHooks.Write(path, ClaudeHooks.WithoutHooks(ClaudeHooks.Read(path)));
            Assert.Equal("""{"theme":"dark"}""", File.ReadAllText(path + ".before-miniclawd"));
            Assert.False(ClaudeHooks.HasHooks(ClaudeHooks.Read(path)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public class HookListenerTests
{
    [Fact]
    public async Task Reads_a_posted_hook()
    {
        var body = """{"session_id":"a","hook_event_name":"Stop"}"""u8.ToArray();
        var request = Encoding.ASCII.GetBytes($"POST /hook HTTP/1.1\r\nHost: x\r\nContent-Length: {body.Length}\r\n\r\n")
            .Concat(body).ToArray();
        var (ok, read) = await HookListener.ReadRequest(new MemoryStream(request), CancellationToken.None);
        Assert.True(ok);
        Assert.Equal(body, read);
    }

    [Fact]
    public async Task Refuses_other_paths()
    {
        var request = "GET / HTTP/1.1\r\nHost: x\r\n\r\n"u8.ToArray();
        var (ok, _) = await HookListener.ReadRequest(new MemoryStream(request), CancellationToken.None);
        Assert.False(ok);
    }

    [Fact]
    public async Task Posts_reach_the_bus_through_the_bridge()
    {
        var port = FreePort();
        var bus = new EventBus();
        var got = new TaskCompletionSource<PetEvent>();
        using var _ = bus.Subscribe(e => got.TrySetResult(e));
        using var bridge = new ClaudeBridge(bus, port);
        bridge.Start();
        Assert.Null(bridge.Problem);

        using var http = new HttpClient();
        var response = await http.PostAsync(HookListener.Url(port), new StringContent(
            """{"session_id":"a","hook_event_name":"PreToolUse","tool_name":"Grep"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var e = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("claude.tool.search", e.Type);
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
