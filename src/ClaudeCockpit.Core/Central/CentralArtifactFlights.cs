// CentralArtifactFlights.cs – höchstens ein laufender Sprung in die Zentrale je Artefakt
// Zweck: Fix „Mehrfachklick auf ein Artefakt“. Ein Klick auf einen Artefakt-Link prüft im
//        Thread-Pool, ob die Zentrale das Artefakt als Reiter hält, und wartet dort auf das Loslassen von Strg (höchstens 5 s).
//        Ohne Sperre belegte jeder weitere Klick bei gehaltenem Strg einen weiteren Pool-Thread (gemessen: Antwortzeit des
//        Pools bis 5,2 s, HookServer bis 3,3 s) und schickte der Zentrale einen eigenen Befehl. Solange ein Sprung
//        zu demselben Artefakt läuft, ist ein weiterer Klick wirkungslos: der laufende zeigt dasselbe.
// Stand: 2026-12-01
namespace ClaudeCockpit.Core.Central;

/// <summary>Die laufenden Sprünge, je normalisiertem Link höchstens einer (Regeln im Kopf der Datei).</summary>
public sealed class CentralArtifactFlights
{
    /// <summary>Ein laufender Sprung; <see cref="AfterLocal"/> läuft nach dem Anzeigen im Cockpit selbst.</summary>
    public sealed class Flight
    {
        internal Flight(string url, Action? afterLocal)
        {
            Url = url;
            AfterLocal = afterLocal;
        }

        public string Url { get; }

        public Action? AfterLocal { get; internal set; }

        /// <summary>Ein weiterer Klick traf auf diesen Sprung.</summary>
        internal bool Repeated { get; set; }

        /// <summary>Der Sprung wartet auf das Loslassen von Strg.</summary>
        internal bool IsWaiting { get; set; }

        /// <summary>Der Hinweis zu diesem Sprung ist gezeigt (einmal je Sprung).</summary>
        internal bool HintShown { get; set; }
    }

    private readonly Dictionary<string, Flight> _running = new(StringComparer.Ordinal);

    /// <summary>Beginnt einen Sprung; null, wenn zu diesem Link schon einer läuft.</summary>
    public Flight? Begin(string normalizedUrl, Action? afterLocal)
    {
        ArgumentException.ThrowIfNullOrEmpty(normalizedUrl);
        if (_running.TryGetValue(normalizedUrl, out var running))
        {
            running.AfterLocal ??= afterLocal;
            running.Repeated = true;
            return null;
        }
        var flight = new Flight(normalizedUrl, afterLocal);
        _running.Add(normalizedUrl, flight);
        return flight;
    }

    /// <summary>Der Sprung wartet ab jetzt auf das Loslassen von Strg (das Ziel in der Zentrale ist gefunden); true, wenn der
    /// Hinweis jetzt fällig ist (ein weiterer Klick kam schon). Nach dem Ende des Sprungs ohne Wirkung.</summary>
    public bool Waiting(Flight flight)
    {
        ArgumentNullException.ThrowIfNull(flight);
        if (!IsRunning(flight)) return false;
        flight.IsWaiting = true;
        return TakeHint(flight);
    }

    /// <summary>Nach einem <see cref="Begin"/> mit null: true, wenn der Hinweis zu diesem Link jetzt fällig ist – der laufende
    /// Sprung wartet wirklich und hat ihn noch nicht gezeigt.</summary>
    public bool TakeWaitHint(string normalizedUrl)
    {
        ArgumentException.ThrowIfNullOrEmpty(normalizedUrl);
        return _running.TryGetValue(normalizedUrl, out var running) && TakeHint(running);
    }

    /// <summary>Der Sprung ist zu Ende; mehrfach aufrufbar. true, wenn der Hinweis jetzt verschwinden soll: dieser Sprung zeigte
    /// ihn, und kein anderer laufender zeigt ihn noch (alle teilen eine Leiste mit einem <c>scope</c>).</summary>
    public bool End(Flight flight)
    {
        ArgumentNullException.ThrowIfNull(flight);
        if (!IsRunning(flight)) return false;
        _running.Remove(flight.Url);
        return flight.HintShown && !_running.Values.Any(f => f.HintShown);
    }

    private bool IsRunning(Flight flight) =>
        _running.TryGetValue(flight.Url, out var running) && ReferenceEquals(running, flight);

    private static bool TakeHint(Flight flight)
    {
        if (flight is not { Repeated: true, IsWaiting: true, HintShown: false }) return false;
        flight.HintShown = true;
        return true;
    }
}
