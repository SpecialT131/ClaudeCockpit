// TasksWindowMessagesTests.cs – die feste Liste des Fensters „Aufgaben“ (TasksWindowMessages.Accepts) und der Parser
//                               seiner Nachrichten (tasks-*, task-*)
// Zweck: Aus dem Fenster „Aufgaben“ erreicht nichts Claude. Es
//        nimmt tasks-ready, die zehn task-*-Nachrichten, open-link, log und command close an; alles andere wird mit Grund
//        verworfen („kein Terminal“ für Nachrichten mit term, sonst „nur im Hauptfenster“), auch tasks-open (Hauptseite).
//        Kennungen streng (taskId = AutoTask.IsValidId, runId = AutoTaskRunFolders.IsRunId); task-save liest die
//        Aufgabe in der Form von tasks.json und meldet Formfehler je Feld, eine fremde Kennung verwirft die Nachricht; die eigentliche Prüfung macht AutoTask.Validate im Host. Dazu Seite und Titel des Fensters.
//        Teil B: task-open-folder (nur taskId, nie ein Pfad) gehört zur festen Liste; Host → JS
//        task-select { taskId, runId } (Toast-Klick wählt den Lauf). open-link öffnet der
//        Host nur mit http oder https.
//        task-set-active mit wahlweisem changedAt (sonst verworfen),
//        Durchlauf Datei mit Bruchteilen → tasks-state → task-set-active → SetActive (nicht veraltet), task-allow mit runId.
// Stand: 2026-12-17
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Text;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TasksWindowMessagesTests
{
    private static List<Type> MessageTypes() => typeof(WebMessage).Assembly.GetTypes()
        .Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract)
        .ToList();

    private static WebMessage Blank(Type type) =>
        (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);

    private static readonly string[] Accepted =
    [
        "tasks-ready", "task-run-now", "task-stop", "task-set-active", "task-delete", "task-save", "task-preview", "task-allow",
        "task-seen", "task-detail", "task-continue", "task-open-folder", "task-review", "task-rule-check", "open-link", "log", "clipboard-write",
    ];

    private const string Id = "0000000a";
    private const string RunId = "20261117-080000";

    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    // ---- feste Liste

    [Fact]
    public void Fenster_Aufgaben_nimmt_nur_die_feste_Liste_an()
    {
        var names = new HashSet<string>();
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            names.Add(name);
            var accepted = TasksWindowMessages.Accepts(message, out var reason);
            if (name == "command") { Assert.False(accepted); continue; }   // ohne Namen nie; close unten
            if (Accepted.Contains(name))
            {
                Assert.True(accepted, name);
                Assert.Equal("", reason);
            }
            else
            {
                Assert.False(accepted, name);
                Assert.Equal(WebMessageParser.IsTerminalMessage(message) ? "kein Terminal" : "nur im Hauptfenster", reason);
            }
        }
        foreach (var n in Accepted) Assert.Contains(n, names);
        Assert.Equal(137, names.Count);   // ein neuer Typ muss hier bewusst eingeordnet werden
    }

    [Fact]
    public void Fenster_Aufgaben_verwirft_central_task_continue()   // nur die Zentrale nimmt es an
    {
        var message = new CentralTaskContinueMessage(Id, RunId);
        Assert.False(TasksWindowMessages.Accepts(message, out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
    }

    [Fact]
    public void Fenster_Aufgaben_verwirft_input_binary_und_archive_open()
    {
        WebMessage[] terminal =
        [
            new InputMessage("main", "x"), new BinaryMessage("main", "x"), new ResizeMessage("main", 80, 24),
            new PasteRequestMessage("main"), new ReadyMessage("main", 80, 24),
        ];
        foreach (var message in terminal)
        {
            Assert.False(TasksWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("kein Terminal", reason);
        }
        WebMessage[] mainOnly =
        [
            new ArchiveOpenMessage(), new TasksOpenMessage(), new ArchiveReadyMessage(), new AgentsReadyMessage(),
            new OpenFileMessage(@"C:\a.md", 1, 1), new RevealFileMessage(@"C:\a.md"), new SetThemeMessage("dark"),
            new OpenConfigMessage(), new CentralOpenMessage(), new UsageOpenMessage(null),
        ];
        foreach (var message in mainOnly)
        {
            Assert.False(TasksWindowMessages.Accepts(message, out var reason), WebMessageParser.TypeName(message));
            Assert.Equal("nur im Hauptfenster", reason);
        }
        Assert.Throws<ArgumentNullException>(() => TasksWindowMessages.Accepts(null!, out _));
    }

    [Fact]
    public void Fenster_Aufgaben_nimmt_clipboard_write_an()
    {
        var message = P("""{"type":"clipboard-write","text":"x"}""");
        Assert.NotNull(message);
        Assert.True(TasksWindowMessages.Accepts(message, out var reason));
        Assert.Equal("", reason);
    }

    [Fact]
    public void Fenster_Aufgaben_command_nur_close()
    {
        Assert.True(TasksWindowMessages.Accepts(new CommandMessage("close"), out var reason));
        Assert.Equal("", reason);
        Assert.False(TasksWindowMessages.Accepts(new CommandMessage("restart"), out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(new CommandMessage("devtools"), out _));
        Assert.False(TasksWindowMessages.Accepts(new CommandMessage("Close"), out _));
    }

    [Fact]
    public void open_link_nur_mit_http_oder_https()
    {
        foreach (var good in new[] { "https://example.com/a?b=1#c", "http://example.com", "HTTPS://claude.ai/artifact/abc" })
            Assert.True(TasksWindowMessages.AllowsLink(good), good);
        foreach (var bad in new[]
                 {
                     "file:///C:/Windows/notepad.exe", "file:///C:/Projekte/bericht.md", @"C:\Windows\notepad.exe", @"\\server\x",
                     "mailto:a@example.com", "javascript:alert(1)", "ms-settings:display", "", " ", "example.com", "//example.com",
                 })
            Assert.False(TasksWindowMessages.AllowsLink(bad), bad);
        Assert.False(TasksWindowMessages.AllowsLink(null));
    }

    [Fact]
    public void Andere_Fenster_nehmen_keine_Nachricht_der_Aufgaben_an()
    {
        foreach (var type in MessageTypes())
        {
            var message = Blank(type);
            var name = WebMessageParser.TypeName(message);
            if (!name.StartsWith("task", StringComparison.Ordinal)) continue;
            Assert.False(AgentWindowMessages.Accepts(message, out var reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(ArchiveWindowMessages.Accepts(message, out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(UsageWindowMessages.Accepts(message, out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(PreviewWindowMessages.Accepts(message, "p1", out reason), name);
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(ArtifactWindowMessages.Accepts(message), name);
        }
    }

    [Fact]
    public void Seite_und_Titel_des_Fensters()
    {
        Assert.Equal("https://cockpit.example/tasks.html", CockpitOrigin.TasksPage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.TasksPage));
        Assert.Equal("Aufgaben – Mein Projekt – Claude Cockpit", HostTexts.TasksWindowTitle("Mein Projekt"));
        Assert.Equal("Aufgaben – Claude Cockpit", HostTexts.TasksWindowTitle(null));
        Assert.Equal("Aufgaben – Claude Cockpit", HostTexts.TasksWindowTitle(""));
        Assert.Equal(HostTexts.ArchiveWindowTitle("Projekt").Replace("Archiv", "Aufgaben", StringComparison.Ordinal),
            HostTexts.TasksWindowTitle("Projekt"));
    }
    [Fact]
    public void Text_bei_nicht_aenderbarer_Aufgaben_Datei_nennt_auch_die_Groesse()
    {
        // Update liefert null bei belegt, unlesbar, zu groß oder Schreibfehler.
        Assert.Equal("Aufgaben-Datei gerade belegt oder nicht lesbar (zu groß?) – bitte erneut speichern", HostTexts.TasksFileBusy);
    }


    // ---- Parser: Kennungen und einfache Nachrichten

    [Fact]
    public void Einfache_Nachrichten_werden_erkannt()
    {
        Assert.Equal(new TasksOpenMessage(), P("""{"type":"tasks-open"}"""));
        Assert.Equal(new TasksReadyMessage(), P("""{"type":"tasks-ready"}"""));
        Assert.Equal(new TaskRunNowMessage(Id), P("""{"type":"task-run-now","taskId":"0000000a"}"""));
        Assert.Equal(new TaskStopMessage(Id, RunId), P("""{"type":"task-stop","taskId":"0000000a","runId":"20261117-080000"}"""));
        Assert.Equal(new TaskSetActiveMessage(Id, false), P("""{"type":"task-set-active","taskId":"0000000a","active":false}"""));
        Assert.Equal(new TaskSetActiveMessage(Id, true), P("""{"type":"task-set-active","taskId":"0000000a","active":true}"""));
        Assert.Equal(new TaskDeleteMessage(Id), P("""{"type":"task-delete","taskId":"0000000a"}"""));
        Assert.Equal(new TaskSeenMessage(Id, "20261117-080000-2"), P("""{"type":"task-seen","taskId":"0000000a","runId":"20261117-080000-2"}"""));
        Assert.Equal(new TaskDetailRequest(Id, RunId), P("""{"type":"task-detail","taskId":"0000000a","runId":"20261117-080000"}"""));
        Assert.Equal(new TaskContinueMessage(Id, RunId), P("""{"type":"task-continue","taskId":"0000000a","runId":"20261117-080000"}"""));
        // nur die Kennung der Aufgabe; den Ordner liest der Host aus tasks.json, ein Pfad der Seite zählt nicht.
        Assert.Equal(new TaskOpenFolderMessage(Id), P("""{"type":"task-open-folder","taskId":"0000000a","folder":"C:/Windows"}"""));
        Assert.Equal("task-open-folder", WebMessageParser.TypeName(new TaskOpenFolderMessage(Id)));
        Assert.False(WebMessageParser.IsTerminalMessage(new TaskOpenFolderMessage(Id)));
        Assert.Equal(new TaskAllowMessage(Id, ["WebFetch(domain:example.com)", "Bash(git *)"]),
            P("""{"type":"task-allow","taskId":"0000000a","rules":["WebFetch(domain:example.com)","Bash(git *)"]}"""));
        Assert.Equal("task-allow", WebMessageParser.TypeName(new TaskAllowMessage(Id, ["x"])));
        Assert.False(WebMessageParser.IsTerminalMessage(new TaskSaveMessage(null, null, new Dictionary<string, string>())));
    }

    public static IEnumerable<object[]> FalscheKennungen()
    {
        // taskId: genau 8 Hex-Zeichen klein; nie ein Pfad.
        foreach (var bad in new[] { "\"0000000A\"", "\"000000a\"", "\"0000000ab\"", "\"0000000g\"", "\"..\\\\0000\"", "\"\"", "12345678", "null", "true" })
        {
            yield return ["{\"type\":\"task-run-now\",\"taskId\":" + bad + "}"];
            yield return ["{\"type\":\"task-delete\",\"taskId\":" + bad + "}"];
            yield return ["{\"type\":\"task-set-active\",\"taskId\":" + bad + ",\"active\":true}"];
            yield return ["{\"type\":\"task-stop\",\"taskId\":" + bad + ",\"runId\":\"20261117-080000\"}"];
            yield return ["{\"type\":\"task-allow\",\"taskId\":" + bad + ",\"rules\":[\"WebSearch\"]}"];
            yield return ["{\"type\":\"task-seen\",\"taskId\":" + bad + ",\"runId\":\"20261117-080000\"}"];
            yield return ["{\"type\":\"task-open-folder\",\"taskId\":" + bad + "}"];
        }
        // runId: Form eines Laufordners; nie ein Pfad.
        foreach (var bad in new[] { "\"20261117-08000\"", "\"20261317-080000\"", "\"20261117-080000-1\"", "\"20261117-080000-02\"",
                     "\"..\\\\20261117-080000\"", "\"20261117-080000\\n\"", "\"\"", "20261117", "null" })
        {
            foreach (var type in new[] { "task-stop", "task-seen", "task-detail", "task-continue" })
                yield return ["{\"type\":\"" + type + "\",\"taskId\":\"0000000a\",\"runId\":" + bad + "}"];
        }
        // fehlende Pflichtfelder
        yield return ["""{"type":"task-run-now"}"""];
        yield return ["""{"type":"task-open-folder"}"""];
        yield return ["""{"type":"task-open-folder","folder":"C:/Projekte"}"""];
        yield return ["""{"type":"task-seen","runId":"20261117-080000"}"""];
        yield return ["""{"type":"task-detail","taskId":"0000000a"}"""];
        yield return ["""{"type":"task-continue","runId":"20261117-080000"}"""];
        yield return ["""{"type":"task-stop","taskId":"0000000a"}"""];
        // active nur als Wahrheitswert
        yield return ["""{"type":"task-set-active","taskId":"0000000a"}"""];
        yield return ["""{"type":"task-set-active","taskId":"0000000a","active":"true"}"""];
        yield return ["""{"type":"task-set-active","taskId":"0000000a","active":1}"""];
        yield return ["""{"type":"task-set-active","taskId":"0000000a","active":null}"""];
    }

    [Theory]
    [MemberData(nameof(FalscheKennungen))]
    public void Kennungen_und_Pflichtfelder_streng(string json) => Assert.Null(P(json));

    // ---- gezeigter Stand „von Claude“ und der Lauf beim Erlauben

    private static string SetActive(string changedAt) =>
        "{\"type\":\"task-set-active\",\"taskId\":\"0000000a\",\"active\":true" + changedAt + "}";

    [Fact]
    public void task_set_active_mit_Stand()
    {
        // ISO mit Offset (AutoTaskStore.TryParseTime): so, wie die Seite claudeChangedAt aus tasks-state bekam.
        var shown = new DateTimeOffset(2026, 11, 17, 9, 5, 12, TimeSpan.FromHours(1));
        var message = Assert.IsType<TaskSetActiveMessage>(P(SetActive(",\"changedAt\":\"2026-11-17T09:05:12+01:00\"")));
        Assert.Equal(new TaskSetActiveMessage(Id, true, shown), message);
        Assert.Equal(TimeSpan.FromHours(1), message.ChangedAt!.Value.Offset);
        // Auch mit „Z“ und mit Bruchteilen (Form der Datei).
        Assert.Equal(shown, Assert.IsType<TaskSetActiveMessage>(P(SetActive(",\"changedAt\":\"2026-11-17T08:05:12Z\""))).ChangedAt);
        Assert.Equal(shown.AddTicks(3_456_789),
            Assert.IsType<TaskSetActiveMessage>(P(SetActive(",\"changedAt\":\"2026-11-17T09:05:12.3456789+01:00\""))).ChangedAt);
        // Pausieren darf ihn tragen (er zählt dort nicht).
        Assert.Equal(new TaskSetActiveMessage(Id, false, shown),
            P("""{"type":"task-set-active","taskId":"0000000a","active":false,"changedAt":"2026-11-17T09:05:12+01:00"}"""));

        // Fehlt oder null: kein Stand (wie bisher).
        Assert.Equal(new TaskSetActiveMessage(Id, true), P(SetActive("")));
        Assert.Null(Assert.IsType<TaskSetActiveMessage>(P(SetActive(",\"changedAt\":null"))).ChangedAt);

        // Jede andere Form verwirft die Nachricht (nie still „ohne Stand“).
        foreach (var bad in new[] { "\"gestern\"", "\"\"", "\"2026-11-17T09:05:12\"", "\"2026-11-17\"", "\"17.11.2026 09:05:12 +01:00\"",
                     "1763366712", "true", "{}", "[]", "\"\\ud800\"", "\"2026-11-17T09:05:12+01:00 \"" })
            Assert.Null(P(SetActive(",\"changedAt\":" + bad)));
    }

    [Fact]
    public void Fortsetzen_mit_gezeigtem_Stand_trotz_Bruchteilen_in_der_Datei()
    {
        // Die Datei trägt Bruchteile (AutoTaskStore.FormatTime), das Fenster zeigt Sekunden (AutoTaskView.Iso). Der Weg
        // Datei → tasks-state → Seite → task-set-active → AutoTaskEdits.SetActive darf daraus kein „veraltet“ machen.
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var now = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));
        var changed = new DateTimeOffset(2026, 11, 17, 8, 5, 12, TimeSpan.Zero).AddTicks(3_456_789);
        var task = AutoTaskStoreTests.Sample(Id) with { Active = false, AllowedTools = ["Read"], ClaudeChangedAt = changed, NeedsReview = true };
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        var mutex = @"Local\ClaudeCockpit.Tests.AutoTasks." + Guid.NewGuid().ToString("N");   // nie der echte Mutex
        Assert.NotNull(AutoTaskStore.Update(path, _ => [task], TimeSpan.FromSeconds(2), mutex));
        Assert.Contains(".3456789", File.ReadAllText(path), StringComparison.Ordinal);

        // 1. Zustand aus der gelesenen Datei, wie der Host ihn schickt.
        var read = AutoTaskStore.Read(path).Tasks.Single();
        var state = HostMessages.TasksState(AutoTaskView.State([new AutoTaskInput(read, [])], [], AutoTaskRunnerState.Self, [], now, berlin));
        string shown;
        using (var doc = JsonDocument.Parse(state))
            shown = doc.RootElement.GetProperty("tasks")[0].GetProperty("claudeChangedAt").GetString()!;
        Assert.Equal("2026-11-17T09:05:12+01:00", shown);

        // 2. Die Seite schickt den Text unverändert zurück (JSON.stringify schreibt „+“ roh).
        var message = Assert.IsType<TaskSetActiveMessage>(P(SetActive(",\"changedAt\":\"" + shown + "\"")));

        // 3. Fortsetzen unter dem Mutex mit der frisch gelesenen Liste, wie TasksWindowService.SetActiveAsync.
        var found = false;
        var stale = true;
        Assert.NotNull(AutoTaskStore.Update(path, list =>
        {
            var result = AutoTaskEdits.SetActive(list, message.TaskId, message.Active, now, message.ChangedAt, out var f, out var s);
            found = f;
            stale = s;
            return result;
        }, TimeSpan.FromSeconds(2), mutex));
        Assert.True(found);
        Assert.False(stale);
        var after = AutoTaskStore.Read(path).Tasks.Single();
        Assert.True(after.Active);
        Assert.Null(after.ClaudeChangedAt);
        Assert.False(after.NeedsReview);

        // Gegenprobe: ein Stand eine Sekunde daneben bleibt veraltet (nichts geschrieben).
        Assert.NotNull(AutoTaskStore.Update(path, _ => [task], TimeSpan.FromSeconds(2), mutex));
        var other = Assert.IsType<TaskSetActiveMessage>(P(SetActive(",\"changedAt\":\"2026-11-17T09:05:11+01:00\"")));
        var before = File.ReadAllText(path);
        Assert.NotNull(AutoTaskStore.Update(path, list =>
        {
            var result = AutoTaskEdits.SetActive(list, other.TaskId, other.Active, now, other.ChangedAt, out _, out var s);
            stale = s;
            return result;
        }, TimeSpan.FromSeconds(2), mutex));
        Assert.True(stale);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void task_allow_mit_Lauf()
    {
        const string rules = ",\"rules\":[\"WebSearch\"]";
        var withRun = Assert.IsType<TaskAllowMessage>(P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\"" + rules + ",\"runId\":\"20261117-080005-2\"}"));
        Assert.Equal(new TaskAllowMessage(Id, ["WebSearch"], "20261117-080005-2"), withRun);
        // Fehlt oder null: kein Lauf (der Ausführer erlaubt dann nur Aufgaben ohne „von Claude“).
        Assert.Null(Assert.IsType<TaskAllowMessage>(P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\"" + rules + "}")).RunId);
        Assert.Null(Assert.IsType<TaskAllowMessage>(P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\"" + rules + ",\"runId\":null}")).RunId);
        // Sonst nur in der Form eines Laufordners, nie ein Pfad.
        foreach (var bad in new[] { "\"20261117-08000\"", "\"..\\\\20261117-080000\"", "\"\"", "20261117", "true", "\"20261117-080000-1\"" })
            Assert.Null(P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\"" + rules + ",\"runId\":" + bad + "}"));
    }

    [Fact]
    public void Regeln_von_task_allow_streng()
    {
        static WebMessage? Allow(string rules) => P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\",\"rules\":" + rules + "}");

        Assert.NotNull(Allow("[\"" + new string('a', 500) + "\"]"));
        Assert.NotNull(Allow("[" + string.Join(",", Enumerable.Repeat("\"WebSearch\"", 100)) + "]"));
        foreach (var bad in new[] { "[]", "null", "\"WebSearch\"", "[1]", "[\"\"]", "[\"  \"]", "[\"a\\nb\"]", "[\"a\\u0000\"]",
                     "[\"\\ud800\"]", "[\"" + new string('a', 501) + "\"]", "[" + string.Join(",", Enumerable.Repeat("\"WebSearch\"", 101)) + "]" })
            Assert.Null(Allow(bad));
        Assert.Null(P("""{"type":"task-allow","taskId":"0000000a"}"""));
    }

    // ---- task-review mit optionalem tools

    [Fact]
    public void task_review_mit_tools()
    {
        static WebMessage? R(string tools) => P("{\"type\":\"task-review\",\"taskId\":\"0000000a\",\"action\":\"activate\"" + tools + "}");
        Assert.Null(Assert.IsType<TaskReviewMessage>(R("")).Tools);
        Assert.Equal(["Read"], Assert.IsType<TaskReviewMessage>(R(",\"tools\":[\"Read\"]")).Tools);
        Assert.Empty(Assert.IsType<TaskReviewMessage>(R(",\"tools\":[]")).Tools!);
        Assert.Null(R(",\"tools\":[1]"));
        Assert.Null(R(",\"tools\":[\" \"]"));
        Assert.Null(R(",\"tools\":\"Read\""));
        Assert.Null(R(",\"tools\":[" + string.Join(",", Enumerable.Repeat("\"Read\"", 101)) + "]"));
    }

    [Fact]
    public void task_review_Gleichheit_nach_Inhalt_der_Regeln()   // wie TaskAllowMessage und TaskRuleCheckMessage
    {
        var a = new TaskReviewMessage(Id, AutoTaskReviewAction.Activate, null, ["Read", "Bash"]);
        Assert.Equal(a, new TaskReviewMessage(Id, AutoTaskReviewAction.Activate, null, new List<string> { "Read", "Bash" }));
        Assert.NotEqual(a, new TaskReviewMessage(Id, AutoTaskReviewAction.Activate, null, ["Read"]));
        Assert.NotEqual(a, new TaskReviewMessage(Id, AutoTaskReviewAction.Activate));
        Assert.Equal(new TaskReviewMessage(Id, AutoTaskReviewAction.Activate), new TaskReviewMessage(Id, AutoTaskReviewAction.Activate));
    }

    // ---- task-review, task-rule-check, task-allow mit approval

    [Fact]
    public void task_review_mit_den_drei_Aktionen()
    {
        Assert.Equal(new TaskReviewMessage(Id, AutoTaskReviewAction.Activate), P("""{"type":"task-review","taskId":"0000000a","action":"activate"}"""));
        Assert.Equal(new TaskReviewMessage(Id, AutoTaskReviewAction.Revert), P("""{"type":"task-review","taskId":"0000000a","action":"revert"}"""));
        Assert.Equal(new TaskReviewMessage(Id, AutoTaskReviewAction.Dismiss), P("""{"type":"task-review","taskId":"0000000a","action":"dismiss"}"""));
        Assert.Equal("task-review", WebMessageParser.TypeName(new TaskReviewMessage(Id, AutoTaskReviewAction.Revert)));
        Assert.False(WebMessageParser.IsTerminalMessage(new TaskReviewMessage(Id, AutoTaskReviewAction.Revert)));
    }

    [Fact]
    public void task_review_mit_Stand_wie_task_set_active()
    {
        var shown = new DateTimeOffset(2026, 11, 17, 9, 5, 12, TimeSpan.FromHours(1));
        Assert.Equal(new TaskReviewMessage(Id, AutoTaskReviewAction.Revert, shown),
            P("""{"type":"task-review","taskId":"0000000a","action":"revert","changedAt":"2026-11-17T09:05:12+01:00"}"""));
        Assert.Null(Assert.IsType<TaskReviewMessage>(P("""{"type":"task-review","taskId":"0000000a","action":"revert","changedAt":null}""")).ChangedAt);
        Assert.Null(Assert.IsType<TaskReviewMessage>(P("""{"type":"task-review","taskId":"0000000a","action":"revert"}""")).ChangedAt);
        foreach (var bad in new[] { "\"gestern\"", "\"\"", "\"2026-11-17T09:05:12\"", "1763366712", "true", "{}" })
            Assert.Null(P("{\"type\":\"task-review\",\"taskId\":\"0000000a\",\"action\":\"dismiss\",\"changedAt\":" + bad + "}"));
    }

    [Fact]
    public void task_review_verwirft_falsche_Aktion_und_Kennung()
    {
        foreach (var bad in new[] { "\"Revert\"", "\"REVERT\"", "\" revert\"", "\"delete\"", "\"\"", "5", "null", "true", "[]", "\"\\ud800\"" })
            Assert.Null(P("{\"type\":\"task-review\",\"taskId\":\"0000000a\",\"action\":" + bad + "}"));
        Assert.Null(P("""{"type":"task-review","taskId":"0000000a"}"""));
        Assert.Null(P("""{"type":"task-review","action":"revert"}"""));
        foreach (var bad in new[] { "\"0000000A\"", "\"000000a\"", "\"..\\\\0000\"", "\"\"", "12345678", "null" })
            Assert.Null(P("{\"type\":\"task-review\",\"taskId\":" + bad + ",\"action\":\"revert\"}"));
    }

    [Fact]
    public void task_rule_check_nimmt_null_bis_hundert_Regeln()
    {
        Assert.Equal(new TaskRuleCheckMessage(["Read(*)", "Bash(git *)"]), P("""{"type":"task-rule-check","rules":["Read(*)","Bash(git *)"]}"""));
        Assert.Equal(new TaskRuleCheckMessage([]), P("""{"type":"task-rule-check","rules":[]}"""));
        Assert.Equal("task-rule-check", WebMessageParser.TypeName(new TaskRuleCheckMessage([])));
        Assert.False(WebMessageParser.IsTerminalMessage(new TaskRuleCheckMessage([])));
        static WebMessage? Check(string rules) => P("{\"type\":\"task-rule-check\",\"rules\":" + rules + "}");
        Assert.NotNull(Check("[\"" + new string('a', 500) + "\"]"));
        Assert.NotNull(Check("[" + string.Join(",", Enumerable.Repeat("\"WebSearch\"", 100)) + "]"));
        foreach (var bad in new[] { "null", "\"WebSearch\"", "[1]", "[\"\"]", "[\"  \"]", "[\"a\\nb\"]", "[\"a\\u0000\"]", "[\"\\ud800\"]",
                     "[\"" + new string('a', 501) + "\"]", "[" + string.Join(",", Enumerable.Repeat("\"WebSearch\"", 101)) + "]" })
            Assert.Null(Check(bad));
        Assert.Null(P("""{"type":"task-rule-check"}"""));
    }

    [Fact]
    public void task_allow_mit_Freigabemodus_Automatisch()
    {
        // F1 angenommen: approval nur "auto"; fehlt oder null = keiner.
        Assert.Equal(new TaskAllowMessage(Id, ["WebSearch"], null, ApprovalMode.Auto),
            P("""{"type":"task-allow","taskId":"0000000a","rules":["WebSearch"],"approval":"auto"}"""));
        Assert.Null(Assert.IsType<TaskAllowMessage>(P("""{"type":"task-allow","taskId":"0000000a","rules":["WebSearch"]}""")).Approval);
        Assert.Null(Assert.IsType<TaskAllowMessage>(P("""{"type":"task-allow","taskId":"0000000a","rules":["WebSearch"],"approval":null}""")).Approval);
        // Mit Modus darf rules leer sein, ohne bleibt 1–100.
        Assert.Equal(new TaskAllowMessage(Id, [], null, ApprovalMode.Auto),
            P("""{"type":"task-allow","taskId":"0000000a","rules":[],"approval":"auto"}"""));
        Assert.Null(P("""{"type":"task-allow","taskId":"0000000a","rules":[]}"""));
        Assert.Null(P("""{"type":"task-allow","taskId":"0000000a","rules":[],"approval":null}"""));
        // Mit Lauf zusammen.
        Assert.Equal(new TaskAllowMessage(Id, [], "20261117-080005-2", ApprovalMode.Auto),
            P("""{"type":"task-allow","taskId":"0000000a","rules":[],"runId":"20261117-080005-2","approval":"auto"}"""));
        // Jeder andere Wert verwirft die Nachricht (nie bypassPermissions, nie still „ohne Modus“).
        foreach (var bad in new[] { "\"bypassPermissions\"", "\"AUTO\"", "\"Auto\"", "\" auto\"", "\"default\"", "\"acceptEdits\"", "\"inherit\"", "\"\"",
                     "1", "true", "{}", "[]", "\"\\ud800\"" })
            Assert.Null(P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\",\"rules\":[\"WebSearch\"],\"approval\":" + bad + "}"));
        // Mit Modus bleiben die Regeln streng (Zahl, Leerraum, 101 Einträge).
        foreach (var bad in new[] { "[1]", "[\"  \"]", "null", "[" + string.Join(",", Enumerable.Repeat("\"WebSearch\"", 101)) + "]" })
            Assert.Null(P("{\"type\":\"task-allow\",\"taskId\":\"0000000a\",\"rules\":" + bad + ",\"approval\":\"auto\"}"));
    }

    [Fact]
    public void Host_task_review_result_gepinnt()
    {
        Assert.Equal("""{"type":"task-review-result","taskId":"0000000a","action":"revert","result":"beforeInvalid","fields":["name"]}""",
            HostMessages.TaskReviewResult("0000000a", AutoTaskReviewAction.Revert, "beforeInvalid", ["name"]));
        Assert.Equal("""{"type":"task-review-result","taskId":"0000000a","action":"activate","result":"done","fields":[]}""",
            HostMessages.TaskReviewResult("0000000a", AutoTaskReviewAction.Activate, AutoTaskReviewCodes.Done));
        Assert.Equal("""{"type":"task-review-result","taskId":"0000000a","action":"dismiss","result":"stale","fields":[]}""",
            HostMessages.TaskReviewResult("0000000a", AutoTaskReviewAction.Dismiss, AutoTaskReviewCodes.Stale, []));
    }

    [Fact]
    public void Host_task_rule_hints_gepinnt()
    {
        Assert.Equal("""{"type":"task-rule-hints","hints":[{"rule":"Read(*)","codes":["workdirOnly"],"broad":false}]}""",
            HostMessages.TaskRuleHints([AutoTaskRuleHints.Of("Read(*)")]));
        Assert.Equal("""{"type":"task-rule-hints","hints":[]}""", HostMessages.TaskRuleHints([]));
        // Reihenfolge der Anfrage bleibt.
        using var doc = JsonDocument.Parse(HostMessages.TaskRuleHints([AutoTaskRuleHints.Of("Bash(*)"), AutoTaskRuleHints.Of("Read(*)")]));
        var hints = doc.RootElement.GetProperty("hints");
        Assert.Equal("Bash(*)", hints[0].GetProperty("rule").GetString());
        Assert.True(hints[0].GetProperty("broad").GetBoolean());
        Assert.Equal("Read(*)", hints[1].GetProperty("rule").GetString());
    }

    // ---- task-save

    /// <summary>Gültige Aufgabe im JSON der Seite (Form von tasks.json, ohne id, createdAt, activeSince,
    /// lastScheduledRun); <paramref name="change"/> passt sie an.</summary>
    private static string Save(Action<JsonObject>? change = null)
    {
        var task = new JsonObject
        {
            ["name"] = "Nachrichten",
            ["prompt"] = "Fasse die Nachrichten von heute zusammen.",
            ["folder"] = @"C:\Projekte\Beispiel",
            ["schedule"] = new JsonObject { ["kind"] = "daily", ["times"] = new JsonArray("15:00") },
            ["model"] = null,
            ["effort"] = null,
            ["approval"] = "inherit",
            ["allowedTools"] = new JsonArray(),
            ["maxBudgetUsd"] = null,
            ["maxMinutes"] = 30,
            ["toastOnDone"] = false,
            ["active"] = true,
        };
        change?.Invoke(task);
        return "{\"type\":\"task-save\",\"task\":" + task.ToJsonString() + "}";
    }

    /// <summary>Der Entwurf zu <see cref="Save"/> ohne Änderung: <see cref="AutoTaskStoreTests.Sample"/> ohne die Felder,
    /// die nur das Cockpit setzt.</summary>
    private static AutoTask Expected(string id = "") =>
        AutoTaskStoreTests.Sample() with { Id = id, CreatedAt = default, ActiveSince = default, LastScheduledRun = null };

    private static TaskSaveMessage Saved(string json) => Assert.IsType<TaskSaveMessage>(P(json));

    [Fact]
    public void task_save_neu_und_geaendert()
    {
        var neu = Saved(Save());
        Assert.Null(neu.TaskId);
        Assert.Empty(neu.Errors);
        Assert.Equal(Expected(), neu.Draft);
        Assert.Empty(neu.Draft!.Validate());

        // Mit Kennung: eine vorhandene Aufgabe ändern.
        var changed = Saved(Save(t => t["id"] = Id));
        Assert.Equal(Id, changed.TaskId);
        Assert.Equal(Expected(Id), changed.Draft);
        Assert.Equal(Expected(), Saved(Save(t => t["id"] = null)).Draft);   // null = fehlt = neu

        // Felder, die nur das Cockpit setzt, gelten aus der Seite nie; unbekannte Schlüssel zählen nicht.
        var ignored = Saved(Save(t =>
        {
            t["createdAt"] = "2020-01-01T00:00:00+01:00";
            t["activeSince"] = "2020-01-01T00:00:00+01:00";
            t["lastScheduledRun"] = "2020-01-01T00:00:00+01:00";
            t["describe"] = "täglich um 15:00";
            t["runs"] = new JsonArray();
        }));
        Assert.Equal(Expected(), ignored.Draft);

        // Alle Felder gesetzt
        var full = Saved(Save(t =>
        {
            t["model"] = "sonnet";
            t["effort"] = "high";
            t["approval"] = "acceptEdits";
            t["allowedTools"] = new JsonArray("WebFetch(domain:example.com)", "Bash(git *)");
            t["maxBudgetUsd"] = 0.5m;
            t["maxMinutes"] = 45;
            t["toastOnDone"] = true;
            t["active"] = false;
            t["schedule"] = new JsonObject
            {
                ["kind"] = "everyWeeks", ["interval"] = 2, ["times"] = new JsonArray("09:00", "15:30"), ["startDate"] = "2026-11-17",
                ["days"] = new JsonArray(1, 5),
            };
        }));
        Assert.Equal(Expected() with
        {
            Model = "sonnet", Effort = "high", Approval = ApprovalMode.AcceptEdits,
            AllowedTools = ["WebFetch(domain:example.com)", "Bash(git *)"], MaxBudgetUsd = 0.5m, MaxMinutes = 45, ToastOnDone = true,
            Active = false,
            Schedule = new AutoTaskSchedule(ScheduleKind.EveryWeeks, 2, [new TimeOnly(9, 0), new TimeOnly(15, 30)],
                new DateOnly(2026, 11, 17), Days: [DayOfWeek.Monday, DayOfWeek.Friday]),
        }, full.Draft);

        // Leeres Modell und leerer Effort = Claudes Standard (das Formular schickt "").
        var empty = Saved(Save(t => { t["model"] = ""; t["effort"] = ""; }));
        Assert.Null(empty.Draft!.Model);
        Assert.Null(empty.Draft.Effort);
    }

    [Fact]
    public void task_save_fremde_Kennung_verwirft_die_Nachricht()
    {
        foreach (var bad in new JsonNode?[] { "ABCDEF12", "1234", "", "0000000a ", "../00000", 12345678, true, new JsonArray() })
            Assert.Null(P(Save(t => t["id"] = bad?.DeepClone())));
        Assert.Null(P("""{"type":"task-save","task":{"id":"\ud800"}}"""));
        // Ohne Aufgabe als Objekt gibt es nichts zu melden.
        Assert.Null(P("""{"type":"task-save"}"""));
        Assert.Null(P("""{"type":"task-save","task":null}"""));
        Assert.Null(P("""{"type":"task-save","task":[]}"""));
        Assert.Null(P("""{"type":"task-save","task":"x"}"""));
    }

    public static IEnumerable<object[]> Formfehler()
    {
        static object[] Case(string field, string key, string json) => [field, key, json];
        yield return Case("name", "name", "5");
        yield return Case("name", "name", "null");
        yield return Case("prompt", "prompt", "[]");
        yield return Case("folder", "folder", "false");
        yield return Case("schedule", "schedule", "null");
        yield return Case("schedule", "schedule", "\"daily\"");
        yield return Case("schedule", "schedule", """{"kind":"hourly"}""");
        yield return Case("schedule", "schedule", """{"times":["15:00"]}""");
        yield return Case("schedule", "schedule", """{"kind":"daily","times":["25:00"]}""");
        yield return Case("schedule", "schedule", """{"kind":"daily","times":"15:00"}""");
        yield return Case("schedule", "schedule", """{"kind":"weekdays","days":[7],"times":["08:00"]}""");
        yield return Case("schedule", "schedule", """{"kind":"everyHours","interval":"4","startTime":"08:00"}""");
        yield return Case("schedule", "schedule", """{"kind":"once","onceAt":"2026-11-20T15:00+01:00"}""");
        yield return Case("schedule", "schedule", """{"kind":"everyDays","interval":2,"times":["15:00"],"startDate":"17.11.2026"}""");
        // Jahre außerhalb 2000–9000: die Datei könnte die Aufgabe sonst nicht mehr lesen.
        yield return Case("schedule", "schedule", """{"kind":"everyDays","interval":2,"times":["15:00"],"startDate":"1999-12-31"}""");
        yield return Case("schedule", "schedule", """{"kind":"once","onceAt":"9001-01-01T00:00"}""");
        // zu groß: mehr Uhrzeiten, als der Mindestabstand von 1 Stunde zulässt, mehr als 7 Wochentage
        yield return Case("schedule", "schedule", "{\"kind\":\"daily\",\"times\":[" + string.Join(",", Enumerable.Range(0, 25).Select(i => $"\"{i % 24:00}:{i / 24:00}\"")) + "]}");
        yield return Case("schedule", "schedule", """{"kind":"weekdays","days":[1,2,3,4,5,6,0,1],"times":["08:00"]}""");
        yield return Case("model", "model", "5");
        yield return Case("effort", "effort", "{}");
        yield return Case("approval", "approval", "\"bypassPermissions\"");
        yield return Case("approval", "approval", "\"Inherit\"");
        yield return Case("approval", "approval", "null");
        yield return Case("allowedTools", "allowedTools", "\"WebSearch\"");
        yield return Case("allowedTools", "allowedTools", "[1]");
        yield return Case("allowedTools", "allowedTools", "null");
        yield return Case("allowedTools", "allowedTools", "[\"" + new string('a', 501) + "\"]");
        yield return Case("allowedTools", "allowedTools", "[" + string.Join(",", Enumerable.Repeat("\"WebSearch\"", 101)) + "]");
        yield return Case("maxBudgetUsd", "maxBudgetUsd", "\"1\"");
        yield return Case("maxBudgetUsd", "maxBudgetUsd", "1e400");
        yield return Case("maxMinutes", "maxMinutes", "\"30\"");
        yield return Case("maxMinutes", "maxMinutes", "30.5");
        yield return Case("maxMinutes", "maxMinutes", "null");
        yield return Case("toastOnDone", "toastOnDone", "0");
        yield return Case("toastOnDone", "toastOnDone", "null");
        yield return Case("active", "active", "\"ja\"");
        yield return Case("active", "active", "null");
    }

    [Theory]
    [MemberData(nameof(Formfehler))]
    public void task_save_Formfehler_je_Feld(string field, string key, string json)
    {
        var saved = Saved(Save(t => t[key] = JsonNode.Parse(json)));
        Assert.Null(saved.Draft);
        Assert.Equal([field], saved.Errors.Keys);
        Assert.False(string.IsNullOrWhiteSpace(saved.Errors[field]));

        // Ein fehlendes Pflichtfeld meldet sich ebenso (Pflicht wie in tasks.json).
        if (key is "model" or "effort" or "maxBudgetUsd") return;   // optional
        var missing = Saved(Save(t => t.Remove(key)));
        Assert.Null(missing.Draft);
        Assert.Equal([field], missing.Errors.Keys);
    }

    [Fact]
    public void task_save_mehrere_Formfehler_und_ungueltiger_Text()
    {
        var saved = Saved(Save(t => { t["name"] = 1; t["maxMinutes"] = "x"; t["active"] = null; }));
        Assert.Null(saved.Draft);
        Assert.Equal(["active", "maxMinutes", "name"], saved.Errors.Keys.Order(StringComparer.Ordinal));
        // Ein einzelnes Ersatzzeichen in einem Feld ist ein Formfehler dieses Felds (kein Absturz, keine stille Ersetzung).
        var text = Saved(Save().Replace("\"Nachrichten\"", "\"\\ud800\"", StringComparison.Ordinal));
        Assert.Null(text.Draft);
        Assert.Equal(["name"], text.Errors.Keys);
    }

    [Fact]
    public void task_save_prueft_Grenzen_und_Takt_erst_mit_Validate()
    {
        // Die Form stimmt, der Inhalt nicht: Entwurf geht an den Host, AutoTask.Validate meldet die Felder.
        var saved = Saved(Save(t =>
        {
            t["name"] = new string('n', AutoTask.NameMax + 1);
            t["prompt"] = "";
            t["folder"] = @"\\server\freigabe";
            t["schedule"] = new JsonObject { ["kind"] = "daily", ["times"] = new JsonArray() };
            t["maxMinutes"] = 3;
            t["maxBudgetUsd"] = -1;
            t["model"] = "-x";
            t["allowedTools"] = new JsonArray("Bash(a),Read");
        }));
        Assert.Empty(saved.Errors);
        var errors = saved.Draft!.Validate();
        Assert.Equal(["allowedTools", "folder", "maxBudgetUsd", "maxMinutes", "model", "name", "prompt", "schedule"],
            errors.Keys.Order(StringComparer.Ordinal));
        // 24 Uhrzeiten und 7 Wochentage sind die Grenze der Form.
        Assert.Empty(Saved(Save(t => t["schedule"] = JsonNode.Parse("{\"kind\":\"daily\",\"times\":["
            + string.Join(",", Enumerable.Range(0, 24).Select(i => $"\"{i:00}:00\"")) + "]}"))).Errors);
        Assert.Empty(Saved(Save(t => t["schedule"] = JsonNode.Parse("""{"kind":"weekdays","days":[1,2,3,4,5,6,0],"times":["08:00"]}"""))).Errors);
    }

    [Fact]
    public void task_save_liest_die_Form_der_Datei_und_der_Ansicht()
    {
        var task = AutoTaskStoreTests.Sample() with
        {
            Schedule = new AutoTaskSchedule(ScheduleKind.Once, OnceAt: new DateTime(2026, 11, 20, 15, 0, 0)),
            Model = "opus", AllowedTools = ["WebSearch"], MaxBudgetUsd = 1.25m, LastScheduledRun = new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.FromHours(1)),
        };
        // 1. Der Eintrag, wie AutoTaskStore ihn in tasks.json schreibt.
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        // Eigener Mutex, nie der echte der Aufgaben-Datei.
        Assert.NotNull(AutoTaskStore.Update(path, _ => [task], TimeSpan.FromSeconds(2),
            @"Local\ClaudeCockpit.Tests.AutoTasks." + Guid.NewGuid().ToString("N")));
        var entry = JsonNode.Parse(File.ReadAllText(path))!["tasks"]![0]!.ToJsonString();
        var fromFile = Saved("{\"type\":\"task-save\",\"task\":" + entry + "}");
        Assert.Equal(task.Id, fromFile.TaskId);
        Assert.Equal(task, fromFile.Draft! with { CreatedAt = task.CreatedAt, ActiveSince = task.ActiveSince, LastScheduledRun = task.LastScheduledRun });

        // 2. Die Aufgabe, wie das Fenster sie in tasks-state bekommt (Formular „Ändern“ schickt sie zurück).
        var view = JsonSerializer.Serialize(AutoTaskView.Definition(task), Json.Web);
        var fromView = Saved("{\"type\":\"task-save\",\"task\":" + view + "}");
        Assert.Empty(fromView.Errors);
        Assert.Equal(fromFile.Draft, fromView.Draft);
    }

    // ---- Host → JS: task-select

    [Fact]
    public void Host_Nachricht_task_select_waehlt_den_Lauf()
    {
        Assert.Equal("""{"type":"task-select","taskId":"0000000a","runId":"20261117-080000"}""", HostMessages.TaskSelect(Id, RunId));
        Assert.Equal("""{"type":"task-select","taskId":"0000000a","runId":"20261117-080000-2"}""", HostMessages.TaskSelect(Id, "20261117-080000-2"));
        // Nur geprüfte Kennungen (ToastTarget.TryGetTaskRun); alles andere ist ein Fehler des Hosts.
        Assert.Throws<ArgumentException>(() => HostMessages.TaskSelect("../x", RunId));
        Assert.Throws<ArgumentException>(() => HostMessages.TaskSelect(Id, @"..\20261117-080000"));
        Assert.Throws<ArgumentNullException>(() => HostMessages.TaskSelect(null!, RunId));
    }

    // ---- task-preview

    [Fact]
    public void task_preview_liest_den_Takt_wie_task_save()
    {
        var ok = Assert.IsType<TaskPreviewRequest>(P("""{"type":"task-preview","schedule":{"kind":"everyHours","interval":4,"startTime":"08:00"}}"""));
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.EveryHours, 4, StartTime: new TimeOnly(8, 0)), ok.Schedule);
        Assert.Null(ok.Error);
        // Inhaltlich falsch: der Host meldet den Satz von Validate (AutoTaskView.Preview).
        var gap = Assert.IsType<TaskPreviewRequest>(P("""{"type":"task-preview","schedule":{"kind":"daily","times":["09:00","09:30"]}}"""));
        Assert.NotNull(gap.Schedule);
        Assert.Null(gap.Error);
        // Form falsch: kein Takt, aber ein Grund (die Seite bekommt eine Antwort).
        var bad = Assert.IsType<TaskPreviewRequest>(P("""{"type":"task-preview","schedule":{"kind":"daily","times":["9 Uhr"]}}"""));
        Assert.Null(bad.Schedule);
        Assert.False(string.IsNullOrWhiteSpace(bad.Error));
        // Ohne Takt als Objekt: verworfen.
        Assert.Null(P("""{"type":"task-preview"}"""));
        Assert.Null(P("""{"type":"task-preview","schedule":null}"""));
        Assert.Null(P("""{"type":"task-preview","schedule":"daily"}"""));
    }

    [Fact]
    public void task_preview_nimmt_einen_Ordner_nach_der_Pfadregel()
    {
        var ok = Assert.IsType<TaskPreviewRequest>(P("""{"type":"task-preview","schedule":{"kind":"manual"},"folder":"C:\\Projekt\\.\\a"}"""));
        Assert.Equal(@"C:\Projekt\a", ok.Folder);
        // Fehlt, ist kein Text oder besteht die Pfadregel nicht (leer, relativ, UNC, Gerätepfad): ignoriert, die Vorschau bleibt.
        string[] ignored =
        [
            """{"type":"task-preview","schedule":{"kind":"manual"}}""",
            """{"type":"task-preview","schedule":{"kind":"manual"},"folder":null}""",
            """{"type":"task-preview","schedule":{"kind":"manual"},"folder":7}""",
            """{"type":"task-preview","schedule":{"kind":"manual"},"folder":""}""",
            """{"type":"task-preview","schedule":{"kind":"manual"},"folder":"rel\\x"}""",
            """{"type":"task-preview","schedule":{"kind":"manual"},"folder":"\\\\server\\s\\x"}""",
            """{"type":"task-preview","schedule":{"kind":"manual"},"folder":"\\\\?\\C:\\x"}""",
        ];
        foreach (var json in ignored)
        {
            var request = Assert.IsType<TaskPreviewRequest>(P(json));
            Assert.Null(request.Folder);
            Assert.NotNull(request.Schedule);
        }
    }
}
