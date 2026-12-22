// HiddenProjectStoreTests.cs – Datei der ausgeblendeten Projekte (HiddenProjectStore) und der Weg über RecentFoldersRecorder
// Stand: 2026-12-22
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class HiddenProjectStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    private readonly TempDir _dir = new();
    private readonly string _mutex = @"Local\ClaudeCockpit.Tests.HiddenProjects." + Guid.NewGuid().ToString("N");

    public void Dispose() => _dir.Dispose();

    private string ListPath => _dir.Combine("ClaudeCockpit", "recent-folders.json");

    private string HiddenPath => _dir.Combine("ClaudeCockpit", "hidden-projects.json");

    private RecentFoldersRecorder Recorder() => new(ListPath, testList: false, _mutex, TimeSpan.FromSeconds(10));

    private string Folder(string name)
    {
        var path = _dir.Combine("Projekte", name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void Die_Datei_liegt_neben_der_Ordnerliste()
    {
        Assert.Equal(@"D:\x\hidden-projects.json", HiddenProjectStore.PathBeside(@"D:\x\recent-folders.json"));
        Assert.Equal(@"D:\x\hidden-projects.json", HiddenProjectStore.PathBeside(@"D:\x\pruefliste.json"));
        Assert.Equal(@"Local\ClaudeCockpit.HiddenProjects", HiddenProjectStore.MutexName);
    }

    [Fact]
    public async Task Ausblenden_und_Einblenden_lassen_die_Ordnerliste_unveraendert()
    {
        var recorder = Recorder();
        var a = Folder("a");
        await recorder.RecordAsync(a, T0);
        var before = File.ReadAllBytes(ListPath);
        Assert.Empty(recorder.Hidden());

        Assert.True(await recorder.HideAsync(a.ToUpperInvariant() + @"\", T0.AddMinutes(1)));
        var hidden = Assert.Single(recorder.Hidden());
        Assert.True(RecentFolders.SamePath(a, hidden.Path));
        Assert.Equal(T0.AddMinutes(1), hidden.HiddenAt);
        Assert.Equal(before, File.ReadAllBytes(ListPath));
        Assert.True(File.Exists(HiddenPath));

        Assert.True(await recorder.UnhideAsync(a));
        Assert.Empty(recorder.Hidden());
        Assert.Equal(before, File.ReadAllBytes(ListPath));
    }

    [Fact]
    public async Task Eine_kaputte_Datei_ist_leer_und_wird_beim_Ausblenden_neu_geschrieben()
    {
        var a = Folder("a");
        Directory.CreateDirectory(_dir.Combine("ClaudeCockpit"));
        File.WriteAllText(HiddenPath, "{kaputt");
        Assert.Empty(Recorder().Hidden());

        Assert.True(await Recorder().HideAsync(a, T0));

        Assert.Equal([new HiddenProject(a, T0)], Recorder().Hidden());
    }

    [Fact]
    public async Task Eine_gesperrte_Datei_bleibt_wie_sie_ist()
    {
        var recorder = Recorder();
        await recorder.HideAsync(Folder("a"), T0);
        var before = File.ReadAllBytes(HiddenPath);

        using (new FileStream(HiddenPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(recorder.Hidden());
            Assert.False(await recorder.HideAsync(Folder("b"), T0));
            Assert.False(await recorder.UnhideAsync(Folder("a")));
        }

        Assert.Equal(before, File.ReadAllBytes(HiddenPath));
        Assert.Empty(Directory.GetFiles(_dir.Root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Die_Sprungliste_laesst_ausgeblendete_Ordner_aus()
    {
        var recorder = Recorder();
        var a = Folder("a");
        var b = Folder("b");
        await recorder.RecordAsync(a, T0);
        await recorder.RecordAsync(b, T0);
        await recorder.HideAsync(a, T0.AddMinutes(1));

        Assert.Equal([b], await JumpFoldersAsync(recorder));

        await recorder.RecordAsync(a, T0.AddMinutes(2));   // dort wieder gestartet
        Assert.Equal([a, b], await JumpFoldersAsync(recorder));
    }

    [Fact]
    public async Task Ungueltige_Argumente()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Recorder().HideAsync(null!, T0));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Recorder().UnhideAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => Recorder().HideAsync(@"relativ\ordner", T0));
        Assert.False(File.Exists(HiddenPath));
    }

    private static async Task<string[]> JumpFoldersAsync(RecentFoldersRecorder recorder) =>
        (await recorder.JumpEntriesAsync())!.Where(e => e.Category is not null).Select(e => e.Description).ToArray();
}
