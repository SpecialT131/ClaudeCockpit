// ArchivePackerTests.cs – Zeiträume packen, gepacktes Archiv öffnen und ZipSource
// Stand: 2026-12-07
using System.IO.Compression;
using System.Security.Cryptography;
using ClaudeCockpit.Core.Archive;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchivePackerTests
{
    private static readonly DateOnly Today = new(2026, 11, 6);
    private static readonly IReadOnlySet<string> NoneRunning = new HashSet<string>();
    private const string S1 = "aaaaaaaa-0000-4000-8000-000000000001";
    private const string S2 = "aaaaaaaa-0000-4000-8000-000000000002";
    private const string S3 = "aaaaaaaa-0000-4000-8000-000000000003";

    [Fact]
    public void Vorschau_nennt_Sitzungen_und_Groesse()
    {
        using var bed = PackBed.WithThree();

        var p = bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning);

        Assert.Null(p.Refusal);
        Assert.Equal([S2], p.Sessions);
        Assert.Equal(new DateOnly(2026, 10, 10), p.From);
        Assert.Equal(new DateOnly(2026, 10, 20), p.To);
        var bytes = bed.Snapshot(S2).Values.Sum(b => (long)b.Length);   // Hauptdatei, Fassung, Ausgabe; ohne .cockpit-part
        Assert.Equal(bytes, p.Bytes);
        Assert.Equal(bytes * 32 / 100, p.EstimatedZipBytes);

        var all = bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Today, NoneRunning);
        Assert.Equal([S1, S2, S3], all.Sessions);                       // nach dem Tag der letzten Zeile
        var none = bed.Packer.Preview(new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), Today, NoneRunning);
        Assert.Equal("Im Zeitraum liegen keine Sitzungen.", none.Refusal?.Text);
        Assert.Empty(none.Sessions);
    }

    [Fact]
    public void Heute_und_laufende_Sitzungen_werden_nicht_gepackt()
    {
        using var bed = PackBed.WithThree();
        bed.AddSession("aaaaaaaa-0000-4000-8000-000000000004", "2026-11-06T12:00:00Z", "Heutefisch");
        bed.UpdateAll();

        var withToday = bed.Packer.Preview(new DateOnly(2026, 10, 1), Today, Today, NoneRunning);
        Assert.Equal("Der Zeitraum muss vor heute enden.", withToday.Refusal?.Text);
        Assert.Empty(withToday.Sessions);
        Assert.Equal("Der Zeitraum muss vor heute enden.",
            bed.Packer.Preview(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), Today, NoneRunning).Refusal?.Text);

        var running = bed.Packer.Preview(new DateOnly(2026, 10, 1), Today.AddDays(-1), Today, new HashSet<string> { S2 });
        Assert.Null(running.Refusal);
        Assert.Equal([S1, S3], running.Sessions);

        // Übernahme oder Index noch nicht fertig: Die letzte Zeile ist nicht sicher bekannt, die Sitzung bleibt.
        var main3 = $@"{PackBed.Project}\{S3}.jsonl";
        bed.Exec("INSERT INTO files(rel, size, mtime, versions, srclen) VALUES($a, $b, 1, 0, $c);",
            ("$a", main3), ("$b", new FileInfo(Path.Combine(bed.Root, main3)).Length), ("$c", 999_999L));
        var unfinished = bed.Packer.Preview(new DateOnly(2026, 10, 1), Today.AddDays(-1), Today, NoneRunning);
        Assert.Equal([S1, S2], unfinished.Sessions);
    }

    [Fact]
    public void Packen_erzeugt_geprueftes_Zip_und_entfernt_Rohkopien()
    {
        using var bed = PackBed.WithThree();
        var before = bed.Snapshot(S2);
        var others = bed.Snapshot(S1);
        var phases = new List<string>();

        var r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning),
            NoneRunning, CancellationToken.None, new Immediate<ArchiveProgress>(x => { if (!phases.Contains(x.Phase)) phases.Add(x.Phase); }));

        var zip = Path.Combine(bed.Folder, "gepackt", "archiv-2026-10-10_2026-10-20.zip");
        Assert.Equal(zip, r.ZipPath);
        Assert.False(r.Cancelled);
        Assert.Equal(1, r.Sessions);
        Assert.Equal(new FileInfo(zip).Length, r.ZipBytes);
        Assert.Equal([ArchivePacker.PackPhase, ArchivePacker.VerifyPhase, ArchivePacker.CleanupPhase], phases);
        using (var z = ZipFile.OpenRead(zip))
        {
            Assert.Equal(before.Keys.Select(k => k.Replace('\\', '/')).Order(), z.Entries.Select(e => e.FullName).Order());
            foreach (var e in z.Entries)
            {
                using var s = e.Open();
                using var m = new MemoryStream();
                s.CopyTo(m);
                Assert.Equal(before[e.FullName.Replace('/', '\\')], m.ToArray());
            }
        }
        Assert.Empty(Directory.GetFiles(Path.Combine(bed.Folder, "gepackt"), "*.part"));
        foreach (var rel in before.Keys) Assert.False(File.Exists(Path.Combine(bed.Root, rel)));
        Assert.False(Directory.Exists(Path.Combine(bed.Root, PackBed.Project, S2)));   // samt .cockpit-part
        foreach (var (rel, bytes) in others) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(bed.Root, rel)));
    }

    [Fact]
    public void Suche_findet_gepackte_Sitzungen_nicht_mehr()
    {
        using var bed = PackBed.WithThree();
        Assert.Single(bed.Search("Zweitfisch").Hits);

        bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning),
            NoneRunning, CancellationToken.None);

        Assert.Empty(bed.Search("Zweitfisch").Hits);
        Assert.Single(bed.Search("Erstfisch").Hits);
        Assert.Null(bed.Index.Session(S2));
        Assert.NotNull(bed.Index.Session(S1));
    }

    [Fact]
    public void Naechste_Uebernahme_holt_gepackte_Sitzung_nicht_zurueck()
    {
        using var bed = new PackBed();
        var projects = bed.Combine("claude", "projects");
        var main = Path.Combine(projects, PackBed.Project, S1 + ".jsonl");
        Directory.CreateDirectory(Path.Combine(projects, PackBed.Project, S1, "tool-results"));
        File.WriteAllText(main, PackBed.Lines("2026-10-15T12:00:00Z", "Erstfisch"));
        File.WriteAllText(Path.Combine(projects, PackBed.Project, S1, "tool-results", "a.txt"), "Ausgabe");
        var sync = new ArchiveSync(projects, new ArchiveLocations(bed.Folder, []), _ => null, TimeProvider.System);
        bed.ReleaseLock();
        var first = sync.Run(CancellationToken.None);
        bed.TakeLock();
        bed.Index.Update(first.Changed.Values.Single(), CancellationToken.None);
        bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Today, NoneRunning),
            NoneRunning, CancellationToken.None);
        bed.ReleaseLock();

        var again = sync.Run(CancellationToken.None);

        Assert.Equal(0, again.FilesCopied);
        Assert.False(File.Exists(Path.Combine(bed.Root, PackBed.Project, S1 + ".jsonl")));

        // Claude setzt die Sitzung fort: Sie gehört wieder ins laufende Archiv.
        File.AppendAllText(main, ArchiveTree.Text("Weiter", "2026-11-06T09:00:00Z") + "\n");
        File.SetLastWriteTimeUtc(main, File.GetLastWriteTimeUtc(main).AddMinutes(1));
        var resumed = sync.Run(CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(bed.Root, PackBed.Project, S1 + ".jsonl")));
        Assert.Contains($@"{PackBed.Project}\{S1}.jsonl", resumed.Changed.Values.Single());
    }

    [Fact]
    public void Geoeffnetes_Zip_findet_sie_wieder_mit_Familie()
    {
        using var bed = new PackBed();
        using (var family = ArchiveTree.Family()) bed.CopyTree(family.Root);
        bed.UpdateAll();
        var r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), Today, NoneRunning),
            NoneRunning, CancellationToken.None);
        Assert.Empty(bed.Search("Unten").Hits);

        using (var packed = PackedArchive.Open(r.ZipPath))
        {
            Assert.Equal("archiv-2026-11-01_2026-11-01.zip", packed.Name);
            Assert.Equal(new DateOnly(2026, 11, 1), packed.From);
            Assert.Equal(new DateOnly(2026, 11, 1), packed.To);
            Assert.True(File.Exists(r.ZipPath + ".index.db"));
            Assert.True(packed.Index.Completeness < 1);                 // Index fehlt noch: der Aufrufer baut ihn
            packed.Index.Rebuild(CancellationToken.None);
            Assert.Equal(1, packed.Index.Completeness);

            var hit = Assert.Single(packed.Index.Search(ArchiveQuery.Parse("Unten"), new ArchiveFilter(null, null, null), null).Hits);
            Assert.Equal($"{ArchiveTree.Session}/a3", hit.AgentKey);
            var view = packed.Index.OpenAgent(hit.AgentKey, ArchiveQuery.Parse("Unten"))!;
            Assert.Equal([$"{ArchiveTree.Session}/main", $"{ArchiveTree.Session}/a1", $"{ArchiveTree.Session}/a2", $"{ArchiveTree.Session}/a3"], view.Path.Select(a => a.Key));
            Assert.NotEmpty(view.Occurrences);
            var alpha = packed.Index.Session(ArchiveTree.Session)!.Agents.Single(a => a.Name == "alpha");
            Assert.Equal($"{ArchiveTree.Session}/main", alpha.CallerKey);
        }

        using var again = PackedArchive.Open(r.ZipPath);               // Index bleibt neben dem Zip
        Assert.Equal(1, again.Index.Completeness);
        Assert.Single(again.Index.Search(ArchiveQuery.Parse("Unten"), new ArchiveFilter(null, null, null), null).Hits);
        Assert.Null(PackedArchive.DatesOf("eigene-sammlung.zip").From);
        var dates = PackedArchive.DatesOf("archiv-2026-10-01_2026-10-31-3.zip");
        Assert.Equal(new DateOnly(2026, 10, 1), dates.From);
        Assert.Equal(new DateOnly(2026, 10, 31), dates.To);
    }

    [Fact]
    public void Abbruch_aendert_nichts()
    {
        using var bed = PackBed.WithThree();
        var before = bed.Snapshot(S2);
        var preview = bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning);

        foreach (var phase in new[] { ArchivePacker.PackPhase, ArchivePacker.VerifyPhase })
        {
            using var cts = new CancellationTokenSource();
            var r = bed.Packer.Pack(preview, NoneRunning, cts.Token, new Immediate<ArchiveProgress>(x => { if (x.Phase == phase) cts.Cancel(); }));
            Assert.True(r.Cancelled);
        }
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            Assert.True(bed.Packer.Pack(preview, NoneRunning, cancelled.Token).Cancelled);
        }

        var packed = Path.Combine(bed.Folder, "gepackt");
        Assert.True(!Directory.Exists(packed) || Directory.GetFiles(packed).Length == 0);
        foreach (var (rel, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(bed.Root, rel)));
        Assert.Single(bed.Search("Zweitfisch").Hits);
    }

    [Fact]
    public void Zu_wenig_Platz_verweigert_Packen()
    {
        using var bed = PackBed.WithThree();
        var from = new DateOnly(2026, 10, 1);
        var to = new DateOnly(2026, 10, 31);

        bed.Free = bed.Store.DatabaseBytes + ArchiveSpace.PauseBytes - 1;
        var low = bed.Packer.Preview(from, to, Today, NoneRunning);
        Assert.Equal("Zu wenig Platz: Für das Aufräumen des Index werden 2,1 GB gebraucht.", low.Refusal?.Text);
        Assert.Equal(3, low.Sessions.Count);                            // Vorschau nennt sie trotzdem
        Assert.Throws<ArgumentException>(() => bed.Packer.Pack(low, NoneRunning, CancellationToken.None));

        bed.Free = bed.Store.DatabaseBytes + ArchiveSpace.PauseBytes;
        var tight = bed.Packer.Preview(from, to, Today, NoneRunning);
        Assert.Null(tight.Refusal);
        // Platz schrumpft nach der Vorschau, das Zip drückte ihn unter die Reserve: Schreiben hält an, nichts ändert sich.
        bed.Free = ArchiveSpace.PauseBytes + 10;
        var before = bed.Snapshot(S1);
        Assert.Equal(ArchivePacker.SpaceError, Assert.Throws<IOException>(() => bed.Packer.Pack(tight, NoneRunning, CancellationToken.None)).Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(bed.Folder, "gepackt")));
        foreach (var (rel, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(bed.Root, rel)));
        bed.Free = null;                                               // unbekannt: kein Halt (wie die Übernahme)
        Assert.Null(bed.Packer.Preview(from, to, Today, NoneRunning).Refusal);
    }

    [Fact]
    public void Name_kollidiert_bekommt_Nachsatz()
    {
        using var bed = PackBed.WithThree();
        var dir = Directory.CreateDirectory(Path.Combine(bed.Folder, "gepackt")).FullName;
        File.WriteAllText(Path.Combine(dir, "archiv-2026-10-01_2026-10-15.zip"), "fremd");
        File.WriteAllText(Path.Combine(dir, "archiv-2026-10-01_2026-10-15-2.zip.index.db"), "alt");

        var r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 15), Today, NoneRunning),
            NoneRunning, CancellationToken.None);

        Assert.Equal(Path.Combine(dir, "archiv-2026-10-01_2026-10-15-3.zip"), r.ZipPath);
        Assert.Equal("fremd", File.ReadAllText(Path.Combine(dir, "archiv-2026-10-01_2026-10-15.zip")));
        Assert.Equal(2, r.Sessions);
    }

    [Fact]
    public void Grosser_Eintrag_kommt_ueber_eine_temporaere_Datei()
    {
        using var dir = new TempDir();
        var zip = dir.Combine("t.zip");
        var big = new byte[300_000];
        new Random(7).NextBytes(big);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("p/gross.jsonl").Open()) s.Write(big);
            using (var s = z.CreateEntry("p/klein.txt").Open()) s.Write("klein"u8);
            z.CreateEntry("p/ordner/");
            z.CreateEntry("../aussen.txt");
        }
        var temp = Directory.CreateDirectory(dir.Combine("tmp")).FullName;

        using (var src = new ZipSource(zip) { MaxMemoryBytes = 100_000, TempFolder = temp })
        {
            Assert.Equal([@"p\gross.jsonl", @"p\klein.txt"], src.Files(""));
            Assert.Equal([@"p\gross.jsonl"], src.Files("P/GR"));
            Assert.True(src.Exists(@"p\klein.txt"));
            Assert.False(src.Exists(@"..\aussen.txt"));
            Assert.Throws<ArgumentException>(() => src.Open(@"..\aussen.txt"));
            Assert.Throws<FileNotFoundException>(() => src.Open(@"p\fehlt.txt"));

            using (var a = src.Open(@"p\gross.jsonl"))
            using (var b = src.Open(@"p\gross.jsonl"))                 // zwischengespeichert: zweite Sicht, eigene Stelle
            {
                Assert.True(a.CanSeek);
                Assert.Single(Directory.GetFiles(temp));
                b.Seek(1000, SeekOrigin.Begin);
                Assert.Equal(SHA256.HashData(big), SHA256.HashData(a));
                Assert.Equal(big[1000], (byte)b.ReadByte());
            }
            using (var c = src.Open(@"p\klein.txt"))                   // Wechsel des Eintrags: die große Kopie bleibt
            {
                Assert.Equal("klein", new StreamReader(c).ReadToEnd());
                Assert.Single(Directory.GetFiles(temp));
            }
            using var d = src.Open(@"p\gross.jsonl");
            Assert.Single(Directory.GetFiles(temp));
            Assert.Equal(2, src.Loads);
            Assert.Equal(300_000, src.Length(@"p\gross.jsonl"));       // Länge ohne Entpacken
            Assert.Equal(-1, src.Length(@"p\fehlt.txt"));
        }
        Assert.Empty(Directory.GetFiles(temp));                         // Dispose räumt auf
    }

    [Fact]
    public void Jeder_Eintrag_wird_hoechstens_einmal_entpackt()
    {
        using var dir = new TempDir();
        var zip = dir.Combine("t.zip");
        var rnd = new Random(3);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var (name, size) in new[] { ("a1", 300_000), ("a2", 300_000), ("b", 40_000), ("c", 40_000), ("d", 40_000) })
            {
                var data = new byte[size];
                rnd.NextBytes(data);
                using var s = z.CreateEntry($"p/{name}").Open();
                s.Write(data);
            }
        var temp = Directory.CreateDirectory(dir.Combine("tmp")).FullName;
        using (var src = new ZipSource(zip) { MaxMemoryBytes = 100_000, MaxTempBytes = 700_000, TempFolder = temp })
        {
            foreach (var rel in new[] { "a1", "b", "a1", "c", "a1", "b", "a2", "a1", "c" })
                using (src.Open($@"p\{rel}")) { }
            Assert.Equal(4, src.Loads);                                 // a1, b, c, a2 je einmal
            Assert.Equal(2, Directory.GetFiles(temp).Length);
            using (src.Open(@"p\d")) { }                                // Speicher 100 000: d verdrängt b (am längsten unbenutzt)
            using (src.Open(@"p\c")) { }
            Assert.Equal(5, src.Loads);
            using (src.Open(@"p\b")) { }
            Assert.Equal(6, src.Loads);
        }
        using (var src = new ZipSource(zip) { MaxMemoryBytes = 100_000, MaxTempBytes = 400_000, TempFolder = temp })
        {
            using (src.Open(@"p\a1")) { }
            using (src.Open(@"p\a2")) { }                               // Temp-Grenze 400 000: a2 verdrängt a1
            Assert.Single(Directory.GetFiles(temp));
        }

        // Ein gepacktes Archiv: Neuaufbau, Strang mit Fundstellen, Rohzeilen und Zählung entpacken jede Datei einmal.
        using var bed = new PackBed();
        using (var family = ArchiveTree.Family()) bed.CopyTree(family.Root);
        bed.UpdateAll();
        var r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), Today, NoneRunning),
            NoneRunning, CancellationToken.None);
        using var packed = PackedArchive.Open(r.ZipPath, null);
        packed.Index.Rebuild(CancellationToken.None);
        var files = packed.Source.Files("").Count();
        Assert.True(packed.Source.Loads <= files, $"{packed.Source.Loads} > {files}");
        var loads = packed.Source.Loads;
        var q = ArchiveQuery.Parse("Auftrag");
        foreach (var hit in packed.Index.Search(q, new ArchiveFilter(null, null, null), null).Hits)
        {
            var view = packed.Index.OpenAgent(hit.AgentKey, q)!;
            packed.Index.CountOccurrences(hit.AgentKey, q);
            foreach (var item in view.Items) packed.Index.RawLines(hit.AgentKey, item.Id);
        }
        Assert.Equal(loads, packed.Source.Loads);
    }

    [Fact]
    public void Beschaedigter_Eintrag_laesst_nur_ihn_aus()
    {
        using var bed = PackBed.WithThree();
        var r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Today, NoneRunning),
            NoneRunning, CancellationToken.None);
        Damage(r.ZipPath, $"{PackBed.Project}/{S2}.jsonl");             // unbekanntes Verfahren 99 → InvalidDataException

        using var packed = PackedArchive.Open(r.ZipPath, null);
        Assert.IsAssignableFrom<IOException>(Assert.Throws<ArchiveEntryDamagedException>(
            () => packed.Source.Open($@"{PackBed.Project}\{S2}.jsonl")));
        packed.Index.Rebuild(CancellationToken.None);                  // wirft nicht

        var all = new ArchiveFilter(null, null, null);
        Assert.Single(packed.Index.Search(ArchiveQuery.Parse("Erstfisch"), all, null).Hits);
        Assert.Single(packed.Index.Search(ArchiveQuery.Parse("Drittfisch"), all, null).Hits);
        Assert.Empty(packed.Index.Search(ArchiveQuery.Parse("Gefunden: Zweitfisch"), all, null).Hits);
        Assert.True(packed.Index.Completeness < 1);                    // der fehlende Eintrag bleibt sichtbar
        packed.Index.OpenAgent($"{S2}/main", ArchiveQuery.Parse("Zweitfisch"));   // wirft nicht
    }

    [Fact]
    public void Temporaere_Kopie_braucht_Platz_ueber_der_Reserve()
    {
        using var dir = new TempDir();
        var zip = dir.Combine("t.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("p/gross").Open()) s.Write(new byte[300_000]);
            using (var s = z.CreateEntry("p/klein").Open()) s.Write("klein"u8);
        }
        var temp = Directory.CreateDirectory(dir.Combine("tmp")).FullName;
        using var src = new ZipSource(zip) { MaxMemoryBytes = 100_000, TempFolder = temp, FreeBytes = _ => ArchiveSpace.PauseBytes + 299_999 };

        var e = Assert.ThrowsAny<IOException>(() => src.Open(@"p\gross"));
        Assert.IsNotType<ArchiveEntryDamagedException>(e);
        Assert.Empty(Directory.GetFiles(temp));
        using var small = src.Open(@"p\klein");                         // im Speicher: keine Platzfrage
        Assert.Equal(5, small.Length);
    }

    [Fact]
    public void Nicht_loeschbare_Rohkopie_bleibt_gemeldet_und_kommt_nicht_zurueck()
    {
        using var bed = PackBed.WithThree();
        var main2 = Path.Combine(bed.Root, PackBed.Project, S2 + ".jsonl");
        PackResult r;
        using (new FileStream(main2, FileMode.Open, FileAccess.Read, FileShare.Read))   // ohne Delete-Freigabe (Editor, Scanner)
        {
            r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning),
                NoneRunning, CancellationToken.None);
            Assert.Equal(1, r.Leftovers);
            Assert.True(File.Exists(main2));
            Assert.Equal(1, bed.Packer.Recover());                      // weiter nicht löschbar
        }
        Assert.Equal(1, r.Sessions);
        Assert.Empty(bed.Search("Zweitfisch").Hits);
        bed.Index.Rebuild(CancellationToken.None);                      // „Index neu aufbauen“ holt sie nicht zurück
        Assert.Empty(bed.Search("Zweitfisch").Hits);
        Assert.Single(bed.Search("Erstfisch").Hits);
        Assert.Equal(ArchivePacker.EmptyRefusal, bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning).Refusal?.Text);

        var next = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 21), new DateOnly(2026, 10, 31), Today, NoneRunning),
            NoneRunning, CancellationToken.None);                       // nächstes Packen räumt den Rest weg
        Assert.Equal(0, next.Leftovers);
        Assert.False(Directory.Exists(Path.Combine(bed.Root, PackBed.Project, S2)));
        Assert.False(File.Exists(main2));
        Assert.Equal(0, bed.Packer.Recover());
    }

    [Fact]
    public void Absturz_nach_dem_Loeschen_hinterlaesst_kein_leeres_Zip()
    {
        using var bed = PackBed.WithThree();
        var preview = bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning);
        bed.Packer.StepHook = step => { if (step == "deleted") throw new IOException("Absturz"); };
        Assert.Throws<IOException>(() => bed.Packer.Pack(preview, NoneRunning, CancellationToken.None));
        bed.Packer.StepHook = null;
        Assert.Single(bed.Search("Zweitfisch").Hits);                   // RemoveSessions lief nicht
        Assert.Equal(ArchivePacker.EmptyRefusal,
            bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning).Refusal?.Text);
        var again = bed.Packer.Pack(preview, NoneRunning, CancellationToken.None);   // alte Vorschau: nichts mehr zu packen
        Assert.Equal(string.Empty, again.ZipPath);
        Assert.Equal(0, again.Sessions);
        Assert.Empty(bed.Search("Zweitfisch").Hits);                    // Wiederanlauf hat den Index aufgeräumt
        var stray = Path.Combine(bed.Folder, "gepackt", "archiv-2026-09-01_2026-09-30.zip.part");
        File.WriteAllText(stray, "halb");

        bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 21), new DateOnly(2026, 10, 31), Today, NoneRunning),
            NoneRunning, CancellationToken.None);

        Assert.False(File.Exists(stray));
        var zips = Directory.GetFiles(Path.Combine(bed.Folder, "gepackt"), "*.zip");
        Assert.Equal(2, zips.Length);
        foreach (var zip in zips)
            using (var z = ZipFile.OpenRead(zip)) Assert.NotEmpty(z.Entries);
    }

    [Fact]
    public void Absturz_nach_dem_Eintragen_wird_beim_naechsten_Packen_aufgeraeumt()
    {
        using var bed = PackBed.WithThree();
        var before = bed.Snapshot(S2);
        bed.Packer.StepHook = step => { if (step == "marked") throw new IOException("Absturz"); };
        Assert.Throws<IOException>(() => bed.Packer.Pack(
            bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning), NoneRunning, CancellationToken.None));
        bed.Packer.StepHook = null;
        foreach (var rel in before.Keys) Assert.True(File.Exists(Path.Combine(bed.Root, rel)));   // Rohkopien noch da
        Assert.Equal(ArchivePacker.EmptyRefusal,                        // nicht noch einmal packen
            bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 20), Today, new HashSet<string> { S1 }).Refusal?.Text);
        bed.Index.Rebuild(CancellationToken.None);
        Assert.Empty(bed.Search("Zweitfisch").Hits);

        Assert.Equal(0, bed.Packer.Recover());                          // Wiederanlauf (auch beim Start des Dienstes)

        foreach (var rel in before.Keys) Assert.False(File.Exists(Path.Combine(bed.Root, rel)));
        Assert.False(Directory.Exists(Path.Combine(bed.Root, PackBed.Project, S2)));
        Assert.Null(bed.Index.Session(S2));
        Assert.NotNull(bed.Index.Session(S1));
        Assert.Single(Directory.GetFiles(Path.Combine(bed.Folder, "gepackt"), "*.zip"));
    }

    [Fact]
    public void Packen_prueft_laufende_Sitzungen_neu()
    {
        using var bed = PackBed.WithThree();
        var preview = bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Today, NoneRunning);
        Assert.Equal(3, preview.Sessions.Count);

        var r = bed.Packer.Pack(preview, new HashSet<string> { S2 }, CancellationToken.None);

        Assert.Equal(2, r.Sessions);
        Assert.Single(bed.Search("Zweitfisch").Hits);
        Assert.True(File.Exists(Path.Combine(bed.Root, PackBed.Project, S2 + ".jsonl")));
        using var z = ZipFile.OpenRead(r.ZipPath);
        Assert.DoesNotContain(z.Entries, e => e.FullName.Contains(S2, StringComparison.Ordinal));
    }

    [Fact]
    public void Vacuum_nur_mit_Platz_am_Temp_Ordner()
    {
        foreach (var tempFree in new long?[] { 0, null })
        {
            using var bed = PackBed.WithThree();
            var rnd = new Random(5);
            var words = string.Join(' ', Enumerable.Range(0, 40_000).Select(_ => new string(Enumerable.Range(0, 8).Select(_ => (char)('a' + rnd.Next(26))).ToArray())));
            File.WriteAllText(Path.Combine(bed.Root, PackBed.Project, S2, "tool-results", "gross.txt"), words);
            bed.UpdateAll();
            bed.Index.TempFreeBytes = _ => tempFree;

            bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 10), new DateOnly(2026, 10, 20), Today, NoneRunning),
                NoneRunning, CancellationToken.None);

            using var cmd = bed.Store.Connection.CreateCommand();
            cmd.CommandText = "PRAGMA freelist_count;";
            var free = (long)cmd.ExecuteScalar()!;
            if (tempFree == 0) Assert.True(free > 0, "ohne VACUUM bleiben freie Seiten");
            else Assert.Equal(0, free);
        }
    }

    [Fact]
    public void Zip_in_Claudes_Ordner_wird_abgelehnt()
    {
        using var bed = PackBed.WithThree();
        var r = bed.Packer.Pack(bed.Packer.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Today, NoneRunning),
            NoneRunning, CancellationToken.None);
        var claude = bed.Combine("claude");
        var inside = Path.Combine(claude, "projects", "x", "archiv.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(inside)!);
        File.Copy(r.ZipPath, inside);

        var e = Assert.Throws<ArchiveRefusalException>(() => PackedArchive.Open(inside, claude));
        Assert.Equal(PackedArchive.UnderClaudeError, e.Message);
        Assert.False(File.Exists(inside + PackedArchive.IndexSuffix));
        using (PackedArchive.Open(r.ZipPath, claude)) { }               // außerhalb: geht
    }

    // Setzt das Verfahren eines Eintrags im lokalen Kopf und im zentralen Verzeichnis auf 99 (unbekannt).
    private static void Damage(string zip, string entryName)
    {
        var bytes = File.ReadAllBytes(zip);
        var name = System.Text.Encoding.UTF8.GetBytes(entryName);
        var hits = 0;
        for (var i = 0; i + 46 + name.Length <= bytes.Length; i++)
        {
            if (bytes[i] != 0x50 || bytes[i + 1] != 0x4B) continue;
            if (bytes[i + 2] == 3 && bytes[i + 3] == 4 && BitConverter.ToUInt16(bytes, i + 26) == name.Length
                && bytes.AsSpan(i + 30, name.Length).SequenceEqual(name))
            {
                bytes[i + 8] = 99;
                bytes[i + 9] = 0;
                hits++;
            }
            if (bytes[i + 2] == 1 && bytes[i + 3] == 2 && BitConverter.ToUInt16(bytes, i + 28) == name.Length
                && bytes.AsSpan(i + 46, name.Length).SequenceEqual(name))
            {
                bytes[i + 10] = 99;
                bytes[i + 11] = 0;
                hits++;
            }
        }
        Assert.Equal(2, hits);
        File.WriteAllBytes(zip, bytes);
    }

    private sealed class Immediate<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

/// <summary>Ablageort mit gehaltener Sperre, Datenbank, Index und Packer; Rohkopien unter <see cref="Root"/>.</summary>
internal sealed class PackBed : IDisposable
{
    public const string Project = "C--Projekte-Demo";
    private readonly TempDir _dir = new();
    private ArchiveLock? _lock;

    public PackBed()
    {
        Folder = _dir.Combine("ort");
        TakeLock();
        Store = ArchiveStore.Open(Folder);
        Index = new ArchiveIndex(Store, new DirectorySource(Store.SessionsRoot));
        Packer = new ArchivePacker(Store, Index, _ => Free);
    }

    public string Folder { get; }
    public string Root => Store.SessionsRoot;
    public ArchiveStore Store { get; }
    public ArchiveIndex Index { get; }
    public ArchivePacker Packer { get; }
    public long? Free { get; set; } = 1L << 40;

    public static PackBed WithThree()
    {
        var bed = new PackBed();
        bed.AddSession("aaaaaaaa-0000-4000-8000-000000000001", "2026-10-05T12:00:00Z", "Erstfisch");
        bed.AddSession("aaaaaaaa-0000-4000-8000-000000000002", "2026-10-15T12:00:00Z", "Zweitfisch");
        bed.AddSession("aaaaaaaa-0000-4000-8000-000000000003", "2026-10-25T12:00:00Z", "Drittfisch");
        bed.UpdateAll();
        return bed;
    }

    public static string Lines(string last, string word) =>
        ArchiveTree.User($"Bitte {word} suchen", last.Replace("12:00:00", "11:59:00")) + "\n" +
        ArchiveTree.Text($"Gefunden: {word}", last) + "\n";

    /// <summary>Hauptprotokoll, frühere Fassung, ausgelagerte Ausgabe und eine halbe Kopie (.cockpit-part).</summary>
    public void AddSession(string id, string last, string word)
    {
        Write($@"{Project}\{id}.jsonl", Lines(last, word));
        Write($@"{Project}\{id}.fassung-20261001-080000.jsonl", ArchiveTree.User("Früher am Anfang", "2026-10-01T08:00:00Z") + "\n");
        Write($@"{Project}\{id}\tool-results\b{id[^1]}.txt", $"Ausgabe zu {word}");
        Write($@"{Project}\{id}\tool-results\halb.txt{ArchiveSync.PartSuffix}", "halb");
    }

    public void CopyTree(string from)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(Root, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest);
        }
    }

    public string Combine(params string[] parts) => _dir.Combine(parts);

    public void UpdateAll() => Index.Update(new DirectorySource(Root).Files("").ToList(), CancellationToken.None);

    public SearchPage Search(string q) => Index.Search(ArchiveQuery.Parse(q), new ArchiveFilter(null, null, null), null);

    /// <summary>Rohkopien einer Sitzung (relativer Pfad → Inhalt), ohne halbe Kopien.</summary>
    public Dictionary<string, byte[]> Snapshot(string id) =>
        new DirectorySource(Root).Files($@"{Project}\{id}").ToDictionary(r => r, r => File.ReadAllBytes(Path.Combine(Root, r)));

    public void Exec(string sql, params (string Name, object Value)[] args)
    {
        using var cmd = Store.Connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    public void ReleaseLock()
    {
        _lock?.Dispose();
        _lock = null;
    }

    public void TakeLock() => _lock = ArchiveLock.TryAcquire(Folder) ?? throw new InvalidOperationException("Ort belegt.");

    public void Dispose()
    {
        Index.Dispose();
        Store.Dispose();
        ReleaseLock();
        _dir.Dispose();
    }

    private void Write(string rel, string content)
    {
        var path = Path.Combine(Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
