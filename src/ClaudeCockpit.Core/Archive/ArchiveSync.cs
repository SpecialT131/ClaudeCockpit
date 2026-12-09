// ArchiveSync.cs – Übernahme der Protokolle ins Archiv (inkrementell, Quelle nur lesen)
// Zweck: Je Sitzung <projekte>\<projektordner>\<id>.jsonl und der Ordner <id>\ mit allem darunter gehen an den
//        Ablageort der Sitzung nach <ort>\sessions\<projektordner>\….
//        Ohne cwd wartet eine Sitzung, solange ihr Hauptprotokoll in den letzten 10 min geändert wurde und es neben dem
//        Standardort Orte je Projekt gibt; danach geht sie an den Standardort. Eine Datei wird nur
//        übersprungen, wenn Länge und Änderungszeit der Quelle und die Länge der Kopie zum Eintrag in archive.db passen. Das Kopieren selbst (Zuwachs, frühere Fassungen, .cockpit-part) steht in ArchiveCopy.
//        Je Ort: Platzurteil vor dem Ort und vor jeder Datei mit ihrer erwarteten Größe, Sperre (ArchiveLock; belegt → Busy), Fehler an Ordner, Sperre oder Datenbank →
//        Unreachable; Lesefehler einer Quelle und gesperrte Zieldateien überspringen nur die Datei. Verwaiste .cockpit-part löscht der erste Lauf je Ort und Instanz. Run wirft nur bei Abbruch
//        (OperationCanceledException). Ein Ort in Claudes Ordner (Elternordner von projects) gilt als nicht
//        erreichbar. Keine Inhalte aus Claudes Daten in Meldungen. Gepackte Dateien kommen erst
//        zurück, wenn sich ihre Quelle ändert – gleich an welchem der Orte sie gepackt wurden. Die Sperre
//        holt AcquireLock.
//        ExtraPackedFolders zählen für Gepacktes mit; fremde Datenbanken nur mit
//        Mode=ReadOnly.
// Stand: 2026-11-06
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Ergebnis eines Laufs. <see cref="Changed"/>: je Ort die relativen Pfade (unter <c>sessions\</c>) der
/// Dateien, die neu sind, gewachsen sind oder ersetzt wurden, dazu die Namen neuer früherer Fassungen. Die Listen der
/// Orte enthalten die Ordner so, wie <see cref="ArchiveLocations.Folders"/> sie nennt. <see cref="SkippedFiles"/>:
/// Dateien, die wegen eines Lesefehlers der Quelle oder einer gesperrten Kopie in diesem Lauf ausgelassen wurden.</summary>
public sealed record SyncReport(int FilesCopied, long BytesCopied, int NewVersions,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Changed, IReadOnlyList<string> Low,
    IReadOnlyList<string> Paused, IReadOnlyList<string> Busy, IReadOnlyList<string> Unreachable,
    int SessionsWithoutFolder, int SkippedFiles);

/// <summary>Fortschritt: <see cref="Scan"/> zählt Sitzungen (Zuordnung zum Ort), <see cref="Copy"/> Bytes.</summary>
public sealed record ArchiveProgress(string Phase, long Done, long Total)
{
    public const string Scan = "scan";
    public const string Copy = "copy";
}

public sealed class ArchiveSync
{
    public const int CompareBytes = 4096;
    public const int CwdLineLimit = 200;
    public const string PartSuffix = ".cockpit-part";
    public const string VersionMarker = ".fassung-";

    /// <summary>Ruhezeit: Erst danach gilt eine halbe letzte Zeile als fertig und eine Sitzung ohne cwd als
    /// Sitzung des Standardorts.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(10);

    private const int ScanReportEvery = 50;

    private static readonly EnumerationOptions TopLevel = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    // Unter einer Sitzung keine Verknüpfungen (Junctions, Symlinks): keine Schleifen, nichts außerhalb der Quelle.
    private static readonly EnumerationOptions Below = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private readonly string _projectsDir;
    private readonly string _claudeRoot;
    private readonly ArchiveLocations _locations;
    private readonly Func<string, long?> _freeBytes;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _cwds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _cleaned = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="projectsDir">Claudes Ordner <c>projects</c> (<see cref="ClaudeHome.ProjectsDir"/>).</param>
    /// <param name="freeBytes">Freier Platz auf dem Laufwerk eines Orts, <c>null</c> = unbekannt (hält nicht an).</param>
    public ArchiveSync(string projectsDir, ArchiveLocations locations, Func<string, long?> freeBytes, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectsDir);
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(freeBytes);
        ArgumentNullException.ThrowIfNull(time);
        _projectsDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectsDir));
        _claudeRoot = ClaudeHome.RootOf(_projectsDir);
        _locations = locations;
        _freeBytes = freeBytes;
        _time = time;
    }

    /// <summary>Sperre eines Orts für einen Lauf; <c>null</c> = belegt (der Ort kommt in <see cref="SyncReport.Busy"/>).
    /// Standard: <see cref="ArchiveLock.TryAcquire"/>. Der Archivdienst hält die Sperren seiner Orte selbst und
    /// gibt hier einen Griff ohne Wirkung zurück; der Lauf gibt jeden Griff am Ende frei (Dispose).</summary>
    public Func<string, IDisposable?> AcquireLock { get; init; } = static folder => ArchiveLock.TryAcquire(folder);

    /// <summary>Weitere Orte, deren gepackte Dateien zählen: Dort
    /// wird nichts geschrieben, aber Gepacktes kommt auch nicht an einem neuen Ort zurück.</summary>
    public IReadOnlyList<string> ExtraPackedFolders { get; init; } = [];

    /// <summary>Ein Lauf über alle Sitzungen und Orte. Gleichzeitige Aufrufe derselben Instanz warten aufeinander.
    /// Wirft nur <see cref="OperationCanceledException"/>; bis dahin fertige Dateien bleiben gültig.</summary>
    public SyncReport Run(CancellationToken ct, IProgress<ArchiveProgress>? progress = null)
    {
        lock (_gate)
        {
            var run = new RunState(progress);
            var groups = Group(FindSessions(), run, ct);
            var packed = ReadPacked();
            var open = new List<Target>();
            try
            {
                foreach (var folder in _locations.Folders)
                {
                    ct.ThrowIfCancellationRequested();
                    var target = Prepare(folder, groups.GetValueOrDefault(folder) ?? [], packed, run, ct);
                    if (target is not null) open.Add(target);
                }
                run.Total = open.Sum(t => t.Jobs.Sum(s => s.Sum(f => f.Estimate)));
                foreach (var target in open) CopyAll(target, run, ct);
            }
            finally
            {
                foreach (var target in open) target.Dispose();
            }
            return run.ToReport();
        }
    }

    /// <summary>Das erste nicht leere <c>cwd</c> der ersten 200 Zeilen eines Hauptprotokolls; <c>null</c>, wenn keins
    /// da ist oder die Datei sich nicht lesen lässt. Zeilen, die kein JSON sind, zählen mit und werden übergangen.</summary>
    public static string? ReadCwd(string mainTranscript)
    {
        try
        {
            using var stream = new FileStream(mainTranscript, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true);
            for (var i = 0; i < CwdLineLimit; i++)
            {
                var line = reader.ReadLine();
                if (line is null) break;
                if (!line.Contains("\"cwd\"", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object
                        && doc.RootElement.TryGetProperty("cwd", out var cwd)
                        && cwd.ValueKind == JsonValueKind.String
                        && cwd.GetString() is { Length: > 0 } value)
                        return value;
                }
                catch (JsonException)
                {
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
        return null;
    }

    // ── Quelle ──────────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Session(string Main, string Folder);

    private List<Session> FindSessions()
    {
        var sessions = new List<Session>();
        try
        {
            if (!Directory.Exists(_projectsDir)) return sessions;
            foreach (var project in Directory.EnumerateDirectories(_projectsDir, "*", TopLevel).ToList())
            {
                List<string> mains;
                try
                {
                    mains = Directory.EnumerateFiles(project, "*", TopLevel)
                        .Where(IsLog)
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                foreach (var main in mains)
                    sessions.Add(new Session(main, Path.Combine(project, Path.GetFileNameWithoutExtension(main))));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return sessions;
    }

    private Dictionary<string, List<Session>> Group(List<Session> sessions, RunState run, CancellationToken ct)
    {
        var groups = new Dictionary<string, List<Session>>(StringComparer.OrdinalIgnoreCase);
        // Zurückstellen lohnt nur, wenn eine Sitzung ohne cwd an einem anderen Ort landen könnte als mit.
        var mayDefer = _locations.FolderFor(null) is not null && _locations.Folders.Count > 1;
        var recentAfter = _time.GetUtcNow().UtcTicks - SettleTime.Ticks;
        for (var i = 0; i < sessions.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var session = sessions[i];
            if (!_locations.HasAny) run.WithoutFolder++;
            else
            {
                var cwd = CwdOf(session.Main);
                var deferred = cwd is null && mayDefer && ModifiedTicks(session.Main) > recentAfter;
                var folder = deferred ? null : _locations.FolderFor(cwd);
                if (folder is not null)
                {
                    if (!groups.TryGetValue(folder, out var list)) groups[folder] = list = [];
                    list.Add(session);
                }
                else if (!deferred) run.WithoutFolder++;
            }
            if ((i + 1) % ScanReportEvery == 0 || i + 1 == sessions.Count)
                run.Progress?.Report(new ArchiveProgress(ArchiveProgress.Scan, i + 1, sessions.Count));
        }
        return groups;
    }

    // Nur gefundene cwd bleiben im Speicher; eine Sitzung ohne cwd wird im nächsten Lauf neu gelesen.
    private string? CwdOf(string main)
    {
        if (_cwds.TryGetValue(main, out var known)) return known;
        var cwd = ReadCwd(main);
        if (cwd is not null) _cwds[main] = cwd;
        return cwd;
    }

    private static long ModifiedTicks(string path)
    {
        try
        {
            return File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }

    private static IEnumerable<string> SourceFiles(Session session)
    {
        yield return session.Main;
        List<string> below;
        try
        {
            below = Directory.Exists(session.Folder)
                ? Directory.EnumerateFiles(session.Folder, "*", Below).Order(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            below = [];
        }
        foreach (var file in below) yield return file;
    }

    private static bool IsLog(string path) => path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);

    // ── Orte ────────────────────────────────────────────────────────────────────────────────────────────────

    private sealed class Target(string folder, IDisposable gate, ArchiveStore store, List<List<ArchiveFileJob>> jobs)
        : IDisposable
    {
        public string Folder { get; } = folder;
        public ArchiveStore Store { get; } = store;
        public List<List<ArchiveFileJob>> Jobs { get; } = jobs;

        public void Dispose()
        {
            try
            {
                Store.Dispose();
            }
            finally
            {
                gate.Dispose();   // die Sperre immer freigeben
            }
        }
    }

    private Target? Prepare(string folder, List<Session> sessions, HashSet<(string Rel, long Mtime, long SourceLength)> packed,
        RunState run, CancellationToken ct)
    {
        if (IsInsideClaude(folder))   // zuerst: ein Ort in Claudes Ordner ist unerreichbar, gleich wie viel Platz da ist
        {
            run.Unreachable.Add(folder);
            return null;
        }
        var space = Judge(folder, 0);
        if (space == ArchiveSpaceState.Paused)
        {
            run.Paused.Add(folder);
            return null;
        }
        if (space == ArchiveSpaceState.Low) run.Low.Add(folder);

        IDisposable? gate = null;
        ArchiveStore? store = null;
        try
        {
            gate = AcquireLock(folder);
            if (gate is null)
            {
                run.Busy.Add(folder);
                return null;
            }
            store = ArchiveStore.Open(folder);
            if (!_cleaned.Contains(folder))
            {
                DeleteOrphans(store.SessionsRoot);
                _cleaned.Add(folder);
            }
            var jobs = Plan(store, sessions, packed, run, ct);
            return new Target(folder, gate, store, jobs);
        }
        catch (Exception e) when (IsLocationError(e))
        {
            store?.Dispose();
            gate?.Dispose();
            run.Unreachable.Add(folder);
            return null;
        }
        catch
        {
            store?.Dispose();
            gate?.Dispose();
            throw;
        }
    }

    // Platzurteil nach dem Schreiben von reserve Bytes; null = Platz unbekannt.
    private ArchiveSpaceState? Judge(string folder, long reserve)
    {
        long? free;
        try
        {
            free = _freeBytes(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                      or System.Security.SecurityException)
        {
            free = null;
        }
        return free is { } bytes ? ArchiveSpace.Judge(bytes - reserve) : null;
    }

    private bool IsInsideClaude(string folder) => ClaudeHome.Contains(_claudeRoot, folder);

    // Fehler an Ordner, Sperre oder Datenbank; Programmierfehler (InvalidOperationException, ArgumentException …)
    // fallen dagegen auf. EnsureSchema meldet einen fehlenden WAL-Modus als IOException.
    private static bool IsLocationError(Exception e) =>
        e is IOException or UnauthorizedAccessException or SqliteException or System.Security.SecurityException;

    private static void DeleteOrphans(string sessionsRoot)
    {
        if (!Directory.Exists(sessionsRoot)) return;
        foreach (var part in Directory.EnumerateFiles(sessionsRoot, "*" + PartSuffix, Below).ToList())
        {
            if (!part.EndsWith(PartSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                File.Delete(part);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // Was zu tun ist: Länge und Änderungszeit der Quelle gegen den Eintrag in archive.db und die Länge der Kopie. Ein
    // .jsonl, dessen Kopie kürzer ist als die Quelle beim letzten Lauf (halbe letzte Zeile), kommt immer wieder dran,
    // bis die Ruhezeit um ist. Gepackte Dateien (Tabelle packed, ArchivePacker) bleiben draußen, solange Länge und
    // Änderungszeit der Quelle gleich sind; setzt Claude die Sitzung fort, kommt die Datei neu ins laufende Archiv.
    private List<List<ArchiveFileJob>> Plan(ArchiveStore store, List<Session> sessions,
        HashSet<(string Rel, long Mtime, long SourceLength)> packed, RunState run, CancellationToken ct)
    {
        var known = new Dictionary<string, (long Size, long Mtime, long SourceLength)>(StringComparer.Ordinal);
        using (var cmd = store.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT rel, size, mtime, srclen FROM files;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                known[reader.GetString(0)] = (Int(reader, 1), Int(reader, 2), Int(reader, 3));
        }

        var jobs = new List<List<ArchiveFileJob>>();
        foreach (var session in sessions)
        {
            ct.ThrowIfCancellationRequested();
            var files = new List<ArchiveFileJob>();
            foreach (var source in SourceFiles(session))
            {
                long length, mtime;
                try
                {
                    var info = new FileInfo(source);
                    if (!info.Exists) continue;
                    length = info.Length;
                    mtime = info.LastWriteTimeUtc.Ticks;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException)
                {
                    run.Skipped++;
                    continue;
                }
                var rel = Path.GetRelativePath(_projectsDir, source);
                var dest = Path.Combine(store.SessionsRoot, rel);
                var isLog = IsLog(source);
                var hasRecord = known.TryGetValue(rel, out var record);
                if (!hasRecord && packed.Contains((rel, mtime, length)))
                    continue;
                if (hasRecord && record.Mtime == mtime && record.SourceLength == length
                    && (!isLog || record.Size >= record.SourceLength) && ArchiveCopy.LengthOf(dest) == record.Size)
                    continue;
                var estimate = hasRecord && isLog && record.Size >= 0 && length >= record.Size ? length - record.Size : length;
                files.Add(new ArchiveFileJob(source, rel, dest, isLog, length, mtime, estimate));
            }
            if (files.Count > 0) jobs.Add(files);
        }
        return jobs;
    }

    private static long Int(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? -1 : reader.GetInt64(column);

    // Gepackte Dateien aller Orte: Bekommt eine Sitzung einen anderen Ort, ohne dass verschoben wurde (etwa
    // ein Projekt mit eigenem Ort), kennt der neue Ort ihre packed-Zeilen nicht – sie käme sonst dort zurück. Nur
    // vorhandene Datenbanken, nur lesend (query_only), ohne Sperre (WAL: Leser stören den Schreiber nicht); fehlt die
    // Tabelle oder lässt sich die Datei nicht lesen, zählt dieser Ort nicht. Ohne Wert (NULL) passt keine Quelle.
    private HashSet<(string Rel, long Mtime, long SourceLength)> ReadPacked()
    {
        var packed = new HashSet<(string Rel, long Mtime, long SourceLength)>();
        foreach (var folder in _locations.Folders.Concat(ExtraPackedFolders).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var db = Path.Combine(folder, ArchiveStore.DatabaseFileName);
            if (IsInsideClaude(folder) || !File.Exists(db)) continue;
            try
            {
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = db,
                    Mode = SqliteOpenMode.ReadOnly,
                    Pooling = false,
                }.ToString());
                connection.Open();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT rel, mtime, srclen FROM packed;";
                using var reader = cmd.ExecuteReader();
                while (reader.Read()) packed.Add((reader.GetString(0), Int(reader, 1), Int(reader, 2)));
            }
            catch (Exception e) when (IsLocationError(e))
            {
            }
        }
        return packed;
    }

    // ── Kopieren ────────────────────────────────────────────────────────────────────────────────────────────

    private void CopyAll(Target target, RunState run, CancellationToken ct)
    {
        var copy = new ArchiveCopy(target.Store.SessionsRoot, _time, run.Advance, rel =>
        {
            run.NewVersions++;
            run.Mark(target.Folder, rel);
        });
        try
        {
            foreach (var session in target.Jobs)
            {
                ct.ThrowIfCancellationRequested();
                if (CopySession(target, copy, session, run, ct)) continue;
                Pause(run, target.Folder);
                return;
            }
        }
        catch (Exception e) when (ArchiveCopy.IsDiskFull(e))
        {
            Pause(run, target.Folder);
        }
        catch (Exception e) when (IsLocationError(e))
        {
            run.Unreachable.Add(target.Folder);
        }
    }

    // Eine Transaktion je Sitzung; auch beim Abbruch werden die Einträge der fertigen Dateien festgeschrieben.
    // false = Platz reicht nicht für die nächste Datei (Ort anhalten).
    private bool CopySession(Target target, ArchiveCopy copy, List<ArchiveFileJob> files, RunState run, CancellationToken ct)
    {
        using var tx = target.Store.Connection.BeginTransaction();
        try
        {
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var space = Judge(target.Folder, file.Estimate);
                if (space == ArchiveSpaceState.Paused) return false;
                if (space == ArchiveSpaceState.Low && !run.Low.Contains(target.Folder)) run.Low.Add(target.Folder);
                try
                {
                    if (copy.Copy(tx, file, ct) is { } bytes) run.Copied(target.Folder, file.Rel, bytes);
                }
                catch (Exception e) when (e is ArchiveSourceException or ArchiveTargetFileException)
                {
                    run.Skipped++;   // nur diese Datei; der nächste Lauf versucht es wieder
                }
            }
            return true;
        }
        finally
        {
            tx.Commit();
        }
    }

    private static void Pause(RunState run, string folder)
    {
        run.Low.Remove(folder);
        if (!run.Paused.Contains(folder)) run.Paused.Add(folder);
    }

    private sealed class RunState(IProgress<ArchiveProgress>? progress)
    {
        public IProgress<ArchiveProgress>? Progress { get; } = progress;
        public int Files { get; private set; }
        public long Bytes { get; private set; }
        public int NewVersions { get; set; }
        public int WithoutFolder { get; set; }
        public int Skipped { get; set; }
        public long Done { get; private set; }
        public long Total { get; set; }
        public List<string> Low { get; } = [];
        public List<string> Paused { get; } = [];
        public List<string> Busy { get; } = [];
        public List<string> Unreachable { get; } = [];
        private readonly Dictionary<string, List<string>> _changed = new(StringComparer.OrdinalIgnoreCase);

        public void Advance(long bytes)
        {
            Done += bytes;
            Progress?.Report(new ArchiveProgress(ArchiveProgress.Copy, Done, Math.Max(Total, Done)));
        }

        public void Copied(string folder, string rel, long bytes)
        {
            Files++;
            Bytes += bytes;
            Mark(folder, rel);
        }

        public void Mark(string folder, string rel)
        {
            if (!_changed.TryGetValue(folder, out var list)) _changed[folder] = list = [];
            if (!list.Contains(rel, StringComparer.Ordinal)) list.Add(rel);
        }

        public SyncReport ToReport() => new(Files, Bytes, NewVersions,
            _changed.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value.AsReadOnly(), StringComparer.OrdinalIgnoreCase),
            Low.AsReadOnly(), Paused.AsReadOnly(), Busy.AsReadOnly(), Unreachable.AsReadOnly(), WithoutFolder, Skipped);
    }
}
