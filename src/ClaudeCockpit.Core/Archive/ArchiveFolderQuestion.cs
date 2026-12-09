// ArchiveFolderQuestion.cs – Frage beim Wechsel eines Ablageorts und Zustände der Orte im Dialog „Ablageorte“ (Archiv-Standardort)
// Stand: 2026-12-04
namespace ClaudeCockpit.Core.Archive;

/// <summary>Zustand eines Ablageorts im Dialog „Ablageorte“.</summary>
public static class ArchiveLocationStates
{
    public const string Running = "running", Paused = "paused", NoRoom = "noRoom", Pending = "pending", Off = "off", Former = "former", Invalid = "invalid",
        NotSetUp = "notSetUp";
}

/// <summary>Die Frage beim Wechsel eines Ablageorts: <paramref name="Target"/> <c>default</c>
/// oder <c>project</c>, <paramref name="Project"/> nur bei <c>project</c>, bisheriger Ort <paramref name="From"/> und neuer
/// <paramref name="To"/> (je in der Form von CleanFolder), Größe des Archivs am bisherigen Ort, freier Platz und Laufwerk am Ziel
/// (null = unbekannt).</summary>
public sealed record ArchiveFolderQuestion(int Id, string Target, string? Project, string From, string To, long? Bytes, long? FreeBytes,
    string? Drive)
{
    /// <summary>Ob „Ja“ (verschieben) geht (<see cref="ArchiveMoveRules.CanMove"/>).</summary>
    public bool CanMove => ArchiveMoveRules.CanMove(Bytes, FreeBytes);
}

public static class ArchiveMoveRules
{
    /// <summary>„Ja“ geht, wenn am Ziel nach dem Verschieben noch <see cref="ArchiveSpace.PauseBytes"/> frei bleiben; ist
    /// <paramref name="bytes"/> oder <paramref name="targetFree"/> unbekannt, true.</summary>
    public static bool CanMove(long? bytes, long? targetFree) =>
        bytes is not { } size || targetFree is not { } free || free - size >= ArchiveSpace.PauseBytes;

    /// <summary>Wird gefragt? Bisheriger Ort bekannt und gültig, anders als das Ziel (CleanFolder, ohne Groß/klein) und mit
    /// Archiv (<paramref name="hasArchive"/> mit dem bisherigen Ort in der Form von CleanFolder; liest die Platte – nicht auf
    /// dem UI-Thread).</summary>
    public static bool Ask(string? oldFolder, string target, Func<string, bool> hasArchive)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(hasArchive);
        if (ArchiveLocations.CleanFolder(oldFolder) is not { } old) return false;
        var to = ArchiveLocations.CleanFolder(target) ?? target;
        return !string.Equals(old, to, StringComparison.OrdinalIgnoreCase) && hasArchive(old);
    }
}

/// <summary>Die offene Frage beim Ordnerwechsel und ihre Kennung. Nur auf dem UI-Thread benutzen (keine Sperre).</summary>
public sealed class ArchiveFolderPending
{
    private int _lastId;
    private ArchiveFolderQuestion? _open;

    /// <summary>Neue Frage mit der nächsten Kennung (ab 1); ersetzt eine offene. <paramref name="build"/> bekommt die Kennung
    /// und muss eine Frage mit genau dieser Kennung liefern (sonst <see cref="InvalidOperationException"/>).</summary>
    public ArchiveFolderQuestion Open(Func<int, ArchiveFolderQuestion> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        _open = null;
        _lastId = _lastId == int.MaxValue ? 1 : _lastId + 1;
        var question = build(_lastId) ?? throw new InvalidOperationException("Keine Frage gebaut.");
        if (question.Id != _lastId) throw new InvalidOperationException("Die Frage trägt nicht die vergebene Kennung.");
        _open = question;
        return question;
    }

    /// <summary>Die offene Frage mit Kennung <paramref name="id"/>, genau einmal; sonst null (die offene Frage bleibt).</summary>
    public ArchiveFolderQuestion? Take(int id)
    {
        if (_open is not { } question || question.Id != id) return null;
        _open = null;
        return question;
    }

    /// <summary>Eine offene Frage verwerfen (Seite neu geladen, Fenster geschlossen).</summary>
    public void Clear() => _open = null;
}
