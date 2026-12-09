// CentralRegistryStateTests.cs – wann die Zentrale ihren Eintrag in agent-windows.json schreibt (CentralRegistryState)
// Zweck: Der Eintrag geht nach jedem Wechsel des Bildschirms hinaus;
//        scheitert das Schreiben (Mutex 2 s belegt), versucht es das nächste Folgen wieder, statt bis zum nächsten
//        Bildschirmwechsel zu warten. Schreiben in Reihenfolge; beim Schließen entfernt, danach keiner mehr.
// Stand: 2026-11-21
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralRegistryStateTests
{
    private static readonly PixelRect Left = new(0, 0, 2560, 1440);
    private static readonly PixelRect Right = new(2560, 0, 4480, 1080);

    [Fact]
    public void Gescheitertes_Schreiben_versucht_das_naechste_Folgen_wieder_K9()
    {
        var state = new CentralRegistryState();

        Assert.True(state.Begin(Left));
        Assert.False(state.Begin(Left));      // läuft schon
        state.Done(Left, ok: false);          // Mutex belegt
        Assert.True(state.Begin(Left));       // das nächste Folgen versucht es wieder
        state.Done(Left, ok: true);
        Assert.False(state.Begin(Left));      // eingetragen: nichts zu tun
        Assert.True(state.Begin(Right));      // Bildschirmwechsel
        state.Done(Right, ok: true);
        Assert.False(state.Begin(Right));
    }

    [Fact]
    public void Schreiben_in_Reihenfolge_ein_spaeteres_Ergebnis_gilt()
    {
        var state = new CentralRegistryState();
        Assert.True(state.Begin(Left));
        Assert.True(state.Begin(Right));      // die Zentrale wechselt den Bildschirm, bevor das erste fertig ist
        state.Done(Left, ok: false);          // das erste scheitert danach: das zweite läuft noch
        Assert.False(state.Begin(Right));
        state.Done(Right, ok: true);
        Assert.False(state.Begin(Right));
        Assert.True(state.Begin(Left));       // zurück: wieder schreiben
    }

    [Fact]
    public void Schliessen_entfernt_nur_nach_einem_Versuch_und_danach_keiner_mehr()
    {
        Assert.False(new CentralRegistryState().Stop());   // nie eingetragen: nichts zu entfernen

        var state = new CentralRegistryState();
        Assert.True(state.Begin(Left));
        state.Done(Left, ok: false);
        Assert.True(state.Stop());            // ein Versuch lief: entfernen (schadet nicht, wenn nichts dasteht)
        Assert.False(state.Begin(Right));
        Assert.False(state.Stop());           // nur einmal
    }
}
