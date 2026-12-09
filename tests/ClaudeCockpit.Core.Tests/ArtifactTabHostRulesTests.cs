// ArtifactTabHostRulesTests.cs – Tests der reinen Regeln, nach denen das Fenster der Zentrale seine Reiter-Steuerelemente führt
// Zweck:
//        Sichtbarkeit und Speicherziel je Reiter (ArtifactTabLayout), Nachziehen des Fokus nach einem Wechsel, Kennung je Host
//        (ArtifactTabSlots: ein spätes Ereignis eines freigegebenen Steuerelements trifft nie den neuen Host desselben
//        Schlüssels), die Aktionen je Tür (ArtifactTabDoors) und das Ziel eines Wunsches aus dem Cockpit
//        (CentralArtifactTabTarget, ArtifactTabMatch: derselbe Artefakt über Schlüssel, Alias oder Link ergibt nie einen zweiten Reiter).
// Stand: 2026-11-25
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ArtifactTabHostRulesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private static string Url(string id) => "https://claude.ai/artifact/" + id;

    // ── Sichtbarkeit und Speicherziel ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true, ArtifactTabPhase.Loading, true)]
    [InlineData(true, ArtifactTabPhase.Shown, true)]
    [InlineData(true, ArtifactTabPhase.Failed, false)]     // die Kopfseite zeigt den Fehler in der Fläche
    [InlineData(true, ArtifactTabPhase.Blocked, false)]
    [InlineData(true, ArtifactTabPhase.Consent, false)]
    [InlineData(true, ArtifactTabPhase.NotLoaded, false)]
    [InlineData(false, ArtifactTabPhase.Shown, false)]
    [InlineData(false, ArtifactTabPhase.Loading, false)]
    public void Sichtbar_nur_der_vordere_beim_Laden_und_Anzeigen(bool front, ArtifactTabPhase phase, bool visible) =>
        Assert.Equal(visible, ArtifactTabLayout.Visible(front, phase));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]    // Menü offen: Steuerelement verborgen
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void Gezeigt_ist_sichtbar_ausser_bei_offenem_Menue(bool visible, bool menuOpen, bool shown) =>
        Assert.Equal(shown, ArtifactTabLayout.Shown(visible, menuOpen));

    [Theory]
    [InlineData(true, false, false)]   // vorn, Fenster offen: Normal
    [InlineData(true, true, true)]     // vorn, Fenster minimiert: Low, bleibt aber sichtbar und geladen
    [InlineData(false, false, true)]   // verdeckt: Low
    [InlineData(false, true, true)]
    public void Speicherziel_Low_wenn_verdeckt_oder_minimiert(bool visible, bool minimized, bool low) =>
        Assert.Equal(low, ArtifactTabLayout.LowMemory(visible, minimized));

    [Fact]
    public void Geladene_und_verdeckte_geladene_Reiter_zaehlen()
    {
        var t = new ArtifactTabs();
        Assert.Equal(0, ArtifactTabLayout.LoadedCount(t.View));
        Assert.False(ArtifactTabLayout.HasHiddenLoaded(t.View));
        t.Open("a", Url("aaaaaa1"), "A", true, T0);   // lädt, vorn
        Assert.Equal(1, ArtifactTabLayout.LoadedCount(t.View));
        Assert.False(ArtifactTabLayout.HasHiddenLoaded(t.View));   // der vordere zählt nie als verdeckt
        t.Open("b", Url("bbbbbb2"), "B", true, T0);   // a verdeckt und lädt noch
        Assert.Equal(2, ArtifactTabLayout.LoadedCount(t.View));
        Assert.True(ArtifactTabLayout.HasHiddenLoaded(t.View));
        t.Unload("a");
        Assert.Equal(1, ArtifactTabLayout.LoadedCount(t.View));
        Assert.False(ArtifactTabLayout.HasHiddenLoaded(t.View));
        t.Loaded("b");
        t.Failed("b", ArtifactViewReasons.Crashed);
        Assert.Equal(0, ArtifactTabLayout.LoadedCount(t.View));
    }

    [Theory]
    [InlineData(ArtifactTabPhase.Loading, null, true)]
    [InlineData(ArtifactTabPhase.Shown, null, true)]
    [InlineData(ArtifactTabPhase.Failed, ArtifactViewReasons.LoadFailed, true)]   // das Steuerelement bleibt
    [InlineData(ArtifactTabPhase.Failed, ArtifactViewReasons.Crashed, false)]     // der Host gibt es beim Absturz frei
    [InlineData(ArtifactTabPhase.Blocked, ArtifactViewReasons.Folder, false)]
    [InlineData(ArtifactTabPhase.Consent, null, false)]
    [InlineData(ArtifactTabPhase.NotLoaded, null, false)]
    public void Steuerelement_halten_Laden_Anzeigen_und_Fehler_ausser_Absturz(ArtifactTabPhase phase, string? reason, bool holds) =>
        Assert.Equal(holds, ArtifactTabLayout.HoldsControl(phase, reason));

    [Fact]
    public void Verdeckter_Fehler_startet_den_Zeitgeber_der_Frist()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("aaaaaa1"), "A", true, T0);
        t.Failed("a", ArtifactViewReasons.LoadFailed);
        t.Open("b", Url("bbbbbb2"), "B", true, T0);
        t.Loaded("b");
        Assert.True(ArtifactTabLayout.HasHiddenLoaded(t.View));
        t.Unload("a");
        Assert.False(ArtifactTabLayout.HasHiddenLoaded(t.View));
    }
    // ── Fokus nach einem Wechsel ─────────────────────────────────────────────────

    [Fact]
    public void Fokus_bleibt_wenn_er_nicht_in_einem_Reiter_lag()
    {
        // etwa in der Kopfseite: dort bleibt er
        Assert.Equal(ArtifactTabFocusMove.Stay,
                     ArtifactTabLayout.FocusAfterChange(windowActive: true, focusWasInTab: false, focusInVisibleFront: false,
                                                        frontVisible: true, frontReady: true));
    }

    [Fact]
    public void Fokus_bleibt_wenn_er_noch_im_sichtbaren_vorderen_liegt()
    {
        Assert.Equal(ArtifactTabFocusMove.Stay,
                     ArtifactTabLayout.FocusAfterChange(windowActive: true, focusWasInTab: true, focusInVisibleFront: true,
                                                        frontVisible: true, frontReady: true));
    }

    [Fact]
    public void Fokus_im_verborgenen_Reiter_geht_in_den_neuen_vorderen()
    {
        Assert.Equal(ArtifactTabFocusMove.Control,
                     ArtifactTabLayout.FocusAfterChange(windowActive: true, focusWasInTab: true, focusInVisibleFront: false,
                                                        frontVisible: true, frontReady: true));
    }

    [Fact]
    public void Richtet_sich_der_neue_vordere_noch_ein_erst_Kopf_dann_der_Reiter()
    {
        Assert.Equal(ArtifactTabFocusMove.HeadUntilReady,
                     ArtifactTabLayout.FocusAfterChange(windowActive: true, focusWasInTab: true, focusInVisibleFront: false,
                                                        frontVisible: true, frontReady: false));
    }

    [Fact]
    public void Ohne_sichtbaren_vorderen_Reiter_in_die_Kopfseite()
    {
        // nicht geladen, Hinweis, Fehler, Sperre, keine Reiter
        Assert.Equal(ArtifactTabFocusMove.Head,
                     ArtifactTabLayout.FocusAfterChange(windowActive: true, focusWasInTab: true, focusInVisibleFront: false,
                                                        frontVisible: false, frontReady: false));
    }

    [Fact]
    public void Nicht_aktives_Fenster_bekommt_keinen_Fokus()
    {
        // das Aktivieren legt ihn später (FocusAfterActivation); nie den Vordergrund nehmen
        Assert.Equal(ArtifactTabFocusMove.Stay,
                     ArtifactTabLayout.FocusAfterChange(windowActive: false, focusWasInTab: true, focusInVisibleFront: false,
                                                        frontVisible: true, frontReady: true));
    }

    // ── Kennung je Host ───────────────────────────────────────────────────────

    private sealed class Host;

    [Fact]
    public void Spaetes_Ereignis_eines_freigegebenen_Hosts_trifft_den_neuen_Host_desselben_Schluessels_nicht()
    {
        var slots = new ArtifactTabSlots<Host>();
        var first = new Host();
        slots.Add("a", first);
        Assert.True(slots.IsCurrent("a", first));
        Assert.Equal("a", slots.KeyOf(first));

        Assert.Same(first, slots.Remove("a"));   // geschlossen, entladen oder abgestürzt
        var second = new Host();
        slots.Add("a", second);                  // derselbe Schlüssel neu geöffnet

        Assert.False(slots.IsCurrent("a", first));   // Vergleich der Instanz, nicht des Schlüssels
        Assert.Null(slots.KeyOf(first));
        Assert.True(slots.IsCurrent("a", second));
        Assert.Equal("a", slots.KeyOf(second));
    }

    [Fact]
    public void Zweiter_Host_fuer_denselben_Schluessel_ist_ein_Programmfehler()
    {
        var slots = new ArtifactTabSlots<Host>();
        slots.Add("a", new Host());
        Assert.Throws<InvalidOperationException>(() => slots.Add("a", new Host()));
        Assert.Equal(1, slots.Count);
    }

    [Fact]
    public void RemoveAll_gibt_jeden_Host_genau_einmal_zurueck_und_leert()
    {
        var slots = new ArtifactTabSlots<Host>();
        var a = new Host();
        var b = new Host();
        slots.Add("a", a);
        slots.Add("b", b);
        var removed = slots.RemoveAll();
        Assert.Equal(2, removed.Count);
        Assert.Contains(a, removed);
        Assert.Contains(b, removed);
        Assert.Equal(0, slots.Count);
        Assert.Null(slots.Get("a"));
        Assert.Null(slots.KeyOf(a));
        Assert.Null(slots.Remove("a"));   // mehrfach ohne Wirkung
    }

    [Fact]
    public void All_ist_ein_Schnappschuss()
    {
        var slots = new ArtifactTabSlots<Host>();
        slots.Add("a", new Host());
        slots.Add("b", new Host());
        var all = slots.All;
        foreach (var (key, _) in all)
            slots.Remove(key);   // Entfernen während des Durchlaufs wirft nicht
        Assert.Equal(2, all.Count);
        Assert.Equal(0, slots.Count);
    }

    // ── Türen ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("select", true)]
    [InlineData("load", true)]
    [InlineData("reload", true)]
    [InlineData("browser", true)]
    [InlineData("close", true)]
    [InlineData("close-others", true)]
    [InlineData("window", false)]
    [InlineData("to-central", false)]
    [InlineData("menu-open", true)]     // nur die Kopfseite meldet das Kontextmenü
    [InlineData("menu-close", true)]
    [InlineData("", false)]
    public void Kopfseite_der_Zentrale_nimmt_nur_ihre_Aktionen(string action, bool accepted) =>
        Assert.Equal(accepted, ArtifactTabDoors.HeadAccepts(action));

    [Fact]
    public void Seite_der_Zentrale_nur_window_Hauptseite_nur_to_central()
    {
        foreach (var action in ArtifactTabActions.All)
        {
            Assert.Equal(action == ArtifactTabActions.Window, ArtifactTabDoors.CentralPageAccepts(action));
            Assert.Equal(action == ArtifactTabActions.ToCentral, ArtifactTabDoors.MainPageAccepts(action));
        }
        // jede Aktion hat genau eine Tür
        foreach (var action in ArtifactTabActions.All)
        {
            var doors = new[] { ArtifactTabDoors.HeadAccepts(action), ArtifactTabDoors.CentralPageAccepts(action),
                                ArtifactTabDoors.MainPageAccepts(action) };
            Assert.Single(doors, d => d);
        }
    }

    // ── Ziel eines Wunsches aus dem Cockpit ──────────────────────────────────────────

    [Fact]
    public void Wunsch_mit_bekanntem_Eintrag_nimmt_Schluessel_und_Titel_des_Verzeichnisses_und_den_Link_des_Wunsches()
    {
        var request = new CentralArtifactRequestData("tracker-key", Url("abc123x"), "Titel des Cockpits", T0);
        var known = new ArtifactLookup("catalog-key", Url("abc123x"), "Titel des Verzeichnisses", Deleted: false);
        var target = CentralArtifactTabTarget.FromRequest(request, known);
        Assert.Equal(new ArtifactTabEntry("catalog-key", Url("abc123x"), "Titel des Verzeichnisses"), target);
    }

    [Fact]
    public void Wunsch_ohne_Eintrag_behaelt_Schluessel_und_Titel_des_Wunsches()
    {
        var request = new CentralArtifactRequestData("link:0011223344556677", Url("abc123x"), "Titel", T0);
        Assert.Equal(new ArtifactTabEntry("link:0011223344556677", Url("abc123x"), "Titel"),
                     CentralArtifactTabTarget.FromRequest(request, known: null));
        // ein Eintrag ohne Titel lässt den Titel des Wunsches stehen
        var untitled = new ArtifactLookup("k", Url("abc123x"), Title: null, Deleted: false);
        Assert.Equal("Titel", CentralArtifactTabTarget.FromRequest(request, untitled).Title);
    }

    [Fact]
    public void Derselbe_Artefakt_ueber_Schluessel_Alias_oder_Link_ergibt_genau_einen_Reiter()
    {
        var link = Url("abc123x");
        var tabs = new ArtifactTabs();
        // 1. Bereich „Artefakte“: Schlüssel und Link des Verzeichnisses
        tabs.Open("catalog-key", link, "Titel", true, T0);
        // 2. Link aus „Letzte Nachrichten“, das Verzeichnis kennt ihn (Alias): derselbe Schlüssel; der Alias ist ein anderer
        //    Link, der Reiter bleibt
        var alias = Url("alias99x");
        var known = new ArtifactLookup("catalog-key", link, "Titel", Deleted: false);
        Assert.Null(tabs.Find("link:aaaa", alias));   // ohne das Verzeichnis ist der Alias unbekannt
        Assert.Equal("catalog-key", ArtifactTabMatch.Existing(tabs.Entries, "link:aaaa", alias, Catalog));
        tabs.Open(known.Key, link, known.Title, true, T0);
        // 3. Link, den das Verzeichnis nicht kennt: Schlüssel link:‹Hex›, aber derselbe normalisierte Link
        tabs.Open(ArtifactLinks.ExternalKey(link), link, null, true, T0);
        // 4. Wunsch aus dem Cockpit mit dem Schlüssel seines Trackers, ohne und mit Eintrag
        var fromCockpit = CentralArtifactTabTarget.FromRequest(new CentralArtifactRequestData("tracker-key", link, "T", T0), null);
        tabs.Open(fromCockpit.Key, fromCockpit.Url, fromCockpit.Title, true, T0);
        var fromCockpitKnown = CentralArtifactTabTarget.FromRequest(new CentralArtifactRequestData("tracker-key", link, "T", T0), known);
        tabs.Open(fromCockpitKnown.Key, fromCockpitKnown.Url, fromCockpitKnown.Title, true, T0);

        var only = Assert.Single(tabs.View.Tabs);
        Assert.Equal("catalog-key", only.Key);
        Assert.Equal("catalog-key", tabs.Front);
    }

    // Verzeichnis mit einem Artefakt: Schlüssel „catalog-key“, Link abc123x, Alias alias99x (Schlüssel und Links lösen auf).
    private static string? Catalog(string x) =>
        x is "catalog-key" or "old-key" or "alias99x" or "https://claude.ai/artifact/abc123x" or "https://claude.ai/artifact/alias99x"
            ? "catalog-key" : null;

    private static IReadOnlyList<ArtifactTabEntry> One(string key, string url) => [new ArtifactTabEntry(key, url, null)];

    [Fact]
    public void Abgleich_echter_Alias_anderer_Link_gleicher_Verzeichnisschluessel_trifft()
    {
        var entries = One("link:1111", Url("alias99x"));   // geöffnet, bevor das Verzeichnis ihn kannte
        Assert.Equal("link:1111", ArtifactTabMatch.Existing(entries, "catalog-key", Url("abc123x"), Catalog));
    }

    [Fact]
    public void Abgleich_zusammengelegter_Schluessel_trifft()
    {
        var entries = One("old-key", Url("zzz0001"));   // K_alt im Reiter, im Verzeichnis jetzt K_neu = catalog-key
        Assert.Equal("old-key", ArtifactTabMatch.Existing(entries, "catalog-key", Url("abc123x"), Catalog));
    }

    [Fact]
    public void Abgleich_verschiedene_Artefakte_treffen_nicht()
    {
        var entries = One("other", Url("other01"));
        Assert.Null(ArtifactTabMatch.Existing(entries, "catalog-key", Url("abc123x"), Catalog));
    }

    [Fact]
    public void Abgleich_ohne_Verzeichnis_wie_Find()
    {
        var tabs = new ArtifactTabs();
        tabs.Open("k1", Url("aaa1111"), null, true, T0);
        Assert.Equal("k1", ArtifactTabMatch.Existing(tabs.Entries, "k1", Url("bbb2222"), _ => null));
        Assert.Equal("k1", ArtifactTabMatch.Existing(tabs.Entries, "k2", Url("aaa1111"), _ => null));
        Assert.Null(ArtifactTabMatch.Existing(tabs.Entries, "k2", Url("bbb2222"), _ => null));
    }
}
