// AutoTaskBeforeClaude.cs – Stand einer Aufgabe vor Claudes Änderung („Vorstand“, beforeClaude in tasks.json)
// Stand: 2026-12-12
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Stand vor Claudes Änderung: die Felder, die Claude ändern darf, und aktiv/pausiert.</summary>
public sealed record AutoTaskBeforeClaude(string Name, string Prompt, AutoTaskSchedule Schedule, string? Model, string? Effort,
    int MaxMinutes, bool ToastOnDone, bool Active)
{
    /// <summary>Die acht Werte von <paramref name="task"/>.</summary>
    public static AutoTaskBeforeClaude Of(AutoTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return new AutoTaskBeforeClaude(task.Name, task.Prompt, task.Schedule, task.Model, task.Effort, task.MaxMinutes,
            task.ToastOnDone, task.Active);
    }

    /// <summary><paramref name="task"/> mit den sieben Feldern des Vorstands; <c>Active</c>, <c>ActiveSince</c>, Vermerke,
    /// Rechte und Ordner bleiben unverändert (auch <c>BeforeClaude</c> selbst).</summary>
    public AutoTask ApplyTo(AutoTask task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task with
        {
            Name = Name, Prompt = Prompt, Schedule = Schedule, Model = Model, Effort = Effort, MaxMinutes = MaxMinutes,
            ToastOnDone = ToastOnDone,
        };
    }
}
