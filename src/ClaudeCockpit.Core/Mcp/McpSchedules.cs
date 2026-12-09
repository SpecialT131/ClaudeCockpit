// McpSchedules.cs – Takt aus create_task und update_task vor dem Speichern ergänzen
// Stand: 2026-11-18
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Mcp;

/// <summary>Takt einer Eingabe ergänzen (Regeln im Kopf der Datei).</summary>
public static class McpSchedules
{
    /// <summary>Der Takt, wie er gespeichert wird; <paramref name="note"/> = Hinweis für Claude, wenn ein zu häufiger Cron zu
    /// „jede Stunde“ wurde, sonst null.</summary>
    public static AutoTaskSchedule Normalize(AutoTaskSchedule schedule, DateOnly today, out string? note)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        var result = AutoTaskDrafts.Hourly(schedule, out var hourly);
        if (result.StartDate is null && result.Kind is ScheduleKind.EveryHours or ScheduleKind.EveryDays or ScheduleKind.EveryWeeks)
            result = result with { StartDate = today };
        note = hourly ? McpTexts.HourlyNote(result.Describe()) : null;
        return result;
    }
}
