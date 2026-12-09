// AutoTaskContinueGuard.cs – Sperre gegen doppeltes „Im Gespräch fortsetzen“ derselben Sitzung
// Zweck: Ein Doppelklick auf den Knopf schickt zwei task-continue; der Host
//        startet je Lauf nur ein Cockpit mit --resume und ignoriert weitere Nachrichten für denselben Lauf 5 s lang.
// Stand: 2026-11-22
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Sperre je Lauf für „Im Gespräch fortsetzen“. Regeln im Kopf der Datei.</summary>
public sealed class AutoTaskContinueGuard
{
    /// <summary>So lange wird eine zweite Nachricht für denselben Lauf ignoriert.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, DateTimeOffset> _last = new(StringComparer.Ordinal);

    public bool TryEnter(string key, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(key);
        foreach (var old in _last.Where(p => now < p.Value || now - p.Value >= Window).Select(p => p.Key).ToArray())
            _last.Remove(old);
        if (_last.ContainsKey(key)) return false;
        _last[key] = now;
        return true;
    }

    /// <summary>Gibt <paramref name="key"/> frei: Der angenommene Druck hat nichts gestartet, weil der Aufrufer ihn danach
    /// abgelehnt hat; ein zweiter Druck gilt dann nicht als Doppelklick.
    /// Ein unbekannter Schlüssel ändert nichts.</summary>
    public void Forget(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _last.Remove(key);
    }
}
