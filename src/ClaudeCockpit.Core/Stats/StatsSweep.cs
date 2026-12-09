// StatsSweep.cs – Durchgang der Statistik über alle Projekte mit gemeinsamem Fortschritt und Drossel
// Zweck: Die Zentrale zählt im Bereich „Statistik“ immer alle Projekte (Bezüge und Anteile brauchen das Ganze), die Projekte der
//        Auswahl links zuerst. Der Leser ist je Projekt abgeschlossen (StatsScanner.ScanProject); dieser Durchgang ruft ihn der
//        Reihe nach, fasst den Fortschritt zusammen und lässt die Drossel nach jeder
//        Datei und nach jedem Projekt entscheiden, ob der Thread pausiert. Aufrufer ist der Dienst der Zentrale auf dem
//        Thread „Statistik“ (LowPriorityThread, Hintergrundmodus); nichts hier schreibt ins Protokoll des Cockpits.
// Stand: 2026-11-24
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Stats;

public static class StatsSweep
{
    /// <summary>Reihenfolge des Durchgangs: <paramref name="first"/>, dann die übrigen aus <paramref name="all"/>.</summary>
    public static IReadOnlyList<string> Order(IReadOnlyList<string> first, IReadOnlyList<string> all)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(all);
        return first.Concat(all).Where(TranscriptSources.IsProjectName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Zählt die Projekte der Folge <paramref name="order"/> der Reihe nach (Regeln im Kopf).</summary>
    /// <param name="projectsDir">Claudes Ordner <c>projects</c>; null oder ungültig = nur die Ablageorte.</param>
    /// <param name="order">Die Folge, vor jedem Projekt neu gefragt.</param>
    /// <param name="progress">Fortschritt (auf dem Thread des Aufrufers, aus dem Scanner heraus).</param>
    /// <param name="throttle">Drossel; null = ungedrosselt.</param>
    /// <param name="wait">Pause, abbrechbar über das Token; false = abgebrochen.</param>
    /// <param name="projectDone">Jedes ohne Abbruch fertige Projekt (Kopf); null = keine Meldung.</param>
    public static CatalogSweepSummary Run(StatsStore store, string? projectsDir, Func<IReadOnlyList<string>> order,
        IReadOnlyList<string> archiveFolders, Action<CatalogSweepProgress> progress, CatalogThrottle? throttle,
        Func<TimeSpan, CancellationToken, bool> wait, CancellationToken ct, Action<string>? projectDone = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(archiveFolders);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(wait);
        if (ct.IsCancellationRequested) return new CatalogSweepSummary(0, 0, 0, 0, TimeSpan.Zero, true);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int total = 0, files = 0, newRefs = 0, lastPercent = 0;
        long bytes = 0, bytesDone = 0;
        var paused = TimeSpan.Zero;
        var cancelled = false;
        var started = false;

        // all = die Folge danach war leer, wirklich alle fertig (Kopf): nur dann 100
        void Report(double fraction, int refs, long processed, bool all = false)
        {
            var percent = all ? 100 : (int)Math.Clamp(Math.Floor(100 * (done.Count + Math.Clamp(fraction, 0, 1)) / total), 0, 99);
            lastPercent = Math.Max(lastPercent, percent);
            progress(new CatalogSweepProgress(done.Count, total, lastPercent, refs, processed));
        }

        void Pause()
        {
            if (throttle is null || token.IsCancellationRequested) return;
            var pause = throttle.NextPause();
            if (pause <= TimeSpan.Zero) return;
            paused += pause;
            if (!wait(pause, token)) stop.Cancel();
        }

        var reportDue = false;   // die Meldung nach dem zuletzt bekannten Projekt wartet auf die nächste Frage nach der Folge
        while (true)
        {
            if (token.IsCancellationRequested)
            {
                if (reportDue) Report(0, newRefs, bytesDone);   // ohne die Frage: höchstens 99
                cancelled = true;
                break;
            }
            var open = Open(order(), done);
            if (open.Count == 0)
            {
                if (started)
                {
                    total = done.Count;
                    Report(0, newRefs, bytesDone, all: true);
                }
                break;
            }
            total = done.Count + open.Count;
            if (reportDue)
            {
                reportDue = false;
                Report(0, newRefs, bytesDone);   // nach dem letzten Projekt kam noch eines dazu
            }
            if (!started)
            {
                started = true;
                Report(0, 0, 0);
            }
            var dir = open[0];
            var last = open.Count == 1;
            var refsBefore = newRefs;
            var bytesBefore = bytesDone;
            long projectBytes = 0;
            var summary = StatsScanner.ScanProject(store, projectsDir, dir, archiveFolders, p =>
            {
                projectBytes = p.BytesDone;
                Report(p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : 0, refsBefore + p.NewRefs, bytesBefore + p.BytesDone);
                // im letzten Projekt nach seiner letzten Datei keine Pause mehr: danach kommt nur noch der Commit (Kopf)
                if (!last || p.BytesDone < p.BytesTotal) Pause();
            }, token);
            files += summary.Files;
            newRefs += summary.NewRefs;
            bytes += summary.Bytes;
            bytesDone = bytesBefore + projectBytes;
            if (summary.Cancelled)
            {
                cancelled = true;
                break;
            }
            done.Add(dir);
            projectDone?.Invoke(dir);
            if (last)
            {
                reportDue = true;   // keine Pause danach: die Folge wird gleich wieder gefragt
                continue;
            }
            Report(0, newRefs, bytesDone);
            Pause();
        }
        return new CatalogSweepSummary(done.Count, files, newRefs, bytes, paused, cancelled);
    }

    /// <summary>Die offenen Projekte der Folge: gültige Namen, ohne Doppel (Groß/Klein egal), ohne die fertigen; null = keine.</summary>
    private static List<string> Open(IReadOnlyList<string>? order, HashSet<string> done) =>
        order is null
            ? []
            : order.Where(TranscriptSources.IsProjectName).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(d => !done.Contains(d)).ToList();
}
