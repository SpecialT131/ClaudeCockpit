// InternalTestPlacementTests.cs – Wächter für den Ort interner Tests: [InternalFact]/[InternalTheory] stehen nur in
//                                 *.Internal.cs (die die GitHub-Fassung weglässt), und eine *.Internal.cs enthält keinen
//                                 öffentlichen [Fact]/[Theory]. Gilt für beide Fassungen.
// Stand: 2026-12-08
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Tests;

public class InternalTestPlacementTests
{
    private static IEnumerable<string> TestSourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(Repository.Root(), "tests"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    private static List<string> Hits(Func<string, bool> fileFilter, Regex pattern)
    {
        var root = Repository.Root();
        var hits = new List<string>();
        foreach (var file in TestSourceFiles().Where(fileFilter))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (pattern.IsMatch(lines[i]))
                    hits.Add($"{Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')}:{i + 1}");
            }
        }
        return hits;
    }

    private static bool IsInternalFile(string path) => path.EndsWith(".Internal.cs", StringComparison.Ordinal);

    [Fact]
    public void Interne_Tests_stehen_nur_in_Internal_Dateien()
    {
        var hits = Hits(f => !IsInternalFile(f), new Regex(@"^\s*\[Internal(Fact|Theory)\b"));
        Assert.True(hits.Count == 0, "[InternalFact]/[InternalTheory] außerhalb von *.Internal.cs: " + string.Join(", ", hits));
    }

    [Fact]
    public void Internal_Dateien_enthalten_keine_oeffentlichen_Tests()
    {
        var hits = Hits(IsInternalFile, new Regex(@"^\s*\[(Fact|Theory)\b"));
        Assert.True(hits.Count == 0, "[Fact]/[Theory] in einer *.Internal.cs: " + string.Join(", ", hits));
    }
}
