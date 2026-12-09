// FailureLogGate.cs – Schranke für wiederkehrende Fehlerzeilen im Protokoll: die ersten n, danach jede m-te
// Zweck: Eine Regel für alle Stellen, die in einem Takt oder je Nachricht scheitern können (Agenten-Takt und Handschlag
//        des Hauptfensters, Fehler des Agentenfensters, Sendefehler der Senke der Bridge): Das Protokoll zeigt den
//        Anfang und danach noch, dass der Fehler anhält, ohne bei Dauerfehlern volllaufen. Je Stelle eine Instanz mit
//        eigenem Zähler (ein kaputtes Agentenfenster zählt nicht für das Hauptfenster).
// Stand: 2026-11-08
namespace ClaudeCockpit.Core.Logging;

public sealed class FailureLogGate
{
    private readonly int _first;
    private readonly int _everyNth;

    /// <param name="first">So viele Fehler kommen alle ins Protokoll (mindestens 0).</param>
    /// <param name="everyNth">Danach jeder so-vielte (gezählt ab dem ersten Fehler; mindestens 1).</param>
    public FailureLogGate(int first = 3, int everyNth = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfLessThan(everyNth, 1);
        _first = first;
        _everyNth = everyNth;
    }

    /// <summary>Zahl der bisher gezählten Fehler (für „(n. Fehler)“ im Protokoll).</summary>
    public long Count { get; private set; }

    /// <summary>Zählt einen Fehler; true, wenn er ins Protokoll soll.</summary>
    public bool ShouldLog()
    {
        Count++;
        return Count <= _first || Count % _everyNth == 0;
    }

    /// <summary>Wie <see cref="ShouldLog()"/>; ein Fehler mit <paramref name="closing"/> (er schließt ein Fenster) kommt
    /// außerdem einmal je Instanz sicher ins Protokoll, auch jenseits der Schranke. Der erste schließende Fehler verbraucht den sicheren Eintrag, auch
    /// wenn er ohnehin gezählt ins Protokoll kommt.</summary>
    public bool ShouldLog(bool closing)
    {
        var counted = ShouldLog();   // zählt immer
        var forced = closing && !_closingLogged;
        if (forced) _closingLogged = true;
        return counted || forced;
    }

    private bool _closingLogged;
}
