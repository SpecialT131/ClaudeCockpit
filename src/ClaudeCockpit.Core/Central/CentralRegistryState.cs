// CentralRegistryState.cs – wann die Zentrale ihren Eintrag in agent-windows.json schreibt
// Zweck: Die Zentrale trägt sich mit dem Bildschirm, auf dem sie liegt,
//        in agent-windows.json ein (AgentWindowRegistry.Update im Thread-Pool, Mutex bis 2 s), damit sich kein Agentenfenster
//        maximiert über sie legt. Vorher wurde der Bildschirm schon vor dem Schreiben gemerkt; scheiterte es, versuchte die
//        Zentrale es erst nach dem nächsten Bildschirmwechsel wieder. Jetzt gilt ein Bildschirm erst nach gelungenem Schreiben
//        als eingetragen, und das nächste Folgen versucht es erneut.
// Stand: 2026-11-21
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Central;

/// <summary>Stand des Eintrags der Zentrale in agent-windows.json (Kopf). Thread-sicher.</summary>
public sealed class CentralRegistryState
{
    private readonly object _gate = new();
    private PixelRect? _written;   // zuletzt gelungen eingetragen
    private PixelRect? _pending;   // zuletzt begonnen, Ergebnis steht aus
    private bool _begun;
    private bool _stopped;

    /// <summary>Ob jetzt der Eintrag mit <paramref name="screen"/> zu schreiben ist (Kopf).</summary>
    public bool Begin(PixelRect screen)
    {
        lock (_gate)
        {
            if (_stopped || _pending == screen || (_pending is null && _written == screen)) return false;
            _pending = screen;
            _begun = true;
            return true;
        }
    }

    /// <summary>Ergebnis des Schreibens mit <paramref name="screen"/> (Kopf).</summary>
    public void Done(PixelRect screen, bool ok)
    {
        lock (_gate)
        {
            if (ok) _written = screen;
            if (_pending == screen) _pending = null;
        }
    }

    /// <summary>Schließen (Kopf): true, wenn der Eintrag zu entfernen ist.</summary>
    public bool Stop()
    {
        lock (_gate)
        {
            if (_stopped) return false;
            _stopped = true;
            return _begun;
        }
    }
}
