// SqliteFileAside.cs – Legt eine SQLite-Datei samt -wal und -shm beiseite
// Zweck: Gemeinsamer Helfer von ArtifactCatalogStore (catalog.db) und StatsStore (stats.db): eine beschädigte oder in einer
//        anderen Fassung vorgefundene Datei wird nicht gelöscht, sondern nach ‹datei›‹infix›‹JJJJMMTT-hhmmss› verschoben.
// Stand: 2026-11-24
using System.Globalization;

namespace ClaudeCockpit.Core.Storage;

internal static class SqliteFileAside
{
    /// <summary>Verschiebt die Datei samt <c>-wal</c> und <c>-shm</c> nach <c>‹datei›‹infix›‹zeit›</c> (Ortszeit; belegt →
    /// „-2“ …), erst <c>-wal</c> und <c>-shm</c> (ein altes WAL neben der neuen Datei spielte SQLite sonst ein); liefert den
    /// neuen Namen.</summary>
    internal static string Move(string path, DateTime now, string infix)
    {
        var stem = path + infix + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = stem;
        for (var n = 2; File.Exists(target) || File.Exists(target + "-wal") || File.Exists(target + "-shm"); n++)
            target = stem + "-" + n.ToString(CultureInfo.InvariantCulture);
        foreach (var suffix in (string[])["-wal", "-shm"])
            if (File.Exists(path + suffix)) File.Move(path + suffix, target + suffix);
        if (File.Exists(path)) File.Move(path, target);
        return target;
    }
}
