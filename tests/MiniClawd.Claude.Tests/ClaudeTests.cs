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
    public void Odd_hooks_of_someone_elses_dont_break_him()
    {
        const string odd = """
            {"hooks": {
              "Stop": [ "just a string", 7, { "hooks": [ "x", { "type": "command", "args": [1, true, {"a": 1}, null] } ] } ],
              "PreToolUse": { "not": "an array" }
            }}
            """;
        Assert.False(ClaudeHooks.HasHooks(odd));
        var added = ClaudeHooks.WithHooks(odd);
        Assert.False(ClaudeHooks.HasHooks(added)); // PreToolUse isn't a list, so he can't add himself there
        var back = JsonNode.Parse(ClaudeHooks.WithoutHooks(added))!["hooks"]!;
        Assert.Equal(3, back["Stop"]!.AsArray().Count); // all of yours kept, his taken out
        Assert.Equal("an array", (string?)back["PreToolUse"]!["not"]); // left alone, not replaced
        Assert.Throws<FormatException>(() => ClaudeHooks.WithHooks("""{"hooks": "oops"}"""));
        Assert.True(ClaudeHooks.HasHooks(ClaudeHooks.WithHooks("""{"hooks": null}""")));
    }

    [Fact]
    public void Knows_when_writing_back_changes_how_the_file_looks()
    {
        Assert.True(ClaudeHooks.Reformats(Mine)); // a comment and a trailing comma
        Assert.True(ClaudeHooks.Reformats("""{"theme":"dark"}"""));
        Assert.False(ClaudeHooks.Reformats(ClaudeHooks.WithHooks(Mine)));
        Assert.False(ClaudeHooks.Reformats("{\r\n  \"theme\": \"dark\"\r\n}\r\n")); // as Claude Code writes it
        Assert.False(ClaudeHooks.Reformats(null));
    }

    [Fact]
    public void Removing_from_a_file_that_had_no_hooks_leaves_no_hooks_key()
    {
        var plain = """{"theme":"dark"}""";
        var back = JsonNode.Parse(ClaudeHooks.WithoutHooks(ClaudeHooks.WithHooks(plain)))!.AsObject();
        Assert.Equal(["theme"], back.Select(p => p.Key));
    }

    [Fact]
    public void Write_backs_up_the_file_as_it_was_right_before()
    {
        var dir = Directory.CreateTempSubdirectory("miniclawd-test").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{"theme":"dark"}""");
            ClaudeHooks.Write(path, ClaudeHooks.WithHooks(ClaudeHooks.Read(path)));
            Assert.Equal("""{"theme":"dark"}""", File.ReadAllText(path + ".before-miniclawd"));

            // Changed since, then disconnected: the backup is the newer file, not the first one.
            var connected = ClaudeHooks.Read(path)!.Replace("\"dark\"", "\"light\"");
            File.WriteAllText(path, connected);
            ClaudeHooks.Write(path, ClaudeHooks.WithoutHooks(ClaudeHooks.Read(path)));
            Assert.Equal(connected, File.ReadAllText(path + ".before-miniclawd"));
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
    private static readonly byte[] Body = """{"session_id":"a","hook_event_name":"Stop"}"""u8.ToArray();

    /// <summary>A request with these header lines (curl's by default) and the hook body.</summary>
    private static async Task<(bool Ok, byte[] Body)> Post(params string[] headers)
    {
        if (headers.Length == 0) headers = ["Host: 127.0.0.1:47321", "User-Agent: curl/8.13.0", "Content-Type: application/json"];
        var head = $"POST /hook HTTP/1.1\r\n{string.Join("\r\n", headers)}\r\nContent-Length: {Body.Length}\r\n\r\n";
        var request = Encoding.ASCII.GetBytes(head).Concat(Body).ToArray();
        return await HookListener.ReadRequest(new MemoryStream(request), CancellationToken.None);
    }

    [Fact]
    public async Task Reads_a_hook_as_curl_posts_it()
    {
        var (ok, read) = await Post();
        Assert.True(ok);
        Assert.Equal(Body, read);
        Assert.True((await Post("Host: 127.0.0.1:47321", "Content-Type: application/json; charset=utf-8")).Ok);
    }

    [Theory]
    // Content types a web page can send without asking first.
    [InlineData("Host: 127.0.0.1:47321", "Content-Type: text/plain")]
    [InlineData("Host: 127.0.0.1:47321", "Content-Type: application/x-www-form-urlencoded")]
    [InlineData("Host: 127.0.0.1:47321", "Content-Type: multipart/form-data; boundary=x")]
    [InlineData("Host: 127.0.0.1:47321")]
    // Anything a browser marks as coming from a page.
    [InlineData("Host: 127.0.0.1:47321", "Content-Type: application/json", "Origin: https://evil.example")]
    [InlineData("Host: 127.0.0.1:47321", "Content-Type: application/json", "Origin: null")]
    [InlineData("Host: 127.0.0.1:47321", "Content-Type: application/json", "Sec-Fetch-Mode: no-cors")]
    // A website's own name pointed at this PC (DNS rebinding), or no/odd Host.
    [InlineData("Host: evil.example:47321", "Content-Type: application/json")]
    [InlineData("Host: localhost:47321", "Content-Type: application/json")]
    [InlineData("Host: 127.0.0.1", "Content-Type: application/json")]
    [InlineData("Content-Type: application/json")]
    [InlineData("Host: 127.0.0.1:47321", "Host: evil.example", "Content-Type: application/json")]
    public async Task Refuses_anything_but_claude_codes_hooks(params string[] headers) =>
        Assert.False((await Post(headers)).Ok);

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

    [Fact]
    public async Task The_hook_command_as_written_to_settings_gets_through()
    {
        if (!File.Exists(ClaudeHooks.Curl)) return; // curl ships with Windows 10 1803 and later
        var port = FreePort();
        var bus = new EventBus();
        var got = new TaskCompletionSource<PetEvent>();
        using var _ = bus.Subscribe(e => got.TrySetResult(e));
        using var bridge = new ClaudeBridge(bus, port);
        bridge.Start();

        // Exactly what Claude Code runs: the command and args from settings.json, the hook's JSON on stdin.
        var handler = ClaudeHooks.HookEntry(port)["hooks"]![0]!;
        var start = new System.Diagnostics.ProcessStartInfo((string)handler["command"]!)
        {
            RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var arg in handler["args"]!.AsArray()) start.ArgumentList.Add((string)arg!);
        using var curl = System.Diagnostics.Process.Start(start)!;
        await curl.StandardInput.WriteAsync("""{"session_id":"a","hook_event_name":"PreToolUse","tool_name":"Grep"}""");
        curl.StandardInput.Close();
        await curl.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, curl.ExitCode);
        var e = await got.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("claude.tool.search", e.Type);
    }

    [Fact]
    public async Task A_web_pages_post_never_reaches_the_bus()
    {
        var port = FreePort();
        var bus = new EventBus();
        var events = 0;
        using var _ = bus.Subscribe(_ => Interlocked.Increment(ref events));
        using var bridge = new ClaudeBridge(bus, port);
        bridge.Start();

        // What fetch(…, {mode: "no-cors", body: "…"}) sends: text/plain with an Origin.
        using var http = new HttpClient();
        var request = new HttpRequestMessage(HttpMethod.Post, HookListener.Url(port))
        {
            Content = new StringContent("""{"session_id":"a","hook_event_name":"PreToolUse","tool_name":"Grep"}""", Encoding.UTF8, "text/plain"),
        };
        request.Headers.Add("Origin", "https://evil.example");
        var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await Task.Delay(100);
        Assert.Equal(0, events);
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

public class TranscriptTests
{
    private static readonly string Projects = Path.Combine(Path.GetTempPath(), "miniclawd-claude", "projects");

    [Theory]
    [InlineData(@"\\attacker.example\share\a.jsonl")]
    [InlineData(@"//attacker.example/share/a.jsonl")]
    [InlineData(@"\\?\UNC\attacker.example\share\a.jsonl")]
    [InlineData(@"\\.\pipe\a.jsonl")]
    [InlineData(@"\\?\C:\a.jsonl")]
    [InlineData("a.jsonl")]
    [InlineData(@"\a.jsonl")]
    [InlineData(@"C:a.jsonl")]
    [InlineData("")]
    public void Refuses_paths_that_arent_plain_local_ones(string path) =>
        Assert.False(ClaudeBridge.IsTranscriptPath(path, [Projects]));

    [Fact]
    public void Refuses_paths_outside_the_projects_folder_or_not_a_transcript()
    {
        Assert.False(ClaudeBridge.IsTranscriptPath(Path.Combine(Projects, "..", "secrets.jsonl"), [Projects]));
        Assert.False(ClaudeBridge.IsTranscriptPath(Projects + "-not\\a.jsonl", [Projects]));
        Assert.False(ClaudeBridge.IsTranscriptPath(Path.Combine(Projects, "p", "a.json"), [Projects]));
        Assert.False(ClaudeBridge.IsTranscriptPath(Path.Combine(Projects, "p", "a.jsonl:stream"), [Projects]));
        Assert.False(ClaudeBridge.IsTranscriptPath(Path.Combine(Projects, "p", "a.jsonl"), [@"\\server\share\projects"]));
        Assert.True(ClaudeBridge.IsTranscriptPath(Path.Combine(Projects, "p", "a.jsonl"), [Projects]));
    }

    [Fact]
    public void Reads_the_model_only_from_a_transcript_in_the_projects_folder()
    {
        var dir = Path.Combine(Projects, "C--some-project");
        Directory.CreateDirectory(dir);
        var inside = Path.Combine(dir, "session.jsonl");
        var outside = Path.Combine(Path.GetTempPath(), "miniclawd-outside.jsonl");
        const string line = """{"message":{"model":"claude-opus-5-5"}}""";
        try
        {
            File.WriteAllText(inside, line);
            File.WriteAllText(outside, line);
            Assert.Equal("claude-opus-5-5", ClaudeBridge.ModelFromTranscript(inside, [Projects]));
            Assert.Null(ClaudeBridge.ModelFromTranscript(outside, [Projects]));
        }
        finally
        {
            File.Delete(inside);
            File.Delete(outside);
        }
    }
}
