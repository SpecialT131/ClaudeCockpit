// ArchivePacker.cs – Zeiträume packen und gepackte Archive öffnen
// Zweck: ArchivePacker nimmt die Sitzungen eines Zeitraums aus dem laufenden Archiv eines Ablageorts in eine Zip-Datei
//        unter <ort>\gepackt\: Eine Sitzung gehört zum Tag (Ortszeit) ihrer letzten Zeile (sessions.last des Index);
//        gepackt wird nur, was vor heute endet, gerade nicht läuft, Rohkopien hat und fertig übernommen und indiziert
//        ist – Pack prüft das je Sitzung neu. Name archiv-<von>_<bis>.zip, bei Kollision -2, -3 …;
//        Schreiben nach <name>.zip.part (CompressionLevel.Optimal), mit SHA-256 je Rohkopie, zurücklesen und jeden
//        Eintrag prüfen, dann umbenennen; erst danach fallen Rohkopien (samt früheren Fassungen, tool-results und halben
//        Kopien) und Index-Zeilen weg (ArchiveIndex.RemoveSessions). Jede gepackte Datei steht danach in packed (mit
//        Länge und Änderungszeit der Quelle aus files): Die nächste Übernahme holt sie nicht zurück, solange Claudes Datei
//        unverändert ist, und ein Neuaufbau des Index übergeht gepackte Sitzungen (PackedStems). Abbruch und Fehler vor
//        dem Umbenennen ändern nichts. verweigert, wenn weniger frei ist als Datenbank plus Pause-Reserve (VACUUM
//        schreibt eine Kopie); vor jeder Datei hält das Schreiben an, wenn das Zip den Platz unter die Pause-Reserve
//        drückte (SpaceError).
//        Wiederanlauf: übrige *.zip.part
//        löschen, liegen gebliebene Rohkopien gepackter Sitzungen löschen (packed.removed = 0; nicht bei fortgesetzten
//        Sitzungen mit files-Zeilen) und gepackte Sitzungen, die noch im Index stehen, entfernen. Nicht löschbare Reste
//        zählt PackResult.Leftovers.
//        PackedArchive öffnet ein Zip nur lesend (ZipSource) mit dem Index <zip>.index.db daneben; fehlt er oder ist
//        er unvollständig, ist Index.Completeness < 1, und der Aufrufer baut ihn mit Index.Rebuild (Fortschritt). Ein Zip
//        in Claudes Ordner lehnt es ab. OpenReadOnly: nur lesend, wenn ein
//        anderes Cockpit den Index baut.
//        Vorbedingung: Der Aufrufer hält archive.lock des Ortes und ruft Packen nicht neben Index.Update auf.
//        Rohkopien nur mit FileAccess.Read und FileShare.ReadWrite | FileShare.Delete; Puffer 80 KiB, nichts parallel.
// Stand: 2026-12-07
using System.Globalization;
using ClaudeCockpit.Core.Texts;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Vorschau eines Zeitraums: Sitzungen (Kennungen, nach dem Tag der letzten Zeile), Größe der Rohkopien, Schätzung
/// des Zips und – wenn Packen nicht geht – der Grund für die Anzeige.</summary>
public sealed record PackPreview(DateOnly From, DateOnly To, IReadOnlyList<string> Sessions, long Bytes, long EstimatedZipBytes,
    ArchiveRefusal? Refusal);

/// <summary>Ergebnis: Zip-Datei (leer, wenn keine Sitzung mehr zu packen war; bei <see cref="Cancelled"/> der vorgesehene,
/// nicht angelegte Pfad), Zahl der Sitzungen, Größe, und wie viele Rohkopien gepackter Sitzungen sich nicht löschen ließen
/// (sie bleiben liegen, bis ein späteres <see cref="ArchivePacker.Recover"/> sie entfernt).</summary>
public sealed record PackResult(string ZipPath, int Sessions, long ZipBytes, bool Cancelled, int Leftovers);

public sealed class ArchivePacker
{
    public const string PackedFolderName = "gepackt";

    /// <summary>Phasen des Fortschritts: Schreiben und Prüfen zählen Bytes, Aufräumen 0 bzw. 1 von 1.</summary>
    public const string PackPhase = "pack";
    public const string VerifyPhase = "verify";
    public const string CleanupPhase = "cleanup";

    public static string FutureRefusal => ArchiveTexts.Current.FutureRefusal;
    public static string EmptyRefusal => ArchiveTexts.Current.EmptyRefusal;

    /// <summary>Meldung der <see cref="IOException"/>, wenn der Platz beim Schreiben unter die Pause-Reserve fiele.</summary>
    public static string SpaceError => ArchiveTexts.Current.SpaceError;

    /// <summary>Zip ≈ 32 % der Rohkopien.</summary>
    internal const int ZipPercent = 32;

    internal const string PartSuffix = ".part";
    private const int BufferBytes = 81920;

    private readonly ArchiveStore _store;
    private readonly ArchiveIndex _index;
    private readonly Func<string, long?> _freeBytes;

    /// <param name="freeBytes">Freier Platz auf dem Laufwerk des Ortes, <c>null</c> = unbekannt (kein Halt).</param>
    public ArchivePacker(ArchiveStore store, ArchiveIndex index, Func<string, long?> freeBytes)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _index = index ?? throw new ArgumentNullException(nameof(index));
        _freeBytes = freeBytes ?? throw new ArgumentNullException(nameof(freeBytes));
    }

    /// <summary><c>&lt;ort&gt;\gepackt</c>.</summary>
    public string PackedFolder => Path.Combine(_store.Folder, PackedFolderName);

    /// <summary>Nur für Tests: nach „marked“ (packed geschrieben) und „deleted“ (Rohkopien gelöscht) aufgerufen; eine
    /// Ausnahme daraus stellt einen Absturz an dieser Stelle nach.</summary>
    internal Action<string>? StepHook { get; set; }

    public PackPreview Preview(DateOnly from, DateOnly to, DateOnly today, IReadOnlySet<string> runningSessions)
    {
        ArgumentNullException.ThrowIfNull(runningSessions);
        if (to >= today) return new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Future));
        var packed = PackedStems(_store.Connection);
        var sessions = new List<string>();
        var bytes = 0L;
        foreach (var (id, stem) in Candidates(from, to))
        {
            if (Eligible(id, stem, runningSessions, packed) is not { } files) continue;
            sessions.Add(id);
            foreach (var rel in files) bytes += Length(rel);
        }
        if (sessions.Count == 0) return new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Empty));
        ArchiveRefusal? refusal = null;
        var db = _store.DatabaseBytes;
        if (_freeBytes(_store.Folder) is { } free && !ArchiveSpace.EnoughForPack(db, free))
            refusal = ArchiveRefusals.Of(ArchiveRefusalCode.IndexSpace, db + ArchiveSpace.PauseBytes);
        return new PackPreview(from, to, sessions, bytes, bytes * ZipPercent / 100, refusal);
    }

    /// <summary>Packt die Sitzungen der Vorschau, die jetzt noch zu packen sind. Vorher
    /// <see cref="Recover"/>. Bleibt keine Sitzung, entsteht kein Zip (<see cref="PackResult.ZipPath"/> leer). Abbruch
    /// vor dem Umbenennen → <see cref="PackResult.Cancelled"/>, nichts verändert; danach läuft es zu Ende. Wirft
    /// <see cref="ArgumentException"/> bei einer Vorschau mit <see cref="PackPreview.Refusal"/>, E/A-Ausnahmen und
    /// <see cref="InvalidDataException"/> (Prüfung misslungen; .part gelöscht, nichts verändert) und
    /// <see cref="SqliteException"/> aus dem Aufräumen (Recover holt den Rest beim nächsten Mal nach). Vorbedingung:
    /// archive.lock.</summary>
    public PackResult Pack(PackPreview preview, IReadOnlySet<string> runningSessions, CancellationToken ct,
        IProgress<ArchiveProgress>? p = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(runningSessions);
        if (preview.Refusal is not null || preview.Sessions.Count == 0)
            throw new ArgumentException("Diese Vorschau erlaubt kein Packen.", nameof(preview));
        if (ct.IsCancellationRequested) return new PackResult(string.Empty, 0, 0, true, 0);
        var leftovers = Recover();
        var packed = PackedStems(_store.Connection);
        var stems = new List<(string Id, string Stem)>();
        var files = new List<PackFile>();
        foreach (var id in preview.Sessions)
        {
            if (StemOf(id) is not { } stem || Eligible(id, stem, runningSessions, packed) is not { } rels) continue;
            stems.Add((id, stem));
            foreach (var rel in rels)
            {
                var info = new FileInfo(Raw(rel));
                files.Add(new PackFile(rel, info.Length, info.LastWriteTimeUtc));
            }
        }
        if (stems.Count == 0) return new PackResult(string.Empty, 0, 0, false, leftovers);
        var total = files.Sum(f => f.Length);
        Directory.CreateDirectory(PackedFolder);
        var zipPath = FreeName(preview.From, preview.To);
        var part = zipPath + PartSuffix;
        try
        {
            ct.ThrowIfCancellationRequested();
            Write(part, files, total, ct, p);
            Verify(part, files, total, ct, p);
            foreach (var f in files)
                if (Changed(f)) throw new IOException("Eine Rohkopie hat sich beim Packen geändert."); // de: Protokoll
            ct.ThrowIfCancellationRequested();
            File.Move(part, zipPath, overwrite: false);
        }
        catch (OperationCanceledException)
        {
            TryDelete(part);
            return new PackResult(zipPath, 0, 0, true, leftovers);
        }
        catch
        {
            TryDelete(part);
            throw;
        }

        // Ab hier gilt das Zip.
        p?.Report(new ArchiveProgress(CleanupPhase, 0, 1));
        MarkPacked(files, Path.GetFileName(zipPath));
        StepHook?.Invoke("marked");
        var removed = new List<string>();
        foreach (var f in files)
            if (TryDelete(Raw(f.Rel))) removed.Add(f.Rel);
            else leftovers++;
        foreach (var (_, stem) in stems) RemoveSessionFolder(Raw(stem));
        MarkRemoved(removed);
        StepHook?.Invoke("deleted");
        _index.RemoveSessions(stems.Select(s => s.Id).ToList());
        p?.Report(new ArchiveProgress(CleanupPhase, 1, 1));
        return new PackResult(zipPath, stems.Count, new FileInfo(zipPath).Length, false, leftovers);
    }

    /// <summary>Wiederanlauf nach einem Absturz oder nicht löschbaren Resten: übrige <c>*.zip.part</c> in
    /// <c>gepackt</c> löschen, Rohkopien gepackter Sitzungen löschen, die noch liegen (nicht bei fortgesetzten Sitzungen,
    /// deren Dateien wieder in files stehen), und gepackte Sitzungen, die noch im Index stehen, daraus entfernen.
    /// Idempotent; Ergebnis = Zahl der Rohkopien, die sich weiter nicht löschen lassen. Wirft
    /// <see cref="SqliteException"/>. Vorbedingung: archive.lock.</summary>
    public int Recover()
    {
        if (Directory.Exists(PackedFolder))
        {
            try
            {
                foreach (var part in Directory.EnumerateFiles(PackedFolder, "*.zip" + PartSuffix)) TryDelete(part);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        var db = _store.Connection;
        var withFiles = FileStems(db);
        var pending = new List<string>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT rel FROM packed WHERE coalesce(removed, 0) = 0;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) pending.Add(r.GetString(0));
        }
        var leftovers = 0;
        var removed = new List<string>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in pending)
        {
            if (ArchiveIndex.StemOf(rel) is not { } stem || withFiles.Contains(stem)) continue;
            folders.Add(stem);
            if (!File.Exists(Raw(rel)) || TryDelete(Raw(rel))) removed.Add(rel);
            else leftovers++;
        }
        foreach (var stem in folders) RemoveSessionFolder(Raw(stem));
        MarkRemoved(removed);

        var packed = PackedStems(db);
        var stale = new List<string>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT id, stem FROM sessions WHERE stem IS NOT NULL;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (packed.Contains(r.GetString(1))) stale.Add(r.GetString(0));
        }
        if (stale.Count > 0) _index.RemoveSessions(stale);
        return leftovers;
    }

    /// <summary>Sitzungen (<c>&lt;projekt&gt;\&lt;sitzung&gt;</c>), deren Dateien gepackt sind und die keine Datei im
    /// laufenden Archiv haben (keine files-Zeile): Reste davon zählen nicht mehr zum laufenden Archiv.</summary>
    internal static HashSet<string> PackedStems(SqliteConnection db)
    {
        var withFiles = FileStems(db);
        var packed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT rel FROM packed;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (ArchiveIndex.StemOf(r.GetString(0)) is { } stem && !withFiles.Contains(stem)) packed.Add(stem);
        return packed;
    }

    private static HashSet<string> FileStems(SqliteConnection db)
    {
        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT rel FROM files;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (ArchiveIndex.StemOf(r.GetString(0)) is { } stem) stems.Add(stem);
        return stems;
    }

    // ── Auswahl ─────────────────────────────────────────────────────────────────────────────────────────────

    private List<(string Id, string Stem)> Candidates(DateOnly from, DateOnly to)
    {
        using var cmd = _store.Connection.CreateCommand();
        cmd.CommandText = "SELECT id, stem FROM sessions WHERE last IS NOT NULL AND stem IS NOT NULL AND last >= $lo AND last <= $hi " +
                          "ORDER BY last, id;";
        cmd.Parameters.AddWithValue("$lo", ArchiveIndex.DayStartMs(from));
        cmd.Parameters.AddWithValue("$hi", ArchiveIndex.DayStartMs(to.AddDays(1)) - 1);
        using var r = cmd.ExecuteReader();
        var list = new List<(string, string)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetString(1)));
        return list;
    }

    // Zu packen: läuft nicht, ist nicht schon gepackt (Reste nach einem Absturz), ist fertig übernommen und indiziert und
    // hat Rohkopien. Ergebnis: ihre Rohkopien, sonst null.
    private List<string>? Eligible(string id, string stem, IReadOnlySet<string> running, HashSet<string> packed)
    {
        if (running.Contains(id) || packed.Contains(stem) || !Settled(stem)) return null;
        var files = FilesOf(stem);
        return files.Count == 0 ? null : files;
    }

    // Fertig übernommen und indiziert: Sonst ist die letzte Zeile nicht sicher die, die der Index kennt (ein .jsonl
    // kürzer als die Quelle beim Planen, oder der Index hat eine Datei noch nicht ganz gelesen).
    private bool Settled(string stem)
    {
        using var cmd = _store.Connection.CreateCommand();
        cmd.CommandText = "SELECT f.rel, f.size, f.srclen, coalesce(i.seen, -1) FROM files f LEFT JOIN indexed i ON i.file = f.rel " +
                          "WHERE f.rel >= $lo AND f.rel < $hi;";
        cmd.Parameters.AddWithValue("$lo", stem);
        cmd.Parameters.AddWithValue("$hi", stem + char.MaxValue);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var rel = r.GetString(0);
            if (!BelongsTo(rel, stem)) continue;
            var size = r.IsDBNull(1) ? 0 : r.GetInt64(1);
            var log = rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);
            if (log && !r.IsDBNull(2) && size < r.GetInt64(2)) return false;
            if ((log || rel.Contains(@"\tool-results\", StringComparison.OrdinalIgnoreCase)) && r.GetInt64(3) < size) return false;
        }
        return true;
    }

    private string? StemOf(string id)
    {
        using var cmd = _store.Connection.CreateCommand();
        cmd.CommandText = "SELECT stem FROM sessions WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>Rohkopien einer Sitzung: <c>&lt;stem&gt;.jsonl</c>, frühere Fassungen und alles unter <c>&lt;stem&gt;\</c>,
    /// ohne halbe Kopien (DirectorySource).</summary>
    private List<string> FilesOf(string stem) =>
        new DirectorySource(_store.SessionsRoot).Files(stem).Where(rel => BelongsTo(rel, stem)).ToList();

    private static bool BelongsTo(string rel, string stem)
    {
        if (!rel.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) return false;
        var rest = rel.AsSpan(stem.Length);
        return rest.StartsWith("\\") || rest.Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
               || (rest.StartsWith(ArchiveSync.VersionMarker, StringComparison.OrdinalIgnoreCase)
                   && rest.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase));
    }

    // ── Schreiben und Prüfen ────────────────────────────────────────────────────────────────────────────────

    private sealed class PackFile(string rel, long length, DateTime mtimeUtc)
    {
        public string Rel { get; } = rel;
        public string Entry { get; } = rel.Replace('\\', '/');
        public long Length { get; } = length;
        public DateTime MtimeUtc { get; } = mtimeUtc;
        public byte[] Hash { get; set; } = [];
    }

    private void Write(string part, List<PackFile> files, long total, CancellationToken ct, IProgress<ArchiveProgress>? p)
    {
        var buffer = new byte[BufferBytes];
        var done = 0L;
        p?.Report(new ArchiveProgress(PackPhase, 0, total));
        using (var fs = new FileStream(part, FileMode.Create, FileAccess.ReadWrite, FileShare.None, BufferBytes))
        {
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var f in files)
                {
                    ct.ThrowIfCancellationRequested();
                    // Das Zip liegt auf demselben Laufwerk: nie unter die Pause-Reserve schreiben (wie die Übernahme).
                    if (_freeBytes(_store.Folder) is { } free && free - f.Length * ZipPercent / 100 < ArchiveSpace.PauseBytes)
                        throw new IOException(ArchiveTexts.Current.SpaceError);
                    var entry = zip.CreateEntry(f.Entry, CompressionLevel.Optimal);
                    if (f.MtimeUtc.Year is >= 1981 and <= 2106) entry.LastWriteTime = new DateTimeOffset(f.MtimeUtc).ToLocalTime();
                    using var input = new FileStream(Raw(f.Rel), FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
                    using var output = entry.Open();
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var length = 0L;
                    int n;
                    while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, n);
                        hash.AppendData(buffer, 0, n);
                        length += n;
                    }
                    if (length != f.Length) throw new IOException("Eine Rohkopie hat sich beim Packen geändert."); // de: Protokoll
                    f.Hash = hash.GetHashAndReset();
                    done += length;
                    p?.Report(new ArchiveProgress(PackPhase, done, total));
                }
            fs.Flush(flushToDisk: true);
        }
    }

    // Zurücklesen: jeder Eintrag da, gleich lang und mit derselben SHA-256 wie die Rohkopie beim Schreiben.
    private static void Verify(string part, List<PackFile> files, long total, CancellationToken ct, IProgress<ArchiveProgress>? p)
    {
        var buffer = new byte[BufferBytes];
        var done = 0L;
        p?.Report(new ArchiveProgress(VerifyPhase, 0, total));
        using var fs = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, BufferBytes);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
            if (!entries.TryAdd(e.FullName, e)) throw Mismatch();
        if (entries.Count != files.Count) throw Mismatch();
        foreach (var f in files)
        {
            ct.ThrowIfCancellationRequested();
            if (!entries.TryGetValue(f.Entry, out var entry) || entry.Length != f.Length) throw Mismatch();
            using var input = entry.Open();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var length = 0L;
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                hash.AppendData(buffer, 0, n);
                length += n;
            }
            if (length != f.Length || !hash.GetHashAndReset().AsSpan().SequenceEqual(f.Hash)) throw Mismatch();
            done += length;
            p?.Report(new ArchiveProgress(VerifyPhase, done, total));
        }
    }

    private static InvalidDataException Mismatch() => new("Die gepackte Datei stimmt nicht mit den Rohkopien überein."); // de: Protokoll

    private bool Changed(PackFile f)
    {
        var info = new FileInfo(Raw(f.Rel));
        return !info.Exists || info.Length != f.Length || info.LastWriteTimeUtc != f.MtimeUtc;
    }

    private string FreeName(DateOnly from, DateOnly to)
    {
        var stem = string.Create(CultureInfo.InvariantCulture, $"archiv-{from:yyyy-MM-dd}_{to:yyyy-MM-dd}");
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(PackedFolder, n == 1 ? stem + ".zip" : string.Create(CultureInfo.InvariantCulture, $"{stem}-{n}.zip"));
            if (!Path.Exists(path) && !Path.Exists(path + PackedArchive.IndexSuffix)) return path;
        }
    }

    // ── Aufräumen ───────────────────────────────────────────────────────────────────────────────────────────

    // Jede gepackte Datei nach packed (Länge und Änderungszeit der Quelle aus files, falls da; removed = 0), ihre
    // files-Zeile weg: Die nächste Übernahme lässt die Datei aus, solange die Quelle gleich bleibt (ArchiveSync.Plan);
    // setzt Claude die Sitzung fort, kommt sie neu ins laufende Archiv.
    private void MarkPacked(List<PackFile> files, string zipName)
    {
        var db = _store.Connection;
        using var tx = db.BeginTransaction();
        foreach (var f in files)
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR REPLACE INTO packed(rel, mtime, srclen, zip, removed) VALUES($r, " +
                                  "(SELECT mtime FROM files WHERE rel = $r), (SELECT srclen FROM files WHERE rel = $r), $z, 0);";
                cmd.Parameters.AddWithValue("$r", f.Rel);
                cmd.Parameters.AddWithValue("$z", zipName);
                cmd.ExecuteNonQuery();
            }
            using (var cmd = db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM files WHERE rel = $r;";
                cmd.Parameters.AddWithValue("$r", f.Rel);
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    private void MarkRemoved(List<string> rels)
    {
        if (rels.Count == 0) return;
        var db = _store.Connection;
        using var tx = db.BeginTransaction();
        foreach (var rel in rels)
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE packed SET removed = 1 WHERE rel = $r;";
            cmd.Parameters.AddWithValue("$r", rel);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // Ordner der Sitzung: halbe Kopien darin löschen, dann leere Ordner von unten nach oben (nie rekursiv löschen:
    // was nicht gepackt wurde, bleibt).
    private static void RemoveSessionFolder(string dir)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            foreach (var part in Directory.EnumerateFiles(dir, "*" + ArchiveSync.PartSuffix, new EnumerationOptions
                     { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                TryDelete(part);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        RemoveEmptyFolders(dir);
    }

    internal static void RemoveEmptyFolders(string dir)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists) return;
            if ((info.Attributes & FileAttributes.ReparsePoint) == 0)
                foreach (var sub in info.EnumerateDirectories()) RemoveEmptyFolders(sub.FullName);
            if (!info.EnumerateFileSystemInfos().Any()) info.Delete(recursive: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // ── Hilfen ──────────────────────────────────────────────────────────────────────────────────────────────

    private string Raw(string rel) => Path.Combine(_store.SessionsRoot, rel);

    private long Length(string rel)
    {
        try
        {
            return new FileInfo(Raw(rel)).Length;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <summary>GiB auf eine Stelle nach dem Komma aufgerundet, deutsch („2,1“).</summary>
    internal static string Gigabytes(long bytes) =>
        (Math.Ceiling(bytes / (double)(1L << 30) * 10) / 10).ToString("0.0", UiText.FormatCulture);
}

/// <summary>Ein gepacktes Archiv, nur lesend: Rohkopien aus dem Zip, Index in <c>&lt;zip&gt;.index.db</c>.</summary>
public sealed partial class PackedArchive : IDisposable
{
    public const string IndexSuffix = ".index.db";

    /// <summary>Meldung der <see cref="InvalidOperationException"/> für ein Zip in Claudes Ordner.</summary>
    public static string UnderClaudeError => ArchiveTexts.Current.UnderClaudeZip;

    private readonly ArchiveStore _store;

    private PackedArchive(ZipSource source, ArchiveStore store, ArchiveIndex index, string name, DateOnly? from, DateOnly? to,
        string zipPath)
    {
        Source = source;
        _store = store;
        Index = index;
        Name = name;
        From = from;
        To = to;
        ZipPath = zipPath;
    }

    public ArchiveIndex Index { get; }

    /// <summary>Zeitraum aus dem Namen <c>archiv-JJJJ-MM-TT_JJJJ-MM-TT[-n].zip</c>; andere Namen → null.</summary>
    public DateOnly? From { get; }

    public DateOnly? To { get; }

    /// <summary>Dateiname des Zips.</summary>
    public string Name { get; }

    /// <summary>Voller Pfad des Zips.</summary>
    public string ZipPath { get; }

    internal ZipSource Source { get; }

    /// <summary>Öffnet das Zip und legt bzw. öffnet den Index daneben (der Ordner muss beschreibbar sein). Beim ersten
    /// Öffnen trägt es die Einträge in den Dateistand des Index ein (files): <see cref="ArchiveIndex.Completeness"/> ist
    /// dann &lt; 1, bis <see cref="ArchiveIndex.Rebuild"/> durchgelaufen ist. Ein Zip in Claudes Ordner (CLAUDE_CONFIG_DIR
    /// bzw. %USERPROFILE%\.claude) → <see cref="InvalidOperationException"/> mit <see cref="UnderClaudeError"/>. Wirft
    /// sonst E/A-Ausnahmen, <see cref="InvalidDataException"/> (kein Zip) und <see cref="SqliteException"/>.</summary>
    public static PackedArchive Open(string zipPath) =>
        Open(zipPath, ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable) is { } projects
            ? Path.GetDirectoryName(projects)
            : null);

    /// <param name="claudeRoot">Claudes Ordner (Elternordner von <c>projects</c>), null = unbekannt; in Tests ersetzt.</param>
    internal static PackedArchive Open(string zipPath, string? claudeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        var full = Path.GetFullPath(zipPath);
        if (claudeRoot is not null && Inside(full, claudeRoot)) throw new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.UnderClaudeZip));
        var source = new ZipSource(full);
        ArchiveStore? store = null;
        try
        {
            store = ArchiveStore.OpenFile(full + IndexSuffix);
            FillFiles(store, source);
            var name = Path.GetFileName(full);
            var (from, to) = DatesOf(name);
            return new PackedArchive(source, store, new ArchiveIndex(store, source), name, from, to, full);
        }
        catch
        {
            store?.Dispose();
            source.Dispose();
            throw;
        }
    }

    /// <summary>Wie <see cref="Open"/>, aber nur lesend: Ein anderes Cockpit hält die Sperre neben dem
    /// Zip und baut den Index. Legt nichts an; fehlt der Index noch → <see cref="FileNotFoundException"/> (später erneut),
    /// anderer Stand → <see cref="ArchiveVersionException"/>.</summary>
    public static PackedArchive OpenReadOnly(string zipPath) =>
        OpenReadOnly(zipPath, ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable) is { } projects
            ? Path.GetDirectoryName(projects)
            : null);

    internal static PackedArchive OpenReadOnly(string zipPath, string? claudeRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        var full = Path.GetFullPath(zipPath);
        if (claudeRoot is not null && Inside(full, claudeRoot)) throw new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.UnderClaudeZip));
        var store = ArchiveStore.OpenReadOnly(full + IndexSuffix);
        ZipSource? source = null;
        try
        {
            source = new ZipSource(full);
            var name = Path.GetFileName(full);
            var (from, to) = DatesOf(name);
            return new PackedArchive(source, store, new ArchiveIndex(store, source), name, from, to, full);
        }
        catch
        {
            source?.Dispose();
            store.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        Index.Dispose();
        _store.Dispose();
        Source.Dispose();
    }

    internal static (DateOnly? From, DateOnly? To) DatesOf(string fileName)
    {
        var m = NamePattern().Match(fileName);
        if (!m.Success) return (null, null);
        static DateOnly? Parse(string s) =>
            DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        var (from, to) = (Parse(m.Groups[1].Value), Parse(m.Groups[2].Value));
        return from is null || to is null ? (null, null) : (from, to);
    }

    [GeneratedRegex(@"^archiv-(\d{4}-\d{2}-\d{2})_(\d{4}-\d{2}-\d{2})(?:-\d+)?\.zip$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private static bool Inside(string path, string root)
    {
        var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return path.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // Dateistand wie nach einer Übernahme (Länge = srclen, mtime 0), nur einmal: Das Zip ändert sich nie.
    private static void FillFiles(ArchiveStore store, ZipSource source)
    {
        var db = store.Connection;
        using (var count = db.CreateCommand())
        {
            count.CommandText = "SELECT count(*) FROM files;";
            if (count.ExecuteScalar() is long n && n > 0) return;
        }
        using var tx = db.BeginTransaction();
        foreach (var rel in source.Files(string.Empty))
        {
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO files(rel, size, mtime, versions, srclen) VALUES($r, $s, 0, 0, $s);";
            cmd.Parameters.AddWithValue("$r", rel);
            cmd.Parameters.AddWithValue("$s", source.Length(rel));
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
