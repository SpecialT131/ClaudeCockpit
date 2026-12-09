// ProcessTreeRulesTests.cs – Nachkommen eines Laufs aus Elternnummern und Startzeiten (ProcessTreeRules.Descendants)
// Stand: 2026-11-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ProcessTreeRulesTests
{
    private const int Root = 100;

    /// <summary>Startzeit aus einem Wörterbuch; fehlt die Nummer, ist sie unbekannt (null).</summary>
    private static Func<int, long?> Ticks(Dictionary<int, long> starts) =>
        pid => starts.TryGetValue(pid, out var t) ? t : null;

    [Fact]
    public void Fremder_Prozess_mit_wiederverwendeter_Elternnummer_wird_verschont()
    {
        // 200 ist ein echtes Kind; 300 trägt die Nummer der Wurzel als Eltern, ist aber vor ihr gestartet (die Nummer
        // gehörte damals einem anderen, inzwischen beendeten Prozess); 301 ist das Kind von 300, nach der Wurzel gestartet.
        var parents = new Dictionary<int, int> { [Root] = 4, [200] = Root, [300] = Root, [301] = 300, [201] = 200 };
        var starts = new Dictionary<int, long> { [Root] = 1_000, [200] = 1_100, [201] = 1_200, [300] = 500, [301] = 1_300 };

        var result = ProcessTreeRules.Descendants(Root, parents, Ticks(starts));

        Assert.Equal([201, 200], result);
        Assert.DoesNotContain(300, result);
        Assert.DoesNotContain(301, result);
    }

    [Fact]
    public void Gleiche_Startzeit_zaehlt_als_Kind()
    {
        // Die Uhr der Startzeiten ist grob: Ein Kind kann dieselbe Zeit tragen wie sein Elternprozess.
        var parents = new Dictionary<int, int> { [200] = Root };
        var starts = new Dictionary<int, long> { [Root] = 1_000, [200] = 1_000 };

        Assert.Equal([200], ProcessTreeRules.Descendants(Root, parents, Ticks(starts)));
    }

    [Fact]
    public void Unbekannte_Startzeit_wird_verschont()
    {
        // 200 ohne Startzeit (kein Zugriff, schon beendet) samt seinem Kind 201; 300 bleibt.
        var parents = new Dictionary<int, int> { [200] = Root, [201] = 200, [300] = Root };
        var starts = new Dictionary<int, long> { [Root] = 1_000, [201] = 1_200, [300] = 1_300 };

        Assert.Equal([300], ProcessTreeRules.Descendants(Root, parents, Ticks(starts)));

        // Ohne Startzeit der Wurzel gibt es keinen Baum.
        var withoutRoot = new Dictionary<int, long> { [200] = 1_100, [201] = 1_200, [300] = 1_300 };
        Assert.Empty(ProcessTreeRules.Descendants(Root, parents, Ticks(withoutRoot)));
    }

    [Fact]
    public void Tiefste_zuerst()
    {
        // Wurzel → 200 → 210 → 211; Wurzel → 300 → 310; Wurzel → 400.
        var parents = new Dictionary<int, int>
        {
            [400] = Root, [211] = 210, [310] = 300, [200] = Root, [210] = 200, [300] = Root,
        };
        var starts = new Dictionary<int, long>
        {
            [Root] = 1_000, [200] = 1_100, [210] = 1_200, [211] = 1_300, [300] = 1_100, [310] = 1_200, [400] = 1_050,
        };
        var depth = new Dictionary<int, int> { [200] = 1, [300] = 1, [400] = 1, [210] = 2, [310] = 2, [211] = 3 };

        var result = ProcessTreeRules.Descendants(Root, parents, Ticks(starts)).ToList();

        Assert.Equal(depth.Keys.Order(), result.Order());
        // Jedes Kind vor seinem Elternprozess, und die Tiefe fällt nie an.
        for (var i = 1; i < result.Count; i++)
            Assert.True(depth[result[i - 1]] >= depth[result[i]], $"Reihenfolge {string.Join(", ", result)}");
        Assert.True(result.IndexOf(211) < result.IndexOf(210));
        Assert.True(result.IndexOf(210) < result.IndexOf(200));
        Assert.True(result.IndexOf(310) < result.IndexOf(300));
        Assert.Equal(211, result[0]);
    }

    [Fact]
    public void Kreis_endet()
    {
        // Die Wurzel trägt als Eltern ihren eigenen Enkel (gleiche Startzeiten, damit die Zeitregel den Kreis nicht
        // schon bricht); dazu ein Eintrag mit sich selbst als Eltern und ein Kreis außerhalb des Baums.
        var parents = new Dictionary<int, int>
        {
            [Root] = 201, [200] = Root, [201] = 200, [202] = 202, [500] = 501, [501] = 500,
        };
        var starts = new Dictionary<int, long>
        {
            [Root] = 1_000, [200] = 1_000, [201] = 1_000, [202] = 1_000, [500] = 1_000, [501] = 1_000,
        };

        var result = ProcessTreeRules.Descendants(Root, parents, Ticks(starts));

        Assert.Equal([201, 200], result);
    }

    [Fact]
    public void Ohne_Wurzel_oder_Liste_leer()
    {
        var starts = new Dictionary<int, long> { [Root] = 1_000, [200] = 1_100 };
        Assert.Empty(ProcessTreeRules.Descendants(0, new Dictionary<int, int> { [200] = 0 }, Ticks(starts)));
        Assert.Empty(ProcessTreeRules.Descendants(-4, new Dictionary<int, int> { [200] = -4 }, Ticks(starts)));
        Assert.Empty(ProcessTreeRules.Descendants(Root, new Dictionary<int, int>(), Ticks(starts)));
    }

    [Fact]
    public void Startzeit_je_Nummer_hoechstens_einmal_gelesen()
    {
        var parents = new Dictionary<int, int> { [200] = Root, [201] = 200, [202] = 200, [203] = 200 };
        var starts = new Dictionary<int, long> { [Root] = 1_000, [200] = 1_100, [201] = 1_200, [202] = 1_200, [203] = 1_200 };
        var calls = new Dictionary<int, int>();

        ProcessTreeRules.Descendants(Root, parents, pid =>
        {
            calls[pid] = calls.GetValueOrDefault(pid) + 1;
            return starts.TryGetValue(pid, out var t) ? t : null;
        });

        Assert.All(calls, c => Assert.Equal(1, c.Value));
    }
}
