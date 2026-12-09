// SessionCronsTests.cs – Claudes eigene Planungen aus dem Stop-Hook (session_crons) und ihr Angebot „Als Aufgabe behalten“
// Zweck: HookEvent.SessionCrons liest die Einträge in
//        der gemessenen Form (id, prompt, recurring, schedule), übergeht kaputte Einträge und liefert ohne Feld eine leere
//        Liste; AgentTracker.TakeOfferedCrons bietet nur wiederkehrende Planungen mit gültigem Cron-Ausdruck aus dem Stop
//        der Hauptsitzung an, je Kennung einmal je Hauptsitzung, nach einem Wechsel der Hauptsitzung wieder; fremde
//        Sitzungen, Agenten und Hintergrund-Sitzungen bieten nichts an.
// Stand: 2026-11-17
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Hooks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionCronsTests : IDisposable
{
    private readonly FakeClock _fake = new();
    private readonly AgentTracker _tracker;

    public SessionCronsTests() => _tracker = new AgentTracker(clock: () => _fake.Now, teamFiles: new FakeTeamFiles());

    public void Dispose() => _tracker.Dispose();

    /// <summary>Ein Eintrag in der Form der Messung.</summary>
    private static object Cron(string id, string schedule = "0 */4 * * *", bool recurring = true, string prompt = "Prüfe die Mails und fasse sie zusammen.") =>
        new { id, prompt, recurring, schedule };

    private static object StopPayload(string session, params object[] crons) => new
    {
        session_id = session,
        transcript_path = @"C:\t\s.jsonl",
        cwd = @"C:\w",
        hook_event_name = "Stop",
        stop_hook_active = false,
        permission_mode = "default",
        last_assistant_message = "Fertig.",
        background_tasks = Array.Empty<object>(),
        session_crons = crons,
    };

    private void Start(string session = "s1", string source = "startup") =>
        _tracker.Apply(T.Hook("SessionStart", new { session_id = session, source }));

    private void Stop(string session, params object[] crons) => _tracker.Apply(T.Hook("Stop", StopPayload(session, crons)));

    private static string[] Ids(IReadOnlyList<SessionCron> crons) => crons.Select(c => c.Id).ToArray();

    // ---- HookEvent.SessionCrons

    [Fact]
    public void Felder_aus_dem_Stop_Hook()
    {
        var e = T.Hook("Stop", StopPayload("s1", Cron("c1a2b3", "0 */4 * * *", true, "Prüfe die Mails\nund fasse sie zusammen."),
                                                  Cron("d4e5f6", "30 9 20 11 *", false, "Erinnere mich an den Termin.")));
        Assert.Equal(
            [
                new SessionCron("c1a2b3", "0 */4 * * *", true, "Prüfe die Mails\nund fasse sie zusammen."),
                new SessionCron("d4e5f6", "30 9 20 11 *", false, "Erinnere mich an den Termin."),
            ],
            e.SessionCrons);
    }

    [Fact]
    public void Fehlt_ergibt_leere_Liste()
    {
        Assert.Empty(T.Hook("Stop", new { session_id = "s1" }).SessionCrons);
        Assert.Empty(T.Hook("Stop", new { session_id = "s1", session_crons = (object?)null }).SessionCrons);
        Assert.Empty(T.Hook("Stop", new { session_id = "s1", session_crons = "0 */4 * * *" }).SessionCrons);
        Assert.Empty(T.Hook("Stop", new { session_id = "s1", session_crons = new { id = "x" } }).SessionCrons);
        Assert.Empty(T.Hook("Stop", new { session_id = "s1", session_crons = Array.Empty<object>() }).SessionCrons);
    }

    [Fact]
    public void Kaputter_Eintrag_wird_uebergangen()
    {
        var e = T.Hook("Stop", new
        {
            session_id = "s1",
            session_crons = new object[]
            {
                5,
                "c0",
                new { prompt = "Ohne Kennung bitte.", recurring = true, schedule = "0 9 * * *" },
                new { id = 7, prompt = "Kennung als Zahl.", recurring = true, schedule = "0 9 * * *" },
                new { id = " ", prompt = "Kennung nur Leerraum.", recurring = true, schedule = "0 9 * * *" },
                new { id = new string('k', 201), prompt = "Kennung zu lang.", recurring = true, schedule = "0 9 * * *" },
                new { id = "c2", recurring = true, schedule = "0 9 * * *" },
                new { id = "c3", prompt = " \n", recurring = true, schedule = "0 9 * * *" },
                new { id = "c4", prompt = 12, recurring = true, schedule = "0 9 * * *" },
                new { id = "c5", prompt = "Ohne Takt bitte.", recurring = true },
                new { id = "c6", prompt = "Takt als Zahl.", recurring = true, schedule = 9 },
                new { id = "c7", prompt = "Ohne recurring bitte.", schedule = "0 9 * * *" },
                new { id = "c8", prompt = "recurring als Text.", recurring = "true", schedule = "0 9 * * *" },
                new { id = "ok", prompt = "Gültiger Eintrag bitte.", recurring = true, schedule = "0 9 * * *" },
            },
        });
        Assert.Equal([new SessionCron("ok", "0 9 * * *", true, "Gültiger Eintrag bitte.")], e.SessionCrons);
    }

    [Fact]
    public void Hoechstens_hundert_Eintraege()
    {
        var crons = Enumerable.Range(0, 150).Select(i => Cron($"c{i}")).ToArray();
        var e = T.Hook("Stop", StopPayload("s1", crons));
        Assert.Equal(HookEvent.MaxSessionCrons, e.SessionCrons.Count);
        Assert.Equal("c0", e.SessionCrons[0].Id);
        Assert.Equal("c99", e.SessionCrons[^1].Id);
    }

    [Fact]
    public void Prompt_wird_auf_8001_Zeichen_gekuerzt()
    {
        var e = T.Hook("Stop", StopPayload("s1", Cron("a", prompt: new string('x', 20000)), Cron("b", prompt: new string('y', 8001))));
        Assert.Equal(8001, e.SessionCrons[0].Prompt.Length);
        Assert.Equal(8001, e.SessionCrons[1].Prompt.Length);
    }

    // ---- AgentTracker.TakeOfferedCrons

    [Fact]
    public void Hoechstens_200_Kennungen_je_Hauptsitzung_die_aeltesten_fallen_heraus()
    {
        Start();
        for (var i = 0; i < 250; i++)
        {
            Stop("s1", Cron($"c{i}"));
            _tracker.TakeOfferedCrons();
        }
        Stop("s1", Cron("c249"));                                       // neu genug: nicht noch einmal
        Assert.Empty(_tracker.TakeOfferedCrons());
        Stop("s1", Cron("c50"));                                        // noch unter den letzten 200
        Assert.Empty(_tracker.TakeOfferedCrons());
        Stop("s1", Cron("c49"));                                        // herausgefallen: wieder angeboten
        Assert.Equal(["c49"], Ids(_tracker.TakeOfferedCrons()));
    }

    [Fact]
    public void Nur_wiederkehrend_und_einmal_je_Id()
    {
        Start();
        Assert.Empty(_tracker.TakeOfferedCrons());
        Stop("s1", Cron("a"), Cron("b", "30 9 20 11 *", recurring: false), Cron("c", "kein cron"), Cron("d", "* * 31 2 *"));
        Assert.Equal(["a", "d"], Ids(_tracker.TakeOfferedCrons()));   // gültige Form; ob er je zutrifft, prüft das Formular
        Assert.Empty(_tracker.TakeOfferedCrons());                     // abgeholt
        Stop("s1", Cron("a"), Cron("e", "0 9 * * 1-5"));
        var offered = _tracker.TakeOfferedCrons();
        Assert.Equal(["e"], Ids(offered));                              // a nicht noch einmal
        Assert.Equal(new SessionCron("e", "0 9 * * 1-5", true, "Prüfe die Mails und fasse sie zusammen."), offered[0]);
        // Wird eine einmalige Planung mit derselben Kennung später wiederkehrend gemeldet, bietet das Cockpit sie dann an.
        Stop("s1", Cron("b", "30 9 * * *", recurring: true));
        Assert.Equal(["b"], Ids(_tracker.TakeOfferedCrons()));
        // Zwei Stop, ohne abzuholen: jede Kennung einmal, in der Reihenfolge der Meldungen.
        Stop("s1", Cron("f"), Cron("g"));
        Stop("s1", Cron("g"), Cron("f"), Cron("h"));
        Assert.Equal(["f", "g", "h"], Ids(_tracker.TakeOfferedCrons()));
    }

    [Fact]
    public void Fremde_Sitzung_bietet_nichts_an()
    {
        Start();
        Stop("s2", Cron("fremd"));                                      // andere Sitzung aus dem eigenen Prozess
        _tracker.Apply(T.Hook("Stop", new                               // Stop mit agent_id (Agent, nicht die Hauptsitzung)
        {
            session_id = "s1", agent_id = "a1", session_crons = new[] { Cron("agent") },
        }));
        _tracker.Apply(T.Hook("SubagentStop", new                       // SubagentStop trägt das Feld auch, zählt aber nie
        {
            session_id = "s1", agent_id = "a1", agent_type = "general-purpose", session_crons = new[] { Cron("sub") },
        }));
        _tracker.Apply(T.Bg("Stop", StopPayload("s9", Cron("hintergrund"))));       // Hintergrund-Sitzung (eigener Absender)
        _tracker.Apply(T.Bg("Stop", StopPayload("s1", Cron("hintergrund-s1"))));    // auch mit der Kennung der Hauptsitzung
        Assert.Empty(_tracker.TakeOfferedCrons());
        Assert.Equal("s1", _tracker.SessionId);                         // die Hauptsitzung blieb
        Stop("s1", Cron("eigen"));
        Assert.Equal(["eigen"], Ids(_tracker.TakeOfferedCrons()));
    }

    [Fact]
    public void Neue_Hauptsitzung_bietet_wieder_an()
    {
        Start();
        Stop("s1", Cron("a"));
        Assert.Equal(["a"], Ids(_tracker.TakeOfferedCrons()));
        Stop("s1", Cron("b"));                                          // nicht abgeholt, dann /clear
        Start("s2", "clear");
        Assert.Empty(_tracker.TakeOfferedCrons());                      // Angebote der alten Sitzung gelten nicht mehr
        Stop("s1", Cron("c"));                                          // Stop der früheren Sitzung wirkt nicht
        Assert.Empty(_tracker.TakeOfferedCrons());
        Stop("s2", Cron("a"), Cron("b"));
        Assert.Equal(["a", "b"], Ids(_tracker.TakeOfferedCrons()));     // neue Hauptsitzung: wieder angeboten
        Start("s2", "resume");                                          // dieselbe Sitzung: kein Wechsel
        Stop("s2", Cron("a"));
        Assert.Empty(_tracker.TakeOfferedCrons());
        Start("s3", "startup");                                         // neuer Prozess
        Stop("s3", Cron("a"));
        Assert.Equal(["a"], Ids(_tracker.TakeOfferedCrons()));
    }
}
