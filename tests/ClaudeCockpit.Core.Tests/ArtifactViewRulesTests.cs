// ArtifactViewRulesTests.cs – reine Regeln der Anzeige claude.ai im Hauptfenster (ArtifactViewRules): Lage über der
//                             gemeldeten Fläche, Ziel von F6 und Umschalt+F6, Ordner für „Abmelden und Daten löschen“,
//                             Texte der Hinweisleiste
// Stand: 2026-12-01
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactViewRulesTests
{
    private static ArtifactViewStatus Status(ArtifactViewPhase phase, bool detached = false) =>
        new(phase, "k", null, detached, null);

    private static readonly ArtifactViewStatus Loading = Status(ArtifactViewPhase.Loading);

    /// <summary>Mehrfachklick (2026-12-01): nur dasselbe, schon angedockt offene Artefakt lässt den Kopf aufleuchten.</summary>
    [Theory]
    [InlineData(ArtifactViewPhase.Shown, ArtifactViewPhase.Shown, true)]
    [InlineData(ArtifactViewPhase.Loading, ArtifactViewPhase.Loading, true)]
    [InlineData(ArtifactViewPhase.Consent, ArtifactViewPhase.Consent, true)]
    [InlineData(ArtifactViewPhase.Failed, ArtifactViewPhase.Loading, true)]    // Fehler: der Klick lädt neu, dieselbe Anzeige
    [InlineData(ArtifactViewPhase.Blocked, ArtifactViewPhase.Loading, true)]
    [InlineData(ArtifactViewPhase.Closed, ArtifactViewPhase.Loading, false)]   // die Seite öffnet die Schublade selbst
    [InlineData(ArtifactViewPhase.Shown, ArtifactViewPhase.Closed, false)]
    [InlineData(ArtifactViewPhase.Closed, ArtifactViewPhase.Closed, false)]
    public void Reveal_nur_wenn_die_Anzeige_vorher_und_jetzt_angedockt_offen_ist(ArtifactViewPhase before, ArtifactViewPhase now, bool reveal)
    {
        Assert.Equal(reveal, ArtifactViewRules.RevealAfterRequest(Status(before), Status(now)));
        // Abgedockt holt das Cockpit das Fenster der Anzeige nach vorn, die Schublade zeigt nichts auf.
        Assert.False(ArtifactViewRules.RevealAfterRequest(Status(before, detached: true), Status(now, detached: true)));
        Assert.False(ArtifactViewRules.RevealAfterRequest(Status(before, detached: true), Status(now)));
        Assert.False(ArtifactViewRules.RevealAfterRequest(Status(before), Status(now, detached: true)));
    }

    [Fact]
    public void Reveal_nur_bei_gleichem_Schluessel()
    {
        var shown = Status(ArtifactViewPhase.Shown);
        Assert.True(ArtifactViewRules.RevealAfterRequest(shown, shown with { Title = "neuer Titel" }));
        Assert.False(ArtifactViewRules.RevealAfterRequest(shown, shown with { Key = "K" }));   // ordinal
        Assert.False(ArtifactViewRules.RevealAfterRequest(shown, shown with { Key = "anderer" }));
        Assert.False(ArtifactViewRules.RevealAfterRequest(shown with { Key = null }, shown with { Key = null }));
        Assert.Throws<ArgumentNullException>(() => ArtifactViewRules.RevealAfterRequest(null!, shown));
        Assert.Throws<ArgumentNullException>(() => ArtifactViewRules.RevealAfterRequest(shown, null!));
    }

    [Fact]
    public void Reveal_mit_der_Session_zweiter_Klick_auf_dasselbe_Artefakt()
    {
        const string link = "https://claude.ai/artifact/aaaaaaaa";
        var session = new ArtifactViewSession();
        var before = session.Status;
        Assert.True(session.Request("k", link, null, dataFolderExists: true));
        Assert.False(ArtifactViewRules.RevealAfterRequest(before, session.Status));   // erster Klick: die Schublade öffnet wie bisher
        session.Loaded();
        before = session.Status;
        Assert.False(session.Request("k", link, null, dataFolderExists: true));
        Assert.True(ArtifactViewRules.RevealAfterRequest(before, session.Status));
        before = session.Status;
        Assert.True(session.Request("k2", link, null, dataFolderExists: true));
        Assert.False(ArtifactViewRules.RevealAfterRequest(before, session.Status));   // neuer Schlüssel: die Seite öffnet selbst
    }

    [Fact]
    public void Lage_in_DIP_ueber_der_gemeldeten_Flaeche()
    {
        var bounds = new ArtifactViewBoundsMessage(true, 600, 40, 480, 700);

        Assert.Equal(new ArtifactViewPlacement(true, 600, 40, 480, 700), ArtifactViewRules.Place(bounds, 1.0, Loading));
        // CSS-Pixel × ZoomFactor des Hauptfenster-WebView2 = DIP.
        Assert.Equal(new ArtifactViewPlacement(true, 750, 50, 600, 875), ArtifactViewRules.Place(bounds, 1.25, Loading));
        Assert.Equal(new ArtifactViewPlacement(true, 300, 20, 240, 350),
                     ArtifactViewRules.Place(bounds, 0.5, Status(ArtifactViewPhase.Shown)));
    }

    [Fact]
    public void Vor_der_ersten_Meldung_und_bei_unsichtbar_eingeklappt()
    {
        Assert.Equal(ArtifactViewPlacement.Hidden, ArtifactViewRules.Place(null, 1.0, Loading));
        Assert.Equal(ArtifactViewPlacement.Hidden,
                     ArtifactViewRules.Place(new ArtifactViewBoundsMessage(false, 0, 0, 0, 0), 1.0, Loading));
        // Auch ein „unsichtbar“ mit altem Rechteck bleibt eingeklappt.
        Assert.Equal(ArtifactViewPlacement.Hidden,
                     ArtifactViewRules.Place(new ArtifactViewBoundsMessage(false, 10, 10, 400, 400), 1.0, Loading));
        Assert.False(ArtifactViewPlacement.Hidden.Visible);
        Assert.Equal(0, ArtifactViewPlacement.Hidden.Width);
    }

    [Theory]
    [InlineData(0.99, 300)]
    [InlineData(300, 0.5)]
    [InlineData(0, 0)]
    public void Breite_oder_Hoehe_unter_1_eingeklappt(double width, double height)
    {
        var bounds = new ArtifactViewBoundsMessage(true, 10, 10, width, height);
        Assert.Equal(ArtifactViewPlacement.Hidden, ArtifactViewRules.Place(bounds, 1.0, Loading));
    }

    [Fact]
    public void Breite_und_Hoehe_genau_1_gelten()
    {
        var bounds = new ArtifactViewBoundsMessage(true, 0, 0, 1, 1);
        Assert.Equal(new ArtifactViewPlacement(true, 0, 0, 1, 1), ArtifactViewRules.Place(bounds, 1.0, Loading));
    }

    [Theory]
    [InlineData(ArtifactViewPhase.Closed)]
    [InlineData(ArtifactViewPhase.Consent)]
    [InlineData(ArtifactViewPhase.Failed)]
    [InlineData(ArtifactViewPhase.Blocked)]
    public void Nur_beim_Laden_und_Anzeigen_sichtbar(ArtifactViewPhase phase)
    {
        // Hinweis, Fehler und Sperre zeigt die Seite in der Fläche (Texte und Knöpfe); die Anzeige darf sie nicht verdecken.
        var bounds = new ArtifactViewBoundsMessage(true, 600, 40, 480, 700);
        Assert.Equal(ArtifactViewPlacement.Hidden, ArtifactViewRules.Place(bounds, 1.0, Status(phase)));
        Assert.True(ArtifactViewRules.Place(bounds, 1.0, Status(ArtifactViewPhase.Shown)).Visible);
    }

    [Fact]
    public void Abgedockt_nie_in_der_Schublade()
    {
        var bounds = new ArtifactViewBoundsMessage(true, 600, 40, 480, 700);
        Assert.Equal(ArtifactViewPlacement.Hidden,
                     ArtifactViewRules.Place(bounds, 1.0, Status(ArtifactViewPhase.Shown, detached: true)));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Ungueltiger_Zoom_gilt_als_1(double zoom)
    {
        var bounds = new ArtifactViewBoundsMessage(true, 600, 40, 480, 700);
        Assert.Equal(new ArtifactViewPlacement(true, 600, 40, 480, 700), ArtifactViewRules.Place(bounds, zoom, Loading));
    }

    [Fact]
    public void F6_fuehrt_ins_Terminal_Umschalt_F6_auf_die_Liste()
    {
        // F6 → Terminal (focus), Umschalt+F6 → „← Liste“ (artifact-view-focus back).
        Assert.Equal(HostMessages.Focus(), ArtifactViewRules.BackKeyMessage(shift: false, detached: false));
        Assert.Equal("""{"type":"artifact-view-focus","target":"back"}""", ArtifactViewRules.BackKeyMessage(shift: true, detached: false));
    }

    [Fact]
    public void Abgedockt_F6_in_den_Kopf_Umschalt_F6_auf_Andocken()
    {
        Assert.Equal("""{"type":"artifact-view-focus","target":"head"}""", ArtifactViewRules.BackKeyMessage(shift: false, detached: true));
        Assert.Equal("""{"type":"artifact-view-focus","target":"back"}""", ArtifactViewRules.BackKeyMessage(shift: true, detached: true));
    }

    // ohne Prüf-Option nur genau der Standardordner, mit Prüf-Option nur genau sie und nur echt
    // unter dem Temp-Ordner. Feste Werte für Standard- und Temp-Ordner (die App setzt DefaultFolder und Path.GetTempPath()).
    private const string DefaultFolder = @"C:\Users\x\AppData\Local\ClaudeCockpit\WebView2-claude";
    private const string TempRoot = @"C:\Users\x\AppData\Local\Temp\";

    [Theory]
    // Standardordner, ohne Rücksicht auf Groß-/Kleinschreibung und abschließende Trenner.
    [InlineData(DefaultFolder, null, DefaultFolder)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit\WebView2-claude\", null, DefaultFolder)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit\webview2-CLAUDE", null, @"C:\Users\x\AppData\Local\ClaudeCockpit\webview2-CLAUDE")]
    // Nie ein anderer, nie der gemeinsame Ordner der Cockpit-Fenster, nie ein übergeordneter, nie ein gleichnamiger anderswo.
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit\WebView2", null, null)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit", null, null)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit\WebView2-claude-alt", null, null)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit\WebView2-claude\..", null, null)]
    [InlineData(@"D:\x\WebView2-claude", null, null)]
    // Nur voll qualifiziert, kein Laufwerk allein, kein Gerätepfad.
    [InlineData(@"WebView2-claude", null, null)]
    [InlineData(@"\x\WebView2-claude", null, null)]
    [InlineData(@"C:WebView2-claude", null, null)]
    [InlineData(@"C:\", null, null)]
    [InlineData(@"\\?\C:\x\WebView2-claude", null, null)]
    [InlineData(@"\\.\C:\x\WebView2-claude", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    // Prüf-Option: genau dieser Ordner und nur echt unter dem Temp-Ordner.
    [InlineData(@"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude", @"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude", @"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude")]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude", @"c:\users\x\appdata\local\temp\cockpit prüfung\ANZEIGE-claude\", @"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude")]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung", @"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude", null)]
    [InlineData(DefaultFolder, @"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude", null)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit", @"C:\Users\x\AppData\Local\ClaudeCockpit", null)]
    [InlineData(@"F:\Archiv", @"F:\Archiv", null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp", @"C:\Users\x\AppData\Local\Temp", null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\", @"C:\Users\x\AppData\Local\Temp\", null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\..\x", @"C:\Users\x\AppData\Local\Temp\..\x", null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temporary\x", @"C:\Users\x\AppData\Local\Temporary\x", null)]
    [InlineData(@"C:\", @"C:\", null)]
    public void Abmelden_loescht_nur_den_eigenen_Ordner(string? folder, string? option, string? expected)
    {
        Assert.Equal(expected, ArtifactViewRules.DeletableDataFolder(folder, option, DefaultFolder, TempRoot));
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\Cockpit Prüfung\anzeige-claude", true)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a", true)]
    [InlineData(@"c:\USERS\x\appdata\local\TEMP\a\", true)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a\..\b", true)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp", false)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\", false)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\.", false)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\..\x", false)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit", false)]
    [InlineData(@"C:\Users\x\AppData\Local\ClaudeCockpit\WebView2-claude", false)]
    [InlineData(@"C:\Users\x\AppData\Local", false)]
    [InlineData(@"F:\Archiv", false)]
    [InlineData(@"C:\Users\x\AppData\Local\Temporary\x", false)]
    [InlineData(@"Temp\x", false)]
    [InlineData(@"\\?\C:\Users\x\AppData\Local\Temp\a", false)]
    [InlineData(@"\\server\Temp\a", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Pruefordner_nur_echt_unter_Temp(string? path, bool expected)
    {
        // gilt für --cockpit-artifact-view-data (LaunchOptions) und für den Löschpfad beim Abmelden.
        Assert.Equal(expected, ArtifactViewFolders.IsUnderTemp(path, TempRoot));
        Assert.Equal(expected, ArtifactViewFolders.IsUnderTemp(path, TempRoot.TrimEnd(Path.DirectorySeparatorChar)));   // ohne Trenner
    }

    [Theory]
    [InlineData(null, TempOnlyProblem.Missing, null)]
    [InlineData("", TempOnlyProblem.Missing, null)]
    [InlineData("   ", TempOnlyProblem.Missing, null)]
    [InlineData(@"Temp\x", TempOnlyProblem.NotFullyQualified, null)]
    [InlineData(@"C:Temp\x", TempOnlyProblem.NotFullyQualified, null)]
    [InlineData("C:\\Users\\x\\AppData\\Local\\Temp\\a\0b", TempOnlyProblem.Invalid, null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp", TempOnlyProblem.NotUnderTemp, null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a\..", TempOnlyProblem.NotUnderTemp, null)]
    [InlineData(@"F:\Archiv", TempOnlyProblem.NotUnderTemp, null)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a", TempOnlyProblem.None, @"C:\Users\x\AppData\Local\Temp\a")]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a\..\b", TempOnlyProblem.None, @"C:\Users\x\AppData\Local\Temp\b")]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\b\", TempOnlyProblem.None, @"C:\Users\x\AppData\Local\Temp\b\")]   // Trenner bleibt
    public void Pruef_Option_nur_echt_unter_Temp_mit_Grund(string? value, TempOnlyProblem expected, string? expectedFull)
    {
        // eine Regel für die Prüf-Optionen des Cockpits (LaunchOptions) und des
        // Servers (McpServerOptions --tasks-data); die Meldungen bleiben beim Aufrufer.
        Assert.Equal(expected, ArtifactViewFolders.CheckTempOnly(value, TempRoot, out var full));
        Assert.Equal(expectedFull, full);
    }

    [Fact]
    public void Browser_Link_nur_fuer_bekannte_nicht_geloeschte_Eintraege()
    {
        const string link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
        Assert.Equal(link, ArtifactViewRules.BrowserLink(new ArtifactLookup("k1", link, "Titel", false)));
        Assert.Null(ArtifactViewRules.BrowserLink(null));                                                  // unbekannt
        Assert.Null(ArtifactViewRules.BrowserLink(new ArtifactLookup("k1", link, "Titel", true)));         // gelöscht
        Assert.Null(ArtifactViewRules.BrowserLink(new ArtifactLookup("k1", "https://example.com/x", null, false)));   // kein Artefakt-Link
        Assert.Null(ArtifactViewRules.BrowserLink(new ArtifactLookup("k1", "javascript:alert(1)", null, false)));
    }

    [Fact]
    public void Name_des_Datenordners()
    {
        Assert.Equal("WebView2-claude", ArtifactViewRules.DataFolderName);
    }

    [Fact]
    public void Texte_des_Abmeldens_und_der_Einstellung()
    {
        Assert.Equal("claude.ai im Cockpit: abgemeldet, Daten gelöscht.", HostTexts.ArtifactViewSignedOut);
        Assert.Equal("claude.ai im Cockpit: abgemeldet, Daten geleert; der Ordner ist noch in Benutzung (anderes Cockpit?).",
                     HostTexts.ArtifactViewSignedOutFolderInUse);
        Assert.Equal("claude.ai im Cockpit: Abmelden nicht abgeschlossen; die Daten ließen sich weder löschen noch leeren.",
                     HostTexts.ArtifactViewSignOutIncomplete);
        Assert.Equal("Die Einstellung „Artefakte im Cockpit anzeigen“ wurde nicht gespeichert (Datei gesperrt).",
                     HostTexts.ArtifactsInAppNotSaved("Datei gesperrt"));
    }
}
