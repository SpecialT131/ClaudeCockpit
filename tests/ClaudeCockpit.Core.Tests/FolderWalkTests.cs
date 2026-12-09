// FolderWalkTests.cs – Dateiliste der Ordnersuche aus dem Dateisystem (FolderWalk.List) und aus git (FromGit: ohne
//                      Einträge unter Links und Platzhaltern, Grenze), Attribute aus der Auflistung (FileAttributeCache)
//                      und das Öffnen einer Datei für die Inhaltssuche (OpenContent)
// Stand: 2026-10-25
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Files;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Core.Tests;

public sealed class FolderWalkTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly TempDir _outside = new();
    private readonly List<string> _junctions = [];
    private int _finalPathCalls;

    public void Dispose()
    {
        // Ein Ordner mit einer Junction von mklink lässt sich nicht rekursiv löschen (UnauthorizedAccessException,
        // gemessen); die Junction selbst schon – das Ziel bleibt.
        foreach (var junction in _junctions)
        {
            try { Directory.Delete(junction); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _dir.Dispose();
        _outside.Dispose();
    }

    private string Root => _dir.Root;

    private string Write(string relative, string text = "inhalt")
    {
        var path = _dir.Combine(relative.Split('\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private string? FinalPathOf(SafeFileHandle handle)
    {
        _finalPathCalls++;
        return FinalPathProbe.Of(handle);
    }

    private string RootFinal => FinalPathProbe.OfDirectory(Root) ?? throw new InvalidOperationException("Endpfad des Temp-Ordners fehlt");

    private List<string> Relative(FolderFiles files) =>
        [.. files.Files.Select(f => SessionPaths.Relative(f, Root) ?? "<außerhalb> " + f).Order(StringComparer.Ordinal)];

    private static string ReadAll(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>Junction über <c>mklink /J</c> (braucht anders als ein symbolischer Link keine Rechte).</summary>
    private void Junction(string link, string target)
    {
        _junctions.Add(link);
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0 && Directory.Exists(link), $"Junction nicht angelegt (Exit {process.ExitCode}).");
    }

    // ------------------------------------------------------------------ eigener Durchlauf

    [Fact]
    public void Durchlauf_listet_Dateien_ohne_ausgelassene_Ordner()   // 13.3, FolderFileList.SkippedFolders
    {
        Write("a.md");
        Write(@"docs\b.md");
        Write(@"docs\deep\c.txt");
        Write(@"bin\x.md");
        Write(@"OBJ\y.md");                // ohne Groß-/Kleinschreibung
        Write(@"node_modules\z.js");
        Write(@".git\config");
        Write(@"src\Bin\w.md");            // auch tiefer
        var files = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None);
        Assert.NotNull(files);
        Assert.Equal(["a.md", @"docs\b.md", @"docs\deep\c.txt"], Relative(files));
        Assert.False(files.Truncated);
        Assert.All(files.Files, f => Assert.Equal(SessionPaths.CheckFilePath(f), f));   // geprüfte Pfade
    }

    [Fact]
    public void Versteckte_Dateien_ja_Systemdateien_nein()
    {
        var hidden = Write(".editorconfig");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var system = Write("sys.md");
        File.SetAttributes(system, FileAttributes.System);
        Write(@"sysdir\inner.md");
        File.SetAttributes(_dir.Combine("sysdir"), FileAttributes.Directory | FileAttributes.System);
        var files = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None)!;
        Assert.Equal([".editorconfig"], Relative(files));
    }

    [Fact]
    public void Junctions_und_Platzhalter_werden_nicht_betreten()   // Ordner mit LinkTarget, Offline/Recall nie betreten
    {
        Directory.CreateDirectory(_outside.Combine("ziel"));
        File.WriteAllText(_outside.Combine("ziel", "x.md"), "außen");
        Write("innen.md");
        Junction(_dir.Combine("link"), _outside.Combine("ziel"));
        Write(@"wolke\f.md");
        File.SetAttributes(_dir.Combine("wolke"), FileAttributes.Directory | FileAttributes.Offline);
        var files = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None)!;
        Assert.Equal(["innen.md"], Relative(files));
    }

    [SymbolicLinkFact]
    public void Symbolische_Links_im_Durchlauf()   // Ordner-Link nie betreten; Datei-Link gelistet, Inhalt nie (OpenContent)
    {
        Directory.CreateDirectory(_outside.Combine("ziel"));
        File.WriteAllText(_outside.Combine("ziel", "x.md"), "außen");
        Write("innen.md");
        Directory.CreateSymbolicLink(_dir.Combine("slink"), _outside.Combine("ziel"));
        File.CreateSymbolicLink(_dir.Combine("s.md"), _dir.Combine("innen.md"));
        var files = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None)!;
        Assert.Equal(["innen.md", "s.md"], Relative(files));
    }

    [Fact]
    public void Namen_die_die_Pfadregel_ändert_werden_übergangen()   // „x.md.“ öffnete sonst „x.md“
    {
        Write("x.md", "andere Datei");
        File.WriteAllText(@"\\?\" + _dir.Combine("x.md."), "Punkt am Ende");   // nur über \\?\ anlegbar
        Directory.CreateDirectory(@"\\?\" + _dir.Combine("ordner "));
        File.WriteAllText(@"\\?\" + _dir.Combine("ordner ", "y.md"), "im Ordner mit Leerzeichen am Ende");
        var files = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None)!;
        Assert.Equal(["x.md"], Relative(files));
        File.Delete(@"\\?\" + _dir.Combine("ordner ", "y.md"));   // sonst scheitert das Löschen des Temp-Ordners
        Directory.Delete(@"\\?\" + _dir.Combine("ordner "));
        File.Delete(@"\\?\" + _dir.Combine("x.md."));
    }

    [Fact]
    public void Grenze_der_Dateien_im_Durchlauf_und_in_der_git_Liste()   // höchstens 200 000, dann gekürzt
    {
        Assert.Equal(200_000, FolderWalk.MaxFiles);
        for (var i = 0; i < 3; i++) Write($@"d{i}\f.md");
        var exact = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None, maxFiles: 3)!;
        Assert.Equal((3, false), (exact.Files.Count, exact.Truncated));
        Write(@"d3\f.md");
        var cut = FolderWalk.List(Root, new FileAttributeCache(), CancellationToken.None, maxFiles: 3)!;
        Assert.Equal((3, true), (cut.Files.Count, cut.Truncated));

        // git-Liste: Einträge, die wegfallen (hier ein fehlender Ordner), zählen nicht zur Grenze.
        string[] list = [_dir.Combine("d0", "f.md"), _dir.Combine("fehlt", "f.md"), _dir.Combine("d1", "f.md"), _dir.Combine("d2", "f.md")];
        var whole = FolderWalk.FromGit(list, Root, new FileAttributeCache(), CancellationToken.None, maxFiles: 3);
        Assert.Equal([@"d0\f.md", @"d1\f.md", @"d2\f.md"], Relative(whole));
        Assert.False(whole.Truncated);
        var lastDropped = FolderWalk.FromGit([.. list.Where(f => !f.Contains("fehlt")), _dir.Combine("fehlt", "f.md")], Root,
                                             new FileAttributeCache(), CancellationToken.None, maxFiles: 3);
        Assert.Equal((3, false), (lastDropped.Files.Count, lastDropped.Truncated));   // auch hinter der Grenze nicht gezählt
        var capped = FolderWalk.FromGit([.. list, _dir.Combine("d3", "f.md")], Root, new FileAttributeCache(), CancellationToken.None, maxFiles: 3);
        Assert.Equal([@"d0\f.md", @"d1\f.md", @"d2\f.md"], Relative(capped));
        Assert.True(capped.Truncated);
        Assert.False(FolderWalk.FromGit(list, Root, new FileAttributeCache(), CancellationToken.None).Truncated);   // Vorgabe: MaxFiles
    }

    // ------------------------------------------------------------------ git-Liste

    [Fact]
    public void git_Liste_ohne_Einträge_unter_Junctions()   // git ls-files steigt in nie verfolgte Junctions ab (gemessen)
    {
        Directory.CreateDirectory(_outside.Combine("ziel", "tief"));
        File.WriteAllText(_outside.Combine("ziel", "x.md"), "außen");
        File.WriteAllText(_outside.Combine("ziel", "tief", "y.md"), "außen, tiefer");
        Write("plan.md");
        Write(@"docs\a.md");
        Junction(_dir.Combine("link"), _outside.Combine("ziel"));
        Junction(_dir.Combine("docs", "innen"), _outside.Combine("ziel"));   // auch tiefer im Arbeitsordner
        string[] fromGit =
        [
            _dir.Combine("link", "tief", "y.md"), _dir.Combine("link", "x.md"), _dir.Combine("plan.md"),
            _dir.Combine("docs", "a.md"), _dir.Combine("docs", "innen", "x.md"), _dir.Combine("docs", "innen", "tief", "y.md"),
            _dir.Combine("plan.md", "x.md"),   // Elternteil ist eine Datei
        ];
        var cache = new FileAttributeCache();
        var files = FolderWalk.FromGit(fromGit, Root, cache, CancellationToken.None);
        Assert.Equal([@"docs\a.md", "plan.md"], Relative(files));
        Assert.False(files.Truncated);
        // Die Ziele wurden nie aufgelistet, und der Cache listet sie auch später nicht auf.
        Assert.Null(cache.Of(_dir.Combine("link", "x.md"), CancellationToken.None));
        Assert.Null(cache.Of(_dir.Combine("link", "tief", "y.md"), CancellationToken.None));
        Assert.Null(cache.Of(_dir.Combine("docs", "innen", "x.md"), CancellationToken.None));
        Assert.False(cache.InPlainFolders(_dir.Combine("link", "tief", "y.md"), Root, CancellationToken.None));
        Assert.NotNull(cache.Of(_dir.Combine("docs", "a.md"), CancellationToken.None));
        Assert.NotNull(cache.Of(_dir.Combine("plan.md"), CancellationToken.None));
    }

    [Fact]
    public void git_Liste_ohne_Einträge_unter_Platzhalter_Ordnern()   // Auflisten holte die Namen aus dem Netz
    {
        Write(@"wolke\f.md");
        Write(@"wolke\tief\g.md");
        Write(@"docs\a.md");
        File.SetAttributes(_dir.Combine("wolke"), FileAttributes.Directory | FileAttributes.Offline);
        var cache = new FileAttributeCache();
        var files = FolderWalk.FromGit(
            [_dir.Combine("wolke", "f.md"), _dir.Combine("wolke", "tief", "g.md"), _dir.Combine("docs", "a.md")], Root, cache,
            CancellationToken.None);
        Assert.Equal([@"docs\a.md"], Relative(files));
        Assert.Null(cache.Of(_dir.Combine("wolke", "f.md"), CancellationToken.None));   // nie aufgelistet
    }

    [Fact]
    public void git_Liste_bei_Namen_die_nur_dotnet_gleich_nennt_gilt_der_strengere_Ordner()
    {
        // NTFS führt „µC“ (U+00B5) und „ΜC“ (U+039C) als verschiedene Namen, OrdinalIgnoreCase nennt sie gleich
        // (SessionPaths, Kopf): Ist einer davon ein Link, fallen beide weg – nie die Attribute des falschen Ordners.
        Directory.CreateDirectory(_outside.Combine("ziel"));
        File.WriteAllText(_outside.Combine("ziel", "x.md"), "außen");
        Write(@"µC\a.md");
        Junction(_dir.Combine("ΜC"), _outside.Combine("ziel"));
        var cache = new FileAttributeCache();
        var files = FolderWalk.FromGit([_dir.Combine("µC", "a.md"), _dir.Combine("ΜC", "x.md")], Root, cache, CancellationToken.None);
        Assert.Empty(files.Files);
        Assert.Null(cache.Of(_dir.Combine("ΜC", "x.md"), CancellationToken.None));
    }

    [Fact]
    public void git_Liste_bricht_ab()
    {
        Write(@"docs\a.md");
        Assert.Throws<OperationCanceledException>(() =>
            FolderWalk.FromGit([_dir.Combine("docs", "a.md")], Root, new FileAttributeCache(), new CancellationToken(true)));
    }

    [Fact]
    public void Arbeitsordner_nicht_lesbar_oder_gesperrt()
    {
        Assert.Null(FolderWalk.List(_dir.Combine("fehlt"), new FileAttributeCache(), CancellationToken.None));
        Assert.Null(FolderWalk.List(Write("datei.md"), new FileAttributeCache(), CancellationToken.None));
        Assert.Null(FolderWalk.List(@"\\server\share", new FileAttributeCache(), CancellationToken.None));   // Pfadregel
    }

    [Fact]
    public void Durchlauf_bricht_ab()
    {
        Write("a.md");
        Assert.Throws<OperationCanceledException>(() => FolderWalk.List(Root, new FileAttributeCache(), new CancellationToken(true)));
    }

    // ------------------------------------------------------------------ Attribute aus der Auflistung

    [Fact]
    public void Attribute_aus_dem_Durchlauf_bleiben_gemerkt()
    {
        var hidden = Write("h.md");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var cache = new FileAttributeCache();
        FolderWalk.List(Root, cache, CancellationToken.None);
        File.Delete(hidden);   // ohne neues Auflisten: der gemerkte Wert gilt
        Assert.Equal(FileAttributes.Hidden, cache.Of(hidden, CancellationToken.None));
    }

    [Fact]
    public void Attribute_der_git_Liste_aus_einer_Auflistung_je_Ordner()   // RecallOnOpen nur in Auflistungen (Microsoft Learn)
    {
        var offline = Write(@"docs\Doc.md");
        File.SetAttributes(offline, FileAttributes.Offline);
        var other = Write(@"andere\o.md");
        var top = Write("oben.md");                                 // direkt im Arbeitsordner: kein Ordner zu prüfen
        var cache = new FileAttributeCache();
        var asked = _dir.Combine("docs", "doc.md");                // andere Schreibweise
        Assert.Null(cache.Of(asked, CancellationToken.None));       // Ordner noch nicht geprüft: nie aufgelistet
        Assert.True(cache.InPlainFolders(asked, Root, CancellationToken.None));
        Assert.Equal(FileAttributes.Offline, cache.Of(asked, CancellationToken.None));
        var later = Write(@"docs\neu.md");                          // nach der Auflistung angelegt: gilt als fehlend
        Assert.Null(cache.Of(later, CancellationToken.None));
        Assert.False(cache.InPlainFolders(_dir.Combine("fehlt", "x.md"), Root, CancellationToken.None));
        Assert.Null(cache.Of(_dir.Combine("fehlt", "x.md"), CancellationToken.None));
        Assert.Null(cache.Of(other, CancellationToken.None));
        Assert.True(cache.InPlainFolders(other, Root, CancellationToken.None));
        Assert.NotNull(cache.Of(other, CancellationToken.None));
        Assert.True(cache.InPlainFolders(top, Root, CancellationToken.None));
        Assert.NotNull(cache.Of(top, CancellationToken.None));
        Assert.False(cache.InPlainFolders(@"C:\anderswo\x.md", Root, CancellationToken.None));   // nicht unter der Wurzel
        Assert.Throws<OperationCanceledException>(() => new FileAttributeCache().Of(offline, new CancellationToken(true)));
        Assert.Throws<OperationCanceledException>(() => new FileAttributeCache().InPlainFolders(offline, Root, new CancellationToken(true)));
    }

    // ------------------------------------------------------------------ Öffnen für die Inhaltssuche

    [Fact]
    public void OpenContent_liest_eine_Datei_im_Arbeitsordner()
    {
        var path = Write("a.md", "Zeile mit runbook");
        using var stream = FolderWalk.OpenContent(path, FileAttributes.Archive, FinalPathOf, RootFinal, _ => false);
        Assert.NotNull(stream);
        Assert.Equal("Zeile mit runbook", ReadAll(stream));
        Assert.Equal(1, _finalPathCalls);
    }

    [Theory]
    [InlineData(0x10)]          // Ordner (Gitlink aus der git-Liste)
    [InlineData(0x1000)]        // Offline
    [InlineData(0x40000)]       // RecallOnOpen
    [InlineData(0x400000)]      // RecallOnDataAccess
    [InlineData(0x400620)]      // RecallOnDataAccess mit Archiv, Sparse, Reparse (Cloud-Platzhalter)
    public void OpenContent_öffnet_nie_Ordner_und_Platzhalter(int attributes)
    {
        var path = Write("a.md");
        Assert.Null(FolderWalk.OpenContent(path, (FileAttributes)attributes, FinalPathOf, RootFinal, _ => true));
        Assert.Null(FolderWalk.OpenContent(path, null, FinalPathOf, RootFinal, _ => true));   // unbekannt: fehlt
        Assert.Equal(0, _finalPathCalls);   // nie geöffnet
        Assert.True(FolderWalk.NeverOpen((FileAttributes)attributes));
        Assert.False(FolderWalk.NeverOpen(FileAttributes.Archive | FileAttributes.ReparsePoint | FileAttributes.Hidden));
    }

    [Fact]
    public void OpenContent_Endpfad_außerhalb_nur_als_Workfile()   // Junction im Arbeitsordner nach außen
    {
        Directory.CreateDirectory(_outside.Combine("ziel"));
        File.WriteAllText(_outside.Combine("ziel", "x.md"), "außen");
        Junction(_dir.Combine("link"), _outside.Combine("ziel"));
        var path = _dir.Combine("link", "x.md");
        // Die Suche bekäme diese Datei nie; hier gilt der Test der Endpfad-Regel selbst.
        FileAttributes? attributes = File.GetAttributes(path);

        Assert.Null(FolderWalk.OpenContent(path, attributes, FinalPathOf, RootFinal, _ => false));
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // Handle wieder frei
        Assert.Null(FolderWalk.OpenContent(path, attributes, FinalPathOf, null, _ => false));   // ohne Endpfad der Wurzel
        using var asWorkfile = FolderWalk.OpenContent(path, attributes, FinalPathOf, RootFinal, p => p == path);
        Assert.Equal("außen", ReadAll(asWorkfile!));
    }

    [SymbolicLinkFact]
    public void OpenContent_übergeht_symbolische_Links()
    {
        var target = Write("t.md", "ziel");
        var link = _dir.Combine("s.md");
        File.CreateSymbolicLink(link, target);   // auch nach innen: übergangen
        var cache = new FileAttributeCache();
        Assert.True(cache.InPlainFolders(link, Root, CancellationToken.None));
        var attributes = cache.Of(link, CancellationToken.None);
        Assert.True(attributes!.Value.HasFlag(FileAttributes.ReparsePoint));
        Assert.Null(FolderWalk.OpenContent(link, attributes, FinalPathOf, RootFinal, _ => true));
        Assert.Equal(0, _finalPathCalls);
    }

    [Fact]
    public void OpenContent_liest_andere_Reparse_Punkte()   // etwa eine geladene Cloud-Datei: kein Link, gelesen
    {
        var target = Write("t.md", "ziel");
        using var other = FolderWalk.OpenContent(target, FileAttributes.Archive | FileAttributes.ReparsePoint, FinalPathOf, RootFinal, _ => false);
        Assert.Equal("ziel", ReadAll(other!));
    }

    [Fact]
    public void OpenContent_fehlend_oder_gesperrt_ist_übergangen()
    {
        Assert.Null(FolderWalk.OpenContent(_dir.Combine("fehlt.md"), FileAttributes.Archive, FinalPathOf, RootFinal, _ => true));
        var locked = Write("locked.md");
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Null(FolderWalk.OpenContent(locked, FileAttributes.Archive, FinalPathOf, RootFinal, _ => true));
        Assert.Equal(0, _finalPathCalls);
    }
}

/// <summary>
/// Fakt, der symbolische Links anlegt: übersprungen, wenn dieser Rechner es nicht erlaubt. xunit 2 kennt kein <c>Assert.Skip</c>; der Grund steht deshalb schon beim
/// Erkennen der Tests in <see cref="FactAttribute.Skip"/> (die Eigenschaft liest xunit aus dem Attribut selbst).
/// </summary>
public sealed class SymbolicLinkFactAttribute : FactAttribute
{
    public SymbolicLinkFactAttribute()
    {
        if (!SymbolicLinks.CanCreate)
            Skip = "Symbolische Links brauchen Adminrechte oder den Entwicklermodus; auf diesem Rechner nicht erlaubt.";
    }
}

/// <summary>Einmal je Testlauf geprüft: Lässt sich ein symbolischer Link anlegen (Versuch in einem eigenen Temp-Ordner)?</summary>
internal static class SymbolicLinks
{
    private static readonly Lazy<bool> Probe = new(() =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "cockpit-tests-symlink-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var target = Path.Combine(dir, "ziel.txt");
            File.WriteAllText(target, "");
            File.CreateSymbolicLink(Path.Combine(dir, "link.txt"), target);   // ohne Recht: IOException (1314)
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    });

    public static bool CanCreate => Probe.Value;
}

/// <summary>Endpfade wie <c>Platform/FinalPath.cs</c> der App (<c>GetFinalPathNameByHandleW</c> mit Flags 0, Ordner
/// über <c>CreateFileW</c> mit <c>FILE_FLAG_BACKUP_SEMANTICS</c>); nur für die Tests.</summary>
internal static class FinalPathProbe
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition,
                                                     uint flags, IntPtr template);

    public static string? Of(SafeFileHandle handle)
    {
        var buffer = new char[4096];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length);
    }

    public static string? OfDirectory(string directory)
    {
        using var handle = CreateFileW(directory, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);   // OPEN_EXISTING, BACKUP_SEMANTICS
        return handle.IsInvalid ? null : Of(handle);
    }
}
