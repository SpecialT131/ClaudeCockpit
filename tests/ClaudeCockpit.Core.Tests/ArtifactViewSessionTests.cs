// ArtifactViewSessionTests.cs – Zustand der Anzeige claude.ai (ArtifactViewSession): Hinweis vor der ersten Anmeldung,
//                              Laden, Anzeigen, Fehler, Sperre, Abdocken, Andocken, Fenster zu, Abmelden
// Stand: 2026-11-24
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactViewSessionTests
{
    private const string LinkA = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string LinkB = "https://claude.ai/code/artifact/26ab2924-1111-4222-8333-444455556666";

    private readonly ArtifactViewSession _s = new();

    /// <summary>Öffnet „a“ mit vorhandenem Datenordner und meldet es geladen.</summary>
    private void ShowA()
    {
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));
        _s.Loaded();
        Assert.Equal(ArtifactViewPhase.Shown, _s.Status.Phase);
    }

    [Fact]
    public void Anfangs_zu()
    {
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, false, null), _s.Status);
        Assert.Null(_s.Url);
    }

    [Fact]
    public void Erstes_Oeffnen_ohne_Datenordner_zeigt_den_Hinweis()
    {
        Assert.False(_s.Request("a", LinkA, "Seite A", dataFolderExists: false));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Consent, "a", "Seite A", false, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
        Assert.True(_s.Consent());
        Assert.Equal(ArtifactViewPhase.Loading, _s.Status.Phase);
        Assert.False(_s.Consent());                                   // ein zweites „Weiter“ lädt nicht noch einmal
        _s.Loaded();
        _s.Close();
        // Im selben Lauf kein zweiter Hinweis, auch wenn der Ordner (noch) fehlt.
        Assert.True(_s.Request("b", LinkB, null, dataFolderExists: false));
        Assert.Equal(ArtifactViewPhase.Loading, _s.Status.Phase);
    }

    [Fact]
    public void Mit_Datenordner_wird_gleich_geladen()
    {
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
        Assert.False(_s.Consent());                                   // ohne Hinweis kein „Weiter“
        Assert.Equal(ArtifactViewPhase.Loading, _s.Status.Phase);
        _s.Loaded();
        Assert.Equal(ArtifactViewPhase.Shown, _s.Status.Phase);
    }

    [Fact]
    public void Neues_Artefakt_ersetzt_das_alte()
    {
        ShowA();
        Assert.True(_s.Request("b", LinkB, "Seite B", dataFolderExists: true));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "b", "Seite B", false, null), _s.Status);
        Assert.Equal(LinkB, _s.Url);
        _s.Loaded();
        // Derselbe Schlüssel bei „angezeigt“ lädt nicht neu.
        Assert.False(_s.Request("b", LinkB, "Seite B", dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Shown, _s.Status.Phase);
        // Ebenso während des Ladens.
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Loading, _s.Status.Phase);
        Assert.Null(_s.Status.Title);
    }

    [Fact]
    public void Gleicher_Schluessel_nach_Fehler_laedt_neu()   // „Neu laden“ = Request mit demselben Schlüssel
    {
        ShowA();
        _s.Failed(ArtifactViewReasons.Crashed);
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Failed, "a", "Seite A", false, "crashed"), _s.Status);
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
    }

    [Fact]
    public void Nur_echte_Artefakt_Links_werden_geladen()
    {
        Assert.False(_s.Request("x", "https://claude.ai.example.com/artifact/x", null, dataFolderExists: true));
        Assert.False(_s.Request("x", "http://claude.ai/artifact/x", null, dataFolderExists: true));
        Assert.False(_s.Request("x", "https://claude.ai/login", null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Closed, _s.Status.Phase);
        Assert.Null(_s.Url);
        ShowA();
        Assert.False(_s.Request("x", "https://example.com/artifact/x", null, dataFolderExists: true));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Shown, "a", "Seite A", false, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
        // Der Link wird normalisiert (Abfrage und Fragment fallen weg).
        Assert.True(_s.Request("b", "https://CLAUDE.AI/artifact/AbC-12?x=1#y", null, dataFolderExists: true));
        Assert.Equal("https://claude.ai/artifact/AbC-12", _s.Url);
        Assert.Throws<ArgumentException>(() => _s.Request("", LinkA, null, true));
        Assert.Throws<ArgumentNullException>(() => _s.Request(null!, LinkA, null, true));
    }

    [Fact]
    public void Schliessen_waehrend_Laden_bleibt_zu()
    {
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));
        _s.Close();
        _s.Loaded();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, false, null), _s.Status);
        Assert.Null(_s.Url);
        _s.Failed(ArtifactViewReasons.LoadFailed);
        _s.Blocked(ArtifactViewReasons.DebugSwitch);
        Assert.Equal(ArtifactViewPhase.Closed, _s.Status.Phase);      // späte Meldungen ändern nichts
        // Schließen während des Hinweises ebenso (neuer Lauf ohne Datenordner).
        var fresh = new ArtifactViewSession();
        Assert.False(fresh.Request("a", LinkA, null, dataFolderExists: false));
        fresh.Close();
        Assert.False(fresh.Consent());
        Assert.Equal(ArtifactViewPhase.Closed, fresh.Status.Phase);
    }

    [Fact]
    public void Gesperrt_bleibt_bis_zum_Schliessen()
    {
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));
        _s.Blocked(ArtifactViewReasons.DebugSwitch);
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Blocked, "a", "Seite A", false, "debug-switch"), _s.Status);
        _s.Loaded();
        Assert.Equal(ArtifactViewPhase.Blocked, _s.Status.Phase);
        _s.Failed(ArtifactViewReasons.Crashed);
        Assert.Equal(ArtifactViewPhase.Blocked, _s.Status.Phase);
        Assert.False(_s.ShowsKey("a"));
        _s.Close();
        Assert.Equal(ArtifactViewPhase.Closed, _s.Status.Phase);
    }

    [Fact]
    public void Gesperrt_dann_Request_ist_ein_neuer_Versuch()
    {
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));
        _s.Blocked(ArtifactViewReasons.Folder);
        Assert.True(_s.Request("a", LinkA, "Seite A", dataFolderExists: true));   // derselbe Schlüssel: neu prüfen und laden
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
        _s.Blocked(ArtifactViewReasons.Unreadable);
        Assert.True(_s.Request("b", LinkB, null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Loading, _s.Status.Phase);
    }

    [Fact]
    public void Unbekannte_Gruende_bleiben_im_sicheren_Zustand()
    {
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        _s.Blocked("irgendwas");
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Blocked, "a", null, false, "unreadable"), _s.Status);
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        _s.Failed("crashed-ish");
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Failed, "a", null, false, "load-failed"), _s.Status);
        // Ein Sperrgrund ist kein Fehlergrund und umgekehrt.
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        _s.Failed(ArtifactViewReasons.DebugSwitch);
        Assert.Equal("load-failed", _s.Status.Reason);
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        _s.Blocked(ArtifactViewReasons.Crashed);
        Assert.Equal("unreadable", _s.Status.Reason);
    }

    [Fact]
    public void Gruende_der_Pruefung()
    {
        Assert.Null(ArtifactViewReasons.ForGuard(ArtifactViewGuardResult.Ok));
        Assert.Equal("debug-switch", ArtifactViewReasons.ForGuard(ArtifactViewGuardResult.DebugSwitch));
        Assert.Equal("folder", ArtifactViewReasons.ForGuard(ArtifactViewGuardResult.FolderMismatch));
        Assert.Equal("unreadable", ArtifactViewReasons.ForGuard(ArtifactViewGuardResult.Unreadable));
        Assert.Equal("unreadable", ArtifactViewReasons.ForGuard((ArtifactViewGuardResult)99));
    }

    [Fact]
    public void Abdocken_nur_wenn_etwas_angezeigt_wird()
    {
        Assert.False(_s.Undock());                                    // zu
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: false));
        Assert.False(_s.Undock());                                    // Hinweis
        Assert.True(_s.Consent());
        Assert.True(_s.Undock());                                     // lädt
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", null, true, null), _s.Status);
        Assert.False(_s.Undock());                                    // zweimal
        Assert.True(_s.Dock());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", null, false, null), _s.Status);

        _s.Loaded();
        Assert.True(_s.Undock());                                     // angezeigt: lädt im Fenster neu
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", null, true, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
        Assert.True(_s.Dock());
        _s.Loaded();

        _s.Failed(ArtifactViewReasons.LoadFailed);
        Assert.True(_s.Undock());                                     // Fehler: neu laden, Grund weg
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", null, true, null), _s.Status);
        _s.Loaded();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Shown, "a", null, true, null), _s.Status);
        Assert.True(_s.Dock());

        _s.Blocked(ArtifactViewReasons.DebugSwitch);                  // Prüfung beim Neuanlegen in der Schublade
        Assert.False(_s.Undock());                                    // gesperrt
        Assert.False(_s.Status.Detached);
        Assert.Equal(ArtifactViewPhase.Blocked, _s.Status.Phase);
    }

    [Fact]   // Ab- und Andocken laden am neuen Ort neu
    public void Andocken_und_Fenster_schliessen()
    {
        ShowA();
        Assert.False(_s.Dock());                                      // nicht abgedockt
        Assert.Equal(ArtifactViewPhase.Shown, _s.Status.Phase);

        // Aus „angezeigt“: abdocken → lädt im Fenster, geladen → angezeigt; andocken → lädt in der Schublade.
        Assert.True(_s.Undock());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", true, null), _s.Status);
        _s.Loaded();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Shown, "a", "Seite A", true, null), _s.Status);
        Assert.True(_s.Dock());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
        _s.WindowClosed();                                            // das Fenster schließt nach dem Andocken: kein Einfluss
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
        _s.Loaded();
        Assert.Equal(ArtifactViewPhase.Shown, _s.Status.Phase);

        // Aus „Fehler“ ebenso: nach dem Neuladen bleibt kein „failed“ stehen.
        Assert.True(_s.Undock());
        _s.Failed(ArtifactViewReasons.Crashed);
        Assert.True(_s.Dock());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
        _s.Loaded();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Shown, "a", "Seite A", false, null), _s.Status);

        Assert.True(_s.Undock());
        _s.Loaded();
        // Ein anderes Artefakt bei abgedockter Anzeige lädt im Fenster (bleibt abgedockt).
        Assert.True(_s.Request("b", LinkB, null, dataFolderExists: true));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "b", null, true, null), _s.Status);
        _s.WindowClosed();                                            // ✕ des Fensters
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, false, null), _s.Status);
        Assert.Null(_s.Url);
    }

    [Fact]
    public void Andocken_aus_gesperrt_ist_ein_neuer_Versuch()
    {
        ShowA();
        Assert.True(_s.Undock());
        _s.Blocked(ArtifactViewReasons.Folder);                       // Prüfung beim Anlegen im Fenster
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Blocked, "a", "Seite A", true, "folder"), _s.Status);
        Assert.False(_s.Undock());
        Assert.True(_s.Dock());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "Seite A", false, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
    }

    [Fact]
    public void Schliessen_beendet_auch_das_Abdocken()
    {
        ShowA();
        Assert.True(_s.Undock());
        _s.Close();                                                   // etwa artifacts.inApp aus
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, false, null), _s.Status);
    }

    [Fact]
    public void Abmelden_setzt_den_Hinweis_zurueck()
    {
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: false));
        Assert.True(_s.Consent());
        _s.Loaded();
        Assert.True(_s.Undock());
        _s.SignedOut();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, false, null), _s.Status);
        Assert.Null(_s.Url);
        // Der Datenordner ist weg: Der Hinweis kommt wieder.
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: false));
        Assert.Equal(ArtifactViewPhase.Consent, _s.Status.Phase);
    }

    [Fact]
    public void Nach_jedem_Abmelden_kommt_der_Hinweis_auch_bei_bestehendem_Ordner()
    {
        // Auch wenn der Ordner „noch in Benutzung“ blieb (oder neu angelegt wurde), gilt der Hinweis wieder.
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        _s.SignedOut();
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Consent, _s.Status.Phase);
        Assert.True(_s.Consent());
        Assert.Equal(ArtifactViewPhase.Loading, _s.Status.Phase);
        _s.Close();
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));   // danach gleich Laden
        _s.Close();
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: false));  // auch ohne Ordner: das „Weiter“ gilt für den Lauf
    }

    [Fact]
    public void Zweites_Request_im_Hinweis_nach_dem_Abmelden_bleibt_im_Hinweis()
    {
        Assert.True(_s.Request("a", LinkA, null, dataFolderExists: true));
        _s.SignedOut();
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Consent, _s.Status.Phase);
        // Anderer Schlüssel, Ordner besteht: ersetzt nur Schlüssel, Titel und Link, bleibt im Hinweis.
        Assert.False(_s.Request("b", LinkB, "Seite B", dataFolderExists: true));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Consent, "b", "Seite B", false, null), _s.Status);
        Assert.Equal(LinkB, _s.Url);
        // Auch ein drittes Mal; erst „Weiter“ lädt – den zuletzt gewählten Eintrag.
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Consent, _s.Status.Phase);
        Assert.True(_s.Consent());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", null, false, null), _s.Status);
        Assert.Equal(LinkA, _s.Url);
        // Ein neues Abmelden setzt den Hinweis wieder.
        _s.SignedOut();
        Assert.False(_s.Request("b", LinkB, null, dataFolderExists: true));
        Assert.Equal(ArtifactViewPhase.Consent, _s.Status.Phase);
    }

    [Fact]
    public void ShowsKey_nur_bei_Laden_oder_Anzeigen()
    {
        Assert.False(_s.ShowsKey("a"));
        Assert.False(_s.Request("a", LinkA, null, dataFolderExists: false));
        Assert.False(_s.ShowsKey("a"));                               // Hinweis
        Assert.True(_s.Consent());
        Assert.True(_s.ShowsKey("a"));                                // lädt
        Assert.False(_s.ShowsKey("b"));
        Assert.False(_s.ShowsKey("A"));                               // ordinal
        _s.Loaded();
        Assert.True(_s.ShowsKey("a"));                                // angezeigt
        Assert.True(_s.Undock());
        Assert.True(_s.ShowsKey("a"));                                // auch abgedockt
        _s.Failed(ArtifactViewReasons.Crashed);
        Assert.False(_s.ShowsKey("a"));                               // Fehler
        _s.Close();
        Assert.False(_s.ShowsKey("a"));
    }

    // ---- Option „immer abgedockt“ (Fenster der Zentrale)

    private static ArtifactViewSession Always() => new(alwaysDetached: true);

    [Fact]
    public void ImmerAbgedockt_jede_Phase_Detached()
    {
        var s = Always();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, true, null), s.Status);
        Assert.False(s.Request("a", LinkA, "A", dataFolderExists: false));
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Consent, "a", "A", true, null), s.Status);
        Assert.True(s.Consent());
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Loading, "a", "A", true, null), s.Status);
        s.Loaded();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Shown, "a", "A", true, null), s.Status);
        s.Failed(ArtifactViewReasons.Crashed);
        Assert.Equal(ArtifactViewPhase.Failed, s.Status.Phase);
        Assert.True(s.Status.Detached);
        s.Blocked(ArtifactViewReasons.Folder);
        Assert.Equal(ArtifactViewPhase.Blocked, s.Status.Phase);
        Assert.True(s.Status.Detached);
        s.Close();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, true, null), s.Status);
    }

    [Fact]
    public void ImmerAbgedockt_Undock_und_Dock_aendern_nichts()
    {
        var s = Always();
        Assert.True(s.Request("a", LinkA, "A", dataFolderExists: true));
        s.Loaded();
        var before = s.Status;
        Assert.False(s.Undock());
        Assert.Equal(before, s.Status);
        Assert.False(s.Dock());
        Assert.Equal(before, s.Status);
        Assert.True(s.Status.Detached);
    }

    [Fact]
    public void ImmerAbgedockt_WindowClosed_schliesst()
    {
        var s = Always();
        Assert.True(s.Request("a", LinkA, "A", dataFolderExists: true));
        s.Loaded();
        s.WindowClosed();
        Assert.Equal(new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, true, null), s.Status);
        Assert.Null(s.Url);
    }

    [Fact]
    public void ImmerAbgedockt_Weiter_einmal_je_Lauf_und_nach_SignedOut_wieder()
    {
        var s = Always();
        Assert.False(s.Request("a", LinkA, null, dataFolderExists: false));
        Assert.True(s.Consent());
        s.Close();
        Assert.True(s.Request("b", LinkB, null, dataFolderExists: false));   // im selben Lauf kein zweiter Hinweis
        s.SignedOut();
        Assert.True(s.Status.Detached);
        Assert.False(s.Request("a", LinkA, null, dataFolderExists: true));   // nach dem Abmelden wieder der Hinweis
        Assert.Equal(ArtifactViewPhase.Consent, s.Status.Phase);
        Assert.True(s.Status.Detached);
    }
}
