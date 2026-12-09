// ArtifactCatalogScanner.cs – führt das Artefakt-Verzeichnis für ein Projekt nach: Claudes Protokolle und die Kopien des
//                             Agenten-Archivs
// Zweck: ScanProject liest die Protokolle eines Projekts (projectDir = Claudes Projektordner, Name unter projects) inkrementell
//        in das Verzeichnis (ArtifactCatalogStore): je Datei nur das Neue (ArtifactFileScan), jüngste Sitzungen zuerst, in
//        Stücken, abbrechbar. Aufrufer ist der Dienst der App auf einem LowPriorityThread; nichts hier schreibt ins
//        Protokoll des Cockpits.
// Stand: 2026-11-24
using System.Diagnostics;
using ClaudeCockpit.Core.Transcripts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Fortschritt eines Laufs: verarbeitete und zu lesende Bytes, bisher neue Bezüge im Verzeichnis.</summary>
public sealed record CatalogProgress(long BytesDone, long BytesTotal, int NewRefs);

/// <summary>Ergebnis eines Laufs: gelesene Dateien, neue Bezüge, gelesene Bytes, ob der Lauf abgebrochen wurde.</summary>
public sealed record CatalogScanSummary(int Files, int NewRefs, long Bytes, bool Cancelled);

public static class ArtifactCatalogScanner
{
    /// <summary>So viele gescheiterte Commits in Folge (belegtes Verzeichnis) beenden den Lauf mit der SqliteException.</summary>
    internal const int MaxCommitAttempts = 3;

    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    /// <summary>Offset im Stand eines beschädigten Zip-Eintrags.</summary>
    internal const long DamagedOffset = TranscriptFileScan.DamagedOffset;

    private static readonly TimeSpan DefaultCommitEvery = TimeSpan.FromSeconds(2);

    private static readonly CatalogScanSummary Nothing = new(0, 0, 0, false);

    /// <summary>Liest das Projekt <paramref name="projectDir"/> aus <paramref name="projectsDir"/> (Claudes Ordner
    /// <c>projects</c>; leer oder ungültig = nur das Archiv) und den Ablageorten <paramref name="archiveFolders"/> ins
    /// Verzeichnis (Regeln im Kopf). Wirft nicht für Inhalte und Dateien; ein dauerhaft belegtes Verzeichnis →
    /// <see cref="SqliteException"/>.</summary>
    public static CatalogScanSummary ScanProject(ArtifactCatalogStore store, string projectsDir, string projectDir,
        IReadOnlyList<string> archiveFolders, Action<CatalogProgress> progress, CancellationToken ct, TimeSpan? commitEvery = null) =>
        ScanProject(store, projectsDir, projectDir, archiveFolders, progress, ct, commitEvery, probe: null);

    /// <param name="probe">Nur für Tests: Haken in den Lauf (null im Produkt).</param>
    internal static CatalogScanSummary ScanProject(ArtifactCatalogStore store, string? projectsDir, string? projectDir,
        IReadOnlyList<string>? archiveFolders, Action<CatalogProgress> progress, CancellationToken ct, TimeSpan? commitEvery,
        ScanProbe? probe)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(progress);
        if (ct.IsCancellationRequested) return Nothing with { Cancelled = true };
        if (!IsProjectName(projectDir)) return Nothing;
        var every = commitEvery is not { } given ? DefaultCommitEvery : given > TimeSpan.Zero ? given : TimeSpan.Zero;
        var run = new Run(store, projectDir, progress, every, probe, ct);
        return run.Execute(projectsDir, archiveFolders ?? []);
    }

    /// <summary>Nur für Tests: Haken in einen Lauf, ohne gemeinsamen Zustand (die Testklassen laufen parallel).</summary>
    internal sealed class ScanProbe
    {
        /// <summary>Vor jedem Öffnen eines Zips (zum Auflisten und zum Lesen) mit dessen Pfad.</summary>
        public Action<string>? ZipOpened { get; init; }

        /// <summary>Ersetzt den Stream einer Datei vor dem Lesen (Quelle, Stream → Stream), etwa um mitten in der Datei
        /// abzubrechen.</summary>
        public Func<string, Stream, Stream>? Wrap { get; init; }
    }

    // ------------------------------------------------------------------ ein Lauf

    /// <summary>Gelesenes, das noch nicht im Verzeichnis steht.</summary>
    private sealed class Pending
    {
        public List<ArtifactRef> Refs { get; } = [];
        public List<ArtifactTypeInfo> Types { get; } = [];
        public List<ArtifactSessionFacts> Sessions { get; } = [];
        public List<(string Source, CatalogFileState State)> Files { get; } = [];

        public bool IsEmpty => Refs.Count == 0 && Types.Count == 0 && Sessions.Count == 0 && Files.Count == 0;

        public void Clear()
        {
            Refs.Clear();
            Types.Clear();
            Sessions.Clear();
            Files.Clear();
        }
    }

    private sealed class Run(ArtifactCatalogStore store, string projectDir, Action<CatalogProgress> progress, TimeSpan every,
        ScanProbe? probe, CancellationToken ct)
    {
        private readonly Pending _pending = new();
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private TimeSpan _lastCommit;
        private int _failedCommits;
        private int _newRefs;
        private bool _cancelled;

        public CatalogScanSummary Execute(string? projectsDir, IReadOnlyList<string> archiveFolders)
        {
            // Planung je Datei, Marken der Zips und Stand „versucht“ gemeinsam mit der Statistik
            var work = TranscriptFileScan.Plan(projectsDir, projectDir, archiveFolders, store.FileState, ct, probe?.ZipOpened);
            if (work.Cancelled) return new CatalogScanSummary(0, 0, 0, true);
            var plan = work.Files;

            long total = plan.Sum(x => x.Bytes), done = 0, bytes = 0;
            var files = 0;
            if (plan.Count > 0) progress(new CatalogProgress(0, total, 0));
            using var zips = new TranscriptZipReader(probe?.ZipOpened);
            for (var i = 0; i < plan.Count; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    _cancelled = true;
                    break;
                }
                var planned = plan[i];
                var (outcome, damaged) = Read(planned, zips);
                zips.After(i + 1 < plan.Count ? plan[i + 1].Item : null);
                if (outcome is null)
                {
                    if (work.Failed(planned.Item, damaged) is { } tried) _pending.Files.Add(tried);
                    done += planned.Bytes;
                }
                else
                {
                    files++;
                    bytes += outcome.Result.BytesRead;
                    Add(planned.Item, outcome);
                    var extra = Math.Max(0, outcome.Result.BytesRead - planned.Bytes);
                    total += extra;
                    done += planned.Bytes + extra;
                    if (ct.IsCancellationRequested)
                    {
                        _cancelled = true;   // die Datei kann mitten drin geendet haben; ihr Stand passt dazu
                        break;
                    }
                }
                if (_watch.Elapsed - _lastCommit >= every) TryCommit();
                progress(new CatalogProgress(done, total, _newRefs));
            }

            if (!_cancelled) _pending.Files.AddRange(work.CleanMarks());
            var before = _newRefs;
            if (_cancelled) CommitOrThrow();
            else
                while (!TryCommit())
                {
                    // TryCommit wirft nach MaxCommitAttempts Fehlschlägen in Folge
                }
            if (!_cancelled && plan.Count > 0 && _newRefs != before) progress(new CatalogProgress(done, total, _newRefs));
            return new CatalogScanSummary(files, _newRefs, bytes, _cancelled);
        }

        // ---------------------------------------------------------- Lesen

        private sealed record Outcome(ArtifactScanResult Result, CatalogFileState State);

        /// <summary>Liest eine Datei ab ihrem Startpunkt; Outcome null = nicht lesbar (übergangen), Damaged = ein Eintrag des Zips
        /// ließ sich nicht entpacken (Öffnen mit Anfang und Startpunkt: TranscriptFileScan.Open).</summary>
        private (Outcome? Outcome, bool Damaged) Read(TranscriptPlanned planned, TranscriptZipReader zips)
        {
            using var file = TranscriptFileScan.Open(planned, zips, probe?.Wrap, out var damaged);
            if (file is null) return (null, damaged);
            var item = planned.Item;
            var result = ArtifactFileScan.Scan(file.Stream, file.From, item.IsAgent, item.AgentId, ct);
            return (new Outcome(result, file.State(result.ResumeOffset, result.BytesRead)), false);
        }

        private void Add(TranscriptItem item, Outcome outcome)
        {
            _pending.Refs.AddRange(outcome.Result.Refs);
            _pending.Types.AddRange(outcome.Result.Types);
            if (!item.IsAgent && outcome.Result.Facts is { } facts) _pending.Sessions.Add(facts);
            _pending.Files.Add((item.Key, outcome.State));
        }

        // ---------------------------------------------------------- Schreiben

        /// <summary>Schreibt das Gelesene; false = Verzeichnis belegt, das Stück bleibt für den nächsten Versuch. Wirft beim
        /// MaxCommitAttempts-ten Fehlschlag in Folge und bei jedem anderen Fehler.</summary>
        private bool TryCommit()
        {
            if (_pending.IsEmpty) return true;
            try
            {
                _newRefs += store.Commit(new CatalogBatch(projectDir, _pending.Refs, _pending.Types, _pending.Sessions, _pending.Files));
                _pending.Clear();
                _failedCommits = 0;
                return true;
            }
            catch (SqliteException e) when (IsBusy(e))
            {
                if (++_failedCommits >= MaxCommitAttempts) throw;
                return false;
            }
            finally
            {
                _lastCommit = _watch.Elapsed;
            }
        }

        /// <summary>Beim Abbruch: ein Versuch; belegt → die SqliteException (der nächste Lauf liest das Stück wieder).</summary>
        private void CommitOrThrow()
        {
            if (_pending.IsEmpty) return;
            _newRefs += store.Commit(new CatalogBatch(projectDir, _pending.Refs, _pending.Types, _pending.Sessions, _pending.Files));
            _pending.Clear();
        }
    }

    // ------------------------------------------------------------------ Regeln

    /// <summary>Ende des Zeitraums aus dem Namen eines gepackten Zeitraums.</summary>
    internal static long? PeriodEnd(string zipName, DateTime utcNow) => TranscriptSources.PeriodEnd(zipName, utcNow);

    /// <summary>Gültiger Name eines Projektordners. Dieselbe Regel nutzen ScanProject und der Durchgang über mehrere
    /// Projekte (ArtifactCatalogSweep).</summary>
    public static bool IsProjectName([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) =>
        TranscriptSources.IsProjectName(name);

    private static bool IsBusy(SqliteException e) => (e.SqliteErrorCode & 0xFF) is SqliteBusy or SqliteLocked;
}
