// StatsHintDiskTests.cs – Tests der Gegenprobe an der Platte
// Zweck: Messen einer Anweisungsdatei als untere Grenze (Frontmatter, HTML-Kommentare, BOM, Zeilenenden), Cache je Pfad,
//        Netz- und Gerätepfade, gesperrte und zu große Dateien, Skills, Abbruch über pause. Nur künstliche Dateien in Temp-Ordnern.
// Stand: 2026-12-02
using System.Diagnostics;
using System.Text;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintDiskTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-hintdisk-" + Guid.NewGuid().ToString("N"));
    private int _pauses;
    private bool _pauseResult = true;
    private readonly StatsHintDisk _disk;

    public StatsHintDiskTests()
    {
        Directory.CreateDirectory(_dir);
        _disk = new StatsHintDisk(() => { _pauses++; return _pauseResult; });
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Write(string name, string text, bool bom = false)
    {
        var p = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text, new UTF8Encoding(bom));
        return p;
    }

    private HintMeasure M(string text, bool bom = false) => _disk.Measure(Write("m" + Guid.NewGuid().ToString("N") + ".md", text, bom))!;

    [Fact]
    public void Leere_Datei_null_Zeilen() => Assert.Equal(new HintMeasure(0, 0), M(""));

    [Fact]
    public void Einfacher_Text() => Assert.Equal(new HintMeasure(3, 5), M("a\nb\nc"));

    [Fact]
    public void Frontmatter_wird_abgezogen() => Assert.Equal(new HintMeasure(2, 3), M("---\nname: x\n---\na\nb"));

    [Fact]
    public void Offenes_Frontmatter_bleibt_stehen() => Assert.Equal(5, M("---\nname: x\na\nb\nc").Lines);

    [Fact]
    public void Frontmatter_nur_ganz_am_Anfang() => Assert.Equal(4, M("\n---\nx\n---\ny").Lines);

    [Fact]
    public void Kommentar_ueber_mehrere_Zeilen() => Assert.Equal(2, M("a\n<!-- eins\nzwei\ndrei -->\nb").Lines);

    // untere Grenze: Ein abgezogener Kommentar nimmt den Leerraum dahinter mit (Claude entfernt den Block samt seinen Leerzeilen)
    [Theory]
    [InlineData("a\n\n<!-- x -->\n\nb", 3)]
    [InlineData("<!-- x -->\n\n\na\nb", 2)]
    [InlineData("a\n<!-- x -->\n<!-- y -->\nb", 2)]
    [InlineData("a <!-- x --> b", 1)]
    [InlineData("<!---->\na", 1)]
    [InlineData("a\n<!-- x --->\nb", 2)]
    public void Kommentar_hinterlaesst_keine_Zeile(string text, int lines) => Assert.Equal(lines, M(text).Lines);

    [Theory]
    [InlineData("--- \nname: x\n---\na\nb", 2)]
    [InlineData("---\nname: x\n---\t \na\nb", 2)]
    [InlineData("---\nname: x\n---\n\n\na\nb", 2)]
    [InlineData("---\r\nname: x\r\n---\r\na\r\nb", 2)]
    [InlineData("\n\na\nb\n\n", 2)]
    [InlineData("a\rb\rc", 1)]
    public void Untere_Grenze_bei_Leerraum_und_einzelnem_CR(string text, int lines) => Assert.Equal(lines, M(text).Lines);

    [Fact]
    public void Netzlaufwerk_mit_Buchstaben_wird_nie_gelesen()
    {
        var p = Write("netz.md", "a");
        Write(Path.Combine("skills", "s", "SKILL.md"), "a");
        var asked = new List<string>();
        var disk = new StatsHintDisk(() => { _pauses++; return true; }, root => { asked.Add(root); return true; });
        Assert.Null(disk.Measure(p));
        Assert.Null(disk.ChangedUtc(p));
        Assert.False(disk.FolderExists(_dir));
        Assert.Empty(disk.Skills(Path.Combine(_dir, "skills")));
        Assert.Equal(0, _pauses);
        Assert.All(asked, r => Assert.Equal(Path.GetPathRoot(_dir), r));
    }

    [Fact]
    public void Puffer_folgt_der_Dateigroesse()
    {
        var files = Enumerable.Range(0, 20).Select(i => Write($"p{i}.md", "kurz")).ToList();
        _disk.Measure(files[0]);
        var before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var f in files.Skip(1)) _disk.Measure(f);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1024 * 1024);   // 19 Dateien, nie 4 MiB je Datei
    }

    [Fact]
    public void Zwei_Kommentare() => Assert.Equal(new HintMeasure(1, 3), M("a<!-- x -->b<!-- y -->c"));

    [Fact]
    public void Offener_Kommentar_bis_Ende_weg() => Assert.Equal(new HintMeasure(1, 2), M("ab<!-- x\ny\nz"));

    [Fact]
    public void CRLF_zaehlt_wie_LF() => Assert.Equal(new HintMeasure(3, 5), M("a\r\nb\r\nc"));

    [Fact]
    public void BOM_zaehlt_nicht() => Assert.Equal(new HintMeasure(1, 2), M("ab", bom: true));

    [Theory]
    [InlineData("utf16le")]
    [InlineData("utf16be")]
    [InlineData("utf32le")]
    [InlineData("utf32be")]
    public void Datei_mit_UTF16_oder_UTF32_BOM_ist_nicht_messbar(string kind)
    {
        Encoding enc = kind switch
        {
            "utf16le" => new UnicodeEncoding(false, true),
            "utf16be" => new UnicodeEncoding(true, true),
            "utf32le" => new UTF32Encoding(false, true),
            _ => new UTF32Encoding(true, true),
        };
        var p = Path.Combine(_dir, "u" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(p, new string('a', 45_000), enc);
        Assert.Null(_disk.Measure(p));
    }

    [Fact]
    public void Umlaute_als_UTF16_Laenge() => Assert.Equal(new HintMeasure(1, 3), M("äöü"));

    [Theory]
    [InlineData("\n")]
    [InlineData("\n\n\n")]
    public void Genau_200_Zeilen_bleibt_200_mit_Schlussumbruechen(string tail)
    {
        var text = string.Join("\n", Enumerable.Repeat("x", 200)) + tail;
        Assert.Equal(200, M(text).Lines);
    }

    [Fact]
    public void Nie_groesser_als_ohne_Abzug()
    {
        var texts = new[] { "---\na\n---\nb\n", "x<!--", "<!-- a -->\n<!-- b -->", "---\n---\n---\n", "a\r\n\r\nb\r\n\r\n" };
        foreach (var t in texts)
        {
            var m = M(t);
            var plain = t.Replace("\r\n", "\n").TrimEnd();
            Assert.True(m.Chars <= plain.Length, t);
            Assert.True(m.Lines <= (plain.Length == 0 ? 0 : plain.Count(c => c == '\n') + 1), t);
        }
    }

    [Fact]
    public void Gleiche_Datei_zweimal_und_ueber_Begin_einmal_gelesen()
    {
        var p = Write("a.md", "a\nb");
        _disk.Begin();
        _disk.Measure(p);
        _disk.Measure(p);
        _disk.Begin();
        _disk.Measure(p);
        Assert.Equal(1, _pauses);
    }

    [Fact]
    public void Geaenderte_Laenge_liest_neu()
    {
        var p = Write("a.md", "a");
        Assert.Equal(1, _disk.Measure(p)!.Chars);
        File.WriteAllText(p, "abc");
        Assert.Equal(3, _disk.Measure(p)!.Chars);
        Assert.Equal(2, _pauses);
    }

    [Fact]
    public void Geaenderte_Zeit_liest_neu()
    {
        var p = Write("a.md", "a");
        _disk.Measure(p);
        File.SetLastWriteTimeUtc(p, File.GetLastWriteTimeUtc(p).AddMinutes(5));
        _disk.Measure(p);
        Assert.Equal(2, _pauses);
    }

    [Fact]
    public void Was_eine_Runde_nicht_fragt_faellt_aus_dem_Cache()
    {
        var p = Write("a.md", "a");
        _disk.Begin();
        _disk.Measure(p);
        _disk.Begin();   // Runde ohne Frage nach p
        _disk.Begin();
        _disk.Measure(p);
        Assert.Equal(2, _pauses);
    }

    [Fact]
    public void ChangedUtc_fehlt_und_vorhanden()
    {
        Assert.Null(_disk.ChangedUtc(Path.Combine(_dir, "fehlt.md")));
        var p = Write("a.md", "a");
        Assert.Equal(File.GetLastWriteTimeUtc(p), _disk.ChangedUtc(p));
        Assert.Equal(0, _pauses);
    }

    [Theory]
    [InlineData(@"\\server\share\x.md")]
    [InlineData(@"\\?\C:\Windows\win.ini")]
    [InlineData(@"\\.\NUL")]
    [InlineData("relativ\\x.md")]
    [InlineData("")]
    [InlineData(null)]
    public void Netz_Geraete_und_relative_Pfade_null(string? path)
    {
        Assert.Null(_disk.ChangedUtc(path!));
        Assert.Null(_disk.Measure(path!));
        Assert.False(_disk.FolderExists(path));
        Assert.Empty(_disk.Skills(path!));
        Assert.Equal(0, _pauses);
    }

    [Fact]
    public void Gesperrte_Datei_Measure_null_ohne_Ausnahme()
    {
        var p = Write("a.md", "a");
        using var _ = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(_disk.Measure(p));
    }

    [Fact]
    public void Zum_Schreiben_geoeffnete_Datei_ist_lesbar()
    {
        var p = Write("a.md", "a");
        using var _ = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        Assert.Equal(1, _disk.Measure(p)!.Chars);
    }

    [Fact]
    public void Vier_MiB_geht_vier_MiB_plus_eins_null()
    {
        var ok = Path.Combine(_dir, "ok.md");
        File.WriteAllBytes(ok, Enumerable.Repeat((byte)'a', 4 * 1024 * 1024).ToArray());
        Assert.Equal(4 * 1024 * 1024, _disk.Measure(ok)!.Chars);
        var big = Path.Combine(_dir, "big.md");
        File.WriteAllBytes(big, Enumerable.Repeat((byte)'a', 4 * 1024 * 1024 + 1).ToArray());
        Assert.Null(_disk.Measure(big));
    }

    [Fact]
    public void Ungueltige_Bytes_werfen_nicht()
    {
        var p = Path.Combine(_dir, "bad.md");
        File.WriteAllBytes(p, [0x61, 0xFF, 0xFE, 0x62]);
        Assert.NotNull(_disk.Measure(p));
    }

    [Fact]
    public void FolderExists_ja_nein()
    {
        Assert.True(_disk.FolderExists(_dir));
        Assert.False(_disk.FolderExists(Path.Combine(_dir, "nein")));
        Assert.False(_disk.FolderExists(null));
    }

    [Fact]
    public void Skills_nach_Namen_ohne_SKILL_md_weg()
    {
        Write("skills\\b\\SKILL.md", "---\nname: b\n---\nx\ny");
        Write("skills\\a\\SKILL.md", "x");
        Write("skills\\c\\README.md", "x");
        Directory.CreateDirectory(Path.Combine(_dir, "skills", "d"));
        var s = _disk.Skills(Path.Combine(_dir, "skills"));
        Assert.Equal(["a", "b"], s.Select(x => x.Name).ToArray());
        Assert.Equal(Path.Combine(_dir, "skills", "b", "SKILL.md"), s[1].Path);
        Assert.Equal([1, 2], s.Select(x => x.Lines).ToArray());
    }

    [Fact]
    public void Skills_Ordner_fehlt_leer() => Assert.Empty(_disk.Skills(Path.Combine(_dir, "gibtsnicht")));

    [Fact]
    public void Skills_Reparse_Ordner_uebergangen()
    {
        Write("real\\x\\SKILL.md", "x");
        var skills = Path.Combine(_dir, "skills");
        Write("skills\\ok\\SKILL.md", "x");
        var link = Path.Combine(skills, "link");
        var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.Combine(_dir, "real", "x")}\"") { CreateNoWindow = true, RedirectStandardOutput = true };
        using (var pr = Process.Start(psi)!) { pr.WaitForExit(); Assert.Equal(0, pr.ExitCode); }
        IReadOnlyList<HintSkill> s;
        try { s = _disk.Skills(skills); }
        finally { Directory.Delete(link); }
        Assert.Equal(["ok"], s.Select(x => x.Name).ToArray());
    }

    [Fact]
    public void Skills_hoechstens_500()
    {
        for (var i = 0; i < 501; i++) Write($"skills\\s{i:D4}\\SKILL.md", "x");
        var s = _disk.Skills(Path.Combine(_dir, "skills"));
        Assert.Equal(500, s.Count);
        Assert.Equal("s0000", s[0].Name);
    }

    [Fact]
    public void Files_zaehlt_vorhandene_Dateien_einmal_je_Runde()   // Protokollzeile
    {
        var a = Write("a.md", "a");
        var b = Write("b.md", "b");
        _disk.Begin();
        Assert.Equal(0, _disk.Files);
        _disk.ChangedUtc(a);
        _disk.Measure(a);
        _disk.Measure(a);
        _disk.ChangedUtc(b);
        _disk.Measure(Path.Combine(_dir, "fehlt.md"));
        _disk.ChangedUtc(Path.Combine(_dir, "fehlt.md"));
        _disk.Measure(@"\\server\x\a.md");
        Assert.Equal(2, _disk.Files);
        _disk.Begin();
        Assert.Equal(0, _disk.Files);
        _disk.Measure(a);   // aus dem Cache: geprüft ist sie trotzdem
        Assert.Equal(1, _disk.Files);
    }

    [Fact]
    public void Folders_liefert_die_Namen_der_Ordner()   // gone
    {
        Write("p\\F--A\\s.jsonl", "x");
        Write("p\\F--B\\s.jsonl", "x");
        Write("p\\datei.txt", "x");
        var names = _disk.Folders(Path.Combine(_dir, "p"));
        Assert.NotNull(names);
        Assert.Equal(["F--A", "F--B"], names.Order(StringComparer.Ordinal));
        Assert.Contains("f--a", names);   // ohne Groß/Klein
        Assert.Equal(0, _pauses);
        Assert.Empty(_disk.Folders(Path.Combine(_dir, "fehlt"))!);   // fehlt: kein Ordner darin
    }

    [Fact]
    public void Folders_nicht_erlaubt_nicht_lesbar_oder_angehalten_ist_null()
    {
        Assert.Null(_disk.Folders(null));
        Assert.Null(_disk.Folders("relativ"));
        Assert.Null(_disk.Folders(@"\\server\freigabe\projects"));
        Assert.Null(new StatsHintDisk(() => true, _ => true).Folders(_dir));   // Netzlaufwerk
        Assert.Null(_disk.Folders(Write("datei.txt", "x")));   // kein Ordner
        _pauseResult = false;
        _disk.Begin();
        _disk.Measure(Write("a.md", "a"));
        Assert.Null(_disk.Folders(_dir));
    }

    [Fact]
    public void Pause_false_stoppt_und_nichts_wird_mehr_gelesen()
    {
        var a = Write("a.md", "a");
        var b = Write("b.md", "b");
        _pauseResult = false;
        _disk.Begin();
        Assert.False(_disk.Stopped);
        _disk.Measure(a);
        Assert.True(_disk.Stopped);
        Assert.Equal(1, _pauses);
        Assert.Null(_disk.Measure(b));
        Assert.Null(_disk.ChangedUtc(b));
        Assert.Empty(_disk.Skills(_dir));
        Assert.False(_disk.FolderExists(_dir));
        Assert.Equal(1, _pauses);
        _pauseResult = true;
        _disk.Begin();
        Assert.False(_disk.Stopped);
        Assert.NotNull(_disk.Measure(b));
    }
}
