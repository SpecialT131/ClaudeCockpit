// Zweck: nur *.md direkt im Ordner, die 50 jüngsten, je die letzten
//        4 KiB; fehlender Ordner = Missing; UNC, Netzlaufwerk und abgelehnte Pfade = Invalid; nie ein Wurf.
// Stand: 2026-12-11
using System.Text;
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverFolderScanTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
    private static bool NoNet(string _) => false;

    private static string Marker(string id) => $"<!-- handover-complete: {id} -->\n";

    private static HandoverScanResult Scan(TempDir dir, string? folder = null) =>
        HandoverFolderScan.Run(dir.Root, folder ?? SessionSwitchSettings.DefaultFolder, NoNet, Now);

    private static string Folder(TempDir dir)
    {
        var f = dir.Combine(".claude", "handover");
        Directory.CreateDirectory(f);
        return f;
    }

    [Fact]
    public void Liest_nur_md_der_obersten_Ebene()
    {
        using var dir = new TempDir();
        var f = Folder(dir);
        File.WriteAllText(Path.Combine(f, "a.md"), Marker("s-1"));
        File.WriteAllText(Path.Combine(f, "y.txt"), Marker("s-2"));
        Directory.CreateDirectory(Path.Combine(f, "archive"));
        File.WriteAllText(Path.Combine(f, "archive", "x.md"), Marker("s-3"));
        var r = Scan(dir);
        Assert.Equal(HandoverFolderState.Ok, r.State);
        var file = Assert.Single(r.Files);
        Assert.Equal("a.md", file.FileName);
        Assert.Equal("s-1", file.MarkSessionId);
        Assert.Equal(Now, r.ScannedAt);
    }

    [Fact]
    public void Höchstens_50_jüngste()
    {
        using var dir = new TempDir();
        var f = Folder(dir);
        var t0 = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 55; i++)
        {
            var p = Path.Combine(f, $"b{i:00}.md");
            File.WriteAllText(p, "x");
            File.SetLastWriteTimeUtc(p, t0.AddMinutes(i));
        }
        var r = Scan(dir);
        Assert.Equal(HandoverFolderScan.MaxFiles, r.Files.Count);
        Assert.Equal("b54.md", r.Files[0].FileName);
        Assert.Equal("b05.md", r.Files[^1].FileName);
        Assert.Equal(r.Files.OrderByDescending(x => x.Modified).Select(x => x.FileName), r.Files.Select(x => x.FileName));
    }

    [Fact]
    public void Nur_die_letzten_4_KiB()
    {
        using var dir = new TempDir();
        var f = Folder(dir);
        var filler = new string('x', 10 * 1024) + "\n";
        File.WriteAllText(Path.Combine(f, "ende.md"), filler + Marker("s-end"));
        File.WriteAllText(Path.Combine(f, "anfang.md"), Marker("s-start") + filler);
        var r = Scan(dir).Files.ToDictionary(x => x.FileName, x => x.MarkSessionId);
        Assert.Equal("s-end", r["ende.md"]);
        Assert.Null(r["anfang.md"]);
    }

    [Fact]
    public void Datei_kürzer_als_4_KiB()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(Folder(dir), "k.md"), "kurz\n" + Marker("s-k"));
        Assert.Equal("s-k", Assert.Single(Scan(dir).Files).MarkSessionId);
    }

    [Fact]
    public void Angeschnittenes_Mehrbytezeichen_am_Anfang_stört_nicht()
    {
        using var dir = new TempDir();
        var text = new string('ä', 5000) + "\n" + Marker("s-ä");
        File.WriteAllText(Path.Combine(Folder(dir), "u.md"), text, new UTF8Encoding(false));
        Assert.Equal("s-ä", Assert.Single(Scan(dir).Files).MarkSessionId);
    }

    [Fact]
    public void Relativer_und_absoluter_Ordner()
    {
        using var dir = new TempDir();
        var f = Folder(dir);
        File.WriteAllText(Path.Combine(f, "a.md"), Marker("s-1"));
        Assert.Single(Scan(dir, SessionSwitchSettings.DefaultFolder).Files);
        Assert.Single(Scan(dir, f).Files);
        Assert.Equal(f, HandoverFolderScan.Resolve(dir.Root, SessionSwitchSettings.DefaultFolder, NoNet)!.Replace('/', '\\'));
        Assert.Equal(f, HandoverFolderScan.Resolve(dir.Root, f, NoNet));
    }

    [Fact]
    public void Fehlender_Ordner_ist_Missing()
    {
        using var dir = new TempDir();
        var r = Scan(dir);
        Assert.Equal(HandoverFolderState.Missing, r.State);
        Assert.Empty(r.Files);
    }

    [Theory]
    [InlineData(@"\\server\share\h")]
    [InlineData("")]
    [InlineData("a*b")]
    public void Ungültiger_Ordner_ist_Invalid(string folder)
    {
        using var dir = new TempDir();
        var r = HandoverFolderScan.Run(dir.Root, folder, NoNet, Now);
        Assert.Equal(HandoverFolderState.Invalid, r.State);
        Assert.Null(HandoverFolderScan.Resolve(dir.Root, folder, NoNet));
    }

    [Fact]
    public void UNC_und_Netzlaufwerk_sind_Invalid()
    {
        using var dir = new TempDir();
        Folder(dir);
        var r = HandoverFolderScan.Run(dir.Root, SessionSwitchSettings.DefaultFolder, _ => true, Now);
        Assert.Equal(HandoverFolderState.Invalid, r.State);
        Assert.Equal(HandoverFolderState.Invalid, HandoverFolderScan.Run(dir.Root, @"\\server\share\h", NoNet, Now).State);
    }

    [Fact]
    public void Gesperrte_Datei_wird_übersprungen()
    {
        using var dir = new TempDir();
        var f = Folder(dir);
        File.WriteAllText(Path.Combine(f, "frei.md"), Marker("s-1"));
        var gesperrt = Path.Combine(f, "gesperrt.md");
        File.WriteAllText(gesperrt, Marker("s-2"));
        using var hold = new FileStream(gesperrt, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var r = Scan(dir);
        Assert.Equal(HandoverFolderState.Ok, r.State);
        Assert.Equal("frei.md", Assert.Single(r.Files).FileName);
    }

    [Fact]
    public void Ungültiges_UTF8_wirft_nicht()
    {
        using var dir = new TempDir();
        var bytes = new byte[6000];
        Array.Fill(bytes, (byte)0xFF);
        var marker = Encoding.UTF8.GetBytes("\n" + Marker("s-9"));
        marker.CopyTo(bytes, bytes.Length - marker.Length);
        File.WriteAllBytes(Path.Combine(Folder(dir), "kaputt.md"), bytes);
        Assert.Equal("s-9", Assert.Single(Scan(dir).Files).MarkSessionId);
    }
}
