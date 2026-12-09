// SmallTextFileTests.cs – der eine Leser kleiner Textdateien in Core (SmallTextFile.Read) und die Antworten, die
//                         GitRepository.ReadSmallText und der AgentTracker (.meta.json, Skript, Workflow-Datei) daraus bilden
// Zweck: vorher zwei Leser mit demselben Kern. Ergebnis Ok, Missing
//        (Datei oder Ordner fehlt), TooLarge (über der Grenze, nicht gelesen), Unreadable (gesperrt, ein Ordner,
//        Lesefehler); Text nur bei Ok. Echte Dateien nur unter Path.GetTempPath() (TempDir).
// Stand: 2026-10-25
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Tests;

public sealed class SmallTextFileTests
{
    [Fact]
    public void Ergebnisse_des_Lesers()
    {
        using var dir = new TempDir();
        var small = dir.Combine("HEAD");
        File.WriteAllText(small, "ref: refs/heads/main\n");
        var exact = dir.Combine("genau");
        File.WriteAllText(exact, new string('y', 100));
        var big = dir.Combine("gross");
        File.WriteAllText(big, new string('x', 101));
        var empty = dir.Combine("leer");
        File.WriteAllBytes(empty, []);

        Assert.Equal((SmallTextResult.Ok, "ref: refs/heads/main\n"), SmallTextFile.Read(small, 100));
        Assert.Equal((SmallTextResult.Ok, new string('y', 100)), SmallTextFile.Read(exact, 100));   // genau die Grenze
        Assert.Equal((SmallTextResult.TooLarge, (string?)null), SmallTextFile.Read(big, 100));
        Assert.Equal((SmallTextResult.Ok, ""), SmallTextFile.Read(empty, 100));
        Assert.Equal((SmallTextResult.Ok, ""), SmallTextFile.Read(empty, 0));
        Assert.Equal((SmallTextResult.Missing, (string?)null), SmallTextFile.Read(dir.Combine("fehlt"), 100));
        Assert.Equal((SmallTextResult.Missing, (string?)null), SmallTextFile.Read(dir.Combine("fehlt", "auch"), 100));   // Ordner fehlt
        Assert.Equal((SmallTextResult.Unreadable, (string?)null), SmallTextFile.Read(dir.Root, 100));   // ein Ordner
    }

    [Fact]
    public void Gesperrt_ist_unlesbar_gleichzeitiges_Schreiben_nicht()
    {
        using var dir = new TempDir();
        var path = dir.Combine("x.json");
        File.WriteAllText(path, "{}");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal((SmallTextResult.Unreadable, (string?)null), SmallTextFile.Read(path, 100));
        // Ein Schreiber, der Lesen und Ersetzen erlaubt (git, Claude): lesbar.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            Assert.Equal((SmallTextResult.Ok, "{}"), SmallTextFile.Read(path, 100));
    }

    [Fact]
    public void UTF8_ersetzend_und_BOM_bleibt_als_Zeichen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("bom.json");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, (byte)'a', 0xFF, (byte)'b']);
        Assert.Equal((SmallTextResult.Ok, "\uFEFFa\uFFFDb"), SmallTextFile.Read(path, 100));
        Assert.Equal((SmallTextResult.Ok, "\uFEFFa\uFFFDb"), SmallTextFile.Read(path, 6));
        Assert.Equal((SmallTextResult.TooLarge, (string?)null), SmallTextFile.Read(path, 5));   // die Grenze zählt Bytes (hier 6)
    }

    [Fact]
    public void Ungültige_Argumente()
    {
        Assert.Throws<ArgumentNullException>(() => SmallTextFile.Read(null!, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SmallTextFile.Read(@"C:\x", -1));
    }

    [Fact]
    public void GitRepository_bildet_seine_Antworten_daraus()   // fehlt → null; sonst unlesbar oder zu groß → „“
    {
        using var dir = new TempDir();
        var big = dir.Combine("gross");
        File.WriteAllText(big, new string('x', 4097));
        Assert.Equal("", GitRepository.ReadSmallText(big));                       // TooLarge
        Assert.Equal("", GitRepository.ReadSmallText(dir.Root));                  // Unreadable
        Assert.Null(GitRepository.ReadSmallText(dir.Combine("fehlt")));          // Missing
    }
}
