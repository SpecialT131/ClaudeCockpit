// CentralOpen.cs – Knopf „◈ Zentrale“ eines Cockpits: die laufende Zentrale nach vorn holen oder eine neue starten
// Zweck: JS → Host
//        `central-open` der Hauptseite (Knopf `#status-central` der Statusleiste und `#exit-central` der Ende-Anzeige). Rein,
//        ohne Fenster, Mutex und Dateien – die App (MainWindow.Central.cs) liest die Statusdateien im Hintergrund, fragt
//        Decide, schickt central-show bzw. startet den Prozess.
// Stand: 2026-11-20
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Central;

/// <summary>Ergebnis von <see cref="CentralOpen.Decide"/>: genau einer der zwei Fälle.</summary>
public abstract record CentralOpenDecision
{
    private CentralOpenDecision()
    {
    }

    /// <summary>Die laufende Zentrale (Prozess <paramref name="Pid"/>, Fenster <paramref name="Hwnd"/>) bekommt central-show.</summary>
    public sealed record Front(int Pid, long Hwnd) : CentralOpenDecision;

    /// <summary>Eine Zentrale starten (<see cref="CentralOpen.StartArguments"/>).</summary>
    public sealed record Start : CentralOpenDecision;
}

/// <summary>Knopf „◈ Zentrale“ eines Cockpits (Regeln im Kopf der Datei).</summary>
public static class CentralOpen
{
    /// <summary>Nach vorn holen oder starten (Kopf). <paramref name="entries"/> sind die lebenden Einträge der Statusdateien
    /// (<see cref="CockpitStatusStore.ReadAll"/>) oder null ohne Ordner. Wirft nie.</summary>
    public static CentralOpenDecision Decide(IReadOnlyList<CockpitStatus>? entries, bool frontFailed)
    {
        if (frontFailed || entries is null) return new CentralOpenDecision.Start();
        return CentralHandoff.FindCentral(entries) is { } central
            ? new CentralOpenDecision.Front(central.Pid, central.Hwnd)
            : new CentralOpenDecision.Start();
    }

    /// <summary>Argumente einer neuen Zentrale aus diesem Cockpit (Kopf): <c>--cockpit-start</c> und die Prüf-Optionen von
    /// <paramref name="current"/>, ohne Ordnerwahl.</summary>
    public static IReadOnlyList<string> StartArguments(LaunchOptions current) =>
        HandoffArguments.BuildCentral(current, pickFolder: false);
}
