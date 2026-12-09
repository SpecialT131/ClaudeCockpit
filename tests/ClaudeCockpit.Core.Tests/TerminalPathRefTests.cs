// TerminalPathRefTests.cs – Pfadangaben aus Terminaltext
// Zweck: TerminalPathRef.Parse und Resolve; reine Zeichenketten, kein Dateisystem.
// Stand: 2026-12-09
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class TerminalPathRefTests
{
    [Theory]
    [InlineData("docs/plan.md:12:5", "docs/plan.md", 12, 5)]
    [InlineData("docs/plan.md:12", "docs/plan.md", 12, null)]
    [InlineData("`src\\App.cs`", "src\\App.cs", null, null)]
    [InlineData("\"F:\\Meine Projekte\\Prüfung.md\"", "F:\\Meine Projekte\\Prüfung.md", null, null)]
    [InlineData("C:\\x\\a.cs:7:2", "C:\\x\\a.cs", 7, 2)]
    [InlineData("C:\\x\\a.cs", "C:\\x\\a.cs", null, null)]
    [InlineData("a.md:0", "a.md:0", null, null)]
    [InlineData("a.md:3:0", "a.md:3:0", null, null)]
    [InlineData("C:12", "C:12", null, null)]
    [InlineData("a.md:١٢", "a.md:١٢", null, null)]   // arabisch-indische Ziffern: kein Zeilentrenner, kein Fehler
    public void Parse_Faelle(string text, string path, int? line, int? col)
    {
        var r = TerminalPathRef.Parse(text);
        Assert.NotNull(r);
        Assert.Equal(path, r!.Path);
        Assert.Equal(line, r.Line);
        Assert.Equal(col, r.Column);
    }

    [Theory]
    [InlineData("C:")] [InlineData("")] [InlineData("   ")] [InlineData("\"\"")] [InlineData(null)]
    public void Parse_null(string? text) => Assert.Null(TerminalPathRef.Parse(text));

    [Fact]
    public void Resolve_relativ_gegen_workDir() =>
        Assert.Equal(@"C:\proj\docs\plan.md", TerminalPathRef.Resolve(new("docs/plan.md", null, null), @"C:\proj"));

    [Fact]
    public void Resolve_Punkte_nach_Normalisierung() =>
        Assert.Equal(@"C:\other\x.md", TerminalPathRef.Resolve(new(@"..\other\x.md", null, null), @"C:\proj\"));

    [Fact]
    public void Resolve_absolut() =>
        Assert.Equal(@"D:\a\b.md", TerminalPathRef.Resolve(new(@"D:\a\b.md", 3, null), @"C:\proj"));

    [Theory]
    [InlineData(@"\\server\x")] [InlineData(@"\\?\C:\x")] [InlineData(@"\\.\NUL")] [InlineData(@"\x\y")]
    [InlineData("C:foo")] [InlineData(@"C:\x\a.md:strom")] [InlineData("a*b")] [InlineData("file:///C:/x.md")] [InlineData("")]
    public void Resolve_gesperrt(string p) => Assert.Null(TerminalPathRef.Resolve(new(p, null, null), @"C:\proj"));

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData(@"proj\x")] [InlineData(@"\\server\share")]
    public void Resolve_relativ_ohne_gueltigen_workDir(string? wd) =>
        Assert.Null(TerminalPathRef.Resolve(new("a.md", null, null), wd));

    [Fact]
    public void Resolve_Geraetename_relativ() =>
        Assert.Null(TerminalPathRef.Resolve(new("NUL", null, null), @"C:\proj"));
}
