// PreviewWindowRegistryTests.cs – Register der abgedockten Vorschau-Reiter (PreviewWindowRegistry)
// Stand: 2026-11-08
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class PreviewWindowRegistryTests
{
    private static PreviewWindowEntry Entry(string tab, string path) => new(tab, path, "doc", PreviewViewState.Default);

    [Fact]
    public void Hinzufuegen_Finden_Entfernen()
    {
        var registry = new PreviewWindowRegistry();
        Assert.Equal(12, PreviewWindowRegistry.MaxWindows);
        Assert.Equal(0, registry.Count);
        var entry = Entry("p1", @"C:\w\a.md");
        Assert.True(registry.TryAdd(entry));
        Assert.Equal(1, registry.Count);
        Assert.True(registry.Contains("p1"));
        Assert.False(registry.Contains("p2"));
        Assert.Same(entry, registry.Get("p1"));
        Assert.Null(registry.Get("p2"));
        Assert.Equal("p1", registry.FindByPath(@"C:\w\a.md"));
        Assert.Null(registry.FindByPath(@"C:\w\b.md"));
        Assert.Null(registry.FindByPath(null));
        Assert.Same(entry, registry.Remove("p1"));
        Assert.Null(registry.Remove("p1"));
        Assert.Equal(0, registry.Count);
        Assert.Null(registry.FindByPath(@"C:\w\a.md"));
    }

    [Fact]
    public void Gleicher_Pfad_in_anderer_Schreibweise()
    {
        var registry = new PreviewWindowRegistry();
        Assert.True(registry.TryAdd(Entry("p1", @"c:\w\a.md")));
        Assert.Equal("p1", registry.FindByPath("C:/W/A.md"));
        Assert.False(registry.TryAdd(Entry("p2", "C:/W/A.md")));
        Assert.Equal(1, registry.Count);
        Assert.Equal(@"c:\w\a.md", PreviewWindowRegistry.PathKey("C:/W/A.md"));
    }

    [Fact]
    public void Hoechstens_12()
    {
        var registry = new PreviewWindowRegistry();
        for (var i = 1; i <= 12; i++) Assert.True(registry.TryAdd(Entry($"p{i}", $@"C:\w\{i}.md")));
        Assert.False(registry.TryAdd(Entry("p13", @"C:\w\13.md")));
        Assert.Equal(12, registry.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t \r\n")]
    public void Leerer_Pfad_abgelehnt(string path)
    {
        // Ein leerer Pfad umginge die Pfadprüfung (FindByPath kennt ohne Pfad keinen Treffer).
        var registry = new PreviewWindowRegistry();
        Assert.False(registry.TryAdd(Entry("p1", path)));
        Assert.False(registry.TryAdd(Entry("p2", path)));
        Assert.Equal(0, registry.Count);
        Assert.False(registry.Contains("p1"));
    }

    [Fact]
    public void Kennung_doppelt_abgelehnt()
    {
        var registry = new PreviewWindowRegistry();
        Assert.True(registry.TryAdd(Entry("p1", @"C:\w\a.md")));
        Assert.False(registry.TryAdd(Entry("p1", @"C:\w\b.md")));
        Assert.Equal(@"C:\w\a.md", registry.Get("p1")!.Path);
    }

    [Fact]
    public void Reihenfolge_des_Abdockens()
    {
        var registry = new PreviewWindowRegistry();
        foreach (var tab in new[] { "p3", "p1", "p2" }) registry.TryAdd(Entry(tab, $@"C:\w\{tab}.md"));
        Assert.Equal(["p3", "p1", "p2"], registry.Entries.Select(e => e.Tab));
        registry.Remove("p1");
        Assert.Equal(["p3", "p2"], registry.Entries.Select(e => e.Tab));
        registry.TryAdd(Entry("p1", @"C:\w\p1.md"));
        Assert.Equal(["p3", "p2", "p1"], registry.Entries.Select(e => e.Tab));
    }
}
