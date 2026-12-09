// FolderSearchRunTests.cs – Ordnersuche als reiner Durchlauf (FolderSearchRun), Bildformat an den ersten Bytes
//                           (ImageSniff) und die Texte der Vorschau und der Ordnersuche (HostTexts)
// Stand: 2026-10-25
using System.Text;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class FolderSearchRunTests
{
    private TimeSpan _mono = TimeSpan.Zero;

    private static MemoryStream Text(string text) => new(Encoding.UTF8.GetBytes(text));

    /// <summary>Text mit <paramref name="count"/> Zeilen, die alle <paramref name="word"/> enthalten.</summary>
    private static MemoryStream Hits(int count, string word = "runbook") =>
        Text(string.Concat(Enumerable.Range(1, count).Select(i => $"Zeile {i} {word}\n")));

    private FolderSearchRun Run(string query = "runbook", int id = 1) => new(id, query, @"C:\p", _ => false, () => _mono);

    private static List<(string RelPath, int HitCount, int Lines)> ContentOf(params SearchBatch?[] batches) =>
        [.. batches.Where(b => b is not null).SelectMany(b => b!.Content).Select(h => (h.RelPath, h.HitCount, h.Hits.Count))];

    [Fact]
    public void Namen_zuerst_mit_Rang_und_Abzeichen()
    {
        var run = new FolderSearchRun(7, "runbook", @"C:\p", p => p == @"C:\p\src\Runbook.cs", () => _mono);
        var b = run.MatchNames([@"C:\p\docs\runbooks\release.md", @"C:\p\src\Runbook.cs", @"C:\p\README.md", @"C:\anders\runbook.md"]);
        Assert.Equal([("docs\\runbooks\\release.md", 1, false), ("src\\Runbook.cs", 2, true)], b.Names.Select(n => (n.RelPath, n.NameRank, n.InSession)));
        Assert.Equal((7, false, 0), (b.Id, b.Done, b.Scanned));   // außerhalb des Arbeitsordners: übergangen
        Assert.Equal((@"C:\p\src\Runbook.cs", 0, 0), (b.Names[1].Path, b.Names[1].HitCount, b.Names[1].Hits.Count));
        Assert.Empty(b.Content);
        Assert.False(b.Truncated);
        Assert.Null(b.Error);
    }

    [Fact]
    public void Inhalt_ohne_Groß_Kleinschreibung_höchstens_alle_250_ms()
    {
        var run = new FolderSearchRun(1, "runbook", @"C:\p", _ => false, () => _mono);
        run.MatchNames([]);
        Assert.Null(run.ScanContent(@"C:\p\a.txt", Text("eins\nZwei RUNBOOK drei\n"), default));   // noch nicht fällig
        _mono += TimeSpan.FromMilliseconds(250);
        var hit = Assert.Single(run.ScanContent(@"C:\p\b.txt", Text("nichts"), default)!.Content);
        Assert.Equal((@"a.txt", 0, 1, 2, "Zwei RUNBOOK drei", 5, 7), (hit.RelPath, hit.NameRank, hit.HitCount, hit.Hits[0].Line, hit.Hits[0].Snippet, hit.Hits[0].MatchStart, hit.Hits[0].MatchLength));
        var end = run.Finish(null, listTruncated: false);
        Assert.Equal((true, false, 2, (string?)null), (end.Done, end.Truncated, end.Scanned, end.Error));
    }

    [Fact]
    public void Fälliger_Batch_auch_ohne_neuen_Treffer()   // aktualisiert scanned
    {
        var run = Run();
        run.MatchNames([]);
        _mono += TimeSpan.FromMilliseconds(300);
        var b = run.ScanContent(@"C:\p\a.txt", Text("nichts"), default);
        Assert.NotNull(b);
        Assert.Equal((0, 0, 1, false), (b.Names.Count, b.Content.Count, b.Scanned, b.Done));
        Assert.Null(run.ScanContent(@"C:\p\b.txt", Text("nichts"), default));   // 0 ms nach dem letzten Batch
    }

    [Fact]
    public void Übersprungen_und_gezählt()
    {
        var run = Run();
        run.MatchNames([]);
        byte[] binary = [.. Encoding.UTF8.GetBytes("runbook "), 0x00, .. Encoding.UTF8.GetBytes(" runbook")];
        var batches = new List<SearchBatch?>
        {
            run.ScanContent(@"C:\p\bin.md", new MemoryStream(binary), default),                                  // NUL im Kopf
            run.ScanContent(@"C:\p\gross.log", new ThrowingStream(SearchLimits.MaxContentFileBytes + 1, mustNotRead: true), default),   // nie gelesen
            run.ScanContent(@"C:\p\link.md", null, default),                                                     // vom Host übergangen
        };
        Assert.Empty(ContentOf([.. batches]));
        var end = run.Finish(null, false);
        Assert.Equal((3, 0), (end.Scanned, end.Content.Count));

        var utf16 = Run();
        utf16.MatchNames([]);
        var text = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        utf16.ScanContent(@"C:\p\u16.txt", new MemoryStream([.. text.GetPreamble(), .. text.GetBytes("eins\nzwei Runbook\n")]), default);
        var hit = Assert.Single(utf16.Finish(null, false).Content);   // UTF-16 mit BOM: gelesen, nicht binär
        Assert.Equal(("u16.txt", 2, "zwei Runbook"), (hit.RelPath, hit.Hits[0].Line, hit.Hits[0].Snippet));
    }

    [Fact]
    public void Datei_genau_an_der_Grenze_wird_gelesen()
    {
        var run = Run();
        run.MatchNames([]);
        var bytes = new byte[SearchLimits.MaxContentFileBytes];
        bytes.AsSpan().Fill((byte)'x');
        "runbook"u8.CopyTo(bytes.AsSpan(bytes.Length - 7));
        run.ScanContent(@"C:\p\genau.txt", new MemoryStream(bytes), default);
        run.ScanContent(@"C:\p\wächst.txt", new NoSeekStream([.. bytes, (byte)'\n']), default);   // ohne Länge: gelesen, zu groß
        Assert.Equal([("genau.txt", 1, 1)], ContentOf(run.Finish(null, false)));
    }

    [Fact]
    public void Lesefehler_überspringt_die_Datei()
    {
        var run = Run();
        run.MatchNames([]);
        run.ScanContent(@"C:\p\weg.txt", new ThrowingStream(10, mustNotRead: false), default);   // IOException beim Lesen
        run.ScanContent(@"C:\p\da.txt", Text("runbook"), default);
        var end = run.Finish(null, false);
        Assert.Equal([("da.txt", 1, 1)], ContentOf(end));
        Assert.Equal(2, end.Scanned);
    }

    [Fact]
    public void Abbruch_beim_Lesen()
    {
        var run = Run();
        run.MatchNames([]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => run.ScanContent(@"C:\p\a.txt", Text("runbook"), cts.Token));
    }

    [Fact]
    public void Grenzen()
    {
        var run = Run();
        var names = run.MatchNames([.. Enumerable.Range(0, 150).Select(i => $@"C:\p\runbook-{i:D3}.md")]);
        Assert.Equal(FolderSearchRun.MaxNameHits, names.Names.Count);
        Assert.Equal(100, FolderSearchRun.MaxNameHits);
        Assert.True(names.Truncated);                           // mehr Namen gefunden als gezeigt
        Assert.False(run.Full);

        var batches = new List<SearchBatch?>();
        for (var i = 0; i < 5; i++)
        {
            Assert.False(run.Full);
            batches.Add(run.ScanContent($@"C:\p\inhalt{i}.txt", Hits(20), default));
        }
        Assert.True(run.Full);                                  // 100 Namen + 5 × 20 Zeilen = 200
        batches.Add(run.ScanContent(@"C:\p\danach.txt", Hits(20), default));
        var end = run.Finish(null, listTruncated: false);
        var content = ContentOf([.. batches, end]);
        Assert.Equal(5, content.Count);
        Assert.Equal(SearchLimits.MaxResults, names.Names.Count + content.Sum(c => c.Lines));
        Assert.DoesNotContain(content, c => c.RelPath == "danach.txt");
        Assert.True(end.Truncated);

        var few = Run("selten");
        few.MatchNames([@"C:\p\a.md"]);
        Assert.True(few.Finish(null, listTruncated: true).Truncated);   // Liste gekürzt, auch ohne erreichte Grenze
        var none = Run("selten");
        none.MatchNames([@"C:\p\a.md"]);
        Assert.False(none.Finish(null, listTruncated: false).Truncated);
    }

    [Fact]
    public void Trefferzahl_je_Datei_zeigt_weitere()   // 21 = „20+“, gezählt werden nur gelieferte
    {
        var run = Run();
        run.MatchNames([]);
        run.ScanContent(@"C:\p\viele.txt", Hits(30), default);
        run.ScanContent(@"C:\p\genau.txt", Hits(20), default);
        Assert.Equal([("viele.txt", 21, 20), ("genau.txt", 20, 20)], ContentOf(run.Finish(null, false)));

        // Rest kleiner als MaxHitsPerFile: höchstens der Rest geliefert, einer mehr gesucht.
        var full = Run();
        full.MatchNames([]);
        for (var i = 0; i < 9; i++) full.ScanContent($@"C:\p\f{i}.txt", Hits(20), default);   // 180
        full.ScanContent(@"C:\p\rest.txt", Hits(30), default);
        var end = full.Finish(null, false);
        Assert.Equal(("rest.txt", 21, 20), ContentOf(end)[^1]);
        Assert.True(full.Full);

        var partial = Run();
        partial.MatchNames([]);
        for (var i = 0; i < 9; i++) partial.ScanContent($@"C:\p\f{i}.txt", Hits(20), default);   // 180
        partial.ScanContent(@"C:\p\a.txt", Hits(15), default);                                 // 195
        partial.ScanContent(@"C:\p\b.txt", Hits(8), default);                                  // Rest 5: 5 geliefert, 6 gefunden
        var last = partial.Finish(null, false);
        Assert.Equal(("b.txt", 6, 5), ContentOf(last)[^1]);
        Assert.True(partial.Full);
        Assert.True(last.Truncated);
    }

    [Fact]
    public void Jeder_Batch_nur_neue_Treffer()
    {
        var run = Run();
        var names = run.MatchNames([@"C:\p\runbook.md"]);
        run.ScanContent(@"C:\p\a.txt", Text("runbook"), default);
        _mono += TimeSpan.FromMilliseconds(250);
        var first = run.ScanContent(@"C:\p\b.txt", Text("runbook"), default);
        run.ScanContent(@"C:\p\c.txt", Text("runbook"), default);
        _mono += TimeSpan.FromMilliseconds(250);
        var second = run.ScanContent(@"C:\p\d.txt", Text("runbook"), default);
        Assert.Equal(["runbook.md"], names.Names.Select(n => n.RelPath));
        Assert.Equal(["a.txt", "b.txt"], first!.Content.Select(c => c.RelPath));
        Assert.Equal(["c.txt", "d.txt"], second!.Content.Select(c => c.RelPath));
        Assert.Empty(first.Names);
        Assert.Empty(second.Names);
        Assert.Equal((2, 4), (first.Scanned, second.Scanned));

        var end = run.Finish("Arbeitsordner nicht lesbar.", false);
        Assert.Equal((true, "Arbeitsordner nicht lesbar.", 0, 0, 4), (end.Done, end.Error, end.Names.Count, end.Content.Count, end.Scanned));
    }

    [Fact]
    public void Inhaltstreffer_kennen_Workfiles_und_Grenzen_des_Arbeitsordners()
    {
        var run = new FolderSearchRun(3, "runbook", @"C:\p\", p => p == @"C:\p\w.md", () => _mono);   // Wurzel mit „\“
        run.MatchNames([]);
        run.ScanContent(@"C:\p\w.md", Text("runbook"), default);
        run.ScanContent(@"C:\p2\x.md", Text("runbook"), default);   // Geschwisterordner: nicht darunter
        run.ScanContent(@"C:\p", Text("runbook"), default);         // die Wurzel selbst
        var end = run.Finish(null, false);
        var hit = Assert.Single(end.Content);
        Assert.Equal((@"C:\p\w.md", "w.md", true, 3), (hit.Path, hit.RelPath, hit.InSession, end.Id));
        Assert.Equal(3, end.Scanned);
    }

    [Fact]
    public void Ohne_Arbeitsordner_findet_nichts()   // gesperrter Arbeitsordner: die App meldet nur Finish(SearchRootDenied)
    {
        var run = new FolderSearchRun(2, "runbook", null, _ => true, () => _mono);
        Assert.Empty(run.MatchNames([@"C:\p\runbook.md"]).Names);
        run.ScanContent(@"C:\p\a.txt", Text("runbook"), default);
        var end = run.Finish(HostTexts.SearchRootDenied, false);
        Assert.Equal((true, HostTexts.SearchRootDenied, 0), (end.Done, end.Error, end.Content.Count));
    }

    [Fact]
    public void Leere_Suche_findet_nichts()
    {
        var run = Run("");
        Assert.Empty(run.MatchNames([@"C:\p\a.md"]).Names);
        run.ScanContent(@"C:\p\a.md", Text("alles"), default);
        Assert.Empty(run.Finish(null, false).Content);
    }

    [Fact]
    public void Texte_der_Vorschau_und_der_Ordnersuche()
    {
        Assert.Equal("außerhalb des Arbeitsordners", SessionPaths.OutsideRoot);   // statt eines eigenen PreviewOutside
        Assert.Equal("von einem anderen Programm gesperrt", HostTexts.PreviewLocked);
        Assert.Equal("kein Zugriff", HostTexts.PreviewNoAccess);
        Assert.Equal("ein Ordner, keine Datei", HostTexts.PreviewFolder);
        // neutral: null steht auch für Gerätepfade und andere gesperrte Formen
        Assert.Equal("Der Arbeitsordner lässt sich nicht durchsuchen (kein lokales Laufwerk).", HostTexts.SearchRootDenied);
        Assert.Equal("Arbeitsordner nicht lesbar.", HostTexts.SearchRootUnreadable);
        Assert.Equal("Suche abgebrochen: Fehler beim Lesen des Ordners.", HostTexts.SearchFailed);
    }

    /// <summary>Suchbarer Strom gegebener Länge, dessen Lesen immer wirft: mit <paramref name="mustNotRead"/> eine
    /// Ausnahme, die FolderSearchRun nicht abfängt (ein Lesen ließe den Test scheitern), sonst eine IOException (Umgang
    /// mit Lesefehlern).</summary>
    private sealed class ThrowingStream(long length, bool mustNotRead) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }
        public override int Read(byte[] buffer, int offset, int count) =>
            throw (mustNotRead ? new InvalidOperationException("darf nicht gelesen werden (Test)") : new IOException("Lesefehler (Test)"));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class NoSeekStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }
}

public sealed class ImageSniffTests
{
    [Theory]
    [InlineData("89504E470D0A1A0A", "image/png")]
    [InlineData("89504E470D0A1A0A0000000D49484452", "image/png")]
    [InlineData("FFD8FFE0", "image/jpeg")]
    [InlineData("FFD8FFE1", "image/jpeg")]
    [InlineData("474946383761", "image/gif")]
    [InlineData("474946383961", "image/gif")]
    [InlineData("524946462400000057454250", "image/webp")]        // RIFF + 4 Bytes + WEBP
    [InlineData("3C737667", null)]                                // <svg
    [InlineData("3C3F786D6C", null)]                              // <?xml
    [InlineData("424D", null)]                                    // BMP
    [InlineData("", null)]
    [InlineData("89504E", null)]                                  // 3 Bytes PNG-Anfang
    [InlineData("474946383861", null)]
    [InlineData("524946462400000057415645", null)]                // RIFF … WAVE
    public void MimeOf(string hex, string? expected)
    {
        Assert.Equal(expected, ImageSniff.MimeOf(Convert.FromHexString(hex)));
    }

    [Fact]
    public void Grenzen_der_Bilder()
    {
        Assert.Equal(5 * 1024 * 1024, ImageSniff.MaxBytes);
        Assert.Equal(12, ImageSniff.HeadBytes);   // so viele Bytes braucht MimeOf (WebP)
    }
}
