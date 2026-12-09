// WindowTextsTests.cs – Fenstertitel in beiden Sprachen (HostTexts als Fassade über WindowTexts)
// Zweck: Deutsch bleibt wortgleich (die heutigen Werte als Literale), Englisch nach Glossar;
//        Aufbau und Kürzen der Titel sind in beiden Sprachen gleich.
// Stand: 2026-12-07
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class WindowTextsTests
{
    [Fact]
    public void Fenstertitel_deutsch_wortgleich()
    {
        using var _ = UiText.Use(UiLanguage.De);
        Assert.Equal("Agenten – demo – Claude Cockpit", HostTexts.AgentWindowTitle(@"C:\p\demo"));
        Assert.Equal("Agenten – Claude Cockpit", HostTexts.AgentWindowTitle(null));
        Assert.Equal("notes.md – Vorschau – demo – Claude Cockpit", HostTexts.PreviewWindowTitle(@"C:\p\notes.md", "demo"));
        Assert.Equal("Vorschau – Claude Cockpit", HostTexts.PreviewWindowTitle(null));
        Assert.Equal("Nutzung – demo – Claude Cockpit", HostTexts.UsageWindowTitle("demo"));
        Assert.Equal("claude.ai – demo – Claude Cockpit", HostTexts.ArtifactWindowTitle("demo"));
        Assert.Equal("Archiv – demo – Claude Cockpit", HostTexts.ArchiveWindowTitle("demo"));
        Assert.Equal("Aufgaben – demo – Claude Cockpit", HostTexts.TasksWindowTitle("demo"));
        Assert.Equal("Zentrale – Claude Cockpit", HostTexts.CentralWindowTitle);
        Assert.Equal("Artefakt ab12", HostTexts.ArtifactTabFallbackTitle("ab12"));
        Assert.Equal("◆ 2 warten · x – Claude Cockpit", HostTexts.WindowTitle("x", 2, false));   // Zeichen: Fenstertitel
        Assert.Equal("◆ 1 wartet · x – Claude Cockpit", HostTexts.WindowTitle("x", 1, false));   // Zeichen: Fenstertitel
        Assert.Equal("✻ x – Claude Cockpit", HostTexts.WindowTitle("x", 0, true));   // Zeichen: Fenstertitel
        Assert.Equal("Claude Cockpit", HostTexts.WindowTitle(null));
    }

    [Fact]
    public void Fenstertitel_englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("Agents – demo – Claude Cockpit", HostTexts.AgentWindowTitle(@"C:\p\demo"));
        Assert.Equal("notes.md – Preview – demo – Claude Cockpit", HostTexts.PreviewWindowTitle(@"C:\p\notes.md", "demo"));
        Assert.Equal("Preview – Claude Cockpit", HostTexts.PreviewWindowTitle(null));
        Assert.Equal("Usage – demo – Claude Cockpit", HostTexts.UsageWindowTitle("demo"));
        Assert.Equal("claude.ai – demo – Claude Cockpit", HostTexts.ArtifactWindowTitle("demo"));
        Assert.Equal("Archive – demo – Claude Cockpit", HostTexts.ArchiveWindowTitle("demo"));
        Assert.Equal("Tasks – demo – Claude Cockpit", HostTexts.TasksWindowTitle("demo"));
        Assert.Equal("Hub – Claude Cockpit", HostTexts.CentralWindowTitle);
        Assert.Equal("Artifact ab12", HostTexts.ArtifactTabFallbackTitle("ab12"));
    }

    [Fact]
    public void Titel_der_Kinder_der_Zentrale_englisch()
    {
        using (UiText.Use(UiLanguage.En))
        {
            Assert.Equal("Archive – Hub – Claude Cockpit", HostTexts.ArchiveWindowTitle(WindowTexts.Current.Hub));
            Assert.Equal("claude.ai – Hub – Claude Cockpit", HostTexts.ArtifactWindowTitle(WindowTexts.Current.Hub));
        }
        using (UiText.Use(UiLanguage.De))
        {
            Assert.Equal("Archiv – Zentrale – Claude Cockpit", HostTexts.ArchiveWindowTitle(WindowTexts.Current.Hub));
            Assert.Equal("claude.ai – Zentrale – Claude Cockpit", HostTexts.ArtifactWindowTitle(WindowTexts.Current.Hub));
        }
    }

    [Fact]
    public void WindowTitle_englisch_einer_und_viele()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("◆ 1 waiting · x – Claude Cockpit", HostTexts.WindowTitle("x", 1, false));   // Zeichen: Fenstertitel
        Assert.Equal("◆ 3 waiting · x – Claude Cockpit", HostTexts.WindowTitle("x", 3, false));   // Zeichen: Fenstertitel
        Assert.Equal("✻ x – Claude Cockpit", HostTexts.WindowTitle("x", 0, true));   // Zeichen: Fenstertitel
        Assert.Equal("◆ 2 waiting · demo – x – Claude Cockpit", HostTexts.WindowTitle("x", 2, true, "demo"));   // Zeichen: Fenstertitel
    }

    [Theory]
    [InlineData(UiLanguage.De, "Agenten – Claude Cockpit")]
    [InlineData(UiLanguage.En, "Agents – Claude Cockpit")]
    public void Titel_mit_leerem_Ordner(UiLanguage language, string expected)
    {
        using var _ = UiText.Use(language);
        Assert.Equal(expected, HostTexts.AgentWindowTitle(string.Empty));
        Assert.Equal(expected, HostTexts.AgentWindowTitle(@"C:\"));
    }

    [Fact]
    public void Titel_mit_langem_Ordner_englisch_wie_deutsch_gekuerzt()
    {
        var folder = new string('a', 300);
        string de;
        using (UiText.Use(UiLanguage.De)) de = HostTexts.UsageWindowTitle(folder);
        using var _ = UiText.Use(UiLanguage.En);
        var en = HostTexts.UsageWindowTitle(folder);
        var name = en["Usage – ".Length..^" – Claude Cockpit".Length];
        Assert.True(name.Length <= HostTexts.MaxFolderName);
        Assert.Equal(de["Nutzung – ".Length..^" – Claude Cockpit".Length], name);
    }
}
