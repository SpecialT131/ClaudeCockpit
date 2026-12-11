// HookEvent.cs – ein empfangenes Hook-Ereignis von Claude Code (JSON-Eingabe des Hooks)
// Zweck: Typisierter Zugriff auf die dokumentierten Felder; Rohdaten bleiben erhalten.
// Stand: 2026-12-10
using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Hooks;

public sealed class HookEvent
{
    public HookEvent(string eventName, JsonElement payload, DateTimeOffset received, HookOrigin? origin = null)
    {
        Payload = payload;
        Received = received;
        Origin = origin ?? HookOrigin.Own;
        var fromPayload = payload.Str("hook_event_name");
        EventName = string.IsNullOrEmpty(fromPayload) ? eventName : fromPayload;
    }

    /// <summary>Name des Ereignisses, z. B. „SubagentStart“.</summary>
    public string EventName { get; }
    public JsonElement Payload { get; }
    public DateTimeOffset Received { get; }

    /// <summary>Absender (Hauptsitzung oder Hintergrund-Sitzung) aus Kopfzeile und Absenderprobe des HookServers;
    /// <see cref="HookOrigin.Own"/>, wenn der Aufrufer keinen angibt.</summary>
    public HookOrigin Origin { get; }

    // Gemeinsame Felder
    public string? SessionId => Payload.Str("session_id");
    public string? TranscriptPath => Payload.Str("transcript_path");
    public string? Cwd => Payload.Str("cwd");
    public string? PermissionMode => Payload.Str("permission_mode");

    /// <summary>
    /// Effort-Stufe aus <c>effort</c>: laut Doku <i>hooks</i> ein Objekt mit <c>level</c> (<c>low</c> … <c>max</c>),
    /// nur bei Ereignissen im Werkzeugkontext und Modellen mit Effort; nicht gemessen. Vertragen
    /// wird auch ein Text. Nur JSON-Texte zählen (ersetzend gelesen); fehlend, leer oder andere Form → null. Der Wert
    /// wird nicht geprüft – nur bekannte Stufen übernimmt der Tracker (<c>EffortSignal.IsLevel</c>).
    /// </summary>
    public string? EffortLevel
    {
        get
        {
            if (!Payload.TryGet("effort", out var effort)) return null;
            var level = effort.ValueKind switch
            {
                JsonValueKind.Object => effort.TryGet("level", out var l) ? l.GetStringOrReplacement() : null,
                JsonValueKind.String => effort.GetStringOrReplacement(),
                _ => null,
            };
            return string.IsNullOrEmpty(level) ? null : level;
        }
    }

    /// <summary>Modellkennung aus <c>model</c> (laut Doku <i>hooks</i> nur bei <c>SessionStart</c>; kann fehlen, etwa
    /// nach <c>/clear</c>).</summary>
    public string? Model => Payload.Str("model");

    // Subagenten / Teammates
    public string? AgentId => Payload.Str("agent_id");
    public string? AgentType => Payload.Str("agent_type");
    public string? AgentTranscriptPath => Payload.Str("agent_transcript_path");
    public string? LastAssistantMessage => Payload.Str("last_assistant_message");
    /// <summary>Name des Teammates (<c>TeammateIdle</c>; <c>agent_id</c> kann dort fehlen, Doku <i>hooks</i>).</summary>
    public string? TeammateName => Payload.Str("teammate_name");
    /// <summary>Team des Teammates (<c>TeammateIdle</c>; laut Doku <i>hooks</i> veraltet).</summary>
    public string? TeamName => Payload.Str("team_name");

    // Aufgaben
    /// <summary>Nummer der Aufgabe aus <c>task_id</c>.</summary>
    public string? TaskId => Payload.Str("task_id");
    /// <summary>Betreff der Aufgabe aus <c>task_subject</c>.</summary>
    public string? TaskSubject => Payload.Str("task_subject");
    /// <summary>Beschreibung der Aufgabe aus <c>task_description</c>.</summary>
    public string? TaskDescription => Payload.Str("task_description");

    /// <summary>
    /// Laufende Hintergrund-Aufgaben aus <c>background_tasks</c> von <c>Stop</c> und <c>SubagentStop</c>. <c>null</c> = Feld fehlt oder ist kein Array; leere Liste = keine Aufgaben.
    /// Einträge, die kein Objekt sind oder keine <c>id</c> als nicht leeren JSON-Text haben, entfallen. Die <c>id</c>
    /// bleibt roh (ein Präfix <c>agent-</c> nimmt der Tracker ab); übrige Felder ersetzend gelesen, unbekannte
    /// <c>type</c> (<c>monitor</c>, <c>teammate</c> …) bleiben erhalten.
    /// </summary>
    public IReadOnlyList<BackgroundTask>? BackgroundTasks
    {
        get
        {
            if (!Payload.TryGet("background_tasks", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var tasks = new List<BackgroundTask>();
            foreach (var t in list.EnumerateArray())
            {
                if (t.ValueKind != JsonValueKind.Object) continue;
                if (!t.TryGet("id", out var idValue) || !idValue.TryGetString(out var id) || string.IsNullOrWhiteSpace(id)) continue;
                tasks.Add(new BackgroundTask(id!, t.Str("type"), t.Str("status"), t.Str("description"), t.Str("agent_type")));
            }
            return tasks;
        }
    }

    /// <summary>Rohe Länge von <c>background_tasks</c>: <c>null</c> =
    /// Feld fehlt oder ist kein Array, sonst die Zahl aller Einträge, auch kaputter (<see cref="BackgroundTasks"/> bleibt
    /// unverändert).</summary>
    public int? BackgroundTasksRawCount => RawArrayLength("background_tasks");

    /// <summary>Rohe Länge von <c>session_crons</c> wie <see cref="BackgroundTasksRawCount"/>
    /// (<see cref="SessionCrons"/> bleibt unverändert).</summary>
    public int? SessionCronsRawCount => RawArrayLength("session_crons");

    private int? RawArrayLength(string name) =>
        Payload.TryGet(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.GetArrayLength() : null;

    /// <summary>Höchstzahl der Einträge, die <see cref="SessionCrons"/> liest.</summary>
    public const int MaxSessionCrons = 100;

    /// <summary>Höchstlänge einer Kennung in <c>session_crons</c> (länger = kaputter Eintrag).</summary>
    internal const int MaxSessionCronIdChars = 200;

    /// <summary>Höchstlänge des gehaltenen Prompts (<c>AutoTask.PromptMax</c> + 1: längere kürzt der Leser, das Formular lehnt sie ab).</summary>
    internal const int MaxSessionCronPromptChars = 8001;

    /// <summary>
    /// Claudes eigene Planungen aus <c>session_crons</c> von <c>Stop</c>. Fehlt das Feld oder ist es keine Liste: leer. Ein Eintrag zählt nur als Objekt mit <c>id</c> (echter
    /// JSON-Text, nicht nur Leerraum, höchstens 200 Zeichen), <c>schedule</c> (echter JSON-Text, nicht nur Leerraum),
    /// <c>recurring</c> (JSON-Wahrheitswert) und <c>prompt</c> (JSON-Text, ersetzend gelesen, nicht nur Leerraum); sonst
    /// wird er übergangen. Höchstens <see cref="MaxSessionCrons"/> gültige Einträge, in der Reihenfolge der Liste. Ob
    /// <c>schedule</c> ein gültiger Cron-Ausdruck ist, prüft erst der Tracker. Nichts davon ins Protokoll.
    /// </summary>
    public IReadOnlyList<SessionCron> SessionCrons
    {
        get
        {
            if (!Payload.TryGet("session_crons", out var list) || list.ValueKind != JsonValueKind.Array) return [];
            var crons = new List<SessionCron>();
            foreach (var c in list.EnumerateArray())
            {
                if (crons.Count == MaxSessionCrons) break;
                if (c.ValueKind != JsonValueKind.Object) continue;
                if (!c.TryGet("id", out var idValue) || !idValue.TryGetString(out var id) || string.IsNullOrWhiteSpace(id)
                    || id.Length > MaxSessionCronIdChars) continue;
                if (!c.TryGet("schedule", out var scheduleValue) || !scheduleValue.TryGetString(out var schedule)
                    || string.IsNullOrWhiteSpace(schedule)) continue;
                if (!c.TryGet("recurring", out var recurring) || recurring.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) continue;
                if (!c.TryGet("prompt", out var promptValue) || promptValue.GetStringOrReplacement() is not { } prompt
                    || string.IsNullOrWhiteSpace(prompt)) continue;
                if (prompt.Length > MaxSessionCronPromptChars)   // länger lehnt AutoTask.Validate ohnehin ab
                {
                    var cut = MaxSessionCronPromptChars;
                    if (char.IsHighSurrogate(prompt[cut - 1])) cut--;
                    prompt = prompt[..cut];
                }
                crons.Add(new SessionCron(id, schedule, recurring.ValueKind == JsonValueKind.True, prompt));
            }
            return crons;
        }
    }

    // Werkzeuge
    public string? ToolName => Payload.Str("tool_name");
    public string? ToolUseId => Payload.Str("tool_use_id");
    public JsonElement? ToolInput => Payload.Obj("tool_input");
    public JsonElement? ToolResponse => Payload.ObjOrJsonString("tool_response");

    // Sonstige
    public string? Prompt => Payload.Str("prompt");
    public string? Source => Payload.Str("source");
    public string? Reason => Payload.Str("reason");
    public string? Message => Payload.Str("message");
    public string? Title => Payload.Str("title");
    public string? NotificationType => Payload.Str("notification_type");

    /// <summary>
    /// Liest den POST-Body; liefert null bei ungültigem JSON. Ungültiges UTF-8 (z. B. ein Ersatzzeichen als die drei
    /// Bytes ED A0 80) nimmt der Parser an, GetString und GetRawText würfen dann; es wird vorher durch U+FFFD ersetzt. Einsame Ersatzzeichen als Escape behandeln die Leser in Json.cs.
    /// <paramref name="origin"/> null = eigen.
    /// </summary>
    public static HookEvent? TryParse(string routeEventName, ReadOnlySpan<byte> body, DateTimeOffset received,
                                      HookOrigin? origin = null)
    {
        if (body.IsEmpty) return null;
        ReadOnlySpan<byte> json = Utf8.IsValid(body) ? body : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body));
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { AllowTrailingCommas = true });
            using var doc = JsonDocument.ParseValue(ref reader);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            return new HookEvent(routeEventName, doc.RootElement.Clone(), received, origin);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public override string ToString() =>
        $"{EventName} session={SessionId} agent={AgentId} tool={ToolName}";
}

/// <summary>Ein Eintrag aus <c>background_tasks</c>.</summary>
public sealed record BackgroundTask(string Id, string? Type, string? Status, string? Description, string? AgentType);

/// <summary>Eine Planung von Claude aus <c>session_crons</c>:
/// <c>id</c>, <c>schedule</c> (Cron-Ausdruck, roh), <c>recurring</c>, <c>prompt</c> (roh, nie ins Protokoll).</summary>
public sealed record SessionCron(string Id, string Schedule, bool Recurring, string Prompt);
