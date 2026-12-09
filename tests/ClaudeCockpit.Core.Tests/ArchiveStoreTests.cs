// ArchiveStoreTests.cs – Datenbank eines Ablageorts (ArchiveStore): WAL-Modus, Tabelle files, Pfade; Sperre an eigener Datei
// Stand: 2026-11-06
using ClaudeCockpit.Core.Archive;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveStoreTests
{
    [Fact]
    public void Sperre_an_eigener_Datei_neben_einem_Zip()
    {
        using var tmp = new TempDir();
        var path = tmp.Combine("gepackt", "archiv-2026-10-01_2026-10-31.zip.index.lock");

        using var first = ArchiveLock.TryAcquireFile(path);
        using var second = ArchiveLock.TryAcquireFile(path);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.True(File.Exists(path));
        first!.Dispose();
        using var third = ArchiveLock.TryAcquireFile(path);
        Assert.NotNull(third);
    }

    // ein Cockpit mit älterem Schema senkt user_version nie (es ergänzt nur, was fehlt).
    [Fact]
    public void Neuerer_Stand_wird_nie_gesenkt()
    {
        using var tmp = new TempDir();
        var folder = tmp.Combine("ort");
        using (var store = ArchiveStore.Open(folder))
        {
            using var cmd = store.Connection.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=99;";
            cmd.ExecuteNonQuery();
        }
        using (var store = ArchiveStore.Open(folder))
            Assert.Equal(99L, Scalar(store.Connection, "PRAGMA user_version;"));
    }

    [Fact]
    public void Datenbank_laeuft_im_WAL_Modus()
    {
        using var tmp = new TempDir();
        var folder = tmp.Combine("ort");

        using (var store = ArchiveStore.Open(folder))
        {
            Assert.Equal(folder, store.Folder);
            Assert.Equal(Path.Combine(folder, "sessions"), store.SessionsRoot);
            Assert.Equal("wal", Scalar(store.Connection, "PRAGMA journal_mode;"));
            Assert.Equal(1L, Scalar(store.Connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'files';"));
            Assert.True(File.Exists(Path.Combine(folder, "archive.db")));
            Assert.True(store.DatabaseBytes > 0);
        }

        // Der WAL-Modus ist dauerhaft in der Datei (sqlite.org/wal.html): eine fremde Verbindung sieht ihn ohne Pragma.
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(folder, "archive.db"),
            Pooling = false,
        }.ToString());
        other.Open();
        Assert.Equal("wal", Scalar(other, "PRAGMA journal_mode;"));
    }

    [Fact]
    public void Zeilen_bleiben_nach_dem_Schliessen_erhalten()
    {
        using var tmp = new TempDir();
        var folder = tmp.Combine("ort");
        using (var store = ArchiveStore.Open(folder))
        {
            using var cmd = store.Connection.CreateCommand();
            cmd.CommandText = "INSERT INTO files(rel, size, mtime, head, tail, versions) VALUES ('p\\s.jsonl', 3, 7, x'01', x'02', 0);";
            cmd.ExecuteNonQuery();
        }

        using var again = ArchiveStore.Open(folder);
        Assert.Equal(3L, Scalar(again.Connection, "SELECT size FROM files WHERE rel = 'p\\s.jsonl';"));
    }

    [Fact]
    public void OpenFile_legt_die_Datenbank_am_genannten_Pfad_an()
    {
        using var tmp = new TempDir();
        var path = tmp.Combine("gepackt", "archiv-2026-10-01_2026-10-31.zip.index.db");

        using var store = ArchiveStore.OpenFile(path);

        Assert.True(File.Exists(path));
        Assert.Equal(tmp.Combine("gepackt"), store.Folder);
        Assert.Equal("wal", Scalar(store.Connection, "PRAGMA journal_mode;"));
        Assert.Equal(1L, Scalar(store.Connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'files';"));
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
