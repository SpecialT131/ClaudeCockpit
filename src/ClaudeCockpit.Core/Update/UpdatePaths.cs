// UpdatePaths.cs – Orte und Mutex-Namen der Update-Funktion
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Update;

public sealed class UpdatePaths
{
    private const string CheckBase = @"Local\ClaudeCockpit.UpdateCheck";
    private const string StateBase = @"Local\ClaudeCockpit.UpdateState";
    private const string WaitBase = @"Local\ClaudeCockpit.UpdateWait";
    private const string RestoreBase = @"Local\ClaudeCockpit.UpdateRestore";
    private const string UpdatingBase = @"Local\ClaudeCockpit.Updating";

    private UpdatePaths(string folder, string suffix)
    {
        Folder = folder;
        StateFile = Path.Combine(folder, "state.json");
        CheckMutexName = CheckBase + suffix;
        StateMutexName = StateBase + suffix;
        WaitMutexName = WaitBase + suffix;
        RestoreMutexName = RestoreBase + suffix;
        UpdatingMutexName = UpdatingBase + suffix;
        RestoreFile = Path.Combine(folder, "restore.json");
        HelperFolder = Path.Combine(folder, "helper");
    }

    public string Folder { get; }
    public string StateFile { get; }
    public string CheckMutexName { get; }
    public string StateMutexName { get; }
    public string WaitMutexName { get; }
    public string RestoreMutexName { get; }
    public string UpdatingMutexName { get; }
    public string RestoreFile { get; }
    public string HelperFolder { get; }

    /// <summary>Kopie des Hilfsprogramms zur installierten Version: <c>‹HelperFolder›\cockpit-update-‹v›.exe</c>.</summary>
    public string HelperFile(UpdateVersion installed) => Path.Combine(HelperFolder, "cockpit-update-" + installed + ".exe");

    public string SetupFile(UpdateVersion version) => Path.Combine(Folder, UpdateManifest.ExpectedFileName(version));

    public string PartFile(UpdateVersion version) => SetupFile(version) + ".part";

    /// <summary><c>‹localAppData›\ClaudeCockpit\updates</c>, Mutex-Namen ohne Suffix.</summary>
    public static UpdatePaths Default(string localAppData)
    {
        ArgumentNullException.ThrowIfNull(localAppData);
        return new UpdatePaths(Path.Combine(localAppData, "ClaudeCockpit", "updates"), "");
    }

    /// <summary>Ohne Prüf-Ordner der Standard unter <paramref name="localAppData"/>, sonst der Prüf-Ordner.</summary>
    public static UpdatePaths For(string? testDataFolder, string localAppData)
        => testDataFolder is null ? Default(localAppData) : ForTestData(testDataFolder);

    /// <summary>Prüf-Ordner (voller Pfad); Suffix "." + 16 Hex der SHA-256 über den vollen Pfad in Großbuchstaben.</summary>
    public static UpdatePaths ForTestData(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new UpdatePaths(folder, "." + CockpitStatusPaths.FolderHash(folder));
    }
}
