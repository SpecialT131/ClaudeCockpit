// CentralRunningState.cs – im Cockpit: „läuft eine Zentrale?“ (Knopf „⇤ In den Rahmen“, frame-state) mit Generationszähler
// Stand: 2026-11-22
namespace ClaudeCockpit.Core.Central;

/// <summary>„Läuft eine Zentrale?“ im Cockpit mit Generationszähler (Kopf der Datei).</summary>
public sealed class CentralRunningState
{
    private int _generation;

    /// <summary>Zuletzt bekannt: eine Zentrale läuft.</summary>
    public bool Running { get; private set; }

    /// <summary>Ein Befehl der Zentrale bzw. die Antwort auf eine Bitte: gilt sofort, ältere Prüfungen verfallen.</summary>
    public void Set(bool running)
    {
        Running = running;
        _generation++;
    }

    /// <summary>Beginn einer Prüfung; das Ergebnis geht mit dieser Marke an <see cref="ApplyCheck"/>.</summary>
    public int BeginCheck() => _generation;

    /// <summary>Ergebnis der Prüfung mit der Marke <paramref name="generation"/>: übernommen (true) nur, wenn seitdem kein Befehl
    /// und keine Bitte kam.</summary>
    public bool ApplyCheck(int generation, bool running)
    {
        if (generation != _generation) return false;
        Running = running;
        return true;
    }
}
