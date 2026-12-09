// StatsHintBuilderTests.cs – Tests des Baus der Meldungen
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Text;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintBuilderTests : IDisposable
{
    private const string P1 = "F--Proj";
    private const string P2 = "F--Andere";
    private const string Opus = "claude-opus-5-5";
    private const string V = "2.1.332";
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly D0 = new(2026, 11, 20);
    private static readonly DateOnly Recent = D0.AddDays(-40);
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly IReadOnlyList<CatalogModel> Catalog = [new(Opus, "Claude Opus 5.5", 1_000_000, [])];

    private readonly TempDir _tmp = new();
    private readonly string _cwd;
    private readonly string _cwd2;
    private readonly string _root;
    private int _pauses;
    private bool _pauseResult = true;
    private readonly StatsHintDisk _disk;

    public StatsHintBuilderTests()
    {
        _cwd = Dir("proj");
        _cwd2 = Dir("andere");
        _root = Dir("claude");
        _disk = new StatsHintDisk(() => { _pauses++; return _pauseResult; });
    }

    public void Dispose() => _tmp.Dispose();

    // ---- Helfer --------------------------------------------------------------------------------------------------------------

    private string Dir(params string[] parts)
    {
        var d = _tmp.Combine(parts);
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>Schreibt eine Datei; Änderungszeit ein Tag vor der Beobachtung (also „unverändert“), außer genannt.</summary>
    private static string Put(string path, string text = "x", DateTimeOffset? changed = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, (changed ?? T0.AddDays(-1)).UtcDateTime);
        return path;
    }

    private static string Text(int lines) => string.Join('\n', Enumerable.Repeat("x", lines));

    private static HintFile Doc(string path, int chars = 10, int lines = 1, string type = "Project") => new(path, type, chars, lines, false, null);

    private static HintFile Memory(string path, HintNumbers? numbers) => new(path, "AutoMem", 30_000, 201, true, numbers);

    private static HintStandFact Stand(HintStand stand, string dir = P1, DateTimeOffset? at = null, string? version = V, string? model = Opus,
        long ctx = 0) => new(dir, stand.Kind, "s1", at ?? T0, new HintStandData(version, stand).ToJson(), model, ctx);

    private static HintStand Instr(params HintFile[] files) => new("instructions", files, 0, 0, [], 0);

    private static HintStand Skills(int total, int bare, params string[] names) => new("skills", [], total, bare, names, 0);

    private static HintStand Agents(long tokens, int total = 8, int count = 7) => new("agents", [], total, count, [], tokens);

    private static HintCount Seen(string rule, string subject, string dir = P1, DateTimeOffset? at = null, HintNumbers? numbers = null) =>
        new(dir, rule, subject, [new HintDay(null, 61), new HintDay(D0, 3)], D0, rule == "H15" ? null : at ?? T0, numbers);

    private HintFacts Facts(IReadOnlyList<HintStandFact>? stands = null, IReadOnlyList<HintCount>? counts = null,
        IReadOnlyList<HintProject>? projects = null) =>
        new(Recent, projects ?? [new HintProject(P1, _cwd), new HintProject(P2, _cwd2)], counts ?? [], stands ?? []);

    private HintReport? Build(HintFacts facts, IReadOnlyList<CatalogModel>? catalog = null, TimeZoneInfo? zone = null, string? root = null) =>
        StatsHintBuilder.Build(facts, _disk, catalog ?? Catalog, root ?? _root, zone ?? Utc);

    private IReadOnlyList<HintItem> Items(params HintStandFact[] stands) => Build(Facts(stands))!.Items;

    private IReadOnlyList<HintItem> Items(params HintCount[] counts) => Build(Facts(counts: counts))!.Items;

    // ---- Schlüssel -----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("F--Proj", "instr", "c:/Wörk/claude.md", "F--PROJ\u001finstr\u001fC:\\WÖRK\\CLAUDE.MD")]
    [InlineData("", "skill-file", "C:\\x\\SKILL.md", "\u001fskill-file\u001fC:\\X\\SKILL.MD")]
    [InlineData("f--p", "memory", "a/b", "F--P\u001fmemory\u001fA\\B")]
    [InlineData("f--p", "nested", "a/b", "F--P\u001fnested\u001fA\\B")]
    [InlineData("f--p", "read", "a/b", "F--P\u001fread\u001fA\\B")]
    [InlineData("f--p", "hook", "SessionStart\u001fa/B", "F--P\u001fhook\u001fSessionStart\u001fa/B")]   // kein Pfad: wie im Speicher ungefaltet
    [InlineData("f--p", "mcp-result", "mcp__a__Get", "F--P\u001fmcp-result\u001fmcp__a__Get")]
    [InlineData("f--p", "long-prompt", "claude-haiku-5-5", "F--P\u001flong-prompt\u001fclaude-haiku-5-5")]
    [InlineData("f--p", "agents", "", "F--P\u001fagents\u001f")]
    public void KeyOf_faltet_Projekt_und_Pfade(string dir, string topic, string subject, string expected) =>
        Assert.Equal(expected, StatsHintBuilder.KeyOf(dir, topic, subject));

    [Fact]
    public void KeyOf_faltet_genau_die_Gegenstaende_mit_Pfad()
    {
        var folded = StatsHintRules.All.Where(r => StatsHintBuilder.KeyOf("", r.Topic, "a/b").EndsWith("A\\B", StringComparison.Ordinal))
            .Select(r => r.Id).ToList();
        Assert.Equal(["H1", "H3", "H4", "H7", "H8", "H9"], folded);
    }


    [Theory]
    [InlineData("claude-opus-5-5", 1_000_000, "1m", 150_000)]
    [InlineData("claude-opus-4-6", 1_000_000, "big", 200_000)]
    [InlineData("claude-haiku-4-5", 200_000, "200k", 40_000)]
    [InlineData("claude-neu", 0, "unknown", 200_000)]
    public void H4_an_der_Grenze_nichts_eins_darueber_eine_Warnung(string model, long window, string expected, int limit)
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        IReadOnlyList<CatalogModel> catalog = window == 0 ? [] : [new CatalogModel(model, "Name", window, [])];
        Assert.Empty(Build(Facts([Stand(Instr(Doc(path, limit)), model: model)]), catalog)!.Items);

        var item = Assert.Single(Build(Facts([Stand(Instr(Doc(path, limit + 1)), model: model)]), catalog)!.Items);
        Assert.Equal(("H4", "warn", "instr", P1), (item.Rule, item.Level, item.Topic, item.Dir));
        Assert.Equal(StatsHintBuilder.KeyOf(P1, "instr", path), item.Key);
        Assert.Equal(path, item.Subject);
        Assert.Equal((limit + 1L, (long)limit, expected), (item.N, item.G, item.Window));
        Assert.Equal(expected == "big" ? "Name" : null, item.Model);
        Assert.Equal(D0, item.At);
        Assert.Null(item.Folder);
        Assert.Null(item.Days);
        Assert.Null(item.M);
        Assert.Null(item.Name);
        Assert.Null(item.Also);
        Assert.False(item.Disk);
        Assert.Empty(item.Names!);
        Assert.Equal(0, item.More);
    }

    // Katalog: „kennung=fenster“ mit Leerzeichen getrennt, „-“ = ohne Fenster; Name eines Eintrags = „N:kennung“
    [Theory]
    // kein Modell, kein Eintrag, kein Fenster, Kontext über dem Fenster
    [InlineData(null, 0, "claude-x=1000000", "unknown", null)]
    [InlineData("", 0, "claude-x=1000000", "unknown", null)]
    [InlineData("<synthetic>", 0, "claude-x=1000000", "unknown", null)]
    [InlineData("claude-x", 0, "", "unknown", null)]
    [InlineData("claude-x", 0, "claude-y=200000", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=-", "unknown", null)]
    [InlineData("claude-x", 200_000, "claude-x=200000", "200k", null)]
    [InlineData("claude-x", 200_001, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x", 1_000_000, "claude-x=1000000", "1m", null)]
    [InlineData("claude-x", 1_000_001, "claude-x=1000000", "unknown", null)]
    [InlineData("claude-opus-4-6", 1_000_001, "claude-opus-4-6=1000000", "unknown", null)]
    // Fenster
    [InlineData("claude-x", 0, "claude-x=1000000", "1m", null)]
    [InlineData("claude-x", 0, "claude-x=999999", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=500000", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=200001", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=199999", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=0", "unknown", null)]
    // Opus 4.6 und Sonnet 4.6
    [InlineData("claude-opus-4-6", 0, "claude-opus-4-6=1000000", "big", "N:claude-opus-4-6")]
    [InlineData("claude-sonnet-4-6", 0, "claude-sonnet-4-6=1000000", "big", "N:claude-sonnet-4-6")]
    [InlineData("claude-opus-4-6", 0, "claude-opus-4-6=200000", "200k", null)]
    [InlineData("claude-sonnet-4-6", 0, "claude-sonnet-4-6=200000", "200k", null)]
    [InlineData("claude-opus-4-6-20260101", 0, "claude-opus-4-6=1000000", "big", "N:claude-opus-4-6")]
    [InlineData("claude-opus-4-6[1m]", 0, "claude-opus-4-6[1m]=1000000", "big", "N:claude-opus-4-6[1m]")]
    [InlineData("claude-opus-4-6", 0, "claude-opus-4-6[1m]=1000000 claude-opus-4-6-20260101=200000 claude-opus-4-6=200000", "big", "N:claude-opus-4-6")]
    [InlineData("claude-opus-4-7", 0, "claude-opus-4-7=1000000", "1m", null)]
    // ältere Modelle und Kennungen mit weiterem Zusatz: Claude rechnet dort wie bei 4.6 (Recherche 2.1), das Fenster gilt als unbekannt
    [InlineData("claude-opus-4-5", 0, "claude-opus-4-5=1000000", "unknown", null)]
    [InlineData("claude-opus-4-1-20250805", 0, "claude-opus-4-1=1000000", "unknown", null)]
    [InlineData("claude-opus-4", 0, "claude-opus-4=1000000", "unknown", null)]
    [InlineData("claude-opus-4-0", 0, "claude-opus-4-0=1000000", "unknown", null)]
    [InlineData("claude-sonnet-4-5", 0, "claude-sonnet-4-5=1000000", "unknown", null)]
    [InlineData("claude-sonnet-4-20250514", 0, "claude-sonnet-4-20250514=1000000", "unknown", null)]
    [InlineData("claude-haiku-4-5", 0, "claude-haiku-4-5=1000000", "unknown", null)]
    [InlineData("claude-3-7-sonnet", 0, "claude-3-7-sonnet=1000000", "unknown", null)]
    [InlineData("claude-opus-4-6-fast", 0, "claude-opus-4-6-fast=1000000", "unknown", null)]
    [InlineData("claude-opus-4-8", 0, "claude-opus-4-8=1000000", "1m", null)]
    [InlineData("claude-sonnet-5", 0, "claude-sonnet-5=1000000", "1m", null)]
    // Kennung mit Datum auf einer Seite
    [InlineData("claude-x-20251001", 0, "claude-x=200000", "200k", null)]
    [InlineData("claude-x", 0, "claude-x-20251001=200000", "200k", null)]
    [InlineData("claude-x-20251001", 0, "claude-x-20251001=200000", "200k", null)]
    [InlineData("claude-x-20251001", 0, "claude-x-20260101=200000", "unknown", null)]
    [InlineData("claude-x-2025100", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x-202510011", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x-2025100a", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x20251001", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-opus-5-5", 0, "claude-opus-5=200000", "unknown", null)]
    [InlineData("claude-opus-5", 0, "claude-opus-5-5=200000", "unknown", null)]
    [InlineData("Claude-X", 0, "claude-x=200000", "unknown", null)]
    // nie über [, @ oder :
    [InlineData("claude-x[1m]", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x[1m]=1000000", "unknown", null)]
    [InlineData("claude-x[1m]", 0, "claude-x[1m]=1000000 claude-x=200000", "1m", null)]
    [InlineData("claude-x@20251001", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x-20251001", 0, "claude-x@20251001=200000", "unknown", null)]
    [InlineData("claude-x:0", 0, "claude-x=200000", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x:0=200000", "unknown", null)]
    [InlineData("claude-x:0-20251001", 0, "claude-x:0=200000", "unknown", null)]
    [InlineData("claude-x[1m]-20251001", 0, "claude-x[1m]=1000000", "unknown", null)]
    // mehrere Einträge: das größte Fenster; ein Eintrag ohne Fenster macht es unbekannt
    [InlineData("claude-x", 0, "claude-x=200000 claude-x[1m]=1000000", "1m", null)]
    [InlineData("claude-x", 0, "claude-x[1m]=1000000 claude-x=200000", "1m", null)]
    [InlineData("claude-x", 0, "claude-x=200000 claude-x-20251001[1m]=1000000", "1m", null)]
    [InlineData("claude-x", 0, "claude-x=200000 claude-x-20251001=1000000", "1m", null)]
    [InlineData("claude-x", 0, "claude-x=200000 claude-x[500k]=500000", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=200000 claude-y[1m]=1000000", "200k", null)]
    [InlineData("claude-x", 300_000, "claude-x=200000 claude-x[1m]=1000000", "1m", null)]
    [InlineData("claude-x", 0, "claude-x=200000 claude-x[1m]=-", "unknown", null)]
    [InlineData("claude-x", 0, "claude-x=- claude-x[1m]=1000000", "unknown", null)]
    public void H4_Fenster_in_der_Folge_von_P13(string? model, long ctx, string catalog, string window, string? name)
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var entries = catalog.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('='))
            .Select(e => new CatalogModel(e[0], "N:" + e[0], e[1] == "-" ? null : long.Parse(e[1]), [])).ToList();
        var item = Assert.Single(Build(Facts([Stand(Instr(Doc(path, 200_001)), model: model, ctx: ctx)]), entries)!.Items);
        Assert.Equal((window, name), (item.Window, item.Model));
        Assert.Equal(window switch { "1m" => 150_000L, "200k" => 40_000L, _ => 200_000L }, item.G);
    }

    [Theory]
    [InlineData("claude-x=1500000")]
    [InlineData("claude-x=2000000")]
    [InlineData("claude-x=200000 claude-x[2m]=2000000")]
    public void H4_nie_bei_einem_Fenster_ueber_einer_Million(string catalog)   // Claudes Grenze wüchse mit dem Fenster, Anthropic nennt keine Zahl
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var entries = catalog.Split(' ').Select(e => e.Split('=')).Select(e => new CatalogModel(e[0], e[0], long.Parse(e[1]), [])).ToList();
        Assert.Empty(Build(Facts([Stand(Instr(Doc(path, 900_000)), model: "claude-x")]), entries)!.Items);
        Assert.Equal("H7", Assert.Single(Build(Facts([Stand(Instr(Doc(path, 900_000, 201)), model: "claude-x")]), entries)!.Items).Rule);
    }

    [Fact]
    public void H4_bekannte_Grenze_Sitzung_mit_einer_Million_gilt_als_200k_wenn_der_Katalog_nur_200000_nennt()
    {
        // Nennt der Katalog nur 200 000 und blieb der Kontext darunter, lässt sich das 1-Mio.-Fenster nicht erkennen.
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        IReadOnlyList<CatalogModel> catalog = [new("claude-x", "X", 200_000, [])];
        var item = Assert.Single(Build(Facts([Stand(Instr(Doc(path, 40_001)), model: "claude-x", ctx: 150_000)]), catalog)!.Items);
        Assert.Equal("200k", item.Window);
        Assert.Empty(Build(Facts([Stand(Instr(Doc(path, 40_001)), model: "claude-x", ctx: 200_001)]), catalog)!.Items);
    }

    [Theory]
    [InlineData("2.1.168", false)]
    [InlineData("2.1.169", true)]
    [InlineData("2.2.0", true)]
    [InlineData(null, false)]
    [InlineData("abc", false)]
    public void H4_nur_ab_2_1_169(string? version, bool expected)
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        Assert.Equal(expected, Items(Stand(Instr(Doc(path, 300_000)), version: version)).Any());
    }

    [Theory]
    [InlineData("User", true)]
    [InlineData("Project", true)]
    [InlineData("Local", true)]
    [InlineData("Managed", true)]
    [InlineData("AutoMem", false)]
    [InlineData("TeamMem", false)]
    [InlineData("", false)]
    public void H4_nur_die_vier_Arten(string type, bool expected)
    {
        var path = Put(Path.Combine(_cwd, "regeln.md"));
        Assert.Equal(expected, Items(Stand(Instr(Doc(path, 300_000, 900, type)))).Any());
    }


    [Theory]
    [InlineData("CLAUDE.md", 200, "Project", false)]
    [InlineData("CLAUDE.md", 201, "Project", true)]
    [InlineData("claude.MD", 201, "Project", true)]
    [InlineData("CLAUDE.local.md", 201, "Local", true)]
    [InlineData("Claude.Local.md", 201, "Local", true)]
    [InlineData("CLAUDE.md", 201, "Managed", true)]
    [InlineData("CLAUDE.md", 201, "AutoMem", false)]
    [InlineData("regel.md", 900, "Project", false)]
    [InlineData("MEINE-CLAUDE.md", 900, "Project", false)]
    [InlineData("CLAUDE.md.txt", 900, "Project", false)]
    public void H7_nur_CLAUDE_md_ueber_200_Zeilen(string name, int lines, string type, bool expected)
    {
        var path = Put(Path.Combine(_cwd, name));
        var items = Items(Stand(Instr(Doc(path, 900, lines, type)), version: null));
        if (!expected)
        {
            Assert.Empty(items);
            return;
        }
        var item = Assert.Single(items);
        Assert.Equal(("H7", "info", "instr", 201L), (item.Rule, item.Level, item.Topic, item.N));
        Assert.Equal((null, null, null, false), (item.G, item.Window, item.Also, item.Disk));
    }

    [Fact]
    public void H7_mit_Schraegstrichen_im_Pfad()
    {
        var path = Put(Path.Combine(_cwd, "sub", "CLAUDE.md")).Replace('\\', '/');
        var item = Assert.Single(Items(Stand(Instr(Doc(path, 900, 201)))));
        Assert.Equal((path, "sub"), (item.Subject, item.Folder));
    }


    [Fact]
    public void H4_und_H7_derselben_Datei_sind_eine_Warnung_mit_Also()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var both = Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 900)))));
        Assert.Equal(("H4", "warn", 150_001L, new HintAlso("H7", 900, false)), (both.Rule, both.Level, both.N, both.Also));

        var alone = Assert.Single(Items(Stand(Instr(Doc(path, 150_000, 900)))));
        Assert.Equal(("H7", "info", 900L, null), (alone.Rule, alone.Level, alone.N, alone.Also));
        Assert.Equal(both.Key, alone.Key);
    }

    [Fact]
    public void Nach_einer_Aenderung_kommen_beide_Werte_von_der_Platte()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), string.Join('\n', Enumerable.Repeat(new string('x', 400), 400)), T0.AddMinutes(5));
        var item = Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 900)))));
        Assert.Equal(("H4", 160_399L, true, new HintAlso("H7", 400, true)), (item.Rule, item.N, item.Disk, item.Also));
    }

    [Fact]
    public void Trifft_nach_einer_Aenderung_nur_noch_H7_zu_bleibt_ein_Hinweis_mit_demselben_Schluessel()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var before = Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 900)))));
        Put(path, Text(300), T0.AddMinutes(5));
        var after = Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 900)))));
        Assert.Equal(("H7", "info", 300L, true, null), (after.Rule, after.Level, after.N, after.Disk, after.Also));
        Assert.Equal((before.Key, null, null), (after.Key, after.G, after.Window));
    }

    [Fact]
    public void Trifft_nach_einer_Aenderung_nur_noch_H4_zu_faellt_Also_weg()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), new string('x', 160_000), T0.AddMinutes(5));
        var item = Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 900)))));
        Assert.Equal(("H4", 160_000L, true, null), (item.Rule, item.N, item.Disk, item.Also));
    }

    [Fact]
    public void Eine_Regel_die_bei_der_Beobachtung_nicht_zutraf_meldet_die_Platte_allein_nie()
    {
        // Die Gegenprobe bestätigt nur; die Datei ist jetzt über beiden Schwellen, gesehen hat Claude sie darunter.
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), string.Join('\n', Enumerable.Repeat(new string('x', 400), 600)), T0.AddMinutes(5));
        Assert.Empty(Items(Stand(Instr(Doc(path, 150_000, 200)))));
        var item = Assert.Single(Items(Stand(Instr(Doc(path, 150_000, 201)))));
        Assert.Equal(("H7", "info", null), (item.Rule, item.Level, item.Also));
    }

    // ---- Gegenprobe an der Platte --------------------------------------------------------------------------------------

    [Fact]
    public void Unveraendert_gilt_Claudes_Wert_auch_wenn_die_Platte_weniger_hergibt()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), "kurz", T0);   // genau der Zeitpunkt der Beobachtung: nicht jünger
        var item = Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 201)))));
        Assert.Equal((150_001L, false), (item.N, item.Disk));
        Assert.Equal(0, _pauses);   // unveränderte Dateien liest die Gegenprobe nicht
    }

    [Fact]
    public void Geaendert_um_einen_Tick_gilt_die_Platte()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), "kurz", T0.AddTicks(1));
        Assert.Empty(Items(Stand(Instr(Doc(path, 150_001, 201)))));
    }

    [Fact]
    public void Der_Zeitpunkt_zaehlt_in_UTC_nicht_in_der_Schreibweise_der_Beobachtung()
    {
        var at = T0.ToOffset(TimeSpan.FromHours(10));   // derselbe Augenblick, andere Ortszeit
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), "kurz", T0.AddMinutes(1));
        Assert.Empty(Items(Stand(Instr(Doc(path, 150_001, 201)), at: at)));
        Put(path, "kurz", T0.AddMinutes(-1));
        Assert.Single(Items(Stand(Instr(Doc(path, 150_001, 201)), at: at)));
    }

    [Theory]
    [InlineData(150_000, false)]
    [InlineData(150_001, true)]
    [InlineData(300_000, true)]
    [InlineData(100, false)]
    public void H4_geaendert_bleibt_nur_ueber_der_Schwelle(int chars, bool expected)
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), new string('x', chars), T0.AddMinutes(5));
        var items = Items(Stand(Instr(Doc(path, 180_000))));
        if (!expected)
        {
            Assert.Empty(items);
            return;
        }
        var item = Assert.Single(items);
        Assert.Equal(((long)chars, 150_000L, true, "1m"), (item.N, item.G, item.Disk, item.Window));
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(201, true)]
    public void H7_geaendert_bleibt_nur_ueber_der_Schwelle(int lines, bool expected)
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), Text(lines), T0.AddMinutes(5));
        var items = Items(Stand(Instr(Doc(path, 900, 500))));
        Assert.Equal(expected ? [((long?)lines, true)] : [], items.Select(i => (i.N, i.Disk)));
    }

    [Fact]
    public void Geaendert_zaehlt_nur_die_untere_Grenze_ohne_Kopfdaten_und_Kommentare()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), "---\nname: x\n---\n<!--\n" + Text(100) + "\n-->\n" + Text(150), T0.AddMinutes(5));
        Assert.Empty(Items(Stand(Instr(Doc(path, 900, 500)))));
    }

    [Fact]
    public void Geaendert_und_nicht_lesbar_meldet_nichts()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), Text(900), T0.AddMinutes(5));
        var facts = Facts([Stand(Instr(Doc(path, 300_000, 900), Memory(path, new HintNumbers(250, null, "lines"))))]);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Assert.Empty(Build(facts)!.Items);
        Assert.Equal(2, Build(facts)!.Items.Count);

        Put(path, new string('x', StatsHintDisk.MaxBytes + 1), T0.AddMinutes(5));
        Assert.Empty(Build(facts)!.Items);
    }

    [Fact]
    public void Geloeschte_Datei_Netzpfad_und_Geraetepfad_melden_nichts()
    {
        var gone = Path.Combine(_cwd, "CLAUDE.md");
        Assert.Empty(Items(Stand(Instr(Doc(gone, 300_000, 900), Doc(@"\\server\share\CLAUDE.md", 300_000, 900),
            Doc(@"\\?\C:\x\CLAUDE.md", 300_000, 900), Doc("CLAUDE.md", 300_000, 900), Memory(gone + "2", new HintNumbers(250, null, "lines"))))));
        Assert.Empty(Items(Seen("H3", gone), Seen("H9", @"\\server\share\x.txt")));
    }

    [Fact]
    public void Netzlaufwerk_meldet_nichts_auch_nicht_fuer_alle_Projekte()
    {
        var user = Put(Path.Combine(_root, "CLAUDE.md"));
        Put(Path.Combine(_root, "skills", "gross", "SKILL.md"), Text(501));
        var disk = new StatsHintDisk(() => true, _ => true);
        var facts = Facts([Stand(Instr(Doc(user, 300_000, 900, "User")))], [Seen("H2", "SessionStart\u001fa")]);
        Assert.Empty(StatsHintBuilder.Build(facts, disk, Catalog, _root, Utc)!.Items);
    }

    [Theory]
    [InlineData("H3", "warn", "nested")]
    [InlineData("H9", "info", "read")]
    public void H3_und_H9_verschwinden_mit_der_naechsten_Aenderung(string rule, string level, string topic)
    {
        var path = Put(Path.Combine(_cwd, "docs", "a.md"), Text(5000), T0);
        var numbers = rule == "H9" ? new HintNumbers(28_544, 25_000, "token") : null;
        var item = Assert.Single(Items(Seen(rule, path, numbers: numbers)));
        Assert.Equal((rule, level, topic, path, "docs"), (item.Rule, item.Level, item.Topic, item.Subject, item.Folder));
        Assert.Equal((rule == "H9" ? 28_544L : null, rule == "H9" ? 25_000L : null, rule == "H9" ? "token" : null), (item.N, item.G, item.Unit));
        Assert.Equal([new HintDay(null, 61), new HintDay(D0, 3)], item.Days);
        Assert.Equal((D0, false), (item.At, item.Disk));

        Put(path, Text(5000), T0.AddTicks(1));
        Assert.Empty(Items(Seen(rule, path, numbers: numbers)));
        File.Delete(path);
        Assert.Empty(Items(Seen(rule, path, numbers: numbers)));
    }

    [Fact]
    public void Vorkommen_mit_Pfad_ohne_Zeitpunkt_meldet_nichts()
    {
        var path = Put(Path.Combine(_cwd, "a.md"));
        Assert.Empty(Items(Seen("H9", path) with { LastAt = null }, Seen("H3", path) with { LastAt = null }));
    }

    [Fact]
    public void H9_ohne_lesbare_Zahl_steht_ohne_Zahl()
    {
        var item = Assert.Single(Items(Seen("H9", Put(Path.Combine(_cwd, "a.md")))));
        Assert.Equal((null, null, null), (item.N, item.G, item.Unit));
    }


    [Theory]
    [InlineData("lines")]
    [InlineData("chars")]
    [InlineData(null)]
    public void H1_unveraendert_mit_Claudes_Zahl_oder_ohne(string? unit)
    {
        var path = Put(Path.Combine(_tmp.Root, "memory", "MEMORY.md"), "kurz");
        var item = Assert.Single(Items(Stand(Instr(Memory(path, unit is null ? null : new HintNumbers(26_000, null, unit))))));
        Assert.Equal(("H1", "warn", "memory", P1), (item.Rule, item.Level, item.Topic, item.Dir));
        Assert.Equal((unit is null ? null : 26_000L, unit, null, false), (item.N, item.Unit, item.G, item.Disk));
        Assert.Equal((path, Path.GetDirectoryName(path)), (item.Subject, item.Folder));
    }

    [Fact]
    public void H1_nur_wenn_Claude_die_Kuerzung_nennt()
    {
        var path = Put(Path.Combine(_cwd, "MEMORY.md"));
        Assert.Empty(Items(Stand(Instr(Memory(path, null) with { MemoryCut = false }))));
        Assert.Empty(Items(Stand(Instr(Memory(path, null) with { Type = "Project", Chars = 10, Lines = 1 }))));
    }

    [Theory]
    [InlineData(201, 1, 201L, "lines")]
    [InlineData(200, 1, null, null)]
    [InlineData(201, 200, 201L, "lines")]    // beides überschritten: Zeilen zuerst
    [InlineData(1, 25_001, 25_001L, "chars")]
    [InlineData(1, 25_000, null, null)]
    public void H1_geaendert_nur_ueber_200_Zeilen_oder_25000_Zeichen(int lines, int width, long? n, string? unit)
    {
        var text = string.Join('\n', Enumerable.Repeat(new string('x', width), lines));
        var path = Put(Path.Combine(_cwd, "MEMORY.md"), text, T0.AddMinutes(5));
        var items = Items(Stand(Instr(Memory(path, new HintNumbers(260, null, "lines")))));
        if (n is null)
        {
            Assert.Empty(items);
            return;
        }
        var item = Assert.Single(items);
        Assert.Equal((n, unit, true), (item.N, item.Unit, item.Disk));
    }


    [Theory]
    [InlineData("H2", "warn", "hook", "SessionStart\u001fSessionStart:startup")]
    [InlineData("H10", "info", "mcp-result", "mcp__server__Werkzeug")]
    public void Vorkommen_ohne_Pfad(string rule, string level, string topic, string subject)
    {
        var item = Assert.Single(Items(Seen(rule, subject)));
        Assert.Equal((rule, level, topic, subject, StatsHintBuilder.KeyOf(P1, topic, subject)), (item.Rule, item.Level, item.Topic, item.Subject, item.Key));
        Assert.Equal((null, null, null, null), (item.N, item.Name, item.Folder, item.Window));
        Assert.Equal([new HintDay(null, 61), new HintDay(D0, 3)], item.Days);
        Assert.Equal(D0, item.At);
        Assert.Empty(item.Names!);
    }

    [Fact]
    public void Nur_in_der_Schreibweise_verschiedene_Hooks_und_Werkzeuge_bleiben_zwei_Meldungen()
    {
        Assert.Equal(4, Items(Seen("H10", "mcp__a__Get"), Seen("H10", "mcp__a__get"), Seen("H2", "PreToolUse\u001fA"), Seen("H2", "PreToolUse\u001fa")).Count);
    }

    [Fact]
    public void H15_mit_Namen_der_Preisliste_und_Datum_ohne_Zeitpunkt()
    {
        var item = Assert.Single(Build(Facts(counts: [Seen("H15", "claude-haiku-5-5")]), zone: Zone(-11))!.Items);
        Assert.Equal(("H15", "info", "long-prompt", "claude-haiku-5-5", "Haiku 5.5"), (item.Rule, item.Level, item.Topic, item.Subject, item.Name));
        Assert.Equal((D0, null, null), (item.At, item.N, item.Model));
        Assert.Equal(64, item.Days!.Sum(d => d.Count));
    }

    [Theory]
    [InlineData("claude-opus-5-5")]        // kein eigener Satz für lange Prompts
    [InlineData("claude-unbekannt-9")]
    [InlineData("claude-haiku-5-5[1m]")]   // Gegenstand ist das Präfix der Preisliste, nie eine Kennung
    public void H15_nie_fuer_ein_Modell_ohne_eigenen_Satz(string subject) => Assert.Empty(Items(Seen("H15", subject)));

    [Fact]
    public void Unbekannte_Regel_und_Vorkommen_ohne_Tage_werden_uebergangen()
    {
        Assert.Empty(Items(Seen("H99", "x"), Seen("H7", "x"), Seen("H2", "SessionStart\u001fa") with { Days = [] }));
    }


    [Fact]
    public void H5_ueber_15000_Token()
    {
        Assert.Empty(Items(Stand(Agents(15_000))));
        var item = Assert.Single(Items(Stand(Agents(15_001, total: 8, count: 7))));
        Assert.Equal(("H5", "warn", "agents", "", 15_001L, 7L), (item.Rule, item.Level, item.Topic, item.Subject, item.N, item.M));
        Assert.Equal((null, null, D0, StatsHintBuilder.KeyOf(P1, "agents", "")), (item.Days, item.Folder, item.At, item.Key));
    }

    [Fact]
    public void H6_Namen_ohne_Beschreibung()
    {
        Assert.Empty(Items(Stand(Skills(102, 0))));
        var ten = Enumerable.Range(1, 10).Select(i => "skill" + i).ToArray();
        var item = Assert.Single(Items(Stand(Skills(102, 11, ten))));
        Assert.Equal(("H6", "info", "skill-list", "", 11L, 102L, 1), (item.Rule, item.Level, item.Topic, item.Subject, item.N, item.M, item.More));
        Assert.Equal(ten, item.Names);

        var one = Assert.Single(Items(Stand(Skills(5, 1, "a"))));
        Assert.Equal((1L, 5L, 0), (one.N, one.M, one.More));
        Assert.Equal(["a"], one.Names);
    }

    [Fact]
    public void H6_hoechstens_zehn_Namen()
    {
        var item = Assert.Single(Items(Stand(Skills(40, 12, Enumerable.Range(1, 12).Select(i => "s" + i).ToArray()))));
        Assert.Equal((10, 2), (item.Names!.Count, item.More));
    }


    [Fact]
    public void H8_aus_Projekt_und_Claudes_Ordner()
    {
        var changed = new DateTimeOffset(2026, 11, 18, 20, 0, 0, TimeSpan.Zero);
        var own = Put(Path.Combine(_cwd, ".claude", "skills", "Gross", "SKILL.md"), "---\nname: x\n---\n" + Text(501), changed);
        Put(Path.Combine(_cwd, ".claude", "skills", "genau", "SKILL.md"), Text(500), changed);
        Put(Path.Combine(_cwd, ".claude", "skills", "kopf", "SKILL.md"), "---\nname: x\n---\n" + Text(500), changed);
        var user = Put(Path.Combine(_root, "skills", "mein", "SKILL.md"), Text(502), changed);

        var items = Build(Facts(), zone: Zone(10))!.Items;
        Assert.Equal(["", P1], items.Select(i => i.Dir));
        var u = items[0];
        Assert.Equal(("H8", "info", "skill-file", user, "mein", 502L), (u.Rule, u.Level, u.Topic, u.Subject, u.Name, u.N));
        Assert.Equal((Path.GetDirectoryName(user), false, null), (u.Folder, u.Disk, u.Days));
        var p = items[1];
        Assert.Equal((own, "Gross", 501L, @".claude\skills\Gross"), (p.Subject, p.Name, p.N, p.Folder));
        Assert.Equal(new DateOnly(2026, 11, 19), p.At);   // Tag der letzten Änderung in Ortszeit (+10 h)
        Assert.Equal(StatsHintBuilder.KeyOf(P1, "skill-file", own), p.Key);
    }

    [Fact]
    public void H8_ohne_Claudes_Ordner()
    {
        Put(Path.Combine(_cwd, ".claude", "skills", "a", "SKILL.md"), Text(501));
        Assert.Equal([P1], StatsHintBuilder.Build(Facts(), _disk, Catalog, null, Utc)!.Items.Select(i => i.Dir));
    }

    [Fact]
    public void H8_ist_das_Projekt_Claudes_Benutzerordner_erscheint_der_Skill_nur_fuer_alle_Projekte()
    {
        var home = Dir("home");
        var root = Dir("home", ".claude");
        Put(Path.Combine(root, "skills", "a", "SKILL.md"), Text(501));
        var facts = Facts(projects: [new HintProject(P1, home.ToUpperInvariant() + "\\")]);
        Assert.Equal([""], Build(facts, root: root)!.Items.Select(i => i.Dir));
    }

    // ---- Für alle Projekte --------------------------------------------------------------------------------------

    [Fact]
    public void User_Datei_in_zwei_Projekten_ist_eine_Meldung_mit_der_juengsten_Beobachtung()
    {
        var path = Put(Path.Combine(_root, "CLAUDE.md"), "x", T0.AddDays(-9));
        var lower = path.ToLowerInvariant().Replace('\\', '/');
        var item = Assert.Single(Items(
            Stand(Instr(Doc(lower, 160_000, 300, "User")), P2, T0.AddDays(2)),
            Stand(Instr(Doc(path, 150_001, 200, "User")), P1, T0)));
        Assert.Equal(("", "H4", 160_000L, lower, D0.AddDays(2)), (item.Dir, item.Rule, item.N, item.Subject, item.At));
        Assert.Equal((new HintAlso("H7", 300, false), StatsHintBuilder.KeyOf("", "instr", path)), (item.Also, item.Key));
        Assert.Equal(Path.GetDirectoryName(lower.Replace('/', '\\')), item.Folder);   // ohne Projekt immer absolut
    }

    [Fact]
    public void User_Datei_zaehlt_nur_mit_der_juengsten_Beobachtung_auch_wenn_die_aeltere_ueber_der_Schwelle_lag()
    {
        var path = Put(Path.Combine(_root, "CLAUDE.md"), "x", T0.AddDays(-9));
        Assert.Empty(Items(
            Stand(Instr(Doc(path, 300_000, 900, "User")), P1, T0),
            Stand(Instr(Doc(path, 100, 10, "User")), P2, T0.AddHours(1))));
    }

    [Fact]
    public void User_Datei_die_der_juengste_Stand_nicht_mehr_nennt_wird_nicht_gemeldet()
    {
        // paths: ergänzt oder Import gestrichen: Claude lädt sie nicht mehr, der alte Stand eines anderen Projekts zählt nicht
        var path = Put(Path.Combine(_root, "rules", "gross.md"), "x", T0.AddDays(-9));
        var other = Put(Path.Combine(_root, "CLAUDE.md"), "x", T0.AddDays(-9));
        HintStandFact[] stands =
        [
            Stand(Instr(Doc(path, 210_000, 9, "User"), Doc(other, 210_000, 9, "User")), P1, T0),
            Stand(Instr(Doc(other, 220_000, 9, "User")), P2, T0.AddDays(1)),
        ];
        Assert.Equal([(other, (long?)220_000)], Items(stands).Select(i => (i.Subject, i.N)));
        Assert.Empty(Items(stands[0], Stand(Instr(), P2, T0.AddDays(1))));
        // ein jüngerer Stand anderer Art (Skills) ändert nichts
        Assert.Equal(2, Items(stands[0], Stand(Skills(1, 0), P2, T0.AddDays(1))).Count);
    }

    [Fact]
    public void User_Datei_bei_gleicher_Zeit_gilt_der_Stand_des_kleineren_Ordners()
    {
        var path = Put(Path.Combine(_root, "CLAUDE.md"), "x", T0.AddDays(-9));
        var dirs = new[] { P1, P2 }.Order(StringComparer.Ordinal).ToArray();
        var a = Stand(Instr(Doc(path, 210_000, 9, "User")), dirs[0], T0);
        var b = Stand(Instr(Doc(path, 220_000, 9, "User")), dirs[1], T0);
        Assert.Equal(210_000L, Assert.Single(Items(a, b)).N);
        Assert.Equal(210_000L, Assert.Single(Items(b, a)).N);
    }

    [Fact]
    public void User_Datei_rechnet_mit_Modell_Version_und_Zeit_ihrer_Beobachtung()
    {
        var path = Put(Path.Combine(_root, "regel.md"), "x", T0.AddHours(1));
        IReadOnlyList<CatalogModel> catalog = [new("klein", "Klein", 200_000, []), new("gross", "Gross", 1_000_000, [])];
        HintStandFact[] stands =
        [
            Stand(Instr(Doc(path, 50_000, 9, "User")), P1, T0, model: "klein"),
            Stand(Instr(Doc(path, 50_000, 9, "User")), P2, T0.AddHours(2), model: "gross"),
        ];
        Assert.Empty(Build(Facts(stands), catalog)!.Items);   // jüngste Beobachtung: 1 Million, Grenze 150 000

        stands[1] = stands[1] with { FirstModel = "klein" };
        var item = Assert.Single(Build(Facts(stands), catalog)!.Items);   // Datei nach T0, aber vor der jüngsten Beobachtung geändert
        Assert.Equal(("200k", false, 50_000L), (item.Window, item.Disk, item.N));
    }

    [Fact]
    public void User_Datei_haengt_nicht_am_Projektordner_der_Beobachtung()
    {
        var path = Put(Path.Combine(_root, "CLAUDE.md"));
        var facts = Facts([Stand(Instr(Doc(path, 900, 201, "User")), P1), Stand(Skills(9, 2, "a", "b"), P1)], [Seen("H2", "SessionStart\u001fa")],
            [new HintProject(P1, _tmp.Combine("weg")), new HintProject(P2, null)]);
        Assert.Equal([("", "H7")], Build(facts)!.Items.Select(i => (i.Dir, i.Rule)));
        Assert.Equal([("", "H7")], Build(facts with { Projects = [new HintProject(P1, null)] })!.Items.Select(i => (i.Dir, i.Rule)));
    }

    [Fact]
    public void Project_Datei_bleibt_je_Projekt_eine_Meldung()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var items = Items(Stand(Instr(Doc(path, 900, 201)), P1), Stand(Instr(Doc(path, 900, 201)), P2));
        Assert.Equal([(P2, (string?)_cwd), (P1, null)], items.Select(i => (i.Dir, i.Folder)));
    }

    // ---- Projektordner ------------------------------------------------------------------------------------------

    [Fact]
    public void Fehlender_Projektordner_loescht_alle_Meldungen_des_Projekts()
    {
        var outside = Put(_tmp.Combine("draussen", "CLAUDE.md"));
        var facts = Facts(
            [Stand(Instr(Doc(outside, 300_000, 900), Memory(outside, null))), Stand(Agents(20_000)), Stand(Skills(9, 2, "a", "b"))],
            [Seen("H2", "SessionStart\u001fa"), Seen("H3", outside), Seen("H9", outside), Seen("H10", "mcp__a__b"), Seen("H15", "claude-haiku-5-5"),
             Seen("H2", "SessionStart\u001fa", P2)]);
        Assert.Equal(10, Build(facts)!.Items.Count);
        Put(Path.Combine(_cwd2, ".claude", "skills", "a", "SKILL.md"), Text(501));

        foreach (var cwd in new[] { _tmp.Combine("weg"), outside, null, "", "proj", @"\\server\share" })
        {
            var left = Build(facts with { Projects = [new HintProject(P1, cwd), new HintProject(P2, _cwd2)] })!.Items;
            Assert.Equal([(P2, "H2"), (P2, "H8")], left.Select(i => (i.Dir, i.Rule)));
        }
    }

    [Fact]
    public void Meldungen_eines_unbekannten_Projekts_gibt_es_nicht()
    {
        Assert.Empty(Items(Stand(Agents(20_000), "F--Fremd")));
        Assert.Empty(Items(Seen("H2", "SessionStart\u001fa", "F--Fremd")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"version\":\"2.1.332\"}")]
    public void Unlesbarer_Stand_gilt_als_nicht_da(string data)
    {
        var good = Stand(Skills(9, 2, "a", "b"));
        var items = Build(Facts([Stand(Agents(20_000)) with { Data = data }, good]))!.Items;
        Assert.Equal(["H6"], items.Select(i => i.Rule));
    }

    [Fact]
    public void Stand_mit_falscher_Art_gilt_als_nicht_da()
    {
        Assert.Empty(Items(Stand(Agents(20_000)) with { Kind = "instructions" }, Stand(Skills(9, 2, "a", "b")) with { Kind = "neu" }));
    }

    // ---- Stand ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void Nur_der_juengste_Stand_zaehlt()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var old = Stand(Instr(Doc(path, 300_000, 900)), at: T0);
        var fresh = Stand(Instr(Doc(path, 100, 10)), at: T0.AddHours(1));
        Assert.Empty(Items(old, fresh));
        Assert.Empty(Items(fresh, old));
        // ein jüngerer, unlesbarer Stand verdeckt den älteren trotzdem: „nicht da“, nie ein überholter Wert
        Assert.Empty(Items(old, fresh with { Data = "{" }));
    }

    [Fact]
    public void Der_Tag_des_Stands_gilt_in_Ortszeit()
    {
        var late = new DateTimeOffset(2026, 11, 20, 23, 30, 0, TimeSpan.Zero);
        var facts = Facts([Stand(Agents(20_000), at: late)]);
        Assert.Equal(D0, Assert.Single(Build(facts)!.Items).At);
        Assert.Equal(D0.AddDays(1), Assert.Single(Build(facts, zone: Zone(1))!.Items).At);
        Assert.Equal(D0, Assert.Single(Build(facts, zone: Zone(-11))!.Items).At);
        Assert.Equal(DateOnly.MaxValue, Assert.Single(Build(Facts([Stand(Agents(20_000), at: DateTimeOffset.MaxValue)]), zone: Zone(1))!.Items).At);
    }

    [Theory]
    [InlineData("H2", "SessionStart\u001fa")]
    [InlineData("H10", "mcp__a__b")]
    [InlineData("H3", null)]
    [InlineData("H9", null)]
    public void Der_Tag_eines_Vorkommens_ist_der_gezaehlte_Tag_nicht_der_des_Zeitpunkts(string rule, string? subject)
    {
        // LastDay ist schon Ortszeit; der UTC-Tag von LastAt ist hier ein anderer
        subject ??= Put(Path.Combine(_cwd, "datei.md"), "x", T0.AddDays(-9));
        var c = Seen(rule, subject, at: new DateTimeOffset(2026, 11, 19, 23, 30, 0, TimeSpan.Zero));
        Assert.Equal(D0, Assert.Single(Build(Facts(counts: [c]), zone: Zone(-11))!.Items).At);
    }

    private static TimeZoneInfo Zone(int hours) => TimeZoneInfo.CreateCustomTimeZone("t" + hours, TimeSpan.FromHours(hours), "t", "t");

    // ---- Ein Pfad, ein Gegenstand, Ordner ------------------------------------------------------------------------------

    [Fact]
    public void Dieselbe_Datei_in_zwei_Schreibweisen_ist_eine_Meldung()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var other = path.ToLowerInvariant().Replace('\\', '/');
        var item = Assert.Single(Items(Stand(Instr(Doc(path, 900, 300), Doc(other, 900, 300)))));
        Assert.Equal(path, item.Subject);
        Assert.Single(Items(Stand(Instr(Doc(path, 900, 300, "User"), Doc(other, 900, 300, "User")))));
    }

    [Fact]
    public void Ordner_relativ_ausserhalb_absolut_direkt_darin_null()
    {
        var root = Dir("proj2");   // gleicher Anfang wie der Projektordner, aber nicht darin
        var near = Put(Path.Combine(root, "a.md"));
        var deep = Put(Path.Combine(_cwd, "x", "y", "a.md"));
        var direct = Put(Path.Combine(_cwd, "a.md"));
        var facts = Facts(counts: [Seen("H9", near), Seen("H9", deep), Seen("H9", direct)]);
        foreach (var cwd in new[] { _cwd, _cwd + "\\", _cwd.ToUpperInvariant(), _cwd.Replace('\\', '/') })
        {
            var items = Build(facts with { Projects = [new HintProject(P1, cwd)] })!.Items;
            Assert.Equal([(near, root), (direct, null), (deep, @"x\y")], items.Select(i => (i.Subject, i.Folder)));
        }
    }

    // ---- Abbruch, Reihenfolge, Ergebnis --------------------------------------------------------------------------------------

    [Fact]
    public void Abbruch_der_Platte_gibt_null()
    {
        var path = Put(Path.Combine(_cwd, "CLAUDE.md"), Text(300), T0.AddMinutes(5));
        _pauseResult = false;
        Assert.Null(Build(Facts([Stand(Instr(Doc(path, 900, 300)))])));       // in der Gegenprobe einer Datei
        Assert.True(_disk.Stopped);
        Assert.Null(Build(Facts(counts: [Seen("H2", "SessionStart\u001fa")])));   // schon vorher angehalten
        Assert.Null(Build(Facts()));

        _pauseResult = true;
        _disk.Begin();
        Assert.Single(Build(Facts([Stand(Instr(Doc(path, 900, 300)))]))!.Items);
    }

    [Fact]
    public void Abbruch_bei_der_letzten_Datei_gibt_null()
    {
        Put(Path.Combine(_root, "skills", "a", "SKILL.md"), Text(501));
        _pauseResult = false;
        Assert.Null(Build(Facts(counts: [Seen("H2", "SessionStart\u001fa")])));
        Assert.Equal(1, _pauses);
    }

    [Fact]
    public void Nach_einem_Abbruch_wird_nichts_mehr_gelesen()
    {
        Put(Path.Combine(_cwd, ".claude", "skills", "a", "SKILL.md"), Text(501));
        Put(Path.Combine(_cwd2, ".claude", "skills", "a", "SKILL.md"), Text(501));
        Put(Path.Combine(_root, "skills", "a", "SKILL.md"), Text(501));
        _pauseResult = false;
        Assert.Null(Build(Facts()));
        Assert.Equal(1, _pauses);
    }

    [Fact]
    public void Reihenfolge_Projekt_Regel_Gegenstand_unabhaengig_von_der_Reihenfolge_der_Fakten()
    {
        var a = Put(Path.Combine(_cwd, "a.md"));
        var b = Put(Path.Combine(_cwd, "B.md"));
        var md = Put(Path.Combine(_cwd, "CLAUDE.md"));
        var user = Put(Path.Combine(_root, "CLAUDE.md"));
        Put(Path.Combine(_cwd, ".claude", "skills", "z", "SKILL.md"), Text(501));
        Put(Path.Combine(_root, "skills", "a", "SKILL.md"), Text(501));
        List<HintStandFact> stands =
        [
            Stand(Agents(20_000)), Stand(Instr(Doc(md, 900, 300), Doc(user, 900, 300, "User"))), Stand(Skills(9, 1, "s")), Stand(Agents(20_000), P2),
        ];
        List<HintCount> counts =
        [
            Seen("H10", "mcp__a__b"), Seen("H9", b), Seen("H9", a), Seen("H2", "SessionStart\u001fz"), Seen("H2", "SessionStart\u001fa"),
            Seen("H15", "claude-haiku-5-5"), Seen("H3", a),
        ];
        var first = Build(Facts(stands, counts))!;
        Assert.Equal(
        [
            ("", "H7", user), ("", "H8", Path.Combine(_root, "skills", "a", "SKILL.md")),
            (P2, "H5", ""),
            (P1, "H2", "SessionStart\u001fa"), (P1, "H2", "SessionStart\u001fz"), (P1, "H3", a), (P1, "H5", ""), (P1, "H6", ""),
            (P1, "H7", md), (P1, "H8", Path.Combine(_cwd, ".claude", "skills", "z", "SKILL.md")), (P1, "H9", a), (P1, "H9", b),
            (P1, "H10", "mcp__a__b"), (P1, "H15", "claude-haiku-5-5"),
        ], first.Items.Select(i => (i.Dir, i.Rule, i.Subject)));
        Assert.Equal(first.Items.Count, first.Items.Select(i => i.Key).Distinct(StringComparer.Ordinal).Count());

        stands.Reverse();
        counts.Reverse();
        HintProject[] projects = [new(P2, _cwd2), new(P1, _cwd)];
        var second = Build(Facts(stands, counts, projects))!;
        Assert.Equal(JsonSerializer.Serialize(first.Items, Json.Web), JsonSerializer.Serialize(second.Items, Json.Web));
    }

    [Fact]
    public void Bericht_traegt_Zeitraum_und_Projekte_der_Fakten()
    {
        var report = Build(Facts())!;
        Assert.Equal(Recent, report.RecentFrom);
        Assert.Equal([new HintProject(P1, _cwd), new HintProject(P2, _cwd2)], report.Projects);
        Assert.Empty(report.Items);
    }

    [Fact]
    public void Kein_Inhalt_in_einem_Feld()
    {
        const string canary = "GEHEIM-Kanarie";
        var big = canary + string.Join('\n', Enumerable.Repeat(canary, 12_000));
        var md = Put(Path.Combine(_cwd, "CLAUDE.md"), big);
        var changed = Put(Path.Combine(_cwd, "sub", "CLAUDE.md"), big, T0.AddMinutes(5));
        var user = Put(Path.Combine(_root, "CLAUDE.md"), big);
        var memory = Put(_tmp.Combine("mem", "MEMORY.md"), big);
        var nested = Put(Path.Combine(_cwd, "nested", "CLAUDE.md"), big);
        Put(Path.Combine(_cwd, ".claude", "skills", "eigen", "SKILL.md"), "---\ndescription: " + canary + "\n---\n" + big);
        Put(Path.Combine(_root, "skills", "mein", "SKILL.md"), big);

        var stands = new List<HintStandFact>();
        var counts = new List<HintCount>();
        void Line(object attachment, string? subject = null)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(
                new { type = "attachment", uuid = "u", version = V, cwd = _cwd, attachment }, Json.Web));
            var hints = StatsHintParser.ReadAttachment(doc.RootElement);
            Assert.NotNull(hints);
            foreach (var s in hints.Sightings) counts.Add(Seen(s.Rule, s.Subject ?? subject!, numbers: s.Numbers));
            if (hints.Stand is { } stand) stands.Add(Stand(stand, version: hints.Version));
        }

        Line(new { type = "hook_additional_context", hookEvent = "SessionStart", hookName = "SessionStart:x", content = new[] { "<persisted-output>\n" + big } });
        Line(new { type = "nested_memory", path = nested, content = new { content = big + "\n> Only the start of this file is shown." } });
        Line(new { type = "read_truncation_notice", banner = "[Truncated: PARTIAL view (28544 tokens, cap 25000) " + canary, toolUseID = "t" }, md);
        Line(new { type = "skill_listing", isInitial = true, names = new[] { "a", "b" }, content = "- a\n- b: " + canary });
        Line(new { type = "agent_listing_delta", isInitial = true, addedTypes = new[] { "eigen" }, addedLines = new[] { "- eigen: " + big }, builtInTypes = Array.Empty<string>() });
        Line(new
        {
            type = "instructions",
            files = new[]
            {
                new { path = md, type = "Project", content = big }, new { path = changed, type = "Project", content = big },
                new { path = user, type = "User", content = big },
                new { path = memory, type = "AutoMem", content = big + "\n> WARNING: MEMORY.md is 12000 lines (limit 200) " + canary },
            },
        });
        counts.Add(Seen("H10", "mcp__a__b"));
        counts.Add(Seen("H15", "claude-haiku-5-5"));

        var report = Build(Facts(stands, counts))!;
        var json = JsonSerializer.Serialize(report, Json.Web);
        Assert.DoesNotContain("GEHEIM", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Kanarie", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["H1", "H10", "H15", "H2", "H3", "H4", "H5", "H6", "H8", "H9"],
            report.Items.Select(i => i.Rule).Distinct().OrderBy(r => r, StringComparer.Ordinal));
        Assert.Equal(3, report.Items.Count(i => i is { Rule: "H4", Also.Rule: "H7" }));
        Assert.Single(report.Items, i => i is { Rule: "H4", Disk: true, Also.Disk: true });
    }
}
