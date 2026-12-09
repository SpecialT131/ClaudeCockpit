// CockpitExitTargetsTests.cs – auf welche Prozesse die Zentrale nach dem Lesen der Statusdateien wartet
// Zweck: Für jedes lebende Cockpit der Art session (auch mit
//        Ende-Anzeige) wartet die Zentrale auf das Ende seines Prozesses und liest dann neu – ohne Dateizugriff und ohne Takt,
//        auch minimiert. Geprüft wird die reine Auswahl: je Prozessnummer und Startzeit einmal, nie die Zentrale selbst, und
//        welche Wartenden dazukommen bzw. wegfallen (eine wiederverwendete Nummer mit anderer Startzeit gilt als neu).
// Stand: 2026-11-20
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitExitTargetsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);

    private static CockpitStatus Status(int pid, long started, string kind = CockpitStatusKinds.Session, string state = CockpitStates.Working) =>
        new(kind, pid, started, 1000 + pid, @"C:\proj", null, null, null, state, null, null, null, null, null, null, null, 0, null,
            null, T0);

    [Fact]
    public void Ziele_sind_Cockpits_der_Art_session_je_Nummer_und_Startzeit_einmal()
    {
        var targets = CockpitExitTargets.Of(
        [
            Status(4711, 1000),
            Status(4711, 1000),                                    // doppelt gelesen
            Status(4800, 2000, state: CockpitStates.Ended),        // Ende-Anzeige: der Prozess läuft noch
            Status(4900, 3000, kind: CockpitStatusKinds.Central),  // die Zentrale selbst nie
            Status(5000, 4000, kind: "zukunft"),
        ]);

        Assert.Equal([(4711, 1000L), (4800, 2000L)], targets);
    }

    [Fact]
    public void Dazu_und_weg_wiederverwendete_Nummer_gilt_als_neu()
    {
        var (add, remove) = CockpitExitTargets.Diff([(4711, 1000L), (4800, 2000L)], [(4711, 1000L), (4800, 2500L), (4900, 3000L)]);

        Assert.Equal([(4800, 2500L), (4900, 3000L)], add);
        Assert.Equal([(4800, 2000L)], remove);

        var (none, all) = CockpitExitTargets.Diff([(4711, 1000L)], []);
        Assert.Empty(none);
        Assert.Equal([(4711, 1000L)], all);
    }
}
