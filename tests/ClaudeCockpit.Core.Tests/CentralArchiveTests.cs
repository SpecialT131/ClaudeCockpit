// CentralArchiveTests.cs – Lesemodus des Archivfensters der Zentrale: archive-goto, Werkzeug-Regel, ruhender Stand, Hinweistext,
//                          Grund „zu wenig Platz“ aus den Statusdateien (RoomOf), Nachsehen am Standardort (DefaultProbe)
// Stand: 2026-12-04
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralArchiveTests
{
    private static readonly string[] Tools =
    [
        "archive-pack-preview", "archive-pack", "archive-pack-cancel", "archive-packed-list", "archive-open-packed",
        "archive-close-packed", "archive-locations", "archive-choose-folder", "archive-remove-project", "archive-move",
        "archive-rebuild", "archive-folder-answer",
    ];

    [Fact]
    public void ArchiveGoto_Form_und_null_Query()
    {
        using var doc = JsonDocument.Parse(HostMessages.ArchiveGoto("s1/main", "Suchwort"));
        Assert.Equal("archive-goto", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal("s1/main", doc.RootElement.GetProperty("key").GetString());
        Assert.Equal("Suchwort", doc.RootElement.GetProperty("query").GetString());

        using var none = JsonDocument.Parse(HostMessages.ArchiveGoto("s1/a1#20261101-090000", null));
        Assert.Equal("s1/a1#20261101-090000", none.RootElement.GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, none.RootElement.GetProperty("query").ValueKind);
    }

    [Fact]
    public void IsToolMessage_genau_die_Werkzeuge()
    {
        var accepted = 0;
        var tools = 0;
        foreach (var type in typeof(WebMessage).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(WebMessage)) && !t.IsAbstract))
        {
            var message = (WebMessage)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            if (message is CommandMessage) message = new CommandMessage("close");
            if (!ArchiveWindowMessages.Accepts(message, out _))
            {
                Assert.False(ArchiveWindowMessages.IsToolMessage(message), type.Name);
                continue;
            }
            accepted++;
            var name = WebMessageParser.TypeName(message);
            var expected = Tools.Contains(name);
            Assert.Equal(expected, ArchiveWindowMessages.IsToolMessage(message));
            if (expected) tools++;
        }
        Assert.Equal(24, accepted);   // Accepts nimmt 24 Typen an
        Assert.Equal(12, accepted - tools);
        Assert.Equal(12, tools);
        Assert.Throws<ArgumentNullException>(() => ArchiveWindowMessages.IsToolMessage(null!));
    }

    [Fact]
    public void ReadOnlyStatus_ruhend_ohne_Ordnerwahl_mit_den_Zahlen_der_Orte()
    {
        // Der Fuß zeigte „0 Sitzungen · 0 B“, obwohl die Liste Sitzungen zeigte – jetzt die Summen der lesbaren Orte.
        ArchiveSiteFacts[] places =
        [
            new(@"F:\Archiv", ArchiveAccess.Read, 1000, 3000, 2, 500, 1.0, 10, 1),
            new(@"E:\Projekt", ArchiveAccess.Read, 7, 40, 0, 0, 0.5, 20, 0),
        ];
        var status = CentralArchive.ReadOnlyStatus(places);
        Assert.Equal(ArchiveStatus.IdlePhase, status.Phase);
        Assert.Null(status.Room);                            // kein Urteil „zu wenig Platz“
        Assert.Null(status.SetUpFolder);
        Assert.Null(status.LastSync);
        Assert.Equal(1007, status.Sessions);
        Assert.Equal(3040, status.Bytes);
        Assert.Equal(2, status.PackedCount);
        Assert.Equal(500, status.PackedBytes);
        Assert.Equal(0.5, status.Completeness);
        Assert.Equal(ArchiveSpaceState.Ok, status.Space);   // die Zentrale schreibt nicht: kein Urteil über Platz
        Assert.Null(status.FreeBytes);
        Assert.Empty(status.Unreachable);
        Assert.Empty(status.Busy);                           // Read heißt hier „nur lesen“, nicht „ein anderes Cockpit schreibt“
        Assert.Equal(0, status.SkippedFiles);
        Assert.Equal(0, status.Leftovers);
        Assert.Equal(ArchiveStatus.OffPhase, CentralArchive.ReadOnlyStatus([]).Phase);
        Assert.Null(CentralArchive.ReadOnlyStatus([]).Room);
        Assert.Null(CentralArchive.ReadOnlyStatus([]).SetUpFolder);
        Assert.Throws<ArgumentNullException>(() => CentralArchive.ReadOnlyStatus(null!));
    }

    // ---- Grund „zu wenig Platz“ aus den Statusdateien ----

    private static readonly DateTimeOffset T0 = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private static CockpitStatus Status(string kind, int pid, StatusArchiveRoom? room) => new(
        kind, pid, 1795131900000 + pid, 0, null, null, null, null, CockpitStates.Idle, null, null, null, null, null, null, null, 0,
        null, null, T0, ArchiveRoom: room);

    [Fact]
    public void RoomOf_keiner()
    {
        Assert.Null(CentralArchive.RoomOf([]));
        Assert.Null(CentralArchive.RoomOf([Status(CockpitStatusKinds.Session, 10, null), Status(CockpitStatusKinds.Session, 11, null)]));
        Assert.Throws<ArgumentNullException>(() => CentralArchive.RoomOf(null!));
    }

    [Fact]
    public void RoomOf_Zentrale_zaehlt_nicht()
    {
        // Nur Cockpits mit Sitzung (der schreibende Archivdienst) melden den Raum; die Zentrale zählt nie, eine fremde
        // Art ebenso wenig.
        var room = new StatusArchiveRoom("C:", 1L << 30, 17L << 30);
        Assert.Null(CentralArchive.RoomOf([Status(CockpitStatusKinds.Central, 5, room)]));
        Assert.Null(CentralArchive.RoomOf([Status("neu", 6, room)]));
        var session = new StatusArchiveRoom("D:", 4L << 30, 17L << 30);
        Assert.Equal(session, CentralArchive.RoomOf([Status(CockpitStatusKinds.Central, 5, room), Status(CockpitStatusKinds.Session, 7, session)]));
    }

    [Fact]
    public void RoomOf_kleinster_freier_Platz()
    {
        var c = new StatusArchiveRoom("C:", 8L << 30, 17L << 30);
        var d = new StatusArchiveRoom("C:", 3L << 30, 18L << 30);
        CockpitStatus[] all = [Status(CockpitStatusKinds.Session, 1, c), Status(CockpitStatusKinds.Session, 2, null),
                               Status(CockpitStatusKinds.Session, 3, d)];
        Assert.Equal(d, CentralArchive.RoomOf(all));
        Assert.Equal(d, CentralArchive.RoomOf(Enumerable.Reverse(all)));   // unabhängig von der Reihenfolge der Dateien

        // Gleicher freier Platz: der größere Bedarf, dann das Laufwerk – immer derselbe, egal in welcher Reihenfolge.
        var e = new StatusArchiveRoom("C:", 3L << 30, 19L << 30);
        Assert.Equal(e, CentralArchive.RoomOf([Status(CockpitStatusKinds.Session, 3, d), Status(CockpitStatusKinds.Session, 4, e)]));
        Assert.Equal(e, CentralArchive.RoomOf([Status(CockpitStatusKinds.Session, 4, e), Status(CockpitStatusKinds.Session, 3, d)]));
    }

    // ---- Archiv am Standardort entstanden, ohne dass config.json sich ändert ----

    private static readonly CentralReadStages Visible = CentralReadStages.For(open: true, minimized: false, active: false);
    private static readonly CockpitConfig Auto = new();   // archive.enabled, ohne archive.folder: der Standardort gilt
    private static TimeSpan At(int seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void DefaultProbe_erst_nach_dem_ersten_Lesen()
    {
        // Nie beim Start außer dem vorhandenen ersten Lesen (Globale Vorgaben): vor Seen gibt es keine Prüfung.
        var probe = new CentralArchiveDefaultProbe();
        Assert.False(probe.TryBegin(Auto, Visible, At(0)));
        probe.Seen(false);
        Assert.True(probe.TryBegin(Auto, Visible, At(0)));
        Assert.True(probe.Running);
        Assert.Throws<ArgumentNullException>(() => probe.TryBegin(null!, Visible, At(0)));
    }

    [Fact]
    public void DefaultProbe_nur_Archiv_an_ohne_Ordner_ohne_Standardort_und_nicht_minimiert()
    {
        var minimized = CentralReadStages.For(open: true, minimized: true, active: false);
        var closed = CentralReadStages.For(open: false, minimized: false, active: false);
        var cases = new (CockpitConfig Config, CentralReadStages Stages, bool Known, bool Want, string Why)[]
        {
            (Auto, Visible, false, true, "Archiv an, ohne Ordner, kein Standardort, sichtbar"),
            (Auto with { ArchiveEnabled = false }, Visible, false, false, "ausgeschaltet: niemand richtet ein"),
            (Auto with { ArchiveFolder = @"F:\Archiv" }, Visible, false, false, "archive.folder gesetzt: config.json meldet jede Änderung"),
            (Auto with { ArchiveFolder = "  " }, Visible, false, true, "leerer archive.folder gilt wie keiner (ArchiveSchedule.Locations)"),
            (Auto, Visible, true, false, "Standardort schon gelesen"),
            (Auto, minimized, false, false, "minimiert: kein Takt (beim Wiederherstellen liest die Zentrale ohnehin)"),
            (Auto, closed, false, false, "schließend"),
        };
        foreach (var (config, stages, known, want, why) in cases)
        {
            var probe = new CentralArchiveDefaultProbe();
            probe.Seen(known);
            Assert.True(want == probe.TryBegin(config, stages, At(0)), why);
        }
    }

    [Fact]
    public void DefaultProbe_hoechstens_eine_und_nie_oefter_als_der_Takt()
    {
        var probe = new CentralArchiveDefaultProbe();
        probe.Seen(false);
        Assert.True(probe.TryBegin(Auto, Visible, At(0)));
        Assert.False(probe.TryBegin(Auto, Visible, At(30)));   // eine läuft noch
        Assert.False(probe.End(hasArchive: false));
        Assert.False(probe.Running);
        Assert.False(probe.TryBegin(Auto, Visible, At(9)));    // Takt der Statusdateien: 10 s
        Assert.Equal(TimeSpan.FromSeconds(10), CentralArchiveDefaultProbe.MinGap);
        Assert.Equal(CentralPollSchedule.StatusFallback, CentralArchiveDefaultProbe.MinGap);
        Assert.True(probe.TryBegin(Auto, Visible, At(10)));
    }

    [Fact]
    public void DefaultProbe_Wechsel_auf_vorhanden_genau_einmal_neu_lesen()
    {
        // Zentrale offen, Archiv an, kein archive.folder, am Standardort noch kein archive.db; ein Cockpit
        // richtet ein – die Zentrale merkt es beim nächsten Lesen der Statusdateien.
        var probe = new CentralArchiveDefaultProbe();
        probe.Seen(false);                                      // erstes Lesen der Orte: kein Standardort
        Assert.True(probe.TryBegin(Auto, Visible, At(0)));
        Assert.False(probe.End(hasArchive: false));             // noch nicht eingerichtet
        Assert.True(probe.TryBegin(Auto, Visible, At(12)));
        Assert.True(probe.End(hasArchive: true));               // false → true: einmal neu lesen
        Assert.False(probe.TryBegin(Auto, Visible, At(30)));    // danach keine Prüfung mehr
        probe.Seen(true);                                       // das Neulesen sah ihn auch
        Assert.False(probe.TryBegin(Auto, Visible, At(60)));

        // Hat ein Lesen der Orte den Standardort schon gesehen, während die Prüfung lief: kein zweites Neulesen.
        var raced = new CentralArchiveDefaultProbe();
        raced.Seen(false);
        Assert.True(raced.TryBegin(Auto, Visible, At(0)));
        raced.Seen(true);
        Assert.False(raced.End(hasArchive: true));

        // Verschwindet er wieder (von Hand gelöscht, verschoben), prüft die Zentrale nach dem nächsten Lesen erneut.
        raced.Seen(false);
        Assert.True(raced.TryBegin(Auto, Visible, At(20)));
    }

    [Fact]
    public void CentralArchiveUnreadable_woertlich_aus_Q14()
    {
        Assert.Equal("Das Agenten-Archiv lässt sich gerade nicht lesen. „Im Archiv öffnen“ geht wieder, sobald ein Ablageort erreichbar ist.",
            HostTexts.CentralArchiveUnreadable);
    }
}
