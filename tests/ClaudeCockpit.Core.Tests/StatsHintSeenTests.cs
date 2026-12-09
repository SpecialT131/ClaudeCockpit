// StatsHintSeenTests.cs – Tests der Liste gesehener Hinweise
// Zweck: Markieren, Neuladen, Hides, Aufstieg, Kappung, defekte/leere/große/neuere Dateien, gesperrte und schreibgeschützte Datei,
//        gleichzeitiges Lesen, Wartezeiten beim Lesen, Nachlesen einer nur gesperrten Liste (Refresh). Nur Temp-Ordner.
// Stand: 2026-12-01
using System.Text;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintSeenTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cockpit-seen-" + Guid.NewGuid().ToString("N"));
    private static readonly DateOnly Today = new(2026, 12, 1);

    private string SeenFile => StatsPaths.SeenPath(StatsPaths.ForTesting(_dir));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                foreach (var f in Directory.GetFiles(_dir)) File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(_dir, true);
            }
        }
        catch (IOException) { }
    }

    private static HintItem Item(string key, string level = "info", string subject = "S", string? name = null) =>
        new(key, "dir1", "H7", level, "instr", subject, name, null, Today, null, 10, null, null, null, null, null, false, null, 0, null);

    private static (HintItem, string) Shown(string key, string level) => (Item(key, level), level);

    private static string? Cwd(HintItem i) => "C:\\work";

    [Fact]
    public void SeenPath_LiegtNebenDerDatenbank()
    {
        Assert.Equal(Path.Combine(_dir, "hints-seen.json"), SeenFile);
    }

    [Fact]
    public void Fehlt_DieDatei_IstSieOkUndLeer()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Ok, seen.State);
        Assert.Empty(seen.Entries);
    }

    [Fact]
    public void Mark_LegtOrdnerAnUndLaedtNeu()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        var again = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Ok, again.State);
        var e = Assert.Single(again.Entries);
        Assert.Equal(new HintSeenEntry("a", "dir1", "C:\\work", "instr", "S", null, "H7", "info", Today), e);
        Assert.False(File.Exists(SeenFile + ".defekt"));
        Assert.Equal((byte)'{', File.ReadAllBytes(SeenFile)[0]);   // kein BOM
    }

    [Theory]
    [InlineData("info", "info", true)]
    [InlineData("info", "warn", false)]
    [InlineData("warn", "info", true)]
    [InlineData("warn", "warn", true)]
    public void Hides_VierPaare(string seenLevel, string level, bool hidden)
    {
        var entry = new HintSeenEntry("k", "d", null, "t", "s", null, "H7", seenLevel, Today);
        Assert.Equal(hidden, StatsHintSeen.Hides(entry, level));
        Assert.False(StatsHintSeen.Hides(null, level));
    }

    [Fact]
    public void Aufstieg_NachGesehenInfo_BleibtWarnungSichtbarUndNachWarnungWeg()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info")], Cwd, Today);
        var entry = seen.Entries.Single();
        Assert.False(StatsHintSeen.Hides(entry, "warn"));
        seen.Mark([Shown("a", "warn")], Cwd, Today.AddDays(1));
        entry = seen.Entries.Single();
        Assert.Equal("warn", entry.Level);
        Assert.True(StatsHintSeen.Hides(entry, "warn"));
        Assert.True(StatsHintSeen.Hides(entry, "info"));
    }

    [Fact]
    public void Aufstieg_ZwischenAnzeigeUndKlick_TraegtDieGezeigteStufeEin()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([(Item("a", "warn"), "info")], Cwd, Today));
        var entry = seen.Entries.Single();
        Assert.Equal("info", entry.Level);
        Assert.False(StatsHintSeen.Hides(entry, "warn"));   // die Meldung bleibt sichtbar
    }

    [Fact]
    public void NiedrigereOderGleicheStufe_LaesstHoehereStufeUndDatumStehen()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "warn"), Shown("b", "info")], Cwd, Today);
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today.AddDays(5)));
        Assert.True(seen.Mark([Shown("a", "warn")], Cwd, Today.AddDays(6)));
        var a = seen.Entries.Single(e => e.Key == "a");
        Assert.Equal("warn", a.Level);
        Assert.Equal(Today, a.At);
    }

    [Fact]
    public void ErsetzterEintrag_StehtAmEnde()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info"), Shown("b", "info")], Cwd, Today);
        seen.Mark([Shown("a", "warn")], Cwd, Today.AddDays(1));
        Assert.Equal(["b", "a"], seen.Entries.Select(e => e.Key));
        Assert.Equal(["b", "a"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
    }

    [Fact]
    public void GleicherSchluesselMehrfach_HoechsteStufeGilt()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info"), Shown("a", "warn"), Shown("a", "info")], Cwd, Today);
        Assert.Equal("warn", seen.Entries.Single().Level);
    }

    [Fact]
    public void Wiederkehr_NachWegfall_BleibtGesehen()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info")], Cwd, Today);
        var later = StatsHintSeen.Load(SeenFile);   // die Meldung war zwischendurch weg; der Eintrag bleibt
        Assert.True(StatsHintSeen.Hides(later.Entries.Single(e => e.Key == "a"), "info"));
    }

    [Fact]
    public void Restore_LoeschtEintraege_UnbekannterSchluesselSchreibtNichts()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info"), Shown("b", "info")], Cwd, Today);
        var before = File.ReadAllBytes(SeenFile);
        var stamp = File.GetLastWriteTimeUtc(SeenFile);
        Assert.True(seen.Restore(["zzz"]));
        Assert.Equal(before, File.ReadAllBytes(SeenFile));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(SeenFile));
        Assert.True(seen.Restore(["a"]));
        Assert.Equal(["b"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
    }

    [Fact]
    public void Kappung_5001Eintrag_LaesstDenAeltestenWeg_BeiGleichstandDenVorderen()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        var items = Enumerable.Range(0, 5000).Select(i => Shown("k" + i, "info")).ToList();
        Assert.True(seen.Mark(items, Cwd, Today));
        Assert.Equal(5000, seen.Entries.Count);
        Assert.True(seen.Mark([Shown("neu", "info")], Cwd, Today.AddDays(1)));
        Assert.Equal(5000, seen.Entries.Count);
        Assert.DoesNotContain(seen.Entries, e => e.Key == "k0");
        Assert.Contains(seen.Entries, e => e.Key == "k1");
        Assert.Equal("neu", seen.Entries[^1].Key);
        Assert.Equal(5000, StatsHintSeen.Load(SeenFile).Entries.Count);
    }

    [Fact]
    public void Kappung_NimmtDieAeltestenNachDatum()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("alt", "info")], Cwd, Today.AddDays(-10));
        seen.Mark(Enumerable.Range(0, 5000).Select(i => Shown("k" + i, "info")).ToList(), Cwd, Today);
        Assert.DoesNotContain(seen.Entries, e => e.Key == "alt");
        Assert.Equal(5000, seen.Entries.Count);
    }

    [Fact]
    public void ZuLangerEintrag_WirdNichtAngenommen()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([(Item("a", "info", subject: new string('x', 4097)), "info"), Shown("b", "info")], Cwd, Today));
        Assert.Equal(["b"], seen.Entries.Select(e => e.Key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("kein json")]
    [InlineData("[]")]
    [InlineData("{\"entries\":[]}")]
    [InlineData("{\"version\":\"1\",\"entries\":[]}")]
    [InlineData("{\"version\":1}")]
    public void Defekt_WirdBeiseiteGelegtUndIstUnreadable(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, content);
        File.WriteAllText(SeenFile + ".defekt", "alt");   // belegt → überschrieben
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Unreadable, seen.State);
        Assert.Empty(seen.Entries);
        Assert.False(File.Exists(SeenFile));
        Assert.Equal(content, File.ReadAllText(SeenFile + ".defekt"));
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.Ok, seen.State);
    }

    [Fact]
    public void ZuGrosseDatei_IstDefekt()
    {
        Directory.CreateDirectory(_dir);
        using (var f = new FileStream(SeenFile, FileMode.Create)) f.SetLength(8 * 1024 * 1024 + 1);
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Unreadable, seen.State);
        Assert.True(File.Exists(SeenFile + ".defekt"));
    }

    [Fact]
    public void Defekt_BeiseitelegenMisslingt_BleibtUnreadableUndWirdBeimSpeichernErsetzt()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, "kaputt");
        Directory.CreateDirectory(SeenFile + ".defekt");   // Ziel ist ein Ordner: Verschieben misslingt
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Unreadable, seen.State);
        Assert.True(File.Exists(SeenFile));
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        Assert.Single(StatsHintSeen.Load(SeenFile).Entries);
    }

    [Fact]
    public void KaputteEinzeleintraege_WerdenUebergangen()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, """
            {"version":1,"entries":[
              {"key":"ok","dir":"d","topic":"t","subject":"s","rule":"H7","level":"warn","at":"2026-11-30"},
              {"dir":"d","level":"warn","at":"2026-11-30"},
              {"key":"x","level":"fatal","at":"2026-11-30"},
              {"key":"y","level":"info","at":"gestern"},
              {"key":"LANG","level":"info","at":"2026-11-30"},
              5]}
            """.Replace("LANG", new string('k', 4097), StringComparison.Ordinal));
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Ok, seen.State);
        Assert.Equal("ok", Assert.Single(seen.Entries).Key);
    }

    [Theory]
    [InlineData("2")]
    [InlineData("0")]
    [InlineData("1.5")]
    public void NeuereFassung_NurLesen_DateiBytegleich(string version)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, "{\"version\":" + version + ",\"entries\":[{\"key\":\"a\",\"level\":\"info\",\"at\":\"2026-11-30\"}]}");
        var before = File.ReadAllBytes(SeenFile);
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Newer, seen.State);
        Assert.Equal("a", Assert.Single(seen.Entries).Key);   // verstandene Einträge gelten weiter
        Assert.False(seen.Mark([Shown("a", "info")], Cwd, Today));
        Assert.False(seen.Restore(["a"]));
        Assert.Equal(HintSeenState.Newer, seen.State);
        Assert.Equal(before, File.ReadAllBytes(SeenFile));
        Assert.False(File.Exists(SeenFile + ".defekt"));
    }

    [Theory]
    [InlineData("{\"version\":2}")]
    [InlineData("{\"version\":2,\"entries\":{\"a\":1}}")]
    [InlineData("{\"entries\":\"x\",\"version\":3}")]
    public void NeuereFassungMitAndererForm_WirdNichtBeiseiteGelegt(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, content);
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal(HintSeenState.Newer, seen.State);
        Assert.Empty(seen.Entries);
        Assert.False(seen.Mark([Shown("a", "info")], Cwd, Today));
        Assert.Equal(content, File.ReadAllText(SeenFile));
        Assert.False(File.Exists(SeenFile + ".defekt"));
    }

    [Fact]
    public void NeuereFassung_VerstandeneEintraegeGeltenWeiter()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, "{\"version\":2,\"entries\":[{\"key\":\"a\",\"level\":\"warn\",\"at\":\"2026-11-30\",\"neu\":1},{\"key\":\"b\",\"level\":\"anders\",\"at\":\"2026-11-30\"}]}");
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.Equal((HintSeenState.Newer, "a"), (seen.State, Assert.Single(seen.Entries).Key));   // gesehene Meldungen bleiben ausgeblendet
        Assert.False(seen.Restore(["a"]));
        Assert.Single(seen.Entries);
    }

    [Fact]
    public void VonAussenGeaendert_MarkUndRestoreBehaltenDieAenderung()
    {
        var one = StatsHintSeen.Load(SeenFile);
        Assert.True(one.Mark([Shown("a", "info")], Cwd, Today));
        var two = StatsHintSeen.Load(SeenFile);
        Assert.True(two.Mark([Shown("b", "warn")], Cwd, Today));
        Assert.True(one.Mark([Shown("c", "info")], Cwd, Today));
        Assert.Equal(["a", "b", "c"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
        Assert.True(two.Restore(["b"]));
        Assert.Equal(["a", "c"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
        Assert.Equal(["a", "c"], two.Entries.Select(e => e.Key));
    }

    [Fact]
    public void VonAussenAufNeuereFassungGewechselt_WirdNieUeberschrieben()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        const string newer = "{\"version\":2,\"entries\":[]}";
        File.WriteAllText(SeenFile, newer);
        Assert.False(seen.Mark([Shown("b", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.Newer, seen.State);
        Assert.False(seen.Restore(["a"]));
        Assert.Equal(newer, File.ReadAllText(SeenFile));
    }

    [Fact]
    public void SeitDemLadenDefektOderVerschwunden_BehaeltDieBekannteListe()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        File.WriteAllText(SeenFile, "kaputt");
        Assert.True(seen.Mark([Shown("b", "info")], Cwd, Today));
        Assert.Equal((HintSeenState.Ok, "kaputt"), (seen.State, File.ReadAllText(SeenFile + ".defekt")));
        Assert.Equal(["a", "b"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
        File.Delete(SeenFile);
        Assert.True(seen.Mark([Shown("c", "info")], Cwd, Today));
        Assert.Equal(["a", "b", "c"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
    }

    [Fact]
    public void SeitDemLadenGesperrt_SpeichertNicht_UndBehaeltDieListe()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        var before = File.ReadAllBytes(SeenFile);
        using (new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(seen.Mark([Shown("b", "info")], Cwd, Today));
            Assert.Equal((HintSeenState.SaveFailed, "a"), (seen.State, Assert.Single(seen.Entries).Key));
        }
        Assert.Equal(before, File.ReadAllBytes(SeenFile));
        Assert.True(seen.Mark([Shown("b", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.Ok, seen.State);
    }

    [Fact]
    public void Unreadable_BleibtBisZumNaechstenGelungenenSpeichern()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, "kaputt");
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Restore(["gibt es nicht"]));   // nichts zu speichern
        Assert.Equal(HintSeenState.Unreadable, seen.State);
        Assert.True(seen.Mark([Shown("a", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.Ok, seen.State);
    }

    [Fact]
    public void Schreibgeschuetzt_MarkIstFalse_SaveFailed_EintraegeUnveraendert_DanachOk()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info")], Cwd, Today);
        File.SetAttributes(SeenFile, FileAttributes.ReadOnly);
        Assert.False(seen.Mark([Shown("b", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.SaveFailed, seen.State);
        Assert.Equal(["a"], seen.Entries.Select(e => e.Key));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        File.SetAttributes(SeenFile, FileAttributes.Normal);
        Assert.True(seen.Mark([Shown("b", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.Ok, seen.State);
        Assert.Equal(["a", "b"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
    }

    [Fact]
    public void Gesperrt_LoadIstUnreadableOhneBeiseitelegen_SpeichertNichtBisFreigegeben()
    {
        var first = StatsHintSeen.Load(SeenFile);
        first.Mark([Shown("a", "info")], Cwd, Today);
        var before = File.ReadAllBytes(SeenFile);
        StatsHintSeen locked;
        using (new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            locked = StatsHintSeen.Load(SeenFile);
            Assert.Equal(HintSeenState.Unreadable, locked.State);
            Assert.Empty(locked.Entries);
            Assert.False(File.Exists(SeenFile + ".defekt"));
            Assert.False(locked.Mark([Shown("b", "info")], Cwd, Today));
            Assert.Equal(HintSeenState.SaveFailed, locked.State);
        }
        Assert.Equal(before, File.ReadAllBytes(SeenFile));
        Assert.True(locked.Mark([Shown("b", "info")], Cwd, Today));   // liest zuerst erneut, a geht nicht verloren
        Assert.Equal(HintSeenState.Ok, locked.State);
        Assert.Equal(["a", "b"], StatsHintSeen.Load(SeenFile).Entries.Select(e => e.Key));
    }

    [Fact]
    public void Gesperrt_beim_Laden_Refresh_liest_nach_bis_die_Liste_bekannt_ist()
    {
        StatsHintSeen.Load(SeenFile).Mark([Shown("a", "info")], Cwd, Today);
        StatsHintSeen locked;
        using (new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            locked = StatsHintSeen.Load(SeenFile, _ => { });
            Assert.False(locked.Known);
            locked.Refresh();
            Assert.False(locked.Known);
            Assert.Equal(HintSeenState.Unreadable, locked.State);
            Assert.Empty(locked.Entries);
        }
        locked.Refresh();
        Assert.True(locked.Known);
        Assert.Equal(HintSeenState.Ok, locked.State);
        Assert.Equal("a", Assert.Single(locked.Entries).Key);
        Assert.False(File.Exists(SeenFile + ".defekt"));
        // bekannt: Refresh liest nicht mehr (das tut erst wieder eine Handlung)
        StatsHintSeen.Load(SeenFile).Mark([Shown("b", "info")], Cwd, Today);
        locked.Refresh();
        Assert.Single(locked.Entries);
    }

    [Fact]
    public void Refresh_nach_gesperrt_nimmt_auch_fehlend_defekt_und_neuer_an()
    {
        Directory.CreateDirectory(_dir);
        foreach (var (content, state) in new (string?, HintSeenState)[]
                 { (null, HintSeenState.Ok), ("kein json", HintSeenState.Unreadable), ("{\"version\":2}", HintSeenState.Newer) })
        {
            File.WriteAllText(SeenFile, content ?? "x");
            StatsHintSeen locked;
            using (new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) locked = StatsHintSeen.Load(SeenFile, _ => { });
            if (content is null) File.Delete(SeenFile);
            locked.Refresh();
            Assert.True(locked.Known);
            Assert.Equal(state, locked.State);
        }
    }

    [Fact]
    public void Load_ohne_Sperre_kennt_die_Liste()
    {
        Assert.True(StatsHintSeen.Load(SeenFile).Known);   // keine Datei
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, "kein json");
        Assert.True(StatsHintSeen.Load(SeenFile).Known);   // defekt: beiseite, die Liste beginnt leer
    }

    [Fact]
    public void Gesperrt_wartet_20_mal_25_ms_und_liest_sobald_frei()
    {
        StatsHintSeen.Load(SeenFile).Mark([Shown("a", "info")], Cwd, Today);
        var waits = new List<int>();
        using var hold = new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Equal(HintSeenState.Unreadable, StatsHintSeen.Load(SeenFile, waits.Add).State);
        Assert.Equal(Enumerable.Repeat(25, 20), waits);

        waits.Clear();
        var seen = StatsHintSeen.Load(SeenFile, ms =>
        {
            waits.Add(ms);
            if (waits.Count == 20) hold.Dispose();
        });
        Assert.Equal(HintSeenState.Ok, seen.State);
        Assert.Single(seen.Entries);
    }

    [Fact]
    public void Fehlend_wartet_4_mal_solange_ein_Schreiber_ersetzt_bis_20_mal()
    {
        StatsHintSeen.Load(SeenFile).Mark([Shown("a", "info")], Cwd, Today);
        var tmp = SeenFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.Move(SeenFile, tmp);
        var waits = 0;
        var seen = StatsHintSeen.Load(SeenFile, _ =>
        {
            if (++waits == 12) File.Move(tmp, SeenFile);   // der Schreiber ist fertig
        });
        Assert.Equal(HintSeenState.Ok, seen.State);
        Assert.Single(seen.Entries);
        Assert.Equal(12, waits);

        File.Move(SeenFile, tmp);
        waits = 0;
        seen = StatsHintSeen.Load(SeenFile, _ => waits++);   // nur ein Rest nach einem Absturz
        Assert.Equal((HintSeenState.Ok, 0, 20), (seen.State, seen.Entries.Count, waits));

        File.Delete(tmp);
        waits = 0;
        seen = StatsHintSeen.Load(SeenFile, _ => waits++);
        Assert.Equal((HintSeenState.Ok, 0, 4), (seen.State, seen.Entries.Count, waits));
    }

    [Fact]
    public void OffenerLeser_MitReadWriteDelete_StoertDasSpeichernNicht()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark([Shown("a", "info")], Cwd, Today);
        using var reader = new FileStream(SeenFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Assert.True(seen.Mark([Shown("b", "info")], Cwd, Today));
        Assert.Equal(HintSeenState.Ok, seen.State);
        Assert.Equal(2, StatsHintSeen.Load(SeenFile).Entries.Count);
    }

    [Fact]
    public async Task LoadWaehrendSchreibens_LiefertAltenOderNeuenStand_NieEinenHalben()
    {
        var seen = StatsHintSeen.Load(SeenFile);
        seen.Mark(Enumerable.Range(0, 200).Select(i => Shown("k" + i, "info")).ToList(), Cwd, Today);
        using var stop = new CancellationTokenSource();
        var bad = new System.Collections.Concurrent.ConcurrentBag<(HintSeenState State, int Entries)>();
        var reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                var s = StatsHintSeen.Load(SeenFile);
                if (s.State != HintSeenState.Ok || s.Entries.Count < 200) bad.Add((s.State, s.Entries.Count));
            }
        });
        for (var i = 0; i < 40; i++)
            Assert.True(seen.Mark([Shown("n" + i, "info")], Cwd, Today));
        await stop.CancelAsync();
        await reader;
        Assert.Empty(bad);
        Assert.False(File.Exists(SeenFile + ".defekt"));
    }
}
