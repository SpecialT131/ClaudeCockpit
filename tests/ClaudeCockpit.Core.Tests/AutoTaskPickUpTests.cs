// AutoTaskPickUpTests.cs – Wie lange das Fenster „Aufgaben“ auf das Abholen einer Anfrage wartet (AutoTaskPickUp)
// Stand: 2026-12-13
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskPickUpTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Abgeholt_ist_fertig_ohne_Hinweis()
    {
        foreach (var runner in Enum.GetValues<AutoTaskRunnerState>())
        {
            Assert.Equal(PickUpStep.Done, AutoTaskPickUp.Decide(S(10), stillThere: false, runner, AutoTaskRequest.RunNow, enabledHere: true));
            Assert.Equal(PickUpStep.Done, AutoTaskPickUp.Decide(S(500), stillThere: false, runner, AutoTaskRequest.Stop, enabledHere: false));
        }
    }

    [Fact]
    public void Vor_zehn_Sekunden_wird_gewartet()
    {
        Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(9.9), stillThere: true, AutoTaskRunnerState.None, AutoTaskRequest.RunNow, enabledHere: true));
        Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(0), stillThere: true, AutoTaskRunnerState.Off, AutoTaskRequest.Stop, enabledHere: false));
        Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(-1), stillThere: true, AutoTaskRunnerState.Off, AutoTaskRequest.Stop, enabledHere: false));
    }

    [Theory]
    [InlineData(AutoTaskRunnerState.None)]
    [InlineData(AutoTaskRunnerState.Off)]
    public void Ohne_Ausfuehrer_nach_zehn_Sekunden_zurueck(AutoTaskRunnerState runner)
    {
        Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(10), stillThere: true, runner, AutoTaskRequest.RunNow, enabledHere: true));
        Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(40), stillThere: true, runner, AutoTaskRequest.Stop, enabledHere: false));
    }

    [Theory]
    [InlineData(AutoTaskRunnerState.Self)]
    [InlineData(AutoTaskRunnerState.Other)]
    public void Mit_Ausfuehrer_wird_bis_zwei_Minuten_gewartet(AutoTaskRunnerState runner)
    {
        // Ein Takt des Ausführers kann länger als 10 s dauern (Übernahme, Lesen einer großen Ausgabe): „Stoppen“ darf
        // nicht zurückgenommen werden, solange er da ist.
        foreach (var kind in new[] { AutoTaskRequest.RunNow, AutoTaskRequest.Stop, AutoTaskRequest.AllowAndRun })
        {
            Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(10), stillThere: true, runner, kind, enabledHere: true));
            Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(119.9), stillThere: true, runner, kind, enabledHere: true));
            Assert.Equal(PickUpStep.WithdrawTimeout, AutoTaskPickUp.Decide(S(120), stillThere: true, runner, kind, enabledHere: true));
            Assert.Equal(PickUpStep.WithdrawTimeout, AutoTaskPickUp.Decide(S(3600), stillThere: true, runner, kind, enabledHere: true));
        }
    }

    [Fact]
    public void Eigener_ausgeschalteter_Ausfuehrer_nimmt_nur_Stoppen()
    {
        // Ist tasks.enabled hier aus, holt der eigene Ausführer (er beendet noch einen Lauf) nur „stop“ ab; run-now
        // und allow-and-run gehen nach 10 s mit dem bisherigen Hinweis zurück.
        Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Self, AutoTaskRequest.RunNow, enabledHere: false));
        Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Self, AutoTaskRequest.AllowAndRun, enabledHere: false));
        Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Self, AutoTaskRequest.Stop, enabledHere: false));
    }

    [Fact]
    public void Erlauben_mit_Automatisch_wartet_wie_Erlauben()
    {
        // Die eigene Art allow-auto-and-run gilt beim Warten wie
        // allow-and-run – eingeschaltet holt der eigene Ausführer sie ab (warten bis 2 min), ausgeschaltet bleibt sie liegen
        // und geht nach 10 s mit dem bisherigen Hinweis zurück.
        foreach (var kind in new[] { AutoTaskRequest.AllowAndRun, AutoTaskRequest.AllowAutoAndRun })
        {
            Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Self, kind, enabledHere: true));
            Assert.Equal(PickUpStep.WithdrawTimeout, AutoTaskPickUp.Decide(S(120), stillThere: true, AutoTaskRunnerState.Self, kind, enabledHere: true));
            Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Self, kind, enabledHere: false));
            Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Other, kind, enabledHere: false));
            Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.None, kind, enabledHere: true));
            Assert.Equal(PickUpStep.Done, AutoTaskPickUp.Decide(S(10), stillThere: false, AutoTaskRunnerState.Self, kind, enabledHere: false));
        }
    }

    [Fact]
    public void Fremder_Ausfuehrer_zaehlt_unabhaengig_von_der_eigenen_Einstellung()
    {
        // Ob ein anderes Cockpit die Art nimmt, weiß dieses nicht: warten bis zur Obergrenze.
        Assert.Equal(PickUpStep.Wait, AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Other, AutoTaskRequest.RunNow, enabledHere: false));
        Assert.Equal(PickUpStep.WithdrawTimeout, AutoTaskPickUp.Decide(S(120), stillThere: true, AutoTaskRunnerState.Other, AutoTaskRequest.RunNow, enabledHere: false));
    }

    [Fact]
    public void Unbekannter_Stand_zaehlt_als_kein_Ausfuehrer_und_Argumente()
    {
        Assert.Equal(PickUpStep.WithdrawNoRunner, AutoTaskPickUp.Decide(S(10), stillThere: true, (AutoTaskRunnerState)99, AutoTaskRequest.RunNow, enabledHere: true));
        Assert.Throws<ArgumentNullException>(() => AutoTaskPickUp.Decide(S(10), stillThere: true, AutoTaskRunnerState.Self, null!, enabledHere: true));
    }

    [Fact]
    public void Zeiten_wie_beschrieben()
    {
        Assert.Equal(S(10), AutoTaskPickUp.FirstWait);
        Assert.Equal(S(2), AutoTaskPickUp.PollInterval);
        Assert.Equal(TimeSpan.FromMinutes(2), AutoTaskPickUp.MaxWait);
    }
}
