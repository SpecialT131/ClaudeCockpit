// CockpitStatusSnapshotTests.cs – Abbildung der Zustände eines Cockpits auf seine Statusdatei (CockpitStatusSnapshot.From)
//                                 und die Zeiten since und seen (CockpitStatusTimes)
// Stand: 2026-12-05
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Usage;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitStatusSnapshotTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    private static readonly DateTimeOffset Now = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private const string SessionId = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e";

    private static readonly SessionStateDto Opus =
        new("Opus 5.5", "claude-opus-5-5", "high", "default", Ready: true, NotReady: null, Hooks: "ok", Turns: 3);

    /// <summary>Ein Cockpit mit Hooks, ruhend, ohne Wartende; die Tests ändern nur, was sie prüfen.</summary>
    private static CockpitStatusFacts Facts(MainState main = MainState.Idle, bool ended = false,
                                            DateTimeOffset? since = null, DateTimeOffset? seen = null) => new(
        Pid: 4711,
        Started: 1795131913123,
        Hwnd: 0x1A2B3C,
        Cwd: @"C:\proj",
        SessionId: SessionId,
        ProjectDir: "C--proj",
        Title: "Plan der Zentrale",
        Main: main,
        ClaudeEnded: ended,
        Attention: NoAttention,
        ProgramWaitKind: null,
        Since: since,
        Seen: seen,
        Session: Opus,
        Usage: null,
        Tracker: Snapshot(),
        EndHint: null,
        ClaudePid: 4712,
        Now: Now);

    [Fact]
    public void Felder_eines_Cockpits()
    {
        var status = CockpitStatusSnapshot.From(Facts());

        Assert.Equal(new CockpitStatus(
            Kind: CockpitStatusKinds.Session, Pid: 4711, Started: 1795131913123, Hwnd: 0x1A2B3C, Cwd: @"C:\proj",
            ProjectDir: "C--proj", SessionId: SessionId, Title: "Plan der Zentrale", State: CockpitStates.Idle,
            WaitingFor: null, Since: null, Seen: null, Model: "Opus 5.5", Effort: "high", Context: null,
            Agents: new StatusAgents(0, 0), Background: 0, Quota: null, EndHint: null, Updated: Now, ClaudePid: 4712), status);
        Assert.Throws<ArgumentNullException>(() => CockpitStatusSnapshot.From(null!));
    }

    [Fact]
    public void Zustaende_nach_ZE42()
    {
        var since = Now.AddMinutes(-2);
        var waiting = Facts(MainState.Waiting, since: since) with
        {
            Attention = Attention(Waiting(null, kind: "permission", since: since)),
        };
        Assert.Equal((CockpitStates.Waiting, "permission"), Pair(CockpitStatusSnapshot.From(waiting)));
        Assert.Equal((CockpitStates.Working, null), Pair(CockpitStatusSnapshot.From(Facts(MainState.Working, since: since))));
        // fertig: ruhig nach einer Runde, seitdem kein Fenster aktiv (seen < since oder nie)
        Assert.Equal((CockpitStates.Done, null), Pair(CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since, seen: since.AddSeconds(-1)))));
        Assert.Equal((CockpitStates.Done, null), Pair(CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since))));
        // ruhig: seitdem angesehen (seen ≥ since) bzw. noch keine Runde (ohne since)
        Assert.Equal((CockpitStates.Idle, null), Pair(CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since, seen: since))));
        Assert.Equal((CockpitStates.Idle, null), Pair(CockpitStatusSnapshot.From(Facts(MainState.Idle))));
        // beendet geht allem vor, auch einer offenen Freigabe
        Assert.Equal((CockpitStates.Ended, null), Pair(CockpitStatusSnapshot.From(waiting with { ClaudeEnded = true })));

        var status = CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since, seen: Now.AddMinutes(-5)));
        Assert.Equal((since, Now.AddMinutes(-5)), (status.Since, status.Seen));   // beide Zeiten unverändert in der Datei

        static (string State, string? WaitingFor) Pair(CockpitStatus s) => (s.State, s.WaitingFor);
    }

    [Fact]
    public void WaitingFor_nur_beim_Warten_aus_OSC_Hauptsitzung_oder_Agent()
    {
        var waiting = Facts(MainState.Waiting);
        // OSC 7501 meldet blocked mit kind (auch unbekannte Werte wie auth gehen weiter)
        Assert.Equal("auth", CockpitStatusSnapshot.From(waiting with { ProgramWaitKind = "auth" }).WaitingFor);
        Assert.Equal("question", CockpitStatusSnapshot.From(waiting with
        {
            ProgramWaitKind = "question", Attention = Attention(Waiting(null, kind: "permission")),
        }).WaitingFor);
        // ohne OSC: die jüngste Freigabe der Hauptsitzung vor einem wartenden Agenten
        Assert.Equal("question", CockpitStatusSnapshot.From(waiting with
        {
            Attention = Attention(Waiting("a1", kind: "permission", since: At(1)), Waiting(null, kind: "permission", since: At(2)),
                                  Waiting(null, kind: "question", since: At(3))),
        }).WaitingFor);
        // nur ein Agent bzw. eine Hintergrund-Sitzung wartet: dessen Art
        Assert.Equal("permission", CockpitStatusSnapshot.From(waiting with
        {
            Attention = Attention(Waiting(BackgroundSessionDto.AttentionPrefix + "a1b2c3d4", kind: "permission", since: At(1)),
                                  Waiting("a2", kind: "question", since: At(2))),
        }).WaitingFor);
        Assert.Null(CockpitStatusSnapshot.From(waiting).WaitingFor);   // wartet ohne bekannte Art
        // ohne Warten nie, auch wenn eine Freigabe in der Liste steht (OSC sagt idle) oder Claude beendet ist
        var stale = Attention(Waiting(null, kind: "permission"));
        Assert.Null(CockpitStatusSnapshot.From(Facts(MainState.Working) with { Attention = stale, ProgramWaitKind = "permission" }).WaitingFor);
        Assert.Null(CockpitStatusSnapshot.From(waiting with { Attention = stale, ClaudeEnded = true }).WaitingFor);
    }

    [Fact]
    public void Agenten_und_Hintergrund_Sitzungen()
    {
        var snapshot = Snapshot([
            Agent("a1", "running"), Agent("a2", "waiting"), Agent("a3", "running", background: true), Agent("a4", "done"),
            Agent("a5", "idle", kind: "teammate"), Agent("a6", "error"),
        ]) with
        {
            Background = new BackgroundSnapshotDto([
                new BackgroundSessionDto("a1b2c3d4", "a1b2c3d4", "running", 0, At(1), At(2), null),
                new BackgroundSessionDto("s:sess-9", null, "waiting", 1, At(1), At(3), new AttentionInfo("permission", "Bash", "ls", At(3))),
                new BackgroundSessionDto("e5f6a7b8", "e5f6a7b8", "ready", 0, At(1), At(4), null),
            ], MovedTo: "a1b2c3d4"),
        };

        var status = CockpitStatusSnapshot.From(Facts() with { Tracker = snapshot });

        Assert.Equal(new StatusAgents(Running: 2, Waiting: 1), status.Agents);
        Assert.Equal(3, status.Background);   // jede sichtbare Hintergrund-Sitzung dieses Cockpits, auch nach /bg
        Assert.Equal(0, CockpitStatusSnapshot.From(Facts() with { Tracker = Snapshot() with { Background = BackgroundSnapshotDto.Empty } }).Background);
    }

    [Fact]
    public void Angehaengtes_Cockpit_hat_Tracker_ohne_Agenten_und_ohne_sessionId()
    {
        // claude attach: Claude schickt keine Hooks, das Cockpit hat aber eine HookSession mit Tracker,
        // Schnappschuss und Sitzungszustand – Merkmal „angehängt“ ist sessionId null, nicht agents null.
        var pending = new SessionStateDto(null, null, null, null, false, "starting", "pending", 0);
        var status = CockpitStatusSnapshot.From(Facts(MainState.Working, since: Now.AddSeconds(-3)) with
        {
            SessionId = null, ProjectDir = null, Title = null, Session = pending, Tracker = Snapshot(sessionId: null),
        });
        Assert.Null(status.SessionId);
        Assert.Null(status.ProjectDir);
        Assert.Null(status.Title);
        Assert.Equal(new StatusAgents(0, 0), status.Agents);
        Assert.Null(status.Model);
        Assert.Equal(CockpitStates.Working, status.State);
    }

    [Fact]
    public void Angehaengt_nur_mit_der_Kurzkennung_aus_attach()
    {
        // Gestartet mit „attach ‹id›“ (HandoffArguments.AttachTarget): attachedTo trägt die Kurzkennung, auch nach dem
        // Ende (Fakt über den Start wie claudePid; ob die Zeile „angehängt“ ist, entscheidet CentralSessions).
        var attached = Facts(MainState.Waiting, since: Now.AddSeconds(-3)) with
        {
            SessionId = null, ProjectDir = null, Title = null, AttachedTo = "ab12cd34",
        };
        Assert.Equal("ab12cd34", CockpitStatusSnapshot.From(attached).AttachedTo);
        Assert.Equal("ab12cd34", CockpitStatusSnapshot.From(attached with { ClaudeEnded = true }).AttachedTo);

        // Nur eine Kurzkennung nach HookOrigin.IsValidJobId, sonst null.
        foreach (var bad in new[] { "", " ", "-rf", "a b", "a1b2c3d4\n", new string('a', 65) })
            Assert.Null(CockpitStatusSnapshot.From(attached with { AttachedTo = bad }).AttachedTo);

        // „Kein Gespräch zum Fortsetzen“ nach --continue und jedes gewöhnliche Cockpit: nicht angehängt.
        var noConversation = Facts(ended: true, since: Now) with { SessionId = null, EndHint = "no-conversation" };
        var status = CockpitStatusSnapshot.From(noConversation);
        Assert.Equal(("no-conversation", null), (status.EndHint, status.AttachedTo));
        Assert.Null(CockpitStatusSnapshot.From(Facts()).AttachedTo);
    }

    [Fact]
    public void Lage_im_Rahmen_nur_framed_oder_detached()
    {
        // Das Hauptfenster meldet seine Lage im Rahmen der Zentrale; in die Datei kommen nur die zwei bekannten Werte, auch
        // nach dem Ende (die Ende-Anzeige kann im Rahmen stehen). none, leer und alles andere → kein Feld (null).
        Assert.Equal(CockpitFrameStates.Framed, CockpitStatusSnapshot.From(Facts() with { Frame = CockpitFrameStates.Framed }).Frame);
        Assert.Equal(CockpitFrameStates.Detached, CockpitStatusSnapshot.From(Facts() with { Frame = CockpitFrameStates.Detached }).Frame);
        Assert.Equal(CockpitFrameStates.Framed, CockpitStatusSnapshot.From(Facts(ended: true) with { Frame = CockpitFrameStates.Framed }).Frame);
        foreach (var other in new[] { null, CockpitFrameStates.None, "", " ", "Framed", "framed ", "neu" })
            Assert.Null(CockpitStatusSnapshot.From(Facts() with { Frame = other }).Frame);
        Assert.Null(CockpitStatusSnapshot.From(Facts()).Frame);
    }

    [Fact]
    public void From_uebernimmt_den_Raum()
    {
        // Zu wenig Platz am Standardort: Laufwerk und freier Platz wörtlich, nötig = Schätzung + 10 GiB (ArchiveRoom.NeededBytes).
        var room = new ArchiveRoom("C:", 6L << 30, 7L << 30);
        var status = CockpitStatusSnapshot.From(Facts(), room);
        Assert.Equal(new StatusArchiveRoom("C:", 6L << 30, 17L << 30), status.ArchiveRoom);
        Assert.Equal(room.NeededBytes, status.ArchiveRoom!.NeededBytes);
        Assert.Equal(CockpitStatusSnapshot.From(Facts()), status with { ArchiveRoom = null });   // sonst nichts anders

        // Auch nach dem Ende von Claude (der Archivdienst läuft, solange das Fenster steht); ohne Raum null.
        Assert.Equal(status.ArchiveRoom, CockpitStatusSnapshot.From(Facts(ended: true), room).ArchiveRoom);
        Assert.Null(CockpitStatusSnapshot.From(Facts(), null).ArchiveRoom);
        Assert.Null(CockpitStatusSnapshot.From(Facts()).ArchiveRoom);
    }

    [Fact]
    public void Cockpit_ohne_Tracker_und_ohne_sessionId()
    {
        // Ohne Tracker (keine HookSession) – nur OSC 7501 und Start/Ende kennt das Cockpit.
        var attached = Facts(MainState.Working, since: Now.AddSeconds(-3)) with
        {
            SessionId = null, ProjectDir = null, Title = null, Session = null, Usage = null, Tracker = null, Attention = null,
        };

        var status = CockpitStatusSnapshot.From(attached);

        Assert.Null(status.SessionId);
        Assert.Null(status.ProjectDir);
        Assert.Null(status.Agents);       // nur mit Tracker
        Assert.Equal(0, status.Background);
        Assert.Null(status.Model);
        Assert.Null(status.Effort);
        Assert.Null(status.Context);
        Assert.Null(status.Quota);
        Assert.Equal(CockpitStates.Working, status.State);
        Assert.Equal(4712, status.ClaudePid);
        Assert.Null(CockpitStatusSnapshot.From(attached with { SessionId = "  " }).SessionId);
    }

    [Fact]
    public void EndHint_nach_Kein_Gespraech_zum_Fortsetzen()
    {
        var ended = Facts(ended: true, since: Now) with { EndHint = "no-conversation" };
        var status = CockpitStatusSnapshot.From(ended);
        Assert.Equal((CockpitStates.Ended, "no-conversation"), (status.State, status.EndHint));
        Assert.Equal(4712, status.ClaudePid);   // die Nummer bleibt nach dem Ende stehen
        Assert.Equal(SessionId, status.SessionId);

        Assert.Null(CockpitStatusSnapshot.From(Facts(ended: true)).EndHint);
        Assert.Null(CockpitStatusSnapshot.From(ended with { ClaudeEnded = false }).EndHint);   // nur am Ende
        Assert.Null(CockpitStatusSnapshot.From(ended with { EndHint = "" }).EndHint);
    }

    [Fact]
    public void Kontext_und_Kontingent_aus_den_Balken()
    {
        var windows = new[]
        {
            new UsageWindowDto("seven_day", 17.4, Now.AddDays(3), Now.AddMinutes(-1), 10, Now.AddHours(-1)),
            new UsageWindowDto("five_hour", 42.5, Now.AddHours(3), Now.AddMinutes(-2), 40, Now.AddHours(-1)),
        };
        var bars = new UsageBarsDto(windows, new UsageContextDto(50_000, 200_000, 25, Now), Forwarding: true, ForwardingNote: null);

        var status = CockpitStatusSnapshot.From(Facts() with { Usage = bars });

        Assert.Equal(new StatusContext(50_000, 200_000), status.Context);
        Assert.Equal(CentralQuota.FromUsageBars(bars, Now), status.Quota);
        Assert.Equal(["five_hour", "seven_day"], status.Quota!.Windows.Select(w => w.Name));

        // Größe unbekannt; ohne Tokens (vor der ersten Antwort, nach /compact) kein Kontext; ohne Weiterleitung kein Kontingent.
        Assert.Equal(new StatusContext(50_000, null),
                     CockpitStatusSnapshot.From(Facts() with { Usage = bars with { Context = new UsageContextDto(50_000, null, null, Now) } }).Context);
        var noTokens = CockpitStatusSnapshot.From(Facts() with
        {
            Usage = bars with { Context = new UsageContextDto(null, 200_000, null, null), Forwarding = false },
        });
        Assert.Null(noTokens.Context);
        Assert.Null(noTokens.Quota);
    }

    [Fact]
    public void Titel_hoechstens_200_Zeichen()
    {
        var exact = new string('a', CockpitStatusSnapshot.MaxTitleChars);
        Assert.Equal(200, CockpitStatusSnapshot.MaxTitleChars);
        Assert.Equal(exact, CockpitStatusSnapshot.From(Facts() with { Title = exact }).Title);
        Assert.Equal("  zwei  Leerzeichen ", CockpitStatusSnapshot.From(Facts() with { Title = "  zwei  Leerzeichen " }).Title);   // kurz: wörtlich

        var longTitle = CockpitStatusSnapshot.From(Facts() with { Title = new string('b', 250) }).Title!;
        Assert.Equal(200, longTitle.Length);
        Assert.EndsWith("…", longTitle, StringComparison.Ordinal);

        Assert.Null(CockpitStatusSnapshot.From(Facts() with { Title = "   " }).Title);
        Assert.Null(CockpitStatusSnapshot.From(Facts() with { Title = null }).Title);
    }

    [Fact]
    public void Modell_als_Anzeigename_sonst_Kennung()
    {
        Assert.Equal("Opus 5.5", CockpitStatusSnapshot.From(Facts()).Model);
        Assert.Equal("claude-x-9", CockpitStatusSnapshot.From(Facts() with { Session = Opus with { Model = null, ModelId = "claude-x-9" } }).Model);
        Assert.Null(CockpitStatusSnapshot.From(Facts() with { Session = Opus with { Model = null, ModelId = null, Effort = null } }).Model);
        Assert.Equal(4711, CockpitStatusSnapshot.From(Facts() with { ClaudePid = null }).Pid);
        Assert.Null(CockpitStatusSnapshot.From(Facts() with { ClaudePid = null }).ClaudePid);
        Assert.Null(CockpitStatusSnapshot.From(Facts() with { ClaudePid = 0 }).ClaudePid);
    }

    [Fact]
    public void Schnappschuss_laesst_sich_schreiben_und_lesen()
    {
        var bars = new UsageBarsDto([new UsageWindowDto("five_hour", 42, Now.AddHours(3), Now, 40, Now)],
                                    new UsageContextDto(1000, 200_000, 0.5, Now), true, null);
        var status = CockpitStatusSnapshot.From(Facts(MainState.Waiting, since: Now) with
        {
            Usage = bars, Title = new string('ü', 300), Attention = Attention(Waiting(null)),
        });
        var folder = _tmp.Combine("cockpits");

        Assert.Equal(StatusWriteResult.Written, CockpitStatusStore.Write(folder, status));
        var read = Assert.Single(CockpitStatusStore.ReadAll(folder, (_, _) => true, deleteDead: false));
        Assert.Equal(status, read);
    }

    // --- since und seen ---

    [Fact]
    public void Zeiten_des_Wechsels_und_des_letzten_aktiven_Fensters()
    {
        var times = new CockpitStatusTimes();
        Assert.Equal(P(null, null), P(times.Since, times.Seen));

        // Start: ruhig, kein Fenster aktiv → noch keine Runde, nie angesehen.
        times.Observe(MainState.Idle, claudeEnded: false, anyWindowActive: false, At(0));
        Assert.Equal(P(null, null), P(times.Since, times.Seen));
        // Ein Fenster wird aktiv → seen.
        times.Observe(MainState.Idle, false, true, At(1));
        Assert.Equal(P(null, At(1)), P(times.Since, times.Seen));
        // Eine Runde, während ein Fenster aktiv ist: since und seen gleich → ruhig.
        times.Observe(MainState.Working, false, true, At(2));
        Assert.Equal(P(At(2), At(2)), P(times.Since, times.Seen));
        times.Observe(MainState.Idle, false, true, At(3));
        Assert.Equal(P(At(3), At(3)), P(times.Since, times.Seen));
        Assert.Equal(CockpitStates.Idle, CockpitStatusRules.DeriveState(MainState.Idle, false, times.Since, times.Seen));
        // Gleicher Zustand ändert nichts, auch nicht bei weiter aktivem Fenster.
        times.Observe(MainState.Idle, false, true, At(4));
        Assert.Equal(P(At(3), At(3)), P(times.Since, times.Seen));
        // Kein Fenster mehr aktiv → seen = Zeit des Wechsels.
        times.Observe(MainState.Idle, false, false, At(5));
        Assert.Equal(P(At(3), At(5)), P(times.Since, times.Seen));
        // Runde ohne aktives Fenster → fertig.
        times.Observe(MainState.Waiting, false, false, At(6));
        times.Observe(MainState.Working, false, false, At(7));
        times.Observe(MainState.Idle, false, false, At(8));
        Assert.Equal(P(At(8), At(5)), P(times.Since, times.Seen));
        Assert.Equal(CockpitStates.Done, CockpitStatusRules.DeriveState(MainState.Idle, false, times.Since, times.Seen));
        // Angesehen → ruhig.
        times.Observe(MainState.Idle, false, true, At(9));
        Assert.Equal(P(At(8), At(9)), P(times.Since, times.Seen));
        Assert.Equal(CockpitStates.Idle, CockpitStatusRules.DeriveState(MainState.Idle, false, times.Since, times.Seen));
        // Ende von Claude ist ein Wechsel (auch aus „ruhig“); „Neu starten“ wieder.
        times.Observe(MainState.Idle, claudeEnded: true, anyWindowActive: false, At(10));
        Assert.Equal(P(At(10), At(10)), P(times.Since, times.Seen));   // zugleich der Wechsel aktiv → inaktiv
        times.Observe(MainState.Idle, claudeEnded: true, anyWindowActive: false, At(11));
        Assert.Equal(P(At(10), At(10)), P(times.Since, times.Seen));
        times.Observe(MainState.Idle, claudeEnded: false, anyWindowActive: false, At(12));
        Assert.Equal(P(At(12), At(10)), P(times.Since, times.Seen));
    }

    [Fact]
    public void Fertig_erst_ohne_laufende_Agenten()
    {
        var since = Now.AddMinutes(-2);
        // Hauptsitzung ruht, der Tracker hält „fertig“ zurück (AgentTracker.DoneHeld): arbeitet, nicht fertig.
        Assert.Equal(CockpitStates.Working, CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since) with { DoneHeld = true }).State);
        Assert.Equal(CockpitStates.Working,
                     CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since, seen: Now) with { DoneHeld = true }).State);
        Assert.Equal(CockpitStates.Done, CockpitStatusSnapshot.From(Facts(MainState.Idle, since: since)).State);
        // Ein Warten geht vor (waitingFor bleibt), das Ende auch.
        var waiting = Facts(MainState.Waiting, since: since) with
        {
            Attention = Attention(Waiting(null, kind: "question", since: since)),
            DoneHeld = true,
        };
        Assert.Equal((CockpitStates.Waiting, "question"), (CockpitStatusSnapshot.From(waiting).State, CockpitStatusSnapshot.From(waiting).WaitingFor));
        Assert.Equal(CockpitStates.Ended, CockpitStatusSnapshot.From(Facts(MainState.Idle, ended: true) with { DoneHeld = true }).State);
        Assert.False(Facts().DoneHeld);   // Standard: nichts zurückgehalten

        // Zeiten: Das Zurückhalten zählt als „arbeitet“ – erst sein Ende ist der Wechsel, ab dem „fertig“ gilt.
        var times = new CockpitStatusTimes();
        times.Observe(MainState.Working, false, false, At(0));
        times.Observe(MainState.Idle, false, false, At(1), doneHeld: true);   // Stop mit laufenden Agenten: kein Wechsel
        Assert.Equal(P(null, null), P(times.Since, times.Seen));
        times.Observe(MainState.Idle, false, true, At(2), doneHeld: true);
        times.Observe(MainState.Idle, false, false, At(3), doneHeld: true);
        Assert.Equal(P(null, At(3)), P(times.Since, times.Seen));
        times.Observe(MainState.Idle, false, false, At(4));                   // letzter Agent fertig, Rückfall meldet „fertig“
        Assert.Equal(P(At(4), At(3)), P(times.Since, times.Seen));
        Assert.Equal(CockpitStates.Done, CockpitStatusRules.DeriveState(MainState.Idle, false, times.Since, times.Seen));
    }

    private static (DateTimeOffset? Since, DateTimeOffset? Seen) P(DateTimeOffset? since, DateTimeOffset? seen) => (since, seen);
}
