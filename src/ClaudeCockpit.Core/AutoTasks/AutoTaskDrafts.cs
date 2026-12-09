// AutoTaskDrafts.cs – Vorschlag einer Aufgabe aus einer Planung von Claude („Als Aufgabe behalten“)
// Stand: 2026-11-18
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.AutoTasks;

public static class AutoTaskDrafts
{
    /// <summary>Höchstlänge des Anfangs des Prompts (Name des Vorschlags und Text der Hinweisleiste), samt „…“.</summary>
    public const int NameChars = 40;

    /// <summary>Name, wenn vom Prompt nach dem Bereinigen nichts bleibt.</summary>
    public const string FallbackName = "Claudes Planung";

    /// <summary>Warnung im Formular, wenn Claudes Planung öfter als stündlich läuft.</summary>
    public const string TooFrequent =
        "Claudes Planung läuft öfter als einmal je Stunde; eine Aufgabe läuft höchstens stündlich – vorgeschlagen ist deshalb „jede Stunde“.";

    /// <summary>Anfang des Prompts für Name und Hinweisleiste (Kopf, „Name“); leer, wenn nichts bleibt.</summary>
    public static string PromptStart(string? prompt)
    {
        if (string.IsNullOrEmpty(prompt)) return string.Empty;
        var chars = prompt.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (char.IsControl(chars[i])) chars[i] = ' ';
        }
        return TextUtil.CleanLine(new string(chars), NameChars);
    }

    /// <summary>Vorschlag ohne die Warnung (siehe <see cref="FromCron(SessionCron, string, string?, DateTimeOffset, out string?)"/>).</summary>
    public static AutoTask FromCron(SessionCron cron, string folder, string? model, DateTimeOffset now) =>
        FromCron(cron, folder, model, now, out _);

    /// <summary>Vorschlag einer neuen Aufgabe aus <paramref name="cron"/> (Kopf, „Regeln“); <paramref name="warning"/> =
    /// <see cref="TooFrequent"/>, wenn der Takt auf „jede Stunde“ gesetzt wurde, sonst null.</summary>
    public static AutoTask FromCron(SessionCron cron, string folder, string? model, DateTimeOffset now, out string? warning)
    {
        ArgumentNullException.ThrowIfNull(cron);
        ArgumentNullException.ThrowIfNull(folder);
        warning = null;
        var today = DateOnly.FromDateTime(now.DateTime);
        var schedule = Hourly(AutoTaskSchedule.FromCron(cron.Schedule), out var hourly);
        if (hourly) warning = TooFrequent;
        if (schedule.Kind == ScheduleKind.EveryHours)
            schedule = schedule with { StartDate = today };
        var name = PromptStart(cron.Prompt);
        return new AutoTask(
            Id: "", Name: name.Length == 0 ? FallbackName : name, Prompt: cron.Prompt, Folder: folder, Schedule: schedule,
            Model: model, Effort: null, Approval: ApprovalMode.Inherit, AllowedTools: [], MaxBudgetUsd: null,
            MaxMinutes: AutoTask.DefaultMaxMinutes, ToastOnDone: false, Active: true, CreatedAt: now, ActiveSince: now,
            LastScheduledRun: null);
    }

    /// <summary>Ein Cron, dessen Termine weniger als <see cref="AutoTaskSchedule.MinGapMinutes"/> Minuten auseinanderliegen,
    /// wird „jede Stunde“ ab 00:‹erste Minute›, ohne Startdatum; <paramref name="changed"/> = true. Jeder
    /// andere Takt (auch ein ungültiger Cron) bleibt dieselbe Instanz.</summary>
    internal static AutoTaskSchedule Hourly(AutoTaskSchedule schedule, out bool changed)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (schedule.Kind == ScheduleKind.Cron && schedule.IsTooFrequent()
            && CronExpression.TryParse(schedule.Cron!, out var parsed, out _))
        {
            changed = true;
            return new AutoTaskSchedule(ScheduleKind.EveryHours, 1, StartTime: new TimeOnly(0, parsed.MinuteValues.Min()));
        }
        changed = false;
        return schedule;
    }
}
