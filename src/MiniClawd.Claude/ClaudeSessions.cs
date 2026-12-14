using MiniClawd.Brain;

namespace MiniClawd.Claude;

/// <summary>
/// Running Claude Code sessions and their subagents. He follows one session (the one you last sent a prompt
/// in); every other running session shows as a buddy, and the followed session's subagents as clones.
/// Thread-safe: hook calls arrive on the listener's thread, the pet reads <see cref="Presence"/> on its own.
/// </summary>
public sealed class ClaudeSessions
{
    /// <summary>A session with no hook call for this long is considered gone (closed without a SessionEnd).</summary>
    public static readonly TimeSpan Forget = TimeSpan.FromMinutes(30);

    public const int MaxBuddies = 4, MaxClones = 5;

    private sealed class Session
    {
        public required string Id;
        public string? Model;
        public WorkState State;
        public DateTimeOffset Since, LastSeen, LastPrompt;
        public readonly Dictionary<string, Mini> Agents = [];
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Session> _sessions = [];
    private string? _focus;

    /// <summary>Records a hook call. Returns true when it belongs to the session he follows (so he reacts to it).</summary>
    public bool Record(HookCall call, DateTimeOffset now)
    {
        lock (_gate)
        {
            Expire(now);
            if (call.Event == "SessionEnd")
            {
                var wasFocus = _focus == call.SessionId;
                _sessions.Remove(call.SessionId);
                if (wasFocus) _focus = _sessions.Values.MaxBy(s => s.LastSeen)?.Id;
                return wasFocus;
            }

            if (!_sessions.TryGetValue(call.SessionId, out var s))
            {
                s = new Session { Id = call.SessionId, Since = now };
                _sessions[call.SessionId] = s;
            }
            s.LastSeen = now;
            if (call.Model is { Length: > 0 } model) s.Model = model;
            if (call.Event == "UserPromptSubmit")
            {
                s.LastPrompt = now;
                _focus = s.Id;
            }
            // Until you've sent a prompt somewhere (e.g. right after he starts), he follows whatever is busiest now.
            if (_focus is null || _sessions.TryGetValue(_focus, out var f) && f.LastPrompt == default && call.AgentId is null)
                _focus = s.Id;

            if (call.Event is "SubagentStart" or "SubagentStop" || call.AgentId is not null)
            {
                RecordAgent(s, call, now);
                return false; // subagents show as clones, not as his own steps
            }

            var state = StateAfter(call.Event, s.State);
            if (state != s.State)
            {
                s.State = state;
                s.Since = now;
            }
            return s.Id == _focus;
        }
    }

    /// <summary>Sets a session's model if it isn't known yet (from its transcript).</summary>
    public void LearnModel(string sessionId, string model)
    {
        lock (_gate)
        {
            if (_sessions.TryGetValue(sessionId, out var s)) s.Model ??= model;
        }
    }

    public bool NeedsModel(string sessionId)
    {
        lock (_gate) return _sessions.TryGetValue(sessionId, out var s) && s.Model is null;
    }

    public ClaudePresence Presence(DateTimeOffset now)
    {
        lock (_gate)
        {
            Expire(now);
            if (_sessions.Count == 0) return ClaudePresence.None;
            _sessions.TryGetValue(_focus ?? "", out var focus);
            var buddies = _sessions.Values
                .Where(s => s != focus)
                .OrderBy(s => s.Since)
                .Take(MaxBuddies)
                .Select(s => new Mini(s.Id, s.Model, s.State, s.Since))
                .ToArray();
            var clones = focus?.Agents.Values.OrderBy(a => a.Since).Take(MaxClones).ToArray() ?? [];
            return new ClaudePresence(focus?.Model, buddies, clones);
        }
    }

    private static void RecordAgent(Session s, HookCall call, DateTimeOffset now)
    {
        var id = call.AgentId ?? "";
        if (call.Event == "SubagentStop")
        {
            s.Agents.Remove(id);
            return;
        }
        var state = call.Event switch
        {
            "SubagentStart" => WorkState.Thinking,
            "PreToolUse" => WorkState.Working,
            "PostToolUse" => WorkState.Thinking,
            "PostToolUseFailure" => WorkState.Failed,
            _ => s.Agents.TryGetValue(id, out var known) ? known.State : WorkState.Thinking,
        };
        if (!s.Agents.TryGetValue(id, out var agent)) s.Agents[id] = new Mini(id, null, state, now);
        else if (agent.State != state) s.Agents[id] = agent with { State = state, Since = now };
    }

    private static WorkState StateAfter(string evt, WorkState current) => evt switch
    {
        "SessionStart" => WorkState.Idle,
        "UserPromptSubmit" or "PostToolUse" => WorkState.Thinking,
        "PreToolUse" => WorkState.Working,
        "PermissionRequest" => WorkState.Waiting,
        "PostToolUseFailure" or "StopFailure" => WorkState.Failed,
        "Stop" => WorkState.Done,
        _ => current,
    };

    private void Expire(DateTimeOffset now)
    {
        foreach (var id in _sessions.Where(kv => now - kv.Value.LastSeen > Forget).Select(kv => kv.Key).ToArray())
        {
            _sessions.Remove(id);
            if (_focus == id) _focus = null;
        }
        _focus ??= _sessions.Values.MaxBy(s => s.LastPrompt)?.Id;
    }
}
