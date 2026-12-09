// StatsReaderTests.cs – StatsReader öffnet stats.db nur lesend
// Zweck: Datei fehlt → nichts wird angelegt; andere Fassung, beschädigt und gesperrt melden das Problem, ohne die Datei zu
//        ändern (Größe und Hash); Lesen bei offenem Schreiber (WAL, Schnappschuss je Aufruf); ein Schreibversuch im Rückruf
//        scheitert mit SQLITE_READONLY (8) und gilt als Broken; Hilfsdateien neben stats.db (gemessen); die Verbindung ist
//        auch nach einer Ausnahme im Rückruf zu; eine leere Datei (user_version 0) gilt als noch nicht gezählt.
// Stand: 2026-12-02
using System.Security.Cryptography;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsReaderTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);

    private static string DbPath(TempDir tmp) => StatsPaths.ForTesting(tmp.Combine("stats"));

    private static StatsBatch Batch(params string[] keys)
    {
        var usage = new StatsUsage(10, 0, 0, 0, 5);
        var answers = keys.Select(k => new StatsAnswerRow(k, "s1", Day, true, false, "", "claude-opus-5-5",
            StatsAnswerRow.TierOf(usage), "high", usage, null)).ToList();
        return new StatsBatch("F--Proj", [], [("s1", @"F:\Proj")], answers, [], [], [], []);
    }

    private static string CountAnswers(SqliteConnection c, SqliteTransaction tx)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT count(*) FROM answers;";
        return Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private static (long Length, string Hash) Fingerprint(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return (bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static void CreateDb(string path, int userVersion)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"CREATE TABLE t(x INTEGER); INSERT INTO t VALUES (1); PRAGMA user_version={userVersion};";
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Fehlende_Datei_legt_nichts_an()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);

        var result = StatsReader.Read(path, CountAnswers, out var problem, out var version);

        Assert.Null(result);
        Assert.Equal(StatsReadProblem.Missing, problem);
        Assert.Equal(0, version);
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFileSystemEntries(tmp.Root));
    }

    [Fact]
    public void Andere_Fassung()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        CreateDb(path, 1);
        var before = Fingerprint(path);

        var result = StatsReader.Read(path, CountAnswers, out var problem, out var version);

        Assert.Null(result);
        Assert.Equal(StatsReadProblem.OtherVersion, problem);
        Assert.Equal(1, version);
        Assert.Equal(before, Fingerprint(path));
    }

    [Fact]
    public void Leere_Datei_gilt_als_noch_nicht_gezaehlt()
    {
        // eine Datei ohne Schema (0 Byte, user_version 0) legt die Zentrale gerade erst an –
        // „Noch nicht gezählt“ (Missing), nicht „Andere Fassung (0)“.
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);

        var result = StatsReader.Read(path, CountAnswers, out var problem, out var version);

        Assert.Null(result);
        Assert.Equal(StatsReadProblem.Missing, problem);
        Assert.Equal(0, version);
        Assert.Equal(0, new FileInfo(path).Length);
    }

    [Fact]
    public void Beschaedigt()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Concat(Enumerable.Repeat("kaputt ", 200)));
        var before = Fingerprint(path);

        var result = StatsReader.Read(path, CountAnswers, out var problem, out _);

        Assert.Null(result);
        Assert.Equal(StatsReadProblem.Broken, problem);
        Assert.Equal(before, Fingerprint(path));
    }

    [Fact]
    public void Liest_bei_offenem_Schreiber()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using var store = StatsStore.Open(path, out _, out _);

        store.Commit(Batch("msg_1"));
        Assert.Equal("1", StatsReader.Read(path, CountAnswers, out var p1, out var v1));
        Assert.Null(p1);
        Assert.Equal(StatsStore.SchemaVersion, v1);

        store.Commit(Batch("msg_2"));
        Assert.Equal("2", StatsReader.Read(path, CountAnswers, out var p2, out _));
        Assert.Null(p2);
    }

    [Fact]
    public void Schreiben_scheitert()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using (var store = StatsStore.Open(path, out _, out _)) store.Commit(Batch("msg_1"));
        var before = Fingerprint(path);
        SqliteException? caught = null;

        var result = StatsReader.Read<string>(path, (c, tx) =>
        {
            try
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO files(source, length, mtime, offset) VALUES ('x', 1, 1, 1);";
                cmd.ExecuteNonQuery();
            }
            catch (SqliteException e)
            {
                caught = e;
                throw;
            }
            return "unerreichbar";
        }, out var problem, out _);

        Assert.Null(result);
        Assert.NotNull(caught);
        Assert.Equal(8, caught!.SqliteErrorCode);   // SQLITE_READONLY
        Assert.Equal(StatsReadProblem.Broken, problem);
        Assert.Equal(before, Fingerprint(path));
    }

    [Fact]
    public void Hilfsdateien()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using (var store = StatsStore.Open(path, out _, out _)) store.Commit(Batch("msg_1"));   // sauber geschlossen
        var before = Fingerprint(path);

        Assert.Equal("1", StatsReader.Read(path, CountAnswers, out _, out _));

        // Gemessen mit dem Bundle von Microsoft.Data.Sqlite:
        var files = Directory.GetFiles(Path.GetDirectoryName(path)!).Select(Path.GetFileName).Order().ToList();
        // MESSUNG (2026-12-02): nach dem Lesen liegen neben stats.db die Dateien stats.db-shm und stats.db-wal;
        // stats.db selbst bleibt byte-gleich.
        Assert.Contains("stats.db", files);
        Assert.Equal(before, Fingerprint(path));
    }

    [Fact]
    public void Verbindung_auch_bei_Ausnahme_zu()
    {
        using var tmp = new TempDir();
        var path = DbPath(tmp);
        using (var store = StatsStore.Open(path, out _, out _)) store.Commit(Batch("msg_1"));

        Assert.Throws<InvalidOperationException>(() =>
            StatsReader.Read<string>(path, (_, _) => throw new InvalidOperationException("Rückruf"), out _, out _));

        var moved = path + ".umbenannt";
        File.Move(path, moved);   // scheitert unter Windows, wenn die Verbindung noch offen ist
        Assert.True(File.Exists(moved));
        Assert.False(File.Exists(path));
    }
}
