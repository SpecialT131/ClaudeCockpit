// ArchiveWorkerStandTests.cs – Stand der Fußzeile und Protokolltexte des Archivdienstes
// Zweck: Die Fußzeile zeigt die letzte Übernahme sofort nach dem Kopieren (nicht erst nach dem Index) und führt die Zahl
//        der Sitzungen während eines langen Index gedrosselt nach (höchstens alle 10 s); Protokolltexte mit richtiger
//        Einzahl/Mehrzahl und Größen in passender Einheit (ArchiveSchedule.Size/Counted).
// Stand: 2026-11-06
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveWorkerStandTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    // Zwischen Übernahme und Index steht die Zeit der Übernahme schon im Stand.
    [Fact]
    public void Stand_traegt_die_Uebernahme_schon_waehrend_des_Index()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Session("s2", "Zweitfisch");
        DateTimeOffset? duringIndex = null;
        var seen = false;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveIndex.IndexPhase || seen) return;
            seen = true;
            duringIndex = bed.Worker.Status.LastSync;
        };
        bed.Start();

        bed.TickUntil(() => bed.Hits("Erstfisch") == 1 && bed.Hits("Zweitfisch") == 1);

        Assert.True(seen);
        Assert.NotNull(duringIndex);
    }

    // Während eines langen Index wächst die Zahl der Sitzungen, aber nur nach 10 s (keine Abfrage je Sitzung).
    [Fact]
    public void Sitzungen_wachsen_waehrend_des_Index_gedrosselt()
    {
        using var bed = new WorkerBed();
        foreach (var i in Enumerable.Range(1, 4)) bed.Session($"s{i}", $"Fisch{i}");
        var sessionsAtStep = new Dictionary<long, int>();
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveIndex.IndexPhase) return;
            sessionsAtStep[p.Done] = bed.Worker.Status.Sessions;
            if (p.Done == 2) bed.Clock.Advance(ArchiveSchedule.FactsEvery + TimeSpan.FromSeconds(1));
        };
        bed.Start();

        bed.TickUntil(() => Enumerable.Range(1, 4).All(i => bed.Hits($"Fisch{i}") == 1));

        Assert.Equal(0, sessionsAtStep[1]);   // unter 10 s seit der Übernahme: unverändert
        Assert.Equal(0, sessionsAtStep[2]);
        Assert.Equal(3, sessionsAtStep[3]);   // nach den 10 s: die drei fertigen Sitzungen
    }

    // Einzahl und Mehrzahl, Größen in passender Einheit.
    [Fact]
    public void Protokolltexte_in_Einzahl_und_Mehrzahl()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Start();

        bed.TickUntil(() => bed.Hits("Erstfisch") == 1);

        Assert.Contains(bed.Log, l => l.Contains("Index nachgeführt, 1 Sitzung, 1 Datei,", StringComparison.Ordinal));
        Assert.Contains(bed.Log, l => l.Contains("Übernahme fertig, 1 Datei, ", StringComparison.Ordinal) && l.Contains(" KB, ", StringComparison.Ordinal) is false
                                      && l.Contains(" B, ", StringComparison.Ordinal));
        Assert.DoesNotContain(bed.Log, l => l.Contains("1 Sitzungen", StringComparison.Ordinal) || l.Contains("1 Dateien", StringComparison.Ordinal));
    }

    [Fact]
    public void Size_und_Counted()
    {
        Assert.Equal("0 B", ArchiveSchedule.Size(0));
        Assert.Equal("9 KB", ArchiveSchedule.Size(9 * 1024 + 5));
        Assert.Equal("5 MB", ArchiveSchedule.Size(5 * 1024 * 1024 + 1));
        Assert.Equal("1 GB", ArchiveSchedule.Size(1L << 30));
        Assert.Equal("10,9 GB", ArchiveSchedule.Size((long)(10.99 * (1L << 30))));
        Assert.Equal("0 B", ArchiveSchedule.Size(-5));
        Assert.Equal("1 Sitzung", ArchiveSchedule.Counted(1, "Sitzung", "Sitzungen"));
        Assert.Equal("0 Sitzungen", ArchiveSchedule.Counted(0, "Sitzung", "Sitzungen"));
        Assert.Equal("2 Dateien", ArchiveSchedule.Counted(2, "Datei", "Dateien"));
        Assert.Equal("Wenig Platz für das Archiv: 80 MB frei auf F: – Zeitraum packen oder Ablageort ändern",
            ArchiveSchedule.SpaceText(80L << 20, "F:"));
    }
}
