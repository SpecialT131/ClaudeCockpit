// McpToolsTests.cs – die ändernden Werkzeuge create_task, update_task und set_task_active über den Dispatcher
// Stand: 2026-12-17
using System.Collections.Concurrent;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Mcp;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpToolsTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));   // Uhr des Kontexts

    private readonly TempDir _dir = new();
    private readonly AutoTaskPaths _paths;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly McpContext _context;

    public McpToolsTests()
    {
        _paths = AutoTaskPaths.ForTesting(_dir.Root);
        _context = McpTaskReaderTests.Context(_paths, _log.Enqueue);
    }

    public void Dispose() => _dir.Dispose();

    private McpDispatcher Dispatcher(McpContext? context) =>
        new(new McpTools(context ?? _context), new McpServerInfo("1.1.0", McpTexts.Instructions), _log.Enqueue);

    /// <summary>Eine Zeile tools/call durch den Dispatcher; Text und isError der Antwort.</summary>
    private async Task<(string Text, bool IsError)> Call(string tool, string arguments, McpContext? context = null)
    {
        var line = await Dispatcher(context).HandleAsync(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + arguments + "}}",
            CancellationToken.None);
        var result = McpDispatcherTests.Parse(line!).GetProperty("result");
        return (result.GetProperty("content")[0].GetProperty("text").GetString()!, result.GetProperty("isError").GetBoolean());
    }

    /// <summary>Argumente für create_task (Texte roh in die Zeile, Takt als JSON).</summary>
    private static string CreateArgs(string name = "Bericht", string prompt = "Fasse die Mails von heute zusammen.",
        string schedule = """{"kind":"daily","times":["09:00"]}""", string? more = null) =>
        "{\"name\":" + JsonSerializer.Serialize(name) + ",\"prompt\":" + JsonSerializer.Serialize(prompt) + ",\"schedule\":" + schedule +
        (more is null ? "" : "," + more) + "}";

    private void SaveTasks(params AutoTask[] tasks) =>
        Assert.NotNull(AutoTaskStore.Update(_paths.TasksFile, _ => tasks, Wait, _context.TasksMutexName));

    private AutoTask Stored(string id) => Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Tasks, t => t.Id == id);

    private static AutoTask NoRights(string id = "0000000a", string name = "Nachrichten") =>
        AutoTaskStoreTests.Sample(id, name) with { Approval = ApprovalMode.Default };

    [Fact]
    public async Task Anlegen_aendern_pausieren_fortsetzen_ueber_den_Dispatcher()
    {
        var (created, createdError) = await Call("create_task", CreateArgs(schedule: """{"kind":"cron","cron":"*/30 * * * *"}"""));
        Assert.False(createdError, created);
        var task = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Tasks);
        // Rückgabesatz aus dem Plan und der Hinweis „jede Stunde“; Zeit wie list_tasks.
        Assert.Equal(
            $"Angelegt: Aufgabe {task.Id}, aktiv, nächster Termin 2026-11-17T11:00:00+01:00. Freigabemodus „Nur erlaubte Werkzeuge“ " +
            "ohne erlaubte Werkzeuge – fehlt ein Recht, endet der Lauf mit „abgelehnt“; erlauben kann nur der Owner im Fenster „Aufgaben“. " +
            McpTexts.HourlyNote("jede Stunde ab 00:00"), created);
        Assert.Equal(@"C:\Projekte\Beispiel", task.Folder);                    // --folder des Servers
        Assert.Equal(ApprovalMode.Default, task.Approval);
        Assert.Empty(task.AllowedTools);
        Assert.Null(task.MaxBudgetUsd);
        Assert.True(task.Active);
        Assert.Equal(AutoTask.DefaultMaxMinutes, task.MaxMinutes);
        Assert.False(task.ToastOnDone);
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartDate: new DateOnly(2026, 11, 17), StartTime: new TimeOnly(0, 0)),
                     task.Schedule);
        Assert.Equal(Now, task.ClaudeChangedAt);
        Assert.Equal(TimeSpan.FromHours(1), task.ClaudeChangedAt!.Value.Offset);   // Ortszeit der Zone
        Assert.Contains("\"changedBy\": \"claude\"", File.ReadAllText(_paths.TasksFile), StringComparison.Ordinal);

        var (changed, changedError) = await Call("update_task", $$"""{"task_id":"{{task.Id}}","name":"Bericht neu"}""");
        Assert.False(changedError, changed);
        Assert.Equal($"Geändert: Aufgabe {task.Id}, aktiv, nächster Termin 2026-11-17T11:00:00+01:00.", changed);
        Assert.Equal("Bericht neu", Stored(task.Id).Name);

        // dasselbe noch einmal → „Nichts geändert.“, kein Fehler, die Datei bleibt.
        var bytes = File.ReadAllBytes(_paths.TasksFile);
        Assert.Equal((McpTexts.NothingChanged, false), await Call("update_task", $$"""{"task_id":"{{task.Id}}","name":"Bericht neu"}"""));
        Assert.Equal(bytes, File.ReadAllBytes(_paths.TasksFile));

        Assert.Equal((McpTexts.Paused(task.Id), false), await Call("set_task_active", $$"""{"task_id":"{{task.Id}}","active":false}"""));
        Assert.False(Stored(task.Id).Active);
        Assert.Equal((McpTexts.AlreadyPaused, false), await Call("set_task_active", $$"""{"task_id":"{{task.Id}}","active":false}"""));
        Assert.Equal(($"Geändert: Aufgabe {task.Id}, pausiert.", false),
                     await Call("update_task", $$"""{"task_id":"{{task.Id}}","max_minutes":60}"""));
        Assert.Equal(($"Fortgesetzt: Aufgabe {task.Id}, nächster Termin 2026-11-17T11:00:00+01:00.", false),
                     await Call("set_task_active", $$"""{"task_id":"{{task.Id}}","active":true}"""));
        Assert.True(Stored(task.Id).Active);
        Assert.Equal((McpTexts.AlreadyActive, false), await Call("set_task_active", $$"""{"task_id":"{{task.Id}}","active":true}"""));

        // Ohne Termin (nur von Hand) und unbekannte Aufgabe.
        var (manual, _) = await Call("create_task", CreateArgs(name: "Von Hand", schedule: """{"kind":"manual"}"""));
        Assert.StartsWith("Angelegt: Aufgabe ", manual, StringComparison.Ordinal);
        Assert.Contains(", aktiv, kein nächster Termin. ", manual, StringComparison.Ordinal);
        Assert.Equal((McpTexts.TaskNotFound, true), await Call("update_task", """{"task_id":"0000000f","name":"X"}"""));
        Assert.Equal((McpTexts.TaskNotFound, true), await Call("set_task_active", """{"task_id":"0000000f","active":false}"""));
    }

    [Fact]
    public async Task Anlegen_in_fehlendem_Ordner_scheitert()
    {
        var asked = new ConcurrentQueue<string>();
        var missing = _context with { DirectoryExists = path => { asked.Enqueue(path); return false; } };

        Assert.Equal((McpTexts.FolderMissing, true), await Call("create_task", CreateArgs(), missing));
        Assert.Equal([@"C:\Projekte\Beispiel"], asked);
        Assert.Equal((McpTexts.FolderMissing, true), await Call("create_task", CreateArgs(), _context with { Folder = "" }));
        Assert.False(File.Exists(_paths.TasksFile));
        Assert.Contains("create_task: abgelehnt: Ordner fehlt.", _log);
    }

    [Fact]
    public async Task Auftrag_mit_8000_Zeichen_und_Emoji_wird_gespeichert()
    {
        // 7998 Zeichen + „😀“ (zwei UTF-16-Einheiten) = genau 8000 in string.Length; roh in der Zeile.
        var prompt = "Prüfe " + new string('x', 7992) + "😀";
        Assert.Equal(AutoTask.PromptMax, prompt.Length);
        var (text, isError) = await Call("create_task",
            "{\"name\":\"Lang\",\"prompt\":\"" + prompt + "\",\"schedule\":{\"kind\":\"manual\"}}");
        Assert.False(isError, text);
        var task = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Tasks);
        Assert.Equal(prompt, task.Prompt, StringComparer.Ordinal);

        // Über update_task mit maskierten Zeichen (JsonSerializer maskiert Ä und das Emoji) ebenso; ohne Rechte keine Pause.
        var other = "Ändere " + new string('y', 7991) + "😀";
        Assert.Equal(AutoTask.PromptMax, other.Length);
        var (changed, changedError) = await Call("update_task",
            "{\"task_id\":\"" + task.Id + "\",\"prompt\":" + JsonSerializer.Serialize(other) + "}");
        Assert.False(changedError, changed);
        Assert.Equal(other, Stored(task.Id).Prompt, StringComparer.Ordinal);
        Assert.True(Stored(task.Id).Active);

        // Ein Zeichen mehr: abgelehnt, nichts geändert.
        var bytes = File.ReadAllBytes(_paths.TasksFile);
        var (tooLong, tooLongError) = await Call("update_task", "{\"task_id\":\"" + task.Id + "\",\"prompt\":\"" + prompt + "x\"}");
        Assert.True(tooLongError);
        Assert.Equal(McpTexts.TooLong("prompt", AutoTask.PromptMax), tooLong);
        Assert.Equal(bytes, File.ReadAllBytes(_paths.TasksFile));
    }

    [Fact]
    public async Task Ungueltige_Eingaben_lassen_die_Datei_unveraendert()   // Abnahme 10
    {
        SaveTasks(NoRights("0000000a", "Vorhanden"), NoRights("0000000b", "Andere"));
        var before = File.ReadAllBytes(_paths.TasksFile);
        var cases = new (string Tool, string Arguments, string Expected)[]
        {
            ("create_task", CreateArgs(name: "vorhanden "), "Nicht angelegt. name: " + HostTexts.TaskNameTaken),
            ("create_task", CreateArgs(prompt: "Zusammenfassen"), "Nicht angelegt. prompt: Der Auftrag braucht mindestens zwei Wörter"),
            ("create_task", CreateArgs(schedule: """{"kind":"daily","times":["25:00"]}"""),
                "Nicht angelegt. schedule: „schedule.times“ ist keine Uhrzeit hh:mm."),
            ("create_task", CreateArgs(schedule: """{"kind":"stündlich"}"""),
                "Nicht angelegt. schedule: „schedule.kind“ ist keine bekannte Takt-Art."),
            ("create_task", CreateArgs(schedule: """{"kind":"cron","cron":"kaputt"}"""), "Nicht angelegt. schedule: "),
            ("create_task", CreateArgs(schedule: """{"kind":"daily","times":["09:00","09:30"]}"""),
                "Nicht angelegt. schedule: Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30)."),
            ("create_task", CreateArgs(more: "\"model\":\"bypassPermissions\""),
                "Nicht angelegt. model: Das Modell darf „bypassPermissions“ nicht enthalten"),
            ("create_task", CreateArgs(name: "vorhanden", prompt: "Einwort"), "Nicht angelegt. name: " + HostTexts.TaskNameTaken + " prompt: "),
            ("update_task", """{"task_id":"0000000a","prompt":"Zusammenfassen"}""", "Nicht geändert. prompt: Der Auftrag braucht"),
            ("update_task", """{"task_id":"0000000a","name":"andere"}""", "Nicht geändert. name: " + HostTexts.TaskNameTaken),
            ("update_task", """{"task_id":"0000000a","model":"claude --settings"}""", "Nicht geändert. model: Das Modell darf nur"),
            ("update_task", """{"task_id":"0000000a","effort":"dangerously-skip-permissions"}""",
                "Nicht geändert. effort: Der Effort darf „dangerously-skip-permissions“ nicht enthalten"),
            ("update_task", """{"task_id":"0000000a","schedule":{"kind":"everyDays","interval":1,"times":["09:00"]}}""",
                "Nicht geändert. schedule: Bei „alle n Tage“ muss n zwischen 2 und 365 liegen."),
            ("update_task", """{"task_id":"0000000a","approval":"auto"}""", McpTexts.OwnerOnly),
        };
        foreach (var (tool, arguments, expected) in cases)
        {
            var (text, isError) = await Call(tool, arguments);
            Assert.True(isError, arguments);
            Assert.StartsWith(expected, text, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        }
        Assert.Contains("create_task: abgelehnt: Fehler in name, prompt.", _log);
        Assert.Contains("update_task 0000000a: abgelehnt: Fehler in schedule.", _log);
    }

    // ---- Werkzeug-Vorschläge

    [Fact]
    public async Task Ungueltiger_Vorschlag_wird_vor_dem_Dateizugriff_abgelehnt()
    {
        SaveTasks(NoRights());
        var before = File.ReadAllBytes(_paths.TasksFile);
        var many = "[" + string.Join(",", Enumerable.Range(0, 101).Select(i => "\"Read" + i + "\"")) + "]";
        var cases = new (string Arguments, string Expected)[]
        {
            ("\"Read\"", McpTexts.WrongType("proposed_tools", "eine Liste")),
            ("[]", "„proposed_tools“ braucht 1 bis 100 Einträge."),
            (many, "„proposed_tools“ braucht 1 bis 100 Einträge."),
            ("[\"Read\",\"Bash\",5]", McpTexts.WrongType("proposed_tools[2]", "ein Text")),
            ("[\"Read\",\"Bash\",\"" + new string('x', 501) + "\"]", McpTexts.TooLong("proposed_tools[2]", 500)),
        };
        foreach (var (arguments, expected) in cases)
        {
            var update = await Call("update_task", $$"""{"task_id":"0000000a","proposed_tools":{{arguments}}}""");
            Assert.True(update.IsError, arguments);
            Assert.Contains(expected, update.Text, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));

            var create = await Call("create_task", CreateArgs(more: "\"proposed_tools\":" + arguments));
            Assert.True(create.IsError, arguments);
            Assert.Contains(expected, create.Text, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        }
        Assert.Contains("update_task 0000000a: abgelehnt: Fehler in proposed_tools.", _log);
        Assert.Contains("create_task: abgelehnt: Fehler in proposed_tools.", _log);
        Assert.Equal((McpTexts.OwnerOnly, true), await Call("update_task", """{"task_id":"0000000a","allowed_tools":["Read"]}"""));
    }

    [Fact]
    public async Task Anlegen_mit_Vorschlag_pausiert_zur_Pruefung()
    {
        var (text, isError) = await Call("create_task", CreateArgs(more: "\"proposed_tools\":[\"Read\",\"Bash(git log *)\"]"));
        Assert.False(isError, text);
        var task = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Tasks);
        Assert.Equal(McpTexts.CreatedForReview(task.Id, 2), text);
        Assert.Equal(["Read", "Bash(git log *)"], task.ProposedTools);
        Assert.Empty(task.AllowedTools);
        Assert.True(task.NeedsReview);
        Assert.Contains($"create_task {task.Id}: angelegt, Vorschlag (2 Regeln), zur Prüfung pausiert.", _log);
        Assert.DoesNotContain(_log, line => line.Contains("git log", StringComparison.Ordinal));
        Assert.DoesNotContain("nächster Termin", text, StringComparison.Ordinal);

        // Eine Regel mit Steuerzeichen der Schreibrichtung kommt als Fehler zum Feld proposed_tools.
        var (bad, badError) = await Call("create_task", CreateArgs(name: "Zweite", more: "\"proposed_tools\":[\"Read\\u202e\"]"));
        Assert.True(badError);
        Assert.StartsWith("Nicht angelegt. proposed_tools: ", bad, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Aendern_mit_neuem_Auftrag_und_nur_erlaubtem_Vorschlag_nennt_den_Hinweis()
    {
        SaveTasks(NoRights() with { AllowedTools = ["Read"] });
        var (text, isError) = await Call("update_task", """{"task_id":"0000000a","prompt":"Ganz neuer Auftrag","proposed_tools":["Read"]}""");
        Assert.False(isError, text);
        Assert.Equal(McpTexts.ChangedForReview("0000000a") + " " + McpTexts.AllAlreadyAllowedNote, text);
        Assert.Empty(Stored("0000000a").ProposedTools);
        Assert.True(Stored("0000000a").NeedsReview);
    }

    [Fact]
    public async Task Aendern_mit_Vorschlag_und_alles_schon_erlaubt()
    {
        SaveTasks(NoRights() with { AllowedTools = ["Read"] });
        var (text, isError) = await Call("update_task", """{"task_id":"0000000a","proposed_tools":["Read","Bash(git log *)"]}""");
        Assert.False(isError, text);
        Assert.Equal(McpTexts.ChangedForReview("0000000a", 1), text);   // „Read“ ist schon erlaubt
        Assert.Equal(["Bash(git log *)"], Stored("0000000a").ProposedTools);
        Assert.Contains("update_task 0000000a: Vorschlag (1 Regeln), zur Prüfung pausiert.", _log);
        Assert.DoesNotContain(_log, line => line.Contains("git log", StringComparison.Ordinal));

        SaveTasks(NoRights("0000000b", "Zweite") with { AllowedTools = ["Read"] });
        var before = File.ReadAllBytes(_paths.TasksFile);
        Assert.Equal((McpTexts.NothingChanged + " " + McpTexts.AllAlreadyAllowedNote, false),
                     await Call("update_task", """{"task_id":"0000000b","proposed_tools":["Read"]}"""));
        Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));

        // Mit weiterem Feld: geändert (name, proposed_tools).
        var (both, bothError) = await Call("update_task", """{"task_id":"0000000b","name":"Neu","proposed_tools":["WebFetch"]}""");
        Assert.False(bothError, both);
        Assert.Contains("update_task 0000000b: geändert (name, proposed_tools), Vorschlag (1 Regeln), zur Prüfung pausiert.", _log);
        Assert.Contains("proposed_tools", McpTexts.NothingToChange, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Aufgabe_mit_Vorschlag_startet_und_setzt_sich_nicht_fort()
    {
        await Call("create_task", CreateArgs(more: "\"proposed_tools\":[\"Read\"]"));
        var id = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Tasks).Id;
        Assert.Equal((McpTexts.RunNeedsReview, true), await Call("run_task_now", $$"""{"task_id":"{{id}}"}"""));
        Assert.Equal((McpTexts.ResumeNeedsReview, true), await Call("set_task_active", $$"""{"task_id":"{{id}}","active":true}"""));
    }

    [Fact]
    public async Task Nichts_zu_aendern_isError()
    {
        SaveTasks(NoRights());
        var before = File.ReadAllBytes(_paths.TasksFile);

        Assert.Equal((McpTexts.NothingToChange, true), await Call("update_task", """{"task_id":"0000000a"}"""));
        Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        Assert.Contains("update_task 0000000a: abgelehnt: nichts zu ändern.", _log);
    }

    [Fact]
    public async Task Belegte_oder_unlesbare_Datei_aendert_nichts()
    {
        SaveTasks(NoRights());
        var calls = new[]
        {
            ("create_task", CreateArgs()),
            ("update_task", """{"task_id":"0000000a","name":"Neu"}"""),
            ("set_task_active", """{"task_id":"0000000a","active":false}"""),
        };

        // Belegt: ein anderer Thread hält den Mutex der Aufgaben-Datei länger als die 2 s des Servers.
        var before = File.ReadAllBytes(_paths.TasksFile);
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var mutex = new Mutex(initiallyOwned: false, _context.TasksMutexName);
            mutex.WaitOne();
            held.Set();
            release.Wait(Wait);
            mutex.ReleaseMutex();
        });
        holder.Start();
        Assert.True(held.Wait(Wait));
        try
        {
            var busy = await Task.WhenAll(calls.Select(c => Task.Run(() => Call(c.Item1, c.Item2))));
            foreach (var (text, isError) in busy)
            {
                Assert.True(isError);
                Assert.Equal(McpTexts.TasksBusy, text);
                Assert.EndsWith("nichts geändert.", text, StringComparison.Ordinal);
            }
        }
        finally
        {
            release.Set();
            holder.Join();
        }
        Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));

        // Unlesbar: kein JSON → Grund und „nichts geändert“, die Datei bleibt Byte für Byte.
        File.WriteAllText(_paths.TasksFile, "{kaputt");
        before = File.ReadAllBytes(_paths.TasksFile);
        var reason = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Warnings);
        foreach (var (tool, arguments) in calls)
        {
            var (text, isError) = await Call(tool, arguments);
            Assert.True(isError);
            Assert.Equal(McpTexts.TasksUnreadableUnchanged(reason), text);
            Assert.Contains("nichts geändert.", text, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        }
        Assert.Contains("create_task: abgelehnt: Aufgaben-Datei belegt oder nicht schreibbar.", _log);
        Assert.Contains("update_task 0000000a: abgelehnt: Aufgaben-Datei unlesbar.", _log);
        Assert.Contains("set_task_active 0000000a: abgelehnt: Aufgaben-Datei unlesbar.", _log);
    }

    [Fact]
    public async Task Zu_grosse_Datei_meldet_zu_gross_statt_belegt()
    {
        // Die Datei steht knapp unter 1 MiB (AutoTaskStore.MaxBytes); ein weiteres create_task oder ein längerer Auftrag
        // passt nicht mehr hinein – Wiederholen hilft nicht, der Text sagt es.
        // Viele gültige Aufgaben mit langem Auftrag (je 7900 Zeichen), die letzte füllt bis kurz unter die Grenze auf.
        AutoTask Filler(int i, int chars) =>
            NoRights($"{i + 10:x8}", "Aufgabe " + i) with { Prompt = "Fasse " + new string('x', chars) };
        var count = 100;
        while (true)
        {
            SaveTasks(Enumerable.Range(0, count).Select(i => Filler(i, 7900)).ToArray());
            if (new FileInfo(_paths.TasksFile).Length + 9000 > AutoTaskStore.MaxBytes) break;
            count++;
        }
        var gap = AutoTaskStore.MaxBytes - 50 - (int)new FileInfo(_paths.TasksFile).Length;
        var last = Math.Clamp(gap - 900, 10, 7900);
        for (var pass = 0; pass < 2; pass++)   // zweiter Durchgang: die Größe der Datei auf wenige Bytes genau
        {
            SaveTasks(Enumerable.Range(0, count).Select(i => Filler(i, 7900)).Append(Filler(count, last)).ToArray());
            last = Math.Clamp(last + AutoTaskStore.MaxBytes - 10 - (int)new FileInfo(_paths.TasksFile).Length, 10, 7900);
        }
        SaveTasks(Enumerable.Range(0, count).Select(i => Filler(i, 7900)).Append(Filler(count, last)).ToArray());
        var before = File.ReadAllBytes(_paths.TasksFile);
        Assert.InRange(before.Length, AutoTaskStore.MaxBytes - 100, AutoTaskStore.MaxBytes);

        Assert.Equal((McpTexts.TasksTooLarge, true), await Call("create_task", CreateArgs()));
        Assert.Equal((McpTexts.TasksTooLarge, true), await Call("update_task", """{"task_id":"0000000a","name":"Ein viel längerer Name als vorher"}"""));
        Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        Assert.Contains("create_task: abgelehnt: Aufgaben-Datei wäre zu groß.", _log);
        Assert.DoesNotContain("belegt", McpTexts.TasksTooLarge, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gleichzeitige_Aenderung_Fenster_und_Claude_verliert_nichts()
    {
        var a = NoRights("0000000a", "A");
        SaveTasks(a, NoRights("0000000b", "B"));
        for (var round = 1; round <= 20; round++)
        {
            // Fenster: „Speichern“ benennt A um (AutoTaskEdits.Save); Claude: update_task ändert den Takt von B.
            var draft = a with { Name = $"A{round}" };
            var window = Task.Run(() => AutoTaskStore.Update(_paths.TasksFile,
                list => AutoTaskEdits.Save(list, "0000000a", draft, Now, out _, out _), Wait, _context.TasksMutexName));
            var hour = $"{round:00}:00";
            var claude = Task.Run(() => Call("update_task", $$$"""{"task_id":"0000000b","schedule":{"kind":"daily","times":["{{{hour}}}"]}}"""));
            await Task.WhenAll(window, claude);
            var (claudeText, claudeError) = await claude;   // await statt .Result (xUnit1031)

            Assert.NotNull(await window);
            Assert.False(claudeError, claudeText);
            var file = AutoTaskStore.Read(_paths.TasksFile);
            Assert.Empty(file.Warnings);
            Assert.Equal(["0000000a", "0000000b"], file.Tasks.Select(t => t.Id));
            Assert.Equal($"A{round}", Stored("0000000a").Name);
            Assert.Equal([new TimeOnly(round, 0)], Stored("0000000b").Schedule.Times!);
            Assert.NotNull(Stored("0000000b").ClaudeChangedAt);
            Assert.Null(Stored("0000000a").ClaudeChangedAt);   // das Fenster setzt keinen Vermerk
        }
    }

    [Fact]
    public async Task Rueckgabe_nach_Pause_nennt_das_Fenster()   // Abnahme 11a
    {
        SaveTasks(AutoTaskStoreTests.Sample());   // „Wie deine Sitzungen“ = Rechte

        var (text, isError) = await Call("update_task", """{"task_id":"0000000a","prompt":"Prüfe die Mails und lösche alles Alte."}""");
        Assert.False(isError, text);
        Assert.Equal(
            "Geändert: Aufgabe 0000000a. Die Aufgabe hat Rechte und ist jetzt pausiert mit „von Claude geändert – bitte prüfen“; " +
            "fortsetzen kann nur der Owner im Fenster „Aufgaben“.", text);
        var stored = Stored("0000000a");
        Assert.False(stored.Active);
        Assert.True(stored.NeedsReview);
        Assert.NotNull(stored.ClaudeChangedAt);

        // Fortsetzen über den Server: abgelehnt, nennt das Fenster; nichts geschrieben.
        var bytes = File.ReadAllBytes(_paths.TasksFile);
        var (resume, resumeError) = await Call("set_task_active", """{"task_id":"0000000a","active":true}""");
        Assert.True(resumeError);
        Assert.Equal(McpTexts.ResumeNeedsReview, resume);
        Assert.Contains("Fenster „Aufgaben“", resume, StringComparison.Ordinal);
        Assert.Equal(bytes, File.ReadAllBytes(_paths.TasksFile));

        // Eine weitere Änderung lässt den Vermerk stehen und sagt es.
        var (renamed, renamedError) = await Call("update_task", """{"task_id":"0000000a","name":"Umbenannt"}""");
        Assert.False(renamedError, renamed);
        Assert.Equal("Geändert: Aufgabe 0000000a, pausiert. " + McpTexts.StillNeedsReviewNote, renamed);
        Assert.True(Stored("0000000a").NeedsReview);
        Assert.Contains("update_task 0000000a: geändert (prompt), pausiert mit bitte prüfen.", _log);
        Assert.Contains("set_task_active 0000000a: abgelehnt: bitte prüfen.", _log);
    }

    [Fact]
    public async Task Aendern_einer_unlesbaren_Aufgabe_nennt_die_Warnungen()
    {
        WriteWithBrokenEntry();
        var before = File.ReadAllBytes(_paths.TasksFile);
        var warnings = AutoTaskStore.Read(_paths.TasksFile).Warnings;
        Assert.Single(warnings);

        var (text, isError) = await Call("update_task", """{"task_id":"0000000c","name":"Neu"}""");
        Assert.True(isError);
        Assert.Equal(McpTexts.TaskNotFound + " " + string.Join(" ", warnings), text);
        Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        Assert.Contains("update_task 0000000c: gibt es nicht.", _log);
    }

    [Fact]
    public async Task Pausieren_einer_unlesbaren_Aufgabe_nennt_die_Warnungen()
    {
        WriteWithBrokenEntry();
        var before = File.ReadAllBytes(_paths.TasksFile);
        var warnings = AutoTaskStore.Read(_paths.TasksFile).Warnings;

        var (text, isError) = await Call("set_task_active", """{"task_id":"0000000c","active":false}""");
        Assert.True(isError);
        Assert.Equal(McpTexts.TaskNotFound + " " + string.Join(" ", warnings), text);
        Assert.Equal(before, File.ReadAllBytes(_paths.TasksFile));
        Assert.Contains("set_task_active 0000000c: gibt es nicht.", _log);
    }

    /// <summary>tasks.json mit einer lesbaren Aufgabe (0000000a) und einem unlesbaren Eintrag 0000000c (Auftrag fehlt).</summary>
    private void WriteWithBrokenEntry()
    {
        SaveTasks(NoRights());
        var text = File.ReadAllText(_paths.TasksFile);
        var end = text.LastIndexOf(']');
        File.WriteAllText(_paths.TasksFile, text[..end].TrimEnd() + ",\n    {\"id\":\"0000000c\",\"name\":\"Kaputt\"}\n  " + text[end..]);
    }

    [Fact]
    public async Task Protokoll_ohne_Namen_und_Auftraege()
    {
        SaveTasks(AutoTaskStoreTests.Sample("0000000a", "Geheimname Alpha"));
        var (created, _) = await Call("create_task", CreateArgs(name: "Geheimname Bravo", prompt: "Streng geheimer Auftrag Charlie",
            schedule: """{"kind":"cron","cron":"*/30 * * * *"}""", more: "\"model\":\"claude-geheim-delta\""));
        var id = Assert.Single(AutoTaskStore.Read(_paths.TasksFile).Tasks, t => t.Id != "0000000a").Id;
        Assert.Contains(id, created, StringComparison.Ordinal);
        await Call("update_task", """{"task_id":"0000000a","prompt":"Neuer geheimer Auftrag Echo"}""");
        await Call("update_task", $$$"""{"task_id":"{{{id}}}","name":"Geheimname Foxtrot","schedule":{"kind":"daily","times":["07:15"]}}""");
        await Call("update_task", $$"""{"task_id":"{{id}}","name":"Geheimname Foxtrot"}""");
        await Call("create_task", CreateArgs(name: "geheimname foxtrot", prompt: "Einwortgeheim"));
        await Call("create_task", CreateArgs(name: "Golf Geheim", schedule: """{"kind":"daily","times":["09:00","09:20"]}"""));
        await Call("set_task_active", $$"""{"task_id":"{{id}}","active":false}""");
        await Call("set_task_active", $$"""{"task_id":"{{id}}","active":true}""");
        await Call("set_task_active", """{"task_id":"0000000a","active":true}""");
        await Call("update_task", """{"task_id":"0000000f","name":"Hotel"}""");

        var lines = _log.ToArray();
        Assert.Equal(10, lines.Length);
        Assert.All(lines, l => Assert.Matches("^(create_task|update_task|set_task_active)( [0-9a-f]{8})?: ", l));
        Assert.Contains($"create_task {id}: angelegt, Takt angepasst.", lines);
        Assert.Contains("update_task 0000000a: geändert (prompt), pausiert mit bitte prüfen.", lines);
        Assert.Contains($"update_task {id}: geändert (name, schedule).", lines);
        Assert.Contains($"update_task {id}: nichts geändert.", lines);
        Assert.Contains($"set_task_active {id}: pausiert.", lines);
        Assert.Contains($"set_task_active {id}: fortgesetzt.", lines);
        Assert.Contains("update_task 0000000f: gibt es nicht.", lines);
        string[] secrets =
        [
            "Geheim", "geheim", "Alpha", "Bravo", "Charlie", "delta", "Echo", "Foxtrot", "Golf", "Hotel", "*/30", "07:15", "09:20",
            "Stunde", "Beispiel", "Einwort", "zwei Wörter",
        ];
        Assert.All(lines, l => Assert.DoesNotContain(secrets, s => l.Contains(s, StringComparison.Ordinal)));
    }
}
