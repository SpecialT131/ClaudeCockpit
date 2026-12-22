// TestSupport.cs
// Stand: 2026-12-22
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Tests;

/// <summary>Dateien des Repositorys, gefunden über den Ordner der <c>ClaudeCockpit.slnx</c> (Aufsteigen vom
/// Ausgabeordner der Tests).</summary>
internal static class Repository
{
    public static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx"))) return dir.FullName;
        }
        throw new InvalidOperationException($"ClaudeCockpit.slnx nicht gefunden über {AppContext.BaseDirectory}");
    }

    public static string Specification()
    {
        var docs = Path.Combine(Root(), "docs");
        var files = Directory.GetFiles(docs, "*-spezifikation.md");
        if (files.Length != 1)
            Assert.Fail($"Erwartet genau eine Spezifikation „{Path.Combine(docs, "*-spezifikation.md")}“, gefunden {files.Length}: " +
                        (files.Length == 0 ? "keine." : string.Join(", ", files) + "."));
        return files[0];
    }

    /// <summary>Ein Skript <c>scripts/&lt;name&gt;</c> des Repositorys; fehlt es, scheitert der Test mit dem Pfad.</summary>
    public static string Script(string name)
    {
        var path = Path.Combine(Root(), "scripts", name);
        if (!File.Exists(path))
            Assert.Fail($"Skript nicht gefunden: „{path}“.");
        return path;
    }
}

internal sealed class FakeClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);
    public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
}

internal sealed class TempDir : IDisposable
{
    public TempDir() => Directory.CreateDirectory(Root);
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cockpit-tests-" + Guid.NewGuid().ToString("N"));
    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);
    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}

internal static class T
{
    public static HookEvent Hook(string eventName, object payload, DateTimeOffset? at = null)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        return HookEvent.TryParse(eventName, json, at ?? DateTimeOffset.Now)
               ?? throw new InvalidOperationException("Hook-JSON ungültig");
    }

    public static HookEvent Bg(string eventName, object payload, string? jobId = "e111df78", int pid = 44396)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload);
        return HookEvent.TryParse(eventName, json, DateTimeOffset.Now, new HookOrigin(HookOriginKind.Foreign, jobId, pid, false))
               ?? throw new InvalidOperationException("Hook-JSON ungültig");
    }

    /// <summary>Die Sitzungs-Einstellungen des Cockpits mit festen Werten (Port 5000, Token „t“, curl.exe), wie
    /// <c>SettingsMerge.Plan</c> sie bekommt; jeder Aufruf liefert ein neues Objekt.</summary>
    public static JsonObject CockpitSettings() =>
        HookSettingsBuilder.Build(new HookSettingsOptions
        {
            BaseUrl = "http://127.0.0.1:5000",
            Token = "t",
            CurlPath = @"C:\Windows\System32\curl.exe",
        });

    public static string UserText(string text) =>
        JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = text } });

    /// <summary>Modellkennung der Antwortzeilen, wenn ein Test keine eigene angibt.</summary>
    public const string DefaultModel = "claude-test-model-20260101";

    /// <summary>Antwort mit einem Text. <paramref name="effort"/> steht wie bei Claude oben in der Zeile als
    /// <c>effort</c> und <c>perTurnEffort</c>; ohne Angabe fehlen beide Felder.</summary>
    public static string AssistantText(string id, string text, int ctx = 1000, int output = 10,
                                       string model = DefaultModel, string? effort = null) =>
        WithEffort(JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new
            {
                id,
                model,
                role = "assistant",
                content = new object[] { new { type = "text", text } },
                usage = new { input_tokens = 0, cache_read_input_tokens = ctx, cache_creation_input_tokens = 0, output_tokens = output },
            },
        }), effort);

    /// <summary>Antwort mit einem <c>tool_use</c>; Modell und Effort wie bei <see cref="AssistantText"/>.</summary>
    public static string AssistantTool(string id, string toolId, string name, object input, int ctx = 1000, int output = 10,
                                       string model = DefaultModel, string? effort = null) =>
        WithEffort(JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new
            {
                id,
                model,
                role = "assistant",
                content = new object[] { new { type = "tool_use", id = toolId, name, input } },
                usage = new { input_tokens = 0, cache_read_input_tokens = ctx, cache_creation_input_tokens = 0, output_tokens = output },
            },
        }), effort);

    private static string WithEffort(string line, string? effort)
    {
        if (effort is null) return line;
        var node = JsonNode.Parse(line)!.AsObject();
        node["effort"] = effort;
        node["perTurnEffort"] = effort;
        return node.ToJsonString();
    }

    public static string ToolResult(string toolId, string text, bool isError = false) =>
        JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                role = "user",
                content = new object[] { new { type = "tool_result", tool_use_id = toolId, content = text, is_error = isError } },
            },
        });

    /// <summary>Wie <see cref="ToolResult"/>, dazu oben in der Zeile das Feld <c>toolUseResult</c>.</summary>
    public static string ToolResultWith(string toolId, string text, object toolUseResult, bool isError = false) =>
        JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                role = "user",
                content = new object[] { new { type = "tool_result", tool_use_id = toolId, content = text, is_error = isError } },
            },
            toolUseResult,
        });

    /// <summary>Fester Text von Claude im abgelehnten <c>tool_result</c>.</summary>
    public const string RejectedText =
        "The user doesn't want to proceed with this tool use. The tool use was rejected (eg. if it was a file edit, the " +
        "new_string was NOT written to the file). STOP what you are doing and wait for the user to tell you how to proceed.";

    /// <summary>Abgelehnte Freigabe im Protokoll: <c>tool_result</c> mit
    /// <c>is_error</c> und dem festen Text, oben <c>toolUseResult</c> „User rejected tool use“ und <c>toolDenialKind</c>
    /// „user-rejected“.</summary>
    public static string Rejected(string toolUseId) =>
        JsonSerializer.Serialize(new
        {
            type = "user",
            message = new
            {
                role = "user",
                content = new object[] { new { type = "tool_result", content = RejectedText, is_error = true, tool_use_id = toolUseId } },
            },
            toolUseResult = "User rejected tool use",
            toolDenialKind = "user-rejected",
        });

    /// <summary>Abbruchzeile: „[Request interrupted by user for tool use]“ nach einer abgelehnten Freigabe
    /// bzw. „[Request interrupted by user]“ mit <c>interruptedMessageId</c> nach Esc während einer Antwort.</summary>
    public static string Interrupt(bool forToolUse) => forToolUse
        ? JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "text", text = "[Request interrupted by user for tool use]" } } },
        })
        : JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "text", text = "[Request interrupted by user]" } } },
            interruptedMessageId = "msg_interrupted",
        });

    /// <summary>Ausgabe eines lokalen Befehls: Zeile <c>type</c> user mit Text-<c>content</c>
    /// „&lt;local-command-stdout&gt;…&lt;/local-command-stdout&gt;“, z. B. „Set effort level to high (this session
    /// only)“ oder „Set model to `Fable 5.1` for this session only“.</summary>
    public static string LocalCommand(string stdout) =>
        JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = $"<local-command-stdout>{stdout}</local-command-stdout>" },
        });

    /// <summary>Anhang ohne Inhalt, wie ihn Claude beim Wechsel von Ultracode mit dem nächsten Prompt schreibt.</summary>
    public static string Attachment(string attachmentType, string? reminderType = null, bool isSidechain = false) =>
        reminderType is null
            ? JsonSerializer.Serialize(new { isSidechain, attachment = new { type = attachmentType }, type = "attachment" })
            : JsonSerializer.Serialize(new { isSidechain, attachment = new { type = attachmentType, reminderType }, type = "attachment" });

    /// <summary>Eine <c>&lt;task-notification&gt;</c> in der echten Form: je Tag eine
    /// eigene Zeile, Texte maskiert wie bei Claude (<c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>; Anführungszeichen roh).
    /// Ohne <paramref name="result"/> fehlt die Zeile <c>&lt;result&gt;</c> (so 31-mal in den Protokollen).</summary>
    public static string TaskNotification(string taskId, string status = "completed", string toolUseId = "toolu_01",
                                          string? result = null, string? summary = null)
    {
        static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        var lines = new List<string>
        {
            "<task-notification>",
            $"<task-id>{taskId}</task-id>",
            $"<tool-use-id>{toolUseId}</tool-use-id>",
            $@"<output-file>C:\Users\nutzer\AppData\Local\Temp\claude\tasks\{taskId}.output</output-file>",
            $"<status>{status}</status>",
            $"<summary>{Escape(summary ?? $"Agent \"{taskId}\" {status}")}</summary>",
        };
        if (result is not null) lines.Add($"<result>{Escape(result)}</result>");
        lines.Add("</task-notification>");
        return string.Join("\n", lines);
    }

    public static void Append(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
    }


    private static readonly JsonSerializerOptions RawJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Hook <c>PreToolUse</c>/<c>PostToolUse</c> von <c>SendMessage</c>: oben
    /// <c>hook_event_name</c>, <c>session_id</c>, <c>transcript_path</c> nur mit <paramref name="transcriptPath"/>, <c>agent_id</c>/
    /// <c>agent_type</c> nur mit Wert, <c>tool_name</c>, <c>tool_input</c>, <c>tool_use_id</c>, <c>tool_response</c>
    /// nur mit <paramref name="response"/>. <c>tool_input</c> eines Post = <c>{to, summary, message}</c>; eines Pre
    /// zusätzlich <c>type</c> („message“ bei Text, sonst der <c>type</c> des Objekts), <c>recipient</c> = <c>to</c>,
    /// <c>recipient_kind</c> („agent“, wenn <paramref name="to"/> wie eine Agent-Kennung aussieht, sonst „name“) und
    /// <c>content</c> (Text: die ersten 50 Zeichen + „…“; Objekt: dessen <c>reason</c>; bei <c>shutdown_response</c>
    /// kein <c>content</c>, dafür <c>request_id</c>/<c>approve</c> oben in <c>tool_input</c>). <c>summary</c> fehlt
    /// ohne Wert. <paramref name="message"/>: Text oder Objekt (etwa <see cref="ShutdownRequest"/>).
    /// <paramref name="received"/>: Empfangszeit des Hooks (<c>HookEvent.Received</c>); Standard die Uhr des Rechners.
    /// </summary>
    public static HookEvent Send(string eventName, string to, object message, string? summary = null, string? agentId = null,
        string? agentType = null, string toolUseId = "toolu_s1", object? response = null, string session = "sess-1",
        string? transcriptPath = null, DateTimeOffset? received = null)
    {
        var messageNode = JsonSerializer.SerializeToNode(message, RawJson);
        var input = new JsonObject { ["to"] = to };
        if (summary is not null) input["summary"] = summary;
        input["message"] = messageNode;
        if (eventName != "PostToolUse")
        {
            var obj = messageNode as JsonObject;
            var type = obj is null ? "message" : StringOf(obj["type"]);
            if (type is not null) input["type"] = type;
            input["recipient"] = to;
            input["recipient_kind"] = LooksLikeAgentId(to) ? "agent" : "name";
            if (obj is null)
            {
                var text = StringOf(messageNode) ?? messageNode?.ToJsonString(RawJson) ?? "";
                input["content"] = text.Length > 50 ? text[..50] + "…" : text;
            }
            else if (type == "shutdown_response")
            {
                if (obj["request_id"] is { } requestId) input["request_id"] = requestId.DeepClone();
                if (obj["approve"] is { } approve) input["approve"] = approve.DeepClone();
            }
            else if (obj["reason"] is { } reason)
            {
                input["content"] = reason.DeepClone();
            }
        }

        var payload = new JsonObject { ["hook_event_name"] = eventName, ["session_id"] = session };
        if (transcriptPath is not null) payload["transcript_path"] = transcriptPath;
        if (agentId is not null) payload["agent_id"] = agentId;
        if (agentType is not null) payload["agent_type"] = agentType;
        payload["tool_name"] = "SendMessage";
        payload["tool_input"] = input;
        payload["tool_use_id"] = toolUseId;
        if (response is not null) payload["tool_response"] = JsonSerializer.SerializeToNode(response, RawJson);
        return HookEvent.TryParse(eventName, Encoding.UTF8.GetBytes(payload.ToJsonString(RawJson)), received ?? DateTimeOffset.Now)
               ?? throw new InvalidOperationException("Hook-JSON ungültig");
    }

    private static string? StringOf(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Agent-Kennung wie „a85f816def3e3d17f“ oder „a1“ (auch mit „agent-“): „a“ und Hex-Ziffern; Namen wie
    /// „alpha“, „team-lead“, „abeta-…“ nicht.</summary>
    private static bool LooksLikeAgentId(string to)
    {
        var id = to.StartsWith("agent-", StringComparison.Ordinal) ? to["agent-".Length..] : to;
        return id.Length >= 2 && id[0] == 'a' && !id.AsSpan(1).ContainsAnyExcept("0123456789abcdef");
    }

    /// <summary><c>tool_response</c> einer Nachricht an einen Teammate (Abschnitte 3, 4): <c>success</c>, „Message sent to
    /// ‹to›'s inbox“, <c>msg_id</c>, <c>routing</c> (gekürzt wie bei Claude).</summary>
    public static object InboxResponse(string to, string msgId, string sender = "team-lead") => new
    {
        success = true,
        message = $"Message sent to {to}'s inbox",
        msg_id = msgId,
        routing = new { sender, target = "@" + to, targetColor = "blue", summary = "…", content = "…" },
    };

    /// <summary><c>tool_response</c> an einen laufenden Subagenten (Abschnitt 4, S): „Message queued for delivery …“ mit
    /// <c>pin</c>, ohne <c>resumedAgentId</c>.</summary>
    public static object QueuedResponse(string agentId) => new
    {
        success = true,
        message = $"Message queued for delivery to {agentId} at its next tool round. If it finishes first, it is resumed " +
                  "with the message and notifies again, so wait for that notification before resending.",
        pin = new { id = agentId, name = agentId, @ref = "548487" },
    };

    /// <summary><c>tool_response</c> an einen fertigen Subagenten: „Resuming agent ‹erste 7 Zeichen›“,
    /// <c>resumedAgentId</c>, <c>revivedAgentId</c>, <c>pin</c>.</summary>
    public static object ResumedResponse(string agentId) => new
    {
        success = true,
        message = "Resuming agent " + agentId[..Math.Min(7, agentId.Length)],
        resumedAgentId = agentId,
        revivedAgentId = agentId,
        pin = new { id = agentId, name = agentId, @ref = "548487" },
    };

    /// <summary><c>message</c>-Objekt einer Anfrage zum Herunterfahren (Abschnitt 7): <c>{type: "shutdown_request",
    /// reason}</c>.</summary>
    public static object ShutdownRequest(string reason) => new { type = "shutdown_request", reason };

    /// <summary><c>message</c>-Objekt der Antwort eines Teammates (Abschnitt 7): <c>{type: "shutdown_response",
    /// request_id, approve, reason}</c>; <c>approve</c> bzw. <c>reason</c> fehlen bei null.</summary>
    public static object ShutdownResponse(string requestId, bool? approve, string? reason = null)
    {
        var o = new JsonObject { ["type"] = "shutdown_response", ["request_id"] = requestId };
        if (approve is { } a) o["approve"] = a;
        if (reason is not null) o["reason"] = reason;
        return o;
    }

    /// <summary>Anhang <c>queued_command</c> im Protokoll eines laufenden Subagenten (Abschnitt 4, S, Zeile 21):
    /// <c>type</c> „attachment“, <c>attachment {type, prompt, source_uuid, origin {kind}, isMeta, reminderId}</c>,
    /// <c>isSidechain</c>, <c>agentId</c>, <c>timestamp</c> (ohne <c>rendered</c>, das den Hinweis der Sitzung trägt).</summary>
    public static string Queued(string prompt, string timestamp = "2026-10-27T09:45:04.516Z", string originKind = "coordinator") =>
        JsonSerializer.Serialize(new
        {
            isSidechain = true,
            agentId = "a85f816def3e3d17f",
            attachment = new
            {
                type = "queued_command",
                prompt,
                source_uuid = "3f0b8f9e-0000-4000-8000-000000000001",
                origin = new { kind = originKind },
                isMeta = true,
                reminderId = "rem-1",
            },
            type = "attachment",
            uuid = "3f0b8f9e-0000-4000-8000-000000000002",
            timestamp,
        }, RawJson);

    /// <summary>Ein Tag <c>&lt;teammate-message teammate_id="…"[ color="…"][ summary="…"]&gt;\n‹body›\n&lt;/teammate-message&gt;</c>
    /// (Abschnitte 3, 4, 10; Attributfolge wie gemessen). Werte roh eingesetzt – Maskiertes übergibt der Test selbst.</summary>
    public static string TeammateTag(string from, string? summary, string body, string? color = null) =>
        $"<teammate-message teammate_id=\"{from}\"" +
        (color is null ? "" : $" color=\"{color}\"") +
        (summary is null ? "" : $" summary=\"{summary}\"") +
        $">\n{body}\n</teammate-message>";

    /// <summary>Nutzerzeile mit genau einem <see cref="TeammateTag"/> (Protokoll eines Teammates, Abschnitt 4).</summary>
    public static string TeammateMsg(string from, string? summary, string body, string? color = null,
        string timestamp = "2026-10-27T09:47:40.909Z") =>
        UserLine(TeammateTag(from, summary, body, color), timestamp);

    /// <summary>Zeile <c>type</c> „user“ mit <c>message {role: "user", content}</c> (<paramref name="content"/> als Text
    /// oder Array von Blöcken), <c>isSidechain</c>, <c>timestamp</c> und <c>origin {kind}</c> nur mit
    /// <paramref name="originKind"/> (Abschnitte 4, 9).</summary>
    public static string UserLine(object content, string timestamp = "2026-10-27T09:47:40.909Z", string? originKind = null)
    {
        var line = new JsonObject
        {
            ["isSidechain"] = true,
            ["type"] = "user",
            ["message"] = new JsonObject { ["role"] = "user", ["content"] = JsonSerializer.SerializeToNode(content, RawJson) },
        };
        if (originKind is not null) line["origin"] = new JsonObject { ["kind"] = originKind };
        line["timestamp"] = timestamp;
        return line.ToJsonString(RawJson);
    }

    /// <summary>Nachricht des Nutzers über Claudes Agenten-Panel: Nutzerzeile mit <c>origin.kind</c>
    /// „human“, Klartext ohne Tag.</summary>
    public static string Human(string text, string timestamp = "2026-10-27T09:53:50.915Z") =>
        UserLine(text, timestamp, "human");


    private static readonly JsonSerializerOptions RawJsonIndented = new(RawJson) { WriteIndented = true, NewLine = "\n" };

    public const long TeamLeadJoinedMs = 1793094427848;

    public static string TeamConfig(int? pid, params (string Name, string? Color, long JoinedMs)[] teammates) =>
        TeamConfigFor("session-2ccd1790", "2ccd1790-c4cc-4117-b171-ba522a56c8b9", pid, teammates);

    /// <summary>
    /// <c>config.json</c> eines Teams <paramref name="team"/> (zweites oder fremdes Team): <c>name</c>, <c>createdAt</c>,
    /// <c>leadAgentId</c> „team-lead@‹team›“, <c>leadSessionId</c>, <c>leadProcess {pid, pidSpace "RECHNER",
    /// claimedAt}</c> (<c>pid</c> fehlt bei null), <c>members</c> mit <c>team-lead</c> zuerst (<c>agentType</c>
    /// „team-lead“, ohne <c>color</c>, <c>joinedAt</c> = <see cref="TeamLeadJoinedMs"/>) und je Teammate <c>agentId</c>
    /// „‹name›@‹team›“, <c>name</c>, <c>color</c> (fehlt bei null), <c>joinedAt</c>, <c>agentType</c> „general-purpose“,
    /// <c>model</c> „haiku“, <c>prompt</c> „Auftrag“, <c>backendType</c> „in-process“ und die übrigen gemessenen Felder.
    /// </summary>
    public static string TeamConfigFor(string team, string leadSessionId, int? pid,
        params (string Name, string? Color, long JoinedMs)[] teammates)
    {
        var leadProcess = new JsonObject();
        if (pid is { } p) leadProcess["pid"] = p;
        leadProcess["pidSpace"] = "RECHNER";
        leadProcess["claimedAt"] = TeamLeadJoinedMs;

        var members = new JsonArray
        {
            new JsonObject
            {
                ["agentId"] = "team-lead@" + team,
                ["name"] = "team-lead",
                ["agentType"] = "team-lead",
                ["joinedAt"] = TeamLeadJoinedMs,
                ["tmuxPaneId"] = "leader",
                ["cwd"] = @"C:\Users\nutzer\projekt",
                ["subscriptions"] = new JsonArray(),
                ["backendType"] = "in-process",
            },
        };
        foreach (var (name, color, joinedMs) in teammates)
        {
            var member = new JsonObject { ["agentId"] = $"{name}@{team}", ["name"] = name };
            if (color is not null) member["color"] = color;
            member["joinedAt"] = joinedMs;
            member["tmuxPaneId"] = "in-process";
            member["subscriptions"] = new JsonArray();
            member["agentType"] = "general-purpose";
            member["model"] = "haiku";
            member["prompt"] = "Auftrag";
            member["planModeRequired"] = false;
            member["cwd"] = @"C:\Users\nutzer\projekt";
            member["backendType"] = "in-process";
            members.Add(member);
        }

        return new JsonObject
        {
            ["name"] = team,
            ["createdAt"] = TeamLeadJoinedMs,
            ["leadAgentId"] = "team-lead@" + team,
            ["leadSessionId"] = leadSessionId,
            ["leadProcess"] = leadProcess,
            ["members"] = members,
        }.ToJsonString(RawJsonIndented);
    }

    /// <summary>Aufgabendatei <c>tasks\session-‹8›\‹n›.json</c> (Abschnitt 5): <c>{id, subject, description: "…",
    /// status, [owner], blocks, blockedBy}</c>; <c>owner</c> fehlt bei null, fehlende Listen sind leer.</summary>
    public static string TaskJson(string id, string subject, string status, string? owner = null,
        string[]? blocks = null, string[]? blockedBy = null)
    {
        var task = new JsonObject { ["id"] = id, ["subject"] = subject, ["description"] = "…", ["status"] = status };
        if (owner is not null) task["owner"] = owner;
        task["blocks"] = TextArray(blocks);
        task["blockedBy"] = TextArray(blockedBy);
        return task.ToJsonString(RawJsonIndented);
    }

    private static JsonArray TextArray(string[]? values)
    {
        var array = new JsonArray();
        foreach (var v in values ?? []) array.Add(JsonValue.Create(v));
        return array;
    }
}
