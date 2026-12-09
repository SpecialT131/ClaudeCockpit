// StatsHintDirtyTests.cs – Merker „Fakten neu lesen“ der Hinweise
// Zweck: gesetzt beim Eintritt, nach einem Tageswechsel, nach jedem Durchgang mit gelesenen Bytes (auch abgebrochen) und nach jedem
//        ohne Ergebnis (Fehler); gelöscht nur von Hand (nach gelungenem Lesen und gebautem Bericht).
// Stand: 2026-12-01
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintDirtyTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);

    /// <summary>Merker nach dem ersten gelungenen Lesen am Tag <see cref="Today"/>.</summary>
    private static StatsHintDirty Clean()
    {
        var dirty = new StatsHintDirty();
        dirty.Day(Today);
        dirty.Clear();
        Assert.False(dirty.IsSet);
        return dirty;
    }

    [Fact]
    public void Neu_steht_er_denn_gelesen_ist_noch_nichts() => Assert.True(new StatsHintDirty().IsSet);

    [Fact]
    public void Der_Eintritt_setzt_ihn()
    {
        var dirty = Clean();
        dirty.Entered();
        Assert.True(dirty.IsSet);
    }

    [Fact]
    public void Ein_anderer_Tag_setzt_ihn_derselbe_nicht()
    {
        var dirty = Clean();
        dirty.Day(Today);
        Assert.False(dirty.IsSet);
        dirty.Day(Today.AddDays(1));
        Assert.True(dirty.IsSet);
        dirty.Clear();
        dirty.Day(Today.AddDays(1));
        Assert.False(dirty.IsSet);
        dirty.Day(Today);   // Uhr zurückgestellt: auch das ist ein anderer Tag
        Assert.True(dirty.IsSet);
    }

    [Fact]
    public void Ein_Durchgang_ohne_Bytes_setzt_ihn_nicht()
    {
        var dirty = Clean();
        dirty.Ran(0);
        Assert.False(dirty.IsSet);
    }

    [Fact]
    public void Abgebrochen_mit_Bytes_dann_fertig_ohne_Bytes_liest_neu()
    {
        var dirty = Clean();
        dirty.Ran(17);   // abgebrochen: er hat Stücke committet
        dirty.Ran(0);    // der nächste fand nichts Neues mehr
        Assert.True(dirty.IsSet);
    }

    [Fact]
    public void Fehler_ohne_Ergebnis_liest_neu()
    {
        var dirty = Clean();
        dirty.Ran(null);
        dirty.Ran(0);
        Assert.True(dirty.IsSet);
    }

    [Fact]
    public void Abbruch_der_Gegenprobe_laesst_ihn_stehen()
    {
        var dirty = Clean();
        dirty.Ran(5);
        // die Gegenprobe bricht ab: kein Clear; der nächste Durchgang ohne Bytes und derselbe Tag ändern daran nichts
        dirty.Ran(0);
        dirty.Day(Today);
        Assert.True(dirty.IsSet);
        dirty.Clear();   // erst die gelungene
        Assert.False(dirty.IsSet);
    }
}
