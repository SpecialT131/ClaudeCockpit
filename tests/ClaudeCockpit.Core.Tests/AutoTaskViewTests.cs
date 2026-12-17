// AutoTaskViewTests.cs – Tests der reinen Abbildung des Zustands für das Fenster „Aufgaben“ (AutoTaskView)
// Zweck: Zustände der Läufe mit Kurzfassung, Kosten, Dauer und letztem Werkzeug, wartende Läufe aus queue.json
//        (nur mit Ausführer, ohne Doppel aus run.json), nächste Termine in Ortszeit, geerbter Freigabemodus nur bei
//        „Wie deine Sitzungen“, Detailansicht mit vorgeschlagenen Regeln, Vorschau des Takts und die Host-Nachrichten
//        der Aufgaben. Das ganze Ergebnis eines Laufs steht nie im Zustand, nur in der Antwort auf task-detail.
//        Zeitzone Europe/Berlin. ein wartendes „Jetzt starten“ bleibt sichtbar, auch wenn ein Lauf
//        „von Hand“ derselben Aufgabe läuft. Vermerke „von Claude“ und „bitte prüfen“ im Zustand.
//        tasks-dot mit count und review.
// Stand: 2026-12-17
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskViewTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeSpan Winter = TimeSpan.FromHours(1);

    private static TimeOnly H(int hour, int minute = 0) => new(hour, minute);

    /// <summary>Zeitpunkt im November 2026 (Winterzeit, +01:00).</summary>
    private static DateTimeOffset Nov(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0, Winter);

    private static readonly DateTimeOffset Now = Nov(17, 10);
    private static readonly AutoTaskSchedule Daily9 = new(ScheduleKind.Daily, Times: [H(9)]);

    private static AutoTaskRunRecord Run(string runId, AutoTaskRunState state, DateTimeOffset? scheduled, DateTimeOffset? started,
        DateTimeOffset? ended, bool manual = false, bool catchUp = false, string taskId = "0000000a", string? detail = null) =>
        new(taskId, runId, scheduled, catchUp, manual, started, ended, state, ended is null ? null : 0,
            state == AutoTaskRunState.Running ? 4711 : null, state == AutoTaskRunState.Running ? 638_000_000_000_000_000 : null, detail);

    private static AutoTaskOutcome Outcome(AutoTaskRunState state, string? summary = "Drei neue Meldungen", string? result = null,
        string? session = "0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e", IReadOnlyList<AutoTaskDenial>? denials = null,
        IReadOnlyList<AutoTaskMcpServer>? servers = null, string? error = null) =>
        new(state, summary, result, error, "success", session, 0.21m, 252_000, "claude-sonnet-5", "default",
            denials ?? [], servers ?? [], "WebSearch") { HasResult = true };

    private static AutoTaskStateView State(IReadOnlyList<AutoTaskInput> tasks, IReadOnlyList<PlannedRun>? queued = null,
        AutoTaskRunnerState runner = AutoTaskRunnerState.Self, IReadOnlyList<string>? warnings = null) =>
        AutoTaskView.State(tasks, queued ?? [], runner, warnings ?? [], Now, Berlin);

    [Fact]
    public void Status_der_Laeufe_und_naechste_Termine()
    {
        var task = AutoTaskStoreTests.Sample(schedule: Daily9);
        var running = Run("20261117-085800", AutoTaskRunState.Running, null, Nov(17, 9, 58), null, manual: true);
        // Laufordner nach UTC benannt, Zeiten in run.json mit +00:00 – die Ansicht zeigt Ortszeit.
        var done = Run("20261117-080000", AutoTaskRunState.Done, Nov(17, 9).ToUniversalTime(), Nov(17, 9).ToUniversalTime(),
            Nov(17, 9, 4).ToUniversalTime());
        var stopped = Run("20261116-080000", AutoTaskRunState.Stopped, Nov(16, 9), Nov(16, 9), Nov(16, 9, 2));
        var input = new AutoTaskInput(task,
        [
            new AutoTaskRunInput(running, Seen: true, Outcome: null, LastTool: "Bash"),
            new AutoTaskRunInput(done, Seen: false, Outcome(AutoTaskRunState.Done)),
            new AutoTaskRunInput(stopped, Seen: true, Outcome: null),
        ]);
        var paused = new AutoTaskInput(AutoTaskStoreTests.Sample("0000000b", "Pausiert") with { Active = false }, []);
        PlannedRun[] queue =
        [
            // Ein zweites „Jetzt starten“ wartet hinter dem laufenden „von Hand“.
            new("0000000a", null, CatchUp: false, Manual: true),
            new("0000000a", Nov(17, 9), CatchUp: false, Manual: false),     // steht schon in run.json
            new("0000000a", Nov(18, 9), CatchUp: true, Manual: false),      // wartet
            new("0000000c", Nov(17, 9), CatchUp: false, Manual: false),     // Aufgabe gibt es nicht mehr
        ];

        var state = State([input, paused], queue);

        Assert.Equal("self", state.Runner);
        Assert.Equal("2026-11-18T09:00:00+01:00", state.NextRun);
        var a = state.Tasks[0];
        Assert.Equal("0000000a", a.Id);
        Assert.Equal("täglich um 09:00", a.Describe);
        Assert.Equal(["2026-11-18T09:00:00+01:00", "2026-11-19T09:00:00+01:00", "2026-11-20T09:00:00+01:00"], a.NextRuns);
        Assert.True(a.Active);
        Assert.Equal("inherit", a.Approval);
        // Erst die wartenden Läufe in der Reihenfolge der Schlange, dann die Läufe aus run.json (neueste zuerst, wie übergeben).
        Assert.Equal(["waiting", "waiting", "running", "done", "stopped"], a.Runs.Select(r => r.State));
        Assert.Equal([null, null, "20261117-085800", "20261117-080000", "20261116-080000"], a.Runs.Select(r => r.RunId));
        var manual = a.Runs[0];
        Assert.True(manual.Manual);
        Assert.Null(manual.Scheduled);
        Assert.True(manual.Seen);   // wartend: kein Punkt
        var catchUp = a.Runs[1];
        Assert.Equal("2026-11-18T09:00:00+01:00", catchUp.Scheduled);
        Assert.True(catchUp.CatchUp);
        var live = a.Runs[2];
        Assert.Equal("2026-11-17T09:58:00+01:00", live.Started);
        Assert.Null(live.Ended);
        Assert.Equal("Bash", live.LastTool);   // während des Laufs aus der Eingabe
        Assert.Null(live.Summary);
        var ended = a.Runs[3];
        Assert.Equal("2026-11-17T09:00:00+01:00", ended.Scheduled);   // Ortszeit
        Assert.Equal("2026-11-17T09:04:00+01:00", ended.Ended);
        Assert.Equal("Drei neue Meldungen", ended.Summary);
        Assert.Equal(0.21m, ended.CostUsd);
        Assert.Equal(252_000, ended.DurationMs);   // Dauer laut Claude
        Assert.Equal("WebSearch", ended.LastTool);
        Assert.False(ended.Seen);
        Assert.Equal(120_000, a.Runs[4].DurationMs);   // ohne Ergebnis: Spanne Start–Ende aus run.json

        var p = state.Tasks[1];
        Assert.False(p.Active);
        Assert.Empty(p.NextRuns);   // pausiert: kein Termin
        Assert.Empty(p.Runs);

        // Ohne Ausführer ist queue.json veraltet (AutoTaskQueueFile): keine wartenden Zeilen.
        foreach (var runner in new[] { AutoTaskRunnerState.None, AutoTaskRunnerState.Off })
            Assert.DoesNotContain(State([input], queue, runner).Tasks[0].Runs, r => r.State == "waiting");
        Assert.Equal(2, State([input], queue, AutoTaskRunnerState.Other).Tasks[0].Runs.Count(r => r.State == "waiting"));
        Assert.Equal(["self", "other", "none", "off"],
            new[] { AutoTaskRunnerState.Self, AutoTaskRunnerState.Other, AutoTaskRunnerState.None, AutoTaskRunnerState.Off }
                .Select(r => State([], runner: r).Runner));

        // Ohne aktive Aufgabe mit Termin kein nächster Lauf.
        Assert.Null(State([paused]).NextRun);
        Assert.Null(State([new AutoTaskInput(AutoTaskStoreTests.Sample(schedule: new AutoTaskSchedule(ScheduleKind.Manual)), [])]).NextRun);
    }

    [Fact]
    public void Detail_mit_Ordnerwechsel()
    {
        var command = "cd \"/c/Users/x/sub\" && pwd && ls -la && git rev-parse --show-toplevel";
        var run = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var outcome = Outcome(AutoTaskRunState.ToolDenied, denials: [new("Bash", "cd", command)]);
        var task = AutoTaskStoreTests.Sample() with { Approval = ApprovalMode.Default };

        var detail = AutoTaskView.Detail(run, outcome, Berlin, task: task);

        var denial = Assert.Single(detail.Denials);
        Assert.Equal(["Bash(pwd *)", "Bash(ls *)", "Bash(git *)"], denial.Rules);
        Assert.Equal("Bash(pwd *)", denial.Suggestion);
        Assert.True(denial.FolderChange);
        Assert.Equal(command, denial.Command);
        Assert.NotNull(detail.FolderHint);
        Assert.Contains("„Nachrichten“", detail.FolderHint, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(HostMessages.TaskRunDetail(detail));
        var root = doc.RootElement;
        Assert.Equal(detail.FolderHint, root.GetProperty("folderHint").GetString());
        var d = root.GetProperty("denials")[0];
        Assert.Equal(command, d.GetProperty("command").GetString());
        Assert.Equal(3, d.GetProperty("rules").GetArrayLength());
        Assert.True(d.GetProperty("folderChange").GetBoolean());
        Assert.Equal("Bash(pwd *)", d.GetProperty("suggestion").GetString());
        Assert.Equal(["Bash"], d.GetProperty("broadRules").EnumerateArray().Select(e => e.GetString()));
    }

    private static JsonElement DenialJson(AutoTaskRunRecord run, AutoTaskDenial denial, out JsonDocument doc)
    {
        var outcome = Outcome(AutoTaskRunState.ToolDenied, denials: [denial]);
        doc = JsonDocument.Parse(HostMessages.TaskRunDetail(AutoTaskView.Detail(run, outcome, Berlin)));
        return doc.RootElement.GetProperty("denials")[0];
    }

    [Fact]
    public void Ablehnung_traegt_Hinweise_und_breite_Vorschlaege()
    {
        var run = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var d = DenialJson(run, new("Bash", "npm", "npm run build"), out var doc);
        using (doc)
        {
            Assert.Equal(["Bash(npm *)"], d.GetProperty("rules").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(["Bash"], d.GetProperty("broadRules").EnumerateArray().Select(e => e.GetString()));
            var hints = d.GetProperty("hints");
            Assert.Equal(2, hints.GetArrayLength());
            Assert.Equal("Bash(npm *)", hints[0].GetProperty("rule").GetString());
            Assert.Equal(0, hints[0].GetProperty("codes").GetArrayLength());
            Assert.False(hints[0].GetProperty("broad").GetBoolean());
            Assert.Equal("Bash", hints[1].GetProperty("rule").GetString());
            Assert.Equal(["broadShell"], hints[1].GetProperty("codes").EnumerateArray().Select(e => e.GetString()));
            Assert.True(hints[1].GetProperty("broad").GetBoolean());
        }
    }

    [Fact]
    public void Trotz_Regel_nur_mit_allowedTools_des_Laufs()
    {
        var denial = new AutoTaskDenial("mcp__claude_ai_Outlook__create_draft", null);
        var plain = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var with = plain with { AllowedTools = ["mcp__claude_ai_Outlook__*"] };

        var d = DenialJson(with, denial, out var doc1);
        using (doc1)
        {
            Assert.Equal("mcp__claude_ai_Outlook__*", d.GetProperty("coveredBy").GetString());
            Assert.True(d.GetProperty("connector").GetBoolean());
        }
        d = DenialJson(plain, denial, out var doc2);
        using (doc2)
        {
            Assert.Equal(JsonValueKind.Null, d.GetProperty("coveredBy").ValueKind);
            Assert.True(d.GetProperty("connector").GetBoolean());
        }
    }

    [Fact]
    public void Begruendung_in_der_Ansicht()
    {
        var run = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var d = DenialJson(run, new("WebFetch", "example.com", Reason: "Organization policy requires approval", ReasonType: "rule"), out var doc);
        using (doc)
        {
            Assert.Equal("Organization policy requires approval", d.GetProperty("reason").GetString());
            Assert.Equal("rule", d.GetProperty("reasonType").GetString());
        }
        d = DenialJson(run, new("WebFetch", "example.com"), out var doc2);
        using (doc2)
        {
            Assert.Equal(JsonValueKind.Null, d.GetProperty("reason").ValueKind);
            Assert.Equal(JsonValueKind.Null, d.GetProperty("reasonType").ValueKind);
        }
    }

    [Fact]
    public void Ablehnung_ohne_Befehl_wie_bisher()
    {
        var run = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var outcome = Outcome(AutoTaskRunState.ToolDenied, denials: [new("WebFetch", "example.com")]);

        var detail = AutoTaskView.Detail(run, outcome, Berlin, task: AutoTaskStoreTests.Sample());

        var denial = Assert.Single(detail.Denials);
        Assert.Equal("WebFetch(domain:example.com)", denial.Suggestion);
        Assert.Equal(["WebFetch(domain:example.com)"], denial.Rules);
        Assert.Null(denial.Command);
        Assert.False(denial.FolderChange);
        Assert.Null(detail.FolderHint);
    }

    [Fact]
    public void Befehl_gesaeubert_und_gekuerzt()
    {
        var command = "echo a\r\necho b\rtab\there\u0007" + new string('y', 400);
        var run = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var outcome = Outcome(AutoTaskRunState.ToolDenied, denials: [new("Bash", "echo", command)]);

        var shown = AutoTaskView.Detail(run, outcome, Berlin).Denials[0].Command!;

        Assert.StartsWith("echo a\necho b\ntab here ", shown, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', shown);
        Assert.DoesNotContain('\t', shown);
        Assert.DoesNotContain('\u0007', shown);
        Assert.Equal(300, shown.Length);
        Assert.EndsWith("…", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void TaskRunDetail_sessionId_nur_in_GUID_Form()
    {
        var run = Run("20261117-080000", AutoTaskRunState.Done, null, Nov(17, 9), Nov(17, 9));
        var guid = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e";
        var withId = Outcome(AutoTaskRunState.Done, result: "Text") with { SessionId = guid };
        Assert.Equal(guid, AutoTaskView.Detail(run, withId, Berlin).SessionId);
        using (var doc = JsonDocument.Parse(HostMessages.TaskRunDetail(AutoTaskView.Detail(run, withId, Berlin))))
            Assert.Equal(guid, doc.RootElement.GetProperty("sessionId").GetString());
        foreach (var bad in new string?[] { null, "keine-guid", "../x", "" })
        {
            var detail = AutoTaskView.Detail(run, withId with { SessionId = bad }, Berlin);
            Assert.Null(detail.SessionId);
            using var doc = JsonDocument.Parse(HostMessages.TaskRunDetail(detail));
            Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("sessionId").ValueKind);
        }
        Assert.Null(AutoTaskView.Detail(run, null, Berlin).SessionId);
    }

    [Fact]
    public void Wartend_nur_ohne_Lauf_mit_demselben_Termin()
    {
        var task = AutoTaskStoreTests.Sample(schedule: Daily9);
        // Der Lauf zum Termin 09:00 steht in run.json mit UTC-Zeit; derselbe Zeitpunkt in der Schlange mit +01:00.
        var started = Run("20261117-080000", AutoTaskRunState.Running, Nov(17, 9).ToUniversalTime(), Nov(17, 9), null);
        var state = State([new AutoTaskInput(task, [new AutoTaskRunInput(started, true)])],
            [new PlannedRun("0000000a", Nov(17, 9), false, false), new PlannedRun("0000000a", null, false, true)]);
        // Der zeitliche Eintrag fällt weg; „Jetzt starten“ bleibt, weil der laufende Lauf nicht von Hand ist.
        var waiting = Assert.Single(state.Tasks[0].Runs, r => r.State == "waiting");
        Assert.True(waiting.Manual);
    }

    [Fact]
    public void Verpasst_Hinweise_und_Warnungen()
    {
        var task = AutoTaskStoreTests.Sample();
        var catchUp = Run("20261117-080000", AutoTaskRunState.Done, Nov(17, 9), Nov(17, 9), Nov(17, 9, 1), catchUp: true,
            detail: "3 ältere Termine verpasst · nach dem Ergebnis gestoppt");
        var state = State([new AutoTaskInput(task, [new AutoTaskRunInput(catchUp, true)], Missed: 12)],
            warnings: ["Eintrag 2 der Aufgaben-Datei ist unlesbar und bleibt unverändert: „id“ fehlt."]);
        var view = state.Tasks[0];
        Assert.Equal(12, view.Missed);   // Eingabe, nicht berechnet
        Assert.Equal("12 ältere Termine verpasst", view.MissedNote);
        Assert.Equal("3 ältere Termine verpasst · nach dem Ergebnis gestoppt", view.Runs[0].Detail);
        Assert.True(view.Runs[0].CatchUp);
        Assert.Equal(["Eintrag 2 der Aufgaben-Datei ist unlesbar und bleibt unverändert: „id“ fehlt."], state.Warnings);
        Assert.Null(State([new AutoTaskInput(task, [])]).Tasks[0].MissedNote);
    }

    [Fact]
    public void Felder_der_Aufgabe_fuer_das_Formular()
    {
        var task = AutoTaskStoreTests.Sample(schedule: new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, [H(9), H(15, 30)],
            new DateOnly(2026, 11, 17), Days: [DayOfWeek.Monday, DayOfWeek.Friday])) with
        {
            Model = "sonnet", Effort = "high", Approval = ApprovalMode.AcceptEdits, AllowedTools = ["WebFetch(domain:example.com)"],
            MaxBudgetUsd = 0.50m, MaxMinutes = 45, ToastOnDone = true,
        };
        var view = State([new AutoTaskInput(task, [])]).Tasks[0];
        Assert.Equal("Fasse die Nachrichten von heute zusammen.", view.Prompt);
        Assert.Equal(@"C:\Projekte\Beispiel", view.Folder);
        Assert.Equal("acceptEdits", view.Approval);
        Assert.Equal(["WebFetch(domain:example.com)"], view.AllowedTools);
        Assert.Equal(0.50m, view.MaxBudgetUsd);
        Assert.Equal(45, view.MaxMinutes);
        Assert.True(view.ToastOnDone);
        Assert.Equal("sonnet", view.Model);
        Assert.Equal("high", view.Effort);
        Assert.Equal("everyWeeks", view.Schedule.Kind);
        Assert.Equal(2, view.Schedule.Interval);
        Assert.Equal(["09:00", "15:30"], view.Schedule.Times!);
        Assert.Equal("2026-11-17", view.Schedule.StartDate);
        Assert.Equal([1, 5], view.Schedule.Days!);
        Assert.Null(view.Schedule.Cron);

        // Dieselbe Form wie tasks.json: ein Takt aus der Ansicht liest der Entwurf der Seite wieder genau so.
        var once = AutoTaskView.Definition(task with { Schedule = new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0)) });
        Assert.Equal("once", once.Schedule.Kind);
        Assert.Equal("2026-11-20T15:00", once.Schedule.OnceAt);
        Assert.Equal("0000000a", once.Id);
        Assert.Null(AutoTaskView.Definition(task, withId: false).Id);
    }

    [Fact]
    public void NotStarted_nur_bei_Fehler_ohne_Prozess()   // Fix „Läufe warten beim Claude-Update“
    {
        var failed = Run("20261117-080000", AutoTaskRunState.Error, null, Nov(17, 9), Nov(17, 9), manual: true,
                         detail: "Claude ließ sich nicht starten (Windows-Fehler 5)");
        var viewFailed = AutoTaskView.Detail(failed, null, Berlin);
        Assert.True(viewFailed.NotStarted);
        Assert.Contains("\"notStarted\":true", HostMessages.TaskRunDetail(viewFailed), StringComparison.Ordinal);

        var withPid = failed with { Pid = 4711 };
        Assert.False(AutoTaskView.Detail(withPid, null, Berlin).NotStarted);
        Assert.Contains("\"notStarted\":false", HostMessages.TaskRunDetail(AutoTaskView.Detail(withPid, null, Berlin)), StringComparison.Ordinal);

        var done = Run("20261117-070000", AutoTaskRunState.Done, null, Nov(17, 7), Nov(17, 7));
        Assert.False(AutoTaskView.Detail(done, null, Berlin).NotStarted);
    }

    [Fact]
    public void Fehlermeldung_nur_ohne_Ergebnis()   // AutoTaskView.Detail bleibt rein, der Text kommt als Argument
    {
        const string stderr = "error: option '--permission-mode <mode>' argument 'default' is invalid.";
        var run = Run("20261117-080000", AutoTaskRunState.Error, null, Nov(17, 9), Nov(17, 9), manual: true);

        // Mit Ergebnis (HasResult) nie, auch wenn eine Datei da wäre.
        var withResult = Outcome(AutoTaskRunState.Done, result: "Text");
        Assert.Null(AutoTaskView.Detail(run, withResult, Berlin, stderrHead: stderr).ClaudeError);

        // Ohne Ergebnis: beendeter Lauf mit Exit 1 → genau der Text; ohne Ausgabe (outcome null) ebenso.
        var noResult = withResult with { HasResult = false, State = AutoTaskRunState.Error };
        Assert.Equal(stderr, AutoTaskView.Detail(run, noResult, Berlin, stderrHead: stderr).ClaudeError);
        Assert.Equal(stderr, AutoTaskView.Detail(run, null, Berlin, stderrHead: stderr).ClaudeError);
        Assert.Null(AutoTaskView.Detail(run, null, Berlin).ClaudeError);

        // Läuft der Lauf noch, gibt es keine Meldung.
        var running = run with { Ended = null, State = AutoTaskRunState.Running };
        Assert.Null(AutoTaskView.Detail(running, null, Berlin, stderrHead: stderr).ClaudeError);

        // Auf dem Draht: Feld claudeError.
        Assert.Contains("\"claudeError\":null", HostMessages.TaskRunDetail(AutoTaskView.Detail(running, null, Berlin)), StringComparison.Ordinal);
        Assert.Contains("\"claudeError\":\"error: option", HostMessages.TaskRunDetail(AutoTaskView.Detail(run, null, Berlin, stderrHead: stderr)), StringComparison.Ordinal);
    }

    [Fact]
    public void Detail_mit_Vorschlaegen_aus_AutoTaskRules()
    {
        AutoTaskDenial[] denials =
        [
            new("WebFetch", "example.com"), new("Bash", "git log --oneline"), new("mcp__claude_ai_Outlook__search", null),
            new("WebSearch", null),
        ];
        var run = Run("20261117-080000", AutoTaskRunState.ToolDenied, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var outcome = Outcome(AutoTaskRunState.ToolDenied, result: "## Ergebnis\nMit Ablehnungen.", denials: denials,
            servers: [new("claude_ai_Outlook", "needs-auth")]);

        var detail = AutoTaskView.Detail(run, outcome, Berlin);

        Assert.Equal("0000000a", detail.TaskId);   // Kennzeichen ‹aufgabe›/‹lauf›
        Assert.Equal("20261117-080000", detail.RunId);
        Assert.Equal("toolDenied", detail.State);
        Assert.Equal("## Ergebnis\nMit Ablehnungen.", detail.ResultText);
        Assert.Equal(denials.Select(d => AutoTaskRules.For(d).Rules[0]), detail.Denials.Select(d => d.Suggestion));
        Assert.Equal(["WebFetch(domain:example.com)", "Bash(git *)", "mcp__claude_ai_Outlook__search", "WebSearch"],
            detail.Denials.Select(d => d.Suggestion));
        Assert.Equal(["WebFetch", "Bash", "mcp__claude_ai_Outlook__search", "WebSearch"], detail.Denials.Select(d => d.Tool));
        Assert.Equal("example.com", detail.Denials[0].Detail);
        Assert.Equal("claude_ai_Outlook", Assert.Single(detail.McpServers).Name);
        Assert.Equal("needs-auth", detail.McpServers[0].Status);
        Assert.Equal("claude-sonnet-5", detail.Model);
        Assert.Equal("default", detail.PermissionMode);
        Assert.True(detail.CanContinue);
        Assert.Equal("2026-11-17T09:04:00+01:00", detail.Ended);

        // Ohne Sitzung, mit einer Kennung, die keine Sitzung ist, oder solange der Lauf läuft: kein „Im Gespräch fortsetzen“.
        Assert.False(AutoTaskView.Detail(run, outcome with { SessionId = null }, Berlin).CanContinue);
        Assert.False(AutoTaskView.Detail(run, outcome with { SessionId = "keine-guid" }, Berlin).CanContinue);
        Assert.False(AutoTaskView.Detail(run with { Ended = null, State = AutoTaskRunState.Running }, outcome, Berlin).CanContinue);

        // Lauf ohne Ergebnis (z. B. Start fehlgeschlagen): leere Listen, der Hinweis aus run.json.
        var failed = Run("20261117-090000", AutoTaskRunState.Error, null, Nov(17, 10), Nov(17, 10), manual: true,
            detail: "Start fehlgeschlagen (Windows-Fehler 2)");
        var empty = AutoTaskView.Detail(failed, null, Berlin);
        Assert.Null(empty.ResultText);
        Assert.Null(empty.ErrorText);
        Assert.Empty(empty.Denials);
        Assert.Empty(empty.McpServers);
        Assert.False(empty.CanContinue);
        Assert.Equal("Start fehlgeschlagen (Windows-Fehler 2)", empty.Detail);
        Assert.Equal("error", empty.State);
    }

    [Fact]
    public void Geerbter_Modus_nur_bei_Inherit()
    {
        static string? Mode(ApprovalMode approval, PermissionDefault? permission) =>
            State([new AutoTaskInput(AutoTaskStoreTests.Sample() with { Approval = approval }, [], Permission: permission)])
                .Tasks[0].InheritedMode;

        var bypass = new PermissionDefault("bypassPermissions", PermissionDefaults.SourceUser, null);
        Assert.Equal("bei dir: volle Rechte ohne Rückfrage (bypassPermissions)", Mode(ApprovalMode.Inherit, bypass));
        foreach (var other in new[] { ApprovalMode.Default, ApprovalMode.AcceptEdits, ApprovalMode.Auto })
            Assert.Null(Mode(other, bypass));

        // wirksamer Modus, eingetragener Wert nur, wenn er nicht wirkt.
        // bei wirksamem default und ohne Eintrag der Zusatz „im Lauf wie …“ (ein Lauf fragt nie,
        // er lehnt ab); alle anderen Modi, unbekannte Werte und „unbekannt“ ohne Zusatz.
        Assert.Equal("bei dir: Nachfragen (eingetragen ist auto, wirkt im Projekt nicht); im Lauf wie „Nur erlaubte Werkzeuge“",
            AutoTaskView.InheritedModeText(new("default", PermissionDefaults.SourceProject, "auto")));
        Assert.Equal("bei dir: Nachfragen (eingetragen ist bypassPermissions, wirkt im Projekt nicht); im Lauf wie „Nur erlaubte Werkzeuge“",
            AutoTaskView.InheritedModeText(new("default", PermissionDefaults.SourceLocal, "bypassPermissions")));
        Assert.Equal("bei dir: Nachfragen (eingetragen ist bypassPermissions, von der Verwaltung gesperrt); im Lauf wie „Nur erlaubte Werkzeuge“",
            AutoTaskView.InheritedModeText(new("default", PermissionDefaults.SourceUser, "bypassPermissions")));
        Assert.Equal("bei dir: Nachfragen (eingetragen ist auto, wirkt im Projekt nicht); im Lauf wie „Nur erlaubte Werkzeuge“",   // Alias manual
            AutoTaskView.InheritedModeText(new("manual", PermissionDefaults.SourceProject, "auto")));
        Assert.Equal("bei dir: Dateien ändern erlaubt (acceptEdits, im Projekt eingetragen)",
            AutoTaskView.InheritedModeText(new("acceptEdits", PermissionDefaults.SourceProject, null)));
        Assert.Equal("bei dir: Auto mit Claudes Prüfer (auto, von der Verwaltung vorgegeben)",
            AutoTaskView.InheritedModeText(new("auto", PermissionDefaults.SourceManaged, null)));
        Assert.Equal("bei dir: nur planen (plan, im Projekt lokal eingetragen)",
            AutoTaskView.InheritedModeText(new("plan", PermissionDefaults.SourceLocal, null)));
        Assert.Equal("bei dir: nur erlaubte Werkzeuge (dontAsk)",
            AutoTaskView.InheritedModeText(new("dontAsk", PermissionDefaults.SourceUser, null)));
        Assert.Equal("bei dir: Nachfragen (default); im Lauf wie „Nur erlaubte Werkzeuge“", AutoTaskView.InheritedModeText(new("default", PermissionDefaults.SourceUser, null)));
        // „manual“ ist ein Alias für „default“ (Doku permission-modes, „Available modes“; cli-reference, --permission-mode).
        Assert.Equal("bei dir: Nachfragen (manual); im Lauf wie „Nur erlaubte Werkzeuge“", AutoTaskView.InheritedModeText(new("manual", PermissionDefaults.SourceUser, null)));
        Assert.Equal("bei dir: Nachfragen (manual, im Projekt lokal eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“",
            AutoTaskView.InheritedModeText(new("manual", PermissionDefaults.SourceLocal, null)));
        // Nichts eingetragen: Claudes Standard für -p ist „default“ (Doku permission-modes); nicht ermittelt: unbekannt.
        Assert.Equal("bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“", AutoTaskView.InheritedModeText(new(null, null, null)));
        Assert.Equal("bei dir: unbekannt", AutoTaskView.InheritedModeText(null));
        Assert.Equal("bei dir: unbekannt", Mode(ApprovalMode.Inherit, null));
        // Werte der CLI nie fest verdrahten: ein unbekannter Modus steht da, wie er ist (ohne Steuerzeichen, gekürzt).
        Assert.Equal("bei dir: neuerModus", AutoTaskView.InheritedModeText(new("neuerModus", PermissionDefaults.SourceUser, null)));
        Assert.Equal("bei dir: a b", AutoTaskView.InheritedModeText(new("a\nb", PermissionDefaults.SourceUser, null)));
        Assert.Equal("bei dir: " + new string('m', 63) + "…",
            AutoTaskView.InheritedModeText(new(new string('m', 200), PermissionDefaults.SourceUser, null)));
    }

    [Fact]
    public void Kein_Ergebnistext_im_State()
    {
        const string result = "GEHEIMES_ERGEBNIS_" + "Zeile 1\nZeile 2 mit vielen Einzelheiten";
        const string error = "FEHLERTEXT_IM_ERGEBNIS";
        var run = Run("20261117-080000", AutoTaskRunState.Done, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var input = new AutoTaskInput(AutoTaskStoreTests.Sample(),
            [new AutoTaskRunInput(run, false, Outcome(AutoTaskRunState.Done, summary: "Kurzfassung", result: result, error: error))]);

        var json = HostMessages.TasksState(State([input]));

        Assert.Contains("\"summary\":\"Kurzfassung\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("GEHEIMES_ERGEBNIS_", json, StringComparison.Ordinal);
        Assert.DoesNotContain(error, json, StringComparison.Ordinal);
        Assert.DoesNotContain("resultText", json, StringComparison.Ordinal);
        Assert.DoesNotContain("errorText", json, StringComparison.Ordinal);
        Assert.DoesNotContain("0b1c2d3e", json, StringComparison.Ordinal);   // auch keine Sitzungskennung
        // Das Ergebnis kommt nur mit der Antwort auf task-detail.
        Assert.Contains("GEHEIMES_ERGEBNIS_", HostMessages.TaskRunDetail(AutoTaskView.Detail(run, input.Runs[0].Outcome, Berlin)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Vorschau_des_Takts()
    {
        var ok = AutoTaskView.Preview(new AutoTaskSchedule(ScheduleKind.EveryHours, 4, StartTime: H(8)), null, Now, Berlin);
        Assert.Null(ok.Error);
        Assert.Equal("alle 4 Stunden ab 08:00", ok.Describe);
        Assert.Equal(["2026-11-17T12:00:00+01:00", "2026-11-17T16:00:00+01:00", "2026-11-17T20:00:00+01:00"], ok.Next);

        var gap = AutoTaskView.Preview(new AutoTaskSchedule(ScheduleKind.Daily, Times: [H(9), H(9, 30)]), null, Now, Berlin);
        Assert.Equal("Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).", gap.Error);
        Assert.Empty(gap.Next);
        Assert.Null(gap.Describe);

        var unreadable = AutoTaskView.Preview(null, "„schedule.times“ ist keine Uhrzeit hh:mm.", Now, Berlin);
        Assert.Equal("„schedule.times“ ist keine Uhrzeit hh:mm.", unreadable.Error);
        Assert.Empty(unreadable.Next);

        // Gültig, aber ohne Termin (einmalig in der Vergangenheit, nur von Hand): keine Termine, kein Fehler.
        var past = AutoTaskView.Preview(new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 1, 9, 0, 0)), null, Now, Berlin);
        Assert.Null(past.Error);
        Assert.Empty(past.Next);
        Assert.Equal("nur von Hand", AutoTaskView.Preview(new AutoTaskSchedule(ScheduleKind.Manual), null, Now, Berlin).Describe);
    }

    [Fact]
    public void Host_Nachrichten_der_Aufgaben()
    {
        var run = Run("20261117-080000", AutoTaskRunState.Done, Nov(17, 9), Nov(17, 9), Nov(17, 9, 4));
        var state = HostMessages.TasksState(State([new AutoTaskInput(AutoTaskStoreTests.Sample(), [new AutoTaskRunInput(run, true)])]));
        using (var doc = JsonDocument.Parse(state))
        {
            var root = doc.RootElement;
            Assert.Equal("tasks-state", root.GetProperty("type").GetString());
            Assert.Equal("self", root.GetProperty("runner").GetString());
            Assert.Equal("2026-11-17T15:00:00+01:00", root.GetProperty("nextRun").GetString());   // Sample: täglich 15:00
            var task = root.GetProperty("tasks")[0];
            foreach (var key in new[] { "id", "name", "prompt", "folder", "schedule", "model", "effort", "approval", "allowedTools",
                         "maxBudgetUsd", "maxMinutes", "toastOnDone", "active", "describe", "nextRuns", "inheritedMode", "missed",
                         "missedNote", "runs" })
                Assert.True(task.TryGetProperty(key, out _), key);
            Assert.Equal("daily", task.GetProperty("schedule").GetProperty("kind").GetString());
            Assert.Equal("15:00", task.GetProperty("schedule").GetProperty("times")[0].GetString());
            var r = task.GetProperty("runs")[0];
            foreach (var key in new[] { "runId", "scheduled", "started", "ended", "state", "summary", "costUsd", "durationMs",
                         "catchUp", "manual", "seen", "lastTool", "detail" })
                Assert.True(r.TryGetProperty(key, out _), key);
            Assert.Equal(JsonValueKind.Array, root.GetProperty("warnings").ValueKind);
            Assert.Equal("", root.GetProperty("cockpitFolder").GetString());   // ohne Angabe leer
            Assert.Empty(root.GetProperty("suggestions").GetProperty("models").EnumerateArray());
            Assert.Empty(root.GetProperty("suggestions").GetProperty("efforts").EnumerateArray());
        }

        // Arbeitsordner dieses Cockpits und Vorschläge für Modell und Effort.
        using (var doc = JsonDocument.Parse(HostMessages.TasksState(State([]) with
               {
                   CockpitFolder = @"C:\Projekt",
                   Suggestions = new AutoTaskSuggestions(["claude-opus-5-5"], ["high"]),
               })))
        {
            var root = doc.RootElement;
            Assert.Equal(@"C:\Projekt", root.GetProperty("cockpitFolder").GetString());
            Assert.Equal(["claude-opus-5-5"], root.GetProperty("suggestions").GetProperty("models").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal(["high"], root.GetProperty("suggestions").GetProperty("efforts").EnumerateArray().Select(e => e.GetString()));
        }

        Assert.Equal("""{"type":"task-saved","taskId":"0000000a"}""", HostMessages.TaskSaved("0000000a"));
        // Fehler nach Feldnamen geordnet (ordinal), „_“ = ohne Feld (z. B. Aufgaben-Datei belegt).
        Assert.Equal("""{"type":"task-save-errors","errors":{"_":"belegt","name":"fehlt"}}""",
            HostMessages.TaskSaveErrors(new Dictionary<string, string> { ["name"] = "fehlt", ["_"] = "belegt" }));
        // Der Encoder schreibt „+“ als + (gültiges JSON) – deshalb über JsonDocument.
        using (var doc = JsonDocument.Parse(HostMessages.TaskPreviewResult(
                   new AutoTaskPreviewView(["2026-11-18T09:00:00+01:00"], "jede Stunde ab 08:00", null))))
        {
            var root = doc.RootElement;
            Assert.Equal(["type", "next", "describe", "error", "inheritedMode"], root.EnumerateObject().Select(p => p.Name));
            Assert.Equal(JsonValueKind.Null, root.GetProperty("inheritedMode").ValueKind);   // ohne Ordner
            Assert.Equal("task-preview-result", root.GetProperty("type").GetString());
            Assert.Equal("2026-11-18T09:00:00+01:00", root.GetProperty("next")[0].GetString());
            Assert.Equal("jede Stunde ab 08:00", root.GetProperty("describe").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
        }
        // geerbter Modus des Ordners der Vorschau.
        using (var doc = JsonDocument.Parse(HostMessages.TaskPreviewResult(
                   new AutoTaskPreviewView([], "täglich um 09:00", null, "bei dir: Nachfragen (default)"))))
            Assert.Equal("bei dir: Nachfragen (default)", doc.RootElement.GetProperty("inheritedMode").GetString());
        Assert.Equal("""{"type":"tasks-window","open":true}""", HostMessages.TasksWindowState(true));
        Assert.Equal("""{"type":"tasks-dot","count":3,"review":0}""", HostMessages.TasksDot(3, 0));   // Felder: TasksDot_mit_review

        var prefill = HostMessages.TaskPrefill(AutoTaskStoreTests.Sample());
        using (var doc = JsonDocument.Parse(prefill))
        {
            Assert.Equal("task-prefill", doc.RootElement.GetProperty("type").GetString());
            var task = doc.RootElement.GetProperty("task");
            Assert.Equal(JsonValueKind.Null, task.GetProperty("id").ValueKind);   // ein Vorschlag ist immer eine neue Aufgabe
            Assert.Equal("Nachrichten", task.GetProperty("name").GetString());
            Assert.False(task.TryGetProperty("runs", out _));
        }

        var detail = HostMessages.TaskRunDetail(AutoTaskView.Detail(run, Outcome(AutoTaskRunState.Done, result: "Text"), Berlin));
        using (var doc = JsonDocument.Parse(detail))
        {
            var root = doc.RootElement;
            Assert.Equal("task-run-detail", root.GetProperty("type").GetString());
            foreach (var key in new[] { "taskId", "runId", "state", "resultText", "errorText", "denials", "mcpServers", "model",
                         "permissionMode", "canContinue", "detail" })
                Assert.True(root.TryGetProperty(key, out _), key);
            Assert.Equal("Text", root.GetProperty("resultText").GetString());
            Assert.True(root.GetProperty("canContinue").GetBoolean());
        }
    }

    [Fact]
    public void Zustand_traegt_den_Vorstand()
    {
        var changed = new DateTimeOffset(2026, 11, 17, 8, 5, 12, TimeSpan.Zero);
        var before = AutoTaskBeforeClaude.Of(AutoTaskStoreTests.Sample("0000000a", "Alt", Daily9) with { Prompt = "Alter Auftrag", Model = "sonnet" });
        var review = AutoTaskStoreTests.Sample("0000000a") with { Active = false, ClaudeChangedAt = changed, NeedsReview = true, BeforeClaude = before };
        var plain = AutoTaskStoreTests.Sample("0000000b", "Zweite");

        var state = State([new AutoTaskInput(review, []), new AutoTaskInput(plain, [])]);

        var view = state.Tasks[0].BeforeClaude!;
        Assert.Equal("Alter Auftrag", view.Prompt);
        Assert.Equal(Daily9.Describe(), view.Describe);
        Assert.Equal("daily", view.Schedule.Kind);
        Assert.Equal("sonnet", view.Model);
        Assert.True(view.Active);
        Assert.Null(state.Tasks[1].BeforeClaude);

        using var doc = JsonDocument.Parse(HostMessages.TasksState(state));
        var tasks = doc.RootElement.GetProperty("tasks");
        var json = tasks[0].GetProperty("beforeClaude");
        Assert.Equal("Alter Auftrag", json.GetProperty("prompt").GetString());
        Assert.Equal(Daily9.Describe(), json.GetProperty("describe").GetString());
        Assert.Equal(tasks[0].GetProperty("schedule").GetProperty("kind").GetString(), json.GetProperty("schedule").GetProperty("kind").GetString());
        Assert.Equal(["name", "prompt", "schedule", "describe", "model", "effort", "maxMinutes", "toastOnDone", "active"],
            json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null, tasks[1].GetProperty("beforeClaude").ValueKind);
    }

    [Fact]
    public void Vermerke_im_Zustand()
    {
        // „von Claude“ als ISO in Ortszeit auf die Sekunde und „bitte prüfen“; ohne Vermerk null bzw. false.
        var changed = new DateTimeOffset(2026, 11, 17, 8, 5, 12, TimeSpan.Zero).AddTicks(3_456_789);
        var review = AutoTaskStoreTests.Sample("0000000a") with { Active = false, ClaudeChangedAt = changed, NeedsReview = true };
        var byClaude = AutoTaskStoreTests.Sample("0000000b", "Zweite") with { ClaudeChangedAt = changed };
        var plain = AutoTaskStoreTests.Sample("0000000c", "Dritte");

        var state = State([new AutoTaskInput(review, []), new AutoTaskInput(byClaude, []), new AutoTaskInput(plain, [])]);

        Assert.Equal("2026-11-17T09:05:12+01:00", state.Tasks[0].ClaudeChangedAt);
        Assert.True(state.Tasks[0].NeedsReview);
        Assert.Equal("2026-11-17T09:05:12+01:00", state.Tasks[1].ClaudeChangedAt);
        Assert.False(state.Tasks[1].NeedsReview);
        Assert.Null(state.Tasks[2].ClaudeChangedAt);
        Assert.False(state.Tasks[2].NeedsReview);

        using var doc = JsonDocument.Parse(HostMessages.TasksState(state));
        var tasks = doc.RootElement.GetProperty("tasks");
        Assert.Equal("2026-11-17T09:05:12+01:00", tasks[0].GetProperty("claudeChangedAt").GetString());
        Assert.True(tasks[0].GetProperty("needsReview").GetBoolean());
        Assert.Equal(JsonValueKind.Null, tasks[2].GetProperty("claudeChangedAt").ValueKind);
        Assert.False(tasks[2].GetProperty("needsReview").GetBoolean());

        // Ein Vorschlag (task-prefill) ist eine neue Aufgabe und trägt keine Vermerke.
        using var prefill = JsonDocument.Parse(HostMessages.TaskPrefill(review));
        Assert.False(prefill.RootElement.GetProperty("task").TryGetProperty("claudeChangedAt", out _));
        Assert.False(prefill.RootElement.GetProperty("task").TryGetProperty("needsReview", out _));
    }

    [Fact]
    public void TasksDot_mit_review()
    {
        // count = ungesehene Läufe wie bisher, review = Aufgaben mit „bitte prüfen“; der Punkt zeigt sich bei count + review > 0.
        Assert.Equal("""{"type":"tasks-dot","count":3,"review":1}""", HostMessages.TasksDot(3, 1));
        Assert.Equal("""{"type":"tasks-dot","count":0,"review":2}""", HostMessages.TasksDot(0, 2));
        // Negativ wie 0 (je Feld).
        Assert.Equal("""{"type":"tasks-dot","count":0,"review":0}""", HostMessages.TasksDot(-1, -5));
        Assert.Equal("""{"type":"tasks-dot","count":4,"review":0}""", HostMessages.TasksDot(4, -1));
    }

    [Fact]
    public void Zustand_traegt_den_Vorschlag()
    {
        var changed = new DateTimeOffset(2026, 11, 17, 8, 5, 12, TimeSpan.Zero);
        var review = AutoTaskStoreTests.Sample("0000000a") with
        {
            Active = false, ClaudeChangedAt = changed, NeedsReview = true, ProposedTools = ["Bash", "Read"],
        };
        var plain = AutoTaskStoreTests.Sample("0000000b", "Zweite");

        var state = State([new AutoTaskInput(review, []), new AutoTaskInput(plain, [])]);

        Assert.Equal(AutoTaskRuleHints.Of(["Bash", "Read"]), state.Tasks[0].Proposal);
        Assert.True(state.Tasks[0].Proposal![0].Broad);
        Assert.Equal(["Bash", "Read"], state.Tasks[0].Proposal!.Select(h => h.Rule));
        Assert.Null(state.Tasks[1].Proposal);

        using var doc = JsonDocument.Parse(HostMessages.TasksState(state));
        var tasks = doc.RootElement.GetProperty("tasks");
        var json = tasks[0].GetProperty("proposal");
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal("Bash", json[0].GetProperty("rule").GetString());
        Assert.True(json[0].GetProperty("broad").GetBoolean());
        Assert.Equal(JsonValueKind.Array, json[0].GetProperty("codes").ValueKind);
        Assert.False(json[1].GetProperty("broad").GetBoolean());
        Assert.Equal(JsonValueKind.Null, tasks[1].GetProperty("proposal").ValueKind);
    }
}
