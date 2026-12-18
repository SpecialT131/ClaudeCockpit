// UpdateRestoreTests.cs – Tests für UpdateRestoreStore (restore.json: Serialize, Parse, Read, TryChange, Delete)
// Stand: 2026-12-17
using ClaudeCockpit.Core.Update;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class UpdateRestoreTests
{
    private const string Guid1 = "0b9a3c1e-5d2f-4a7b-9c10-1234567890ab";

    private static UpdateRestoreFile Sample() => new(
        [
            new UpdateRestoreEntry("4711-1795131913123", UpdateRestoreKind.Session, @"D:\Mein Projekt ä", Guid1, null, false, true,
                new PixelRect(-1910, 8, -410, 1308), new WindowPlacement(10, 20, 800, 600, true),
                ["--cockpit-update-data", @"C:\t\x"], null, true),
            new UpdateRestoreEntry("4712-1795131913124", UpdateRestoreKind.Attach, @"C:\p", AttachJob: "a1b2c3d4"),
            new UpdateRestoreEntry("4713-1795131913125", UpdateRestoreKind.Central, null),
            new UpdateRestoreEntry("4714-1795131913126", UpdateRestoreKind.Start, @"C:\p", Ended: true, StartArgs: ["--cockpit-start"]),
        ],
        ["--cockpit-language", "en"]);

    private static void AssertSame(UpdateRestoreFile a, UpdateRestoreFile b)
        => Assert.Equal(UpdateRestoreStore.Serialize(a), UpdateRestoreStore.Serialize(b));

    [Fact]
    public void Rundum_alle_Arten()
    {
        var file = Sample();
        var json = UpdateRestoreStore.Serialize(file);
        Assert.Contains("\"schema\":1", json);
        var back = UpdateRestoreStore.Parse(json);
        Assert.NotNull(back);
        Assert.Equal(file.TriggerTestArgs, back.TriggerTestArgs);
        Assert.Equal(file.Entries.Count, back.Entries.Count);
        for (var i = 0; i < file.Entries.Count; i++)
        {
            var a = file.Entries[i];
            var b = back.Entries[i];
            Assert.Equal((a.Key, a.Kind, a.Cwd, a.SessionId, a.AttachJob, a.Ended, a.ClaudeArgs, a.Frame, a.Placement, a.Completed),
                (b.Key, b.Kind, b.Cwd, b.SessionId, b.AttachJob, b.Ended, b.ClaudeArgs, b.Frame, b.Placement, b.Completed));
            Assert.Equal(a.TestArgs, b.TestArgs);
            Assert.Equal(a.StartArgs, b.StartArgs);
        }
        AssertSame(file, back);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nicht json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"schema\":2,\"entries\":[],\"triggerTestArgs\":[]}")]
    [InlineData("{\"schema\":\"1\",\"entries\":[]}")]
    [InlineData("{\"schema\":1,\"entries\":5}")]
    public void Kaputt_oder_anderes_Schema_gibt_null(string? json) => Assert.Null(UpdateRestoreStore.Parse(json));

    [Fact]
    public void Ein_ungueltiger_Eintrag_faellt_einzeln_weg()
    {
        var json = "{\"schema\":1,\"triggerTestArgs\":[],\"entries\":[{\"kind\":\"session\"},{\"key\":\"1-2\",\"kind\":\"unbekannt\"},"
                   + "{\"key\":\"3-4\",\"kind\":\"central\"}]}";
        var file = UpdateRestoreStore.Parse(json);
        Assert.NotNull(file);
        Assert.Equal(["3-4"], file.Entries.Select(e => e.Key));
    }

    [Fact]
    public void Read_ohne_Datei_ist_null()
    {
        using var dir = new TempDir();
        Assert.Null(UpdateRestoreStore.Read(UpdatePaths.ForTestData(dir.Root)));
    }

    [Fact]
    public void TryChange_legt_an_und_haengt_an()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(Path.Combine(dir.Root, "neu"));
        var entry1 = new UpdateRestoreEntry("1-1", UpdateRestoreKind.Central, null);
        var entry2 = new UpdateRestoreEntry("2-2", UpdateRestoreKind.Attach, @"C:\p", AttachJob: "abcd1234");

        UpdateRestoreFile? seen = new([], []);
        Assert.True(UpdateRestoreStore.TryChange(paths, f => { seen = f; return new UpdateRestoreFile([entry1], ["--cockpit-language", "de"]); }));
        Assert.Null(seen);   // die Datei fehlte
        Assert.True(File.Exists(paths.RestoreFile));

        Assert.True(UpdateRestoreStore.TryChange(paths, f => new UpdateRestoreFile([.. f!.Entries, entry2], f.TriggerTestArgs)));
        var read = UpdateRestoreStore.Read(paths);
        Assert.NotNull(read);
        Assert.Equal(["1-1", "2-2"], read.Entries.Select(e => e.Key));
        Assert.Equal(["--cockpit-language", "de"], read.TriggerTestArgs);

        UpdateRestoreStore.Delete(paths);
        Assert.False(File.Exists(paths.RestoreFile));
        UpdateRestoreStore.Delete(paths);   // fehlt: wirft nie
    }

    [Theory]
    [InlineData("{\"schema\":2,\"triggerTestArgs\":[],\"entries\":[]}")]
    [InlineData("{\"schema\":0,\"entries\":[]}")]
    public void TryChange_laesst_ein_fremdes_Schema_unberuehrt(string json)
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        File.WriteAllText(paths.RestoreFile, json);
        var before = File.ReadAllBytes(paths.RestoreFile);
        var called = false;
        Assert.False(UpdateRestoreStore.TryChange(paths, f => { called = true; return Sample(); }));
        Assert.False(called);
        Assert.Equal(before, File.ReadAllBytes(paths.RestoreFile));
    }

    [Fact]
    public void TryChange_ueberschreibt_eine_kaputte_Datei()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        File.WriteAllText(paths.RestoreFile, "kein json");
        UpdateRestoreFile? seen = Sample();
        Assert.True(UpdateRestoreStore.TryChange(paths, f => { seen = f; return Sample(); }));
        Assert.Null(seen);
        Assert.NotNull(UpdateRestoreStore.Read(paths));
    }

    [Fact]
    public void TryChange_gibt_false_wenn_der_Mutex_gehalten_wird()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var m = new Mutex(false, paths.RestoreMutexName);
            m.WaitOne();
            held.Set();
            release.Wait();
            m.ReleaseMutex();
        });
        holder.Start();
        held.Wait();
        try
        {
            Assert.False(UpdateRestoreStore.TryChange(paths, f => Sample()));
            Assert.False(File.Exists(paths.RestoreFile));
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    [Fact]
    public void TakeAndDelete_liest_und_loescht()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        Assert.Null(UpdateRestoreStore.TakeAndDelete(paths));   // fehlt: null
        Assert.True(UpdateRestoreStore.TryChange(paths, _ => Sample()));
        var taken = UpdateRestoreStore.TakeAndDelete(paths);
        Assert.NotNull(taken);
        AssertSame(Sample(), taken);
        Assert.False(File.Exists(paths.RestoreFile));
    }

    [Fact]
    public void TakeAndDelete_laesst_fremdes_Schema_liegen()
    {
        using var dir = new TempDir();
        var paths = UpdatePaths.ForTestData(dir.Root);
        File.WriteAllText(paths.RestoreFile, "{\"schema\":2,\"entries\":[]}");
        Assert.Null(UpdateRestoreStore.TakeAndDelete(paths));
        Assert.True(File.Exists(paths.RestoreFile));
    }
}
