// CentralTalksLeistungTests.cs
// Stand: 2026-11-23
using System.Diagnostics;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using Xunit.Abstractions;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralTalksLeistungTests(ITestOutputHelper output)
{
    public const string Variable = "COCKPIT_ZENTRALE_SUCHE";
    public const string TermsVariable = "COCKPIT_ZENTRALE_SUCHE_BEGRIFFE";
    private static readonly string[] DefaultTerms = ["Placement", "Archiv", "Fehler"];

    [ZentraleSucheFact]
    public void V4_Suche_in_Gespraechen_Dauer_CPU_und_Speicher()
    {
        var folder = Environment.GetEnvironmentVariable(Variable)!;
        var terms = Environment.GetEnvironmentVariable(TermsVariable) is { Length: > 0 } custom
            ? custom.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : DefaultTerms;
        using var site = ArchiveSite.OpenReadOnly(folder, []);
        Assert.True(site.Index is not null, $"Am Ort {folder} liegt kein lesbares Archiv (Zugriff: {site.Access}).");
        var index = site.Index!;
        var me = Process.GetCurrentProcess();
        output.WriteLine($"Ort {folder}, Begriffe: {string.Join(" | ", terms)}");

        foreach (var term in terms)
        {
            var first = Measure(me, () => CentralTalks.Search([index], new ArchiveSearchRequest(term, null, null, null, null), CancellationToken.None));
            Assert.Null(first.Page.Error);
            var line = $"„{term}“: erste Seite {first.Seconds:F2} s, CPU {first.Cpu:F2} s ({first.Cpu / Math.Max(first.Seconds, 0.001):F2} Kern), " +
                       $"{first.Page.Total} Sitzungen, {first.Page.Hits.Count} auf der Seite, {first.Page.Hits.Sum(h => h.Spots.Count)} Ausschnitte";
            if (first.Page.Next is { } next)
            {
                var second = Measure(me, () => CentralTalks.Search([index], new ArchiveSearchRequest(term, null, null, null, next.ToString(System.Globalization.CultureInfo.InvariantCulture)), CancellationToken.None));
                Assert.Null(second.Page.Error);
                line += $"; Folgeseite {second.Seconds:F2} s, CPU {second.Cpu:F2} s";
            }
            output.WriteLine(line);
        }
        output.WriteLine($"Spitzenspeicher des Prozesses: {Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0:F0} MB");
    }

    private static (TalkPage Page, double Seconds, double Cpu) Measure(Process me, Func<TalkPage> run)
    {
        me.Refresh();
        var cpu = me.TotalProcessorTime;
        var watch = Stopwatch.StartNew();
        var page = run();
        watch.Stop();
        me.Refresh();
        return (page, watch.Elapsed.TotalSeconds, (me.TotalProcessorTime - cpu).TotalSeconds);
    }
}

/// <summary>Übersprungen ohne <c>COCKPIT_ZENTRALE_SUCHE</c> (Muster LeistungFactAttribute).</summary>
public sealed class ZentraleSucheFactAttribute : FactAttribute
{
    public ZentraleSucheFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(CentralTalksLeistungTests.Variable)))
            Skip = $"Messung V4 nur mit {CentralTalksLeistungTests.Variable}=<Ablageort> (Plan „Zentrale 7c-1“, Task 4).";
    }
}
