// EditorChoiceRequests.cs – offene Anfragen „Öffnen mit …“ zwischen editor-choice (Host → Seite) und editor-chosen (Seite →
//                           Host)
// Stand: 2026-10-25
namespace ClaudeCockpit.Core.Editors;

/// <summary>Was eine Antwort aus „Öffnen mit …“ bedeutet.</summary>
public enum EditorChoiceKind
{
    /// <summary>Keine offene Anfrage mit dieser Kennung (schon beantwortet, verdrängt oder nie gestellt).</summary>
    UnknownRequest,
    /// <summary>Dialog abgebrochen (<c>choice</c> <c>""</c>).</summary>
    Cancelled,
    /// <summary>Ein angebotener Editor.</summary>
    Offered,
    /// <summary>„Anderes Programm …“ (<c>choice</c> <c>other</c>).</summary>
    Other,
    /// <summary>Eine Kennung, die nicht angeboten war.</summary>
    UnknownChoice,
}

/// <summary>Eine offene Anfrage: geprüfte Datei, Zeile, Spalte und die angebotenen Editoren (Kopie).</summary>
public sealed record EditorChoiceRequest(string File, int Line, int Column, IReadOnlyList<DetectedEditor> Choices);

/// <summary>Ergebnis von <see cref="EditorChoiceRequests.Answer"/>: <see cref="Request"/> bei allem außer
/// <see cref="EditorChoiceKind.UnknownRequest"/>, <see cref="Editor"/> nur bei <see cref="EditorChoiceKind.Offered"/>.</summary>
public sealed record EditorChoiceAnswer(EditorChoiceKind Kind, EditorChoiceRequest? Request, DetectedEditor? Editor);

public sealed class EditorChoiceRequests
{
    /// <summary>Höchstens so viele offene Anfragen; darüber fällt die älteste weg.</summary>
    public const int MaxOpen = 4;

    /// <summary>Wahl „Anderes Programm …“.</summary>
    public const string OtherChoice = "other";

    private readonly List<(int Id, EditorChoiceRequest Request)> _open = [];
    private int _lastId;

    /// <summary>Zahl der offenen Anfragen.</summary>
    public int Count => _open.Count;

    /// <summary>Neue Anfrage; liefert ihre Kennung (ab 1, steigend).</summary>
    public int Ask(string checkedFile, int line, int column, IReadOnlyList<DetectedEditor> choices)
    {
        ArgumentNullException.ThrowIfNull(checkedFile);
        ArgumentNullException.ThrowIfNull(choices);
        if (_open.Count >= MaxOpen)
            _open.RemoveAt(0);
        var id = ++_lastId;
        _open.Add((id, new EditorChoiceRequest(checkedFile, line, column, choices.ToArray().AsReadOnly())));
        return id;
    }

    /// <summary>Antwort der Seite (Kopf, „Regeln“); verbraucht die Anfrage.</summary>
    public EditorChoiceAnswer Answer(int request, string choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var index = _open.FindIndex(e => e.Id == request);
        if (index < 0) return new EditorChoiceAnswer(EditorChoiceKind.UnknownRequest, null, null);
        var pending = _open[index].Request;
        _open.RemoveAt(index);
        if (choice.Length == 0) return new EditorChoiceAnswer(EditorChoiceKind.Cancelled, pending, null);
        if (choice == OtherChoice) return new EditorChoiceAnswer(EditorChoiceKind.Other, pending, null);
        return pending.Choices.FirstOrDefault(c => string.Equals(c.PresetId, choice, StringComparison.Ordinal)) is { } editor
            ? new EditorChoiceAnswer(EditorChoiceKind.Offered, pending, editor)
            : new EditorChoiceAnswer(EditorChoiceKind.UnknownChoice, pending, null);
    }
}
