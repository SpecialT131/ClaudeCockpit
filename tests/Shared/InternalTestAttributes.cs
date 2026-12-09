// InternalTestAttributes.cs – [InternalFact]/[InternalTheory] für Tests, die interne Doku lesen: In der GitHub-Fassung (Marker-Datei
//                             build/github-export.txt im Baum, nur vom Release-Skript angelegt) überspringen sie sich,
//                             lokal verhalten sie sich wie [Fact]/[Theory]. Verlinkt in ClaudeCockpit.Core.Tests und
//                             ClaudeCockpit.App.JsTests.
// Stand: 2026-12-07
using Xunit;

namespace ClaudeCockpit.Tests.Shared;

/// <summary>Erkennt die GitHub-Fassung an der Marker-Datei unter der Wurzel (Ordner mit <c>ClaudeCockpit.slnx</c>).</summary>
internal static class GitHubExport
{
    public const string MarkerRelativePath = "build/github-export.txt";
    public const string SkipReason = "prüft interne Doku, nicht in der GitHub-Fassung";

    private static readonly Lazy<bool> CurrentValue = new(() =>
    {
        var root = FindRoot(AppContext.BaseDirectory);
        return root is not null && IsExport(root);
    });

    /// <summary>Wahr, wenn dieser Testlauf in der GitHub-Fassung läuft; ohne gefundene Wurzel falsch.</summary>
    public static bool Current => CurrentValue.Value;

    /// <summary>Steigt von <paramref name="startDirectory"/> auf bis zum Ordner mit <c>ClaudeCockpit.slnx</c>;
    /// sonst <c>null</c>.</summary>
    public static string? FindRoot(string startDirectory)
    {
        for (var dir = new DirectoryInfo(startDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ClaudeCockpit.slnx"))) return dir.FullName;
        }
        return null;
    }

    public static bool IsExport(string repositoryRoot) =>
        File.Exists(Path.Combine(repositoryRoot, MarkerRelativePath.Replace('/', Path.DirectorySeparatorChar)));

    public static string? SkipFor(bool isExport) => isExport ? SkipReason : null;
}

/// <summary>Wie <see cref="FactAttribute"/>, in der GitHub-Fassung übersprungen.</summary>
internal sealed class InternalFactAttribute : FactAttribute
{
    public InternalFactAttribute() => Skip = GitHubExport.SkipFor(GitHubExport.Current);
}

/// <summary>Wie <see cref="TheoryAttribute"/>, in der GitHub-Fassung übersprungen.</summary>
internal sealed class InternalTheoryAttribute : TheoryAttribute
{
    public InternalTheoryAttribute() => Skip = GitHubExport.SkipFor(GitHubExport.Current);
}
