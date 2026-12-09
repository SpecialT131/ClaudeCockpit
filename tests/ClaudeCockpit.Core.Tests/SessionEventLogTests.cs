// SessionEventLogTests.cs – Verlauf der Sitzung aus den Ereignissen des Detektors (SessionEventLog, HistoryDto)
// Zweck: Einträge älteste zuerst mit fortlaufender Id und der Art in kebab-case, WaitEnded
//        setzt EndedAt an der offenen Zeile „wartet“ statt einer eigenen Zeile, höchstens 2000 Einträge (die ältesten
//        fallen weg und zählen als dropped), Version steigt nur mit einer Änderung; Warten von Agenten kommt nicht in den
//        Verlauf.
// Stand: 2026-11-02
using ClaudeCockpit.Core.Session;
using static ClaudeCockpit.Core.Session.SessionEventKind;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionEventLogTests
{
    private readonly SessionEventLog _log = new();

    private static SessionEvent MainWait(double seconds, string tool = "Bash", string summary = "git status") =>
        new(WaitStarted, At(seconds), Name: "Hauptsitzung", WaitKind: "permission", Tool: tool, Summary: summary);

    private static SessionEvent MainWaitEnded(double seconds, long durationMs, string tool = "Bash", string summary = "git status") =>
        new(WaitEnded, At(seconds), Name: "Hauptsitzung", WaitKind: "permission", Tool: tool, Summary: summary, DurationMs: durationMs);

    [Fact]
    public void Einträge_älteste_zuerst_mit_steigender_Id()
    {
        var empty = _log.Snapshot();
        Assert.Equal((0, 0, 0), (empty.Items.Count, empty.Dropped, empty.Version));

        _log.Add([
            new SessionEvent(RunStarted, At(1), RunKey: "r1", RunName: "review"),
            new SessionEvent(AgentEnded, At(2), AgentId: "w1", Name: "Prüfer", AgentKind: "workflow-agent", State: "done", RunKey: "r1",
                             RunName: "review", DurationMs: 2000),
            new SessionEvent(GateDone, At(3), RunKey: "r1", RunName: "review", GateIndex: 0, GateTitle: "Eins", Done: 1, Total: 1,
                             NextGate: "Zwei"),
        ]);
        _log.Add([
            new SessionEvent(RunEnded, At(4), State: "error", RunKey: "r1", RunName: "review", Done: 1, Total: 2, DurationMs: 4000),
            MainWait(5),
            new SessionEvent(MainDone, At(6)),
            new SessionEvent(MainFailed, At(7), Reason: "API Error: Rate limit reached"),
        ]);

        var history = _log.Snapshot();
        Assert.Equal((0, 2), (history.Dropped, history.Version));
        Assert.Equal(2, _log.Version);
        Assert.Equal(
            [
                new HistoryItemDto(1, At(1), "run-started", null, null, null, null, "r1", "review", null, null, null, null, null, null, null,
                                   null, null, null),
                new HistoryItemDto(2, At(2), "agent-ended", "w1", "Prüfer", "workflow-agent", "done", "r1", "review", null, null, null, null,
                                   null, null, null, null, 2000, null),
                new HistoryItemDto(3, At(3), "gate-done", null, null, null, null, "r1", "review", 0, "Eins", 1, 1, null, null, null, null,
                                   null, null),
                new HistoryItemDto(4, At(4), "run-ended", null, null, null, "error", "r1", "review", null, null, 1, 2, null, null, null,
                                   null, 4000, null),
                new HistoryItemDto(5, At(5), "wait", null, "Hauptsitzung", null, null, null, null, null, null, null, null, "permission",
                                   "Bash", "git status", null, null, null),
                new HistoryItemDto(6, At(6), "main-done", null, null, null, null, null, null, null, null, null, null, null, null, null,
                                   null, null, null),
                new HistoryItemDto(7, At(7), "main-failed", null, null, null, null, null, null, null, null, null, null, null, null, null,
                                   null, null, "API Error: Rate limit reached"),
            ],
            history.Items);

        _log.Add([]);                                                   // nichts Neues: Version bleibt
        Assert.Equal(2, _log.Version);
        Assert.Same(history, _log.Snapshot());                          // gleiche Version, gleicher Schnappschuss
    }

    [Fact]
    public void WaitEnded_setzt_EndedAt_statt_eigener_Zeile()
    {
        _log.Add([MainWait(1)]);
        Assert.Equal(1, _log.Version);

        _log.Add([MainWaitEnded(4, 3000)]);
        var history = _log.Snapshot();
        Assert.Equal(2, history.Version);                               // nur EndedAt geändert: trotzdem neue Version
        var row = Assert.Single(history.Items);
        Assert.Equal((1, "wait", At(1), (DateTimeOffset?)At(4), (long?)3000), (row.Id, row.Kind, row.At, row.EndedAt, row.DurationMs));

        // Ersetzt eine neue Anfrage die alte (Ende und Beginn im selben Schub), endet die alte Zeile, die neue bleibt offen
        _log.Add([MainWait(5, "Write", "a.txt")]);
        _log.Add([MainWaitEnded(7, 2000, "Write", "a.txt"), MainWait(7, "Edit", "b.txt")]);
        Assert.Equal(
            new (int, DateTimeOffset?)[] { (1, At(4)), (2, At(7)), (3, null) },
            _log.Snapshot().Items.Select(i => (i.Id, i.EndedAt)));

        // Ohne offene Zeile ändert ein WaitEnded nichts
        _log.Add([MainWaitEnded(9, 2000, "Edit", "b.txt")]);
        var version = _log.Version;
        _log.Add([MainWaitEnded(10, 3000)]);
        Assert.Equal(version, _log.Version);
        Assert.Equal(3, _log.Snapshot().Items.Count);
    }

    [Fact]
    public void Warten_von_Agenten_kommen_nicht_in_den_Verlauf()   // Freigaben der Agenten stehen an der Kachel
    {
        _log.Add([
            new SessionEvent(WaitStarted, At(1), AgentId: "a1", Name: "Recherche", WaitKind: "question", Tool: "AskUserQuestion",
                             Summary: "Welche Datei?"),
        ]);
        Assert.Equal((0, 0), (_log.Version, _log.Snapshot().Items.Count));

        _log.Add([MainWait(2)]);
        _log.Add([new SessionEvent(WaitEnded, At(3), AgentId: "a1", Name: "Recherche", WaitKind: "question", DurationMs: 2000)]);
        Assert.Equal(1, _log.Version);                                   // das Ende eines Agenten beendet die Zeile der Hauptsitzung nicht
        Assert.Null(Assert.Single(_log.Snapshot().Items).EndedAt);
    }

    [Fact]
    public void Über_2000_fallen_die_ältesten_weg_und_zählen_als_dropped()
    {
        for (var i = 0; i < 1999; i++) _log.Add([new SessionEvent(MainDone, At(i))]);
        Assert.Equal((1999, 0), (_log.Snapshot().Items.Count, _log.Snapshot().Dropped));

        _log.Add([new SessionEvent(MainDone, At(1999)), new SessionEvent(MainDone, At(2000)), new SessionEvent(MainDone, At(2001))]);
        var history = _log.Snapshot();
        Assert.Equal((2000, 2), (history.Items.Count, history.Dropped));
        Assert.Equal((3, 2002), (history.Items[0].Id, history.Items[^1].Id));   // Ids laufen weiter

        var small = new SessionEventLog(max: 2);
        small.Add([MainWait(1)]);
        small.Add([new SessionEvent(MainDone, At(2)), new SessionEvent(MainDone, At(3))]);
        small.Add([MainWaitEnded(4, 3000)]);                            // die offene Zeile ist weggefallen: nichts
        Assert.Equal((2, 1), (small.Version, small.Snapshot().Dropped));
        Assert.Equal([2, 3], small.Snapshot().Items.Select(i => i.Id));
    }
}
