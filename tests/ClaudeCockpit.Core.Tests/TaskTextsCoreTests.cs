// TaskTextsCoreTests.cs – Texttyp TaskTexts I in beiden Sprachen: Beschreibung des Takts, Vorschau, Freigabe, Ausgabe, Entwurf
// Stand: 2026-12-19
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskTextsCoreTests
{
    private static IDisposable Use(string culture) => UiText.Use(UiLanguage.En, CultureInfo.GetCultureInfo(culture));

    private static readonly TimeOnly T8 = new(8, 0);
    private static readonly TimeOnly T15 = new(15, 0);
    private static readonly TimeOnly T18 = new(18, 0);
    private static readonly TimeOnly T12 = new(12, 0);

    private static readonly AutoTaskSchedule[] Samples =
    [
        new(ScheduleKind.EveryHours, 1, StartTime: T8),
        new(ScheduleKind.EveryHours, 5, StartTime: T8, StartDate: new DateOnly(2026, 12, 1)),
        new(ScheduleKind.Daily, Times: [T8, T12, T18]),
        new(ScheduleKind.EveryDays, 3, Times: [T8], StartDate: new DateOnly(2026, 12, 1)),
        new(ScheduleKind.Weekdays, Times: [T8], Days: [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday]),
        new(ScheduleKind.EveryWeeks, 1, Times: [T8], Days: [DayOfWeek.Sunday]),
        new(ScheduleKind.EveryWeeks, 2, Times: [T8, T15], Days: [DayOfWeek.Monday, DayOfWeek.Wednesday], StartDate: new DateOnly(2026, 12, 1)),
        new(ScheduleKind.Monthly, DayOfMonth: 0, Times: [new TimeOnly(9, 0)]),
        new(ScheduleKind.Monthly, DayOfMonth: 5, Times: [T8]),
        new(ScheduleKind.Monthly),
        new(ScheduleKind.Once, OnceAt: new DateTime(2026, 12, 24, 15, 30, 0)),
        new(ScheduleKind.Once),
        new(ScheduleKind.Cron, Cron: " 0 9 1-7 * 1 "),
        new(ScheduleKind.Manual),
    ];

    // ---------- Beschreibung des Takts ----------

    [Fact]
    public void Describe_deutsch_wortgleich()
    {
        string[] expected =
        [
            "jede Stunde ab 08:00",
            "alle 5 Stunden ab 08:00 am 01.12.2026",
            "täglich um 08:00, 12:00 und 18:00",
            "alle 3 Tage um 08:00 ab 01.12.2026",
            "Mo–Fr um 08:00",
            "jede Woche So um 08:00",
            "alle 2 Wochen Mo, Mi um 08:00 und 15:00 ab 01.12.2026",
            "monatlich am letzten Tag um 09:00",
            "monatlich am 5. um 08:00",
            "monatlich",
            "einmalig am 24.12.2026 um 15:30",
            "einmalig",
            "Cron 0 9 1-7 * 1",
            "nur von Hand",
        ];
        for (var i = 0; i < Samples.Length; i++)
            Assert.Equal(expected[i], Samples[i].Describe());
        Assert.Equal("unbekannter Takt", (Samples[0] with { Kind = (ScheduleKind)99 }).Describe());
        Assert.Equal("Cron ", new AutoTaskSchedule(ScheduleKind.Cron).Describe());
        Assert.Equal("Mo, Mi, Fr", DaysOf(DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday));
        Assert.Equal("Mo–Mi, Fr", DaysOf(DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Friday));
        Assert.Equal("Mo–Fr", TaskTexts.German.DayRange("Mo", "Fr"));
        Assert.Equal(["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"], TaskTexts.German.WeekdaysShort);
    }

    private static string DaysOf(params DayOfWeek[] days) => new AutoTaskSchedule(ScheduleKind.Weekdays, Days: days).Describe();

    [Fact]
    public void MonthlyOn_englisch_mit_Ordinalzahl()
    {
        (int Day, string Expected)[] cases =
        [
            (1, "1st"), (2, "2nd"), (3, "3rd"), (4, "4th"), (10, "10th"), (11, "11th"), (12, "12th"), (13, "13th"),
            (14, "14th"), (20, "20th"), (21, "21st"), (22, "22nd"), (23, "23rd"), (24, "24th"), (30, "30th"), (31, "31st"),
        ];
        using var lang = Use("en-US");
        foreach (var (day, expected) in cases)
            Assert.Equal($"monthly on the {expected}", TaskTexts.English.MonthlyOn(day));
        Assert.Equal("monatlich am 21.", TaskTexts.German.MonthlyOn(21));
    }

    [Fact]
    public void Describe_englisch_folgt_dem_Profil()
    {
        string[] us =
        [
            "every hour starting at 8:00 AM",
            "every 5 hours starting at 8:00 AM on 12/1/2026",
            "daily at 8:00 AM, 12:00 PM and 6:00 PM",
            "every 3 days at 8:00 AM from 12/1/2026",
            "Mon–Fri at 8:00 AM",
            "every week on Sun at 8:00 AM",
            "every 2 weeks on Mon, Wed at 8:00 AM and 3:00 PM from 12/1/2026",
            "monthly on the last day at 9:00 AM",
            "monthly on the 5th at 8:00 AM",
            "monthly",
            "once on 12/24/2026 at 3:30 PM",
            "once",
            "Cron 0 9 1-7 * 1",
            "manual only",
        ];
        using (Use("en-US"))
        {
            for (var i = 0; i < Samples.Length; i++)
                Assert.Equal(Normalize(us[i]), Normalize(Samples[i].Describe()));
            Assert.Equal("unknown schedule", (Samples[0] with { Kind = (ScheduleKind)99 }).Describe());
            Assert.Equal(["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], TaskTexts.Current.WeekdaysShort);
        }
        using (Use("en-GB"))
        {
            Assert.Equal("Mon–Fri at 08:00", Samples[4].Describe());
            Assert.Equal("daily at 08:00, 12:00 and 18:00", Samples[2].Describe());
            Assert.Equal("once on 24/12/2026 at 15:30", Samples[10].Describe());
        }
    }

    // ICU setzt in „8:00 AM“ ein schmales geschütztes Leerzeichen; die Erwartung steht mit gewöhnlichem.
    private static string Normalize(string text) => text.Replace('\u202F', ' ').Replace('\u00A0', ' ');

    [Fact]
    public void Describe_englisch_ohne_deutsche_Zeichen_und_Woerter()
    {
        var words = GermanWords();
        using var lang = Use("en-US");
        foreach (var schedule in Samples)
        {
            var text = schedule.Describe();
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(text), "deutsches Wort in: " + text);
        }
    }

    // ---------- Vorschau ----------

    [Fact]
    public void Vorschau_Takt_fehlt_aus_TaskCheckTexts()
    {
        var now = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal("Der Takt fehlt.", AutoTaskView.Preview(null, null, now, TimeZoneInfo.Utc).Error);
        using (Use("en-US"))
        {
            var preview = AutoTaskView.Preview(null, null, now, TimeZoneInfo.Utc);
            Assert.Equal(TaskCheckTexts.English.ScheduleMissing, preview.Error);
            Assert.Equal("The schedule is missing.", preview.Error);
            var ok = AutoTaskView.Preview(new AutoTaskSchedule(ScheduleKind.Daily, Times: [T8]), null, now, TimeZoneInfo.Utc);
            Assert.Equal("daily at 8:00 AM", Normalize(ok.Describe!));
        }
    }

    // ---------- Freigabe (InheritedModeText) ----------

    [Fact]
    public void InheritedModeText_deutsch_wortgleich()
    {
        var de = TaskTexts.German;
        Assert.Equal("bei dir: unbekannt", de.InheritedUnknown);
        Assert.Equal("bei dir: Nachfragen (nichts eingetragen)", de.InheritedNotSet);
        Assert.Equal("; im Lauf wie „Nur erlaubte Werkzeuge“", de.InRunSuffix);
        Assert.Equal("Nachfragen", de.ModeWord("default"));
        Assert.Equal("Nachfragen", de.ModeWord("manual"));
        Assert.Equal("Dateien ändern erlaubt", de.ModeWord("acceptEdits"));
        Assert.Equal("nur planen", de.ModeWord("plan"));
        Assert.Equal("Auto mit Claudes Prüfer", de.ModeWord("auto"));
        Assert.Equal("nur erlaubte Werkzeuge", de.ModeWord("dontAsk"));
        Assert.Equal("volle Rechte ohne Rückfrage", de.ModeWord("bypassPermissions"));
        Assert.Null(de.ModeWord("neuerModus"));
        Assert.Equal("wirkt im Projekt nicht", de.NotEffectiveInProject);
        Assert.Equal("von der Verwaltung gesperrt", de.LockedByManagement);
        Assert.Equal("von der Verwaltung vorgegeben", de.SourceLabel(PermissionDefaults.SourceManaged));
        Assert.Equal("im Projekt lokal eingetragen", de.SourceLabel(PermissionDefaults.SourceLocal));
        Assert.Equal("im Projekt eingetragen", de.SourceLabel(PermissionDefaults.SourceProject));
        Assert.Null(de.SourceLabel(PermissionDefaults.SourceUser));
        Assert.Equal("bei dir: Nachfragen (eingetragen ist auto, wirkt im Projekt nicht)",
            de.InheritedIneffective("Nachfragen", "auto", de.NotEffectiveInProject));
        Assert.Equal("bei dir: nur planen (plan)", de.InheritedWithMode("nur planen", "plan", null));
        Assert.Equal("bei dir: nur planen (plan, im Projekt eingetragen)", de.InheritedWithMode("nur planen", "plan", "im Projekt eingetragen"));
        Assert.Equal("bei dir: neuerModus", de.InheritedOther("neuerModus", null));
        Assert.Equal("bei dir: neuerModus (im Projekt eingetragen)", de.InheritedOther("neuerModus", "im Projekt eingetragen"));
        // Über AutoTaskView: gleiche Sätze wie bisher.
        Assert.Equal("bei dir: Nachfragen (default); im Lauf wie „Nur erlaubte Werkzeuge“",
            AutoTaskView.InheritedModeText(new("default", PermissionDefaults.SourceUser, null)));
    }

    [Fact]
    public void InheritedModeText_englisch()
    {
        using var lang = Use("en-US");
        Assert.Equal("for you: unknown", AutoTaskView.InheritedModeText(null));
        Assert.Equal("for you: Ask (nothing set); in a run like \"Allowed tools only\"", AutoTaskView.InheritedModeText(new(null, null, null)));
        Assert.Equal("for you: Ask (default); in a run like \"Allowed tools only\"",
            AutoTaskView.InheritedModeText(new("default", PermissionDefaults.SourceUser, null)));
        Assert.Equal("for you: Ask (manual, set by managed settings); in a run like \"Allowed tools only\"",
            AutoTaskView.InheritedModeText(new("manual", PermissionDefaults.SourceManaged, null)));
        Assert.Equal("for you: Auto with Claude's reviewer (set to bypassPermissions, has no effect in the project)",
            AutoTaskView.InheritedModeText(new("auto", PermissionDefaults.SourceLocal, "bypassPermissions")));
        Assert.Equal("for you: Auto with Claude's reviewer (set to bypassPermissions, locked by managed settings)",
            AutoTaskView.InheritedModeText(new("auto", PermissionDefaults.SourceManaged, "bypassPermissions")));
        Assert.Equal("for you: plan only (plan, set in the project)", AutoTaskView.InheritedModeText(new("plan", PermissionDefaults.SourceProject, null)));
        Assert.Equal("for you: newMode", AutoTaskView.InheritedModeText(new("newMode", PermissionDefaults.SourceUser, null)));
        Assert.Equal("for you: newMode (set locally in the project)", AutoTaskView.InheritedModeText(new("newMode", PermissionDefaults.SourceLocal, null)));

        var words = GermanWords();
        var en = TaskTexts.English;
        string[] all =
        [
            en.InheritedUnknown, en.InheritedNotSet, en.InRunSuffix, en.NotEffectiveInProject, en.LockedByManagement,
            en.SourceLabel(PermissionDefaults.SourceManaged)!, en.SourceLabel(PermissionDefaults.SourceLocal)!,
            en.SourceLabel(PermissionDefaults.SourceProject)!, en.ModeWord("default")!, en.ModeWord("acceptEdits")!, en.ModeWord("plan")!,
            en.ModeWord("auto")!, en.ModeWord("dontAsk")!, en.ModeWord("bypassPermissions")!,
        ];
        foreach (var text in all)
        {
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(text), "deutsches Wort in: " + text);
        }
    }

    // ---------- Ausgabe des Laufs ----------

    private static string WriteOutput(params string[] lines)
    {
        var path = Path.Combine(Path.GetTempPath(), "cc-tasktexts-" + Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        return path;
    }

    private const string Init =
        """{"type":"system","subtype":"init","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d","model":"claude-pruef-1","permissionMode":"default"}""";

    [Fact]
    public void Ausgabe_ohne_Ergebnis_englisch()
    {
        var path = WriteOutput(Init);
        try
        {
            Assert.Equal("Claude endete ohne Ergebnis (Exit-Code 3).", AutoTaskOutputReader.Read(path, 3).ErrorText);
            Assert.Equal("Claude endete ohne Ergebnis (Exit-Code 3).", TaskTexts.German.EndedWithoutResult(3));
            using var lang = Use("en-US");
            var outcome = AutoTaskOutputReader.Read(path, 3);
            Assert.Equal(AutoTaskRunState.Error, outcome.State);
            Assert.Equal("Claude ended without a result (exit code 3).", outcome.ErrorText);
            Assert.Equal("Claude ended without a result (exit code 3).", outcome.Summary);
            Assert.Equal("Claude ended without a result (exit code 1234).", TaskTexts.English.EndedWithoutResult(1234));   // ohne Gruppierung: der Wert ist ein Code
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Ausgabe_subtype_fehlt_in_Sprache_des_Lesers()
    {
        var path = WriteOutput(Init, """{"type":"result","is_error":true,"result":"Boom","session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""");
        var noProblem = WriteOutput(Init, """{"type":"result","is_error":true,"session_id":"6f1d2c3b-0a4e-4b5f-9c8d-7e6f5a4b3c2d"}""");
        try
        {
            Assert.Equal("subtype fehlt: Boom", AutoTaskOutputReader.Read(path, 0).ErrorText);
            Assert.Equal("subtype fehlt", AutoTaskOutputReader.Read(noProblem, 0).ErrorText);
            using var lang = Use("en-US");
            Assert.Equal("subtype missing: Boom", AutoTaskOutputReader.Read(path, 0).ErrorText);
            Assert.Equal("subtype missing", AutoTaskOutputReader.Read(noProblem, 0).ErrorText);
        }
        finally { File.Delete(path); File.Delete(noProblem); }
    }

    // ---------- Entwurf aus Claudes Planung ----------

    [Fact]
    public void Entwurf_Hinweise_englisch()
    {
        var now = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
        var cron = new SessionCron("c1a2b3", "*/5 * * * *", true, "\u0001\u0002 \n");
        Assert.Equal("Claudes Planung", AutoTaskDrafts.FallbackName);
        Assert.Equal("Claudes Planung läuft öfter als einmal je Stunde; eine Aufgabe läuft höchstens stündlich – vorgeschlagen ist deshalb „jede Stunde“.",
            AutoTaskDrafts.TooFrequent);
        using var lang = Use("en-US");
        var draft = AutoTaskDrafts.FromCron(cron, @"C:\Projects\Example", null, now, out var warning);
        Assert.Equal("Claude's plan", draft.Name);
        Assert.Equal("Claude's plan", AutoTaskDrafts.FallbackName);
        Assert.Equal(AutoTaskDrafts.TooFrequent, warning);
        Assert.Equal("Claude's plan runs more than once an hour; a task runs at most hourly – so \"every hour\" is suggested.", warning);
        var words = GermanWords();
        foreach (var text in new[] { AutoTaskDrafts.FallbackName, AutoTaskDrafts.TooFrequent })
        {
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(text), "deutsches Wort in: " + text);
        }
    }

    // ---------- Meldungen des Hosts ----------

    private static string[] HostMessages(string folder = @"C:\Arbeit\Projekt") =>
    [
        HostTexts.TasksFileBusy, HostTexts.TasksFileBusyAction, HostTexts.TasksFileUnreadable, HostTexts.CentralTaskElsewhere,
        HostTexts.TaskRunGone, HostTexts.TaskNotResumable, HostTexts.TaskFolderMissing(folder), HostTexts.TasksNotPickedUp,
        HostTexts.TasksNotPickedUpByRunner, HostTexts.TasksRequestFailed, HostTexts.TaskContinueFailed, HostTexts.TasksChangeFailed,
    ];

    [Fact]
    public void Meldungen_deutsch_wortgleich()
    {
        // Literale aus HostTexts.cs von main (Z. 791–860), nicht Aufrufe des neuen Typs.
        string[] expected =
        [
            "Aufgaben-Datei gerade belegt oder nicht lesbar (zu groß?) – bitte erneut speichern",
            "Aufgaben-Datei gerade belegt – bitte noch einmal versuchen.",
            "Die Aufgaben-Datei ist unlesbar und bleibt unverändert – erst nach einer Reparatur lässt sich wieder etwas ändern.",
            "Dieses Gespräch ist schon in einem anderen Programm offen – die Zentrale setzt es nicht ein zweites Mal fort.",
            "Den Lauf gibt es nicht mehr.",
            "Dieser Lauf lässt sich nicht im Gespräch fortsetzen: Er ist nicht beendet oder hat keine Sitzung.",
            @"Der Ordner der Aufgabe fehlt: C:\Arbeit\Projekt",
            "Kein Cockpit führt Aufgaben aus: Die Anfrage wurde in 10 s nicht abgeholt und zurückgenommen.",
            "Der Ausführer hat die Anfrage in 2 Minuten nicht abgeholt; sie wurde zurückgenommen – bitte noch einmal versuchen.",
            "Die Anfrage an den Ausführer ließ sich nicht schreiben; Einzelheiten stehen im Protokoll.",
            "Das neue Cockpit ließ sich nicht starten; Einzelheiten stehen im Protokoll.",
            "Das ging nicht; Einzelheiten stehen im Protokoll.",
        ];
        Assert.Equal(expected, HostMessages());
    }

    [Fact]
    public void Ordner_wird_einmal_gekuerzt_und_geglaettet()
    {
        var folder = "C:\\" + new string('x', 400) + "\nZeile";
        var text = HostTexts.TaskFolderMissing(folder);
        Assert.Equal("Der Ordner der Aufgabe fehlt: " + TextUtil.Clip(TextUtil.Flatten(folder), 300), text);
        Assert.DoesNotContain('\n', text);
        using (Use("en-US"))
        {
            var en = HostTexts.TaskFolderMissing(folder);
            Assert.EndsWith(TextUtil.Clip(TextUtil.Flatten(folder), 300), en);
        }
    }

    [Fact]
    public void Meldungen_englisch_ohne_deutsche_Zeichen()
    {
        using var _ = Use("en-US");
        string[] expected =
        [
            "Task file busy or unreadable (too large?) – please save again",
            "Task file busy right now – please try again.",
            "The task file is unreadable and stays unchanged – nothing can be changed again until it is repaired.",
            "This conversation is already open in another program – the Hub does not resume it a second time.",
            "That run no longer exists.",
            "This run cannot be resumed as a conversation: it has not ended or has no session.",
            @"The task's folder is missing: C:\Projects\Alpha",
            "No Cockpit is running tasks: the request was not picked up within 10 s and was withdrawn.",
            "The runner did not pick up the request within 2 minutes; it was withdrawn – please try again.",
            "The request to the runner could not be written; details are in the log.",
            "The new Cockpit could not be started; details are in the log.",
            "That did not work; details are in the log.",
        ];
        var actual = HostMessages(@"C:\Projects\Alpha");
        Assert.Equal(expected, actual);
        var words = GermanWords();
        foreach (var text in actual)
        {
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(text), "deutsches Wort in: " + text);
        }
    }

    [Fact]
    public void Fassaden_gleich_TaskTexts()
    {
        foreach (var language in new[] { UiLanguage.De, UiLanguage.En })
        {
            using var _ = UiText.Use(language, CultureInfo.GetCultureInfo(language == UiLanguage.En ? "en-US" : "de-DE"));
            var t = TaskTexts.Current;
            Assert.Equal(HostTexts.TasksFileBusy, t.FileBusy);
            Assert.Equal(HostTexts.TasksFileBusyAction, t.FileBusyAction);
            Assert.Equal(HostTexts.TasksFileUnreadable, t.FileUnreadable);
            Assert.Equal(HostTexts.CentralTaskElsewhere, t.Elsewhere);
            Assert.Equal(HostTexts.TaskRunGone, t.RunGone);
            Assert.Equal(HostTexts.TaskNotResumable, t.NotResumable);
            Assert.Equal(HostTexts.TaskFolderMissing("abc"), t.FolderMissing("abc"));
            Assert.Equal(HostTexts.TasksNotPickedUp, t.NotPickedUp);
            Assert.Equal(HostTexts.TasksNotPickedUpByRunner, t.NotPickedUpByRunner);
            Assert.Equal(HostTexts.TasksRequestFailed, t.RequestFailed);
            Assert.Equal(HostTexts.TaskContinueFailed, t.ContinueFailed);
            Assert.Equal(HostTexts.TasksChangeFailed, t.ChangeFailed);
        }
    }

    // ---------- Ordner-Hinweis und Toast ----------

    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly DateTimeOffset HintStart = new(2026, 12, 2, 8, 15, 0, TimeSpan.FromHours(1));

    private static AutoTask HintTask(string folder = @"C:\Projekte\Berichte") => AutoTaskStoreTests.Sample("0000000a", "Berichte") with
    {
        Folder = folder,
        Approval = ApprovalMode.AcceptEdits,
    };

    private static string? HintOf(AutoTask? task, params AutoTaskDenial[] denials) =>
        AutoTaskFolderHint.Build("0000000a", task, HintStart, Berlin, denials);

    [Fact]
    public void Ordnerhinweis_deutsch_wortgleich()
    {
        // Literal aus dem Code von main (71e2491c), nicht aus dem neuen Typ; zwei Befehle plus „… und 4 weitere“, Ziel außerhalb
        var denials = new[] { new AutoTaskDenial("Bash", "cd", "cd C:/Andere/x && ls") }
            .Concat(Enumerable.Range(1, 6).Select(i => new AutoTaskDenial("PowerShell", "cd", $"cd d{i}"))).ToArray();
        var expected = string.Join("\n",
            "Hinweis aus dem Claude Cockpit zur automatischen Aufgabe „Berichte“ (Kennung 0000000a, Ordner C:\\Projekte\\Berichte), Lauf vom 02.12.2026, 08:15.",
            "",
            "Claude Code hat in diesem Lauf diese Befehle abgelehnt. Sie wechseln mit cd, pushd oder Set-Location den Ordner:",
            "- Bash: cd C:/Andere/x && ls",
            "- PowerShell: cd d1",
            "- PowerShell: cd d2",
            "- PowerShell: cd d3",
            "- PowerShell: cd d4",
            "- … und 2 weitere",
            "",
            "Warum keine Regel hilft: Läufe automatischer Aufgaben haben niemanden, der eine Rückfrage beantwortet. Einen Befehl, der den Ordner wechselt und danach schreibt oder git aufruft, lässt Claude Code dort ohne Rückfrage nicht zu, und keine Regel unter „Erlaubte Werkzeuge“ ändert das – auch nicht Bash(cd *).",
            "",
            "Bitte passe den Auftrag der Aufgabe an (Server cockpit-aufgaben, Werkzeug update_task, Feld prompt; ohne den Server ändert der Nutzer den Auftrag im Cockpit mit „Bearbeiten“ – dann gib ihm den neuen Auftrag als Text) und nimm diese Anweisung auf:",
            "„Benutze in Bash- und PowerShell-Befehlen nie cd, pushd oder Set-Location, auch nicht mit && oder in Klammern. Gib Pfade vollständig oder relativ zum Arbeitsordner an, z. B. mkdir \"sub/neu\", git -C \"sub\" status, npm --prefix \"sub\" test, Get-ChildItem -LiteralPath \"sub\". Dateien in anderen Ordnern liest du mit dem Werkzeug Read und vollem Pfad.“",
            "",
            "Dazu:",
            "- Erlaubte Werkzeuge, Freigabemodus und Ordner der Aufgabe ändert nur der Nutzer im Cockpit. Nenne ihm die Regeln, die die neuen Befehle brauchen – einzeln und eng, z. B. Bash(mkdir *). git -C braucht Bash(git *); Bash(git status *) passt nicht auf git -C \"sub\" status. Keine Regel Bash(cd *): Sie ist nie nötig und hilft nicht.",
            "- Liegt die Arbeit in einem anderen Ordner als C:\\Projekte\\Berichte, ist es besser, den Ordner der Aufgabe dorthin zu setzen: Schreiben außerhalb des Ordners der Aufgabe lässt keine Regel zu. Lesen dort geht mit dem Werkzeug Read und einer Regel wie Read(//c/Pfad/**).",
            "- Diese Befehle wechseln in Ordner außerhalb von C:\\Projekte\\Berichte: C:/Andere/x (zum Lesen: Read(//c/Andere/x/**))",
            "- Die Aufgabe hat erlaubte Werkzeuge oder einen eigenen Freigabemodus: Nach deiner Änderung pausiert das Cockpit sie, bis der Nutzer sie im Cockpit prüft und aktiviert. Sag ihm das.");
        Assert.Equal(expected, HintOf(HintTask(), denials));
        // ohne Aufgabe und ohne Startzeit
        Assert.StartsWith("Hinweis aus dem Claude Cockpit zu einer automatischen Aufgabe (Kennung 0000000a), Lauf ohne Startzeit.\n",
            AutoTaskFolderHint.Build("0000000a", null, null, Berlin, [new AutoTaskDenial("Bash", "cd", "cd x && ls")]), StringComparison.Ordinal);
    }

    [Fact]
    public void Ordnerhinweis_englisch_ohne_deutsche_Zeichen()
    {
        using var _ = Use("en-US");
        var denials = new[] { new AutoTaskDenial("Bash", "cd", "cd C:/Other/x && ls") }
            .Concat(Enumerable.Range(1, 6).Select(i => new AutoTaskDenial("PowerShell", "cd", $"cd d{i}"))).ToArray();
        var text = HintOf(HintTask(@"C:\Projects\Reports") with { Name = "Reports" }, denials)!;
        var lines = text.Split('\n');
        Assert.Equal("Note from Claude Cockpit about the automatic task \"Reports\" (ID 0000000a, folder C:\\Projects\\Reports), run from 12/2/2026, 8:15 AM.", lines[0]);
        Assert.Contains("- … and 2 more", lines);
        Assert.Contains("e.g. `mkdir \"sub/new\"`, `git -C \"sub\" status`, `npm --prefix \"sub\" test`, `Get-ChildItem -LiteralPath \"sub\"`. Read files", text, StringComparison.Ordinal);
        Assert.Contains(@"- These commands change to folders outside C:\Projects\Reports: C:/Other/x (for reading: Read(//c/Other/x/**))", lines);
        var none = AutoTaskFolderHint.Build("0000000a", null, null, Berlin, [new AutoTaskDenial("Bash", "cd", "cd x && ls")])!;
        Assert.StartsWith("Note from Claude Cockpit about an automatic task (ID 0000000a), run without a start time.\n", none, StringComparison.Ordinal);
        Assert.Contains("other than the task's folder,", none, StringComparison.Ordinal);
        var words = GermanWords();
        foreach (var part in text.Split('\n').Concat(none.Split('\n')))
        {
            Assert.DoesNotContain(part, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(part), "deutsches Wort in: " + part);
        }
        // mit einem einzigen weiteren Befehl: Mehrzahl und Einzahl sind „more“ (kein Plural-s)
        var one = HintOf(HintTask(@"C:\Projects\Reports"), Enumerable.Range(1, 6).Select(i => new AutoTaskDenial("Bash", "cd", $"cd d{i}")).ToArray())!;
        Assert.Contains("- … and 1 more", one.Split('\n'));
    }

    private static AutoTaskRunRecord ToastRun(AutoTaskRunState state) =>
        new("0000000a", "20261117-080000", HintStart, CatchUp: false, Manual: false, HintStart, HintStart.AddMinutes(2), state, 0,
            Pid: 4711, ProcessCreatedUtcTicks: 638_000_000_000_000_000, Detail: null);

    [Fact]
    public void Toast_deutsch_wortgleich()
    {
        var task = AutoTaskStoreTests.Sample(name: "X");
        var run = ToastRun(AutoTaskRunState.ToolDenied);
        var (title, body) = AutoTaskNotices.Texts(run, task);
        Assert.Equal("Aufgabe X: Werkzeug abgelehnt", title);
        Assert.Equal("", body);
        Assert.True(title.Length <= HostTexts.MaxToastTitle);
        Assert.Equal("Läufe laufen weiter", AutoTaskNotices.QuotaBody);
        Assert.Equal("Läufe laufen weiter", AutoTaskNotices.Texts(run with { State = AutoTaskRunState.QuotaExhausted }, task).Body);
        string[] words = ["wartet", "läuft", "fertig", "Werkzeug abgelehnt", "Kontingent erschöpft", "Fehler", "Kostengrenze", "Zeitlimit", "gestoppt", "abgebrochen"];
        var states = new[]
        {
            AutoTaskRunState.Waiting, AutoTaskRunState.Running, AutoTaskRunState.Done, AutoTaskRunState.ToolDenied, AutoTaskRunState.QuotaExhausted,
            AutoTaskRunState.Error, AutoTaskRunState.BudgetLimit, AutoTaskRunState.TimeLimit, AutoTaskRunState.Stopped, AutoTaskRunState.Aborted,
        };
        for (var i = 0; i < states.Length; i++) Assert.Equal(words[i], TaskTexts.Current.ToastState(states[i]));
        Assert.Equal("99", TaskTexts.Current.ToastState((AutoTaskRunState)99));
        Assert.Equal("Aufgabe", TaskTexts.Current.ToastTaskWord);
    }

    [Fact]
    public void Toast_englisch()
    {
        using var _ = Use("en-US");
        var task = AutoTaskStoreTests.Sample(name: "Reports");
        var run = ToastRun(AutoTaskRunState.ToolDenied);
        Assert.Equal(("Task Reports: tool denied", ""), AutoTaskNotices.Texts(run, task));
        Assert.Equal(("Task: error", ""), AutoTaskNotices.Texts(run with { State = AutoTaskRunState.Error }, null));
        var quota = AutoTaskNotices.Texts(run with { State = AutoTaskRunState.QuotaExhausted }, task);
        Assert.Equal("Task Reports: usage limit reached", quota.Title);
        Assert.Equal("Runs continue", quota.Body);
        Assert.Equal("Runs continue", AutoTaskNotices.QuotaBody);
        var longToast = AutoTaskNotices.Texts(run with { State = AutoTaskRunState.QuotaExhausted }, task with { Name = new string('N', AutoTask.NameMax) });
        Assert.Equal(HostTexts.MaxToastTitle, longToast.Title.Length);
        Assert.EndsWith("…: usage limit reached", longToast.Title, StringComparison.Ordinal);
        var all = new[]
        {
            AutoTaskRunState.Waiting, AutoTaskRunState.Running, AutoTaskRunState.Done, AutoTaskRunState.ToolDenied, AutoTaskRunState.QuotaExhausted,
            AutoTaskRunState.Error, AutoTaskRunState.BudgetLimit, AutoTaskRunState.TimeLimit, AutoTaskRunState.Stopped, AutoTaskRunState.Aborted,
        }.Select(s => TaskTexts.Current.ToastState(s)).ToArray();
        Assert.Equal(["waiting", "running", "done", "tool denied", "usage limit reached", "error", "budget limit", "time limit", "stopped", "aborted"], all);
    }

    [Fact]
    public void Protokoll_Zustandswort_bleibt_deutsch_unter_Englisch()
    {
        using var _ = Use("en-US");
        Assert.Equal("Werkzeug abgelehnt", AutoTaskRunPolicy.StateWord(AutoTaskRunState.ToolDenied));
        Assert.Equal("Kontingent erschöpft", AutoTaskRunPolicy.StateWord(AutoTaskRunState.QuotaExhausted));
        Assert.Equal("fertig", AutoTaskRunPolicy.StateWord(AutoTaskRunState.Done));
    }

    // ---------- Wächter ----------

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("ClaudeCockpit.slnx nicht gefunden");
    }

    private static Regex GermanWords()
    {
        var words = new List<string>();
        foreach (var raw in File.ReadAllLines(Path.Combine(RepoRoot(), "tests", "ClaudeCockpit.App.JsTests", "GermanTextWords.txt"), Encoding.UTF8))
        {
            var l = raw.Trim();
            if (l.Length == 0 || l.StartsWith('#') || l is "[ignorecase]" or "[exact]") continue;
            words.Add(Regex.Escape(l));
        }
        return new Regex(@"(?<![\p{L}\p{N}_\-])(?:" + string.Join("|", words) + @")(?![\p{L}\p{N}_\-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
