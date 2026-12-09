// ArtifactTabsTests.cs – Tests für ArtifactTabs (Reiter-Modell der Anzeige claude.ai in der Zentrale)
// Zweck: Reihenfolge, vorderer Reiter, Zustände, Hinweis, Frist.
// Stand: 2026-11-25
using ClaudeCockpit.Core.Artifacts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class ArtifactTabsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private static string Url(string id) => "https://claude.ai/artifact/" + id;

    private static ArtifactTabState Tab(ArtifactTabs t, string key) => t.View.Tabs.Single(x => x.Key == key);

    private static ArtifactTabs Three()
    {
        var t = new ArtifactTabs();
        t.Restore([new("a", Url("aaaaaa1"), "A"), new("b", Url("bbbbbb2"), "B"), new("c", Url("cccccc3"), "C")], "b");
        return t;
    }

    [Fact]
    public void Open_neuer_Reiter_kommt_rechts_und_wird_vorn_und_laedt()
    {
        var t = new ArtifactTabs();
        Assert.Equal("a", t.Open("a", Url("aaaaaa1"), "A", true, T0));
        Assert.Equal("b", t.Open("b", Url("bbbbbb2"), "B", true, T0));
        Assert.Equal(["a", "b"], t.View.Tabs.Select(x => x.Key));
        Assert.Equal("b", t.Front);
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "b").Phase);
    }

    [Fact]
    public void Open_vorhandener_Schluessel_waehlt_ihn_ohne_neuen_Reiter()
    {
        var t = Three();
        Assert.Equal("a", t.Open("a", Url("aaaaaa1"), "A", true, T0));
        Assert.Equal(3, t.View.Tabs.Count);
        Assert.Equal("a", t.Front);
    }

    [Fact]
    public void Open_mehr_als_fuenf_Reiter_ohne_Sperre()
    {
        var t = new ArtifactTabs();
        for (var i = 0; i < 8; i++) Assert.Equal("k" + i, t.Open("k" + i, Url("id" + i + "xxxx"), null, true, T0));
        Assert.Equal(8, t.View.Tabs.Count);
    }

    [Fact]
    public void Find_trifft_auch_ueber_den_Link()
    {
        var t = Three();
        Assert.Equal("a", t.Find("a", "x"));
        Assert.Equal("c", t.Find("zzz", Url("cccccc3")));
        Assert.Null(t.Find("zzz", Url("nope")));
        Assert.Equal("c", t.Open("link:neu", Url("cccccc3"), "C", true, T0));
        Assert.Equal(3, t.View.Tabs.Count);
        Assert.Equal("c", t.Front);
    }

    [Fact]
    public void Open_ohne_Datenordner_zeigt_Hinweis_einmal_je_Lauf()
    {
        var t = new ArtifactTabs();
        Assert.Null(t.Open("a", Url("aaaaaa1"), "A", false, T0));
        Assert.Equal(ArtifactTabPhase.Consent, Tab(t, "a").Phase);
        Assert.Equal("a", t.Consent());
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "a").Phase);
        Assert.Equal("b", t.Open("b", Url("bbbbbb2"), "B", false, T0));
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "b").Phase);
        Assert.Null(t.Consent());
    }

    [Fact]
    public void Hinweis_der_nicht_mehr_vorn_ist_faellt_auf_NotLoaded()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("aaaaaa1"), "A", false, T0);
        Assert.Equal(ArtifactTabPhase.Consent, Tab(t, "a").Phase);
        t.Open("b", Url("bbbbbb2"), "B", false, T0);
        Assert.Equal(ArtifactTabPhase.NotLoaded, Tab(t, "a").Phase);
        Assert.Equal(ArtifactTabPhase.Consent, Tab(t, "b").Phase);
    }

    [Fact]
    public void Restore_laedt_nichts_und_alle_sind_NotLoaded()
    {
        var t = Three();
        Assert.All(t.View.Tabs, x => Assert.Equal(ArtifactTabPhase.NotLoaded, x.Phase));
        Assert.Equal("b", t.Front);
        t.Restore([new("a", Url("aaaaaa1"), null), new("a", Url("other"), null)], "unbekannt");
        Assert.Single(t.Entries);
        Assert.Equal(Url("aaaaaa1"), t.UrlOf("a"));
        Assert.Equal("a", t.Front);
        t.Restore([], null);
        Assert.Null(t.Front);
    }

    [Fact]
    public void Select_NotLoaded_laedt()
    {
        var t = Three();
        Assert.Equal("c", t.Select("c", true, T0));
        Assert.Equal("c", t.Front);
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "c").Phase);
        Assert.Null(t.Select("c", true, T0));
        t.Loaded("c");
        Assert.Equal(ArtifactTabPhase.Shown, Tab(t, "c").Phase);
        Assert.Null(t.Select("c", true, T0));
    }

    [Fact]
    public void Select_Failed_laedt_nicht()
    {
        var t = Three();
        t.Select("c", true, T0);
        t.Failed("c", ArtifactViewReasons.LoadFailed);
        t.Select("a", true, T0);
        t.Loaded("a");
        Assert.Null(t.Select("c", true, T0));
        Assert.Equal(ArtifactTabPhase.Failed, Tab(t, "c").Phase);
        Assert.Equal(ArtifactViewReasons.LoadFailed, Tab(t, "c").Reason);
        Assert.Equal("c", t.Load("c", true));
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "c").Phase);
    }

    [Fact]
    public void Close_vorn_waehlt_rechten_Nachbarn_sonst_linken()
    {
        var t = Three();
        Assert.True(t.Close("b"));
        Assert.Equal("c", t.Front);
        Assert.True(t.Close("c"));
        Assert.Equal("a", t.Front);
    }

    [Fact]
    public void Close_vorn_laedt_den_Nachfolger_nicht()
    {
        var t = Three();
        t.Close("b");
        Assert.Equal(ArtifactTabPhase.NotLoaded, Tab(t, "c").Phase);
        Assert.False(t.Close("b"));
    }

    [Fact]
    public void Close_nicht_vorn_laesst_den_vorderen()
    {
        var t = Three();
        Assert.True(t.Close("a"));
        Assert.Equal("b", t.Front);
    }

    [Fact]
    public void Close_letzter_Reiter_Front_null()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("aaaaaa1"), "A", true, T0);
        Assert.True(t.Close("a"));
        Assert.Null(t.Front);
        Assert.Empty(t.View.Tabs);
    }

    [Fact]
    public void CloseOthers_laesst_nur_den_einen()
    {
        var t = Three();
        var closed = t.CloseOthers("c");
        Assert.Equal(["a", "b"], closed.OrderBy(x => x));
        Assert.Equal(["c"], t.View.Tabs.Select(x => x.Key));
        Assert.Equal("c", t.Front);
        Assert.Empty(t.CloseOthers("zzz"));
        Assert.Single(t.View.Tabs);
    }

    [Fact]
    public void Spaetes_Loaded_eines_geschlossenen_Reiters_aendert_nichts()
    {
        var t = Three();
        t.Select("c", true, T0);
        t.Close("c");
        t.Loaded("c");
        t.Failed("c", ArtifactViewReasons.Crashed);
        t.Blocked("c", ArtifactViewReasons.Folder);
        Assert.Equal(["a", "b"], t.View.Tabs.Select(x => x.Key));
        Assert.All(t.View.Tabs, x => Assert.Equal(ArtifactTabPhase.NotLoaded, x.Phase));
    }

    [Fact]
    public void DueForUnload_nur_verdeckte_geladene_ab_Frist()
    {
        var t = Three();
        t.Select("a", true, T0);
        t.Loaded("a");
        t.Select("c", true, T0.AddMinutes(1)); // a verdeckt seit +1 min
        t.Loaded("c");
        var after = TimeSpan.FromMinutes(10);
        Assert.Empty(t.DueForUnload(T0.AddMinutes(10), after));
        Assert.Equal(["a"], t.DueForUnload(T0.AddMinutes(11), after));
        t.Unload("a");
        Assert.Equal(ArtifactTabPhase.NotLoaded, Tab(t, "a").Phase);
        Assert.Equal(3, t.View.Tabs.Count);
        Assert.Empty(t.DueForUnload(T0.AddHours(5), after));
    }

    [Fact]
    public void DueForUnload_vorn_nie()
    {
        var t = Three();
        t.Select("a", true, T0);
        t.Loaded("a");
        Assert.Empty(t.DueForUnload(T0.AddDays(2), TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void DueForUnload_Frist_null_nie()
    {
        var t = Three();
        t.Select("a", true, T0);
        t.Loaded("a");
        t.Select("b", true, T0);
        Assert.Empty(t.DueForUnload(T0.AddDays(2), TimeSpan.Zero));
    }

    [Fact]
    public void Frist_beginnt_wenn_Reiter_nicht_mehr_vorn_ist()
    {
        var t = Three();
        t.Select("a", true, T0);
        t.Loaded("a");
        Assert.Empty(t.DueForUnload(T0.AddHours(1), TimeSpan.FromMinutes(5))); // vorn: läuft nicht
        t.Select("b", true, T0.AddHours(1));
        Assert.Empty(t.DueForUnload(T0.AddHours(1).AddMinutes(4), TimeSpan.FromMinutes(5)));
        Assert.Equal(["a"], t.DueForUnload(T0.AddHours(1).AddMinutes(5), TimeSpan.FromMinutes(5)));
    }

    [Fact]
    public void SignedOut_leert_alles_und_Hinweis_gilt_wieder()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("aaaaaa1"), "A", false, T0);
        t.Consent();
        t.SignedOut();
        Assert.Empty(t.View.Tabs);
        Assert.Null(t.Front);
        Assert.Null(t.Open("a", Url("aaaaaa1"), "A", true, T0));
        Assert.Equal(ArtifactTabPhase.Consent, Tab(t, "a").Phase);
        Assert.Equal("a", t.Consent());
    }

    [Fact]
    public void ReleaseAll_alle_NotLoaded_Reiter_bleiben()
    {
        var t = Three();
        t.Select("c", true, T0);
        t.Loaded("c");
        t.ReleaseAll();
        Assert.Equal(["a", "b", "c"], t.View.Tabs.Select(x => x.Key));
        Assert.Equal("c", t.Front);
        Assert.All(t.View.Tabs, x => Assert.Equal(ArtifactTabPhase.NotLoaded, x.Phase));
    }

    [Fact]
    public void Titel_ohne_Eintrag_ist_Artefakt_und_ShortId()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("abcdefghij"), null, true, T0);
        t.Open("b", Url("xy"), "  ", true, T0);
        Assert.Equal("Artefakt efghij", Tab(t, "a").Title);
        Assert.Equal("Artefakt xy", Tab(t, "b").Title);
        Assert.Null(t.Entries[0].Title);
    }

    [Fact]
    public void SetTitle_ersetzt_den_Ersatztitel()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("abcdefghij"), null, true, T0);
        t.SetTitle("a", "Mein Titel");
        Assert.Equal("Mein Titel", Tab(t, "a").Title);
        Assert.Equal("Mein Titel", t.Entries[0].Title);
        t.SetTitle("a", "");
        Assert.Equal("Artefakt efghij", Tab(t, "a").Title);
    }

    [Fact]
    public void Failed_aus_Shown_nur_bei_Absturz_und_Blocked_nur_beim_Laden()
    {
        var t = new ArtifactTabs();
        t.Open("a", Url("aaaaaa1"), "A", true, T0);
        t.Loaded("a");
        t.Failed("a", ArtifactViewReasons.LoadFailed);
        Assert.Equal(ArtifactTabPhase.Shown, Tab(t, "a").Phase);
        t.Blocked("a", ArtifactViewReasons.Folder);
        Assert.Equal(ArtifactTabPhase.Shown, Tab(t, "a").Phase);
        t.Failed("a", ArtifactViewReasons.Crashed);
        Assert.Equal(ArtifactTabPhase.Failed, Tab(t, "a").Phase);
        Assert.Equal("a", t.Load("a", true));
        t.Blocked("a", ArtifactViewReasons.Folder);
        Assert.Equal(ArtifactTabPhase.Blocked, Tab(t, "a").Phase);
        Assert.Equal(ArtifactViewReasons.Folder, Tab(t, "a").Reason);
    }

    [Fact]
    public void DueForUnload_verdeckter_Reiter_im_Laden_wird_entladen()
    {
        var t = Three();
        t.Select("a", true, T0);                     // a lädt noch (Loading), nie Loaded
        t.Select("c", true, T0.AddMinutes(1));       // a verdeckt seit +1 min
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "a").Phase);
        Assert.Equal(["a"], t.DueForUnload(T0.AddMinutes(11), TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void Load_auf_einem_verdeckten_Reiter_beginnt_die_Frist_nicht_neu_und_laedt()
    {
        var t = Three();
        t.Select("a", true, T0);
        t.Failed("a", ArtifactViewReasons.LoadFailed);
        t.Select("c", true, T0.AddMinutes(1));       // a verdeckt seit +1 min, Fehler
        Assert.Equal("a", t.Load("a", true));        // „Neu laden“ auf dem verdeckten Reiter: lädt wieder
        Assert.Equal(ArtifactTabPhase.Loading, Tab(t, "a").Phase);
        Assert.Equal("c", t.Front);                  // er wird dadurch nicht vorn
        Assert.Equal(["a"], t.DueForUnload(T0.AddMinutes(11), TimeSpan.FromMinutes(10)));   // die Frist läuft seit dem Verdecken
    }

    [Fact]
    public void DueForUnload_verdeckter_Fehler_ausser_nach_Absturz()
    {
        var t = Three();
        t.Select("a", true, T0);
        t.Failed("a", ArtifactViewReasons.LoadFailed);   // das Steuerelement bleibt (OnTabFailed gibt es nur beim Absturz frei)
        t.Select("b", true, T0);
        t.Loaded("b");
        t.Select("c", true, T0);
        t.Loaded("c");
        t.Failed("c", ArtifactViewReasons.Crashed);      // Steuerelement schon frei
        t.Select("a", true, T0.AddMinutes(1));
        Assert.Equal(["b"], t.DueForUnload(T0.AddMinutes(11), TimeSpan.FromMinutes(10)));
        t.Select("b", true, T0.AddMinutes(2));           // a wieder verdeckt (Fehler), seit +2 min
        Assert.Equal(["a"], t.DueForUnload(T0.AddMinutes(13), TimeSpan.FromMinutes(10)));
        t.Unload("a");
        Assert.Equal(ArtifactTabPhase.NotLoaded, Tab(t, "a").Phase);
        Assert.Null(Tab(t, "a").Reason);
    }}
