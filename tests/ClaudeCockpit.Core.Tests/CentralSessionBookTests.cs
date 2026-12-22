// CentralSessionBookTests.cs – Stand der Zentrale aus Statusdateien, claude agents --json und früheren Sitzungen
// Stand: 2026-12-22
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralSessionBookTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private const string S1 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d51";
    private const string S2 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d52";
    private const string S3 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d53";
    private const string Outside = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d59";

    private static CockpitStatus Cockpit(int pid, string? sessionId, string state = CockpitStates.Working, string cwd = @"C:\proj",
        string? projectDir = "C--proj", StatusQuota? quota = null, DateTimeOffset? updated = null, string? title = "Im Cockpit",
        DateTimeOffset? since = null) => new(
        Kind: CockpitStatusKinds.Session, Pid: pid, Started: T0.AddHours(-1).ToUnixTimeMilliseconds(), Hwnd: 1000 + pid, Cwd: cwd,
        ProjectDir: projectDir, SessionId: sessionId, Title: title, State: state, WaitingFor: null, Since: since ?? T0.AddMinutes(-5),
        Seen: null, Model: null, Effort: null, Context: null, Agents: null, Background: 0, Quota: quota, EndHint: null,
        Updated: updated ?? T0, ClaudePid: pid + 1);

    private static ClaudeAgentEntry Terminal(string sessionId) =>
        new(null, sessionId, "interactive", null, 9001, Cwd: @"D:\anders", Status: "busy", StartedAt: T0.AddMinutes(-30));

    private static PastSession Past(string id, string? cwd = @"C:\proj", double lastMinutes = -60, string? projectDir = "C--proj") =>
        new(id, cwd, projectDir, "Früher", null, T0.AddMinutes(lastMinutes));

    private static StatusQuota Quota(double minutes) => new([new StatusQuotaWindow("five_hour", 42, null)], T0.AddMinutes(minutes));

    [Theory]
    [InlineData(true, 1, "[]")]
    [InlineData(false, -1, "")]
    [InlineData(true, 0, "kein JSON")]
    public void Gescheitertes_claude_agents_laesst_Cockpit_und_fruehere_Zeilen_stehen(bool exited, int exitCode, string stdout)
    {
        var book = new CentralSessionBook();
        book.SetCockpits([Cockpit(4711, S1)]);
        book.SetArchivePast([Past(S2)]);
        Assert.True(book.SetAgents(CentralAgentsResult.FromRun(true, 0, $$"""[{"pid":9001,"kind":"interactive","sessionId":"{{Outside}}","status":"busy"}]""")));
        Assert.Equal([S1, Outside, S2], book.Rows.Select(r => r.SessionId));
        Assert.Equal(CentralAgentsStates.Ok, book.AgentsState);

        Assert.True(book.SetAgents(CentralAgentsResult.FromRun(exited, exitCode, stdout)));

        Assert.Equal(CentralAgentsStates.Failed, book.AgentsState);
        Assert.Null(book.Agents);
        Assert.Equal([S1, S2], book.Rows.Select(r => r.SessionId));   // die Sitzung außerhalb fehlt
        Assert.Equal([CentralSource.Cockpit, CentralSource.Past], book.Rows.Select(r => r.Source));
        Assert.Equal(book.Rows, book.Views.Select(v => v.Row));
    }

    [Fact]
    public void Ohne_Abfrage_off_und_pending_am_Anfang()
    {
        var book = new CentralSessionBook();
        Assert.Equal(CentralAgentsStates.Pending, book.AgentsState);
        Assert.Empty(book.Rows);

        book.SetCockpits([Cockpit(4711, S1)]);
        Assert.True(book.SetAgents(CentralAgentsResult.Off));
        Assert.Equal(CentralAgentsStates.Off, book.AgentsState);
        Assert.Equal([S1], book.Rows.Select(r => r.SessionId));
        Assert.False(book.SetAgents(CentralAgentsResult.Off));   // keine Änderung
    }

    [Fact]
    public void Verlassene_Sitzung_bleibt_frueher_ohne_Doppelzeile()
    {
        var book = new CentralSessionBook();
        book.SetCockpits([Cockpit(4711, S1, updated: T0.AddMinutes(-2))]);
        Assert.Equal([(S1, CentralSource.Cockpit)], book.Rows.Select(r => (r.SessionId, r.Source)));

        // /clear: das Cockpit trägt die neue Kennung; die alte bleibt als „früher“ mit Ordner, Projekt und Titel.
        Assert.True(book.SetCockpits([Cockpit(4711, S2)]));
        Assert.Equal([(S2, CentralSource.Cockpit), (S1, CentralSource.Past)], book.Rows.Select(r => (r.SessionId, r.Source)));
        var old = book.Rows[1];
        Assert.Equal(@"C:\proj", old.Cwd);
        Assert.Equal("C--proj", old.ProjectDir);
        Assert.Equal("Im Cockpit", old.Title);
        Assert.Equal(CockpitStates.Ended, old.State);
        Assert.Equal(T0.AddMinutes(-2), old.LastActivity);

        // Das Cockpit schließt: beide bleiben fortsetzbar, keine Zeile doppelt.
        book.SetCockpits([]);
        Assert.Equal([S2, S1], book.Rows.Select(r => r.SessionId));
        Assert.All(book.Rows, r => Assert.Equal(CentralSource.Past, r.Source));
        Assert.Equal(OpenKind.NotOpen, book.Views[0].Open);

        book.SetArchivePast([Past(S1)]);
        Assert.Single(book.Rows, r => r.SessionId == S1);
        Assert.False(book.SetCockpits([]));   // gleich geblieben
    }

    [Fact]
    public void Seit_Zeit_eines_lebenden_Cockpits_ist_since_nicht_updated()
    {
        // Wartet seit T0 − 5 min; die Statusdatei wird wegen seen, context, Agentenzahl oder quota neu geschrieben (updated).
        var book = new CentralSessionBook();
        book.SetCockpits([Cockpit(4711, S1, CockpitStates.Waiting, updated: T0)]);
        Assert.Equal(T0.AddMinutes(-5), Assert.Single(book.Rows).LastActivity);
        Assert.False(book.SetCockpits([Cockpit(4711, S1, CockpitStates.Waiting, updated: T0.AddMinutes(3))]));   // nur updated: gleich
        Assert.Equal(T0.AddMinutes(-5), Assert.Single(book.Rows).LastActivity);

        // Tagesgruppe und Folge: since am Vortag, updated heute – die Zeile bleibt beim Vortag; eine frühere Sitzung mit
        // jüngerer Aktivität (T0 − 2 min) steht in der Zeit davor, „Letzte fortsetzen“ nimmt trotzdem die offene.
        var yesterday = T0.AddHours(-11);   // 23:00 am 19.11. (UTC)
        book.SetArchivePast([Past(S2, lastMinutes: -2)]);
        book.SetCockpits([Cockpit(4711, S1, CockpitStates.Idle, updated: T0, since: yesterday)]);
        Assert.Equal(yesterday, book.Find(S1)?.LastActivity);
        Assert.True(book.Find(S2)?.LastActivity > book.Find(S1)?.LastActivity);
        Assert.Equal(S1, book.LatestSessionIn(@"C:\proj"));

        // Eine verwaiste Hintergrund-Sitzung im selben Ordner ist nie die letzte (nicht fortsetzbar), auch als jüngste nicht.
        var only = new CentralSessionBook();
        only.SetAgents(new CentralAgentsResult([new ClaudeAgentEntry("a1b2c3d4", S3, "background", "blocked", null, Cwd: @"C:\proj",
            StartedAt: T0, Gone: true)], CentralAgentsStates.Ok));
        Assert.Equal(OpenKind.Gone, Assert.Single(only.Views).Open);
        Assert.Null(only.LatestSessionIn(@"C:\proj"));
        only.SetArchivePast([Past(S2, lastMinutes: -2)]);
        Assert.Equal(S2, only.LatestSessionIn(@"C:\proj"));

        // /clear: die alte Sitzung ist früher geworden und behält das letzte updated, die neue zeigt ihr since.
        book.SetCockpits([Cockpit(4711, S1, CockpitStates.Idle, updated: T0.AddMinutes(4), since: yesterday)]);
        book.SetCockpits([Cockpit(4711, S3, CockpitStates.Working, updated: T0.AddMinutes(6), since: T0.AddMinutes(5))]);
        Assert.Equal((CentralSource.Past, T0.AddMinutes(4)), (book.Find(S1)!.Source, book.Find(S1)!.LastActivity));
        Assert.Equal((CentralSource.Cockpit, T0.AddMinutes(5)), (book.Find(S3)!.Source, book.Find(S3)!.LastActivity));
        Assert.Equal(S3, book.LatestSessionIn(@"C:\proj"));

        // Beendet (ended): früher mit der Zeit des Endes (since), auch wenn das Cockpit seine Statusdatei danach noch schreibt
        // (Fenster mit der Ende-Anzeige aktiviert: neues seen und updated) – sonst gälte das als neue Arbeit und holte ein
        // ausgeblendetes Projekt zurück. Die Statusdatei verschwindet: ebenso.
        book.SetCockpits([Cockpit(4711, S3, CockpitStates.Ended, updated: T0.AddMinutes(8), since: T0.AddMinutes(7))]);
        Assert.Equal((CentralSource.Past, T0.AddMinutes(7)), (book.Find(S3)!.Source, book.Find(S3)!.LastActivity));
        book.SetCockpits([Cockpit(4711, S3, CockpitStates.Ended, updated: T0.AddMinutes(30), since: T0.AddMinutes(7)) with { Seen = T0.AddMinutes(30) }]);
        Assert.Equal(T0.AddMinutes(7), book.Find(S3)?.LastActivity);
        book.SetCockpits([]);
        Assert.Equal(T0.AddMinutes(7), book.Find(S3)?.LastActivity);
        Assert.Equal(T0.AddMinutes(4), book.Find(S1)?.LastActivity);
    }

    [Fact]
    public void Letzte_fortsetzen_offen_vor_juenger_beendet()
    {
        const string S4 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d54";
        var book = new CentralSessionBook();

        // Ohne offene Sitzung: die jüngste frühere.
        book.SetArchivePast([Past(S2, lastMinutes: -1), Past(S3, lastMinutes: -90)]);
        Assert.Equal(S2, book.LatestSessionIn(@"C:\proj"));

        book.SetCockpits([Cockpit(4711, S1, since: T0.AddMinutes(-30), updated: T0)]);
        Assert.Equal(S1, book.LatestSessionIn(@"C:\proj"));

        // Woanders offen (Terminal, T0 − 2 min) kommt nach dem Cockpit, auch wenn jünger.
        ClaudeAgentEntry terminal = new(null, S3, "interactive", null, 9001, Cwd: @"C:\proj", Status: "busy", StartedAt: T0.AddMinutes(-2));
        book.SetAgents(new CentralAgentsResult([terminal], CentralAgentsStates.Ok));
        Assert.Equal(OpenKind.Elsewhere, book.Views.Single(v => v.Row.SessionId == S3).Open);
        Assert.Equal(S1, book.LatestSessionIn(@"C:\proj"));

        // Mehrere lebende Cockpits: das mit der jüngsten Aktivität.
        book.SetCockpits([Cockpit(4711, S1, since: T0.AddMinutes(-30), updated: T0),
                          Cockpit(4800, S4, since: T0.AddMinutes(-10), updated: T0.AddMinutes(1))]);
        Assert.Equal(S4, book.LatestSessionIn(@"C:\proj"));

        book.SetCockpits([]);
        Assert.True(book.Find(S4)?.LastActivity > book.Find(S3)?.LastActivity);
        Assert.Equal(S3, book.LatestSessionIn(@"C:\proj"));

        // Mehrere woanders offene (Terminal, laufender Hintergrund T0 − 1 min): die jüngste.
        ClaudeAgentEntry background = new("a1b2c3d4", Outside, "background", "working", null, Cwd: @"C:\proj", StartedAt: T0.AddMinutes(-1));
        book.SetAgents(new CentralAgentsResult([terminal, background], CentralAgentsStates.Ok));
        Assert.Equal(OpenKind.BackgroundRunning, book.Views.Single(v => v.Row.SessionId == Outside).Open);
        Assert.Equal(Outside, book.LatestSessionIn(@"C:\proj"));

        // Keine offene mehr (Abfrage aus): wieder die jüngste frühere.
        book.SetAgents(CentralAgentsResult.Off);
        Assert.Equal(S4, book.LatestSessionIn(@"C:\proj"));
    }

    [Fact]
    public void Letzte_fortsetzen_ueberspringt_Laeufe_automatischer_Aufgaben()
    {
        const string Run = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5a";
        const string RunNow = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5b";
        var runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Run, RunNow };
        var book = new CentralSessionBook();

        // der Lauf ist jünger als die letzte echte Sitzung. Ohne Ausschluss gewinnt er (wie bisher).
        book.SetArchivePast([Past(Run, lastMinutes: -1), Past(S2, lastMinutes: -60)]);
        Assert.Equal(Run, book.LatestSessionIn(@"C:\proj"));
        Assert.Equal(S2, book.LatestSessionIn(@"C:\proj", runs.Contains));

        // Ein Lauf, der gerade läuft und woanders offen erscheint, zählt ebenso nicht.
        ClaudeAgentEntry running = new(null, RunNow, "interactive", null, 9001, Cwd: @"C:\proj", Status: "busy", StartedAt: T0.AddMinutes(-2));
        book.SetAgents(new CentralAgentsResult([running], CentralAgentsStates.Ok));
        Assert.Equal(OpenKind.Elsewhere, book.Views.Single(v => v.Row.SessionId == RunNow).Open);
        Assert.Equal(S2, book.LatestSessionIn(@"C:\proj", runs.Contains));

        // Eine offene echte Sitzung bleibt vorn.
        book.SetCockpits([Cockpit(4711, S1, since: T0.AddMinutes(-30), updated: T0)]);
        Assert.Equal(S1, book.LatestSessionIn(@"C:\proj", runs.Contains));

        // Nur Läufe im Ordner: null – der Host fällt auf --continue zurück. Dass Claude -p-Sitzungen dort auslässt, sagt die Doku
        // (https://code.claude.com/docs/en/sessions); für die installierte Version **Annahme**.
        var onlyRuns = new CentralSessionBook();
        onlyRuns.SetArchivePast([Past(Run, lastMinutes: -1)]);
        Assert.Null(onlyRuns.LatestSessionIn(@"C:\proj", runs.Contains));
    }

    [Fact]
    public void Letzte_fortsetzen_nimmt_einen_im_Cockpit_fortgesetzten_Lauf_wie_eine_offene_Sitzung()
    {
        // „Im Gespräch fortsetzen“: ein lebendes Cockpit trägt die Kennung des Laufs. „Letzte fortsetzen“ holt es nach vorn
        // statt ein zweites Cockpit mit einer älteren Sitzung im selben Ordner zu starten.
        const string Run = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5a";
        var runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Run };
        var book = new CentralSessionBook();
        book.SetArchivePast([Past(S2, lastMinutes: -60)]);
        book.SetCockpits([Cockpit(4711, Run, since: T0.AddMinutes(-90), updated: T0)]);
        Assert.Equal(OpenKind.InCockpit, book.Views.Single(v => v.Row.SessionId == Run).Open);
        Assert.Equal(Run, book.LatestSessionIn(@"C:\proj", runs.Contains));

        // Eine echte Sitzung, die ebenfalls im Cockpit offen und jünger ist, geht vor.
        book.SetCockpits([Cockpit(4711, Run, since: T0.AddMinutes(-90), updated: T0), Cockpit(4800, S1, since: T0.AddMinutes(-10), updated: T0)]);
        Assert.Equal(S1, book.LatestSessionIn(@"C:\proj", runs.Contains));

        // Das Cockpit des Laufs schließt (die Zeile ist früher geworden): der Lauf zählt wieder nicht.
        book.SetCockpits([Cockpit(4800, S1, since: T0.AddMinutes(-10), updated: T0)]);
        book.SetCockpits([]);
        Assert.Equal(OpenKind.NotOpen, book.Views.Single(v => v.Row.SessionId == Run).Open);
        var onlyOld = new CentralSessionBook();
        onlyOld.SetArchivePast([Past(S2, lastMinutes: -60)]);
        onlyOld.SetCockpits([Cockpit(4711, Run, since: T0.AddMinutes(-90), updated: T0)]);
        onlyOld.SetCockpits([]);
        Assert.Equal(S2, onlyOld.LatestSessionIn(@"C:\proj", runs.Contains));
    }

    [Fact]
    public void Gemerkte_Sitzungen_hoechstens_1000_die_aeltesten_fallen_weg()
    {
        var book = new CentralSessionBook();
        for (var i = 0; i < CentralSessionBook.MaxRemembered + 5; i++)
            book.SetCockpits([Cockpit(4711, $"0b1c2d3e-4f5a-6b7c-8d9e-{i:D12}", updated: T0.AddSeconds(i))]);
        book.SetCockpits([]);

        Assert.Equal(CentralSessionBook.MaxRemembered, book.Rows.Count);
        Assert.DoesNotContain(book.Rows, r => r.SessionId.EndsWith("000000000004", StringComparison.Ordinal));
        Assert.Contains(book.Rows, r => r.SessionId.EndsWith("000000000005", StringComparison.Ordinal));
    }

    [Fact]
    public void Fruehere_Sitzungen_aus_Archiv_und_Verzeichnis()
    {
        var archive = CentralPastSessions.FromArchive(
        [
            new SessionRow(S1, @"C:\Projekte\Demo", T0.AddHours(-3), T0.AddHours(-2), "Titel A", 2, ProjectDir: "C--Projekte-Demo"),
            new SessionRow(S2, "C--Projekte-Ohne", null, T0.AddHours(-1), null, 0, ProjectDir: "C--Projekte-Ohne"),   // ohne cwd
            new SessionRow(S3, "", null, null, null, 0),
        ]);
        Assert.Equal(
            [
                new PastSession(S1, @"C:\Projekte\Demo", "C--Projekte-Demo", "Titel A", T0.AddHours(-3), T0.AddHours(-2)),
                new PastSession(S2, null, "C--Projekte-Ohne", null, null, T0.AddHours(-1)),
                new PastSession(S3, null, null, null, null, null),
            ],
            archive);

        var catalog = CentralPastSessions.FromCatalog(
        [
            new ArtifactCatalogSession("C--x", new ArtifactSessionFacts(S1, @"C:\x", null, "KI-Titel", "Erste Eingabe", T0.AddDays(-1), T0)),
            new ArtifactCatalogSession(null, new ArtifactSessionFacts(S2, null, "Eigener", "KI", null, null, null)),
        ]);
        Assert.Equal(
            [
                new PastSession(S1, @"C:\x", "C--x", "KI-Titel", T0.AddDays(-1), T0),
                new PastSession(S2, null, null, "Eigener", null, null),
            ],
            catalog);

        var book = new CentralSessionBook();
        book.SetCatalogPast(catalog);
        book.SetArchivePast(archive);
        // Je Feld der erste Wert: das Verzeichnis vor dem Archiv.
        Assert.Equal("KI-Titel", book.Rows.Single(r => r.SessionId == S1).Title);
        Assert.Equal(@"C:\x", book.Rows.Single(r => r.SessionId == S1).Cwd);
    }

    [Fact]
    public void Kontingent_live_sonst_gemerkt()
    {
        var book = new CentralSessionBook();
        Assert.Null(book.Quota);
        book.SetSavedQuota(Quota(-60));
        Assert.Equal(new CentralQuotaView(Quota(-60), false), book.Quota);

        Assert.True(book.SetCockpits([Cockpit(1, S1, quota: Quota(-10)), Cockpit(2, S2, quota: Quota(-1))]));
        Assert.Equal(new CentralQuotaView(Quota(-1), true), book.Quota);
        Assert.Equal(Quota(-1), book.LiveQuota);

        book.SetCockpits([Cockpit(1, S1)]);
        Assert.Null(book.LiveQuota);
        Assert.Equal(new CentralQuotaView(Quota(-1), false), book.Quota);   // der letzte live gesehene Stand
    }

    [Fact]
    public void Kontingent_springt_beim_Wechsel_der_Sitzung_nicht_zurueck()
    {
        var reset = T0.AddDays(3);
        StatusQuota Week(double minutes, int percent, DateTimeOffset? resets) =>
            new([new StatusQuotaWindow("seven_day", percent, resets)], T0.AddMinutes(minutes));

        var book = new CentralSessionBook();
        book.SetCockpits([Cockpit(1, S1, quota: Week(-10, 96, reset))]);
        Assert.Equal(96, book.Quota!.Quota.Windows.Single().Percent);

        // Das ältere Cockpit meldet 86 % mit frischerem Zeitstempel: bei beiden offen bleibt es bei 96 %.
        book.SetCockpits([Cockpit(1, S1, quota: Week(-10, 96, reset)), Cockpit(2, S2, quota: Week(-1, 86, reset))]);
        Assert.Equal(96, book.Quota!.Quota.Windows.Single().Percent);

        // Grenze: Nur das ältere Cockpit bleibt, bis es antwortet, gilt sein Wert; nichts wird hochgehalten.
        book.SetCockpits([Cockpit(2, S2, quota: Week(0, 86, reset))]);
        Assert.True(book.Quota!.Live);
        Assert.Equal(86, book.Quota.Quota.Windows.Single().Percent);
        Assert.Equal(86, book.LiveQuota!.Windows.Single().Percent);

        // Neuer Zeitraum: der live-Wert gilt.
        book.SetCockpits([Cockpit(2, S2, quota: Week(1, 3, reset.AddDays(7)))]);
        Assert.Equal(3, book.Quota!.Quota.Windows.Single().Percent);
    }

    [Fact]
    public void Kontingent_gemerkt_96_dann_live_nur_86_im_selben_Zeitraum_zeigt_86()   // kein Hochhalten
    {
        var reset = T0.AddDays(3);
        var book = new CentralSessionBook();
        book.SetSavedQuota(new StatusQuota([new StatusQuotaWindow("seven_day", 96, reset)], T0.AddMinutes(-30)));
        book.SetCockpits([Cockpit(1, S1, quota: new StatusQuota([new StatusQuotaWindow("seven_day", 86, reset)], T0.AddMinutes(-1)))]);
        Assert.Equal(new CentralQuotaView(new StatusQuota([new StatusQuotaWindow("seven_day", 86, reset)], T0.AddMinutes(-1)), true),
                     book.Quota);
    }

    [Fact]
    public void Kontingent_Fenster_nur_im_gemerkten_Stand_erscheint_nicht_live()
    {
        var reset = T0.AddHours(2);
        var book = new CentralSessionBook();
        book.SetSavedQuota(new StatusQuota(
            [new StatusQuotaWindow("five_hour", 70, reset), new StatusQuotaWindow("seven_day", 96, reset.AddDays(3))], T0.AddMinutes(-30)));
        Assert.Equal(2, book.Quota!.Quota.Windows.Count);
        Assert.False(book.Quota.Live);

        book.SetCockpits([Cockpit(1, S1, quota: new StatusQuota([new StatusQuotaWindow("five_hour", 20, reset)], T0.AddMinutes(-1)))]);
        var live = book.LiveQuota!.Windows.Single();   // seven_day fehlt live
        Assert.Equal("five_hour", live.Name);
        Assert.Equal(20, live.Percent);                // der live-Wert, nicht der gemerkte höhere
    }

    [Fact]
    public void Juengste_Sitzung_eines_Ordners_und_Projektordner_der_Auswahl()
    {
        var book = new CentralSessionBook();
        book.SetArchivePast([Past(S1, lastMinutes: -60), Past(S2, cwd: @"c:\PROJ\", lastMinutes: -1, projectDir: "c--proj"),
                             Past(S3, cwd: @"D:\anders", lastMinutes: -0.5, projectDir: null)]);
        book.SetCockpits([Cockpit(4711, null, cwd: @"C:\proj"), Cockpit(4800, null, cwd: @"E:\nur-pid")]);   // ohne Kennung: pid:‹n›, nie fortsetzbar

        Assert.Equal(S2, book.LatestSessionIn(@"C:\proj"));
        Assert.Equal(S3, book.LatestSessionIn(@"D:\anders\"));
        Assert.Null(book.LatestSessionIn(@"E:\leer"));
        Assert.Null(book.LatestSessionIn(@"E:\nur-pid"));   // nur die Zeile pid:4800: nichts fortzusetzen
        Assert.Null(book.LatestSessionIn(""));

        Assert.Equal("c--proj", book.ProjectDirOf(CentralScopes.Project, @"C:\Proj"));   // die jüngste Zeile mit Projektordner
        Assert.Null(book.ProjectDirOf(CentralScopes.Project, @"D:\anders"));            // ohne Daten keins
        Assert.Equal("C--proj", book.ProjectDirOf(CentralScopes.Session, S1));
        Assert.Equal("C--proj", book.ProjectDirOf(CentralScopes.Session, "pid:4711"));
        Assert.Null(book.ProjectDirOf(CentralScopes.All, null));
        Assert.Null(book.ProjectDirOf(CentralScopes.Session, Outside));

        Assert.Equal(@"c:\PROJ\", book.Find(S2)?.Cwd);
        Assert.Null(book.Find(Outside));
        Assert.Equal(@"C:\proj", CentralSessionBook.NormalizeFolder(@"C:\proj\"));
        Assert.Null(CentralSessionBook.NormalizeFolder("relativ"));
        // Kurznamen mit „~“ nicht über das Dateisystem auflösen (wie UrlPolicy).
        Assert.Equal(@"C:\PROGRA~1\x", CentralSessionBook.NormalizeFolder(@"C:\PROGRA~1\x\"));
        Assert.Null(CentralSessionBook.NormalizeFolder(@"\server\freigabe"));
        Assert.Null(CentralSessionBook.NormalizeFolder(null));
    }

    [Fact]
    public void Terminal_Zeile_mit_Feld_open()
    {
        var book = new CentralSessionBook();
        book.SetCockpits([Cockpit(4711, S1)]);
        book.SetAgents(new CentralAgentsResult([Terminal(Outside)], CentralAgentsStates.Ok));

        Assert.Equal([OpenKind.InCockpit, OpenKind.Elsewhere], book.Views.Select(v => v.Open));
        Assert.Equal(CentralSource.Terminal, book.Rows[1].Source);
    }
}
