// ArchiveWorkerDefaultTests.cs – Archivdienst richtet den Standardort nach der Platzprüfung ein
// Stand: 2026-12-04
using System.Runtime.CompilerServices;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveWorkerDefaultTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private const long Plenty = 100L << 30;
    private const string SetUpLine = "Archiv: Standardort eingerichtet.";
    private const string UnknownLine = "Archiv: freier Platz am Standardort unbekannt; nicht eingerichtet.";
    private const string NoAutoLine = "Archiv: kein automatischer Standardort (Prüf-Option).";
    private const string BackLine = "Archiv: Platz am Standardort reicht wieder.";
    private const string ReadLine = "Archiv: Ablageort 1 nur lesend, ein anderes Cockpit schreibt.";
    private const string RoomPrefix = "Archiv: zu wenig Platz am Standardort (";
    private const string SettingUpPrefix = "Archiv: Standardort wird eingerichtet (";

    [Fact]
    public void Genug_Platz_Standardort_wird_angelegt()
    {
        using var bed = Bed(_ => Plenty);
        bed.Session("s1", "Standardfisch");
        bed.Start();

        bed.Tick();

        Assert.True(File.Exists(Db(bed.Default)));
        Assert.True(File.Exists(Copy(bed.Default, "s1")));
        var status = bed.Worker.Status;
        Assert.Null(status.Room);
        Assert.Equal(bed.Default, status.SetUpFolder, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(ArchiveSchedule.Banners(status), b => b.Key == ArchiveSchedule.SetUpBannerKey);
        var estimate = ExpectedRoom(bed, Plenty).EstimateBytes;
        Assert.Equal((ArchiveLogLevel.Info, $"{SettingUpPrefix}{ArchiveSchedule.Size(Plenty)} frei, Schätzung {ArchiveSchedule.Size(estimate)})."),
            Assert.Single(bed.Entries, e => e.Text.StartsWith(SettingUpPrefix, StringComparison.Ordinal)));
        Assert.Equal((ArchiveLogLevel.Info, SetUpLine), Assert.Single(bed.Entries, e => e.Text == SetUpLine));
        NoPaths(bed);
    }

    [Fact]
    public void Zu_wenig_Platz_nichts_angelegt()
    {
        using var bed = Bed(_ => ArchiveSpace.LowBytes);
        bed.Session("s1", "Engfisch");
        bed.Start();

        bed.Tick();

        Assert.False(Directory.Exists(bed.Default));
        var room = ExpectedRoom(bed, ArchiveSpace.LowBytes);
        Assert.True(room.EstimateBytes > 0);
        Assert.Equal(room, bed.Worker.Status.Room);
        Assert.Null(bed.Worker.Status.SetUpFolder);
        var line = $"{RoomPrefix}{ArchiveSchedule.Size(room.FreeBytes)} frei, etwa {ArchiveSchedule.Size(room.NeededBytes)} nötig); nichts übernommen.";
        Assert.Equal((ArchiveLogLevel.Warn, line), Assert.Single(bed.Entries, e => e.Text.StartsWith(RoomPrefix, StringComparison.Ordinal)));

        bed.Tick();

        Assert.False(Directory.Exists(bed.Default));
        Assert.Equal(room, bed.Worker.Status.Room);
        Assert.Single(bed.Log, l => l.StartsWith(RoomPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(bed.Log, l => l == SetUpLine || l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));
        NoPaths(bed);
    }

    [Fact]
    public void Platz_unbekannt_nichts_angelegt_keine_Meldung()
    {
        var measured = new Calls();
        using var bed = Bed(_ =>
        {
            measured.Hit();
            return null;
        });
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Unbekanntfisch");
        bed.Start();

        bed.Tick();
        bed.Tick();

        Assert.Equal(2, measured.Count);   // jeder Lauf misst erneut
        Assert.False(Directory.Exists(bed.Default));
        Assert.Null(bed.Worker.Status.Room);
        Assert.Empty(ArchiveSchedule.Banners(bed.Worker.Status));
        Assert.Equal((ArchiveLogLevel.Warn, UnknownLine), Assert.Single(bed.Entries, e => e.Text == UnknownLine));
        Assert.DoesNotContain(bed.Log, l => l.StartsWith(RoomPrefix, StringComparison.Ordinal));
        Assert.Equal(0, estimates.Count);
    }

    // Wirft das Messen des freien Platzes, gilt er als unbekannt; die Orte je Projekt laufen weiter.
    [Fact]
    public void Messen_wirft_wie_Platz_unbekannt()
    {
        var tmp = new TempDir();
        var place = tmp.Combine("projektort");
        var config = CockpitConfig.Default with { ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", place)] };
        using var bed = new WorkerBed(config, tmp: tmp, autoDefault: true, defaultFree: _ => throw new IOException("Laufwerk weg"));
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Wurffisch");
        bed.Start();

        bed.TickUntil(() => bed.Hits("Wurffisch") == 1);
        bed.Tick();

        Assert.True(File.Exists(Copy(place, "s1")));
        Assert.False(Directory.Exists(bed.Default));
        Assert.Null(bed.Worker.Status.Room);
        Assert.Equal(0, estimates.Count);
        Assert.Equal((ArchiveLogLevel.Warn, UnknownLine), Assert.Single(bed.Entries, e => e.Text == UnknownLine));
        Assert.DoesNotContain(bed.Log, l => l.Contains("Lauf gescheitert", StringComparison.Ordinal));
    }

    // Eine Ordnerwahl während der Schätzung richtet am Standardort nichts mehr ein; der nächste Lauf
    // kopiert an den gewählten Ordner.
    [Fact]
    public void Ordner_waehrend_der_Schaetzung_gewaehlt_nichts_am_Standardort()
    {
        using var bed = Bed(_ => Plenty);
        var chosen = bed.Tmp.Combine("waehrend");
        var applied = 0;
        bed.Worker.ProjectsBytes = (dir, ct) =>
        {
            if (Interlocked.Exchange(ref applied, 1) == 0) bed.Worker.ApplyConfig(bed.Config with { ArchiveFolder = chosen });
            return ArchiveDefaultPlace.ProjectsBytes(dir, ct);
        };
        bed.Session("s1", "Waehrendfisch");
        bed.Start();

        bed.TickUntil(() => File.Exists(Copy(chosen, "s1")));

        Assert.False(Directory.Exists(bed.Default));
        Assert.Null(bed.Worker.Status.SetUpFolder);
        Assert.Null(bed.Worker.Status.Room);
        Assert.DoesNotContain(bed.Log, l => l == SetUpLine);
        Assert.DoesNotContain(ArchiveSchedule.Banners(bed.Worker.Status), b => b.Key == ArchiveSchedule.SetUpBannerKey);
    }

    // Schließen während der Schätzung – nichts angelegt, keine Ausnahme nach außen.
    [Fact]
    public void Schliessen_waehrend_der_Schaetzung_nichts_angelegt()
    {
        using var bed = Bed(_ => Plenty);
        bed.Worker.ProjectsBytes = (_, ct) =>
        {
            bed.Worker.Stop();
            ct.ThrowIfCancellationRequested();
            return 0;
        };
        bed.Session("s1", "Schliessfisch");
        bed.Start();
        bed.Worker.RequestSync();

        Assert.True(bed.Thread!.Join(Patience), "Dienst endete nicht");

        Assert.False(Directory.Exists(bed.Default));
        Assert.Null(bed.Worker.Status.SetUpFolder);
        Assert.DoesNotContain(bed.Log, l => l == SetUpLine || l.Contains("angehalten", StringComparison.Ordinal)
                                            || l.Contains("gescheitert", StringComparison.Ordinal));
    }

    [Fact]
    public void Platz_frei_geworden_beim_naechsten_Lauf()
    {
        var free = new StrongBox<long>(ArchiveSpace.LowBytes);
        using var bed = Bed(_ => Volatile.Read(ref free.Value));
        bed.Session("s1", "Freifisch");
        bed.Start();
        bed.Tick();
        Assert.NotNull(bed.Worker.Status.Room);
        Assert.False(Directory.Exists(bed.Default));

        Volatile.Write(ref free.Value, Plenty);
        bed.Tick();

        Assert.True(File.Exists(Db(bed.Default)));
        Assert.True(File.Exists(Copy(bed.Default, "s1")));
        Assert.Null(bed.Worker.Status.Room);
        Assert.Equal(bed.Default, bed.Worker.Status.SetUpFolder, StringComparer.OrdinalIgnoreCase);
        Assert.Equal((ArchiveLogLevel.Info, BackLine), Assert.Single(bed.Entries, e => e.Text == BackLine));
        Assert.Single(bed.Log, l => l == SetUpLine);
        NoPaths(bed);
    }

    // Ob dieser Dienst den Standardort einrichten wird – sonst zeigte der Dialog „wird
    // eingerichtet“ für einen Ort, den er nie anlegt (Prüf-Option ohne --cockpit-archive-default, keine Quelle, Platz unbekannt).
    [Fact]
    public void SetsUpDefault_nur_mit_autoDefault_Quelle_und_bekanntem_Platz()
    {
        using (var off = Bed(_ => Plenty, autoDefault: false))
            Assert.False(off.Worker.SetsUpDefault);
        using (var noSource = new WorkerBed(CockpitConfig.Default, invalidOption: "relativ", autoDefault: true, defaultFree: _ => Plenty))
            Assert.False(noSource.Worker.SetsUpDefault);

        var free = new StrongBox<long>(-1);   // -1 = unbekannt
        using var bed = Bed(_ => Volatile.Read(ref free.Value) is var v && v >= 0 ? v : null);
        Assert.True(bed.Worker.SetsUpDefault);   // vor dem ersten Lauf: prüft und richtet ein
        bed.Session("s1", "Setzfisch");
        bed.Start();

        bed.Tick();
        Assert.False(bed.Worker.SetsUpDefault);   // freier Platz unbekannt: nicht eingerichtet
        Assert.False(Directory.Exists(bed.Default));

        Volatile.Write(ref free.Value, Plenty);
        bed.Tick();
        Assert.True(bed.Worker.SetsUpDefault);
        Assert.True(File.Exists(Db(bed.Default)));
    }

    [Fact]
    public void Ohne_autoDefault_kein_Standardort()
    {
        using var bed = Bed(_ => Plenty, autoDefault: false);
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Pruefoptionfisch");
        bed.Start();

        bed.Tick();
        bed.Tick();

        Assert.False(Directory.Exists(bed.Default));
        Assert.Null(bed.Worker.Status.Room);
        Assert.Null(bed.Worker.Status.SetUpFolder);
        Assert.Empty(ArchiveSchedule.Banners(bed.Worker.Status));
        Assert.Equal(0, estimates.Count);
        Assert.Equal((ArchiveLogLevel.Info, NoAutoLine), Assert.Single(bed.Entries, e => e.Text == NoAutoLine));
    }

    [Fact]
    public void Ausgeschaltet_kein_Standardort()
    {
        var free = new Calls();
        using var bed = Bed(_ =>
        {
            free.Hit();
            return Plenty;
        }, config: CockpitConfig.Default with { ArchiveEnabled = false });
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Ausfisch");
        StartAndWait(bed);

        bed.Clock.Advance(TimeSpan.FromMinutes(10));   // nach FirstDelay und Takt: ausgeschaltet trotzdem kein Lauf
        bed.Worker.RequestSync();
        var day = new DateOnly(2026, 10, 1);
        bed.Worker.Preview(day, day);   // zweimal durch die Schleife
        bed.Worker.Preview(day, day);

        Assert.False(Directory.Exists(bed.Default));
        Assert.Equal(0, estimates.Count);
        Assert.Equal(0, free.Count);
        Assert.Null(bed.Worker.Status.Room);
        Assert.Null(bed.Worker.Status.SetUpFolder);
        Assert.Equal(ArchiveStatus.OffPhase, bed.Worker.Status.Phase);
        Assert.DoesNotContain(bed.Log, l => l == NoAutoLine);
    }

    // keine Platzprüfung, keine Schätzung, kein Standardort.
    [Fact]
    public void Mit_archive_folder_wie_bisher()
    {
        var free = new Calls();
        using var bed = new WorkerBed(autoDefault: true, defaultFree: _ =>
        {
            free.Hit();
            return Plenty;
        });
        Assert.Equal(bed.Folder, bed.Config.ArchiveFolder);
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Ordnerfisch");
        bed.Start();

        bed.TickUntil(() => bed.Hits("Ordnerfisch") == 1);
        bed.Tick();

        Assert.True(File.Exists(Copy(bed.Folder, "s1")));
        Assert.False(Directory.Exists(bed.Default));
        Assert.Equal(0, free.Count);
        Assert.Equal(0, estimates.Count);
        Assert.Null(bed.Worker.Status.Room);
        Assert.Null(bed.Worker.Status.SetUpFolder);   // den gewählten Ort legt der Dienst an, aber er ist nicht der Standardort
        Assert.DoesNotContain(bed.Log, l => l == NoAutoLine || l == SetUpLine || l == UnknownLine);
    }

    // Archiv am Standardort schon vorhanden): Ort gilt wie bisher, keine Schätzung, kein Hinweis.
    [Fact]
    public void Archiv_am_Standardort_vorhanden_keine_Schaetzung()
    {
        using var bed = Bed(_ => Plenty);
        var estimates = Calls.Estimates(bed);
        using (ArchiveStore.Open(bed.Default)) { }
        bed.Session("s1", "Vorhandenfisch");
        bed.Start();

        bed.TickUntil(() => bed.Hits("Vorhandenfisch") == 1);

        Assert.Equal(0, estimates.Count);
        Assert.Null(bed.Worker.Status.SetUpFolder);
        Assert.Null(bed.Worker.Status.Room);
        Assert.Null(ArchiveLock.TryAcquire(bed.Default));   // schreibend: die Sperre hält der Dienst
        Assert.Contains(bed.Log, l => l.StartsWith("Archiv: Ablageort 1 schreibend", StringComparison.Ordinal));
        Assert.DoesNotContain(bed.Log, l => l == SetUpLine || l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));
    }

    // höchstens einmal je Lauf – nach dem ersten Takt, nach dem Takt archive.syncMinutes und auf Anfrage; eine
    // Konfiguration ohne andere Archiv-Schlüssel schätzt nicht.
    [Fact]
    public void Schaetzung_hoechstens_einmal_je_Lauf()
    {
        using var bed = Bed(_ => ArchiveSpace.LowBytes);
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Taktfisch");
        StartAndWait(bed);

        Assert.Equal(0, estimates.Count);   // vor FirstDelay ohne Anfrage keine Schätzung
        bed.Clock.Advance(ArchiveSchedule.FirstDelay - TimeSpan.FromSeconds(1));
        ApplyAndWait(bed, bed.Config with { Theme = "pre" });
        Assert.Equal(0, estimates.Count);
        TickByClock(bed, ArchiveSchedule.FirstDelay, "light");   // Lauf 1: 5 s nach dem Start
        Assert.Equal(1, estimates.Count);
        ApplyAndWait(bed, bed.Config with { Theme = "dark" });   // kein Lauf, keine Schätzung
        Assert.Equal(1, estimates.Count);
        TickByClock(bed, TimeSpan.FromMinutes(bed.Config.ArchiveSyncMinutes), "light");   // Lauf 2: Takt
        Assert.Equal(2, estimates.Count);
        bed.Tick();   // Lauf 3: auf Anfrage (RequestSync)

        Assert.Equal(3, estimates.Count);
        Assert.NotNull(bed.Worker.Status.Room);
        Assert.Single(bed.Log, l => l.StartsWith(RoomPrefix, StringComparison.Ordinal));
        Assert.False(Directory.Exists(bed.Default));
    }

    [Fact]
    public void Nach_dem_Einrichten_nie_mehr_geschaetzt()
    {
        using var bed = Bed(_ => Plenty);
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Einmalfisch");
        bed.Start();

        bed.Tick();
        bed.Session("s2", "Zweimalfisch");
        bed.Tick();
        bed.Tick();

        Assert.Equal(1, estimates.Count);
        Assert.True(File.Exists(Copy(bed.Default, "s2")));
        Assert.Single(bed.Log, l => l == SetUpLine);
        Assert.Single(bed.Log, l => l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void Ordner_gewaehlt_Raum_verschwindet()
    {
        using var bed = Bed(_ => ArchiveSpace.LowBytes);
        bed.Session("s1", "Wahlfisch");
        bed.Start();
        bed.Tick();
        Assert.NotNull(bed.Worker.Status.Room);
        var chosen = bed.Tmp.Combine("gewaehlt");

        ApplyAndWait(bed, bed.Config with { ArchiveFolder = chosen });

        Assert.Null(bed.Worker.Status.Room);   // gleich mit der neuen Konfiguration, ohne Lauf
        bed.Tick();
        Assert.Null(bed.Worker.Status.Room);
        Assert.DoesNotContain(ArchiveSchedule.Banners(bed.Worker.Status), b => b.Key == ArchiveSchedule.RoomBannerKey);
        Assert.False(Directory.Exists(bed.Default));
        Assert.True(File.Exists(Copy(chosen, "s1")));
        Assert.DoesNotContain(bed.Log, l => l == BackLine);
    }

    // archive.folder von Hand gelöscht → wieder der Standardort, Platzprüfung wie beim ersten Start.
    [Fact]
    public void Ordner_von_Hand_geloescht_Standardort_gilt()
    {
        var tmp = new TempDir();
        var chosen = tmp.Combine("gewaehlt");
        using var bed = new WorkerBed(CockpitConfig.Default with { ArchiveFolder = chosen }, tmp: tmp, autoDefault: true,
            defaultFree: _ => Plenty);
        var estimates = Calls.Estimates(bed);
        bed.Session("s1", "Handfisch");
        bed.Start();
        bed.Tick();
        Assert.True(File.Exists(Copy(chosen, "s1")));
        Assert.Equal(0, estimates.Count);

        ApplyAndWait(bed, CockpitConfig.Default);   // erst die Übernahme abwarten
        bed.Tick();

        Assert.True(File.Exists(Db(bed.Default)));
        Assert.True(File.Exists(Copy(bed.Default, "s1")));
        Assert.Equal(1, estimates.Count);
        Assert.Equal(bed.Default, bed.Worker.Status.SetUpFolder, StringComparer.OrdinalIgnoreCase);
    }

    // 6.1.4: A legt an und hält die Sperre; B (gestartet, als dort noch nichts lag) sieht archive.db, schätzt nicht, liest nur.
    [Fact]
    public void Zweites_Cockpit_kein_Einrichtungshinweis()
    {
        using var a = Bed(_ => Plenty);
        using var b = new WorkerBed(CockpitConfig.Default, keep: true, tmp: a.Tmp, autoDefault: true, defaultFree: _ => Plenty);
        var estimatesB = Calls.Estimates(b);
        a.Session("s1", "Zweitcockpitfisch");
        StartAndWait(a);
        StartAndWait(b);   // Orte von B schon ohne Standardort gerechnet

        a.Tick();
        b.Tick();

        Assert.Equal(a.Default, a.Worker.Status.SetUpFolder, StringComparer.OrdinalIgnoreCase);
        Assert.Null(b.Worker.Status.SetUpFolder);
        Assert.Equal(0, estimatesB.Count);
        Assert.Contains(b.Log, l => l == ReadLine);
        Assert.Contains(b.Worker.Status.Busy, f => string.Equals(f, b.Default, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, b.Hits("Zweitcockpitfisch"));   // B liest das Archiv von A
        Assert.DoesNotContain(b.Log, l => l == SetUpLine || l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));
    }

    // 6.1.4, gleichzeitig: B prüft noch ohne archive.db, A legt währenddessen an → B öffnet lesend, kein Hinweis.
    [Fact]
    public void Gleichzeitig_geprueft_nur_eines_richtet_ein()
    {
        using var a = Bed(_ => Plenty);
        using var b = new WorkerBed(CockpitConfig.Default, keep: true, tmp: a.Tmp, autoDefault: true, defaultFree: _ => Plenty);
        a.Session("s1", "Gleichzeitfisch");
        var estimatesB = new Calls();
        b.Worker.ProjectsBytes = (dir, ct) =>
        {
            estimatesB.Hit();
            a.Tick();   // auf dem Thread von B: A richtet ein, während B schätzt
            return ArchiveDefaultPlace.ProjectsBytes(dir, ct);
        };
        StartAndWait(a);
        StartAndWait(b);

        b.Tick();

        Assert.Equal(1, estimatesB.Count);
        Assert.Equal(a.Default, a.Worker.Status.SetUpFolder, StringComparer.OrdinalIgnoreCase);
        Assert.Null(b.Worker.Status.SetUpFolder);
        Assert.Contains(b.Log, l => l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));   // B hat geprüft ...
        Assert.DoesNotContain(b.Log, l => l == SetUpLine);                                      // ... aber nicht angelegt
        Assert.Contains(b.Log, l => l == ReadLine);
        Assert.Single(a.Log, l => l == SetUpLine);
    }

    // Bricht die erste Übernahme nach dem Anlegen ab (Schließen), gilt das Archiv als vorhanden.
    [Fact]
    public void Abbruch_nach_Anlegen_gilt_als_vorhanden()
    {
        using var first = Bed(_ => Plenty);
        first.Session("s1", "Abbruchfischa");
        first.Session("s2", "Abbruchfischb");
        first.Worker.ProgressHook = p =>
        {
            if (p.Phase == ArchiveProgress.Copy) first.Worker.Stop();   // Schließen mitten in der ersten Übernahme
        };
        first.Start();
        first.Worker.RequestSync();
        Assert.True(first.Thread!.Join(Patience));
        Assert.True(File.Exists(Db(first.Default)));

        using var bed = new WorkerBed(CockpitConfig.Default, keep: true, tmp: first.Tmp, autoDefault: true, defaultFree: _ => Plenty);
        var estimates = Calls.Estimates(bed);
        bed.Start();

        bed.TickUntil(() => bed.Hits("Abbruchfischa") == 1 && bed.Hits("Abbruchfischb") == 1);

        Assert.Equal(0, estimates.Count);
        Assert.Null(bed.Worker.Status.SetUpFolder);
        Assert.DoesNotContain(bed.Log, l => l == SetUpLine || l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));
    }

    // Orte je Projekt bekommen auch im Zustand „zu wenig Platz“ Kopien.
    [Fact]
    public void Zu_wenig_Platz_Projekte_bekommen_weiter_Kopien()
    {
        var tmp = new TempDir();
        var place = tmp.Combine("projektort");
        var config = CockpitConfig.Default with { ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", place)] };
        using var bed = new WorkerBed(config, tmp: tmp, autoDefault: true, defaultFree: _ => ArchiveSpace.LowBytes);
        bed.Session("s1", "Projektfisch");
        bed.Start();

        bed.TickUntil(() => bed.Hits("Projektfisch") == 1);

        Assert.True(File.Exists(Copy(place, "s1")));
        Assert.False(Directory.Exists(bed.Default));
        Assert.NotNull(bed.Worker.Status.Room);
    }

    // Ein in dieser Sitzung verschobener Standardort wird weder geschätzt noch neu eingerichtet, auch bevor config.json den
    // neuen Ort nennt (das schreibt erst das Fenster nach dem Verschieben).
    [Fact]
    public async Task Verschobener_Standardort_wird_nicht_neu_eingerichtet()
    {
        using var bed = Bed(_ => Plenty);
        var estimates = Calls.Estimates(bed);
        using (ArchiveStore.Open(bed.Default)) { }
        bed.Session("s1", "Umzugsfisch");
        bed.Start();
        bed.TickUntil(() => bed.Hits("Umzugsfisch") == 1);

        var moved = await bed.Worker.MoveAsync(bed.Default, bed.Tmp.Combine("neu"));
        bed.Tick();
        bed.Tick();

        Assert.Null(moved.Error);
        Assert.False(Directory.Exists(bed.Default));
        Assert.Equal(0, estimates.Count);
        Assert.DoesNotContain(bed.Log, l => l == SetUpLine || l.StartsWith(SettingUpPrefix, StringComparison.Ordinal));
    }

    // Kein Schreiben ohne Handlung: der Dienst kennt den Weg zu config.json nicht (Quelltext) und lässt eine im Lauf liegen.
    [Fact]
    public void Dienst_schreibt_nie_config_json()
    {
        var root = Repository.Root();
        string[] files =
        [
            Path.Combine("src", "ClaudeCockpit.Core", "Archive", "ArchiveWorker.cs"),
            Path.Combine("src", "ClaudeCockpit.Core", "Archive", "ArchiveDefaultPlace.cs"),
            Path.Combine("src", "ClaudeCockpit.App", "Hosting", "ArchiveService.cs"),
        ];
        foreach (var rel in files)
        {
            var text = File.ReadAllText(Path.Combine(root, rel));
            foreach (var word in new[] { "ConfigStore", "SaveJsonValues", "ArchiveConfigEdit" })
                Assert.False(text.Contains(word, StringComparison.Ordinal), $"{rel} nennt {word}");
        }

        using var bed = Bed(_ => Plenty);
        var config = bed.Tmp.Combine("config.json");
        const string json = "{\"archive\":{\"enabled\":true}}";
        File.WriteAllText(config, json);
        var stamp = File.GetLastWriteTimeUtc(config);
        bed.Session("s1", "Konfigfisch");
        bed.Start();

        bed.Tick();

        Assert.True(File.Exists(Db(bed.Default)));
        Assert.Equal(json, File.ReadAllText(config));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(config));
    }

    // ── Hilfen ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Prüfbett ohne archive.folder (Standardort gilt), standardmäßig mit automatischem Standardort.</summary>
    private static WorkerBed Bed(Func<string, long?> defaultFree, bool autoDefault = true, CockpitConfig? config = null) =>
        new(config ?? CockpitConfig.Default, autoDefault: autoDefault, defaultFree: defaultFree);

    private static string Db(string folder) => Path.Combine(folder, ArchiveStore.DatabaseFileName);

    private static string Copy(string folder, string id) => Path.Combine(folder, "sessions", "C--P", id + ".jsonl");

    private static ArchiveRoom ExpectedRoom(WorkerBed bed, long free) =>
        new(ArchiveDefaultPlace.DriveOf(bed.Default), free,
            ArchiveDefaultPlace.Estimate(ArchiveDefaultPlace.ProjectsBytes(bed.Projects, CancellationToken.None)));

    // nie Pfade im Protokoll.
    private static void NoPaths(WorkerBed bed) =>
        Assert.DoesNotContain(bed.Log, l => l.Contains(bed.Tmp.Root, StringComparison.OrdinalIgnoreCase));

    /// <summary>Startet Run und wartet auf den ersten Stand (Startzeit gesetzt, Orte gerechnet).</summary>
    private static void StartAndWait(WorkerBed bed)
    {
        var published = new ManualResetEventSlim();
        void OnStatus(ArchiveStatus _) => published.Set();
        bed.Worker.StatusChanged += OnStatus;
        bed.Start();
        Assert.True(published.Wait(Patience), "kein erster Stand");
        bed.Worker.StatusChanged -= OnStatus;
    }

    /// <summary>Ein Lauf über die Uhr: vorrücken, dann mit einer Konfiguration ohne andere Archiv-Schlüssel wecken.</summary>
    private static void TickByClock(WorkerBed bed, TimeSpan advance, string theme)
    {
        using var done = new ManualResetEventSlim();
        bed.Worker.AfterTick = () => done.Set();
        bed.Clock.Advance(advance);
        bed.Worker.ApplyConfig(bed.Config with { Theme = theme });
        Assert.True(done.Wait(Patience), "kein Lauf über die Uhr");
        bed.Worker.AfterTick = null;
    }

    /// <summary>Übergibt eine Konfiguration und wartet, bis der Dienst sie übernommen und den Stand veröffentlicht hat.</summary>
    private static void ApplyAndWait(WorkerBed bed, CockpitConfig config)
    {
        var published = new ManualResetEventSlim();   // ohne Dispose: ein späterer Stand darf es noch setzen
        void OnStatus(ArchiveStatus _) => published.Set();
        bed.Worker.StatusChanged += OnStatus;
        bed.Worker.ApplyConfig(config);
        Assert.True(published.Wait(Patience), "kein Stand nach ApplyConfig");
        bed.Worker.StatusChanged -= OnStatus;
    }

    /// <summary>Zählt Aufrufe (Schätzung, freier Platz), thread-sicher.</summary>
    private sealed class Calls
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Hit() => Interlocked.Increment(ref _count);

        /// <summary>Zählt die Schätzungen des Workers; gezählt wird wirklich (Größe der Temp-Quelle).</summary>
        public static Calls Estimates(WorkerBed bed)
        {
            var calls = new Calls();
            bed.Worker.ProjectsBytes = (dir, ct) =>
            {
                calls.Hit();
                return ArchiveDefaultPlace.ProjectsBytes(dir, ct);
            };
            return calls;
        }
    }
}
