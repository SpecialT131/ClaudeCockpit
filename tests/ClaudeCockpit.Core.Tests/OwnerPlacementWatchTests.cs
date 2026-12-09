// OwnerPlacementWatchTests.cs
// Zweck: Agenten-, Archiv- und Vorschaufenster hatten dieselben Merker
//        (_placing, _ownPlacement, _sizeMove, _lastSetRect, _lastSetMaximized, _userMovedOrResized) dreimal. Seitdem
//        stehen sie einmal in Core; die Regel selbst bleibt OwnerPlacement.Detect (OwnerPlacementTests). Geprüft wird
//        der Ablauf: eigene Platzierung und Own zählen nicht, die modale Schleife entscheidet an ihrem Ende, eine Änderung
//        wird genau einmal gemeldet, „selbst maximiert“ nur mit maximizeRequested, ohne Fenster oder minimiert nichts.
//        Das Fenster ist ein Schein (FakeProbe); Pixel wie GetWindowRect.
// Stand: 2026-11-08
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class OwnerPlacementWatchTests
{
    private static readonly PixelRect A = new(100, 100, 1100, 900);
    private static readonly PixelRect B = new(400, 200, 1400, 1000);
    private static readonly PixelRect C = new(-8, -8, 1928, 1040);

    private sealed class FakeProbe : IWindowPlacementProbe
    {
        public bool Available { get; set; } = true;
        public PixelRect? WindowRect { get; set; } = A;
        public bool IsMaximized { get; set; }
        public bool IsMinimized { get; set; }
        public bool IsArranged { get; set; }
    }

    private static (OwnerPlacementWatch Watch, FakeProbe Probe) Placed(bool maximizeRequested = false)
    {
        var probe = new FakeProbe();
        var watch = new OwnerPlacementWatch(probe, maximizeRequested);
        watch.BeginPlacing();
        watch.EndPlacing();   // merkt A
        return (watch, probe);
    }

    [Fact]
    public void Eigene_Platzierung_zaehlt_nicht_danach_genau_einmal_verschoben()
    {
        var probe = new FakeProbe();
        var watch = new OwnerPlacementWatch(probe, maximizeRequested: false);
        watch.BeginPlacing();
        Assert.True(watch.Placing);
        probe.WindowRect = B;                                        // Setzen und Zeigen beim Öffnen
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        watch.EndPlacing();                                          // merkt B
        Assert.False(watch.Placing);
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        Assert.False(watch.Changed);

        probe.WindowRect = A;                                        // Win+Umschalt+Pfeil o. ä.
        Assert.Equal(OwnerPlacementChange.Moved, watch.Check());
        Assert.True(watch.Changed);
        probe.WindowRect = C;
        probe.IsMaximized = true;
        Assert.Equal(OwnerPlacementChange.None, watch.Check());      // nur einmal je Fenster
        Assert.True(watch.Changed);
    }

    [Fact]
    public void Own_haelt_die_Erkennung_an_und_gibt_das_Ergebnis_zurueck()
    {
        var (watch, probe) = Placed();
        var seen = OwnerPlacementChange.Moved;
        var result = watch.Own(() =>
        {
            probe.WindowRect = B;                                    // SetWindowPos löst WM_WINDOWPOSCHANGED synchron aus
            seen = watch.Check();
            return true;
        });
        Assert.True(result);
        Assert.Equal(OwnerPlacementChange.None, seen);
        Assert.False(watch.Own(() => false));
        watch.RememberSetRect();                                     // danach merkt das Fenster sein Rechteck
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        Assert.False(watch.Changed);
    }

    [Fact]
    public void Own_ist_verschachtelbar_und_endet_auch_nach_einem_Wurf()
    {
        var (watch, probe) = Placed();
        Assert.Throws<InvalidOperationException>(() => watch.Own(() => watch.Own(() => throw new InvalidOperationException())));
        probe.WindowRect = B;
        Assert.Equal(OwnerPlacementChange.Moved, watch.Check());     // Own ist zu Ende
    }

    [Fact]
    public void Modale_Schleife_entscheidet_an_ihrem_Ende()
    {
        var (watch, probe) = Placed();
        watch.EnterSizeMove();
        Assert.True(watch.SizeMove);
        probe.WindowRect = B;
        Assert.Equal(OwnerPlacementChange.None, watch.Check());      // während der Schleife nie
        Assert.Equal(OwnerPlacementChange.Moved, watch.ExitSizeMove());
        Assert.False(watch.SizeMove);
        Assert.True(watch.Changed);
    }

    [Fact]
    public void Ohne_gemerktes_Rechteck_vergleicht_das_Ende_der_Schleife_mit_ihrem_Anfang()
    {
        var probe = new FakeProbe();
        var watch = new OwnerPlacementWatch(probe, maximizeRequested: false);   // nie RememberSetRect
        watch.EnterSizeMove();                                       // Anfang A
        Assert.Equal(OwnerPlacementChange.None, watch.ExitSizeMove());           // Klick auf den Titel ohne Bewegung
        watch.EnterSizeMove();
        probe.WindowRect = B;
        Assert.Equal(OwnerPlacementChange.Moved, watch.ExitSizeMove());
    }

    [Fact]
    public void Selbst_maximiert_zaehlt_maximiert_allein_nur_mit_maximizeRequested_nicht()
    {
        var requested = new FakeProbe { WindowRect = C, IsMaximized = true };
        var watch = new OwnerPlacementWatch(requested, maximizeRequested: true);
        watch.BeginPlacing();
        watch.EndPlacing();                                          // gemerkt: C, selbst maximiert
        Assert.Equal(OwnerPlacementChange.None, watch.Check());      // nur aktiviert
        requested.WindowRect = new PixelRect(1912, -8, 4488, 1400);  // auf einem anderen Bildschirm maximiert
        Assert.Equal(OwnerPlacementChange.Moved, watch.Check());

        var other = new FakeProbe { WindowRect = C, IsMaximized = true };
        var notRequested = new OwnerPlacementWatch(other, maximizeRequested: false);
        notRequested.BeginPlacing();
        notRequested.EndPlacing();                                   // maximiert, aber nicht vom Cockpit angefordert
        Assert.Equal(OwnerPlacementChange.Maximized, notRequested.Check());
    }

    [Fact]
    public void Angedockt_zaehlt()
    {
        var (watch, probe) = Placed();
        probe.IsArranged = true;
        Assert.Equal(OwnerPlacementChange.Snapped, watch.Check());
    }

    [Fact]
    public void Ohne_Fenster_oder_minimiert_nichts()
    {
        var (watch, probe) = Placed();
        probe.Available = false;                                     // zu oder noch ohne Handle
        probe.WindowRect = B;
        watch.RememberSetRect();                                     // merkt nichts
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        Assert.False(watch.Changed);

        probe.Available = true;
        probe.IsMinimized = true;
        probe.WindowRect = new PixelRect(-32000, -32000, -31840, -31972);
        watch.RememberSetRect();                                     // minimiert: merkt nichts
        Assert.Equal(OwnerPlacementChange.None, watch.Check());      // Minimieren zählt nicht
        probe.IsMinimized = false;
        probe.WindowRect = A;                                        // wiederhergestellt auf das gemerkte Rechteck
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        Assert.False(watch.Changed);
    }

    [Fact]
    public void Ohne_Probe_wirft_der_Konstruktor()
    {
        Assert.Throws<ArgumentNullException>(() => new OwnerPlacementWatch(null!, false));
        var (watch, _) = Placed();
        Assert.Throws<ArgumentNullException>(() => watch.Own(null!));
    }
}
