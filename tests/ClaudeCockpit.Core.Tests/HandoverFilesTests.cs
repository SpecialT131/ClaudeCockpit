// Zweck: WriteAtomic (ohne Reste, mit offenem Leser, mit kurz gesperrtem Ziel), ReadShared, ReadCapped, ListTop, MutexName.
//        Dateitests nur in Wegwerf-Ordnern unter %TEMP%.
// Stand: 2026-12-21
using System.Text;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-hfiles-" + Guid.NewGuid().ToString("N"));

    public HandoverFilesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void WriteAtomic_ersetzt_ohne_Reste()
    {
        var path = Path.Combine(_dir, "x.json");
        File.WriteAllText(path, "alt");
        HandoverFiles.WriteAtomic(path, "neu"u8);
        Assert.Equal("neu", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void WriteAtomic_ersetzt_während_ein_Leser_offen_ist()
    {
        var path = Path.Combine(_dir, "x.json");
        File.WriteAllText(path, "alt");
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            HandoverFiles.WriteAtomic(path, "neu"u8);
        Assert.Equal("neu", File.ReadAllText(path));
    }

    [Fact]
    public void WriteAtomic_wiederholt_bei_kurz_gesperrtem_Ziel()
    {
        var path = Path.Combine(_dir, "x.json");
        File.WriteAllText(path, "alt");
        var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = new Thread(() => { Thread.Sleep(70); locked.Dispose(); });
        release.Start();
        HandoverFiles.WriteAtomic(path, "neu"u8);
        release.Join();
        Assert.Equal("neu", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Fact]
    public void ReadShared_Fälle()
    {
        Assert.Null(HandoverFiles.ReadShared(Path.Combine(_dir, "fehlt.json")));
        Assert.Null(HandoverFiles.ReadShared(Path.Combine(_dir, "kein", "Ordner.json")));
        var path = Path.Combine(_dir, "a.json");
        File.WriteAllBytes(path, [1, 2, 3]);
        Assert.Equal([1, 2, 3], HandoverFiles.ReadShared(path));
        Assert.Null(HandoverFiles.ReadShared(path, maxBytes: 2));
        using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Assert.Equal([1, 2, 3], HandoverFiles.ReadShared(path));   // gelesen, obwohl ein Schreiber offen ist
    }

    [Fact]
    public void ReadCapped_über_Grenze_null_und_Strom_leer()
    {
        var over = new MemoryStream(new byte[HandoverFiles.MaxStdinBytes + 1]);
        Assert.Null(HandoverFiles.ReadCapped(over, HandoverFiles.MaxStdinBytes));
        Assert.Equal(over.Length, over.Position);

        var exact = new MemoryStream(new byte[HandoverFiles.MaxStdinBytes]);
        Assert.Equal(HandoverFiles.MaxStdinBytes, HandoverFiles.ReadCapped(exact, HandoverFiles.MaxStdinBytes)!.Length);
    }

    [Fact]
    public void ListTop_nur_oberste_Ebene()
    {
        File.WriteAllText(Path.Combine(_dir, "a.md"), "x");
        File.WriteAllText(Path.Combine(_dir, "b.txt"), "x");
        Directory.CreateDirectory(Path.Combine(_dir, "archive"));
        File.WriteAllText(Path.Combine(_dir, "archive", "c.md"), "x");
        var list = HandoverFiles.ListTop(_dir);
        Assert.Equal(["a.md"], list.Select(f => f.Name));
        Assert.Empty(HandoverFiles.ListTop(Path.Combine(_dir, "fehlt")));
    }

    [Fact]
    public void ListTop_höchstens_fünfzig_jüngste()
    {
        for (var i = 0; i < 55; i++)
        {
            var p = Path.Combine(_dir, $"r{i:D2}.md");
            File.WriteAllText(p, "x");
            File.SetLastWriteTimeUtc(p, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i));
        }
        var list = HandoverFiles.ListTop(_dir);
        Assert.Equal(50, list.Count);
        Assert.Equal("r54.md", list[0].Name);
        Assert.DoesNotContain(list, f => f.Name == "r04.md");
    }

    [Fact]
    public void MutexName_ohne_Groß_Klein_und_Trenner()
    {
        var a = HandoverFiles.MutexName(@"C:\x\s1");
        Assert.Equal(a, HandoverFiles.MutexName(@"c:\X\S1\"));
        Assert.Matches(new Regex(@"^Local\\ClaudeCockpit\.Handover\.[0-9A-Fa-f]{16}$"), a);
        Assert.NotEqual(a, HandoverFiles.MutexName(@"C:\x\s2"));
    }
}
