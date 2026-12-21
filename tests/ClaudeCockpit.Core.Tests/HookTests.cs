// HookTests.cs
// Stand: 2026-12-21
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class HookEventTests
{
    [Fact]
    public void Felder_werden_gelesen_und_tool_response_als_JSON_String_akzeptiert()
    {
        var e = T.Hook("PostToolUse", new
        {
            hook_event_name = "PostToolUse",
            session_id = "s1",
            tool_name = "Workflow",
            tool_input = new { name = "review" },
            tool_response = "{\"runId\":\"r1\",\"status\":\"async_launched\"}",
        });
        Assert.Equal("PostToolUse", e.EventName);
        Assert.Equal("s1", e.SessionId);
        Assert.Equal("Workflow", e.ToolName);
        Assert.Equal("r1", e.ToolResponse!.Value.GetProperty("runId").GetString());
        Assert.Equal("review", e.ToolInput!.Value.GetProperty("name").GetString());
    }

    [Fact]
    public void effort_und_model_werden_tolerant_gelesen()
    {
        // effort laut Doku hooks ein Objekt mit level (nicht gemessen); Text und Fehlen werden vertragen.
        Assert.Equal("high", T.Hook("PreToolUse", new { effort = new { level = "high" } }).EffortLevel);
        Assert.Equal("medium", T.Hook("Stop", new { effort = "medium" }).EffortLevel);
        Assert.Null(T.Hook("Stop", new { session_id = "s1" }).EffortLevel);
        Assert.Null(T.Hook("Stop", new { effort = new { } }).EffortLevel);
        Assert.Null(T.Hook("Stop", new { effort = new { level = 3 } }).EffortLevel);
        Assert.Null(T.Hook("Stop", new { effort = 3 }).EffortLevel);
        Assert.Null(T.Hook("Stop", new { effort = new[] { "high" } }).EffortLevel);
        Assert.Equal("turbo", T.Hook("Stop", new { effort = new { level = "turbo" } }).EffortLevel);   // prüft der Tracker

        Assert.Equal("claude-opus-5-5", T.Hook("SessionStart", new { source = "startup", model = "claude-opus-5-5" }).Model);
        Assert.Null(T.Hook("SessionStart", new { source = "clear" }).Model);     // kann fehlen (Doku hooks, SessionStart)
    }

    [Fact]
    public void background_tasks_und_Teammate_Felder_werden_tolerant_gelesen()
    {
        var body = Encoding.UTF8.GetBytes("""
            {"hook_event_name":"Stop","session_id":"s1","teammate_name":"alpha","team_name":"session-7e3cff90",
             "background_tasks":[
               {"id":"a1","type":"subagent","status":"running","description":"Suche A","agent_type":"Explore"},
               {"id":"b2","type":"shell","status":"running","command":"npm test"},
               {"id":"t3","type":"teammate","status":"running","extra":{"x":1}},
               {"type":"subagent","status":"running"},
               {"id":5,"type":"subagent"},
               {"id":"  ","type":"subagent"},
               "kein Objekt"
             ]}
            """);
        var e = HookEvent.TryParse("Stop", body, DateTimeOffset.Now)!;
        Assert.Equal(("alpha", "session-7e3cff90"), (e.TeammateName, e.TeamName));
        Assert.Equal(
            new[]
            {
                new BackgroundTask("a1", "subagent", "running", "Suche A", "Explore"),
                new BackgroundTask("b2", "shell", "running", null, null),
                new BackgroundTask("t3", "teammate", "running", null, null),
            },
            e.BackgroundTasks!);

        Assert.Null(T.Hook("Stop", new { session_id = "s1" }).BackgroundTasks);                                  // Feld fehlt
        Assert.Null(T.Hook("Stop", new { session_id = "s1", background_tasks = "a1" }).BackgroundTasks);         // kein Array
        Assert.Empty(T.Hook("Stop", new { session_id = "s1", background_tasks = Array.Empty<object>() }).BackgroundTasks!);   // keine Aufgaben
    }

    [Fact]
    public void Aufgaben_Felder_aus_TaskCreated_und_TaskCompleted()
    {
        var created = T.Hook("TaskCreated", new
        {
            hook_event_name = "TaskCreated", session_id = "s1", task_id = "1", task_subject = "a1 vorbereiten", task_description = "…",
        });
        Assert.Equal(("1", "a1 vorbereiten", "…"), (created.TaskId, created.TaskSubject, created.TaskDescription));

        var completed = T.Hook("TaskCompleted", new
        {
            hook_event_name = "TaskCompleted", session_id = "s1", agent_id = "aalpha-cff203da8f363c22", agent_type = "alpha",
            teammate_name = "alpha", team_name = "session-2ccd1790", task_id = "1", task_subject = "alpha.txt schreiben",
        });
        Assert.Equal(("alpha", "session-2ccd1790", "1", "alpha.txt schreiben", (string?)null),
                     (completed.TeammateName, completed.TeamName, completed.TaskId, completed.TaskSubject, completed.TaskDescription));

        Assert.Equal("3", T.Hook("TaskCompleted", new { task_id = 3 }).TaskId);
        var none = T.Hook("TaskCompleted", new { session_id = "s1" });
        Assert.Equal(((string?)null, (string?)null, (string?)null), (none.TaskId, none.TaskSubject, none.TaskDescription));
    }

    [Fact]
    public void Ungültiges_JSON_liefert_null()
    {
        Assert.Null(HookEvent.TryParse("Stop", Encoding.UTF8.GetBytes("kein json"), DateTimeOffset.Now));
        Assert.Null(HookEvent.TryParse("Stop", Encoding.UTF8.GetBytes("[1,2]"), DateTimeOffset.Now));
    }

    [Fact]
    public void Einsame_Ersatzzeichen_und_ungültiges_UTF8_werden_ersetzt()
    {
        // Claude Code kürzt last_assistant_message; ein halbes Paar kommt als Escape an. Ein
        // ungültiger Name ließ schon das Suchen nach hook_event_name werfen.
        var body = Encoding.UTF8.GetBytes("""{"hook_event_name":"SubagentStop","last_assistant_message":"Ende\ud83d","h\ud800-unbekanntes-feld":0}""");
        var e = HookEvent.TryParse("Stop", body, DateTimeOffset.Now)!;
        Assert.Equal("SubagentStop", e.EventName);
        Assert.Equal("Ende�", e.LastAssistantMessage);

        // Ungültiges UTF-8 (ein Ersatzzeichen als drei Bytes ED A0 80) nimmt der Parser an; GetString warf dann.
        byte[] raw = [.. Encoding.ASCII.GetBytes("{\"message\":\"a"), 0xED, 0xA0, 0x80, .. Encoding.ASCII.GetBytes("b\"}")];
        var bad = HookEvent.TryParse("Stop", raw, DateTimeOffset.Now)!;
        Assert.Equal("a���b", bad.Message);
    }

    // ---- Rohe Array-Längen für den Sitzungswechsel

    [Fact]
    public void Rohe_Länge_unterscheidet_fehlt_und_leer()
    {
        Assert.Null(T.Hook("Stop", new { session_id = "s1" }).BackgroundTasksRawCount);
        Assert.Null(T.Hook("Stop", new { session_id = "s1", background_tasks = "a1" }).BackgroundTasksRawCount);
        Assert.Equal(0, T.Hook("Stop", new { session_id = "s1", background_tasks = Array.Empty<object>() }).BackgroundTasksRawCount);
        Assert.Null(T.Hook("Stop", new { session_id = "s1" }).SessionCronsRawCount);
        Assert.Null(T.Hook("Stop", new { session_id = "s1", session_crons = "a1" }).SessionCronsRawCount);
        Assert.Equal(0, T.Hook("Stop", new { session_id = "s1", session_crons = Array.Empty<object>() }).SessionCronsRawCount);
    }

    [Fact]
    public void Ungültige_Einträge_zählen_roh()
    {
        var e = T.Hook("Stop", new { session_id = "s1", background_tasks = new object[] { 1, new { }, new { id = "b1" } } });
        Assert.Equal(3, e.BackgroundTasksRawCount);
        Assert.Single(e.BackgroundTasks!);
        Assert.Equal(2, T.Hook("Stop", new { session_id = "s1", session_crons = new object[] { 1, "x" } }).SessionCronsRawCount);
    }

    [Fact]
    public void SessionCrons_für_Stufe_6_unverändert()
    {
        var e = T.Hook("Stop", new { session_id = "s1" });
        Assert.NotNull(e.SessionCrons);
        Assert.Empty(e.SessionCrons);
    }
}

public sealed class HookSettingsBuilderTests
{
    /// <summary>Die Sitzungsdatei auf dem echten Weg ohne <c>--settings</c> des Nutzers: <see cref="HookSettingsBuilder.Build"/>
    /// und <see cref="SettingsMerge.Plan"/> (<c>BuildJson</c> ist entfallen).</summary>
    private static JsonElement Build(string? curl = "C:\\Windows\\System32\\curl.exe", bool curlVariables = true)
    {
        var cockpit = HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "geheim", CurlPath = curl, CurlSupportsVariables = curlVariables,
        });
        var json = SettingsMerge.Plan([], cockpit, @"C:\x", _ => throw new InvalidOperationException("darf nicht lesen")).SettingsJson;
        return JsonDocument.Parse(json!).RootElement.GetProperty("hooks");
    }

    [Fact]
    public void Http_Hooks_für_alle_Ereignisse_mit_Token()
    {
        var hooks = Build();
        foreach (var (evt, _) in HookSettingsBuilder.HttpEvents)
        {
            var hook = hooks.GetProperty(evt)[0].GetProperty("hooks")[0];
            Assert.Equal("http", hook.GetProperty("type").GetString());
            Assert.Equal($"http://127.0.0.1:5000/hook/{evt}", hook.GetProperty("url").GetString());
            Assert.Equal("geheim", hook.GetProperty("headers").GetProperty(HookServer.TokenHeader).GetString());
        }
    }

    [Fact]
    public void Hooks_nach_Entwurf_7_1()
    {
        var hooks = Build();
        string[] expected =
        [
            "SessionStart", "PreToolUse", "PostToolUse", "PostToolUseFailure", "PermissionRequest", "SubagentStart",
            "SubagentStop", "UserPromptSubmit", "Notification", "Stop", "StopFailure", "SessionEnd", "TeammateIdle",
            "TaskCreated", "TaskCompleted", "InstructionsLoaded",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), hooks.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        var pre = hooks.GetProperty("PreToolUse");
        Assert.Equal(1, pre.GetArrayLength());
        Assert.Equal("Agent|Task|Workflow|SendMessage", pre[0].GetProperty("matcher").GetString());

        var post = hooks.GetProperty("PostToolUse");
        Assert.Equal(["Agent|Task|Workflow|SendMessage", "Edit|Write|NotebookEdit", "Artifact|ArtifactData|mcp__claude_ai_Claude_Docs__.*|mcp__claude-artifacts__.*"],
                     post.EnumerateArray().Select(g => g.GetProperty("matcher").GetString()));

        Assert.Equal(2, HookSettingsBuilder.PermissionRequestTimeoutSeconds);
        foreach (var evt in hooks.EnumerateObject())
        {
            if (evt.Name is "SessionStart" or "InstructionsLoaded") continue;
            foreach (var group in evt.Value.EnumerateArray())
            {
                if (evt.Name is not ("PreToolUse" or "PostToolUse"))
                    Assert.False(group.TryGetProperty("matcher", out _), $"{evt.Name} hat einen Matcher");
                var hook = Assert.Single(group.GetProperty("hooks").EnumerateArray());
                Assert.Equal("http", hook.GetProperty("type").GetString());
                Assert.Equal(evt.Name == "PermissionRequest" ? 2 : 5, hook.GetProperty("timeout").GetInt32());
            }
        }
    }

    [Fact]
    public void Nie_Worktree_Hooks_und_kein_Read()
    {
        var hooks = Build();
        Assert.False(hooks.TryGetProperty("WorktreeCreate", out _));
        Assert.False(hooks.TryGetProperty("WorktreeRemove", out _));
        foreach (var evt in new[] { "PreToolUse", "PostToolUse" })
        {
            foreach (var group in hooks.GetProperty(evt).EnumerateArray())
            {
                Assert.True(group.TryGetProperty("matcher", out var matcher), $"{evt} ohne Matcher");
                Assert.DoesNotContain("Read", matcher.GetString()!.Split('|'));
            }
        }
    }

    [Fact]   // vierte PostToolUse-Gruppe nur, wenn der Server angehängt ist
    public void Vierte_Gruppe_nur_mit_Server()
    {
        Assert.False(new HookSettingsOptions { BaseUrl = "http://127.0.0.1:5000", Token = "t" }.TasksTools);   // Standard aus

        JsonElement BuildWith(bool tasksTools)
        {
            var cockpit = HookSettingsBuilder.Build(new HookSettingsOptions
            {
                BaseUrl = "http://127.0.0.1:5000", Token = "geheim", CurlPath = @"C:\Windows\System32\curl.exe", TasksTools = tasksTools,
            });
            var json = SettingsMerge.Plan([], cockpit, @"C:\x", _ => throw new InvalidOperationException("darf nicht lesen")).SettingsJson;
            return JsonDocument.Parse(json!).RootElement.GetProperty("hooks").Clone();
        }

        string[] three = ["Agent|Task|Workflow|SendMessage", "Edit|Write|NotebookEdit", "Artifact|ArtifactData|mcp__claude_ai_Claude_Docs__.*|mcp__claude-artifacts__.*"];
        var without = BuildWith(false);
        Assert.Equal(three, without.GetProperty("PostToolUse").EnumerateArray().Select(g => g.GetProperty("matcher").GetString()));

        var with = BuildWith(true);
        var post = with.GetProperty("PostToolUse").EnumerateArray().ToList();
        Assert.Equal([.. three, "mcp__cockpit-aufgaben__.*"], post.Select(g => g.GetProperty("matcher").GetString()));
        Assert.Equal(McpProtocolMatcher, post[3].GetProperty("matcher").GetString());

        // Derselbe HTTP-Hook wie die übrigen PostToolUse-Gruppen (Token, Job-Kopfzeile, 5 s); sonst ändert sich nichts.
        var hook = Assert.Single(post[3].GetProperty("hooks").EnumerateArray());
        Assert.Equal(post[2].GetProperty("hooks")[0].GetRawText(), hook.GetRawText());
        Assert.Equal("http://127.0.0.1:5000/hook/PostToolUse", hook.GetProperty("url").GetString());
        Assert.Equal(5, hook.GetProperty("timeout").GetInt32());
        Assert.Equal(without.EnumerateObject().Select(p => p.Name), with.EnumerateObject().Select(p => p.Name));
        foreach (var evt in without.EnumerateObject().Where(p => p.Name != "PostToolUse"))
            Assert.Equal(evt.Value.GetRawText(), with.GetProperty(evt.Name).GetRawText());
        Assert.Equal(16, HookSettingsBuilder.HttpEvents.Count);   // die statische Liste bleibt; die Gruppe kommt nur mit TasksTools
    }

    private const string McpProtocolMatcher = ClaudeCockpit.Core.Mcp.McpProtocol.HookMatcher;

    [Fact]
    public void SessionStart_nutzt_curl_im_Exec_Format_ohne_Ausgabe()
    {
        var hook = Build().GetProperty("SessionStart")[0].GetProperty("hooks")[0];
        Assert.Equal("command", hook.GetProperty("type").GetString());
        Assert.Equal("C:\\Windows\\System32\\curl.exe", hook.GetProperty("command").GetString());
        var args = hook.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToList();
        Assert.Contains("NUL", args);
        Assert.Contains("@-", args);
        Assert.Equal("http://127.0.0.1:5000/hook/SessionStart", args[^1]);
    }

    [Fact]
    public void Ohne_curl_kein_SessionStart()
    {
        Assert.False(Build(curl: null).TryGetProperty("SessionStart", out _));
    }

    // --- Kopfzeile X-Cockpit-Job ---

    [Fact]
    public void Http_Hooks_tragen_Token_und_Job_Kopfzeile()
    {
        Assert.Equal("X-Cockpit-Job", HookServer.JobHeader);
        Assert.Equal("CLAUDE_JOB_DIR", HookSettingsBuilder.JobEnvVar);
        var count = 0;
        foreach (var evt in Build().EnumerateObject())
        {
            if (evt.Name is "SessionStart" or "InstructionsLoaded") continue;
            foreach (var group in evt.Value.EnumerateArray())
            {
                var hook = Assert.Single(group.GetProperty("hooks").EnumerateArray());
                var headers = hook.GetProperty("headers");
                Assert.Equal([HookServer.TokenHeader, HookServer.JobHeader], headers.EnumerateObject().Select(h => h.Name));
                Assert.Equal("geheim", headers.GetProperty(HookServer.TokenHeader).GetString());
                Assert.Equal("${CLAUDE_JOB_DIR}", headers.GetProperty(HookServer.JobHeader).GetString());
                Assert.Equal(["CLAUDE_JOB_DIR"], hook.GetProperty("allowedEnvVars").EnumerateArray().Select(v => v.GetString()));
                count++;
            }
        }
        Assert.Equal(HookSettingsBuilder.HttpEvents.Count, count);
    }

    private static List<string?> SessionStartArgs(bool curlVariables) =>
        Build(curlVariables: curlVariables).GetProperty("SessionStart")[0].GetProperty("hooks")[0]
            .GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToList();

    [Fact]
    public void SessionStart_curl_setzt_die_Job_Kopfzeile()
    {
        Assert.Equal(
        [
            "-s", "-m", "2", "-o", "NUL", "-X", "POST",
            "-H", "Content-Type: application/json",
            "-H", "X-Cockpit-Token: geheim",
            "--variable", "%CLAUDE_JOB_DIR=",
            "--expand-header", "X-Cockpit-Job: {{CLAUDE_JOB_DIR}}",
            "--data-binary", "@-",
            "http://127.0.0.1:5000/hook/SessionStart",
        ], SessionStartArgs(curlVariables: true));
    }

    [Fact]
    public void SessionStart_curl_ohne_variable_schickt_leere_Kopfzeile()
    {
        var args = SessionStartArgs(curlVariables: false);
        Assert.Equal(
        [
            "-s", "-m", "2", "-o", "NUL", "-X", "POST",
            "-H", "Content-Type: application/json",
            "-H", "X-Cockpit-Token: geheim",
            "-H", "X-Cockpit-Job;",
            "--data-binary", "@-",
            "http://127.0.0.1:5000/hook/SessionStart",
        ], args);
        Assert.DoesNotContain("--variable", args);
        Assert.DoesNotContain("--expand-header", args);
    }

    // --- statusLine und InstructionsLoaded ---

    private static JsonObject BuildNode(string? statusLine, string? curl = "C:\\Windows\\System32\\curl.exe") =>
        HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "geheim", CurlPath = curl, StatusLineCommand = statusLine,
        });

    [Fact]
    public void Build_setzt_statusLine_nur_mit_Befehl()
    {
        Assert.False(BuildNode(null).ContainsKey("statusLine"));

        var with = BuildNode(@"C:\Programme\cockpit-statusline.exe");
        Assert.Equal("statusLine", with.First().Key);   // oben, vor „hooks“
        var sl = with["statusLine"]!.AsObject();
        Assert.Equal(["type", "command"], sl.Select(p => p.Key));
        Assert.Equal("command", sl["type"]!.GetValue<string>());
        Assert.Equal(@"C:\Programme\cockpit-statusline.exe", sl["command"]!.GetValue<string>());
    }

    [Fact]
    public void Build_registriert_InstructionsLoaded_ueber_curl()
    {
        var hook = Build().GetProperty("InstructionsLoaded");
        Assert.Equal(1, hook.GetArrayLength());
        Assert.False(hook[0].TryGetProperty("matcher", out _));
        var h = Assert.Single(hook[0].GetProperty("hooks").EnumerateArray());
        Assert.Equal("command", h.GetProperty("type").GetString());
        Assert.Equal("C:\\Windows\\System32\\curl.exe", h.GetProperty("command").GetString());
        Assert.Equal(5, h.GetProperty("timeout").GetInt32());
        Assert.Equal(
        [
            "-s", "-m", "2", "-o", "NUL", "-X", "POST",
            "-H", "Content-Type: application/json",
            "-H", "X-Cockpit-Token: geheim",
            "--variable", "%CLAUDE_JOB_DIR=",
            "--expand-header", "X-Cockpit-Job: {{CLAUDE_JOB_DIR}}",
            "--data-binary", "@-",
            "http://127.0.0.1:5000/hook/InstructionsLoaded",
        ], h.GetProperty("args").EnumerateArray().Select(a => a.GetString()));

        // Ohne curl 8.3: leere Kopfzeile wie bei SessionStart; ohne curl gar kein Hook.
        var old = Build(curlVariables: false).GetProperty("InstructionsLoaded")[0].GetProperty("hooks")[0]
            .GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToList();
        Assert.Contains("X-Cockpit-Job;", old);
        Assert.DoesNotContain("--variable", old);
        Assert.False(Build(curl: null).TryGetProperty("InstructionsLoaded", out _));
    }

    [Fact]
    public void Standard_ist_curl_mit_variable()
    {
        Assert.True(new HookSettingsOptions { BaseUrl = "http://127.0.0.1:5000", Token = "t" }.CurlSupportsVariables);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("7.88", false)]
    [InlineData("7.88.1", false)]
    [InlineData("8.2.1", false)]
    [InlineData("8.3", true)]          // ohne dritte Stelle (Version(8, 3) < Version(8, 3, 0))
    [InlineData("8.3.0", true)]
    [InlineData("8.21.0", true)]
    [InlineData("9.0.0", true)]
    public void CurlSupportsVariables_ab_8_3(string? version, bool expected)
    {
        Assert.Equal(expected, HookSettingsBuilder.CurlSupportsVariables(version is null ? null : Version.Parse(version)));
    }
}

public sealed class HookServerTests
{
    private static Task<string> SendAsync(int port, string raw) => SendAsync(port, Encoding.UTF8.GetBytes(raw));

    private static async Task<string> SendAsync(int port, byte[] raw)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        var stream = client.GetStream();
        await stream.WriteAsync(raw);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return await reader.ReadToEndAsync();
    }

    /// <summary>POST mit Token; <paramref name="job"/> null = ohne Kopfzeile X-Cockpit-Job (alte Form wie
    /// <c>Send-RtHook</c>), sonst mit diesem Wert (auch leer).</summary>
    private static string Post(string path, string token, string body, string? job = null) =>
        $"POST {path} HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Type: application/json\r\n{HookServer.TokenHeader}: {token}\r\n" +
        (job is null ? "" : $"{HookServer.JobHeader}: {job}\r\n") +
        $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

    /// <summary>Anfrage mit Token „tok“ und rohem Body, mit Content-Length oder chunked (Stücke zu 1 MiB).</summary>
    private static byte[] PostBytes(string route, byte[] body, bool chunked)
    {
        var raw = new MemoryStream();
        raw.Write(Encoding.ASCII.GetBytes($"POST /hook/{route} HTTP/1.1\r\nHost: 127.0.0.1\r\n{HookServer.TokenHeader}: tok\r\n" +
                                          (chunked ? "Transfer-Encoding: chunked\r\n\r\n" : $"Content-Length: {body.Length}\r\n\r\n")));
        if (!chunked)
        {
            raw.Write(body);
            return raw.ToArray();
        }
        const int step = 1024 * 1024;
        for (var pos = 0; pos < body.Length; pos += step)
        {
            var n = Math.Min(step, body.Length - pos);
            raw.Write(Encoding.ASCII.GetBytes($"{n:x}\r\n"));
            raw.Write(body, pos, n);
            raw.Write("\r\n"u8);
        }
        raw.Write("0\r\n\r\n"u8);
        return raw.ToArray();
    }

    /// <summary>JSON-förmiger Body genau der Länge <paramref name="length"/> mit dem Merkwort „GEHEIM“ im Inhalt.</summary>
    private static byte[] LargeBody(int length)
    {
        var body = new byte[length];
        body.AsSpan().Fill((byte)'x');
        "{\"tool_input\":{\"content\":\"GEHEIM"u8.CopyTo(body);
        "\"}}"u8.CopyTo(body.AsSpan(length - 3));
        return body;
    }

    /// <summary>Sammelt die Protokollzeilen des Servers (sie kommen auf fremden Threads).</summary>
    private sealed class LogLines
    {
        private readonly List<string> _lines = [];

        public void Add(string line)
        {
            lock (_lines) _lines.Add(line);
        }

        public string[] Snapshot()
        {
            lock (_lines) return [.. _lines];
        }

        /// <summary>Wartet höchstens 5 s, bis mindestens <paramref name="count"/> Zeilen da sind.</summary>
        public async Task<string[]> WaitForAsync(int count)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (Snapshot().Length < count && DateTime.UtcNow < until) await Task.Delay(10);
            return Snapshot();
        }
    }

    private const string Head = "POST /hook/Stop HTTP/1.1\r\nHost: x\r\n";

    /// <summary>Liest eine rohe Anfrage mit <see cref="HttpMini.ReadRequestAsync"/> aus einem MemoryStream.</summary>
    private static async Task<(HttpMini.Request? Request, MemoryStream Stream)> ReadAsync(string raw, int maxHeader = 1024, int maxBody = 10)
    {
        var stream = new MemoryStream(Encoding.ASCII.GetBytes(raw));
        return (await HttpMini.ReadRequestAsync(stream, maxHeader, maxBody, CancellationToken.None), stream);
    }

    private static string Chunked(params string[] chunks) =>
        "Transfer-Encoding: chunked\r\n\r\n" + string.Concat(chunks.Select(c => $"{c.Length:x}\r\n{c}\r\n")) + "0\r\n\r\n";

    [Fact]
    public async Task Ereignis_mit_Token_wird_angenommen()
    {
        var received = new TaskCompletionSource<HookEvent>();
        await using var server = new HookServer("tok", e => received.TrySetResult(e));
        server.Start();

        var response = await SendAsync(server.Port, Post("/hook/SubagentStart", "tok", "{\"session_id\":\"s\",\"agent_id\":\"ä1\"}"));
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.Contains("Content-Length: 0", response);

        var e = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("SubagentStart", e.EventName);
        Assert.Equal("ä1", e.AgentId);
    }

    [Fact]
    public async Task Falscher_Token_wird_abgewiesen()
    {
        var count = 0;
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref count));
        server.Start();
        var response = await SendAsync(server.Port, Post("/hook/Stop", "falsch", "{}"));
        Assert.StartsWith("HTTP/1.1 403", response);
        await Task.Delay(100);
        Assert.Equal(0, count);
    }

    [Theory]
    [InlineData("Content-Length: 100\r\n")]
    [InlineData("Transfer-Encoding: chunked\r\n")]
    public async Task Falscher_Token_wird_vor_dem_Lesen_des_Bodys_abgewiesen(string bodyHeader)
    {
        await using var server = new HookServer("tok", _ => { });
        server.Start();
        // Nur der Kopf, der angekündigte Body kommt nie: Die Antwort darf nicht auf ihn warten.
        var head = $"POST /hook/Stop HTTP/1.1\r\nHost: x\r\n{HookServer.TokenHeader}: falsch\r\n{bodyHeader}\r\n";
        var response = await SendAsync(server.Port, head).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.StartsWith("HTTP/1.1 403", response);
    }

    [Fact]
    public async Task Chunked_Body_wird_verstanden()
    {
        var received = new TaskCompletionSource<HookEvent>();
        await using var server = new HookServer("tok", e => received.TrySetResult(e));
        server.Start();
        var body = "{\"session_id\":\"chunk\"}";
        var half = body.Length / 2;
        var raw = $"POST /hook/Notification HTTP/1.1\r\n{HookServer.TokenHeader}: tok\r\nTransfer-Encoding: chunked\r\n\r\n" +
                  $"{half:x}\r\n{body[..half]}\r\n{body.Length - half:x}\r\n{body[half..]}\r\n0\r\n\r\n";
        var response = await SendAsync(server.Port, raw);
        Assert.StartsWith("HTTP/1.1 200", response);
        var e = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("chunk", e.SessionId);
    }

    [Fact]
    public async Task Health_ohne_Token()
    {
        await using var server = new HookServer("tok", _ => { });
        server.Start();
        var response = await SendAsync(server.Port, "GET /health HTTP/1.1\r\nHost: x\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.EndsWith("ok", response);
    }

    // --- Grenzen und Protokoll ---

    public static TheoryData<string, long> TooLargeBodies => new()
    {
        { Head + "Content-Length: 11\r\n\r\n0123456789A", 11 },
        { Head + Chunked("012345", "6789A"), 11 },
        { Head + "Content-Length: 100000\r\n\r\n" + new string('x', 100_000), 100_000 },
        { Head + Chunked("012345", new string('x', 100_000), "6789A"), 100_011 },
    };

    [Theory]
    [MemberData(nameof(TooLargeBodies))]
    public async Task Zu_großer_Body_wird_ganz_gelesen_und_verworfen(string raw, long length)
    {
        // Der Leser verwirft einen Body über der Grenze (auch chunked, dort zählt die Summe der
        // Chunk-Größen), liest ihn aber ganz, damit der Server noch 200 antworten kann.
        var (request, stream) = await ReadAsync(raw);

        Assert.NotNull(request);
        Assert.True(request.BodyTooLarge);
        Assert.Empty(request.Body);
        Assert.Equal(length, request.BodyLength);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Theory]
    [InlineData(Head + "Content-Length: 10\r\n\r\n0123456789")]
    [InlineData(Head + "Transfer-Encoding: chunked\r\n\r\n6\r\n012345\r\n4;ext=1\r\n6789\r\n0\r\nX-Trailer: 1\r\n\r\n")]
    public async Task Body_bis_zur_Grenze_wird_gelesen(string raw)
    {
        var (request, _) = await ReadAsync(raw);

        Assert.NotNull(request);
        Assert.False(request.BodyTooLarge);
        Assert.Equal("0123456789", Encoding.ASCII.GetString(request.Body));
        Assert.Equal(10, request.BodyLength);
    }

    [Theory]
    [InlineData("\r\n\r\n")]                                                             // keine Anfragezeile
    [InlineData(Head + "Content-Length: abc\r\n\r\n{}")]                                 // Länge keine Zahl
    [InlineData(Head + "Content-Length: -1\r\n\r\n{}")]
    [InlineData(Head + "Transfer-Encoding: chunked\r\n\r\nzz\r\n{}\r\n0\r\n\r\n")]      // Größe nicht hexadezimal
    [InlineData(Head + "Transfer-Encoding: chunked\r\n\r\n2\r\n{}\r\n")]                 // Ende ohne 0-Chunk
    [InlineData(Head + "Transfer-Encoding: chunked\r\n\r\n2\r\n{}xy\r\n0\r\n\r\n")]      // mehr Daten als angekündigt
    [InlineData(Head + "Transfer-Encoding: chunked\r\n\r\n5\r\n{}")]                     // Daten fehlen
    [InlineData(Head + "Transfer-Encoding: chunked\r\n\r\n2\r\n{}\r\n0\r\n")]            // Ende ohne Leerzeile
    public async Task Kaputte_Anfrage_ist_ungültig(string raw)
    {
        Assert.Null((await ReadAsync(raw)).Request);
    }

    [Fact]
    public async Task Kopf_über_64_KB_wird_abgewiesen()
    {
        // Kam das Kopfende im selben Lesen an, das die Grenze überschritt, galt der Kopf als gültig.
        var big = "POST /hook/Stop HTTP/1.1\r\nX-Big: " + new string('a', 70_000) + "\r\n\r\n";
        Assert.Equal(64 * 1024, HookServer.MaxHeaderBytes);
        Assert.Null((await ReadAsync(big, maxHeader: HookServer.MaxHeaderBytes)).Request);

        // Genau an der Grenze: Kopf einschließlich Leerzeile höchstens maxHeader Byte.
        const string prefix = "GET /x HTTP/1.1\r\nX: "; // 20 Zeichen, mit "\r\n\r\n" am Ende 24
        Assert.NotNull((await ReadAsync(prefix + new string('a', 76) + "\r\n\r\n", maxHeader: 100)).Request);
        Assert.Null((await ReadAsync(prefix + new string('a', 77) + "\r\n\r\n", maxHeader: 100)).Request);

        // Am Server: 400 oder – bricht er vor dem Kopfende ab und schließt mit ungelesenen Daten – eine
        // zurückgesetzte Verbindung; in keinem Fall ein Ereignis.
        var count = 0;
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref count));
        server.Start();
        var raw = $"POST /hook/Stop HTTP/1.1\r\n{HookServer.TokenHeader}: tok\r\nX-Big: {new string('a', 70_000)}\r\n" +
                  "Content-Length: 2\r\n\r\n{}";
        string? response;
        try { response = await SendAsync(server.Port, raw); }
        catch (IOException) { response = null; }

        if (response is not null) Assert.StartsWith("HTTP/1.1 400", response);
        await Task.Delay(100);
        Assert.Equal(0, count);
        Assert.Equal(0, server.Received);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Zu_großer_Body_ergibt_200_ohne_Ereignis(bool chunked)
    {
        // Jede Antwort außer 2xx zeigt Claude als „hook error“ im Verlauf. Ins
        // Protokoll kommen nur Ereignisname und Größe.
        var count = 0;
        var log = new LogLines();
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref count), log.Add);
        server.Start();
        var before = log.Snapshot().Length;

        var response = await SendAsync(server.Port, PostBytes("PostToolUse", LargeBody(HookServer.MaxBodyBytes + 1), chunked));

        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.Contains("Content-Length: 0", response);
        var line = Assert.Single((await log.WaitForAsync(before + 1)).Skip(before));
        Assert.Contains("PostToolUse", line);
        Assert.Contains((HookServer.MaxBodyBytes + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), line);
        Assert.DoesNotContain("GEHEIM", line);
        Assert.Equal(0, count);
        Assert.Equal(0, server.Received);
    }

    [Fact]
    public async Task Großer_Body_wird_angenommen()
    {
        // Edit und Write schicken ganze Dateiinhalte.
        var received = new TaskCompletionSource<HookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", e => received.TrySetResult(e));
        server.Start();
        var content = new string('x', 3 * 1024 * 1024);
        var body = JsonSerializer.Serialize(new { session_id = "s", tool_name = "Write", tool_input = new { file_path = @"C:\a.txt", content } });

        var response = await SendAsync(server.Port, Post("/hook/PostToolUse", "tok", body));

        Assert.StartsWith("HTTP/1.1 200", response);
        var e = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("PostToolUse", e.EventName);
        Assert.Equal(content.Length, e.ToolInput!.Value.GetProperty("content").GetString()!.Length);
        Assert.Equal(1, server.Received);
    }

    [Fact]
    public async Task Protokoll_nennt_nie_Inhalte()
    {
        var log = new LogLines();
        await using var server = new HookServer("tok",
            e => { if (e.Prompt == "GEHEIM") throw new InvalidOperationException("GEHEIM"); }, log.Add);
        server.Start();
        var before = log.Snapshot().Length; // Die Startzeile nennt kein Ereignis.

        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, Post("/hook/UserPromptSubmit", "tok", "{\"prompt\":\"GEHEIM\"}")));
        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, Post("/hook/Notification", "tok", "GEHEIM kein json")));
        var lines = (await log.WaitForAsync(before + 2)).Skip(before).ToList();

        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.DoesNotContain("GEHEIM", l));
        Assert.Contains(lines, l => l.Contains("UserPromptSubmit") && l.Contains(nameof(InvalidOperationException)));
        Assert.Contains(lines, l => l.Contains("Notification") && l.Contains("16 Bytes"));
    }

    // --- POST /statusline (Eingabe der Statuszeile) ---

    private static string StatuslineBody => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "statusline", "nach-antwort.json"));

    [Fact]
    public async Task Statusline_antwortet_200_leer_und_meldet()
    {
        var reports = new TaskCompletionSource<StatusLineReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        HookConnection? probed = null;
        var events = 0;
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref events), probe: c =>
        {
            probed = c;
            return new HookProbeResult(HookPeer.Unknown);
        }, onStatusLine: r => reports.TrySetResult(r));
        server.Start();
        var response = await SendAsync(server.Port, Post("/statusline", "tok", StatuslineBody));
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.Contains("Content-Length: 0", response);
        var report = await reports.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("sess-1", report.SessionId);
        Assert.Equal("statusline", probed!.Value.Route);
        Assert.Equal(0, events);
    }

    [Fact]
    public async Task Statusline_ohne_Token_403()
    {
        var count = 0;
        await using var server = new HookServer("tok", _ => { }, onStatusLine: _ => Interlocked.Increment(ref count));
        server.Start();
        var response = await SendAsync(server.Port, Post("/statusline", "falsch", StatuslineBody));
        Assert.StartsWith("HTTP/1.1 403", response);
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task Statusline_meldet_Job_Kopfzeile_als_fremd()
    {
        var reports = new TaskCompletionSource<StatusLineReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", _ => { }, onStatusLine: r => reports.TrySetResult(r),
            probe: _ => new HookProbeResult(new HookPeer(4711, false)));
        server.Start();
        var response = await SendAsync(server.Port, Post("/statusline", "tok", StatuslineBody, job: @"C:\x\.claude\jobs\e111df78"));
        Assert.StartsWith("HTTP/1.1 200", response);
        var report = await reports.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(report.Origin.IsForeign);
        Assert.Equal("e111df78", report.Origin.JobId);
    }

    [Fact]
    public async Task Statusline_zu_grosser_Body_200_leer_ohne_Probe()
    {
        var probes = 0;
        var reports = 0;
        await using var server = new HookServer("tok", _ => { }, probe: _ => { probes++; return new HookProbeResult(HookPeer.Unknown); },
            onStatusLine: _ => reports++);
        server.Start();
        var response = await SendAsync(server.Port, Post("/statusline", "tok", new string(' ', HookServer.MaxBodyBytes + 1)));
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.Contains("Content-Length: 0", response);
        Assert.Equal(0, probes);
        Assert.Equal(0, reports);
    }

    [Fact]
    public async Task Statusline_GET_404_ohne_Probe()
    {
        var probes = 0;
        await using var server = new HookServer("tok", _ => { }, probe: _ => { probes++; return new HookProbeResult(HookPeer.Unknown); });
        server.Start();
        var response = await SendAsync(server.Port, $"GET /statusline HTTP/1.1\r\nHost: x\r\n{HookServer.TokenHeader}: tok\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 404", response);
        Assert.Equal(0, probes);
    }

    [Fact]
    public async Task Statusline_ohne_Empfaenger_und_mit_werfendem_Empfaenger_antwortet_200()
    {
        await using var none = new HookServer("tok", _ => { });
        none.Start();
        Assert.StartsWith("HTTP/1.1 200", await SendAsync(none.Port, Post("/statusline", "tok", StatuslineBody)));

        var log = new List<string>();
        var thrown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var throwing = new HookServer("tok", _ => { },
            line => { lock (log) log.Add(line); if (line.Contains("Fehler bei Verarbeitung")) thrown.TrySetResult(); },
            onStatusLine: _ => throw new InvalidOperationException("GEHEIM"));
        throwing.Start();
        Assert.StartsWith("HTTP/1.1 200", await SendAsync(throwing.Port, Post("/statusline", "tok", StatuslineBody)));
        await thrown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        lock (log) Assert.DoesNotContain(log, l => l.Contains("GEHEIM"));
    }

    [Fact]
    public async Task Statusline_200_kommt_vor_dem_Aufruf_des_Empfaengers()
    {
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", _ => { },
            onStatusLine: _ => { entered.TrySetResult(); release.Wait(TimeSpan.FromSeconds(10)); });
        server.Start();
        try
        {
            using var answered = new ManualResetEventSlim();
            var response = await SendAndReadHeadAsync(server.Port, Post("/statusline", "tok", StatuslineBody), answered)
                .WaitAsync(TimeSpan.FromSeconds(5));
            Assert.StartsWith("HTTP/1.1 200", response);   // der Empfänger blockiert noch oder läuft gleich an
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task Statusline_meldet_auch_wenn_die_200_nicht_mehr_ankommt()
    {
        // Ohne Nutzerbefehl wartet der Weiterleiter höchstens FinalWait (300 ms) auf die 200 und endet dann. Eine ganz gelesene Statuszeile gilt trotzdem als
        // angekommen: Die Werte der Balken bleiben so frisch (seit 2026-11-30). Hier ist der Absender fort, bevor der
        // Server antwortet (RST statt FIN), das Senden der 200 scheitert.
        using var probed = new ManualResetEventSlim();
        using var gone = new ManualResetEventSlim();
        var reports = new TaskCompletionSource<StatusLineReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new List<string>();
        await using var server = new HookServer("tok", _ => { }, line => { lock (log) log.Add(line); }, probe: _ =>
        {
            probed.Set();
            gone.Wait(TimeSpan.FromSeconds(10));
            return new HookProbeResult(new HookPeer(4242, true));
        }, onStatusLine: r => reports.TrySetResult(r));
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", server.Port);
            await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(Post("/statusline", "tok", StatuslineBody, job: "")));
            Assert.True(probed.Wait(TimeSpan.FromSeconds(5)), "keine Probe");
            client.Client.Close(0);   // Zeitgrenze 0: abbrechend schließen (RST), wie beim Ende des Weiterleiters
        }
        gone.Set();

        var report = await reports.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("sess-1", report.SessionId);
        Assert.Equal(HookOriginKind.Own, report.Origin.Kind);
    }

    [Fact]
    public async Task Hook_wird_weiter_verworfen_wenn_die_200_nicht_mehr_ankommt()
    {
        // Gegenstück zum Test davor: gleicher Ablauf an /hook/Stop, das Ereignis geht nicht weiter.
        using var probed = new ManualResetEventSlim();
        using var gone = new ManualResetEventSlim();
        var events = 0;
        var log = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref events), line => { lock (log) log.Add(line); },
            probe: _ =>
            {
                probed.Set();
                gone.Wait(TimeSpan.FromSeconds(10));
                return new HookProbeResult(new HookPeer(4242, true), Warning: "Probe fertig");
            }, warn: _ => done.TrySetResult());
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync("127.0.0.1", server.Port);
            await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(Post("/hook/Stop", "tok", "{\"session_id\":\"s\"}", job: "")));
            Assert.True(probed.Wait(TimeSpan.FromSeconds(5)), "keine Probe");
            client.Client.Close(0);
        }
        gone.Set();

        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));   // die Warnung schreibt der Server nach dem Sendeversuch
        await Task.Delay(200);
        Assert.Equal(0, events);
        Assert.Equal(0, server.Received);
    }

    [Fact]
    public async Task Statusline_Received_ist_die_Ankunft_vor_Probe_und_Antwort()
    {
        // Eine Statuszeile, deren Probe lange dauert, darf nicht mit
        // einem späteren Zeitpunkt gemeldet werden als eine, die nach ihr ankam (UsageState vergleicht Received).
        var arrival = new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);
        var probedAt = 0;
        var reports = new TaskCompletionSource<StatusLineReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", _ => { },
            clock: () => Volatile.Read(ref probedAt) == 0 ? arrival : arrival.AddSeconds(5),
            probe: _ => { Volatile.Write(ref probedAt, 1); return new HookProbeResult(HookPeer.Unknown); },
            onStatusLine: r => reports.TrySetResult(r));
        server.Start();

        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, Post("/statusline", "tok", StatuslineBody)));
        Assert.Equal(arrival, (await reports.Task.WaitAsync(TimeSpan.FromSeconds(5))).Received);
    }

    // --- Absender je Hook ---

    [Fact]
    public async Task Probe_bekommt_Quellport_Port_und_Route_vor_der_Antwort()
    {
        using var gate = new ManualResetEventSlim();
        var probed = new TaskCompletionSource<HookConnection>(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new TaskCompletionSource<HookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", e => received.TrySetResult(e), probe: c =>
        {
            probed.TrySetResult(c);
            gate.Wait(TimeSpan.FromSeconds(10));
            return new HookProbeResult(HookPeer.Unknown);
        });
        server.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync("127.0.0.1", server.Port);
            var localPort = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(Post("/hook/Stop", "tok", "{\"session_id\":\"s\"}", job: "")));

            var connection = await probed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(300);
            Assert.Equal(0, client.Available);            // die Probe hält die Antwort auf
            Assert.False(received.Task.IsCompleted);      // und das Ereignis

            gate.Set();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            var response = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.StartsWith("HTTP/1.1 200", response);
            Assert.Contains("Content-Length: 0", response);
            Assert.Equal(new HookConnection(localPort, server.Port, "Stop"), connection);
            Assert.Equal("s", (await received.Task.WaitAsync(TimeSpan.FromSeconds(5))).SessionId);
        }
        finally { gate.Set(); }
    }

    [Fact]
    public async Task Absender_aus_Kopfzeile_und_Probe()
    {
        var received = new TaskCompletionSource<HookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var server = new HookServer("tok", e => received.TrySetResult(e), probe: _ =>
        {
            Interlocked.Increment(ref calls);
            return new HookProbeResult(new HookPeer(4711, false));
        });
        server.Start();

        var response = await SendAsync(server.Port, Post("/hook/SessionStart", "tok", "{\"source\":\"fork\"}", job: @"C:\x\.claude\jobs\e111df78"));

        Assert.StartsWith("HTTP/1.1 200", response);
        var e = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, "e111df78", 4711, false), e.Origin);
        Assert.True(e.Origin.IsForeign);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Werfende_Probe_aendert_die_Antwort_nicht()
    {
        var received = new TaskCompletionSource<HookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new LogLines();
        await using var server = new HookServer("tok", e => received.TrySetResult(e), log.Add,
            probe: _ => throw new InvalidOperationException("GEHEIM"));
        server.Start();

        var response = await SendAsync(server.Port, Post("/hook/Stop", "tok", "{\"session_id\":\"s\"}", job: ""));

        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.Contains("Content-Length: 0", response);
        var e = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(HookOrigin.Own, e.Origin);        // nur aus der Kopfzeile: leer → eigen
        var lines = await log.WaitForAsync(2);         // „lauscht …“ und die Zeile nach der 200
        Assert.Single(lines, l => l == "HookServer: Absenderprobe fehlgeschlagen (InvalidOperationException).");
        Assert.All(lines, l => Assert.DoesNotContain("GEHEIM", l));
        Assert.Equal(1, server.Received);

        // Mit gesetzter Kopfzeile entscheidet sie allein: fremd mit Kurzkennung, ohne Prozess.
        var second = new TaskCompletionSource<HookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server2 = new HookServer("tok", e2 => second.TrySetResult(e2), probe: _ => throw new InvalidOperationException());
        server2.Start();
        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server2.Port, Post("/hook/Stop", "tok", "{}", job: "/x/jobs/ab12cd34")));
        Assert.Equal(new HookOrigin(HookOriginKind.Foreign, "ab12cd34", null, false), (await second.Task.WaitAsync(TimeSpan.FromSeconds(5))).Origin);
    }

    [Fact]
    public async Task Scheiternde_Probe_wird_gedrosselt_protokolliert()
    {
        // Wie FailureLogGate an anderen Stellen: die ersten 3, danach jede 100. (mit Zählung); jeder Hook bekommt 200.
        var log = new LogLines();
        var events = 0;
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref events), log.Add,
            probe: _ => throw new InvalidOperationException("GEHEIM"));
        server.Start();

        for (var i = 0; i < 100; i++)
            Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, Post("/hook/Stop", "tok", "{}", job: "")));

        // „lauscht …“ und 4 Zeilen; die letzte kommt erst nach der 200.
        var lines = (await log.WaitForAsync(5)).Where(l => l.Contains("Absenderprobe", StringComparison.Ordinal)).ToList();
        Assert.Equal(
        [
            "HookServer: Absenderprobe fehlgeschlagen (InvalidOperationException).",
            "HookServer: Absenderprobe fehlgeschlagen (InvalidOperationException; 2. Fehler).",
            "HookServer: Absenderprobe fehlgeschlagen (InvalidOperationException; 3. Fehler).",
            "HookServer: Absenderprobe fehlgeschlagen (InvalidOperationException; 100. Fehler).",
        ], lines);
        var until = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref events) < 100 && DateTime.UtcNow < until) await Task.Delay(10);
        Assert.Equal(100, Volatile.Read(ref events));
    }

    // --- Protokoll der Probe erst nach der 200 (zwischen Body und Antwort keine Dateien) ---

    [Fact]
    public async Task Protokoll_der_werfenden_Probe_kommt_erst_nach_der_Antwort()
    {
        // Das Protokoll wartet bis 2 s auf die Antwort beim Client: Schriebe der Server vor der 200, käme sie erst danach.
        using var answered = new ManualResetEventSlim();
        var seen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", _ => { }, line =>
        {
            if (line.Contains("Absenderprobe", StringComparison.Ordinal)) seen.TrySetResult(answered.Wait(TimeSpan.FromSeconds(2)));
        }, probe: _ => throw new InvalidOperationException());
        server.Start();

        var head = await SendAndReadHeadAsync(server.Port, Post("/hook/Stop", "tok", "{}", job: ""), answered);

        Assert.StartsWith("HTTP/1.1 200", head);
        Assert.True(await seen.Task.WaitAsync(TimeSpan.FromSeconds(10)), "Protokollzeile vor der Antwort geschrieben");
    }

    [Fact]
    public async Task Warnung_der_langsamen_Probe_kommt_erst_nach_der_Antwort()
    {
        // Wie HookPeerProbe über 50 ms: Die Probe gibt die Warnung zurück, der Server schreibt sie nach der 200 an warn.
        using var answered = new ManualResetEventSlim();
        var warned = new TaskCompletionSource<(string Line, bool Answered)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new LogLines();
        await using var server = new HookServer("tok", _ => { }, log.Add, probe: _ =>
        {
            Thread.Sleep(60);
            return new HookProbeResult(HookPeer.Unknown, "Absenderprobe dauerte 60 ms.");
        }, warn: line => warned.TrySetResult((line, answered.Wait(TimeSpan.FromSeconds(2)))));
        server.Start();

        var head = await SendAndReadHeadAsync(server.Port, Post("/hook/Stop", "tok", "{}", job: ""), answered);

        Assert.StartsWith("HTTP/1.1 200", head);
        var (line, afterAnswer) = await warned.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Absenderprobe dauerte 60 ms.", line);   // Text unverändert, an warn statt an log
        Assert.True(afterAnswer, "Warnung vor der Antwort geschrieben");
        Assert.DoesNotContain(log.Snapshot(), l => l.Contains("Absenderprobe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Warnung_ohne_eigenes_Ziel_geht_an_log()
    {
        var log = new LogLines();
        await using var server = new HookServer("tok", _ => { }, log.Add,
            probe: _ => new HookProbeResult(HookPeer.Unknown, "Absenderprobe dauerte 60 ms."));
        server.Start();

        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, Post("/hook/Stop", "tok", "{}", job: "")));

        Assert.Contains("Absenderprobe dauerte 60 ms.", await log.WaitForAsync(2));
    }

    /// <summary>Sendet <paramref name="raw"/>, liest nur den Kopf der Antwort (bis zur Leerzeile; die 200 hat keinen
    /// Body) und setzt dann <paramref name="answered"/> – noch bevor der Server die Verbindung schließt.</summary>
    private static async Task<string> SendAndReadHeadAsync(int port, string raw, ManualResetEventSlim answered)
    {
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(raw));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var head = new StringBuilder();
        var buffer = new byte[1024];
        while (!head.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var n = await stream.ReadAsync(buffer, timeout.Token);
            if (n == 0) break;
            head.Append(Encoding.ASCII.GetString(buffer, 0, n));
        }
        answered.Set();
        return head.ToString();
    }

    [Fact]
    public async Task Ohne_Probe_und_ohne_Kopfzeile_eigen()
    {
        var received = new TaskCompletionSource<HookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new HookServer("tok", e => received.TrySetResult(e));
        server.Start();

        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, Post("/hook/Stop", "tok", "{\"session_id\":\"s\"}")));

        Assert.Equal(HookOrigin.Own, (await received.Task.WaitAsync(TimeSpan.FromSeconds(5))).Origin);
    }

    [Fact]
    public async Task Falsches_Token_fragt_die_Probe_nicht()
    {
        var calls = 0;
        var events = 0;
        await using var server = new HookServer("tok", _ => Interlocked.Increment(ref events), probe: _ =>
        {
            Interlocked.Increment(ref calls);
            return new HookProbeResult(HookPeer.Unknown);
        });
        server.Start();

        Assert.StartsWith("HTTP/1.1 403", await SendAsync(server.Port, Post("/hook/Stop", "falsch", "{}", job: "")));
        Assert.StartsWith("HTTP/1.1 404", await SendAsync(server.Port, Post("/kein/hook", "tok", "{}", job: "")));
        Assert.StartsWith("HTTP/1.1 200", await SendAsync(server.Port, "GET /health HTTP/1.1\r\nHost: x\r\n\r\n"));
        await Task.Delay(100);
        Assert.Equal(0, calls);
        Assert.Equal(0, events);
    }

    [Fact]
    public async Task Zu_grosser_Body_fragt_die_Probe_nicht()
    {
        var calls = 0;
        await using var server = new HookServer("tok", _ => { }, probe: _ =>
        {
            Interlocked.Increment(ref calls);
            return new HookProbeResult(HookPeer.Unknown);
        });
        server.Start();

        var response = await SendAsync(server.Port, PostBytes("PostToolUse", LargeBody(HookServer.MaxBodyBytes + 1), chunked: false));

        Assert.StartsWith("HTTP/1.1 200", response);
        await Task.Delay(100);
        Assert.Equal(0, calls);
    }

    // --- viewMode „focus“ nur mit FocusView ---

    [Fact]
    public void Build_setzt_viewMode_nur_mit_FocusView()
    {
        var without = HookSettingsBuilder.Build(new HookSettingsOptions { BaseUrl = "http://127.0.0.1:5000", Token = "t" });
        Assert.Equal(["hooks"], without.Select(p => p.Key));   // genau die heutigen Schlüssel, kein viewMode

        var with = HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000", Token = "t", StatusLineCommand = "x.exe", FocusView = true,
        });
        Assert.Equal("focus", with["viewMode"]!.GetValue<string>());
        Assert.Equivalent(new[] { "statusLine", "hooks", "viewMode" }, with.Select(p => p.Key).ToArray());
        Assert.False(new HookSettingsOptions { BaseUrl = "b", Token = "t" }.FocusView);   // Standard aus
    }

    [Fact]
    public void HookSettingsBuilder_schreibt_auf_oberster_Ebene_nur_hooks_statusLine_und_viewMode()
    {
        var text = File.ReadAllText(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.Core", "Hooks", "HookSettingsBuilder.cs"));
        var keys = System.Text.RegularExpressions.Regex.Matches(text, @"\bsettings\[""(\w+)""\]")
            .Select(m => m.Groups[1].Value).Distinct().Order().ToList();
        Assert.Equal(["hooks", "statusLine", "viewMode"], keys);
    }

    // --- Hooks der Übergabe-Routine (Regel (7)) ---

    private const string HandoverExe = @"C:\Cockpit\cockpit-handover.exe";
    private const string HandoverRoutine = @"C:\S\0f\routine.json";

    private static HookSettingsOptions GoldenOptions() => new()
    {
        BaseUrl = "http://127.0.0.1:5000", Token = "geheim", CurlPath = @"C:\Windows\System32\curl.exe", CurlSupportsVariables = true,
        StatusLineCommand = @"C:\P\cockpit-statusline.exe", TasksTools = true, FocusView = true,
    };

    [Fact]
    public void Ohne_Handover_byte_gleich()
    {
        var golden = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Daten", "hooks-ohne-routine.json"));
        Assert.Null(GoldenOptions().Handover);
        Assert.Equal(golden, HookSettingsBuilder.Build(GoldenOptions()).ToJsonString());
    }

    private static JsonObject BuildWithHandover(HookSettingsOptions? o = null) =>
        HookSettingsBuilder.Build((o ?? GoldenOptions()) with { Handover = new HandoverHook(HandoverExe, HandoverRoutine) });

    private static JsonObject LastGroup(JsonObject settings, string evt) =>
        (JsonObject)((JsonArray)settings["hooks"]![evt]!).Last()!;

    [Fact]
    public void Handover_drei_Gruppen_Exec_Form()
    {
        var settings = BuildWithHandover();
        var start = LastGroup(settings, "SessionStart");
        Assert.Equal("startup|clear|compact", start["matcher"]!.GetValue<string>());
        var hook = (JsonObject)Assert.Single((JsonArray)start["hooks"]!)!;
        Assert.Equal("command", hook["type"]!.GetValue<string>());
        Assert.Equal(HandoverExe, hook["command"]!.GetValue<string>());
        Assert.Equal([HandoverRoutine], ((JsonArray)hook["args"]!).Select(a => a!.GetValue<string>()));
        Assert.Equal(5, hook["timeout"]!.GetValue<int>());
        foreach (var evt in new[] { "UserPromptSubmit", "PostToolUse" })
        {
            var group = LastGroup(settings, evt);
            Assert.False(group.ContainsKey("matcher"), evt);
            var h = (JsonObject)Assert.Single((JsonArray)group["hooks"]!)!;
            Assert.Equal(HandoverExe, h["command"]!.GetValue<string>());
        }
        foreach (var (evt, value) in (JsonObject)settings["hooks"]!)
        {
            var mentions = value!.ToJsonString().Contains("cockpit-handover", StringComparison.Ordinal);
            Assert.Equal(evt is "SessionStart" or "UserPromptSubmit" or "PostToolUse", mentions);
        }
    }

    [Fact]
    public void Handover_nach_allen_Cockpit_Gruppen()
    {
        var plain = HookSettingsBuilder.Build(GoldenOptions());
        var with = BuildWithHandover();
        foreach (var evt in new[] { "SessionStart", "UserPromptSubmit", "PostToolUse" })
        {
            var before = (JsonArray)plain["hooks"]![evt]!;
            var after = (JsonArray)with["hooks"]![evt]!;
            Assert.Equal(before.Count + 1, after.Count);
            for (var i = 0; i < before.Count; i++)
                Assert.Equal(before[i]!.ToJsonString(), after[i]!.ToJsonString());
            Assert.Contains("cockpit-handover", after[^1]!.ToJsonString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Handover_ohne_curl_eigene_SessionStart_Gruppe()
    {
        var without = GoldenOptions() with { CurlPath = null };
        var start = (JsonArray)BuildWithHandover(without)["hooks"]!["SessionStart"]!;
        var group = (JsonObject)Assert.Single(start)!;
        Assert.Equal("startup|clear|compact", group["matcher"]!.GetValue<string>());
        Assert.False(((JsonObject)HookSettingsBuilder.Build(without)["hooks"]!).ContainsKey("SessionStart"));
    }
}
