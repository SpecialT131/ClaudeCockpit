// TasksStatePumpTests.cs – Tests der Regeln für Stand und Takt des Bereichs „Aufgaben“ (TasksStatePump)
// Stand: 2026-11-22
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class TasksStatePumpTests
{
    private static TasksStatePump Started(TasksPageStage stage = TasksPageStage.Full, bool slow = false)
    {
        var pump = new TasksStatePump(slow);
        pump.SetStage(stage);
        return pump;
    }

    [Fact]
    public void Erstes_Lesen_sendet_und_gleicher_Stand_nicht()
    {
        var pump = new TasksStatePump(false);
        Assert.Equal(TasksPageStage.Full, pump.Stage);
        Assert.True(pump.Request());
        Assert.True(pump.Completed("{a}", false, true).Send);
        Assert.True(pump.Request());
        Assert.False(pump.Completed("{a}", false, true).Send);
        Assert.True(pump.Request());
        Assert.True(pump.Completed("{b}", false, true).Send);
    }

    [Fact]
    public void Waehrend_eines_Lesens_wird_einmal_nachgeholt()
    {
        var pump = new TasksStatePump(false);
        Assert.True(pump.Request());
        Assert.False(pump.Request());
        Assert.False(pump.Request());
        var first = pump.Completed("{a}", false, true);
        Assert.True(first.ReadAgain);
        var second = pump.Completed("{a}", false, true);
        Assert.False(second.ReadAgain);
        Assert.True(pump.Request());   // läuft nichts mehr: wieder frei
    }

    [Fact]
    public void Reset_sendet_denselben_Stand_wieder()
    {
        var pump = new TasksStatePump(false);
        pump.Request();
        Assert.True(pump.Completed("{a}", false, true).Send);
        pump.Reset();
        pump.Request();
        Assert.True(pump.Completed("{a}", false, true).Send);
    }

    [Fact]
    public void Off_liest_nicht_und_sendet_nicht_und_SetStage_Events_liest_einmal()
    {
        var pump = Started(TasksPageStage.Full);
        Assert.False(pump.SetStage(TasksPageStage.Off));
        Assert.False(pump.Request());
        Assert.False(pump.Request());
        Assert.True(pump.SetStage(TasksPageStage.Events));   // aus Off heraus: einmal lesen
        var result = pump.Completed("{a}", false, true);
        Assert.True(result.Send);
        Assert.False(result.ReadAgain);                      // die Vormerkung ist mit diesem Lesen erledigt
        Assert.False(pump.SetStage(TasksPageStage.Events));  // gleiche Stufe: nichts
    }

    [Fact]
    public void Ein_Lesen_beim_Wechsel_nach_Off_sendet_nicht_und_der_Stand_geht_spaeter()
    {
        var pump = Started(TasksPageStage.Events);
        Assert.True(pump.Request());
        pump.SetStage(TasksPageStage.Off);
        var during = pump.Completed("{a}", true, false);
        Assert.False(during.Send);
        Assert.False(during.ReadAgain);
        Assert.Null(during.Poll);
        Assert.True(pump.SetStage(TasksPageStage.Full));
        Assert.True(pump.Completed("{a}", false, true).Send);   // der ungesendete Stand geht mit dem nächsten Lesen
    }

    [Fact]
    public void SetStage_von_Events_nach_Full_liest_und_zurueck_nicht()
    {
        var pump = Started(TasksPageStage.Events);
        pump.Request();
        pump.Completed("{a}", false, true);
        Assert.True(pump.SetStage(TasksPageStage.Full));
        pump.Completed("{a}", false, true);
        Assert.False(pump.SetStage(TasksPageStage.Events));
    }

    [Fact]
    public void SetStage_waehrend_eines_Lesens_startet_keins_sondern_merkt_vor()
    {
        var pump = Started(TasksPageStage.Events);
        Assert.True(pump.Request());
        Assert.False(pump.SetStage(TasksPageStage.Full));
        Assert.True(pump.Completed("{a}", false, true).ReadAgain);
    }

    [Fact]
    public void Full_mit_laufendem_Lauf_2s()
    {
        var pump = Started();
        pump.Request();
        Assert.Equal(TasksStatePump.PollInterval, pump.Completed("{a}", true, true).Poll);
        Assert.Equal(TimeSpan.FromSeconds(2), TasksStatePump.PollInterval);
    }

    [Fact]
    public void Full_ohne_eigenen_Ausfuehrer_2s()
    {
        var pump = Started();
        pump.Request();
        Assert.Equal(TasksStatePump.PollInterval, pump.Completed("{a}", false, false).Poll);
    }

    [Fact]
    public void Events_ohne_eigenen_Ausfuehrer_60s_nur_mit_slowRefresh()
    {
        var slow = Started(TasksPageStage.Events, slow: true);
        slow.Request();
        Assert.Equal(TasksStatePump.SlowInterval, slow.Completed("{a}", true, false).Poll);
        Assert.Equal(TimeSpan.FromSeconds(60), TasksStatePump.SlowInterval);

        var plain = Started(TasksPageStage.Events, slow: false);
        plain.Request();
        Assert.Null(plain.Completed("{a}", true, false).Poll);
    }

    [Fact]
    public void Events_mit_eigenem_Ausfuehrer_kein_Takt()
    {
        var pump = Started(TasksPageStage.Events, slow: true);
        pump.Request();
        Assert.Null(pump.Completed("{a}", true, true).Poll);
    }

    [Fact]
    public void Fenster_slowRefresh_false_wie_heute()
    {
        var pump = Started(TasksPageStage.Full, slow: false);
        pump.Request();
        Assert.Null(pump.Completed("{a}", false, true).Poll);   // Full, nichts läuft, Ausführer selbst
    }

    [Fact]
    public void Full_mit_slowRefresh_nichts_laeuft_Ausfuehrer_selbst_kein_Takt()
    {
        var pump = Started(TasksPageStage.Full, slow: true);
        pump.Request();
        Assert.Null(pump.Completed("{a}", false, true).Poll);
    }

    [Fact]
    public void Failed_liefert_den_Takt_weiter_und_holt_nach()
    {
        var pump = Started();
        pump.Request();
        pump.Completed("{a}", true, true);          // Lauf läuft: 2 s
        pump.Request();
        var failed = pump.Failed();
        Assert.False(failed.Send);
        Assert.False(failed.ReadAgain);
        Assert.Equal(TasksStatePump.PollInterval, failed.Poll);
        Assert.True(pump.Request());               // nicht hängen geblieben

        var first = Started();                     // Fehler beim allerersten Lesen: Takt bleibt an
        first.Request();
        Assert.Equal(TasksStatePump.PollInterval, first.Failed().Poll);

        var again = Started();
        again.Request();
        again.Request();
        Assert.True(again.Failed().ReadAgain);

        var off = Started(TasksPageStage.Off);
        Assert.Null(off.Failed().Poll);
    }

    // ── gesendet?, Stand ohne Lesen, Takt nach einem Stufenwechsel ──────────────

    [Fact]
    public void HasSent_folgt_dem_Gesendeten_und_Reset()
    {
        var pump = new TasksStatePump(false);
        Assert.False(pump.HasSent);
        pump.Request();
        Assert.True(pump.Completed("{a}", false, true).Send);
        Assert.True(pump.HasSent);
        pump.Request();
        Assert.False(pump.Completed("{a}", false, true).Send);
        Assert.True(pump.HasSent);                  // gleicher Stand: weiter gesendet
        pump.Reset();
        Assert.False(pump.HasSent);                 // neue Seite: noch nichts
        pump.Request();
        pump.Failed();
        Assert.False(pump.HasSent);                 // ein Fehler sendet nichts
    }

    [Fact]
    public void HasSent_bleibt_falsch_wenn_in_Off_nichts_hinausging()
    {
        var pump = Started(TasksPageStage.Events);
        Assert.True(pump.Request());
        pump.SetStage(TasksPageStage.Off);
        Assert.False(pump.Completed("{a}", false, true).Send);
        Assert.False(pump.HasSent);
    }

    [Fact]
    public void MarkSent_zaehlt_als_gesendet_ohne_ein_Lesen()
    {
        var pump = new TasksStatePump(false);
        pump.MarkSent("{aus}");
        Assert.True(pump.HasSent);
        Assert.True(pump.Request());                // MarkSent startet und belegt kein Lesen
        Assert.False(pump.Completed("{aus}", false, true).Send);
        pump.Reset();
        Assert.False(pump.HasSent);
        pump.Request();
        Assert.True(pump.Completed("{aus}", false, true).Send);
    }

    [Fact]
    public void Poll_vor_dem_ersten_Lesen_wie_fremder_Ausfuehrer()
    {
        Assert.Equal(TasksStatePump.PollInterval, new TasksStatePump(false).Poll);
        Assert.Null(Started(TasksPageStage.Events).Poll);
        Assert.Equal(TasksStatePump.SlowInterval, Started(TasksPageStage.Events, slow: true).Poll);
        Assert.Null(Started(TasksPageStage.Off, slow: true).Poll);
    }

    [Fact]
    public void Poll_folgt_dem_Stufenwechsel_ohne_Lesen()
    {
        var pump = Started();
        pump.Request();
        pump.Completed("{a}", false, false);        // fremder Ausführer: 2 s
        Assert.Equal(TasksStatePump.PollInterval, pump.Poll);
        Assert.False(pump.SetStage(TasksPageStage.Events));
        Assert.Null(pump.Poll);                     // Full → Events: Takt aus
        Assert.False(pump.SetStage(TasksPageStage.Off));
        Assert.Null(pump.Poll);

        var slow = Started(slow: true);
        slow.Request();
        slow.Completed("{a}", true, false);
        Assert.Equal(TasksStatePump.PollInterval, slow.Poll);
        Assert.False(slow.SetStage(TasksPageStage.Events));
        Assert.Equal(TasksStatePump.SlowInterval, slow.Poll);   // Full → Events, Zentrale: 60 s statt 2 s
        Assert.False(slow.SetStage(TasksPageStage.Off));
        Assert.Null(slow.Poll);
    }

    [Fact]
    public void Poll_gleich_dem_Ergebnis_des_letzten_Lesens()
    {
        var pump = Started();
        pump.Request();
        var running = pump.Completed("{a}", true, true);
        Assert.Equal(running.Poll, pump.Poll);
        pump.Request();
        var idle = pump.Completed("{b}", false, true);
        Assert.Null(idle.Poll);
        Assert.Null(pump.Poll);                     // Fenster: Ausführer selbst, nichts läuft → kein Takt
        pump.Request();
        Assert.Equal(pump.Failed().Poll, pump.Poll);
    }

    [Fact]
    public void ChangedDelay_haelt_500ms_Abstand()
    {
        var pump = new TasksStatePump(false);
        Assert.Equal(TimeSpan.FromMilliseconds(500), TasksStatePump.ChangedThrottle);
        Assert.Equal(TimeSpan.Zero, pump.ChangedDelay(TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.Zero, pump.ChangedDelay(TimeSpan.FromMilliseconds(500)));
        Assert.Equal(TimeSpan.FromMilliseconds(200), pump.ChangedDelay(TimeSpan.FromMilliseconds(300)));
        Assert.Equal(TasksStatePump.ChangedThrottle, pump.ChangedDelay(TimeSpan.Zero));
        Assert.Equal(TasksStatePump.ChangedThrottle, pump.ChangedDelay(TimeSpan.FromMilliseconds(-5)));
    }

    // ── Wakes (die Zentrale ruft beim Aktivieren Activated nur, wenn die neue Stufe nicht schon liest) ──────────

    [Theory]
    [InlineData(TasksPageStage.Off, TasksPageStage.Events, true)]
    [InlineData(TasksPageStage.Off, TasksPageStage.Full, true)]
    [InlineData(TasksPageStage.Events, TasksPageStage.Full, true)]
    [InlineData(TasksPageStage.Off, TasksPageStage.Off, false)]
    [InlineData(TasksPageStage.Events, TasksPageStage.Events, false)]
    [InlineData(TasksPageStage.Full, TasksPageStage.Full, false)]
    [InlineData(TasksPageStage.Full, TasksPageStage.Events, false)]
    [InlineData(TasksPageStage.Full, TasksPageStage.Off, false)]
    [InlineData(TasksPageStage.Events, TasksPageStage.Off, false)]
    public void Wakes_genau_beim_Verlassen_von_Off_und_von_Events_nach_Full(TasksPageStage from, TasksPageStage to, bool wakes)
    {
        Assert.Equal(wakes, TasksStatePump.Wakes(from, to));
        // SetStage folgt derselben Regel: ohne laufendes Lesen startet es genau dann eines.
        var pump = Started(from);
        Assert.Equal(wakes, pump.SetStage(to));
    }

    [Fact]
    public void Wakes_waehrend_eines_Lesens_merkt_ein_Nachholen_vor()
    {
        // Der Fall, für den TasksPageHost.SetStage Wakes zusätzlich fragt: SetStage liefert false, ein Lesen folgt aber.
        var pump = Started(TasksPageStage.Events);
        Assert.True(pump.Request());
        Assert.False(pump.SetStage(TasksPageStage.Full));
        Assert.True(TasksStatePump.Wakes(TasksPageStage.Events, TasksPageStage.Full));
        Assert.True(pump.Completed("{a}", false, true).ReadAgain);
    }
}
