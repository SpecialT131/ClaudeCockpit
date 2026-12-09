// TextTypeTests.cs – Texttypen in C# (BadgeTexts, SettingsTexts) und ihre Fassaden (HostTexts)
// Zweck: Die Fassade liefert denselben Text wie der Texttyp der aktuellen Sprache; die
//        englischen Meldungen nennen den Grund und enthalten kein deutsches Sonderzeichen; Deutsch bleibt wortgleich.
// Stand: 2026-12-05
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TextTypeTests
{
    private const string GermanChars = "äöüß„“";

    private static (string Name, Func<string, string> Facade, Func<string, string> Type)[] Messages() =>
    [
        ("Theme", HostTexts.ThemeNotSaved, SettingsTexts.Current.ThemeNotSaved),
        ("TerminalLook", HostTexts.TerminalLookNotSaved, SettingsTexts.Current.TerminalLookNotSaved),
        ("ArtifactsInApp", HostTexts.ArtifactsInAppNotSaved, SettingsTexts.Current.ArtifactsInAppNotSaved),
        ("TasksMcp", HostTexts.TasksMcpNotSaved, SettingsTexts.Current.TasksMcpNotSaved),
        ("StatsMcp", HostTexts.StatsMcpNotSaved, SettingsTexts.Current.StatsMcpNotSaved),
        ("Guide", HostTexts.GuideNotSaved, SettingsTexts.Current.GuideNotSaved),
        ("VoiceButtonMode", HostTexts.VoiceButtonModeNotSaved, SettingsTexts.Current.VoiceButtonModeNotSaved),
        ("ArtifactsProject", HostTexts.ArtifactsProjectNotSaved, SettingsTexts.Current.ArtifactsProjectNotSaved),
        ("EditorChoice", HostTexts.EditorChoiceNotSaved, SettingsTexts.Current.EditorChoiceNotSaved),
        ("ConfigNotCreated", HostTexts.ConfigNotCreated, SettingsTexts.Current.ConfigNotCreated),
    ];

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Fassade_gleich_Bereich(UiLanguage language)
    {
        using var _ = UiText.Use(language);
        foreach (var (name, facade, type) in Messages())
            Assert.True(facade("x") == type("x"), name);
    }

    [Fact]
    public void Deutsch_bleibt_wortgleich()
    {
        Assert.Equal("Das Farbschema wurde nicht gespeichert (x).", HostTexts.ThemeNotSaved("x"));
        Assert.Equal("Das Aussehen des Terminals ließ sich nicht speichern (x).", HostTexts.TerminalLookNotSaved("x"));
        Assert.Equal("Die Einstellung „Artefakte im Cockpit anzeigen“ wurde nicht gespeichert (x).", HostTexts.ArtifactsInAppNotSaved("x"));
        Assert.Equal("Die Einstellung „Aufgaben für Claude freigeben“ wurde nicht gespeichert (x).", HostTexts.TasksMcpNotSaved("x"));
        Assert.Equal("Die Einstellung „Statistik für Claude freigeben“ wurde nicht gespeichert (x).", HostTexts.StatsMcpNotSaved("x"));
        Assert.Equal("Die Einstellung „Hinweise zur Anleitung“ wurde nicht gespeichert (x).", HostTexts.GuideNotSaved("x"));
        Assert.Equal("Der Modus des Diktat-Knopfs ließ sich nicht speichern (x).", HostTexts.VoiceButtonModeNotSaved("x"));
        Assert.Equal("Die Einstellung „Artefakte: Ganzes Projekt“ wurde nicht gespeichert (x).", HostTexts.ArtifactsProjectNotSaved("x"));
        Assert.Equal("Die Wahl des Editors wurde nicht gespeichert (x).", HostTexts.EditorChoiceNotSaved("x"));
        Assert.Equal("Die Einstellungsdatei wurde nicht angelegt (x).", HostTexts.ConfigNotCreated("x"));
    }

    [Fact]
    public void Meldungen_englisch_nennen_den_Grund()
    {
        using var _ = UiText.Use(UiLanguage.En);
        foreach (var (name, _, type) in Messages())
        {
            var text = type("x");
            Assert.True(text.Contains("(x)", StringComparison.Ordinal), name);
            Assert.True(text.IndexOfAny(GermanChars.ToCharArray()) < 0, name);
            Assert.EndsWith(".", text);
        }
    }

    [Fact]
    public void Current_folgt_der_Sprache_je_Zugriff()
    {
        var de = BadgeTexts.Current.Idle;
        using (UiText.Use(UiLanguage.En)) Assert.NotEqual(de, BadgeTexts.Current.Idle);
        Assert.Equal(de, BadgeTexts.Current.Idle);
    }
}
