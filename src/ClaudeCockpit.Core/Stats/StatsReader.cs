// StatsReader.cs – öffnet stats.db nur lesend
// Zweck: Eine Lese-Transaktion auf der Statistik des Cockpits, ohne die Datei je zu verändern: Datei fehlt → Missing
//        ohne Öffnen (nichts wird angelegt), ebenso user_version 0; andere user_version als
//        StatsStore.SchemaVersion → OtherVersion (mit der gelesenen Fassung); SQLITE_BUSY/SQLITE_LOCKED → Busy; beschädigt oder
//        jede andere SqliteException (auch ein Schreibversuch im Rückruf: SQLITE_READONLY) → Broken. Kein zweiter Versuch im
//        selben Aufruf.
// Stand: 2026-12-02
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Stats;

/// <summary>Warum <see cref="StatsReader.Read{T}"/> nichts geliefert hat.</summary>
public enum StatsReadProblem
{
    /// <summary>Die Datei gibt es nicht oder sie hat noch kein Schema (<c>user_version</c> 0).</summary>
    Missing,
    /// <summary>Andere Fassung des Schemas (<c>user_version</c>) als <see cref="StatsStore.SchemaVersion"/>.</summary>
    OtherVersion,
    /// <summary>Beschädigt, keine SQLite-Datei oder ein anderer Fehler beim Lesen (auch ein Schreibversuch).</summary>
    Broken,
    /// <summary>Gesperrt (SQLITE_BUSY oder SQLITE_LOCKED) auch nach der Wartezeit.</summary>
    Busy,
}

public static class StatsReader
{
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;

    /// <summary>Öffnet die Datei nur lesend, prüft die Fassung und ruft <paramref name="read"/> in einer Lese-Transaktion.
    /// Liefert dessen Ergebnis; sonst null und <paramref name="problem"/> gesetzt. <paramref name="version"/> ist die gelesene
    /// <c>user_version</c> (0, wenn nicht gelesen). Fehler im Rückruf, die keine <see cref="SqliteException"/> sind, gehen weiter.</summary>
    public static T? Read<T>(string databasePath, Func<SqliteConnection, SqliteTransaction, T> read,
        out StatsReadProblem? problem, out long version) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(read);
        problem = null;
        version = 0;
        if (!File.Exists(databasePath))
        {
            problem = StatsReadProblem.Missing;
            return null;
        }
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = databasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 2,
            }.ToString());
            connection.Open();
            Run(connection, "PRAGMA busy_timeout=2000;");
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA user_version;";
                version = cmd.ExecuteScalar() is long v ? v : 0;
            }
            if (version == 0)   // Datei ohne Schema: die Zentrale legt sie gerade an
            {
                problem = StatsReadProblem.Missing;
                return null;
            }
            if (version != StatsStore.SchemaVersion)
            {
                problem = StatsReadProblem.OtherVersion;
                return null;
            }
            using var tx = connection.BeginTransaction(deferred: true);   // BEGIN DEFERRED
            return read(connection, tx);
        }
        catch (SqliteException e)
        {
            problem = (e.SqliteErrorCode & 0xFF) is SqliteBusy or SqliteLocked
                ? StatsReadProblem.Busy
                : StatsReadProblem.Broken;   // beschädigt, keine SQLite-Datei und alles andere
            return null;
        }
    }

    private static void Run(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
