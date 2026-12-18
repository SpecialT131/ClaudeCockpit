// UpdateResultRuleTests.cs – Regel „Ergebnis zeigen“ (UpdateResultRule.ShouldShow)
// Zweck: alle Zweige; „self“ nur bei gleicher Pid und Startzeit ± 1000 ms.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateResultRuleTests
{
    private static readonly UpdateProcessRef Self = new(100, 5_000_000);
    private static readonly UpdateProcessRef Other = new(200, 6_000_000);
    private static readonly UpdateProcessRef Helper = new(300, 7_000_000);

    private static UpdateInstallResult Result(bool reopening = false, UpdateProcessRef? helper = null,
                                              UpdateProcessRef? showBy = null, bool shown = false) =>
        new(new UpdateVersion(1, 6, 0), UpdateInstallOutcome.Succeeded, UpdateInstallReason.None, 0,
            new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero), Reopening: reopening, Helper: helper, ShowBy: showBy,
            Shown: shown);

    private static bool Show(UpdateInstallResult? last, params (int Pid, long Started)[] alive) =>
        UpdateResultRule.ShouldShow(last, Self, (pid, started) => alive.Contains((pid, started)));

    [Fact] public void Null_zeigt_nichts() => Assert.False(Show(null));
    [Fact] public void Gezeigt_zeigt_nichts() => Assert.False(Show(Result(shown: true)));

    [Fact]
    public void Wiederoeffnen_mit_lebendem_Helfer_wartet() =>
        Assert.False(Show(Result(reopening: true, helper: Helper, showBy: Self), (300, 7_000_000)));

    [Fact]
    public void Wiederoeffnen_mit_totem_Helfer_geht_weiter() =>
        Assert.True(Show(Result(reopening: true, helper: Helper, showBy: Self)));

    [Fact]
    public void Wiederoeffnen_ohne_Helfer_geht_weiter() => Assert.True(Show(Result(reopening: true, helper: null)));

    [Fact]
    public void Lebender_Helfer_ohne_Wiederoeffnen_sperrt_nicht() =>
        Assert.True(Show(Result(reopening: false, helper: Helper), (300, 7_000_000)));

    [Fact] public void ShowBy_ist_self() => Assert.True(Show(Result(showBy: Self), (100, 5_000_000)));
    [Fact] public void ShowBy_self_mit_1_ms_Abweichung() => Assert.True(Show(Result(showBy: new(100, 5_000_001)), (100, 5_000_001)));
    [Fact] public void ShowBy_self_mit_1000_ms_Abweichung() => Assert.True(Show(Result(showBy: new(100, 5_001_000))));

    [Fact]
    public void ShowBy_gleiche_Pid_ueber_1000_ms_ist_nicht_self_und_lebt() =>
        Assert.False(Show(Result(showBy: new(100, 5_001_001)), (100, 5_001_001)));

    [Fact]
    public void ShowBy_gleiche_Pid_ueber_1000_ms_ist_nicht_self_und_tot() =>
        Assert.True(Show(Result(showBy: new(100, 5_001_001))));

    [Fact] public void ShowBy_fremd_und_lebend() => Assert.False(Show(Result(showBy: Other), (200, 6_000_000)));
    [Fact] public void ShowBy_fremd_und_tot() => Assert.True(Show(Result(showBy: Other)));
    [Fact] public void ShowBy_null() => Assert.True(Show(Result()));
}
