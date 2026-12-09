// StatsScanner.cs – zählt die Protokolle eines Projekts in die Statistik stats.db: Claudes Protokolle und die Kopien des
//                   Agenten-Archivs
// Zweck: ScanProject liest die Protokolle eines Projekts (projectDir = Claudes Projektordner, Name unter projects) inkrementell in
//        den Speicher (StatsStore): je Datei nur das Neue, nach Entstehung die ältesten Sitzungen
//        zuerst, das Hauptprotokoll vor seinen Agenten, in
//        Stücken, abbrechbar. Aufrufer ist der Durchgang StatsSweep auf dem Thread „Statistik“; nichts hier
//        schreibt ins Protokoll des Cockpits.
// Stand: 2026-12-01
using System.Diagnostics;
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Transcripts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Stats;

public static partial class StatsScanner
{
    /// <summary>So viele gescheiterte Commits in Folge (belegte Datei) beenden den Lauf mit der SqliteException.</summary>
    internal const int MaxCommitAttempts = 3;

    /// <summary>Offset im Stand eines beschädigten Zip-Eintrags („versucht“), gemeinsam mit dem Artefakt-Verzeichnis.</summary>
    internal const long DamagedOffset = TranscriptFileScan.DamagedOffset;

    /// <summary>Größte gelesene Meta-Datei eines Agenten (wie ArchiveCatalog.MaxMetaBytes).</summary>
    internal const int MaxMetaBytes = 64 * 1024;

    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    private static readonly TimeSpan DefaultCommitEvery = TimeSpan.FromSeconds(2);
    private static readonly CatalogScanSummary Nothing = new(0, 0, 0, false);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Zählt das Projekt <paramref name="projectDir"/> aus <paramref name="projectsDir"/> (Claudes Ordner
    /// <c>projects</c>; null, leer oder ungültig = nur das Archiv) und den Ablageorten <paramref name="archiveFolders"/> in den
    /// Speicher (Regeln im Kopf); Tage in Ortszeit. Wirft nicht für Inhalte und Dateien; eine dauerhaft belegte Datei →
    /// <see cref="SqliteException"/>. <c>NewRefs</c> = neue Antworten.</summary>
    public static CatalogScanSummary ScanProject(StatsStore store, string? projectsDir, string projectDir,
        IReadOnlyList<string> archiveFolders, Action<CatalogProgress> progress, CancellationToken ct, TimeSpan? commitEvery = null) =>
        ScanProject(store, projectsDir, projectDir, archiveFolders, progress, ct, commitEvery, TimeZoneInfo.Local, probe: null);

    /// <param name="zone">Zeitzone der Tage; im Produkt Ortszeit, in Tests fest.</param>
    /// <param name="probe">Nur für Tests: Haken in den Lauf (null im Produkt).</param>
    internal static CatalogScanSummary ScanProject(StatsStore store, string? projectsDir, string? projectDir,
        IReadOnlyList<string>? archiveFolders, Action<CatalogProgress> progress, CancellationToken ct, TimeSpan? commitEvery,
        TimeZoneInfo zone, ScanProbe? probe)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(zone);
        if (ct.IsCancellationRequested) return Nothing with { Cancelled = true };
        if (!TranscriptSources.IsProjectName(projectDir)) return Nothing;
        var every = commitEvery is not { } given ? DefaultCommitEvery : given > TimeSpan.Zero ? given : TimeSpan.Zero;
        return new Run(store, projectDir, progress, every, zone, probe, ct).Execute(projectsDir, archiveFolders ?? []);
    }

    /// <summary>Nur für Tests: Haken in einen Lauf, ohne gemeinsamen Zustand (die Testklassen laufen parallel).</summary>
    internal sealed class ScanProbe
    {
        /// <summary>Vor jedem Öffnen eines Zips (zum Auflisten und zum Lesen) mit dessen Pfad.</summary>
        public Action<string>? ZipOpened { get; init; }

        /// <summary>Ersetzt den Stream einer Datei vor dem Lesen (Quelle, Stream → Stream).</summary>
        public Func<string, Stream, Stream>? Wrap { get; init; }
    }

    // ------------------------------------------------------------------ ein Lauf

    /// <summary>Gelesenes, das noch nicht im Speicher steht.</summary>
    private sealed class Pending
    {
        public List<(string Source, CatalogFileState State)> Files { get; } = [];
        public List<(string SessionId, string? Cwd)> Sessions { get; } = [];
        public List<StatsAnswerRow> Answers { get; } = [];
        public List<StatsToolUseRow> Uses { get; } = [];
        public List<StatsToolResult> Results { get; } = [];
        public List<StatsAgentFile> AgentFiles { get; } = [];
        public List<(string ToolUseId, string AgentType)> AgentCalls { get; } = [];
        public List<HintRow> Hints { get; } = [];
        public List<HintStandRow> Stands { get; } = [];

        public bool IsEmpty => Files.Count == 0 && Sessions.Count == 0 && Answers.Count == 0 && Uses.Count == 0 && Results.Count == 0
            && AgentFiles.Count == 0 && AgentCalls.Count == 0 && Hints.Count == 0 && Stands.Count == 0;

        public StatsBatch Batch(string project) =>
            new(project, Files, Sessions, Answers, Uses, Results, AgentFiles, AgentCalls, Hints, Stands);

        public void Clear()
        {
            Files.Clear();
            Sessions.Clear();
            Answers.Clear();
            Uses.Clear();
            Results.Clear();
            AgentFiles.Clear();
            AgentCalls.Clear();
            Hints.Clear();
            Stands.Clear();
        }
    }

    /// <summary>Gelesene Bytes und neuer Stand einer Datei.</summary>
    private sealed record Outcome(long BytesRead, CatalogFileState State);

    private sealed class Run(StatsStore store, string projectDir, Action<CatalogProgress> progress, TimeSpan every, TimeZoneInfo zone,
        ScanProbe? probe, CancellationToken ct)
    {
        private readonly Pending _pending = new();
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly Dictionary<string, string> _calls = new(StringComparer.Ordinal);              // Agentenaufrufe dieses Laufs
        private readonly Dictionary<string, string> _agentFiles = new(StringComparer.OrdinalIgnoreCase); // gezählte Agentendateien → Art
        private TimeSpan _lastCommit;
        private int _failedCommits;
        private int _newAnswers;
        private bool _cancelled;

        public Pending Rows => _pending;
        public TimeZoneInfo Zone => zone;
        public CancellationToken Token => ct;

        public CatalogScanSummary Execute(string? projectsDir, IReadOnlyList<string> archiveFolders)
        {
            // Planung je Datei, Marken der Zips und Stand „versucht“ gemeinsam mit dem Artefakt-Verzeichnis
            var work = TranscriptFileScan.Plan(projectsDir, projectDir, archiveFolders, store.FileState, ct, probe?.ZipOpened,
                TranscriptOrder.CreatedOldestFirst);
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
                    bytes += outcome.BytesRead;
                    _pending.Files.Add((planned.Item.Key, outcome.State));
                    var extra = Math.Max(0, outcome.BytesRead - planned.Bytes);
                    total += extra;
                    done += planned.Bytes + extra;
                    if (ct.IsCancellationRequested)
                    {
                        _cancelled = true;   // die Datei kann mitten drin geendet haben; ihr Stand passt dazu
                        break;
                    }
                }
                if (_watch.Elapsed - _lastCommit >= every) TryCommit();
                progress(new CatalogProgress(done, total, _newAnswers));
            }

            if (!_cancelled) _pending.Files.AddRange(work.CleanMarks());
            var before = _newAnswers;
            if (_cancelled) CommitOrThrow();
            else
                while (!TryCommit())
                {
                    // TryCommit wirft nach MaxCommitAttempts Fehlschlägen in Folge
                }
            if (!_cancelled && plan.Count > 0 && _newAnswers != before) progress(new CatalogProgress(done, total, _newAnswers));
            return new CatalogScanSummary(files, _newAnswers, bytes, _cancelled);
        }

        // ---------------------------------------------------------- Lesen

        /// <summary>Liest eine Datei ab ihrem Startpunkt; Outcome null = nicht lesbar (übergangen), Damaged = ein Eintrag des Zips
        /// ließ sich nicht entpacken (Öffnen mit Anfang und Startpunkt: TranscriptFileScan.Open).</summary>
        private (Outcome? Outcome, bool Damaged) Read(TranscriptPlanned planned, TranscriptZipReader zips)
        {
            using var file = TranscriptFileScan.Open(planned, zips, probe?.Wrap, out var damaged);
            if (file is null) return (null, damaged);
            var item = planned.Item;
            // nichts Neues seit dem gemerkten Stand (eine wartende Befehlszeile darf dann verfallen, Kopf)
            var quiet = planned.Own is { } own && own.Length == file.Length && own.MTimeTicks == item.MTimeTicks;
            var (agentType, counted) = item.IsAgent ? AgentTypeOf(item, zips) : ("", false);
            var count = new FileCount(this, item, agentType, counted);
            var (resume, bytesRead) = count.Read(file.Stream, file.From, quiet);
            return (new Outcome(bytesRead, file.State(resume, bytesRead)), false);
        }

        // ---------------------------------------------------------- Agenten

        /// <summary>Art einer Agentendatei (Regeln im Kopf); <c>Counted</c> = schon gezählt, kein neuer Lauf.</summary>
        private (string Type, bool Counted) AgentTypeOf(TranscriptItem item, TranscriptZipReader zips)
        {
            var key = item.InheritKey;
            if (_agentFiles.TryGetValue(key, out var known)) return (known, true);
            if (store.AgentTypeOf(projectDir, key) is { } stored)
            {
                _agentFiles[key] = stored;
                return (stored, true);
            }
            var meta = ReadMeta(item, zips);
            if (meta?.AgentType is { } fromMeta) return (fromMeta, false);
            if (meta?.ToolUseId is { } call)
            {
                if (_calls.TryGetValue(call, out var fromRun) && fromRun.Length > 0) return (fromRun, false);
                if (store.AgentCallType(projectDir, call) is { Length: > 0 } fromStore) return (fromStore, false);
            }
            return ("", false);
        }

        /// <summary>Die Meta-Datei neben einem Agentenprotokoll (bzw. ihr Eintrag im Zip); fehlend, zu groß oder nicht lesbar →
        /// null.</summary>
        private static AgentMeta? ReadMeta(TranscriptItem item, TranscriptZipReader zips)
        {
            if (item.MetaPath is not { } path) return null;
            try
            {
                using var stream = item.Origin == TranscriptOrigin.Zip
                    ? item.MetaEntry is { } entry ? zips.Open(path, entry) : null
                    : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
                if (stream is null) return null;
                var buffer = new byte[MaxMetaBytes + 1];
                var total = 0;
                int read;
                while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
                return total > MaxMetaBytes ? null : AgentMeta.Parse(Utf8.GetString(buffer, 0, total));
            }
            catch (Exception e) when (TranscriptSources.IsReadError(e))
            {
                return null;
            }
        }

        /// <summary>Ein Agentenaufruf aus einem Hauptprotokoll: die erste Art gilt, nur '' wird nachgetragen (wie der Speicher).</summary>
        public void AddCall(string id, string type)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (_calls.TryGetValue(id, out var known) && (known.Length > 0 || type.Length == 0)) return;
            _calls[id] = type;
            _pending.AgentCalls.Add((id, type));
        }

        /// <summary>Der Lauf einer Agentendatei, gezählt bei ihrer ersten Antwort.</summary>
        public void AddAgentFile(string key, string sessionId, DateOnly day, string type)
        {
            if (!_agentFiles.TryAdd(key, type)) return;
            _pending.AgentFiles.Add(new StatsAgentFile(key, sessionId, day, type));
        }

        // ---------------------------------------------------------- Hinweise

        /// <summary>Ein schon gespeicherter Aufruf des Projekts, wenn der Dateilauf ihn nicht gesehen hat; null = unbekannt.</summary>
        public (string Kind, string Key, string? File)? UseOf(string toolUseId) => store.UseOf(projectDir, toolUseId);

        // ---------------------------------------------------------- Schreiben

        /// <summary>Schreibt das Gelesene; false = Datei belegt, das Stück bleibt für den nächsten Versuch. Wirft beim
        /// MaxCommitAttempts-ten Fehlschlag in Folge und bei jedem anderen Fehler.</summary>
        private bool TryCommit()
        {
            if (_pending.IsEmpty) return true;
            try
            {
                _newAnswers += store.Commit(_pending.Batch(projectDir)).NewAnswers;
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
            _newAnswers += store.Commit(_pending.Batch(projectDir)).NewAnswers;
            _pending.Clear();
        }
    }

    private static bool IsBusy(SqliteException e) => (e.SqliteErrorCode & 0xFF) is SqliteBusy or SqliteLocked;
}
