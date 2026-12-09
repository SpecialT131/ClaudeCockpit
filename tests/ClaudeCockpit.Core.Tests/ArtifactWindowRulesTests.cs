// ArtifactWindowRulesTests.cs – Entscheidungen des Hauptfensters über das Fenster der abgedockten Anzeige claude.ai
//                               (ArtifactWindowRules): Abdocken, Andocken, Fenster zu, Sichtbarkeit im Fenster; dazu Seite
//                               und Titel des Fensters
// Stand: 2026-11-24
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactWindowRulesTests
{
    private static ArtifactViewStatus Status(ArtifactViewPhase phase, bool detached = false) =>
        new(phase, "k", null, detached, null);

    [Theory]
    [InlineData(ArtifactViewPhase.Loading)]
    [InlineData(ArtifactViewPhase.Shown)]
    [InlineData(ArtifactViewPhase.Failed)]
    public void Abdocken_aus_Laden_Anzeigen_und_Fehler_oeffnet_das_Fenster(ArtifactViewPhase phase)
    {
        var decision = ArtifactWindowRules.Undock(false, false, Status(phase), windowOpen: false);
        Assert.Equal(ArtifactUndockStep.Open, decision.Step);
        Assert.Null(decision.Reason);
    }

    [Theory]
    [InlineData(ArtifactViewPhase.Closed)]
    [InlineData(ArtifactViewPhase.Consent)]
    [InlineData(ArtifactViewPhase.Blocked)]
    public void Abdocken_ohne_Anzeige_verworfen(ArtifactViewPhase phase)
    {
        Assert.Equal(new ArtifactUndockDecision(ArtifactUndockStep.Refuse, ArtifactWindowRules.NothingShown),
                     ArtifactWindowRules.Undock(false, false, Status(phase), windowOpen: false));
        Assert.Equal("nichts angezeigt", ArtifactWindowRules.NothingShown);
    }

    [Fact]
    public void Abdocken_bei_abgedockter_Anzeige_holt_das_Fenster_nach_vorn()
    {
        // Doppelklick auf „⧉ Abdocken“ oder eine zweite Nachricht während des Wartens: genau ein Fenster.
        Assert.Equal(new ArtifactUndockDecision(ArtifactUndockStep.BringToFront, null),
                     ArtifactWindowRules.Undock(false, false, Status(ArtifactViewPhase.Shown, detached: true), windowOpen: true));
        // Ohne offenes Fenster (nicht zu erwarten): nichts öffnen; „⇤ Andocken“ der Schublade holt die Anzeige zurück.
        Assert.Equal(new ArtifactUndockDecision(ArtifactUndockStep.Refuse, PreviewWindowRules.AlreadyDetached),
                     ArtifactWindowRules.Undock(false, false, Status(ArtifactViewPhase.Shown, detached: true), windowOpen: false));
    }

    [Fact]
    public void Abdocken_beim_Schliessen_und_waehrend_des_Abmeldens_verworfen()
    {
        var shown = Status(ArtifactViewPhase.Shown);
        Assert.Equal(new ArtifactUndockDecision(ArtifactUndockStep.Refuse, PreviewWindowRules.CockpitClosing),
                     ArtifactWindowRules.Undock(true, true, shown, windowOpen: false));
        Assert.Equal(new ArtifactUndockDecision(ArtifactUndockStep.Refuse, ArtifactWindowRules.SigningOut),
                     ArtifactWindowRules.Undock(false, true, shown, windowOpen: false));
        Assert.Equal("Abmelden läuft", ArtifactWindowRules.SigningOut);
        // Das Schließen geht auch vor „abgedockt“.
        Assert.Equal(ArtifactUndockStep.Refuse,
                     ArtifactWindowRules.Undock(true, false, Status(ArtifactViewPhase.Shown, detached: true), windowOpen: true).Step);
        Assert.Throws<ArgumentNullException>(() => ArtifactWindowRules.Undock(false, false, null!, false));
    }

    [Fact]
    public void Andocken_Gruende_in_fester_Reihenfolge()
    {
        Assert.Equal(PreviewWindowRules.CockpitClosing, ArtifactWindowRules.DockRefusal(true, true, false, false));
        Assert.Equal(ArtifactWindowRules.SigningOut, ArtifactWindowRules.DockRefusal(false, true, false, false));
        // Zweites artifact-view-dock eines Doppelklicks: schon angedockt → genau ein Ausgang.
        Assert.Equal(ArtifactWindowRules.NotDetached, ArtifactWindowRules.DockRefusal(false, false, false, false));
        Assert.Equal("nicht abgedockt", ArtifactWindowRules.NotDetached);
        Assert.Equal(PreviewWindowRules.MainPageNotLoaded, ArtifactWindowRules.DockRefusal(false, false, true, false));
        Assert.Null(ArtifactWindowRules.DockRefusal(false, false, true, true));
    }

    [Fact]
    public void Hinweis_im_Fenster_nur_wenn_die_Hauptseite_nicht_geladen_ist()
    {
        // wie Vorschau- und Nutzungsfenster derselbe Text.
        Assert.Equal(HostTexts.PreviewDockUnavailable, ArtifactWindowRules.DockRefusalNotice(PreviewWindowRules.MainPageNotLoaded));
        Assert.Equal("Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.", HostTexts.PreviewDockUnavailable);
        foreach (var refusal in new[] { null, PreviewWindowRules.CockpitClosing, ArtifactWindowRules.SigningOut, ArtifactWindowRules.NotDetached })
            Assert.Null(ArtifactWindowRules.DockRefusalNotice(refusal));
    }

    [Fact]
    public void Fenster_zu_je_nach_Lage()
    {
        // Nicht mehr das Fenster dieses Cockpits (Andocken, Anzeige aus, Abmelden schließen es selbst) → nichts.
        Assert.Equal(PreviewWindowClosedAction.None, ArtifactWindowRules.Closed(false, listed: false, detached: true, false, true));
        // Angedockt (Dock() lief vor dem Schließen) oder schon zu → nichts: WindowClosed() schlösse sonst die Anzeige.
        Assert.Equal(PreviewWindowClosedAction.None, ArtifactWindowRules.Closed(false, listed: true, detached: false, false, true));
        Assert.Equal(PreviewWindowClosedAction.None, ArtifactWindowRules.Closed(true, listed: true, detached: false, true, true));
        // Beenden des Cockpits: nur zu, ohne Neuaufbau in der Schublade.
        Assert.Equal(PreviewWindowClosedAction.WithCockpit, ArtifactWindowRules.Closed(true, true, true, false, true));
        Assert.Equal(PreviewWindowClosedAction.WithCockpit, ArtifactWindowRules.Closed(true, true, true, true, true));
        // Eigener Fehler vor dem ersten Handschlag bei geladener Hauptseite: zurück in die Schublade.
        Assert.Equal(PreviewWindowClosedAction.DockBack, ArtifactWindowRules.Closed(false, true, true, true, true));
        Assert.Equal(PreviewWindowClosedAction.CloseTab, ArtifactWindowRules.Closed(false, true, true, true, false));
        // Anzeige zu (WindowClosed()).
        Assert.Equal(PreviewWindowClosedAction.CloseTab, ArtifactWindowRules.Closed(false, true, true, false, true));
    }

    [Theory]
    [InlineData(ArtifactViewPhase.Loading, true, true)]
    [InlineData(ArtifactViewPhase.Shown, true, true)]
    [InlineData(ArtifactViewPhase.Consent, true, false)]
    [InlineData(ArtifactViewPhase.Failed, true, false)]
    [InlineData(ArtifactViewPhase.Blocked, true, false)]
    [InlineData(ArtifactViewPhase.Closed, true, false)]
    [InlineData(ArtifactViewPhase.Loading, false, false)]
    [InlineData(ArtifactViewPhase.Shown, false, false)]
    public void Im_Fenster_sichtbar_nur_abgedockt_beim_Laden_und_Anzeigen(ArtifactViewPhase phase, bool detached, bool visible)
    {
        // Hinweis, Fehler und Sperre zeigt der Kopf des Fensters; die Zeile darunter bleibt dann leer (wie in der Schublade).
        Assert.Equal(visible, ArtifactWindowRules.ShowInWindow(Status(phase, detached)));
    }

    [Fact]
    public void Seite_und_Titel_des_Fensters()
    {
        Assert.Equal("https://cockpit.example/artifact-window.html", CockpitOrigin.ArtifactWindowPage);
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.ArtifactWindowPage));
        // Titel ohne Daten von Claude: ohne Ordner gleich dem Rückfall <title> der Seite, sonst mit dem Ordnernamen des
        // Cockpits (Projektname im Titel, 2026-11-14), nie mit dem Titel des Artefakts.
        Assert.Equal("claude.ai – Claude Cockpit", HostTexts.ArtifactWindowTitle(null));
        Assert.Equal("claude.ai – Projekt – Claude Cockpit", HostTexts.ArtifactWindowTitle("Projekt"));
    }

    [Fact]
    public void ShowInWindow_immer_abgedockt_nur_Laden_und_Anzeigen()   // Regel unverändert
    {
        foreach (var phase in Enum.GetValues<ArtifactViewPhase>())
        {
            var s = new ArtifactViewSession(alwaysDetached: true);
            Reach(s, phase);
            Assert.Equal(phase, s.Status.Phase);
            Assert.True((phase is ArtifactViewPhase.Loading or ArtifactViewPhase.Shown) == ArtifactWindowRules.ShowInWindow(s.Status), phase.ToString());
        }
    }

    private static void Reach(ArtifactViewSession s, ArtifactViewPhase phase)
    {
        if (phase == ArtifactViewPhase.Closed) return;
        s.Request("a", "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv", "A", dataFolderExists: phase != ArtifactViewPhase.Consent);
        if (phase is ArtifactViewPhase.Consent or ArtifactViewPhase.Loading) return;
        s.Loaded();
        if (phase == ArtifactViewPhase.Failed) s.Failed(ArtifactViewReasons.LoadFailed);
        if (phase == ArtifactViewPhase.Blocked) s.Blocked(ArtifactViewReasons.Folder);
    }
}
