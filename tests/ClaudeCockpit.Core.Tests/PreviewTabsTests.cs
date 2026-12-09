// PreviewTabsTests.cs – Tabelle der offenen Vorschau-Reiter des Hosts (PreviewTabs): Generation je Eintrag, höchstens
//                       zwölf Einträge, Bildbudget je Reiter und Dokumentstand
// Stand: 2026-11-08
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class PreviewTabsTests
{
    private const long MiB = 1024 * 1024;

    private sealed record Item(string Tab, long Generation);

    private readonly PreviewTabs<Item> _tabs = new();

    private PreviewTabOpened<Item> Open(string tab) => _tabs.Open(tab, generation => new Item(tab, generation));

    [Fact]
    public void Grenzen_wie_im_Plan()
    {
        Assert.Equal(12, PreviewTabs.MaxTabs);
        Assert.Equal(20 * MiB, PreviewTabs.ImageBudgetBytes);
    }

    [Fact]
    public void Open_vergibt_steigende_Generationen_und_ersetzt_den_Eintrag_des_Reiters()
    {
        var a = Open("t1");
        var b = Open("t2");
        Assert.Equal((1L, 2L), (a.Generation, b.Generation));
        Assert.Equal(new Item("t1", 1), a.Entry);
        Assert.Null(a.Replaced);
        Assert.Null(a.Evicted);
        Assert.Null(a.EvictedTab);

        var again = Open("t1");   // anderer Pfad im selben Reiter
        Assert.Equal(3, again.Generation);
        Assert.Same(a.Entry, again.Replaced);
        Assert.Null(again.Evicted);
        Assert.Equal(2, _tabs.Count);
        Assert.False(_tabs.IsCurrent("t1", 1));   // die Antwort des alten Lesens geht nicht mehr hinaus
        Assert.True(_tabs.IsCurrent("t1", 3));
        Assert.True(_tabs.IsCurrent("t2", 2));
        Assert.False(_tabs.IsCurrent("t2", 3));   // Generation eines anderen Reiters
        Assert.False(_tabs.IsCurrent("t3", 2));
    }

    [Fact]
    public void Close_und_CloseAll_machen_jede_Generation_ungültig()
    {
        var a = Open("t1");
        var b = Open("t2");
        Assert.Same(a.Entry, _tabs.Close("t1"));
        Assert.Null(_tabs.Close("t1"));            // zweimal schließen: nichts
        Assert.Null(_tabs.Close("unbekannt"));
        Assert.False(_tabs.IsCurrent("t1", a.Generation));
        Assert.True(_tabs.IsCurrent("t2", b.Generation));

        Open("t3");
        var closed = _tabs.CloseAll();             // Neuladen der Seite, Schließen des Fensters
        Assert.Equal(["t2", "t3"], closed.Select(i => i.Tab));
        Assert.Equal(0, _tabs.Count);
        Assert.False(_tabs.IsCurrent("t2", b.Generation));
        Assert.Empty(_tabs.CloseAll());

        var reopened = Open("t2");                 // dieselbe Kennung auf der neuen Seite: neue Generation
        Assert.True(reopened.Generation > b.Generation);
        Assert.False(_tabs.IsCurrent("t2", b.Generation));
    }

    [Fact]
    public void CloseAll_behaelt_ausgenommene_Reiter()   // Neuladen schließt nur angedockte Reiter
    {
        Open("p1");
        var p2 = Open("p2");
        Open("p3");
        Assert.Equal(ImageCharge.Ok, _tabs.ChargeImage("p2", p2.Generation, 5 * MiB));

        var closed = _tabs.CloseAll(tab => tab == "p2");
        Assert.Equal(["p1", "p3"], closed.Select(i => i.Tab));
        Assert.True(_tabs.IsCurrent("p2", p2.Generation));
        Assert.Equal(1, _tabs.Count);
        Assert.Equal(ImageCharge.OverBudget, _tabs.CheckImage("p2", p2.Generation, 16 * MiB));   // Budget unverändert (5 MiB belegt)
        Assert.Equal(ImageCharge.Ok, _tabs.CheckImage("p2", p2.Generation, 15 * MiB));
        Assert.Equal(["p2"], _tabs.Entries().Select(i => i.Tab));
    }

    [Fact]
    public void CloseAll_ohne_Ausnahme_wie_bisher()
    {
        Open("p1");
        Open("p2");
        Assert.Equal(["p1", "p2"], _tabs.CloseAll(null).Select(i => i.Tab));
        Assert.Equal(0, _tabs.Count);
        Open("p1");
        Assert.Equal(["p1"], _tabs.CloseAll(_ => false).Select(i => i.Tab));
        Assert.Equal(0, _tabs.Count);
    }

    [Fact]
    public void Beim_dreizehnten_Reiter_fällt_der_älteste_weg()   // höchstens 12 Einträge, Protokoll in der App
    {
        for (var i = 1; i <= 12; i++)
            Assert.Null(Open($"t{i}").Evicted);
        Open("t1");                                // t1 neu geöffnet: jetzt der jüngste
        Assert.Equal(12, _tabs.Count);

        var thirteenth = Open("t13");
        Assert.Equal("t2", thirteenth.EvictedTab);
        Assert.Equal(new Item("t2", 2), thirteenth.Evicted);
        Assert.Null(thirteenth.Replaced);
        Assert.Equal(12, _tabs.Count);
        Assert.False(_tabs.IsCurrent("t2", 2));
        Assert.Equal(["t3", "t4", "t5", "t6", "t7", "t8", "t9", "t10", "t11", "t12", "t1", "t13"], _tabs.Entries().Select(e => e.Tab));
    }

    [Fact]
    public void TryFind_liefert_Eintrag_und_Generation_nur_für_offene_Reiter()
    {
        Open("t1");
        var b = Open("t1");
        Assert.True(_tabs.TryFind("t1", out var generation, out var entry));
        Assert.Equal((b.Generation, b.Entry), (generation, entry));
        Assert.False(_tabs.TryFind("t2", out _, out var none));
        Assert.Null(none);
    }

    [Fact]
    public void Bildbudget_je_Reiter_und_Dokumentstand()   // 20 MiB je Reiter, darüber too-large
    {
        var t1 = Open("t1").Generation;
        var t2 = Open("t2").Generation;
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(ImageCharge.Ok, _tabs.CheckImage("t1", t1, 5 * MiB));
            Assert.Equal(ImageCharge.Ok, _tabs.ChargeImage("t1", t1, 5 * MiB));
        }
        Assert.Equal(ImageCharge.OverBudget, _tabs.CheckImage("t1", t1, 1));
        Assert.Equal(ImageCharge.OverBudget, _tabs.ChargeImage("t1", t1, 1));   // nicht angerechnet
        Assert.Equal(ImageCharge.Ok, _tabs.ChargeImage("t1", t1, 0));
        Assert.Equal(ImageCharge.Ok, _tabs.ChargeImage("t2", t2, 20 * MiB));    // jeder Reiter für sich
        Assert.Equal(ImageCharge.OverBudget, _tabs.ChargeImage("t2", t2, 1));

        Assert.True(_tabs.ResetImages("t1", t1));   // neuer Stand des Dokuments gesendet: die Seite rendert neu
        Assert.Equal(ImageCharge.Ok, _tabs.ChargeImage("t1", t1, 20 * MiB));
        Assert.Equal(ImageCharge.OverBudget, _tabs.ChargeImage("t2", t2, 1));    // t2 unberührt

        var t1New = Open("t1").Generation;          // neuer Eintrag im Reiter: neues Budget
        Assert.Equal(ImageCharge.Ok, _tabs.ChargeImage("t1", t1New, 20 * MiB));
    }

    [Fact]
    public void Bilder_für_geschlossene_oder_ersetzte_Reiter_gelten_nicht()
    {
        var old = Open("t1").Generation;
        var current = Open("t1").Generation;
        Assert.Equal(ImageCharge.Closed, _tabs.CheckImage("t1", old, 1));
        Assert.Equal(ImageCharge.Closed, _tabs.ChargeImage("t1", old, 1));
        Assert.False(_tabs.ResetImages("t1", old));
        Assert.Equal(ImageCharge.Closed, _tabs.ChargeImage("t9", current, 1));
        _tabs.Close("t1");
        Assert.Equal(ImageCharge.Closed, _tabs.ChargeImage("t1", current, 1));
    }

    [Fact]
    public void Ungültige_Argumente()
    {
        Assert.Throws<ArgumentNullException>(() => _tabs.Open(null!, g => new Item("x", g)));
        Assert.Throws<ArgumentNullException>(() => _tabs.Open("t1", null!));
        Assert.Throws<ArgumentNullException>(() => _tabs.Open("t1", _ => null!));
        Assert.Throws<ArgumentNullException>(() => _tabs.Close(null!));
        Assert.Throws<ArgumentNullException>(() => _tabs.IsCurrent(null!, 1));
        var g1 = Open("t1").Generation;
        Assert.Throws<ArgumentOutOfRangeException>(() => _tabs.ChargeImage("t1", g1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _tabs.CheckImage("t1", g1, -1));
        Assert.Equal(1, _tabs.Count);   // das misslungene Open mit null-Eintrag hat nichts hinterlassen
    }
}
