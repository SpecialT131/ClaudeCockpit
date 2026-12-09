// RecentFolderStoreTests.cs – Datei der gemeinsamen Ordnerliste unter einem benannten Mutex (RecentFolderStore)
// Stand: 2026-11-09
using System.Collections.Concurrent;
using System.Text;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class RecentFolderStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 9, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(100);

    private const string OneEntry = """{"folders":[{"path":"C:\\a","lastUsed":"2026-11-09T09:00:00.000Z"}]}""";

    /// <summary>Eigener Mutex je Test, damit kein Test ein laufendes Cockpit oder einen anderen Test trifft.</summary>
    private static string NewMutexName() => @"Local\ClaudeCockpit.Tests.RecentFolders." + Guid.NewGuid().ToString("N");

    private static Func<IReadOnlyList<RecentFolder>, IReadOnlyList<RecentFolder>> Touch(string path, DateTimeOffset now) =>
        list => RecentFolders.Touch(list, path, now);

    private static string[] TmpFiles(TempDir dir) => Directory.GetFiles(dir.Root, "*.tmp", SearchOption.AllDirectories);

    [Fact]
    public void Update_legt_die_Datei_an()
    {
        using var dir = new TempDir();
        var path = dir.Combine("ClaudeCockpit", "recent-folders.json");   // Ordner fehlt noch
        var mutex = NewMutexName();

        var first = RecentFolderStore.Update(path, Touch(@"C:\Projekt\", T0), Wait, mutex);

        Assert.Equal([new RecentFolder(@"C:\Projekt", T0)], first);
        Assert.Equal("""{"folders":[{"path":"C:\\Projekt","lastUsed":"2026-11-09T09:00:00.000Z"}]}""", File.ReadAllText(path));
        Assert.Equal((byte)'{', File.ReadAllBytes(path)[0]);   // ohne BOM
        Assert.Equal(first, RecentFolderStore.Read(path));

        // Ein zweiter Ordner kommt nach oben, der erste bleibt.
        var second = RecentFolderStore.Update(path, Touch(@"D:\Zweiter", T0.AddMinutes(1)), Wait, mutex);
        Assert.Equal([new RecentFolder(@"D:\Zweiter", T0.AddMinutes(1)), new RecentFolder(@"C:\Projekt", T0)], second);
        Assert.Equal(second, RecentFolderStore.Read(path));

        // Remove über denselben Weg.
        var removed = RecentFolderStore.Update(path, l => RecentFolders.Remove(l, @"d:\zweiter\"), Wait, mutex);
        Assert.Equal([new RecentFolder(@"C:\Projekt", T0)], removed);
        Assert.Equal(removed, RecentFolderStore.Read(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Gleichzeitige_Updates_verlieren_keinen_Eintrag()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        using var start = new Barrier(2);
        var errors = new ConcurrentQueue<Exception>();
        var failed = 0;

        Thread Worker(string prefix) => new(() =>
        {
            try
            {
                if (!start.SignalAndWait(Wait)) throw new TimeoutException("Barriere");
                for (var i = 0; i < 10; i++)
                {
                    if (RecentFolderStore.Update(path, Touch($@"C:\{prefix}{i}", T0.AddSeconds(i)), Wait, mutex) is null)
                        Interlocked.Increment(ref failed);
                }
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        });

        var a = Worker("a");
        var b = Worker("b");
        a.Start();
        b.Start();
        Assert.True(a.Join(Wait));
        Assert.True(b.Join(Wait));

        Assert.Empty(errors);
        Assert.Equal(0, Volatile.Read(ref failed));
        var expected = Enumerable.Range(0, 10).SelectMany(i => new[] { $@"C:\a{i}", $@"C:\b{i}" }).Order(StringComparer.Ordinal);
        Assert.Equal(expected, RecentFolderStore.Read(path).Select(f => f.Path).Order(StringComparer.Ordinal));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Update_wartet_auf_ein_laufendes_Update()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        using var inside = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var errors = new ConcurrentQueue<Exception>();
        IReadOnlyList<RecentFolder>? first = null;
        IReadOnlyList<RecentFolder>? second = null;

        var firstThread = new Thread(() =>
        {
            try
            {
                first = RecentFolderStore.Update(path, list =>
                {
                    inside.Set();
                    release.Wait(Wait);
                    return RecentFolders.Touch(list, @"C:\erster", T0);
                }, Wait, mutex);
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        });
        var secondThread = new Thread(() =>
        {
            try
            {
                second = RecentFolderStore.Update(path, Touch(@"C:\zweiter", T0.AddMinutes(1)), Wait, mutex);
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        });

        try
        {
            firstThread.Start();
            Assert.True(inside.Wait(Wait));   // das erste Update hält den Mutex und steht in change
            secondThread.Start();
            // Probe, keine Synchronisation: Solange das erste den Mutex hält, kann das zweite nicht fertig werden.
            Assert.False(secondThread.Join(TimeSpan.FromMilliseconds(200)));
        }
        finally
        {
            release.Set();
        }
        Assert.True(firstThread.Join(Wait));
        Assert.True(secondThread.Join(Wait));

        Assert.Empty(errors);
        Assert.Equal([new RecentFolder(@"C:\erster", T0)], first);
        // Das zweite hat erst nach dem Schreiben des ersten gelesen.
        Assert.Equal([new RecentFolder(@"C:\zweiter", T0.AddMinutes(1)), new RecentFolder(@"C:\erster", T0)], second);
        Assert.Equal(second, RecentFolderStore.Read(path));
    }

    [Fact]
    public void Read_ohne_Datei_ist_leer()
    {
        using var dir = new TempDir();

        Assert.Empty(RecentFolderStore.Read(dir.Combine("recent-folders.json")));
        Assert.Empty(RecentFolderStore.Read(dir.Combine("fehlt", "recent-folders.json")));

        Assert.Empty(Directory.GetFileSystemEntries(dir.Root));   // Lesen legt nichts an
        Assert.Throws<ArgumentNullException>(() => RecentFolderStore.Read(null!));
    }

    [Fact]
    public void Read_liest_BOM_und_wertet_kaputte_oder_zu_grosse_Dateien_als_leer()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var expected = new RecentFolder(@"C:\a", T0);

        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(OneEntry)]);
        Assert.Equal([expected], RecentFolderStore.Read(path));

        File.WriteAllText(path, "{kaputt");
        Assert.Empty(RecentFolderStore.Read(path));

        File.WriteAllText(path, "[1,2]");
        Assert.Empty(RecentFolderStore.Read(path));

        File.WriteAllBytes(path, [0xFF, 0xFE, 0x00, 0x7B]);   // kein UTF-8
        Assert.Empty(RecentFolderStore.Read(path));

        // Grenze 256 KiB: genau 256 KiB werden gelesen, ein Byte mehr nicht.
        File.WriteAllText(path, OneEntry + new string(' ', 256 * 1024 - OneEntry.Length));
        Assert.Equal([expected], RecentFolderStore.Read(path));
        File.WriteAllText(path, OneEntry + new string(' ', 256 * 1024 - OneEntry.Length + 1));
        Assert.Empty(RecentFolderStore.Read(path));

        // Ein Ordner statt einer Datei: leer, keine Ausnahme.
        var folder = dir.Combine("ordner.json");
        Directory.CreateDirectory(folder);
        Assert.Empty(RecentFolderStore.Read(folder));
    }

    [Fact]
    public void Update_ueberschreibt_eine_kaputte_oder_zu_grosse_Datei()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        var expectedText = """{"folders":[{"path":"C:\\neu","lastUsed":"2026-11-09T09:00:00.000Z"}]}""";

        File.WriteAllText(path, "{kaputt");
        Assert.Equal([new RecentFolder(@"C:\neu", T0)], RecentFolderStore.Update(path, Touch(@"C:\neu", T0), Wait, mutex));
        Assert.Equal(expectedText, File.ReadAllText(path));

        File.WriteAllText(path, OneEntry + new string(' ', 256 * 1024));
        Assert.Equal([new RecentFolder(@"C:\neu", T0)], RecentFolderStore.Update(path, Touch(@"C:\neu", T0), Wait, mutex));
        Assert.Equal(expectedText, File.ReadAllText(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Update_schreibt_nur_bei_einer_Aenderung()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        RecentFolderStore.Update(path, Touch(@"C:\a", T0), Wait, mutex);
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);

        Assert.Equal([new RecentFolder(@"C:\a", T0)], RecentFolderStore.Update(path, l => l, Wait, mutex));

        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Update_liefert_null_wenn_der_Mutex_belegt_bleibt()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        RecentFolderStore.Update(path, Touch(@"C:\vorher", T0), Wait, mutex);
        var before = File.ReadAllBytes(path);

        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Exception? holderError = null;
        // Eigener Thread: Der Mutex gehört dem Thread, der ihn hält; der Test-Thread bekäme ihn sonst erneut.
        var holder = new Thread(() =>
        {
            try
            {
                using var m = new Mutex(initiallyOwned: false, mutex);
                if (!m.WaitOne(Wait)) throw new TimeoutException("Mutex");
                held.Set();
                release.Wait(Wait);
                m.ReleaseMutex();
            }
            catch (Exception e)
            {
                holderError = e;
                held.Set();
            }
        });
        holder.Start();
        try
        {
            Assert.True(held.Wait(Wait));
            Assert.Null(holderError);
            var called = false;
            IReadOnlyList<RecentFolder>? result = [];

            var error = Record.Exception(() => result = RecentFolderStore.Update(
                path, l => { called = true; return RecentFolders.Touch(l, @"C:\neu", T0); }, Short, mutex));

            Assert.Null(error);
            Assert.Null(result);
            Assert.False(called);
            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            release.Set();
            Assert.True(holder.Join(Wait));
        }

        Assert.Null(holderError);
        Assert.NotNull(RecentFolderStore.Update(path, Touch(@"C:\neu", T0), Wait, mutex));   // danach wieder frei
    }

    [Fact]
    public void Verlassener_Mutex_zaehlt_als_erworben()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        // Ein Thread endet, während er den Mutex hält (wie ein abgestürztes Cockpit): Windows meldet ihn als verlassen.
        // Das Objekt lebt außerhalb des Threads weiter, damit kein Finalizer den Griff vorher schließt.
        Mutex? held = null;
        var owner = new Thread(() => { held = new Mutex(initiallyOwned: false, mutex); held.WaitOne(); });
        owner.Start();
        Assert.True(owner.Join(Wait));

        Assert.Equal([new RecentFolder(@"C:\a", T0)], RecentFolderStore.Update(path, Touch(@"C:\a", T0), Wait, mutex));
        Assert.Equal(2, RecentFolderStore.Update(path, Touch(@"C:\b", T0), Wait, mutex)?.Count);   // danach wieder frei
        GC.KeepAlive(held);
        held?.Dispose();
    }

    [Fact]
    public void Update_liefert_null_bei_gesperrter_Datei()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        RecentFolderStore.Update(path, Touch(@"C:\vorher", T0), Wait, mutex);
        var before = File.ReadAllBytes(path);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var called = false;
            Assert.Null(RecentFolderStore.Update(path, l => { called = true; return l; }, Wait, mutex));
            Assert.False(called);                            // nicht lesbar: nichts ändern, nichts schreiben
            Assert.Empty(RecentFolderStore.Read(path));      // Read wertet sie als leer
        }

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));
    }

    [Fact]
    public void Update_liefert_null_wenn_die_Datei_nicht_ersetzt_werden_kann()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();
        RecentFolderStore.Update(path, Touch(@"C:\vorher", T0), Wait, mutex);
        var before = File.ReadAllBytes(path);

        // Lesbar, aber ohne FileShare.Delete geöffnet: File.Move kann sie nicht ersetzen (nach drei Wiederholungen).
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Null(RecentFolderStore.Update(path, Touch(@"C:\neu", T0), Wait, mutex));
        }

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(TmpFiles(dir));                          // die temporäre Datei ist wieder gelöscht
    }

    [Fact]
    public void Ausnahme_aus_change_geht_durch_und_gibt_den_Mutex_frei()
    {
        using var dir = new TempDir();
        var path = dir.Combine("recent-folders.json");
        var mutex = NewMutexName();

        Assert.Throws<InvalidOperationException>(() =>
            RecentFolderStore.Update(path, _ => throw new InvalidOperationException("Test"), Wait, mutex));
        Assert.False(File.Exists(path));

        // Ein anderer Thread erhält den Mutex sofort (sonst bliebe er bis zum Ende des Test-Threads belegt).
        IReadOnlyList<RecentFolder>? result = null;
        var other = new Thread(() => result = RecentFolderStore.Update(path, Touch(@"C:\a", T0), Short, mutex));
        other.Start();
        Assert.True(other.Join(Wait));
        Assert.Equal([new RecentFolder(@"C:\a", T0)], result);
    }

    [Fact]
    public void DefaultPath_und_MutexName()
    {
        Assert.Equal(@"C:\Users\Owner\AppData\Local\ClaudeCockpit\recent-folders.json",
                     RecentFolderStore.DefaultPath(@"C:\Users\Owner\AppData\Local"));
        Assert.Equal(@"Local\ClaudeCockpit.RecentFolders", RecentFolderStore.MutexName);
    }
}
