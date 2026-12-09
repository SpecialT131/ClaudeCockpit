// AutoTaskSuggestions.cs – Vorschläge für „Modell“ und „Effort“ im Formular der Aufgaben (tasks-state.suggestions)
// Stand: 2026-11-17
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Vorschläge für Modell und Effort (<c>tasks-state.suggestions</c>).</summary>
public sealed record AutoTaskSuggestions(IReadOnlyList<string> Models, IReadOnlyList<string> Efforts)
{
    /// <summary>Höchstens so viele Vorschläge je Liste.</summary>
    public const int Max = 20;

    /// <summary>Keine Vorschläge.</summary>
    public static AutoTaskSuggestions Empty { get; } = new([], []);

    /// <summary>Vorschläge aus Gesehenem und den Aufgaben (Regeln im Kopf der Datei).</summary>
    public static AutoTaskSuggestions Build(IEnumerable<string?> seenModels, string? seenEffort, IEnumerable<AutoTask> tasks)
    {
        ArgumentNullException.ThrowIfNull(seenModels);
        ArgumentNullException.ThrowIfNull(tasks);
        var list = tasks.Where(t => t is not null).ToList();
        return new AutoTaskSuggestions(
            Collect(seenModels.Concat(list.Select(t => t.Model))),
            Collect(new[] { seenEffort }.Concat(list.Select(t => t.Effort))));
    }

    private static string[] Collect(IEnumerable<string?> values)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var value in values)
        {
            if (result.Count >= Max) break;
            if (value is null || !AutoTask.IsSafeValue(value) || !seen.Add(value)) continue;
            result.Add(value);
        }
        return result.ToArray();
    }
}
