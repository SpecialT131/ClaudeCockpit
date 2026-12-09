// CockpitTextsTests.cs – Hinweise und Meldungen des Sitzungs-Cockpits in beiden Sprachen
// Zweck: Deutsch bleibt wortgleich (Literale aus HostTexts, StartupState, ClaudeProgramFile,
//        MainWindow.xaml vor dem Task), Englisch ohne deutsche Zeichen; jedes Mitglied der Texttypen wird per Reflexion
//        mit Beispielwerten aufgerufen, damit kein neues Mitglied ungeprüft bleibt.
// Stand: 2026-12-05
using System.Reflection;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitTextsTests
{
    private const string GermanChars = "äöüÄÖÜß„“";

    /// <summary>Alle Texte eines Texttyps in der aktuellen Sprache, Name → Text (Methoden mit Beispielwerten).</summary>
    private static List<(string Name, string Text)> AllTexts(object texts)
    {
        var result = new List<(string, string)>();
        foreach (var p in texts.GetType().BaseType!.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.PropertyType == typeof(string)) result.Add((p.Name, (string)p.GetValue(texts)!));
        foreach (var m in texts.GetType().BaseType!.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (m.ReturnType != typeof(string) || m.IsSpecialName) continue;
            var args = m.GetParameters().Select(p => p.ParameterType == typeof(int) ? (object)2 : "x").ToArray();
            result.Add((m.Name, (string)m.Invoke(texts, args)!));
        }
        return result;
    }

    [Fact]
    public void Hinweise_englisch_ohne_deutsche_Zeichen()
    {
        using var _ = UiText.Use(UiLanguage.En);
        foreach (var texts in new object[] { CockpitTexts.Current, WindowTexts.Current, SettingsTexts.Current })
        {
            var all = AllTexts(texts);
            Assert.NotEmpty(all);
            foreach (var (name, text) in all)
            {
                Assert.False(string.IsNullOrWhiteSpace(text), name);
                Assert.True(text.IndexOfAny(GermanChars.ToCharArray()) < 0, $"{name}: {text}");
            }
        }
    }

    [Fact]
    public void Hinweise_englisch_und_deutsch_unterscheiden_sich()
    {
        List<(string, string)> de, en;
        using (UiText.Use(UiLanguage.De)) de = [.. AllTexts(CockpitTexts.Current), .. AllTexts(WindowTexts.Current)];
        using (UiText.Use(UiLanguage.En)) en = [.. AllTexts(CockpitTexts.Current), .. AllTexts(WindowTexts.Current)];
        Assert.Equal(de.Count, en.Count);
        for (var i = 0; i < de.Count; i++)
            Assert.NotEqual(de[i].Item2, en[i].Item2);
    }

    [Fact]
    public void Hinweise_deutsch_wortgleich()
    {
        using var _ = UiText.Use(UiLanguage.De);
        Assert.Equal("Neues Artefakt", HostTexts.NewArtifactBanner(null));
        Assert.Equal("Neues Artefakt: Plan", HostTexts.NewArtifactBanner(" Plan "));
        Assert.Equal("Claude plant „Test“ täglich (nur in dieser Sitzung)", HostTexts.KeepCronBanner("Test", "täglich"));
        Assert.Equal("Als Aufgabe behalten", HostTexts.KeepCronAction);
        Assert.Equal("Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.", HostTexts.PreviewDockUnavailable);
        Assert.Equal("Claude ist fertig", HostTexts.DoneText);
        Assert.Equal("Claude wartet auf 1 Agenten", HostTexts.WaitingForAgents(0));
        Assert.Equal("Claude wartet auf 3 Agenten", HostTexts.WaitingForAgents(3));
        Assert.Equal("Ein Agent ist mit Fehler beendet", HostTexts.AgentError(null));
        Assert.Equal("Agent „a“ mit Fehler beendet", HostTexts.AgentError("a"));
        Assert.Equal("Sitzung beendet", HostTexts.SessionEnded(null));
        Assert.Equal("Sitzung beendet (other)", HostTexts.SessionEnded("other"));
        Assert.Equal("Agentenfenster bereit – 1 Agent läuft.", HostTexts.AgentWindowReadyBanner(1));
        Assert.Equal("Agentenfenster bereit – 0 Agenten laufen.", HostTexts.AgentWindowReadyBanner(-4));
        Assert.Equal("Erneut versuchen", HostTexts.RecoveryRetryButton);
        Assert.Equal("Ordner wählen …", HostTexts.ArchiveChooseFolderAction);
        Assert.Equal("Die Ablageorte wurden nicht gespeichert (x).", HostTexts.ArchiveLocationsNotSaved("x"));
        Assert.Equal("Hintergrund-Sitzung", HostTexts.BackgroundName(null));
        Assert.Equal("Hintergrund-Sitzung e111df78", HostTexts.BackgroundName("e111df78"));
        Assert.Equal("Der Modus des Diktat-Knopfs ließ sich nicht speichern (x).", HostTexts.VoiceButtonModeNotSaved("x"));
        Assert.Equal("Die Einstellung „Artefakte: Ganzes Projekt“ wurde nicht gespeichert (x).", HostTexts.ArtifactsProjectNotSaved("x"));
        Assert.Equal("Die Wahl des Editors wurde nicht gespeichert (x).", HostTexts.EditorChoiceNotSaved("x"));
        Assert.Equal("Die Einstellungsdatei wurde nicht angelegt (x).", HostTexts.ConfigNotCreated("x"));
    }

    [Fact]
    public void Hinweise_englisch_Einzahl_und_Mehrzahl()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("Claude is waiting for 1 agent", HostTexts.WaitingForAgents(0));
        Assert.Equal("Claude is waiting for 3 agents", HostTexts.WaitingForAgents(3));
        Assert.Equal("Agents window ready – 1 agent is running.", HostTexts.AgentWindowReadyBanner(1));
        Assert.Equal("Agents window ready – 2 agents are running.", HostTexts.AgentWindowReadyBanner(2));
        Assert.Equal("An agent ended with an error", HostTexts.AgentError(null));
        Assert.Equal("Session ended (other)", HostTexts.SessionEnded("other"));
        Assert.Equal("Background session", HostTexts.BackgroundName("-rf"));
        Assert.Equal("Background session e111df78", HostTexts.BackgroundName("e111df78"));
        Assert.Equal("New artifact: Plan", HostTexts.NewArtifactBanner("Plan"));
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Fassade_gleich_Bereich(UiLanguage language)
    {
        using var _ = UiText.Use(language);
        var t = CockpitTexts.Current;
        Assert.Equal(t.KeepCronAction, HostTexts.KeepCronAction);
        Assert.Equal(t.ArtifactViewSignedOut, HostTexts.ArtifactViewSignedOut);
        Assert.Equal(t.ArtifactViewSignedOutFolderInUse, HostTexts.ArtifactViewSignedOutFolderInUse);
        Assert.Equal(t.ArtifactViewSignOutIncomplete, HostTexts.ArtifactViewSignOutIncomplete);
        Assert.Equal(t.PreviewDockUnavailable, HostTexts.PreviewDockUnavailable);
        Assert.Equal(t.RouterError, HostTexts.RouterError);
        Assert.Equal(t.DoneText, HostTexts.DoneText);
        Assert.Equal(t.HookServerFailed, HostTexts.HookServerFailed);
        Assert.Equal(t.SessionFileFailed, HostTexts.SessionFileFailed);
        Assert.Equal(t.NotificationsOffBanner, HostTexts.NotificationsOffBanner);
        Assert.Equal(t.RebuiltBanner, HostTexts.RebuiltBanner);
        Assert.Equal(t.RecoveryFailedText, HostTexts.RecoveryFailedText);
        Assert.Equal(t.RecoveryRetryButton, HostTexts.RecoveryRetryButton);
        Assert.Equal(t.CentralOpenFailed, HostTexts.CentralOpenFailed);
        Assert.Equal(t.CentralOpenInvalidOptions, HostTexts.CentralOpenInvalidOptions);
        Assert.Equal(t.ArtifactTabToCentralFailed, HostTexts.ArtifactTabToCentralFailed);
        Assert.Equal(t.ArtifactCentralWait, HostTexts.ArtifactCentralWait);
        Assert.Equal(t.WebView2MissingText, HostTexts.WebView2MissingText);
        Assert.Equal(t.WebView2DownloadButton, HostTexts.WebView2DownloadButton);
        Assert.Equal(t.ArchiveChooseFolderAction, HostTexts.ArchiveChooseFolderAction);
        Assert.Equal(t.ArchiveLocationsNotSaved("x"), HostTexts.ArchiveLocationsNotSaved("x"));
        Assert.Equal(t.WaitingForAgents(2), HostTexts.WaitingForAgents(2));
        Assert.Equal(t.BackgroundName("e111df78"), HostTexts.BackgroundName("e111df78"));
        Assert.Equal(t.AgentWindowReadyBanner(2), HostTexts.AgentWindowReadyBanner(2));
        Assert.Equal(t.ClaudeUpdating, ClaudeProgramFile.SessionText);
        var s = SettingsTexts.Current;
        Assert.Equal(s.VoiceButtonModeNotSaved("x"), HostTexts.VoiceButtonModeNotSaved("x"));
        Assert.Equal(s.ArtifactsProjectNotSaved("x"), HostTexts.ArtifactsProjectNotSaved("x"));
        Assert.Equal(s.EditorChoiceNotSaved("x"), HostTexts.EditorChoiceNotSaved("x"));
        Assert.Equal(s.ConfigNotCreated("x"), HostTexts.ConfigNotCreated("x"));
    }

    [Fact]
    public void WebView2Hinweis_wortgleich_mit_bisherigem_XAML()
    {
        using var _ = UiText.Use(UiLanguage.De);
        Assert.Equal("Für die Oberfläche des Cockpits fehlt die Microsoft Edge WebView2-Runtime. Nach der Installation das Cockpit neu starten.",
            CockpitTexts.Current.WebView2MissingText);
        Assert.Equal("WebView2-Runtime herunterladen", CockpitTexts.Current.WebView2DownloadButton);
    }

    [Fact]
    public void ClaudeStartFailed_deutsch_wortgleich()
    {
        using var _ = UiText.Use(UiLanguage.De);
        Assert.Equal("Claude konnte nicht gestartet werden: Boom. Programm: „C:\\c\\claude.exe“, Arbeitsordner: „C:\\p“.",
            CockpitTexts.Current.ClaudeStartFailed("Boom.", @"C:\c\claude.exe", @"C:\p"));
        Assert.Equal("Claude Code wurde nicht gefunden. Installation: https://code.claude.com/docs/en/setup", CockpitTexts.Current.ClaudeNotFound);
        Assert.Equal("Die Pseudokonsole (ConPTY) konnte nicht geladen werden: m", CockpitTexts.Current.ConPtyFailed("m"));
        Assert.Equal("Die Einstellung „devTools“ wirkt erst nach einem Neustart des Cockpits.", CockpitTexts.Current.DevToolsRestart);
        Assert.Equal("Ablageort des Archivs wählen", CockpitTexts.Current.ArchiveFolderDialogTitle);
    }

    [Fact]
    public void ClaudeStartFailed_englisch_nennt_Programm_und_Ordner()
    {
        using var _ = UiText.Use(UiLanguage.En);
        var text = CockpitTexts.Current.ClaudeStartFailed("Boom.", @"C:\c\claude.exe", @"C:\p");
        Assert.Equal("Claude could not be started: Boom. Program: \"C:\\c\\claude.exe\", working folder: \"C:\\p\".", text);
    }

    [Fact]
    public void Ablageort_Dialog_englisch()
    {
        using (UiText.Use(UiLanguage.En))
        {
            Assert.Equal("Choose the archive storage location", CockpitTexts.Current.ArchiveFolderDialogTitle);
            Assert.Equal("Choose folder…", CockpitTexts.Current.ArchiveChooseFolderAction);
        }
        using (UiText.Use(UiLanguage.De))
        {
            Assert.Equal("Ablageort des Archivs wählen", CockpitTexts.Current.ArchiveFolderDialogTitle);
            Assert.Equal("Ordner wählen …", CockpitTexts.Current.ArchiveChooseFolderAction);
        }
    }
}
