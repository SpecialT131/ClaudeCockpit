// RecentFoldersRecorderTests.cs – Ordnerliste „zuletzt geöffnet“ für Cockpit und Zentrale (RecentFoldersRecorder):
//                                 Eintrag nach einem Start, Vergessen, Anzeige der Ordner und Plan der Sprungliste
// Stand: 2026-11-20
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class RecentFoldersRecorderTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);

    private readonly TempDir _dir = new();
    private readonly string _mutex = @"Local\ClaudeCockpit.Tests.RecentFoldersRecorder." + Guid.NewGuid().ToString("N");

    public void Dispose() => _dir.Dispose();

    private string ListPath => _dir.Combine("ClaudeCockpit", "recent-folders.json");

    private RecentFoldersRecorder Recorder(bool testList = false, string? path = null) =>
        new(path ?? ListPath, testList, _mutex, Short);

    private string Folder(string name)
    {
        var path = _dir.Combine("Projekte", name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public async Task Eintrag_nach_dem_Start_oben_mit_der_Zeit_des_Starts()
    {
        var recorder = Recorder();
        var a = Folder("a");
        var b = Folder("b");

        Assert.True(await recorder.RecordAsync(a, T0));
        Assert.Equal([new RecentFolder(a, T0)], RecentFolderStore.Read(ListPath));

        Assert.True(await recorder.RecordAsync(b + @"\", T0.AddMinutes(1)));   // Schlusstrenner zählt nicht
        Assert.Equal([new RecentFolder(b, T0.AddMinutes(1)), new RecentFolder(a, T0)], RecentFolderStore.Read(ListPath));

        // Derselbe Ordner in anderer Schreibweise rückt nach oben, ohne zweiten Eintrag.
        Assert.True(await recorder.RecordAsync(a.ToUpperInvariant(), T0.AddMinutes(2)));
        var list = RecentFolderStore.Read(ListPath);
        Assert.Equal(2, list.Count);
        Assert.True(RecentFolders.SamePath(a, list[0].Path));
        Assert.Equal(T0.AddMinutes(2), list[0].LastUsed);
        Assert.Equal(new RecentFolder(b, T0.AddMinutes(1)), list[1]);
    }

    [Fact]
    public async Task Vergessen_entfernt_nur_diesen_Ordner()
    {
        var recorder = Recorder();
        var a = Folder("a");
        var b = Folder("b");
        await recorder.RecordAsync(a, T0);
        await recorder.RecordAsync(b, T0.AddMinutes(1));

        Assert.True(await recorder.ForgetAsync(a.ToUpperInvariant() + @"\"));
        Assert.Equal([new RecentFolder(b, T0.AddMinutes(1))], RecentFolderStore.Read(ListPath));

        // Ein unbekannter Ordner ändert nichts, das Vergessen gelingt trotzdem (die Liste ist lesbar).
        Assert.True(await recorder.ForgetAsync(_dir.Combine("Projekte", "fehlt")));
        Assert.Equal([new RecentFolder(b, T0.AddMinutes(1))], RecentFolderStore.Read(ListPath));
    }

    [Fact]
    public async Task Gesperrt_oder_nicht_lesbar_ergibt_false_und_schreibt_nichts()
    {
        var recorder = Recorder();
        var a = Folder("a");
        await recorder.RecordAsync(a, T0);
        var before = File.ReadAllText(ListPath);

        // Ein anderer Thread hält den Mutex der Liste (ein anderes Cockpit schreibt gerade).
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var mutex = new Mutex(initiallyOwned: true, _mutex);
            held.Set();
            release.Wait(TimeSpan.FromSeconds(30));
            mutex.ReleaseMutex();
        });
        holder.Start();
        try
        {
            Assert.True(held.Wait(TimeSpan.FromSeconds(30)));
            Assert.False(await recorder.RecordAsync(Folder("b"), T0.AddMinutes(1)));
            Assert.False(await recorder.ForgetAsync(a));
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(TimeSpan.FromSeconds(30)));
        }
        Assert.Equal(before, File.ReadAllText(ListPath));

        // Am Ort der Datei liegt ein Ordner: nicht lesbar, nichts geändert.
        var blocked = _dir.Combine("blockiert", "recent-folders.json");
        Directory.CreateDirectory(blocked);
        var other = Recorder(path: blocked);
        Assert.False(await other.RecordAsync(a, T0));
        Assert.False(await other.ForgetAsync(a));
        Assert.True(Directory.Exists(blocked));
    }

    [Fact]
    public async Task Ein_Pfad_ohne_Laufwerk_wird_nicht_eingetragen()
    {
        var recorder = Recorder();
        await Assert.ThrowsAsync<ArgumentException>(() => recorder.RecordAsync(@"relativ\ordner", T0));
        Assert.False(File.Exists(ListPath));
    }

    [Fact]
    public async Task Ordner_fuer_die_Anzeige_mit_vorhanden_und_ohne_Branch()
    {
        var recorder = Recorder();
        var a = Folder("a");
        var gone = Folder("weg");
        await recorder.RecordAsync(gone, T0);
        await recorder.RecordAsync(a, T0.AddMinutes(1));
        Directory.Delete(gone);

        var quick = recorder.Views(withBranches: false);
        Assert.Equal([new StartFolderView(a, "a", null, T0.AddMinutes(1), true), new StartFolderView(gone, "weg", null, T0, false)],
                     quick);
        // Mit Branch: ohne git bleibt er leer; ein fehlender Ordner hat nie einen.
        Assert.Equal(quick, await recorder.ViewsAsync(withBranches: true));
        Assert.Empty(Recorder(path: _dir.Combine("leer", "recent-folders.json")).Views(withBranches: true));
    }

    [Fact]
    public async Task Sprungliste_nur_mit_der_Standard_Ordnerliste()
    {
        var a = Folder("a");
        await Recorder().RecordAsync(a, T0);

        // Eine Prüf-Ordnerliste zeigte sonst Prüfordner in der Sprungliste der echten exe.
        Assert.Null(await Recorder(testList: true).JumpEntriesAsync());
        Assert.True(Recorder(testList: true).IsTestList);

        var entries = await Recorder().JumpEntriesAsync();
        Assert.NotNull(entries);
        Assert.Equal(Flat(JumpListPlan.Build(RecentFolderStore.Read(ListPath), Directory.Exists)), Flat(entries));
        Assert.Equal(2, entries.Count);   // der Ordner und „Ordner öffnen …“
        Assert.False(Recorder().IsTestList);
        Assert.Equal(ListPath, Recorder().Path);
    }

    private static IEnumerable<string> Flat(IReadOnlyList<JumpEntry> entries) =>
        entries.Select(e => $"{e.Title}|{e.Description}|{string.Join(" ", e.Arguments)}|{e.Category}");

    [Fact]
    public async Task Ungueltige_Argumente()
    {
        Assert.Throws<ArgumentNullException>(() => new RecentFoldersRecorder(null!, false));
        Assert.Throws<ArgumentException>(() => new RecentFoldersRecorder("", false));
        Assert.Equal(TimeSpan.FromSeconds(2), RecentFoldersRecorder.MutexWait);   // wie bisher beim Eintragen
        var recorder = Recorder();
        await Assert.ThrowsAsync<ArgumentNullException>(() => recorder.RecordAsync(null!, T0));
        await Assert.ThrowsAsync<ArgumentNullException>(() => recorder.ForgetAsync(null!));
    }
}
