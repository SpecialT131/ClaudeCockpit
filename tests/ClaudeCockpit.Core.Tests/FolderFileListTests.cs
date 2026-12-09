// FolderFileListTests.cs – Dateiliste der Ordnersuche aus „git ls-files -z“ und die Ordner des eigenen Durchlaufs
// Stand: 2026-10-25
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class FolderFileListTests
{
    private const string Cwd = @"C:\proj";

    [Fact]
    public void ParseLsFiles_zerlegt_die_z_Ausgabe()
    {
        Assert.Equal([@"C:\proj\docs\plan.md", @"C:\proj\src\a b.cs", @"C:\proj\Ümlaut\ä.txt"],
            FolderFileList.ParseLsFiles("docs/plan.md\0src/a b.cs\0Ümlaut/ä.txt\0", Cwd));
        Assert.Empty(FolderFileList.ParseLsFiles("", Cwd));
        Assert.Empty(FolderFileList.ParseLsFiles("\0\0", Cwd));
    }

    [Fact]
    public void ParseLsFiles_ohne_Doppelte()
    {
        Assert.Equal([@"C:\proj\a.cs"], FolderFileList.ParseLsFiles("a.cs\0a.cs\0A.CS\0", Cwd));   // Konflikt-Stufen
        Assert.Equal([@"C:\proj\b.cs", @"C:\proj\a.cs"], FolderFileList.ParseLsFiles("b.cs\0a.cs\0./b.cs\0", Cwd));   // erste Reihenfolge
        Assert.Equal([@"C:\proj\µ.cs", @"C:\proj\Μ.cs"], FolderFileList.ParseLsFiles("µ.cs\0Μ.cs\0", Cwd));   // Mikro und griechisches My: zwei Dateien auf NTFS
    }

    [Fact]
    public void ParseLsFiles_nur_innerhalb_und_ohne_git()
    {
        Assert.Equal([@"C:\proj\ok.cs"],
            FolderFileList.ParseLsFiles("../x.cs\0C:/abs.cs\0/abs.cs\0a:b.cs\0.git/config\0sub/.git/HEAD\0ok.cs\0", Cwd));
    }

    [Theory]
    [InlineData("a/../../x.cs")]          // über die Wurzel hinaus
    [InlineData("..\\x.cs")]
    [InlineData("..")]
    [InlineData(".")]                     // die Wurzel selbst
    [InlineData("\\abs.cs")]
    [InlineData("//server/share/x.cs")]
    [InlineData("x.cs:strom")]            // alternativer Datenstrom
    [InlineData("sub/.GIT/x")]            // „.git“ ohne Groß-/Kleinschreibung
    [InlineData(".git")]
    [InlineData(".git./config")]          // Punkt am Ende fällt bei der Normalisierung weg → .git\config
    [InlineData("sub/.Git./HEAD")]
    [InlineData("NUL")]                   // Gerätename (Win32 deutet ihn zu \\.\NUL um)
    [InlineData("NUL/.")]                 // … auch erst nach der Normalisierung am Ende (kein Fixpunkt)
    [InlineData("x*.cs")]
    [InlineData("nested/")]               // eingebettetes Repository: git meldet den Ordner mit „/“ am Ende
    [InlineData("sub/nested/")]
    [InlineData("a.cs/")]
    [InlineData("nested\\")]
    [InlineData("nested/...")]            // Punkte am Ende fallen weg, übrig bleibt der Ordner C:\proj\nested\
    public void ParseLsFiles_verwirft(string entry)
    {
        Assert.Empty(FolderFileList.ParseLsFiles(entry + "\0", Cwd));
    }

    [Fact]
    public void ParseLsFiles_Ordner_Eintrag_verdrängt_keine_Datei()
    {
        // „a.cs/“ (Ordner) fällt weg; die Datei „a.cs“ danach bleibt.
        Assert.Equal([@"C:\proj\a.cs"], FolderFileList.ParseLsFiles("a.cs/\0nested/\0a.cs\0", Cwd));
    }

    [Fact]
    public void ParseLsFiles_behält_ähnliche_Namen()
    {
        Assert.Equal([@"C:\proj\.gitignore", @"C:\proj\x.git\y", @"C:\proj\sub\.github\w.yml", @"C:\proj\bin\a.cs"],
            FolderFileList.ParseLsFiles(".gitignore\0x.git/y\0sub/.github/w.yml\0bin/a.cs\0", Cwd));   // bin filtert hier niemand (.gitignore gilt)
    }

    [Fact]
    public void ParseLsFiles_mit_Laufwerkswurzel_und_abschließendem_Trenner()
    {
        Assert.Equal([@"C:\a\b.cs"], FolderFileList.ParseLsFiles("a/b.cs\0", @"C:\"));
        Assert.Equal([@"C:\proj\a\b.cs"], FolderFileList.ParseLsFiles("a/b.cs\0", @"C:\proj\"));
    }

    [Fact]
    public void ParseLsFiles_mit_ungeprüfter_Wurzel_liefert_nichts()
    {
        foreach (var cwd in new[] { "", "C:", @"\\server\share", "proj" })
            Assert.Empty(FolderFileList.ParseLsFiles("a.cs\0", cwd));
    }

    [Fact]
    public void Ausgelassene_Ordner()
    {
        Assert.Equal([".git", "bin", "node_modules", "obj"], FolderFileList.SkippedFolders.Order(StringComparer.Ordinal));
        Assert.True(FolderFileList.SkippedFolders.Contains("BIN"));
        Assert.True(FolderFileList.SkippedFolders.Contains("Node_Modules"));
        Assert.False(FolderFileList.SkippedFolders.Contains("src"));
        Assert.False(FolderFileList.SkippedFolders is ICollection<string> { IsReadOnly: false });   // über einen Cast nicht änderbar
    }
}
