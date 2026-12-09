// ArchiveMover.cs – Ablageort verschieben
// Zweck: Kopiert den Inhalt eines Ablageorts (archive.db samt -wal/-shm, sessions\, gepackt\) an einen neuen Ordner,
//        prüft jede Kopie (Größe und SHA-256, auf den Datenträger geschrieben) und löscht erst danach am alten Ort.
//        Andere Dateien im alten Ordner bleiben, wo sie sind. Vorher: WAL-Prüfpunkt (TRUNCATE) mit eigener Verbindung,
//        SqliteConnection.ClearAllPools(), und jede Datenbank am Ort muss sich exklusiv öffnen lassen (sonst wäre sie
//        noch geöffnet und ließe sich am Ende nicht löschen).
//        Vorbedingung: Der Aufrufer hält archive.lock des alten Ortes und hat dessen ArchiveStore,
//        ArchiveIndex und geöffnete PackedArchive geschlossen. archive.lock wird nicht mitkopiert: Das Ziel bekommt für
//        die Dauer des Verschiebens eine eigene Sperre (ArchiveLock.TryAcquire; belegt → Fehler), die Datei bleibt dort
//        als Sperrdatei des neuen Ortes. Am alten Ort bleibt archive.lock liegen, solange der Aufrufer sie hält; er gibt
//        sie danach frei und darf sie samt leerem Ordner entfernen.
//        Ein Fehler oder Abbruch vor dem Löschen entfernt am Ziel nur, was dieser Lauf angelegt hat; der alte Ort
//        bleibt unberührt. Abbruch wirft OperationCanceledException. Puffer 80 KiB, eine Datei nach der anderen. Bliebe
//        am Ziel weniger frei als die Pause-Reserve, beginnt das Kopieren nicht.
//        Ein Ziel in Claudes Ordner lehnt Move ab, bevor es etwas anlegt.
// Stand: 2026-12-07
using System.Security.Cryptography;
using ClaudeCockpit.Core.Texts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Ergebnis: kopierte Dateien und Bytes; <see cref="Error"/> = Meldung für die Anzeige (null = ganz gelungen).
/// Bei einem Fehler vor dem Löschen ist <see cref="Files"/> 0 und der alte Ort unverändert.</summary>
public sealed record ArchiveMoveResult(int Files, long Bytes, string? Error);

public static class ArchiveMover
{
    /// <summary>Phasen des Fortschritts (Done/Total = Bytes).</summary>
    public const string MovePhase = "move";
    public const string VerifyPhase = "verify";

    public static string NestedError => ArchiveTexts.Current.NestedError;
    public static string MissingError => ArchiveTexts.Current.MissingError;
    public static string TargetArchiveError => ArchiveTexts.Current.TargetArchiveError;
    public static string TargetBusyError => ArchiveTexts.Current.TargetBusyError;
    public static string OpenDatabaseError => ArchiveTexts.Current.OpenDatabaseError;
    public static string UnderClaudeError => ArchiveTexts.Current.UnderClaudeFolder;

    private const int BufferBytes = 81920;

    private static readonly EnumerationOptions Below = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = false,   // lieber ein Fehler als eine stille Lücke
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static ArchiveMoveResult Move(string fromFolder, string toFolder, CancellationToken ct, IProgress<ArchiveProgress>? p = null) =>
        Move(fromFolder, toFolder, ct, p, ArchiveSpace.FreeBytesOf,
            ClaudeHome.ProjectsDir(null, Environment.GetEnvironmentVariable) is { } projects ? ClaudeHome.RootOf(projects) : null);

    /// <param name="freeBytes">Freier Platz auf dem Laufwerk des Ziels, <c>null</c> = unbekannt (kein Halt; in Tests
    /// ersetzt).</param>
    /// <param name="claudeRoot">Claudes Ordner (<see cref="ClaudeHome.RootOf"/>); ein Ziel darin wird abgelehnt, bevor
    /// etwas angelegt ist. null = unbekannt.</param>
    internal static ArchiveMoveResult Move(string fromFolder, string toFolder, CancellationToken ct, IProgress<ArchiveProgress>? p,
        Func<string, long?> freeBytes, string? claudeRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(toFolder);
        var from = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fromFolder));
        var to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(toFolder));
        if (claudeRoot is not null && ClaudeHome.Contains(claudeRoot, to)) return Fail(UnderClaudeError);
        if (Contains(from, to) || Contains(to, from)) return Fail(NestedError);
        if (!Directory.Exists(from)) return Fail(MissingError);
        if (File.Exists(Path.Combine(to, ArchiveStore.DatabaseFileName))) return Fail(TargetArchiveError);
        ct.ThrowIfCancellationRequested();

        List<(string Rel, long Length)> files;
        try
        {
            Checkpoint(Path.Combine(from, ArchiveStore.DatabaseFileName));
            files = Collect(from);
            if (files.Any(f => IsDatabase(f.Rel) && InUse(Path.Combine(from, f.Rel)))) return Fail(OpenDatabaseError);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException)
        {
            return Fail(Message(e));
        }
        var total = files.Sum(f => f.Length);
        // Das Ziel nie unter die Pause-Reserve füllen.
        if (freeBytes(to) is { } free && free - total < ArchiveSpace.PauseBytes)
            return Fail(ArchiveTexts.Current.TargetNeedsRoom(total + ArchiveSpace.PauseBytes));

        var createdTarget = !Directory.Exists(to);
        ArchiveLock? targetLock;
        try
        {
            targetLock = ArchiveLock.TryAcquire(to);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail(Message(e));
        }
        if (targetLock is null) return Fail(TargetBusyError);

        var created = new List<string>();
        var createdDirs = new List<string>();
        try
        {
            var buffer = new byte[BufferBytes];
            var hashes = new List<byte[]>(files.Count);
            var done = 0L;
            p?.Report(new ArchiveProgress(MovePhase, 0, total));
            foreach (var (rel, _) in files)
            {
                ct.ThrowIfCancellationRequested();
                var dest = Path.Combine(to, rel);
                EnsureFolder(Path.GetDirectoryName(dest)!, to, createdDirs);
                var (length, hash) = Copy(Path.Combine(from, rel), dest, created, buffer, ct);
                hashes.Add(hash);
                done += length;
                p?.Report(new ArchiveProgress(MovePhase, done, total));
            }
            done = 0;
            p?.Report(new ArchiveProgress(VerifyPhase, 0, total));
            for (var i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (rel, length) = files[i];
                var (read, hash) = Hash(Path.Combine(to, rel), buffer, ct);
                if (read != length || new FileInfo(Path.Combine(from, rel)).Length != length || !hash.AsSpan().SequenceEqual(hashes[i]))
                    throw new InvalidDataException(ArchiveTexts.Current.CopyMismatch);
                done += read;
                p?.Report(new ArchiveProgress(VerifyPhase, done, total));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Undo(created, createdDirs, targetLock, createdTarget ? to : null);
            if (e is OperationCanceledException) throw;
            return Fail(Message(e));
        }
        targetLock.Dispose();

        // Erst jetzt am alten Ort löschen: nur die kopierten Dateien, dann leere Ordner.
        var failed = 0;
        foreach (var (rel, _) in files)
        {
            try
            {
                File.Delete(Path.Combine(from, rel));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed++;
            }
        }
        ArchivePacker.RemoveEmptyFolders(Path.Combine(from, ArchiveStore.SessionsFolderName));
        ArchivePacker.RemoveEmptyFolders(Path.Combine(from, ArchivePacker.PackedFolderName));
        return new ArchiveMoveResult(files.Count, total,
            failed == 0 ? null : ArchiveTexts.Current.MoveLeftovers(failed));
    }

    private static ArchiveMoveResult Fail(string error) => new(0, 0, error);

    private static string Message(Exception e) => e switch
    {
        InvalidDataException => e.Message,
        IOException when ArchiveCopy.IsDiskFull(e) => ArchiveTexts.Current.TargetNoRoom,
        IOException when ArchiveCopy.Win32Code(e) is 80 or 183 => ArchiveTexts.Current.TargetNameTaken,
        _ => ArchiveTexts.Current.MoveFailedDetail(e.Message),
    };

    // Gleich oder darunter; eine Laufwerkswurzel („D:\“) behält ihren Trenner.
    private static bool Contains(string outer, string inner) =>
        string.Equals(outer, inner, StringComparison.OrdinalIgnoreCase)
        || inner.StartsWith(Path.EndsInDirectorySeparator(outer) ? outer : outer + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    private static void Checkpoint(string database)
    {
        if (!File.Exists(database)) return;
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = database,
                   Mode = SqliteOpenMode.ReadWrite,
                   Pooling = false,
               }.ToString()))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
    }

    /// <summary>Inhalt des Ortes: Datenbank (mit -wal/-shm, falls da), alles unter sessions\ und gepackt\ (ohne
    /// Verknüpfungen); archive.lock und fremde Dateien nicht.</summary>
    private static List<(string Rel, long Length)> Collect(string from)
    {
        var files = new List<(string, long)>();
        foreach (var name in new[] { ArchiveStore.DatabaseFileName, ArchiveStore.DatabaseFileName + "-wal", ArchiveStore.DatabaseFileName + "-shm" })
        {
            var info = new FileInfo(Path.Combine(from, name));
            if (info.Exists) files.Add((name, info.Length));
        }
        foreach (var folder in new[] { ArchiveStore.SessionsFolderName, ArchivePacker.PackedFolderName })
        {
            var dir = new DirectoryInfo(Path.Combine(from, folder));
            if (!dir.Exists || (dir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var file in dir.EnumerateFiles("*", Below))
                files.Add((Path.GetRelativePath(from, file.FullName), file.Length));
        }
        return files;
    }

    private static bool IsDatabase(string rel) =>
        rel.EndsWith(".db", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".db-wal", StringComparison.OrdinalIgnoreCase)
        || rel.EndsWith(".db-shm", StringComparison.OrdinalIgnoreCase);

    private static bool InUse(string path)
    {
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, bufferSize: 1);
            return false;
        }
        catch (IOException e) when (ArchiveCopy.Win32Code(e) is 32 or 33)
        {
            return true;
        }
    }

    private static void EnsureFolder(string dir, string root, List<string> createdDirs)
    {
        if (Directory.Exists(dir) || string.Equals(dir, root, StringComparison.OrdinalIgnoreCase)) return;
        EnsureFolder(Path.GetDirectoryName(dir)!, root, createdDirs);
        Directory.CreateDirectory(dir);
        createdDirs.Add(dir);
    }

    // Kopie mit SHA-256 der gelesenen Bytes; das Ziel gilt erst nach Flush(true) als geschrieben. Eine schon vorhandene
    // Zieldatei bleibt (CreateNew) und gehört nicht zu den angelegten.
    private static (long Length, byte[] Hash) Copy(string source, string dest, List<string> created, byte[] buffer, CancellationToken ct)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = 0L;
        using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1))
        {
            created.Add(dest);
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                output.Write(buffer, 0, n);
                hash.AppendData(buffer, 0, n);
                length += n;
            }
            output.Flush(flushToDisk: true);
        }
        File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(source));
        return (length, hash.GetHashAndReset());
    }

    private static (long Length, byte[] Hash) Hash(string path, byte[] buffer, CancellationToken ct)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var length = 0L;
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, n);
            length += n;
        }
        return (length, hash.GetHashAndReset());
    }

    // Entfernt am Ziel nur, was dieser Lauf angelegt hat; ein neu angelegtes Ziel samt eigener Sperre ganz.
    private static void Undo(List<string> created, List<string> createdDirs, ArchiveLock targetLock, string? createdTarget)
    {
        foreach (var file in created)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        for (var i = createdDirs.Count - 1; i >= 0; i--)
        {
            try
            {
                Directory.Delete(createdDirs[i], recursive: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        targetLock.Dispose();
        if (createdTarget is null) return;
        try
        {
            File.Delete(Path.Combine(createdTarget, ArchiveLock.FileName));
            Directory.Delete(createdTarget, recursive: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
