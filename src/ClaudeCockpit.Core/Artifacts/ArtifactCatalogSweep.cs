// ArtifactCatalogSweep.cs – Durchgang des Artefakt-Verzeichnisses über mehrere Projekte mit gemeinsamem Fortschritt und Drossel
// Zweck: Die Zentrale liest im Bereich „Artefakte“ mit „Alle Projekte“ (oder den Projekten der Spalten) Claudes Protokolle
//        mehrerer Projekte nach. Der Scanner ist je Projekt abgeschlossen (ArtifactCatalogScanner.ScanProject,
//        unverändert); dieser Durchgang ruft ihn je Projekt der Reihe nach, fasst den Fortschritt zusammen und lässt die Drossel
//        (CatalogThrottle) nach jeder Datei und nach jedem Projekt entscheiden, ob der Thread pausiert. Aufrufer ist der Dienst
//        der App auf dem Thread „Artefakt-Verzeichnis“ (LowPriorityThread, Hintergrundmodus);
//        nichts hier schreibt ins Protokoll des Cockpits.
// Stand: 2026-11-23
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Fortschritt eines Durchgangs: fertige von allen Projekten, Anteil 0–100 (Kopf), neue Bezüge und verarbeitete Bytes
/// über den ganzen Durchgang.</summary>
public sealed record CatalogSweepProgress(int Done, int Total, int Percent, int NewRefs, long BytesDone);

/// <summary>Ergebnis eines Durchgangs: fertige Projekte, gelesene Dateien, neue Bezüge, gelesene Bytes, Summe der Pausen und ob
/// der Durchgang abgebrochen wurde.</summary>
public sealed record CatalogSweepSummary(int Projects, int Files, int NewRefs, long Bytes, TimeSpan Paused, bool Cancelled);

public static class ArtifactCatalogSweep
{
    // nur Ordner der obersten Ebene; Verknüpfungen zählen (eine Projektwurzel darf eine sein), versteckte auch
    private static readonly EnumerationOptions Folders = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    /// <summary>Kandidaten für „alle Projekte“ mit der jüngsten Änderungszeit ihres Ordners (Kopf); null = keine Zeit.</summary>
    /// <param name="projectsDir">Claudes Ordner <c>projects</c>; null, fehlend oder ungültig = nur Ablageorte und bekannte.</param>
    /// <param name="archiveFolders">Ablageorte des Agenten-Archivs (je <c>‹ort›\sessions</c>).</param>
    /// <param name="known">Projektordner, die die Liste der Zentrale kennt.</param>
    public static IReadOnlyList<(string Name, DateTimeOffset? LastWrite)> Candidates(string? projectsDir,
        IReadOnlyList<string> archiveFolders, IEnumerable<string> known)
    {
        ArgumentNullException.ThrowIfNull(archiveFolders);
        ArgumentNullException.ThrowIfNull(known);
        var found = new List<(string Name, DateTimeOffset? LastWrite)>();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, DateTimeOffset? at)
        {
            if (!ArtifactCatalogScanner.IsProjectName(name)) return;
            if (!index.TryGetValue(name, out var i))
            {
                index[name] = found.Count;
                found.Add((name, at));
            }
            else if (at is { } t && (found[i].LastWrite is not { } old || t > old))
            {
                found[i] = (found[i].Name, t);
            }
        }

        var projectsRoot = UrlPolicy.CheckLocalPath(projectsDir) is { } p ? Path.TrimEndingDirectorySeparator(p) : null;
        if (projectsRoot is not null)
            foreach (var (name, at) in Subfolders(projectsRoot)) Add(name, at);
        var claudeRoot = projectsRoot is null ? null : ClaudeHome.RootOf(projectsRoot);
        var folders = new List<string>();
        foreach (var f in archiveFolders)
        {
            if (ArchiveLocations.CleanFolder(f) is not { } folder) continue;
            if (claudeRoot is not null && ClaudeHome.Contains(claudeRoot, folder)) continue;
            if (folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) continue;
            folders.Add(folder);
            foreach (var (name, at) in Subfolders(Path.Combine(folder, ArchiveStore.SessionsFolderName))) Add(name, at);
        }
        foreach (var name in known) Add(name, null);
        return found;
    }

    /// <summary>Reihenfolge des Durchgangs (Kopf): jüngste zuerst, ohne Zeit zuletzt, Gleichstand nach Name.</summary>
    public static IReadOnlyList<string> Order(IEnumerable<(string Name, DateTimeOffset? LastWrite)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var merged = new List<(string Name, DateTimeOffset? LastWrite)>();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, at) in candidates)
        {
            if (string.IsNullOrEmpty(name)) continue;
            if (!index.TryGetValue(name, out var i))
            {
                index[name] = merged.Count;
                merged.Add((name, at));
            }
            else if (at is { } t && (merged[i].LastWrite is not { } old || t > old))
            {
                merged[i] = (merged[i].Name, t);
            }
        }
        return merged
            .OrderBy(c => c.LastWrite is null ? 1 : 0)
            .ThenByDescending(c => c.LastWrite?.UtcTicks ?? 0)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => c.Name)
            .ToList();
    }

    /// <summary>Die Projekte, die <see cref="Run"/> aus <paramref name="projectDirs"/> wirklich liest (Kopf, „Run“): gültige Namen,
    /// ohne Doppel (Groß/Klein egal, die erste Schreibweise bleibt), in der Reihenfolge des Aufrufers. Der Dienst merkt sich damit
    /// die offenen Projekte eines abgebrochenen Durchgangs.</summary>
    public static IReadOnlyList<string> Normalize(IReadOnlyList<string> projectDirs)
    {
        ArgumentNullException.ThrowIfNull(projectDirs);
        return projectDirs.Where(ArtifactCatalogScanner.IsProjectName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Liest die Projekte <paramref name="projectDirs"/> der Reihe nach ins Verzeichnis (Regeln im Kopf).</summary>
    /// <param name="projectsDir">Claudes Ordner <c>projects</c>; null oder ungültig = nur die Ablageorte.</param>
    /// <param name="progress">Fortschritt (auf dem Thread des Aufrufers, aus dem Scanner heraus).</param>
    /// <param name="throttle">Drossel; null = ungedrosselt (Cockpit).</param>
    /// <param name="wait">Pause, abbrechbar über das Token; false = abgebrochen.</param>
    public static CatalogSweepSummary Run(ArtifactCatalogStore store, string? projectsDir, IReadOnlyList<string> projectDirs,
        IReadOnlyList<string> archiveFolders, Action<CatalogSweepProgress> progress, CatalogThrottle? throttle,
        Func<TimeSpan, CancellationToken, bool> wait, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(projectDirs);
        ArgumentNullException.ThrowIfNull(archiveFolders);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(wait);
        if (ct.IsCancellationRequested) return new CatalogSweepSummary(0, 0, 0, 0, TimeSpan.Zero, true);
        var dirs = Normalize(projectDirs);
        if (dirs.Count == 0) return new CatalogSweepSummary(0, 0, 0, 0, TimeSpan.Zero, false);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        var total = dirs.Count;
        int done = 0, files = 0, newRefs = 0, lastPercent = 0;
        long bytes = 0, bytesDone = 0;
        var paused = TimeSpan.Zero;
        var cancelled = false;

        void Report(double fraction, int refs, long processed)
        {
            var percent = done >= total
                ? 100
                : (int)Math.Clamp(Math.Floor(100 * (done + Math.Clamp(fraction, 0, 1)) / total), 0, 99);
            lastPercent = Math.Max(lastPercent, percent);
            progress(new CatalogSweepProgress(done, total, lastPercent, refs, processed));
        }

        void Pause()
        {
            if (throttle is null || token.IsCancellationRequested) return;
            var pause = throttle.NextPause();
            if (pause <= TimeSpan.Zero) return;
            paused += pause;
            if (!wait(pause, token)) stop.Cancel();
        }

        Report(0, 0, 0);
        foreach (var dir in dirs)
        {
            if (token.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
            var refsBefore = newRefs;
            var bytesBefore = bytesDone;
            var last = done == total - 1;
            long projectBytes = 0;
            var summary = ArtifactCatalogScanner.ScanProject(store, projectsDir, dir, archiveFolders, p =>
            {
                projectBytes = p.BytesDone;
                Report(p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : 0, refsBefore + p.NewRefs, bytesBefore + p.BytesDone);
                // im letzten Projekt nach seiner letzten Datei keine Pause mehr: danach kommt nur noch der Commit (Kopf)
                if (!last || p.BytesDone < p.BytesTotal) Pause();
            }, token, commitEvery: null, probe: null);
            files += summary.Files;
            newRefs += summary.NewRefs;
            bytes += summary.Bytes;
            bytesDone = bytesBefore + projectBytes;
            if (summary.Cancelled)
            {
                cancelled = true;
                break;
            }
            done++;
            Report(0, newRefs, bytesDone);
            if (done < total) Pause();
        }
        return new CatalogSweepSummary(done, files, newRefs, bytes, paused, cancelled);
    }

    /// <summary>Unterordner der obersten Ebene mit Änderungszeit; fehlend, gesperrt oder verschwunden → was bis dahin gefunden
    /// wurde.</summary>
    private static List<(string Name, DateTimeOffset? LastWrite)> Subfolders(string folder)
    {
        var list = new List<(string Name, DateTimeOffset? LastWrite)>();
        try
        {
            if (!Directory.Exists(folder)) return list;
            foreach (var dir in new DirectoryInfo(folder).EnumerateDirectories("*", Folders))
            {
                // Zeit aus der Aufzählung (kein weiterer Zugriff); 1601-01-01 heißt „unbekannt“
                var utc = dir.LastWriteTimeUtc;
                list.Add((dir.Name, utc.Ticks <= DateTime.FromFileTimeUtc(0).Ticks ? null : new DateTimeOffset(utc, TimeSpan.Zero)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return list;
    }
}
