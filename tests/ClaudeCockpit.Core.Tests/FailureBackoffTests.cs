// FailureBackoffTests.cs – wiederholte Fehler eines Arbeitsschritts: Protokoll gedrosselt, Abstand wachsend
// Zweck: Derselbe Fehler kommt einmal mit
//        Aufrufliste ins Protokoll, danach nur jeder 100. ohne; der Abstand bis zum nächsten Versuch wächst von 1 s bis
//        60 s, ein Erfolg setzt ihn zurück (nicht die Drossel desselben Fehlers); ein anderer Fehler beginnt eigens.
// Stand: 2026-11-10
using ClaudeCockpit.Core.Logging;

namespace ClaudeCockpit.Core.Tests;

public sealed class FailureBackoffTests
{
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Fact]
    public void Gleicher_Fehler_einmal_mit_Aufrufliste_dann_selten()
    {
        var b = new FailureBackoff(Second, Minute);
        var first = b.Fail("IOException|bei X");
        Assert.True(first.Log);
        Assert.True(first.WithStack);
        Assert.Equal(1, first.Count);
        var logged = new List<long>();
        for (var i = 2; i <= 250; i++)
        {
            var step = b.Fail("IOException|bei X");
            Assert.False(step.WithStack);
            if (step.Log) logged.Add(step.Count);
        }
        Assert.Equal([100L, 200L], logged);

        // Ein anderer Fehler kommt wieder einmal mit Aufrufliste.
        var other = b.Fail("InvalidOperationException|bei Y");
        Assert.True(other.Log && other.WithStack);
        Assert.Equal(1, other.Count);
    }

    [Fact]
    public void Abstand_waechst_bis_zur_Grenze_und_Erfolg_setzt_zurueck()
    {
        var b = new FailureBackoff(Second, Minute);
        var delays = Enumerable.Range(0, 9).Select(_ => b.Fail("k").Delay.TotalSeconds).ToList();
        Assert.Equal(new[] { 1d, 2, 4, 8, 16, 32, 60, 60, 60 }, delays);
        b.Succeeded();
        var again = b.Fail("k");
        Assert.Equal(Second, again.Delay);
        Assert.False(again.Log);   // derselbe Fehler bleibt gedrosselt, auch nach einem Erfolg
    }

    [Fact]
    public void Viele_verschiedene_Fehler_halten_den_Speicher_klein()
    {
        var b = new FailureBackoff(Second, Minute);
        for (var i = 0; i < 1000; i++) Assert.True(b.Fail("k" + i).WithStack);
        Assert.InRange(b.KnownKeys, 1, FailureBackoff.MaxKeys);
    }
}
