// TaskNotice.cs – ein Hinweis des Fensters „Aufgaben“ oder der Zentrale, der den Satz erst beim Lesen bildet
// Stand: 2026-12-18
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Ein Hinweis, dessen Satz je Fläche entsteht (Kopf der Datei).</summary>
public sealed record TaskNotice
{
    private readonly string? _text;
    private readonly AutoTaskRunNote? _note;

    private TaskNotice(string? text, AutoTaskRunNote? note)
    {
        _text = text;
        _note = note;
    }

    /// <summary>„Claude hat die Aufgabe inzwischen erneut geändert“ (Fenster und Zentrale haben je einen Satz).</summary>
    public static TaskNotice ReviewStaleNotice { get; } = new(null, null);

    /// <summary>Ein fertiger Text, der für jede Fläche gleich bleibt.</summary>
    public static TaskNotice Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(text, null);
    }

    /// <summary>Ein Hinweis eines Laufs (<see cref="AutoTaskRunNote"/>).</summary>
    public static TaskNotice Of(AutoTaskRunNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return new(null, note);
    }

    /// <summary>Der Satz für die Fläche in der Sprache des Prozesses.</summary>
    public string For(NoteSurface surface)
    {
        if (_text is not null) return _text;
        if (_note is null)
        {
            var texts = TaskRunTexts.Current;
            return surface == NoteSurface.Central ? texts.CentralReviewStale : texts.ReviewStale;
        }
        return _note.Code == AutoTaskRunNoteCodes.RulesRejected
            ? _note.Values is { } values && values.TryGetValue("error", out var error) ? error : ""   // roh wie AutoTaskRunPolicy.AllowRules
            : AutoTaskRunNotes.Text(_note, surface);
    }
}
