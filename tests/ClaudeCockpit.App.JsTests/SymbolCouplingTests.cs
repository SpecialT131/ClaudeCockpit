// SymbolCouplingTests.cs – Wächter: kein Test vergleicht mit einem Zeichen der Oberfläche
// Stand: 2026-12-08
using System.Text;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.App.JsTests;

public partial class SymbolCouplingTests
{
    private static readonly string[] Marks = ["Zeichen: Claude-Daten", "Zeichen: Fenstertitel", "Zeichen: Abwesenheit"];

    private static readonly string[] Excluded =
    [
        "tests/ClaudeCockpit.App.JsTests/FakeClaude.cs",
        "tests/ConsoleProbe/Program.cs",
        "tests/ClaudeCockpit.Core.Tests/ArtifactFileScanTests.cs",
        "tests/ClaudeCockpit.App.JsTests/SymbolText.cs",
        "tests/ClaudeCockpit.App.JsTests/SymbolTextTests.cs",
        "tests/ClaudeCockpit.App.JsTests/SymbolCouplingTests.cs",
        "tests/ClaudeCockpit.App.JsTests/SymbolCouplingTests.Internal.cs",
        "tests/ClaudeCockpit.App.JsTests/SymbolTextTests.Internal.cs",
    ];

    private static readonly string[] PsTokens =
    [
        "-ceq", "-eq", "-cne", "-ne", "-match", "-cmatch", "-notmatch", "-cnotmatch", "-like", "-clike", "-contains",
        "-replace", "-split", ".StartsWith(", ".EndsWith(", ".Contains(", ".IndexOf(", "===", "!==", "==", ".test(",
        ".includes(", ".startsWith(", ".endsWith(", ".indexOf(", ".match(",
        // weitere Vergleiche und Umformungen.
        "!=", "-notlike", "-cnotlike", "-in ", "-notin ", "-cin ", ".split(", ".replace(",
    ];

    // Beginn eines Here-Strings: @' bzw. @" am Zeilenende nach Leerraum, =, (, , oder am Zeilenanfang – nicht das Ende einer
    // Zeichenkette wie 'a@'.
    private static readonly System.Text.RegularExpressions.Regex PsHereStart =
        new(@"(?:^|[\s=(,])@(['""])$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex PsAssign =
        new(@"^\s*\$[\w:]+\s*=\s*['""@]", System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static string Root { get; } = FindRoot();

    internal static string Combine(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"ClaudeCockpit.slnx nicht gefunden über {AppContext.BaseDirectory}");
    }

    private static bool HasGuarded(string line)
    {
        foreach (var r in line.EnumerateRunes())
            if (SymbolText.Guarded.Contains(r.Value)) return true;
        return false;
    }

    private static bool Marked(string line) => Marks.Any(m => line.Contains(m, StringComparison.Ordinal));

    /// <summary>Die Tests (<c>tests/**/*.cs</c>); sie gehören auch zur GitHub-Fassung.</summary>
    internal static IEnumerable<string> ProductFiles()
    {
        var tests = Path.Combine(Root, "tests");
        foreach (var f in Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(Root, f).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
            yield return rel;
        }
    }

    internal static List<int> FlaggedLines(string rel)
    {
        var lines = File.ReadAllLines(Combine(rel));
        var hits = new List<int>();
        var ps = rel.EndsWith(".ps1", StringComparison.Ordinal);
        var inBlock = false;
        string? hereEnd = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var t = line.Trim();
            if (!ps)
            {
                if (!HasGuarded(line) || Marked(line)) continue;
                if (t.StartsWith("//") || t.StartsWith("*") || t.StartsWith("/*")) continue;
                hits.Add(i + 1);
                continue;
            }
            // PowerShell: Zustand fortschreiben (Blockkommentar, Here-String)
            if (inBlock)
            {
                if (t.Contains("#>")) inBlock = false;
                continue;
            }
            if (hereEnd is not null)
            {
                if (line.StartsWith(hereEnd, StringComparison.Ordinal)) { hereEnd = null; continue; }
                // Inhalt eines Here-Strings: meist JS der Seite; nur die Vergleichszeichen zählen.
                if (HasGuarded(line) && !Marked(line) && !t.StartsWith("//") && PsTokens.Any(tok => line.Contains(tok, StringComparison.Ordinal)))
                    hits.Add(i + 1);
                continue;
            }
            if (t.StartsWith("<#") && !t.Contains("#>")) { inBlock = true; continue; }
            if (t.StartsWith("<#")) continue;
            var here = PsHereStart.Match(t);
            if (here.Success) hereEnd = here.Groups[1].Value == "'" ? "'@" : "\"@";
            if (!HasGuarded(line) || Marked(line) || t.StartsWith("#")) continue;
            if (PsTokens.Any(tok => line.Contains(tok, StringComparison.Ordinal)) || PsAssign.IsMatch(line))
                hits.Add(i + 1);
        }
        return hits;
    }

    [Fact]
    public void Kein_Vergleich_mit_Zeichen_der_Liste() => AssertNoneFlagged(ProductFiles());

    private static void AssertNoneFlagged(IEnumerable<string> files)
    {
        var flagged = new Dictionary<string, List<int>>();
        foreach (var rel in files)
        {
            if (Excluded.Contains(rel)) continue;
            var hits = FlaggedLines(rel);
            if (hits.Count > 0) flagged[rel] = hits;
        }
        var msg = new StringBuilder();
        foreach (var f in flagged.Keys.OrderBy(k => k, StringComparer.Ordinal))
            msg.AppendLine($"Auffällig: {f}:{string.Join(",", flagged[f].Take(5))}{(flagged[f].Count > 5 ? ",…" : "")}");
        Assert.True(flagged.Count == 0, msg.ToString());
    }
}
