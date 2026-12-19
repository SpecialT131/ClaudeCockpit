// TaskCheckTextsTests.cs – Prüfsätze der Aufgaben in beiden Sprachen
// Stand: 2026-12-19
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TaskCheckTextsTests
{
    private static IDisposable Use(UiLanguage language) =>
        UiText.Use(language, new CultureInfo(language == UiLanguage.En ? "en-US" : "de-DE"));

    private static AutoTask Base() => AutoTaskStoreTests.Sample("0000000a", "Nachrichten") with { Approval = ApprovalMode.Default };

    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly AutoTaskSchedule Daily9 = new(ScheduleKind.Daily, Times: [new TimeOnly(9, 0)]);

    // ---------- Deutsch wortgleich ----------

    [Fact]
    public void TaskCheckTexts_deutsch_wortgleich()   // Literale aus main (AutoTask.cs:147–233, McpTaskEdits.cs:213–241, HostTexts.cs:800–803)
    {
        var de = TaskCheckTexts.German;
        Assert.Equal("Der Name fehlt.", de.NameMissing);
        Assert.Equal("Der Name darf höchstens 80 Zeichen haben.", de.NameTooLong(80));
        Assert.Equal("Der Name darf keine Steuerzeichen enthalten.", de.NameControl);
        Assert.Equal("Der Name enthält Steuerzeichen der Schreibrichtung.", de.NameBidi);
        Assert.Equal("Eine Aufgabe mit diesem Namen gibt es schon.", de.NameTaken);
        Assert.Equal("Der Auftrag fehlt.", de.PromptMissing);
        Assert.Equal("Der Auftrag darf höchstens 8000 Zeichen haben.", de.PromptTooLong(8000));
        Assert.Equal("Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.", de.PromptStartsWithDash);
        Assert.Equal("Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).",
            de.PromptNeedsTwoWords);
        Assert.Equal("Der Auftrag darf außer Tabulator und Zeilenumbruch keine Steuerzeichen enthalten.", de.PromptControl);
        Assert.Equal("Der Auftrag enthält Steuerzeichen der Schreibrichtung.", de.PromptBidi);
        Assert.Equal("Der Ordner fehlt.", de.FolderMissing);
        Assert.Equal("Der Ordner darf keine Steuerzeichen enthalten.", de.FolderControl);
        Assert.Equal(@"Der Ordner muss ein lokaler Pfad mit Laufwerksbuchstaben sein (z. B. C:\Projekte\Beispiel).", de.FolderNotLocal);
        Assert.Equal("Der Takt fehlt.", de.ScheduleMissing);
        Assert.Equal("Das Modell darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).",
            de.ModelUnsafe);
        Assert.Equal("Das Modell darf „--bare“ nicht enthalten – das gibt das Cockpit nie an Claude weiter.", de.ModelForbidden("--bare"));
        Assert.Equal("Der Effort darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).",
            de.EffortUnsafe);
        Assert.Equal("Der Effort darf „--bare“ nicht enthalten – das gibt das Cockpit nie an Claude weiter.", de.EffortForbidden("--bare"));
        Assert.Equal("das gibt das Cockpit nie an Claude weiter", de.NeverPassed);
        Assert.Equal("Die Höchstkosten müssen größer als 0 sein (leer = keine Grenze).", de.BudgetPositive);
        Assert.Equal("Die Höchstdauer muss zwischen 5 und 240 Minuten liegen.", de.MaxMinutesRange(5, 240));
        Assert.Equal("Höchstens 100 Regeln.", de.RulesTooMany(100));
        Assert.Equal("Eine Regel bei „Erlaubte Werkzeuge“ ist leer.", de.RuleEmpty);
        Assert.Equal("Eine Regel darf höchstens 500 Zeichen haben.", de.RuleTooLong(500));
        Assert.Equal("Die Regel „-x“ darf nicht mit „-“ beginnen – Claude hielte sie sonst für eine Option.", de.RuleDash("-x"));
        Assert.Equal("Eine Regel bei „Erlaubte Werkzeuge“ enthält Steuerzeichen.", de.RuleControl);
        Assert.Equal("Die Regel „a,b“ enthält ein Komma – alle Regeln gehen durch Kommas getrennt an Claude, deshalb geht das nicht.",
            de.RuleComma("a,b"));
        Assert.Equal("Die Regel „a b“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.",
            de.RuleSpace("a b"));
        Assert.Equal("Die Regel „x--bare“ enthält „--bare“ – das gibt das Cockpit nie an Claude weiter.", de.RuleForbidden("x--bare", "--bare"));
        Assert.Equal("Eine vorgeschlagene Regel enthält Steuerzeichen der Schreibrichtung.", de.ProposedRuleBidi);
        Assert.Equal("Eine vorgeschlagene Regel ist leer.", de.ProposedRuleEmpty);
        Assert.Equal("Höchstens 100 Regeln zusammen mit den schon erlaubten.", de.ProposedRulesTooMany(100));
        Assert.Equal("Die Aufgabe gibt es nicht mehr.", de.TaskGone);
    }

    [Fact]
    public void Validate_deutsch_wie_bisher()
    {
        using var lang = Use(UiLanguage.De);
        var errors = (Base() with
        {
            Name = "", Prompt = "-x", Folder = "", Model = "a b", Effort = "x--bare", MaxBudgetUsd = 0m, MaxMinutes = 1,
            AllowedTools = ["Bash(a b) c"],
        }).Validate();
        Assert.Equal("Der Name fehlt.", errors["name"]);
        Assert.Equal("Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.", errors["prompt"]);
        Assert.Equal("Der Ordner fehlt.", errors["folder"]);
        Assert.Equal("Das Modell darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).", errors["model"]);
        Assert.Equal("Der Effort darf „--bare“ nicht enthalten – das gibt das Cockpit nie an Claude weiter.", errors["effort"]);
        Assert.Equal("Die Höchstkosten müssen größer als 0 sein (leer = keine Grenze).", errors["maxBudgetUsd"]);
        Assert.Equal("Die Höchstdauer muss zwischen 5 und 240 Minuten liegen.", errors["maxMinutes"]);
        Assert.Equal("Die Regel „Bash(a b) c“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.",
            errors["allowedTools"]);
    }

    // ---------- Englisch ----------

    private static IEnumerable<string> AllEnglish()
    {
        var en = TaskCheckTexts.English;
        return
        [
            en.NameMissing, en.NameTooLong(80), en.NameControl, en.NameBidi, en.NameTaken, en.PromptMissing, en.PromptTooLong(8000),
            en.PromptStartsWithDash, en.PromptNeedsTwoWords, en.PromptControl, en.PromptBidi, en.FolderMissing, en.FolderControl,
            en.FolderNotLocal, en.ScheduleMissing, en.ModelUnsafe, en.ModelForbidden("--bare"), en.EffortUnsafe,
            en.EffortForbidden("--bare"), en.NeverPassed, en.BudgetPositive, en.MaxMinutesRange(5, 240), en.RulesTooMany(100),
            en.RuleEmpty, en.RuleTooLong(500), en.RuleDash("-x"), en.RuleControl, en.RuleComma("a,b"), en.RuleSpace("a b"),
            en.RuleForbidden("x--bare", "--bare"), en.ProposedRuleBidi, en.ProposedRuleEmpty, en.ProposedRulesTooMany(100), en.TaskGone,
        ];
    }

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

    [Fact]
    public void TaskCheckTexts_englisch_ohne_deutsche_Zeichen()
    {
        var words = GermanWords();
        foreach (var text in AllEnglish())
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(text), "deutsches Wort in: " + text);
        }
    }

    [Fact]
    public void Validate_englisch()
    {
        using var lang = Use(UiLanguage.En);
        var en = TaskCheckTexts.Current;
        Assert.Same(TaskCheckTexts.English, en);

        var errors = (Base() with
        {
            Name = "", Prompt = "-x", Folder = "", Model = "a b", Effort = "x--bare", MaxBudgetUsd = 0m, MaxMinutes = 1,
            AllowedTools = ["Bash(a b) c"],
        }).Validate();
        Assert.Equal("The name is missing.", errors["name"]);
        Assert.Equal("The prompt must not start with \"-\" – Claude would take it for an option.", errors["prompt"]);
        Assert.Equal("The folder is missing.", errors["folder"]);
        Assert.Equal(en.ModelUnsafe, errors["model"]);
        Assert.Equal("The effort must not contain \"--bare\" – the Cockpit never passes this on to Claude.", errors["effort"]);
        Assert.Equal("The budget limit must be greater than 0 (empty = no limit).", errors["maxBudgetUsd"]);
        Assert.Equal("The time limit must be between 5 and 240 minutes.", errors["maxMinutes"]);
        Assert.Equal("The rule \"Bash(a b) c\" contains whitespace outside parentheses – Claude would turn it into several rules, so this does not work.",
            errors["allowedTools"]);

        Assert.Equal("The name can have at most 80 characters.", (Base() with { Name = new string('x', 81) }).Validate()["name"]);
        Assert.Equal("The name must not contain control characters.", (Base() with { Name = "a\u0001b" }).Validate()["name"]);
        Assert.Equal("The prompt can have at most 8,000 characters.", (Base() with { Prompt = new string('x', 8001) }).Validate()["prompt"]);
        Assert.Equal(en.PromptNeedsTwoWords, (Base() with { Prompt = "Einwort" }).Validate()["prompt"]);
        Assert.Equal(en.PromptControl, (Base() with { Prompt = "a b\u0001" }).Validate()["prompt"]);
        Assert.Equal(en.FolderControl, (Base() with { Folder = "C:\\a\u0001" }).Validate()["folder"]);
        Assert.Equal(en.FolderNotLocal, (Base() with { Folder = "relativ" }).Validate()["folder"]);
        Assert.Equal("The model must not contain \"--bare\" – the Cockpit never passes this on to Claude.",
            (Base() with { Model = "x--bare" }).Validate()["model"]);
        Assert.Equal(en.EffortUnsafe, (Base() with { Effort = "a b" }).Validate()["effort"]);
        Assert.Equal("At most 100 rules.", (Base() with { AllowedTools = Enumerable.Range(0, 101).Select(i => "R" + i).ToArray() }).Validate()["allowedTools"]);
        Assert.Equal(en.RuleEmpty, (Base() with { AllowedTools = [" "] }).Validate()["allowedTools"]);
        Assert.Equal("A rule can have at most 500 characters.", (Base() with { AllowedTools = [new string('x', 501)] }).Validate()["allowedTools"]);
        Assert.Equal("The rule \"-x\" must not start with \"-\" – Claude would take it for an option.", (Base() with { AllowedTools = ["-x"] }).Validate()["allowedTools"]);
        Assert.Equal(en.RuleControl, (Base() with { AllowedTools = ["a\u0001"] }).Validate()["allowedTools"]);
        Assert.Equal(en.RuleComma("a,b"), (Base() with { AllowedTools = ["a,b"] }).Validate()["allowedTools"]);
        Assert.Equal(en.RuleForbidden("x--bare", "--bare"), (Base() with { AllowedTools = ["x--bare"] }).Validate()["allowedTools"]);
    }

    [Fact]
    public void Validate_Schluessel_in_beiden_Sprachen_gleich()
    {
        var broken = Base() with
        {
            Name = "", Prompt = "-x", Folder = "", Model = "a b", Effort = "x--bare", MaxBudgetUsd = 0m, MaxMinutes = 1,
            AllowedTools = ["a,b"],
        };
        string[] keysDe, keysEn;
        using (Use(UiLanguage.De)) keysDe = broken.Validate().Keys.Order().ToArray();
        using (Use(UiLanguage.En)) keysEn = broken.Validate().Keys.Order().ToArray();
        Assert.Equal(keysDe, keysEn);
        Assert.Equal(8, keysEn.Length);
    }

    [Fact]
    public void Regeln_englisch_RuleError_und_ProposedRuleError()
    {
        using var lang = Use(UiLanguage.En);
        Assert.Equal("The rule \"a b\" contains whitespace outside parentheses – Claude would turn it into several rules, so this does not work.",
            AutoTask.RuleError("a b"));
        Assert.Equal("The rule \"x--bare\" contains \"--bare\" – the Cockpit never passes this on to Claude.", AutoTask.RuleError("x--bare"));
        Assert.Equal("A proposed rule contains bidirectional text control characters.", AutoTask.ProposedRuleError("Read\u202E"));
        Assert.Null(AutoTask.ProposedRuleError("Read"));
        Assert.Equal(TaskCheckTexts.English.RuleDash(new string('-', 1) + new string('x', 58) + "…"), AutoTask.RuleError("-" + new string('x', 80)));
    }

    [Fact]
    public void Bidi_Saetze_englisch()   // McpTaskEdits unter En
    {
        using var lang = Use(UiLanguage.En);
        AutoTask[] tasks = [Base()];
        McpTaskEdits.Create(tasks, new McpNewTask("a\u202Eb", "Fasse zusammen\u202E ok", Daily9, null, null, null, null), @"C:\Projekte\Sitzung", Now,
            out _, out var errors);
        Assert.Equal("The name contains bidirectional text control characters.", errors["name"]);
        Assert.Equal("The prompt contains bidirectional text control characters.", errors["prompt"]);

        McpTaskEdits.Create(tasks, new McpNewTask("Neu", "Fasse zusammen ok", Daily9, null, null, null, null, ["Read\u202E"]), @"C:\Projekte\Sitzung", Now,
            out _, out errors);
        Assert.Equal("A proposed rule contains bidirectional text control characters.", errors["proposedTools"]);

        McpTaskEdits.Update(tasks, "0000000a", new McpTaskChanges(null, null, null, false, null, false, null, null, null, [null!]), Now, out var outcome);
        Assert.Equal("A proposed rule is empty.", outcome.Errors["proposedTools"]);

        McpTaskEdits.Update(tasks, "0000000a",
            new McpTaskChanges(null, null, null, false, null, false, null, null, null, Enumerable.Range(0, 101).Select(i => "R" + i).ToArray()),
            Now, out outcome);
        Assert.Equal("At most 100 rules together with those already allowed.", outcome.Errors["proposedTools"]);
    }

    [Fact]
    public void Bidi_Saetze_deutsch_wie_bisher()
    {
        using var lang = Use(UiLanguage.De);
        AutoTask[] tasks = [Base()];
        McpTaskEdits.Update(tasks, "0000000a", new McpTaskChanges("a\u202Eb", "Fasse\u202E ok", null, false, null, false, null, null, null), Now, out var outcome);
        Assert.Equal("Der Name enthält Steuerzeichen der Schreibrichtung.", outcome.Errors["name"]);
        Assert.Equal("Der Auftrag enthält Steuerzeichen der Schreibrichtung.", outcome.Errors["prompt"]);
        McpTaskEdits.Update(tasks, "0000000a", new McpTaskChanges(null, null, null, false, null, false, null, null, null, [null!]), Now, out outcome);
        Assert.Equal("Eine vorgeschlagene Regel ist leer.", outcome.Errors["proposedTools"]);
    }

    // ---------- Fassaden ----------

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Fassaden_gleich_TaskCheckTexts(UiLanguage language)
    {
        using var lang = Use(language);
        Assert.Equal(TaskCheckTexts.Current.NameTaken, HostTexts.TaskNameTaken);
        Assert.Equal(TaskCheckTexts.Current.TaskGone, HostTexts.TaskGone);
        Assert.Same(language == UiLanguage.En ? TaskCheckTexts.English : TaskCheckTexts.German, TaskCheckTexts.Current);
    }

    [Fact]
    public void Namen_vergeben_und_Aufgabe_weg_englisch_ueber_AutoTaskEdits()
    {
        using var lang = Use(UiLanguage.En);
        AutoTask[] tasks = [Base()];
        AutoTaskEdits.Save(tasks, null, Base() with { Id = "" }, Now, out _, out var errors);
        Assert.Equal("A task with this name already exists.", errors["name"]);
        AutoTaskEdits.Save(tasks, "0000ffff", Base() with { Name = "Anders" }, Now, out _, out errors);
        Assert.Equal("The task no longer exists.", errors["_"]);
    }

    // ---------- Takt, Cron, Aufgaben-Datei, Entwurf ----------

    private static AutoTaskSchedule Cron(string text) => new(ScheduleKind.Cron, Cron: text);

    private static readonly string Entry =
        """{"id":"0000000a","name":"n","prompt":"Fasse alles zusammen.","folder":"C:\\P","schedule":SCHEDULE,"approval":"inherit","allowedTools":[],"maxMinutes":30,"toastOnDone":false,"active":true,"createdAt":"2026-11-17T09:00:00+01:00"}""";

    private static IReadOnlyList<string> WarningsOf(string schedule)
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllText(path, """{"version":1,"tasks":[""" + Entry.Replace("SCHEDULE", schedule) + "]}");
        return AutoTaskStore.Read(path).Warnings;
    }

    private static string WholeFileWarning(byte[] bytes)
    {
        using var dir = new TempDir();
        var path = dir.Combine("tasks.json");
        File.WriteAllBytes(path, bytes);
        return Assert.Single(AutoTaskStore.Read(path).Warnings);
    }

    [Fact]
    public void Takt_deutsch_wortgleich()   // Literale aus main (AutoTaskSchedule.cs:319–371, 432)
    {
        using var lang = Use(UiLanguage.De);
        string? V(AutoTaskSchedule s) => s.Validate();
        Assert.Equal("Bei „alle n Stunden“ muss n zwischen 1 und 24 liegen.", V(new(ScheduleKind.EveryHours, 0, StartTime: new TimeOnly(8, 0))));
        Assert.Equal("Die Startzeit fehlt.", V(new(ScheduleKind.EveryHours, 2)));
        Assert.Equal("Uhrzeiten gelten nur auf die volle Minute (ohne Sekunden).", V(new(ScheduleKind.EveryHours, 2, StartTime: new TimeOnly(8, 0, 30))));
        Assert.Equal("Es fehlt eine Uhrzeit.", V(new(ScheduleKind.Daily)));
        Assert.Equal("Bei „alle n Tage“ muss n zwischen 2 und 365 liegen.", V(new(ScheduleKind.EveryDays, 1, Times: [new TimeOnly(9, 0)])));
        Assert.Equal("Das Startdatum fehlt.", V(new(ScheduleKind.EveryDays, 2, Times: [new TimeOnly(9, 0)])));
        Assert.Equal("Bei „alle n Wochen“ muss n zwischen 1 und 52 liegen.", V(new(ScheduleKind.EveryWeeks, 0, StartDate: new DateOnly(2026, 11, 17))));
        Assert.Equal("Es ist kein Wochentag gewählt.", V(new(ScheduleKind.Weekdays, Times: [new TimeOnly(9, 0)])));
        Assert.Equal("Unbekannter Wochentag.", V(new(ScheduleKind.Weekdays, Days: [(DayOfWeek)9], Times: [new TimeOnly(9, 0)])));
        Assert.Equal("Der Tag im Monat fehlt.", V(new(ScheduleKind.Monthly, Times: [new TimeOnly(9, 0)])));
        Assert.Equal("Der Tag im Monat muss zwischen 1 und 31 liegen oder „letzter Tag“ sein.", V(new(ScheduleKind.Monthly, DayOfMonth: 32, Times: [new TimeOnly(9, 0)])));
        Assert.Equal("Datum und Uhrzeit fehlen.", V(new(ScheduleKind.Once)));
        Assert.Equal("Der Cron-Ausdruck fehlt.", V(Cron(" ")));
        Assert.Equal("Der Cron-Ausdruck trifft innerhalb eines Jahres nie zu.", V(Cron("0 0 31 2 *")));
        Assert.Equal("Unbekannte Takt-Art.", V(new((ScheduleKind)99)));
        Assert.Equal("Zwischen zwei Terminen muss mindestens 1 Stunde liegen (08:00 und 08:30).",
            V(new(ScheduleKind.Daily, Times: [new TimeOnly(8, 0), new TimeOnly(8, 30)])));
    }

    [Fact]
    public void Cron_deutsch_wortgleich()   // Literale aus main (CronExpression.cs:68–211)
    {
        using var lang = Use(UiLanguage.De);
        string? Error(string text)
        {
            Assert.False(CronExpression.TryParse(text, out _, out var error));
            return error;
        }
        Assert.Equal("Der Cron-Ausdruck ist leer.", Error(" "));
        Assert.Equal("Ein Cron-Ausdruck hat genau 5 Felder (Minute, Stunde, Tag im Monat, Monat, Wochentag), dieser hat 3.", Error("* * *"));
        Assert.Equal("Feld „Minute“: 61 liegt außerhalb von 0 bis 59.", Error("61 * * * *"));
        Assert.Equal("Feld „Stunde“: leerer Eintrag in „1,,2“.", Error("* 1,,2 * * *"));
        Assert.Equal("Feld „Tag im Monat“: Ein Schritt braucht „*“ oder einen Bereich davor („5/2“).", Error("* * 5/2 * *"));
        Assert.Equal("Feld „Monat“: Der Bereich „5-2“ läuft rückwärts.", Error("* * * 5-2 *"));
        Assert.Equal("Feld „Wochentag“: Der Schritt „9“ muss eine Zahl von 1 bis 8 sein.", Error("* * * * */9"));
        Assert.Equal("Feld „Minute“: Es fehlt eine Zahl.", Error("-5 * * * *"));
        Assert.Equal("Feld „Wochentag“: Namen wie „MON“ sind nicht erlaubt, nur Zahlen.", Error("* * * * MON"));
        Assert.Equal("Feld „Minute“: „1.5“ ist keine Zahl.", Error("1.5 * * * *"));
    }

    [Fact]
    public void Cron_englisch()
    {
        using var lang = Use(UiLanguage.En);
        string? Error(string text)
        {
            Assert.False(CronExpression.TryParse(text, out _, out var error));
            return error;
        }
        Assert.Equal("The cron expression is empty.", Error(" "));
        Assert.Equal("A cron expression has exactly 5 fields (minute, hour, day of month, month, day of week), this one has 3.", Error("* * *"));
        Assert.Equal("Field \"minute\": 61 is outside 0 to 59.", Error("61 * * * *"));
        Assert.Equal("Field \"hour\": empty entry in \"1,,2\".", Error("* 1,,2 * * *"));
        Assert.Equal("Field \"day of month\": A step needs \"*\" or a range before it (\"5/2\").", Error("* * 5/2 * *"));
        Assert.Equal("Field \"month\": The range \"5-2\" runs backwards.", Error("* * * 5-2 *"));
        Assert.Equal("Field \"day of week\": The step \"9\" must be a number from 1 to 8.", Error("* * * * */9"));
        Assert.Equal("Field \"minute\": A number is missing.", Error("-5 * * * *"));
        Assert.Equal("Field \"day of week\": Names such as \"MON\" are not allowed, only numbers.", Error("* * * * MON"));
        Assert.Equal("Field \"minute\": \"1.5\" is not a number.", Error("1.5 * * * *"));
        Assert.Equal("The cron expression is missing.", Cron("").Validate());
        Assert.Equal("The cron expression never matches within a year.", Cron("0 0 31 2 *").Validate());
    }

    [Fact]
    public void Takt_englisch_Abstand_folgt_dem_Profil()
    {
        var schedule = new AutoTaskSchedule(ScheduleKind.Daily, Times: [new TimeOnly(8, 0), new TimeOnly(8, 30)]);
        using (Use(UiLanguage.En))
        {
            var text = schedule.Validate();
            var a = new DateTime(2024, 1, 1, 8, 0, 0).ToString("t", CultureInfo.GetCultureInfo("en-US"));
            var b = new DateTime(2024, 1, 1, 8, 30, 0).ToString("t", CultureInfo.GetCultureInfo("en-US"));
            Assert.Equal($"There must be at least 1 hour between two scheduled times ({a} and {b}).", text);
            Assert.Contains("8:00", a);
            Assert.Contains("AM", a);
        }
        using (UiText.Use(UiLanguage.En, CultureInfo.GetCultureInfo("de-DE")))
            Assert.Equal("There must be at least 1 hour between two scheduled times (08:00 and 08:30).", schedule.Validate());
    }

    [Fact]
    public void Takt_englisch_ohne_deutsche_Zeichen()
    {
        using var lang = Use(UiLanguage.En);
        var words = GermanWords();
        var t = TaskCheckTexts.English;
        foreach (var text in AllEnglishSix(t))
        {
            Assert.False(string.IsNullOrWhiteSpace(text));
            Assert.DoesNotContain(text, c => "äöüßÄÖÜ„“".Contains(c));
            Assert.False(words.IsMatch(text), "deutsches Wort in: " + text);
        }
    }

    private static IEnumerable<string> AllEnglishSix(TaskCheckTexts en)
    {
        List<string> all =
        [
            en.EveryHoursRange, en.StartTimeMissing, en.WholeMinute, en.TimeMissing, en.EveryDaysRange, en.StartDateMissing,
            en.EveryWeeksRange, en.DayOfMonthMissing, en.DayOfMonthRange, en.OnceMissing, en.UnknownKind, en.NoWeekday, en.UnknownWeekday,
            en.CronMissing, en.CronNever, en.GapTooSmall(new DateTime(2024, 1, 1, 8, 0, 0), new DateTime(2024, 1, 1, 8, 30, 0)),
            en.ScheduleInvalid("x y"), en.CronEmpty, en.CronFieldCount(3), en.CronEmptyItem("minute", "1,,2"), en.CronStepNeedsRange("minute", "5/2"),
            en.CronRangeBackwards("minute", "5-2"), en.CronStepRange("minute", "9", 8), en.CronNumberMissing("minute"),
            en.CronNamesNotAllowed("minute", "MON"), en.CronNotNumber("minute", "x"), en.CronOutOfRange("minute", "61", 0, 59),
            en.FileTooLarge, en.FileUnreadable, en.FileNotUtf8, en.FileNotJson, en.FileUnknownForm, en.FileUnknownVersion,
            en.EntryUnreadable(2, "reason"), en.EntryReviewDropped(2), en.EntryProposalDropped(2), en.TextInvalid, en.EntryNotObject,
            en.IdInvalid, en.IdDuplicate, en.AllowedToolsNotList, en.ScheduleNotObject, en.ScheduleKindUnknown, en.KeyMissing("name"),
            en.KeyIs("name", en.IsNotText), en.ChangedByWithoutAt, en.ChangedAtWithoutBy, en.NeedsReviewWithoutBy, en.IsNotClaude,
            en.IsNotInteger, en.IsNotNumber, en.IsNotBoolean, en.IsNotList, en.IsNotWeekday, en.IsNotApproval, en.IsNotTimestamp,
            en.IsOutsideYears, en.IsNotDate, en.IsNotClock, en.IsNotLocalTime, en.DraftTimesTooMany(24), en.DraftDaysTooMany(7),
        ];
        for (var i = 0; i < 5; i++) all.Add(en.CronFieldName(i));
        return all;
    }

    [Fact]
    public void Datei_deutsch_wortgleich()   // Literale aus main (AutoTaskStore.cs:223–297, 335–566; Draft 135–163)
    {
        var de = TaskCheckTexts.German;
        Assert.Equal("Die Aufgaben-Datei ist größer als 1 MiB; sie wird nicht verändert.", de.FileTooLarge);
        Assert.Equal("Die Aufgaben-Datei lässt sich nicht lesen (gesperrt oder kein Zugriff); sie wird nicht verändert.", de.FileUnreadable);
        Assert.Equal("Die Aufgaben-Datei ist kein gültiges UTF-8; sie wird nicht verändert.", de.FileNotUtf8);
        Assert.Equal("Die Aufgaben-Datei ist kein gültiges JSON; sie wird nicht verändert.", de.FileNotJson);
        Assert.Equal("Die Aufgaben-Datei hat eine unbekannte Form; sie wird nicht verändert.", de.FileUnknownForm);
        Assert.Equal("Die Aufgaben-Datei hat eine unbekannte Version; sie wird nicht verändert.", de.FileUnknownVersion);
        Assert.Equal("Eintrag 3 der Aufgaben-Datei ist unlesbar und bleibt unverändert: Grund", de.EntryUnreadable(3, "Grund"));
        Assert.Equal("Eintrag 3 der Aufgaben-Datei: Der gemerkte Stand vor Claudes Änderung wurde übergangen (unlesbar oder ohne „bitte prüfen“).",
            de.EntryReviewDropped(3));
        Assert.Equal("Eintrag 3 der Aufgaben-Datei: Die von Claude vorgeschlagenen Werkzeuge wurden übergangen (unlesbar oder ohne „bitte prüfen“).",
            de.EntryProposalDropped(3));
        Assert.Equal("Ein Text ist ungültig.", de.TextInvalid);
        Assert.Equal("Der Eintrag ist kein Objekt.", de.EntryNotObject);
        Assert.Equal("„id“ ist keine Kennung aus 8 Hex-Zeichen.", de.IdInvalid);
        Assert.Equal("Die Kennung kommt doppelt vor.", de.IdDuplicate);
        Assert.Equal("„allowedTools“ ist keine Liste.", de.AllowedToolsNotList);
        Assert.Equal("„schedule“ ist kein Objekt.", de.ScheduleNotObject);
        Assert.Equal("„schedule.kind“ ist keine bekannte Takt-Art.", de.ScheduleKindUnknown);
        Assert.Equal("„name“ fehlt.", de.KeyMissing("name"));
        Assert.Equal("„name“ ist kein Text.", de.KeyIs("name", de.IsNotText));
        Assert.Equal("„changedBy“ ohne „changedAt“.", de.ChangedByWithoutAt);
        Assert.Equal("„changedAt“ ohne „changedBy“.", de.ChangedAtWithoutBy);
        Assert.Equal("„needsReview“ ohne „changedBy“.", de.NeedsReviewWithoutBy);
        Assert.Equal("nicht „claude“", de.IsNotClaude);
        Assert.Equal("keine ganze Zahl", de.IsNotInteger);
        Assert.Equal("keine Zahl", de.IsNotNumber);
        Assert.Equal("weder true noch false", de.IsNotBoolean);
        Assert.Equal("keine Liste", de.IsNotList);
        Assert.Equal("kein Wochentag 0–6", de.IsNotWeekday);
        Assert.Equal("kein bekannter Freigabemodus", de.IsNotApproval);
        Assert.Equal("kein Zeitpunkt mit Offset", de.IsNotTimestamp);
        Assert.Equal("außerhalb der Jahre 2000–9000", de.IsOutsideYears);
        Assert.Equal("kein Datum JJJJ-MM-TT", de.IsNotDate);
        Assert.Equal("keine Uhrzeit hh:mm", de.IsNotClock);
        Assert.Equal("kein Zeitpunkt JJJJ-MM-TTThh:mm", de.IsNotLocalTime);
        Assert.Equal("Takt ungültig: Satz", de.ScheduleInvalid("Satz"));
        Assert.Equal("Höchstens 24 Uhrzeiten – zwischen zwei Terminen liegt mindestens 1 Stunde.", de.DraftTimesTooMany(24));
        Assert.Equal("Höchstens 7 Wochentage.", de.DraftDaysTooMany(7));
    }

    [Fact]
    public void Datei_deutsch_Warnungen_wie_bisher()
    {
        using var lang = Use(UiLanguage.De);
        Assert.Equal("Die Aufgaben-Datei ist kein gültiges UTF-8; sie wird nicht verändert.", WholeFileWarning([0xFF, 0xFE, 0x41]));
        Assert.Equal("Die Aufgaben-Datei ist kein gültiges JSON; sie wird nicht verändert.", WholeFileWarning("{"u8.ToArray()));
        Assert.Equal("Die Aufgaben-Datei hat eine unbekannte Form; sie wird nicht verändert.", WholeFileWarning("[]"u8.ToArray()));
        Assert.Equal("Die Aufgaben-Datei hat eine unbekannte Version; sie wird nicht verändert.", WholeFileWarning("""{"version":2,"tasks":[]}"""u8.ToArray()));
        Assert.Equal("Eintrag 1 der Aufgaben-Datei ist unlesbar und bleibt unverändert: Takt ungültig: Feld „Minute“: 61 liegt außerhalb von 0 bis 59.",
            Assert.Single(WarningsOf("""{"kind":"cron","cron":"61 * * * *"}""")));
    }

    [Fact]
    public void Warnungen_der_Datei_englisch()
    {
        using var lang = Use(UiLanguage.En);
        Assert.Equal("The task file is not valid UTF-8; it will not be changed.", WholeFileWarning([0xFF, 0xFE, 0x41]));
        Assert.Equal("The task file is not valid JSON; it will not be changed.", WholeFileWarning("{"u8.ToArray()));
        Assert.Equal("The task file has an unknown form; it will not be changed.", WholeFileWarning("[]"u8.ToArray()));
        Assert.Equal("The task file has an unknown version; it will not be changed.", WholeFileWarning("""{"version":2,"tasks":[]}"""u8.ToArray()));
        Assert.Equal("Entry 1 of the task file is unreadable and stays unchanged: Invalid schedule: Field \"minute\": 61 is outside 0 to 59.",
            Assert.Single(WarningsOf("""{"kind":"cron","cron":"61 * * * *"}""")));
        Assert.Equal("Entry 1 of the task file is unreadable and stays unchanged: \"schedule\" is not an object.",
            Assert.Single(WarningsOf("5")));
        Assert.Equal("Entry 1 of the task file is unreadable and stays unchanged: \"schedule.interval\" is not a whole number.",
            Assert.Single(WarningsOf("""{"kind":"daily","interval":"x"}""")));
    }

    [Fact]
    public void Aufgabendatei_englisch_gleiche_Form()   // ein englisches Cockpit schreibt dieselben Schlüssel, version bleibt 1
    {
        string Written(UiLanguage language)
        {
            using var lang = Use(language);
            using var dir = new TempDir();
            var path = dir.Combine("tasks.json");
            var task = AutoTaskStoreTests.Sample("0000000a", "Nachrichten", new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 9 * * 1-5"))
                with { ClaudeChangedAt = Now, NeedsReview = true, ProposedTools = ["Read"] };
            Assert.NotNull(AutoTaskStore.Update(path, _ => [task], TimeSpan.FromSeconds(30), @"Local\ClaudeCockpit.Tests.AutoTasks." + Guid.NewGuid().ToString("N")));
            return File.ReadAllText(path);
        }
        var de = Written(UiLanguage.De);
        var en = Written(UiLanguage.En);
        Assert.Equal(de, en);
        Assert.Contains("\"version\": 1", en);
    }

    [Fact]
    public void Entwurf_Saetze_folgen_der_Sprache_und_den_Regeln_aus_Task_5()
    {
        string? Error(string json, string key)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            AutoTaskStore.TryReadDraft(doc.RootElement, out _, out _, out var errors);
            return errors.GetValueOrDefault(key);
        }
        var tools = string.Join(",", Enumerable.Repeat("\"Read\"", 101));
        var longRule = "\"" + new string('a', 501) + "\"";
        string Json(string schedule, string allowed) =>
            """{"name":"n","prompt":"a b","folder":"C:\\P","schedule":""" + schedule + ""","approval":"inherit","allowedTools":[""" + allowed
            + """],"maxMinutes":30,"toastOnDone":false,"active":true}""";
        var times = string.Join(",", Enumerable.Range(0, 25).Select(i => $"\"{i % 24:00}:00\""));
        using (Use(UiLanguage.De))
        {
            Assert.Equal("Höchstens 100 Regeln.", Error(Json("""{"kind":"manual"}""", tools), "allowedTools"));
            Assert.Equal("Eine Regel darf höchstens 500 Zeichen haben.", Error(Json("""{"kind":"manual"}""", longRule), "allowedTools"));
            Assert.Equal("Höchstens 24 Uhrzeiten – zwischen zwei Terminen liegt mindestens 1 Stunde.",
                Error(Json("{\"kind\":\"daily\",\"times\":[" + times + "]}", ""), "schedule"));
            Assert.Equal("Höchstens 7 Wochentage.",
                Error(Json("""{"kind":"weekdays","times":["09:00"],"days":[0,1,2,3,4,5,6,1]}""", ""), "schedule"));
        }
        using (Use(UiLanguage.En))
        {
            Assert.Equal("At most 100 rules.", Error(Json("""{"kind":"manual"}""", tools), "allowedTools"));
            Assert.Equal("A rule can have at most 500 characters.", Error(Json("""{"kind":"manual"}""", longRule), "allowedTools"));
            Assert.Equal("At most 24 times – there must be at least 1 hour between two scheduled times.",
                Error(Json("{\"kind\":\"daily\",\"times\":[" + times + "]}", ""), "schedule"));
            Assert.Equal("At most 7 weekdays.",
                Error(Json("""{"kind":"weekdays","times":["09:00"],"days":[0,1,2,3,4,5,6,1]}""", ""), "schedule"));
            Assert.Equal("\"folder\" is missing.",
                Error("""{"name":"n","prompt":"a b","schedule":{"kind":"manual"},"approval":"inherit","allowedTools":[],"maxMinutes":30,"toastOnDone":false,"active":true}""", "folder"));
        }
    }

    [Fact]
    public void Englisch_Freigabemodus_heisst_permission_mode()   // Glossar „Freigabemodus = permission mode“; „kein Text“ = JSON-Wort „string“
    {
        var en = TaskCheckTexts.English;
        Assert.Equal("not a known permission mode", en.IsNotApproval);
        Assert.Equal("\"name\" is not a string.", en.KeyIs("name", en.IsNotText));
        foreach (var hint in new[] { TaskTexts.English.HintAllowedByUser, TaskTexts.English.HintRights })
        {
            Assert.Contains("permission mode", hint, StringComparison.Ordinal);
            Assert.DoesNotContain("approval", hint, StringComparison.Ordinal);
        }
    }
}
