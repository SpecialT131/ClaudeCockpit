// AutoTaskDraftsTests.cs – Vorschlag einer Aufgabe aus einer Planung von Claude („Als Aufgabe behalten“)
// Zweck: Name = Anfang des Prompts (höchstens 40
//        Zeichen, Steuerzeichen ersetzt), Takt aus dem Cron-Ausdruck (AutoTaskSchedule.FromCron), bei „alle n Stunden“ mit
//        Startdatum heute, bei weniger als 60 min Abstand „jede Stunde“ mit Warnung, Freigabemodus „Wie deine
//        Sitzungen“, aktiv; der Vorschlag besteht AutoTask.Validate. AutoTaskDrafts.Hourly
//        stellt nur einen zu häufigen Cron um.
// Stand: 2026-11-18
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Hooks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskDraftsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.FromHours(1));
    private const string Folder = @"C:\Projekte\Beispiel";

    private static SessionCron Cron(string schedule, string prompt = "Prüfe die Mails und fasse sie zusammen.") =>
        new("c1a2b3", schedule, true, prompt);

    [Fact]
    public void Alle_vier_Stunden()
    {
        var draft = AutoTaskDrafts.FromCron(Cron("0 */4 * * *"), Folder, "claude-opus-5-5", Now, out var warning);
        Assert.Null(warning);
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.EveryHours, 4, StartDate: new DateOnly(2026, 11, 17), StartTime: new TimeOnly(0, 0)),
                     draft.Schedule);                                        // Startdatum heute
        Assert.Equal("alle 4 Stunden ab 00:00", draft.Schedule.Describe());
        Assert.Equal("Prüfe die Mails und fasse sie zusammen.", draft.Name);
        Assert.Equal("Prüfe die Mails und fasse sie zusammen.", draft.Prompt);
        Assert.Equal(Folder, draft.Folder);
        Assert.Equal("claude-opus-5-5", draft.Model);
        Assert.Null(draft.Effort);
        Assert.Equal(ApprovalMode.Inherit, draft.Approval);
        Assert.Empty(draft.AllowedTools);
        Assert.Null(draft.MaxBudgetUsd);
        Assert.Equal(AutoTask.DefaultMaxMinutes, draft.MaxMinutes);
        Assert.False(draft.ToastOnDone);
        Assert.True(draft.Active);
        Assert.Equal("", draft.Id);                                           // neue Aufgabe: die Kennung vergibt ForSave
        Assert.Null(draft.LastScheduledRun);
        Assert.Empty(draft.Validate());
        Assert.Equal(draft, AutoTaskDrafts.FromCron(Cron("0 */4 * * *"), Folder, "claude-opus-5-5", Now));   // ohne Warnung gleich

        // Andere Takte wie AutoTaskSchedule.FromCron; nur „alle n Stunden“ bekommt das Startdatum.
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Daily, Times: [new TimeOnly(9, 0)]),
                     AutoTaskDrafts.FromCron(Cron("0 9 * * *"), Folder, null, Now).Schedule);
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 9 1-7 * 1"),
                     AutoTaskDrafts.FromCron(Cron(" 0 9 1-7 * 1 "), Folder, null, Now, out var other).Schedule);
        Assert.Null(other);
        Assert.Null(AutoTaskDrafts.FromCron(Cron("0 9 * * *"), Folder, null, Now).Model);
    }

    [Fact]
    public void Unter_einer_Stunde_wird_eine_Stunde_mit_Warnung()
    {
        var draft = AutoTaskDrafts.FromCron(Cron("*/5 * * * *"), Folder, null, Now, out var warning);
        Assert.Equal(AutoTaskDrafts.TooFrequent, warning);
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartDate: new DateOnly(2026, 11, 17), StartTime: new TimeOnly(0, 0)),
                     draft.Schedule);
        Assert.Equal("jede Stunde ab 00:00", draft.Schedule.Describe());   // Text aus Describe()
        Assert.Empty(draft.Validate());

        // Erste Minute der Planung als Startzeit; auch zwei Termine je Stunde und ein Fenster nur werktags zählen.
        Assert.Equal((TimeOnly?)new TimeOnly(0, 15), AutoTaskDrafts.FromCron(Cron("15,45 * * * *"), Folder, null, Now, out var half).Schedule.StartTime);
        Assert.Equal(AutoTaskDrafts.TooFrequent, half);
        var window = AutoTaskDrafts.FromCron(Cron("*/30 9-17 * * 1-5"), Folder, null, Now, out var windowWarning);
        Assert.Equal(ScheduleKind.EveryHours, window.Schedule.Kind);
        Assert.Equal(1, window.Schedule.Interval);
        Assert.Equal(AutoTaskDrafts.TooFrequent, windowWarning);
        // Genau 60 min ist erlaubt: keine Warnung, der Takt bleibt (Cron, gleiche Termine).
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 * * * *"),
                     AutoTaskDrafts.FromCron(Cron("0 * * * *"), Folder, null, Now, out var hourly).Schedule);
        Assert.Null(hourly);
        // Ein ungültiger Ausdruck bleibt Cron ohne Warnung (das Formular meldet den Fehler).
        Assert.Equal(ScheduleKind.Cron, AutoTaskDrafts.FromCron(Cron("kein cron"), Folder, null, Now, out var broken).Schedule.Kind);
        Assert.Null(broken);
    }

    [Fact]
    public void Hourly_macht_nur_aus_zu_haeufigem_Cron_jede_Stunde()   // herausgelöst für den MCP-Server
    {
        var cron = new AutoTaskSchedule(ScheduleKind.Cron, Cron: "*/30 * * * *");
        Assert.Equal(new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartTime: new TimeOnly(0, 0)), AutoTaskDrafts.Hourly(cron, out var changed));
        Assert.True(changed);   // ohne Startdatum: das ergänzt der Aufrufer
        Assert.Equal((TimeOnly?)new TimeOnly(0, 15),
                     AutoTaskDrafts.Hourly(new AutoTaskSchedule(ScheduleKind.Cron, Cron: "15,45 * * * *"), out var quarter).StartTime);
        Assert.True(quarter);

        // Dieselbe Instanz: genau stündlich, ungültiger Ausdruck und jede andere Art, auch unter einer Stunde.
        foreach (var other in new[]
                 {
                     new AutoTaskSchedule(ScheduleKind.Cron, Cron: "0 * * * *"), new AutoTaskSchedule(ScheduleKind.Cron, Cron: "kein cron"),
                     new AutoTaskSchedule(ScheduleKind.Daily, Times: [new TimeOnly(9, 0), new TimeOnly(9, 30)]),
                     new AutoTaskSchedule(ScheduleKind.Manual),
                 })
        {
            Assert.Same(other, AutoTaskDrafts.Hourly(other, out var unchanged));
            Assert.False(unchanged);
        }
    }

    [Fact]
    public void Name_aus_dem_Anfang_des_Prompts()
    {
        Assert.Equal("Prüfe die Mails und fasse sie zusammen.", AutoTaskDrafts.PromptStart("Prüfe die Mails und fasse sie zusammen."));
        var longName = AutoTaskDrafts.PromptStart(new string('a', 100));
        Assert.Equal(AutoTaskDrafts.NameChars, longName.Length);
        Assert.EndsWith("…", longName, StringComparison.Ordinal);
        Assert.Equal("Zwei Zeilen und ein Tab", AutoTaskDrafts.PromptStart("  Zwei\r\nZeilen\u001bund\tein\u0007 Tab "));
        Assert.Equal("", AutoTaskDrafts.PromptStart("\u0001\u0002"));
        // Nach dem Kürzen bleibt kein halbes Ersatzpaar stehen.
        var emoji = AutoTaskDrafts.PromptStart(new string('x', 38) + "😀😀");
        Assert.False(char.IsHighSurrogate(emoji[^2]));

        Assert.Equal("Claudes Planung", AutoTaskDrafts.FromCron(Cron("0 9 * * *", "\u0001\u0002 \n"), Folder, null, Now).Name);
        Assert.Equal("Prüfe die Mails\nund\u001b fasse",
                     AutoTaskDrafts.FromCron(Cron("0 9 * * *", "Prüfe die Mails\nund\u001b fasse"), Folder, null, Now).Prompt);   // Auftrag roh
    }
}
