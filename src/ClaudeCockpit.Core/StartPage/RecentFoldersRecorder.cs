// RecentFoldersRecorder.cs – Ordnerliste „zuletzt geöffnet“ für Hauptfenster und Zentrale: Eintrag nach einem Start,
//                            Aus- und Einblenden der Projekte, Ordner für die Anzeige und Plan der Sprungliste
// Stand: 2026-12-22
namespace ClaudeCockpit.Core.StartPage;

/// <summary>Ordnerliste für Hauptfenster und Zentrale (Regeln im Kopf der Datei).</summary>
public sealed class RecentFoldersRecorder
{
    /// <summary>So lange wartet das Eintragen höchstens auf den Mutex der Liste.</summary>
    public static readonly TimeSpan MutexWait = TimeSpan.FromSeconds(2);

    private readonly string _mutexName;
    private readonly string _hiddenMutexName;
    private readonly string _hiddenPath;
    private readonly TimeSpan _mutexWait;

    /// <param name="path">Datei der Ordnerliste (<c>StartupState.RecentFoldersPath</c>).</param>
    /// <param name="testList">Prüf-Ordnerliste (<c>--cockpit-recent-folders</c>): keine Sprungliste.</param>
    public RecentFoldersRecorder(string path, bool testList)
        : this(path, testList, RecentFolderStore.MutexName, MutexWait, HiddenProjectStore.MutexName)
    {
    }

    /// <summary>Mit eigenem Mutex und eigener Wartezeit. Ohne <paramref name="hiddenMutexName"/>
    /// leitet sich der Mutex der ausgeblendeten Projekte vom eigenen Namen ab, damit kein Test den echten trifft.</summary>
    internal RecentFoldersRecorder(string path, bool testList, string mutexName, TimeSpan mutexWait, string? hiddenMutexName = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(mutexName);
        Path = path;
        IsTestList = testList;
        _mutexName = mutexName;
        _hiddenMutexName = hiddenMutexName ?? mutexName + ".Hidden";
        _hiddenPath = HiddenProjectStore.PathBeside(path);
        _mutexWait = mutexWait;
    }

    /// <summary>Datei der Ordnerliste.</summary>
    public string Path { get; }

    /// <summary>Prüf-Ordnerliste: keine Sprungliste.</summary>
    public bool IsTestList { get; }

    /// <summary>Trägt <paramref name="folder"/> nach einem Start oben mit <paramref name="now"/> ein (im Hintergrund).
    /// false = Liste gesperrt, nicht lesbar oder nicht schreibbar.</summary>
    public Task<bool> RecordAsync(string folder, DateTimeOffset now, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Task.Run(() => Update(list => RecentFolders.Touch(list, folder, now)), token);
    }

    /// <summary>Blendet <paramref name="folder"/> in der Zentrale ab <paramref name="now"/> aus (im Hintergrund). false =
    /// Datei gesperrt, nicht lesbar oder nicht schreibbar.</summary>
    public Task<bool> HideAsync(string folder, DateTimeOffset now, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Task.Run(() => UpdateHidden(list => HiddenProjects.Hide(list, folder, now)), token);
    }

    /// <summary>Blendet <paramref name="folder"/> wieder ein (im Hintergrund). false wie bei <see cref="HideAsync"/>.</summary>
    public Task<bool> UnhideAsync(string folder, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Task.Run(() => UpdateHidden(list => HiddenProjects.Unhide(list, folder)), token);
    }

    /// <summary>Die ausgeblendeten Projekte, synchron (nur im Hintergrund aufrufen); nicht lesbar → leer.</summary>
    public IReadOnlyList<HiddenProject> Hidden() => HiddenProjectStore.Read(_hiddenPath);

    /// <summary>Ordner für die Anzeige, synchron (nur im Hintergrund aufrufen): vorhanden, Name und – mit
    /// <paramref name="withBranches"/> – Branch.</summary>
    public IReadOnlyList<StartFolderView> Views(bool withBranches) =>
        StartPageState.Folders(RecentFolderStore.Read(Path), Directory.Exists,
                               withBranches ? GitHeadReader.TryReadBranch : static _ => null);

    /// <summary><see cref="Views"/> im Hintergrund.</summary>
    public Task<IReadOnlyList<StartFolderView>> ViewsAsync(bool withBranches, CancellationToken token = default) =>
        Task.Run(() => Views(withBranches), token);

    /// <summary>Plan der Sprungliste aus der Liste (im Hintergrund); null mit Prüf-Ordnerliste.</summary>
    public Task<IReadOnlyList<JumpEntry>?> JumpEntriesAsync(CancellationToken token = default)
    {
        if (IsTestList) return Task.FromResult<IReadOnlyList<JumpEntry>?>(null);
        return Task.Run<IReadOnlyList<JumpEntry>?>(
            () => JumpListPlan.Build(RecentFolderStore.Read(Path), Directory.Exists, Hidden()), token);
    }

    private bool Update(Func<IReadOnlyList<RecentFolder>, IReadOnlyList<RecentFolder>> change) =>
        RecentFolderStore.Update(Path, change, _mutexWait, _mutexName) is not null;

    private bool UpdateHidden(Func<IReadOnlyList<HiddenProject>, IReadOnlyList<HiddenProject>> change) =>
        HiddenProjectStore.Update(_hiddenPath, change, _mutexWait, _hiddenMutexName) is not null;
}
