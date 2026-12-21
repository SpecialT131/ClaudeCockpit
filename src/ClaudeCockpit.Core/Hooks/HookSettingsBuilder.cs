// HookSettingsBuilder.cs – erzeugt die Sitzungs-Einstellungen für `claude --settings <datei>`
// Stand: 2026-12-21
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClaudeCockpit.Core.Hooks;

public sealed record HookSettingsOptions
{
    public required string BaseUrl { get; init; }
    public required string Token { get; init; }

    /// <summary>Pfad zu curl.exe für SessionStart; null = SessionStart-Hook weglassen.</summary>
    public string? CurlPath { get; init; }

    /// <summary>Zeitlimit je HTTP-Hook in Sekunden außer <c>PermissionRequest</c> (Server antwortet nach der
    /// Absenderprobe, wenige ms; Limit nur als Schutz).</summary>
    public int TimeoutSeconds { get; init; } = 5;

    /// <summary>curl.exe kennt <c>--variable</c> und <c>--expand-header</c> (ab 8.3.0,
    /// <see cref="HookSettingsBuilder.CurlSupportsVariables(Version?)"/>); false = leere Kopfzeile
    /// <c>X-Cockpit-Job</c> im SessionStart-Hook.</summary>
    public bool CurlSupportsVariables { get; init; } = true;

    /// <summary>Befehl der Statuszeile; null = kein <c>statusLine</c>
    /// in der Sitzungsdatei.</summary>
    public string? StatusLineCommand { get; init; }

    /// <summary>Der Server <c>cockpit-aufgaben</c> hängt an dieser Sitzung: dann eine vierte
    /// <c>PostToolUse</c>-Gruppe mit <see cref="Mcp.McpProtocol.HookMatcher"/> hinter der Gruppe der Artefakte, damit das
    /// Cockpit nach jedem Werkzeug von Claude die Aufgaben sofort neu liest. Standard false.</summary>
    public bool TasksTools { get; init; }

    /// <summary>Fokus-Ansicht des Terminals: dann steht auf oberster
    /// Ebene <c>"viewMode": "focus"</c>; ein <c>viewMode</c> des Nutzers gewinnt beim Zusammenführen. Standard false.</summary>
    public bool FocusView { get; init; }

    /// <summary>Programm der Übergabe-Routine: mit Wert je eine letzte Gruppe in <c>SessionStart</c>,
    /// <c>UserPromptSubmit</c> und <c>PostToolUse</c>; null (Standard) = Datei byte-gleich wie ohne Routine.</summary>
    public HandoverHook? Handover { get; init; }
}

public sealed record HandoverHook(string Command, string RoutinePath);

public static class HookSettingsBuilder
{
    /// <summary>Zeitlimit des <c>PermissionRequest</c>-Hooks: Claude zeigt den Freigabedialog erst nach der Antwort;
    /// hängt der HookServer, erscheint er höchstens so viel später.</summary>
    public const int PermissionRequestTimeoutSeconds = 2;

    /// <summary>Umgebungsvariable einer Hintergrund-Sitzung mit ihrem Job-Ordner;
    /// ihr Wert geht als Kopfzeile <see cref="HookServer.JobHeader"/> an den HookServer.</summary>
    public const string JobEnvVar = "CLAUDE_JOB_DIR";

    /// <summary>Erste curl-Version mit <c>--variable</c> und <c>--expand-…</c> (curl-Handbuch, Kopf der Datei).</summary>
    private static readonly Version CurlVariablesSince = new(8, 3, 0);

    /// <summary>
    /// Ereignisse mit HTTP-Hook, in der Reihenfolge der Datei. Matcher null = alle. Ein Ereignis, das mehrfach
    /// vorkommt, bekommt je Eintrag eine weitere Gruppe. Matcher aus Buchstaben und <c>|</c> sind Listen genauer
    /// Namen (Doku <i>hooks</i>, „Matcher patterns“): <c>Task</c> trifft nicht <c>TaskCreate</c>; die Gruppe der Artefakte
    /// enthält mit <c>.*</c> ein Muster für die Claude-Docs-Werkzeuge und die des Servers claude-artifacts.
    /// </summary>
    public static readonly IReadOnlyList<(string Event, string? Matcher)> HttpEvents =
    [
        ("PreToolUse", "Agent|Task|Workflow|SendMessage"),
        ("PostToolUse", "Agent|Task|Workflow|SendMessage"),
        ("PostToolUse", "Edit|Write|NotebookEdit"),
        ("PostToolUse", "Artifact|ArtifactData|mcp__claude_ai_Claude_Docs__.*|mcp__claude-artifacts__.*"),
        ("PostToolUseFailure", null),
        ("PermissionRequest", null),
        ("SubagentStart", null),
        ("SubagentStop", null),
        ("UserPromptSubmit", null),
        ("Notification", null),
        ("Stop", null),
        ("StopFailure", null),
        ("SessionEnd", null),
        ("TeammateIdle", null),
        ("TaskCreated", null),
        ("TaskCompleted", null),
    ];

    /// <summary>Ereignisse, die curl.exe schickt (command-Hook, Ausgabe nach NUL), in der Reihenfolge der Datei. Der
    /// HookServer behandelt ihre Verbindungen als Kinder von Claude (<see cref="HookPeerRules.CurlRoutes"/>).</summary>
    public static readonly IReadOnlyList<string> CurlEvents = ["SessionStart", "InstructionsLoaded"];

    /// <summary>Kennt curl.exe dieser Version <c>--variable</c> und <c>--expand-header</c> (ab 8.3, verglichen nach
    /// Haupt- und Nebenversion)? null = Version unbekannt → false.</summary>
    public static bool CurlSupportsVariables(Version? curlVersion) =>
        curlVersion is not null &&
        (curlVersion.Major > CurlVariablesSince.Major ||
         (curlVersion.Major == CurlVariablesSince.Major && curlVersion.Minor >= CurlVariablesSince.Minor));

    public static JsonObject Build(HookSettingsOptions o)
    {
        var hooks = new JsonObject();

        if (!string.IsNullOrEmpty(o.CurlPath))
        {
            foreach (var evt in CurlEvents)
            {
                hooks[evt] = new JsonArray(Group(null, CurlHook(o, evt)));
            }
        }

        foreach (var (evt, matcher) in HttpEvents)
        {
            var hook = HttpHook(o, evt);
            var existing = hooks[evt] as JsonArray;
            if (existing is null) hooks[evt] = new JsonArray(Group(matcher, hook));
            else existing.Add(Group(matcher, hook));
        }

        // vierte PostToolUse-Gruppe nur mit angehängtem Server, hinter der Gruppe der Artefakte (die
        // PostToolUse-Gruppen aus HttpEvents stehen dort schon zusammen). Nicht in HttpEvents: die Liste gilt für jede Sitzung.
        if (o.TasksTools)
            ((JsonArray)hooks[TasksToolsEvent]!).Add(Group(Mcp.McpProtocol.HookMatcher, HttpHook(o, TasksToolsEvent)));

        if (o.Handover is { } handover)
        {
            foreach (var (evt, matcher) in HandoverEvents)
            {
                var group = Group(matcher, HandoverCommandHook(handover));
                if (hooks[evt] is JsonArray array) array.Add(group);
                else hooks[evt] = new JsonArray(group);
            }
        }

        var settings = new JsonObject();
        if (!string.IsNullOrEmpty(o.StatusLineCommand))
        {
            settings["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = o.StatusLineCommand };
        }
        settings["hooks"] = hooks;
        if (o.FocusView) settings["viewMode"] = "focus";
        return settings;
    }

    /// <summary>Ereignisse und Matcher der Gruppen des Programms der Übergabe-Routine.</summary>
    private static readonly (string Event, string? Matcher)[] HandoverEvents =
    [
        ("SessionStart", "startup|clear|compact"),
        ("UserPromptSubmit", null),
        ("PostToolUse", null),
    ];

    /// <summary>Hook im Exec-Format: Programm als <c>command</c>, <c>routine.json</c> als einziges Argument, Zeitlimit 5 s.</summary>
    private static JsonObject HandoverCommandHook(HandoverHook handover) => new()
    {
        ["type"] = "command",
        ["command"] = handover.Command,
        ["args"] = new JsonArray(handover.RoutinePath),
        ["timeout"] = 5,
    };

    /// <summary>Ereignis der vierten Gruppe.</summary>
    private const string TasksToolsEvent = "PostToolUse";

    /// <summary>HTTP-Hook an den HookServer (Kopf der Datei): Token, Kopfzeile <c>X-Cockpit-Job</c>, Zeitlimit.</summary>
    private static JsonObject HttpHook(HookSettingsOptions o, string evt) => new()
    {
        ["type"] = "http",
        ["url"] = $"{o.BaseUrl}/hook/{evt}",
        ["headers"] = new JsonObject
        {
            [HookServer.TokenHeader] = o.Token,
            [HookServer.JobHeader] = "${" + JobEnvVar + "}",
        },
        ["allowedEnvVars"] = new JsonArray(JobEnvVar),
        ["timeout"] = evt == "PermissionRequest" ? PermissionRequestTimeoutSeconds : o.TimeoutSeconds,
    };

    /// <summary>Hook im Exec-Format über curl.exe (Kopf der Datei): gleiche Argumente für jedes Ereignis, nur die URL wechselt.</summary>
    private static JsonObject CurlHook(HookSettingsOptions o, string evt)
    {
        List<JsonNode?> args =
        [
            "-s", "-m", "2", "-o", "NUL",
            "-X", "POST",
            "-H", "Content-Type: application/json",
            "-H", $"{HookServer.TokenHeader}: {o.Token}",
        ];
        if (o.CurlSupportsVariables)
        {
            args.AddRange(["--variable", $"%{JobEnvVar}=", "--expand-header", $"{HookServer.JobHeader}: {{{{{JobEnvVar}}}}}"]);
        }
        else
        {
            args.AddRange(["-H", $"{HookServer.JobHeader};"]);
        }
        args.AddRange(["--data-binary", "@-", $"{o.BaseUrl}/hook/{evt}"]);

        return new JsonObject
        {
            ["type"] = "command",
            ["command"] = o.CurlPath,
            ["args"] = new JsonArray([.. args]),
            ["timeout"] = 5,
        };
    }

    /// <summary>Schreiboptionen der Sitzungsdatei; <see cref="SettingsMerge.Plan"/> schreibt mit ihnen den Text, den die App
    /// als Sitzungsdatei speichert (der frühere Weg <c>BuildJson</c> ist entfallen).</summary>
    internal static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static JsonObject Group(string? matcher, JsonObject hook)
    {
        var g = new JsonObject();
        if (matcher is not null) g["matcher"] = matcher;
        g["hooks"] = new JsonArray(hook);
        return g;
    }
}
