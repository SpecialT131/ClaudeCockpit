// ArchiveFolderChoice.cs – Ordnerwahl des Archivs: gewählten Ordner prüfen und Ablageorte in config.json schreiben
// Stand: 2026-12-03
using System.IO;
using System.Text.Json.Nodes;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.App.Hosting;

internal static class ArchiveFolderChoice
{
    /// <summary>Ordnerwahl bzw. Ziel prüfen: null = in Ordnung, sonst der Text der Pfadregel. Liest die Platte – nur auf dem
    /// Thread-Pool aufrufen.</summary>
    public static string? Check(string chosen, IReadOnlyList<string> claudeRoots)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        ArgumentNullException.ThrowIfNull(claudeRoots);
        return ArchivePathRules.CheckFolderOnDisk(chosen, IsNetworkDrive, Directory.Exists, FinalPath.OfDirectory, FinalRoots(claudeRoots));
    }

    /// <summary>Claudes Ordner wie angegeben und als Endpfad (Junction, 8.3). Liest die Platte – nur auf dem Thread-Pool.</summary>
    public static List<string> FinalRoots(IReadOnlyList<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var list = new List<string>(roots);
        foreach (var root in roots)
        {
            if (UrlPolicy.CheckLocalPath(root) is { } r && Directory.Exists(r)
                && ArchivePathRules.Normalize(FinalPath.OfDirectory(r), out _) is { } final)
                list.Add(final);
        }
        return list;
    }

    /// <summary>Liegt <paramref name="path"/> auf einem Netzlaufwerk (Laufwerksbuchstabe mit DriveType.Network)?</summary>
    public static bool IsNetworkDrive(string path)
    {
        try
        {
            return Path.GetPathRoot(path) is { Length: > 0 } root && new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <summary>Werte aus <paramref name="config"/> berechnen und in config.json schreiben (Thread-Pool, Kopf). null = gespeichert
    /// (oder nichts zu schreiben), sonst der Grund des zweiten Versuchs (ohne Pfad).</summary>
    public static Task<string?> SaveAsync(CockpitConfig config, Func<CockpitConfig, IReadOnlyList<KeyValuePair<string, JsonNode?>>> values)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(values);
        return Task.Run(() =>
        {
            var list = values(config);
            return list.Count == 0 ? null : ArchiveConfigEdit.SaveWithRetry(() => ConfigStore.SaveJsonValues(StartupState.ConfigPath, list));
        });
    }
}
