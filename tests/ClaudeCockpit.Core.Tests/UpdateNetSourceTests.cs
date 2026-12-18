// UpdateNetSourceTests.cs – Quelltext-Prüfung: Netzzugriff nur in UpdateHttp, Shell-Start nur in ShellActions
// Stand: 2026-12-17
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateNetSourceTests
{
    private static IEnumerable<string> SourceFiles()
    {
        var src = Path.Combine(Repository.Root(), "src");
        return Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !Path.GetRelativePath(src, f).Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"));
    }

    private static string Rel(string f) => Path.GetRelativePath(Repository.Root(), f).Replace('\\', '/');

    private static IEnumerable<string> CodeLines(string file) =>
        File.ReadAllLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal));

    [Fact]
    public void Netzklassen_nur_in_UpdateHttp()
    {
        var pattern = new Regex(@"\b(HttpClient|SocketsHttpHandler|WebRequest|WebClient)\b");
        var files = SourceFiles().ToList();
        Assert.Contains(files, f => Rel(f) == "src/ClaudeCockpit.Core/Update/UpdateHttp.cs");
        var hits = files.Where(f => Rel(f) != "src/ClaudeCockpit.Core/Update/UpdateHttp.cs")
            .Where(f => CodeLines(f).Any(pattern.IsMatch)).Select(Rel).ToList();
        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
        Assert.Contains(CodeLines(Path.Combine(Repository.Root(), "src/ClaudeCockpit.Core/Update/UpdateHttp.cs")), pattern.IsMatch);
    }

    [Fact]
    public void ShellExecute_nur_in_ShellActions()
    {
        var pattern = new Regex(@"UseShellExecute\s*=\s*true");
        var files = SourceFiles().ToList();
        Assert.Contains(files, f => Rel(f) == "src/ClaudeCockpit.App/Platform/ShellActions.cs");
        var hits = files.Where(f => Rel(f) != "src/ClaudeCockpit.App/Platform/ShellActions.cs")
            .Where(f => CodeLines(f).Any(pattern.IsMatch)).Select(Rel).ToList();
        Assert.True(hits.Count == 0, string.Join(Environment.NewLine, hits));
    }
}
