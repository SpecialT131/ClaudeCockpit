// ArchiveScheduleTests.cs – Takt, Ablageort, Status und Öffnen der Orte des Archivdienstes
// Zweck: ArchiveSchedule.Next, Locations, Compose, Banners, Alert (room vor space), RoomText/SetUpText, RecentSessions, CombinePreviews (ein Zeitraum über mehrere Orte) und ArchiveSite.Open.
//        ausgeschaltet bleiben die Orte, ungültige Orte sichtbar, frühere Orte, anderer Stand, Reopen.
// Stand: 2026-12-07
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveScheduleTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 6, 9, 0, 0, TimeSpan.Zero);
    private const long GiB = 1L << 30;
    private static readonly string Std = ArchiveSchedule.SuggestedFolder(@"C:\Users\x\AppData\Local");
    private readonly TempDir _tmp = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void Erster_Lauf_fuenf_Sekunden_nach_dem_Start()
    {
        Assert.Equal(Start.AddSeconds(5), ArchiveSchedule.Next(Start, Start, null, 5, requested: false));
        Assert.Equal(Start.AddSeconds(5), ArchiveSchedule.Next(Start.AddSeconds(2), Start, null, 5, requested: false));
        Assert.Equal(TimeSpan.FromSeconds(5), ArchiveSchedule.FirstDelay);
    }

    [Fact]
    public void Danach_im_Takt_und_sofort_auf_Anfrage()
    {
        var last = Start.AddMinutes(1);
        Assert.Equal(last.AddMinutes(5), ArchiveSchedule.Next(last.AddMinutes(2), Start, last, 5, requested: false));
        Assert.Equal(last.AddMinutes(30), ArchiveSchedule.Next(last, Start, last, 30, requested: false));
        // Anfrage: sofort, auch vor dem ersten Lauf.
        Assert.Equal(last.AddMinutes(2), ArchiveSchedule.Next(last.AddMinutes(2), Start, last, 5, requested: true));
        Assert.Equal(Start.AddSeconds(1), ArchiveSchedule.Next(Start.AddSeconds(1), Start, null, 5, requested: true));
        // Werte außerhalb der Grenzen von archive.syncMinutes gelten als Grenze.
        Assert.Equal(last.AddMinutes(1), ArchiveSchedule.Next(last, Start, last, 0, requested: false));
    }

    // ── Orte: Lesende geben „archive.db liegt dort“, der Schreiber zusätzlich „Platz geprüft“ ─────────────────

    [Fact]
    public void Locations_Leser_ohne_archive_db()
    {
        var none = CockpitConfig.Default;
        Assert.Null(none.ArchiveFolder);
        // Ohne archive.folder und ohne nutzbaren Standardort: kein Ort, nichts wird kopiert.
        Assert.Empty(ArchiveSchedule.Locations(none, Std, defaultUsable: false).Folders);
        Assert.False(ArchiveSchedule.Locations(none, Std, defaultUsable: false).HasAny);
        Assert.Empty(ArchiveSchedule.Locations(none with { ArchiveFolder = "  " }, Std, defaultUsable: false).Folders);
    }

    [Fact]
    public void Locations_Schreiber_mit_Platz()
    {
        Assert.Equal(@"C:\Users\x\AppData\Local\ClaudeCockpit\archiv", Std);
        Assert.Equal([Std], ArchiveSchedule.Locations(CockpitConfig.Default, Std, defaultUsable: true).Folders);
        // Ein leerer Eintrag zählt wie kein archive.folder.
        Assert.Equal([Std], ArchiveSchedule.Locations(CockpitConfig.Default with { ArchiveFolder = "  " }, Std, true).Folders);
    }

    [Fact]
    public void Locations_ausgeschaltet_ohne_Standardort()
    {
        // ausgeschaltet gilt der Standardort nicht (sonst sperrte ein Rauchtest mit enabled = false das echte Archiv).
        var off = CockpitConfig.Default with { ArchiveEnabled = false };
        Assert.Empty(ArchiveSchedule.Locations(off, Std, defaultUsable: true).Folders);
        Assert.Empty(ArchiveSchedule.Locations(off, Std, defaultUsable: false).Folders);
    }

    [Fact]
    public void Locations_archive_folder_geht_vor()
    {
        var mine = CockpitConfig.Default with { ArchiveFolder = @"D:\Archiv" };
        Assert.Equal([@"D:\Archiv"], ArchiveSchedule.Locations(mine, Std, defaultUsable: true).Folders);
        Assert.Equal([@"D:\Archiv"], ArchiveSchedule.Locations(mine, Std, defaultUsable: false).Folders);
        Assert.Equal([@"D:\Archiv"], ArchiveSchedule.Locations(mine with { ArchiveEnabled = false }, Std, true).Folders);
    }

    [Fact]
    public void FormerFolders_Standardort_nur_aktiv()
    {
        // Ist ein früherer Ort zugleich der Standardort, zählt er nur als aktiver Ort; formerFolders bleibt in der Datei.
        var c = CockpitConfig.Default with { ArchiveFormerFolders = [Std.ToUpperInvariant(), @"G:\alt", Std + @"\"] };
        var active = ArchiveSchedule.Locations(c, Std, defaultUsable: true);

        Assert.Equal([Std], active.Folders);
        Assert.Equal([@"G:\alt"], ArchiveSchedule.FormerFolders(c, active));
        Assert.Equal(3, c.ArchiveFormerFolders.Count);
        // Gilt der Standardort (noch) nicht, bleibt er ein früherer Ort.
        var reader = ArchiveSchedule.Locations(c, Std, defaultUsable: false);
        Assert.Equal([Std.ToUpperInvariant(), @"G:\alt"], ArchiveSchedule.FormerFolders(c, reader));
    }

    // ── Status ───────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Status_meldet_nicht_erreichbaren_Ort()
    {
        var claude = _tmp.Combine("claude");
        var inside = Path.Combine(claude, "archiv");
        Directory.CreateDirectory(claude);

        using var site = ArchiveSite.Open(inside, [_tmp.Combine("anderes"), claude], _ => null);

        Assert.Equal(ArchiveAccess.Unreachable, site.Access);
        Assert.Null(site.Index);
        Assert.False(Directory.Exists(inside));   // in Claudes Ordner legt das Cockpit nichts an

        var report = new SyncReport(0, 0, 0, new Dictionary<string, IReadOnlyList<string>>(), [], [], [], [@"E:\weg"], 0, 3);
        var status = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [site.Facts(_ => null)], report, Start,
            room: null, invalidSource: null, extraLeftovers: 0);

        Assert.Equal([site.Folder, @"E:\weg"], status.Unreachable);
        Assert.Equal(3, status.SkippedFiles);
        Assert.Equal(1, status.Completeness);
        Assert.Equal(Start, status.LastSync);
    }

    [Fact]
    public void Status_fasst_die_Orte_zusammen()
    {
        ArchiveSiteFacts Site(string folder, ArchiveAccess access, double complete, long? free, int leftovers = 0) =>
            new(folder, access, 10, 1000, 1, 300, complete, free, leftovers);
        var sites = new[]
        {
            Site(@"D:\Archiv", ArchiveAccess.Write, 0.5, 50L << 30, leftovers: 2),
            Site(@"F:\Projekt", ArchiveAccess.Read, 0.9, 8L << 30),
            Site(@"G:\Fremd", ArchiveAccess.Busy, 0, null),
        };

        var status = ArchiveSchedule.Compose("copy", 5, 9, sites, null, null, room: null,
            invalidSource: @"X:\falsch", extraLeftovers: 1);

        Assert.Equal("copy", status.Phase);
        Assert.Equal((5L, 9L), (status.Done, status.Total));
        Assert.Equal(20, status.Sessions);                  // nur Orte, deren Index das Cockpit sieht
        Assert.Equal(2000, status.Bytes);
        Assert.Equal((2, 600L), (status.PackedCount, status.PackedBytes));
        Assert.Equal(0.5, status.Completeness);             // der am wenigsten vollständige Ort zählt
        Assert.Equal(ArchiveSpaceState.Low, status.Space);  // der knappste Ort zählt
        Assert.Equal(8L << 30, status.FreeBytes);
        Assert.Equal("F:", status.Drive);
        Assert.Equal([@"F:\Projekt", @"G:\Fremd"], status.Busy);
        Assert.Empty(status.Unreachable);
        Assert.Equal(@"X:\falsch", status.InvalidSource);
        Assert.Equal(3, status.Leftovers);

        // Angehalten meldet die Übernahme auch ohne bekannten Platz (voller Datenträger).
        var paused = new SyncReport(0, 0, 0, new Dictionary<string, IReadOnlyList<string>>(), [], [@"D:\Archiv"], [], [], 0, 0);
        var full = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [Site(@"D:\Archiv", ArchiveAccess.Write, 1, null)],
            paused, Start, null, null, 0);
        Assert.Equal(ArchiveSpaceState.Paused, full.Space);
        Assert.Null(full.FreeBytes);
        Assert.Equal("D:", full.Drive);
    }

    [Fact]
    public void Compose_traegt_Room_und_SetUpFolder()
    {
        var room = new ArchiveRoom("C:", 3 * GiB, 5 * GiB);
        var status = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, room, null, 0, setUpFolder: Std);

        Assert.Equal(room, status.Room);
        Assert.Equal(Std, status.SetUpFolder);
        var plain = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, null, null, 0);
        Assert.Null(plain.Room);
        Assert.Null(plain.SetUpFolder);
    }

    [Fact]
    public void Empty_ohne_Room()
    {
        var on = ArchiveStatus.Empty(true, null);
        Assert.Equal(ArchiveStatus.IdlePhase, on.Phase);
        Assert.Null(on.Room);
        Assert.Null(on.SetUpFolder);
        Assert.Null(on.InvalidSource);

        var off = ArchiveStatus.Empty(false, @"X:\falsch");
        Assert.Equal(ArchiveStatus.OffPhase, off.Phase);
        Assert.Null(off.Room);
        Assert.Null(off.SetUpFolder);
        Assert.Equal(@"X:\falsch", off.InvalidSource);
    }

    // ── Hinweise ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void RoomText_wie_AS5()
    {
        var room = new ArchiveRoom("C:", (long)(6.25 * GiB), 7 * GiB);
        Assert.Equal("Zu wenig Platz für das Archiv auf C: 6,2 GB frei, etwa 17 GB nötig – anderen Ordner wählen",
            ArchiveSchedule.RoomText(room));
        // ‹m› aufgerundet auf ganze GiB: ein Byte mehr als 17 GiB ergibt 18.
        Assert.Equal("Zu wenig Platz für das Archiv auf F: 0 GB frei, etwa 18 GB nötig – anderen Ordner wählen",
            ArchiveSchedule.RoomText(new ArchiveRoom("F:", 0, 7 * GiB + 1)));
        // Ohne Laufwerksbuchstaben (DriveOf liefert den Ordner) trennt ein Doppelpunkt.
        Assert.Equal("Zu wenig Platz für das Archiv auf archiv: 0 GB frei, etwa 10 GB nötig – anderen Ordner wählen",
            ArchiveSchedule.RoomText(new ArchiveRoom("archiv", 0, 0)));
    }

    [Fact]
    public void SetUpText_wie_AS8() =>
        Assert.Equal(
            "Archiv eingerichtet: Gespräche werden in C:\\U\\AppData\\Local\\ClaudeCockpit\\archiv gesichert und sind in der Zentrale durchsuchbar – ändern über „Archiv“ › „Ablageorte …“.",
            ArchiveSchedule.SetUpText(@"C:\U\AppData\Local\ClaudeCockpit\archiv"));

    [Fact]
    public void Banners_room_mit_Knopf()
    {
        var room = new ArchiveRoom("C:", (long)(6.25 * GiB), 7 * GiB);
        var banner = Assert.Single(ArchiveSchedule.Banners(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, room, null, 0)));

        Assert.Equal(("room", "warn", true), (banner.Key, banner.Level, banner.ChooseFolder));
        Assert.Equal(ArchiveSchedule.RoomBannerKey, banner.Key);
        Assert.Equal(ArchiveSchedule.RoomText(room), banner.Text);
    }

    [Fact]
    public void Banners_setup()
    {
        var status = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, null, null, 0, setUpFolder: Std);
        var banner = Assert.Single(ArchiveSchedule.Banners(status));

        Assert.Equal(("setup", "info", false), (banner.Key, banner.Level, banner.ChooseFolder));
        Assert.Equal(ArchiveSchedule.SetUpBannerKey, banner.Key);
        Assert.Equal(ArchiveSchedule.SetUpText(Std), banner.Text);
    }

    [Fact]
    public void Banners_nie_folder()
    {
        // Ohne Ort und ohne Raumproblem kein Hinweis (früher „folder“ – „Bitte einen Ablageort wählen“).
        var nothing = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, null, null, 0);
        Assert.Empty(ArchiveSchedule.Banners(nothing));
        Assert.Empty(ArchiveSchedule.Banners(ArchiveStatus.Empty(true, null)));
        Assert.Empty(ArchiveSchedule.Banners(ArchiveStatus.Empty(false, null)));

        var low = new ArchiveSiteFacts(@"F:\Archiv", ArchiveAccess.Write, 1, 1, 0, 0, 1, 1L << 30, 0);
        var all = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [low], null, null, new ArchiveRoom("C:", 0, 1), null, 0,
            setUpFolder: Std);
        Assert.Equal(["setup", "room", "space"], ArchiveSchedule.Banners(all).Select(b => b.Key));
        Assert.Equal("space", ArchiveSchedule.SpaceBannerKey);
    }

    [Fact]
    public void Banners_space_wie_bisher()
    {
        var low = new ArchiveSiteFacts(@"F:\Archiv", ArchiveAccess.Write, 1, 1, 0, 0, 1, (8L << 30) + (1L << 29), 0);
        var space = Assert.Single(ArchiveSchedule.Banners(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [low], null, null, null, null, 0)));
        Assert.Equal(("space", "warn", false), (space.Key, space.Level, space.ChooseFolder));
        Assert.Equal("Wenig Platz für das Archiv: 8,5 GB frei auf F: – Zeitraum packen oder Ablageort ändern", space.Text);

        var ok = low with { FreeBytes = 100L << 30 };
        Assert.Empty(ArchiveSchedule.Banners(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [ok], null, null, null, null, 0)));

        // Angehalten ohne Zahl (voller Datenträger): Satz ohne „‹n› GB frei“.
        var paused = new SyncReport(0, 0, 0, new Dictionary<string, IReadOnlyList<string>>(), [], [@"F:\Archiv"], [], [], 0, 0);
        var full = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [low with { FreeBytes = null }], paused, null, null, null, 0);
        Assert.Equal("Wenig Platz für das Archiv auf F: – Zeitraum packen oder Ablageort ändern", Assert.Single(ArchiveSchedule.Banners(full)).Text);
    }

    [Fact]
    public void Alert_room_vor_space()
    {
        var low = new ArchiveSiteFacts(@"F:\Archiv", ArchiveAccess.Write, 1, 1, 0, 0, 1, 5L << 30, 0);
        var room = new ArchiveRoom("C:", 0, GiB);

        Assert.Equal("room", ArchiveSchedule.Alert(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [low], null, null, room, null, 0)));
        Assert.Equal("room", ArchiveSchedule.Alert(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, room, null, 0)));
        Assert.Equal("space", ArchiveSchedule.Alert(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [low], null, null, null, null, 0)));
        var paused = low with { FreeBytes = 1L << 30 };
        Assert.Equal("space", ArchiveSchedule.Alert(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [paused], null, null, null, null, 0)));
        Assert.Null(ArchiveSchedule.Alert(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, null, null, 0)));
        Assert.Null(ArchiveSchedule.Alert(ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, null, null, 0, setUpFolder: Std)));
        Assert.Null(ArchiveSchedule.Alert(ArchiveStatus.Empty(true, null)));
    }

    [Fact]
    public void Zweites_Cockpit_liest_nur_und_legt_nichts_an()
    {
        var folder = _tmp.Combine("ort");
        var empty = _tmp.Combine("leer");
        using (ArchiveStore.Open(folder)) { }
        using var other = ArchiveLock.TryAcquire(folder);
        using var otherEmpty = ArchiveLock.TryAcquire(empty);

        using var reading = ArchiveSite.Open(folder, [], _ => null);
        using var busy = ArchiveSite.Open(empty, [], _ => null);

        Assert.Equal(ArchiveAccess.Read, reading.Access);
        Assert.NotNull(reading.Index);
        Assert.False(reading.HoldsLock);
        Assert.Equal(ArchiveAccess.Busy, busy.Access);
        Assert.Null(busy.Index);
        Assert.False(File.Exists(Path.Combine(empty, ArchiveStore.DatabaseFileName)));

        other!.Dispose();
        Assert.True(reading.TryUpgrade(_ => null));
        Assert.Equal(ArchiveAccess.Write, reading.Access);
        Assert.True(reading.HoldsLock);
        Assert.Null(ArchiveLock.TryAcquire(folder));   // jetzt hält dieses Cockpit den Ort
    }

    [Fact]
    public void Ort_mit_Sperre_raeumt_beim_Oeffnen_auf()
    {
        var folder = _tmp.Combine("ort");
        var part = Path.Combine(folder, ArchivePacker.PackedFolderName, "archiv-2026-10-01_2026-10-31.zip.part");
        Directory.CreateDirectory(Path.GetDirectoryName(part)!);
        File.WriteAllText(part, "halb");

        using var site = ArchiveSite.Open(folder, [], _ => null);

        Assert.Equal(ArchiveAccess.Write, site.Access);
        Assert.True(site.HoldsLock);
        Assert.False(File.Exists(part));   // Recover beim Start des Ortes
        Assert.Equal(0, site.Leftovers);
        Assert.Empty(site.Index!.Unindexed());

        site.CloseKeepLock();
        Assert.Null(site.Index);
        Assert.Null(ArchiveLock.TryAcquire(folder));   // für den Mover bleibt die Sperre gehalten
        site.Dispose();
        using var again = ArchiveLock.TryAcquire(folder);
        Assert.NotNull(again);
    }

    [Fact]
    public void Laufende_Sitzungen_aus_der_Aenderungszeit()
    {
        var projects = _tmp.Combine("projects");
        var now = DateTimeOffset.UtcNow;
        void Put(string rel, int minutesAgo)
        {
            var path = Path.Combine(projects, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{}\n");
            File.SetLastWriteTimeUtc(path, now.UtcDateTime.AddMinutes(-minutesAgo));
        }
        Put(@"p1\frisch.jsonl", 2);
        Put(@"p1\alt.jsonl", 30);
        Put(@"p2\auch.jsonl", 9);
        Put(@"p2\auch\subagents\agent-a.jsonl", 1);   // nur Hauptprotokolle zählen

        var running = ArchiveSchedule.RecentSessions(projects, now);

        Assert.Equal(["auch", "frisch"], running.Order(StringComparer.Ordinal));
        Assert.Empty(ArchiveSchedule.RecentSessions(null, now));
        Assert.Empty(ArchiveSchedule.RecentSessions(_tmp.Combine("fehlt"), now));
    }

    [Fact]
    public void Zeitraum_ueber_mehrere_Orte()
    {
        var from = new DateOnly(2026, 10, 1);
        var to = new DateOnly(2026, 10, 31);
        var a = new PackPreview(from, to, ["s1", "s2"], 1000, 320, null);
        var b = new PackPreview(from, to, ["s3"], 500, 160, null);
        var empty = new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Empty));
        var tight = new PackPreview(from, to, ["s4"], 10, 3, ArchiveRefusals.Of(ArchiveRefusalCode.IndexSpace, (2L << 30) + (100L << 20)));

        var both = ArchiveSchedule.CombinePreviews(from, to, [a, empty, b]);
        Assert.Equal(["s1", "s2", "s3"], both.Sessions);
        Assert.Equal((1500L, 480L), (both.Bytes, both.EstimatedZipBytes));
        Assert.Null(both.Refusal);
        Assert.Equal(ArchivePacker.EmptyRefusal, ArchiveSchedule.CombinePreviews(from, to, [empty]).Refusal?.Text);
        Assert.Equal(ArchivePacker.EmptyRefusal, ArchiveSchedule.CombinePreviews(from, to, []).Refusal?.Text);
        Assert.Equal(tight.Refusal?.Text, ArchiveSchedule.CombinePreviews(from, to, [a, tight]).Refusal?.Text);
        var future = new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Future));
        Assert.Equal(ArchivePacker.FutureRefusal, ArchiveSchedule.CombinePreviews(from, to, [future, future]).Refusal?.Text);
    }

    // ausgeschaltet bleiben die Orte (ohne Übernahme); der Standardort gilt dann nicht.
    [Fact]
    public void Ausgeschaltet_bleiben_die_Orte_ohne_vorgeschlagenen_Ort()
    {
        var off = CockpitConfig.Default with
        {
            ArchiveEnabled = false,
            ArchiveFolder = @"D:\Archiv",
            ArchiveProjects = [new ArchiveProject(@"C:\Projekte\a", @"E:\Eigen")],
        };
        Assert.Equal([@"D:\Archiv", @"E:\Eigen"], ArchiveSchedule.Locations(off, @"C:\vorschlag", defaultUsable: true).Folders);
        Assert.False(ArchiveSchedule.Locations(off with { ArchiveFolder = null, ArchiveProjects = [] }, @"C:\vorschlag", true).HasAny);
        // Ausgeschaltet: kein Hinweis.
        Assert.Empty(ArchiveSchedule.Banners(ArchiveStatus.Empty(false, null)));
    }

    // gesetzte, aber ungültige Orte werden sichtbar (nicht erreichbar).
    [Fact]
    public void Ungueltige_Orte_in_config_werden_gemeldet()
    {
        var c = CockpitConfig.Default with
        {
            ArchiveFolder = @"\\nas\archiv",
            ArchiveProjects = [new ArchiveProject("relativ", @"E:\Eigen"), new ArchiveProject(@"C:\P", @"F:\gut")],
            ArchiveFormerFolders = [@"G:\alt", "auch relativ"],
        };

        var invalid = ArchiveSchedule.InvalidFolders(c);

        Assert.Equal([@"\\nas\archiv", "relativ", "auch relativ"], invalid);
        Assert.Empty(ArchiveSchedule.InvalidFolders(CockpitConfig.Default));
        var status = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [], null, null, null, null, 0, invalid);
        Assert.Equal(invalid, status.Unreachable);
        Assert.Null(status.Room);
        Assert.Empty(ArchiveSchedule.Banners(status));
    }

    // frühere Orte ohne die jetzigen; im Status weder belegt noch für den Platz.
    [Fact]
    public void Fruehere_Orte_nur_lesend_und_ohne_Platzwarnung()
    {
        var c = CockpitConfig.Default with { ArchiveFolder = @"D:\Archiv", ArchiveFormerFolders = [@"G:\alt\", @"D:\Archiv", @"g:\ALT"] };
        var locations = ArchiveSchedule.Locations(c, @"C:\vorschlag", false);

        Assert.Equal([@"G:\alt"], ArchiveSchedule.FormerFolders(c, locations));

        var former = new ArchiveSiteFacts(@"G:\alt", ArchiveAccess.Read, 3, 30, 0, 0, 1, 1L << 30, 0, Former: true);
        var status = ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [former], null, null, null, null, 0);
        Assert.Equal(3, status.Sessions);
        Assert.Empty(status.Busy);
        Assert.Equal(ArchiveSpaceState.Ok, status.Space);
        Assert.Null(status.Drive);

        var other = new ArchiveSiteFacts(@"H:\neu", ArchiveAccess.OtherVersion, 0, 0, 0, 0, 1, null, 0);
        Assert.Equal([@"H:\neu"], ArchiveSchedule.Compose(ArchiveStatus.IdlePhase, 0, 0, [other], null, null, null, null, 0).Unreachable);
    }

    // ohne Sperre nur mit Mode=ReadOnly; anderer Stand → Ort aus, nichts geschrieben.
    [Fact]
    public void Anderer_Stand_bleibt_aus_und_wird_nicht_geschrieben()
    {
        var folder = _tmp.Combine("ort");
        using (var store = ArchiveStore.Open(folder))
        {
            using var cmd = store.Connection.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=99;";
            cmd.ExecuteNonQuery();
        }
        var db = Path.Combine(folder, ArchiveStore.DatabaseFileName);
        var before = File.GetLastWriteTimeUtc(db);
        using var other = ArchiveLock.TryAcquire(folder);

        using var site = ArchiveSite.Open(folder, [], _ => null);
        using var former = ArchiveSite.OpenReadOnly(folder, []);

        Assert.Equal(ArchiveAccess.OtherVersion, site.Access);
        Assert.Equal(ArchiveAccess.OtherVersion, former.Access);
        Assert.Null(site.Index);
        Assert.Throws<ArchiveVersionException>(() => ArchiveStore.OpenReadOnly(db));
        Assert.Equal(before, File.GetLastWriteTimeUtc(db));

        // Ein früherer Ort ohne Datenbank ist nicht erreichbar und bekommt nichts angelegt.
        var gone = _tmp.Combine("weg");
        using var missing = ArchiveSite.OpenReadOnly(gone, []);
        Assert.Equal(ArchiveAccess.Unreachable, missing.Access);
        Assert.False(Directory.Exists(gone));
    }

    // neu öffnen bei gehaltener Sperre.
    [Fact]
    public void Neu_oeffnen_behaelt_die_Sperre()
    {
        var folder = _tmp.Combine("ort");
        using var site = ArchiveSite.Open(folder, [], _ => null);
        site.CloseKeepLock();

        Assert.True(site.Reopen(_ => null));

        Assert.Equal(ArchiveAccess.Write, site.Access);
        Assert.NotNull(site.Index);
        Assert.Null(ArchiveLock.TryAcquire(folder));
    }
}
