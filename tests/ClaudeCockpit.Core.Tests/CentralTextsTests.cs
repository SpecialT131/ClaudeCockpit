// CentralTextsTests.cs – Texte der Zentrale im Kern in beiden Sprachen (HostTexts als Fassade über CentralTexts)
// Zweck: Deutsch bleibt wortgleich (die Werte aus main als Literale), Englisch nach Glossar
//        und ohne deutsche Zeichen; Fassade gleich Texttyp; das Protokoll der Zentrale bleibt unter Englisch deutsch.
// Stand: 2026-12-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Editors;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralTextsTests
{
    private static readonly Version Old = new(2, 44, 0);

    [Fact]
    public void Hinweise_wenn_Aus_oder_Einblenden_scheitert()
    {
        using (UiText.Use(UiLanguage.De))
        {
            Assert.Equal("Das Projekt ließ sich nicht ausblenden. Bitte gleich noch einmal versuchen.", CentralTexts.Current.HideFailed);
            Assert.Equal("Das Projekt ließ sich nicht einblenden. Bitte gleich noch einmal versuchen.", CentralTexts.Current.UnhideFailed);
        }
        using (UiText.Use(UiLanguage.En))
        {
            Assert.Equal("The project could not be hidden. Please try again in a moment.", CentralTexts.Current.HideFailed);
            Assert.Equal("The project could not be shown again. Please try again in a moment.", CentralTexts.Current.UnhideFailed);
        }
    }

    private static IEnumerable<(string Name, string Facade, string Typed)> Members()
    {
        var t = CentralTexts.Current;
        yield return (nameof(HostTexts.CentralPrefsNotSaved), HostTexts.CentralPrefsNotSaved("Datei gesperrt"), t.CentralPrefsNotSaved("Datei gesperrt"));
        yield return (nameof(HostTexts.PrereqClaudeMissing), HostTexts.PrereqClaudeMissing, t.PrereqClaudeMissing);
        yield return (nameof(HostTexts.PrereqGitMissing), HostTexts.PrereqGitMissing, t.PrereqGitMissing);
        yield return (nameof(HostTexts.PrereqGitTooOld), HostTexts.PrereqGitTooOld(Old), t.PrereqGitTooOld(Old));
        yield return (nameof(HostTexts.PrereqEditorMissing), HostTexts.PrereqEditorMissing, t.PrereqEditorMissing);
        yield return (nameof(HostTexts.PrereqWebView2Missing), HostTexts.PrereqWebView2Missing, t.PrereqWebView2Missing);
        yield return (nameof(HostTexts.PrereqNotFound), HostTexts.PrereqNotFound, t.PrereqNotFound);
        yield return (nameof(HostTexts.PrereqEditorConfigured), HostTexts.PrereqEditorConfigured, t.PrereqEditorConfigured);
        yield return (nameof(HostTexts.StartFolderNotFound), HostTexts.StartFolderNotFound(@"C:\x"), t.StartFolderNotFound(@"C:\x"));
        yield return (nameof(HostTexts.StartDropNoFolder), HostTexts.StartDropNoFolder, t.StartDropNoFolder);
        yield return (nameof(HostTexts.StartPickTitle), HostTexts.StartPickTitle, t.StartPickTitle);
        yield return (nameof(HostTexts.HandoffFailed), HostTexts.HandoffFailed, t.HandoffFailed);
        yield return (nameof(HostTexts.CentralSessionElsewhere), HostTexts.CentralSessionElsewhere, t.CentralSessionElsewhere);
        yield return (nameof(HostTexts.CentralSessionInBackground), HostTexts.CentralSessionInBackground, t.CentralSessionInBackground);
        yield return (nameof(HostTexts.CentralSessionGone), HostTexts.CentralSessionGone, t.CentralSessionGone);
        yield return (nameof(HostTexts.CentralSessionNoFolder), HostTexts.CentralSessionNoFolder, t.CentralSessionNoFolder);
        yield return (nameof(HostTexts.CentralRecoveryFailedText), HostTexts.CentralRecoveryFailedText, t.CentralRecoveryFailedText);
        yield return (nameof(HostTexts.CentralStartBusy), HostTexts.CentralStartBusy, t.CentralStartBusy);
        yield return (nameof(HostTexts.CentralArtifactUnknown), HostTexts.CentralArtifactUnknown, t.CentralArtifactUnknown);
        yield return (nameof(HostTexts.CentralArchiveUnreadable), HostTexts.CentralArchiveUnreadable, t.CentralArchiveUnreadable);
        yield return (nameof(HostTexts.CentralDisplayFailedText), HostTexts.CentralDisplayFailedText, t.CentralDisplayFailedText);
        yield return (nameof(HostTexts.CentralSideFull), HostTexts.CentralSideFull(4), t.CentralSideFull(4));
        yield return (nameof(HostTexts.CentralSideTerminal), HostTexts.CentralSideTerminal, t.CentralSideTerminal);
        yield return (nameof(HostTexts.CentralSideBackground), HostTexts.CentralSideBackground, t.CentralSideBackground);
        yield return (nameof(HostTexts.CentralSideNoFolder), HostTexts.CentralSideNoFolder, t.CentralSideNoFolder);
        yield return (nameof(HostTexts.CentralSideTooNarrow), HostTexts.CentralSideTooNarrow, t.CentralSideTooNarrow);
        yield return (nameof(HostTexts.CentralFrameShrunk) + "(2)", HostTexts.CentralFrameShrunk(2), t.CentralFrameShrunk(2));
        yield return (nameof(HostTexts.CentralFrameShrunk) + "(2,4)", HostTexts.CentralFrameShrunk(2, 4), t.CentralFrameShrunk(2, 4));
        yield return (nameof(HostTexts.CentralFrameNoAnswer), HostTexts.CentralFrameNoAnswer, t.CentralFrameNoAnswer);
        yield return (nameof(HostTexts.CentralFrameRefused), HostTexts.CentralFrameRefused, t.CentralFrameRefused);
        yield return (nameof(HostTexts.CentralFrameStartOutside), HostTexts.CentralFrameStartOutside, t.CentralFrameStartOutside);
        yield return (nameof(HostTexts.CentralFileOutsideFolder), HostTexts.CentralFileOutsideFolder, t.CentralFileOutsideFolder);
        yield return (nameof(HostTexts.CentralFilesUnavailable), HostTexts.CentralFilesUnavailable, t.CentralFilesUnavailable);
    }

    [Theory]
    [InlineData(UiLanguage.De)]
    [InlineData(UiLanguage.En)]
    public void Fassaden_gleich_CentralTexts(UiLanguage language)
    {
        using var _ = UiText.Use(language);
        var members = Members().ToList();
        Assert.Equal(33, members.Count);   // 33 Mitglieder, CentralFrameShrunk mit beiden Formen
        foreach (var (name, facade, typed) in members)
            Assert.True(facade == typed, $"{name}: Fassade '{facade}' ≠ Texttyp '{typed}'");
    }

    [Fact]
    public void CentralTexts_englisch_ohne_deutsche_Zeichen()
    {
        using var _ = UiText.Use(UiLanguage.En);
        foreach (var (name, _, typed) in Members())
        {
            Assert.False(string.IsNullOrWhiteSpace(typed), name);
            Assert.True(typed.IndexOfAny("äöüÄÖÜß„“".ToCharArray()) < 0, $"{name}: deutsche Zeichen in '{typed}'");
        }
    }

    [Fact]
    public void CentralTexts_deutsch_wortgleich()
    {
        using var _ = UiText.Use(UiLanguage.De);
        var t = CentralTexts.Current;
        Assert.Equal("Die Ansicht der Zentrale wurde nicht gespeichert (Datei gesperrt).", t.CentralPrefsNotSaved("Datei gesperrt"));
        Assert.Equal("Claude Code installieren, danach „Erneut prüfen“.", t.PrereqClaudeMissing);
        Assert.Equal("git nicht gefunden – die Git-Anzeige bleibt aus.", t.PrereqGitMissing);
        Assert.Equal("git 2.44.0 ist zu alt (ab 2.45).", t.PrereqGitTooOld(Old));
        Assert.Equal("Kein Editor gefunden – „In Editor öffnen“ fragt dann nach.", t.PrereqEditorMissing);
        Assert.Equal("WebView2-Laufzeit installieren, danach „Erneut prüfen“.", t.PrereqWebView2Missing);
        Assert.Equal("nicht gefunden", t.PrereqNotFound);
        Assert.Equal("eingestellt", t.PrereqEditorConfigured);
        Assert.Equal(@"Ordner nicht gefunden: C:\x", t.StartFolderNotFound(@"C:\x"));
        Assert.Equal("Bitte einen Ordner hierher ziehen.", t.StartDropNoFolder);
        Assert.Equal("Ordner wählen, in dem Claude arbeiten soll", t.StartPickTitle);
        Assert.Equal("Das Cockpit für diesen Ordner ließ sich nicht starten; Einzelheiten stehen im Protokoll.", t.HandoffFailed);
        Assert.Equal("Diese Sitzung läuft schon in einem anderen Programm; die Zentrale startet sie nicht ein zweites Mal.", t.CentralSessionElsewhere);
        Assert.Equal("Diese Sitzung läuft im Hintergrund – „Anhängen“ statt „Fortsetzen“.", t.CentralSessionInBackground);
        Assert.Equal("Diese Hintergrund-Sitzung lässt sich nicht mehr öffnen – Claude hat kein Protokoll mehr dazu. Entfernen im Terminal mit „claude rm“ und ihrer Kennung.", t.CentralSessionGone);
        Assert.Equal("Die Zentrale kennt den Ordner dieser Sitzung nicht und kann sie deshalb nicht fortsetzen. Eine neue Sitzung beginnst du mit „Ordner öffnen …“.", t.CentralSessionNoFolder);
        Assert.Equal("Die Anzeige der Zentrale konnte nicht wiederhergestellt werden. Laufende Cockpits sind davon nicht betroffen.", t.CentralRecoveryFailedText);
        Assert.Equal("Ein Cockpit startet noch – gleich noch einmal versuchen.", t.CentralStartBusy);
        Assert.Equal("Dieses Artefakt kennt das Verzeichnis nicht mehr – die Liste wird gleich neu gelesen.", t.CentralArtifactUnknown);
        Assert.Equal("Das Agenten-Archiv lässt sich gerade nicht lesen. „Im Archiv öffnen“ geht wieder, sobald ein Ablageort erreichbar ist.", t.CentralArchiveUnreadable);
        Assert.Equal("Die Anzeige der Zentrale ließ sich nicht einrichten. „Erneut versuchen“ baut sie neu auf; hilft das nicht, die Zentrale schließen und neu starten. Laufende Cockpits sind davon nicht betroffen.", t.CentralDisplayFailedText);
        Assert.Equal("Mehr passt nicht nebeneinander – höchstens 4 Spalten im Rahmen.", t.CentralSideFull(4));
        Assert.Equal("Diese Sitzung läuft in einem anderen Programm – nebeneinander geht nur mit Cockpits.", t.CentralSideTerminal);
        Assert.Equal("Eine Hintergrund-Sitzung kommt erst nach „Anhängen“ ins Nebeneinander.", t.CentralSideBackground);
        Assert.Equal("Ordner unbekannt – diese Sitzung kann nicht nebeneinander liegen.", t.CentralSideNoFolder);
        Assert.Equal("Der Rahmen ist zu schmal für ein Nebeneinander.", t.CentralSideTooNarrow);
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalte 2 liegt jetzt dahinter im Rahmen.", t.CentralFrameShrunk(2));
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalten 2 und 3 liegen jetzt dahinter im Rahmen.", t.CentralFrameShrunk(2, 3));
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalten 2, 3 und 4 liegen jetzt dahinter im Rahmen.", t.CentralFrameShrunk(2, 4));
        Assert.Equal("Das Cockpit hat nicht geantwortet – es ist vielleicht schon geschlossen.", t.CentralFrameNoAnswer);
        Assert.Equal("Das Cockpit passt nicht in den Rahmen – die Zentrale ist zu klein oder liegt auf keinem Bildschirm.", t.CentralFrameRefused);
        Assert.Equal("Das Cockpit startet außerhalb des Rahmens – die Zentrale ist zu klein oder liegt auf keinem Bildschirm.", t.CentralFrameStartOutside);
        Assert.Equal("Die Zentrale öffnet nur Dateien im Ordner des gewählten Projekts.", t.CentralFileOutsideFolder);
        Assert.Equal("Die Dateien sind gerade nicht verfügbar – im Bereich „Dateien“ ein Projekt mit bekanntem Ordner wählen.", t.CentralFilesUnavailable);
    }

    [Fact]
    public void FrameShrunk_englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        var t = CentralTexts.Current;
        Assert.Equal("The frame got narrower – column 2 is now behind the others in the frame.", t.CentralFrameShrunk(2));
        Assert.Equal("The frame got narrower – columns 2 and 3 are now behind the others in the frame.", t.CentralFrameShrunk(2, 3));
        Assert.Equal("The frame got narrower – columns 2, 3, and 4 are now behind the others in the frame.", t.CentralFrameShrunk(2, 4));
        Assert.Equal("No more fit side by side – at most 2 columns in the frame.", t.CentralSideFull(2));
        Assert.Equal("No more fit side by side – at most 4 columns in the frame.", t.CentralSideFull(4));
        Assert.Equal("The frame is too narrow for side by side.", t.CentralSideTooNarrow);
    }

    [Fact]
    public void CentralWaiting_englisch_eins_und_viele()
    {
        using (UiText.Use(UiLanguage.En))
        {
            Assert.Equal("1 session is waiting for you", BadgeTexts.Current.CentralWaiting(1));
            Assert.Equal("3 sessions are waiting for you", BadgeTexts.Current.CentralWaiting(3));
            Assert.Equal("12 sessions are waiting for you", BadgeTexts.Current.CentralWaiting(12));
        }
        using (UiText.Use(UiLanguage.De))
        {
            Assert.Equal("1 Sitzung wartet auf dich", BadgeTexts.Current.CentralWaiting(1));
            Assert.Equal("3 Sitzungen warten auf dich", BadgeTexts.Current.CentralWaiting(3));
        }
    }

    [Fact]
    public void Abzeichen_der_Zentrale_folgt_der_Sprache()
    {
        var rows = new[] { new CentralSessionRow(SessionId: "a", Source: CentralSource.Cockpit, Cwd: @"C:p", ProjectDir: null, Title: null, State: CockpitStates.Waiting, WaitingFor: "permission", LastActivity: null, Pid: null, Hwnd: null, Context: null, Model: null, Effort: null, BackgroundId: null, EndHint: null) };
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("1 session is waiting for you", CentralBadge.From(rows)!.Description);
    }

    [Fact]
    public void Voraussetzungen_englisch()
    {
        var claude = new ClaudeLaunch(@"C:\Tools\claude.exe", null, "PATH");
        var inputs = new PrerequisiteInputs(null, null, null, null, new Version(2, 49, 0), [], false);
        using var _ = UiText.Use(UiLanguage.En);
        var items = Prerequisites.Build(inputs);
        Assert.Equal(["claude", "webview2", "git", "editor"], items.Select(i => i.Id));
        Assert.Equal(["missing", "missing", "warn", "warn"], items.Select(i => i.State));
        Assert.All(items, i =>
        {
            Assert.Equal("not found", i.Detail);
            Assert.True(i.Hint is not null && i.Hint.IndexOfAny("äöüÄÖÜß„“".ToCharArray()) < 0, i.Id);
        });
        Assert.Equal("https://code.claude.com/docs/en/setup", items[0].Link);
        Assert.Equal("https://git-scm.com/downloads/win", items[2].Link);
        Assert.Null(items[3].Link);

        var old = Prerequisites.Build(inputs with { Claude = claude, GitPath = @"C:\Git\git.exe", GitVersion = Old });
        Assert.Equal("git 2.44.0 is too old (2.45 or later).", old.Single(i => i.Id == "git").Hint);
    }

    [Fact]
    public void Protokoll_der_Zentrale_bleibt_deutsch_unter_Englisch()
    {
        using var _ = UiText.Use(UiLanguage.En);
        Assert.Equal("das Fenster schließt", CentralStartGate.Reason(CentralStartRefusal.Closing));
        Assert.Equal("ein Start läuft schon", CentralStartGate.Reason(CentralStartRefusal.Busy));
        Assert.Equal("A Cockpit is still starting – try again in a moment.", CentralStartGate.Banner(CentralStartRefusal.Busy));
    }
}
