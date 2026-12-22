// AutoTaskRunnerProbeTests.cs – Wer führt die Aufgaben aus?
// Zweck: tasks-state.runner aus „dieses Cockpit ist Ausführer“, tasks.enabled und einer kurzen
//        Probe des Mutex des Ausführers (WaitOne(0) und sofort ReleaseMutex auf demselben Thread; AbandonedMutexException
//        gilt als erworben). Nie mit dem echten Mutex-Namen (Global Constraints): je Test ein eigener Name.
//        Verlassener Mutex: Windows gibt ihn erst frei, wenn der Betriebssystem-Thread ganz beendet ist; Thread.Join kehrt
//        manchmal kurz vorher zurück (gemessen 2026-12-22 unter Last: 43 von 13 173 Läufen, längstens 1,7 ms). Der Test
//        nimmt dann einen neuen Mutex, höchstens AbandonAttempts Mal (einmal rot im Gate der Ultracode-Anzeige). Je Mutex
//        fragt er die Probe nur einmal: „Verlassen“ meldet Windows nur beim ersten Erwerb, eine zweite Frage träfe einen
//        gewöhnlichen freien Mutex und bestünde auch, wenn die Probe einen verlassenen als belegt meldete.
// Stand: 2026-12-22
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRunnerProbeTests
{
    private const int AbandonAttempts = 5;

    private static string NewName() => @"Local\ClaudeCockpit.Tests.RunnerProbe." + Guid.NewGuid().ToString("N");

    [Theory]
    [InlineData(true, true, true, AutoTaskRunnerState.Self)]
    [InlineData(true, false, false, AutoTaskRunnerState.Self)]    // ausgeschaltet, Lauf läuft noch – weiter Ausführer
    [InlineData(false, true, false, AutoTaskRunnerState.Other)]
    [InlineData(false, false, false, AutoTaskRunnerState.Other)]  // hier aus, ein anderes Cockpit führt aus
    [InlineData(false, true, true, AutoTaskRunnerState.None)]
    [InlineData(false, false, true, AutoTaskRunnerState.Off)]
    public void Entscheidung_nach_P5(bool self, bool enabledHere, bool mutexFree, AutoTaskRunnerState expected) =>
        Assert.Equal(expected, AutoTaskRunnerProbe.Decide(self, enabledHere, mutexFree));

    [Fact]
    public void Freier_Mutex_wird_sofort_wieder_freigegeben()
    {
        var name = NewName();
        Assert.True(AutoTaskRunnerProbe.IsFree(name));
        // Danach kann ein anderer Thread ihn erwerben: Die Probe hat ihn auf ihrem Thread freigegeben.
        Assert.True(OnOtherThread(() =>
        {
            using var m = new Mutex(false, name);
            var got = m.WaitOne(0);
            if (got) m.ReleaseMutex();
            return got;
        }));
    }

    [Fact]
    public void Belegter_Mutex_ist_nicht_frei()
    {
        var name = NewName();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var m = new Mutex(false, name);
            m.WaitOne();
            held.Set();
            release.Wait();
            m.ReleaseMutex();
        });
        holder.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(10)));
        try
        {
            Assert.False(AutoTaskRunnerProbe.IsFree(name));
        }
        finally
        {
            release.Set();
            holder.Join();
        }
        Assert.True(AutoTaskRunnerProbe.IsFree(name));
    }

    [Fact]
    public void Verlassener_Mutex_gilt_als_frei_und_bleibt_frei()
    {
        for (var attempt = 1; attempt <= AbandonAttempts; attempt++)
        {
            var name = NewName();
            using var keep = new Mutex(false, name);   // hält das Objekt am Leben, besitzt ihn nicht
            var abandoner = new Thread(() =>
            {
                var m = new Mutex(false, name);
                m.WaitOne();   // endet, ohne freizugeben: verlassen
            });
            abandoner.Start();
            abandoner.Join();

            if (!AutoTaskRunnerProbe.IsFree(name)) continue;   // Thread noch nicht ganz beendet (Kopf): neuer Mutex
            Assert.True(OnOtherThread(() =>
            {
                using var m = new Mutex(false, name);
                var got = m.WaitOne(0);
                if (got) m.ReleaseMutex();
                return got;
            }));
            return;
        }
        Assert.Fail($"verlassener Mutex galt in {AbandonAttempts} Durchgängen als belegt");
    }

    private static bool OnOtherThread(Func<bool> work)
    {
        var result = false;
        var thread = new Thread(() => result = work());
        thread.Start();
        thread.Join();
        return result;
    }
}
