// StoreGuardTests.cs – Store eines Hintergrund-Threads samt Fehlersperre (gemeinsam für Artefakt-Verzeichnis und Statistik)
// Zweck: Das Öffnen, Schließen nach Fehlern, die Fehlerzeilen und die
//        Sperre standen wörtlich in ArtifactCatalogService und StatsService; jetzt steht die Regel einmal in StoreGuard (Core):
//          - Open öffnet einmal und merkt „berührt“; StepSucceeded hebt die Sperre nur nach einem Schritt mit dem Store auf;
//          - belegt (SQLITE_BUSY, SQLITE_LOCKED, auch erweiterte Codes) behält den Store, jeder andere Fehler schließt ihn, während
//            eines Laufs erst mit CloseAfterScan;
//          - Fail nach der Schranke (die ersten 3, dann jede 100.), ShouldLog zählt in derselben Schranke;
//          - Failed setzt die Sperre (10 s, in Folge doppelt), Release meldet einen Fehler beim Schließen ohne Schranke, Close
//            schweigt.
// Stand: 2026-11-24
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StoreGuardTests
{
    private sealed class FakeStore(bool throwOnDispose = false) : IDisposable
    {
        public int Disposed { get; private set; }

        public void Dispose()
        {
            Disposed++;
            if (throwOnDispose) throw new InvalidOperationException("kaputt");
        }
    }

    private sealed class Harness
    {
        public readonly List<FakeStore> Opened = [];
        public readonly List<string> Errors = [];
        public readonly ArtifactCatalogSchedule Schedule = new();
        public bool ThrowOnDispose;
        public readonly StoreGuard<FakeStore> Guard;

        public Harness() => Guard = new StoreGuard<FakeStore>(Open, Schedule, Errors.Add);

        private FakeStore Open()
        {
            var store = new FakeStore(ThrowOnDispose);
            Opened.Add(store);
            return store;
        }
    }

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Open_oeffnet_einmal_und_liefert_denselben_Store()
    {
        var h = new Harness();
        Assert.Null(h.Guard.Current);
        var first = h.Guard.Open();
        var second = h.Guard.Open();
        Assert.Same(first, second);
        Assert.Same(first, h.Guard.Current);
        Assert.Single(h.Opened);
    }

    [Theory]
    [InlineData(5)]       // SQLITE_BUSY
    [InlineData(6)]       // SQLITE_LOCKED
    [InlineData(517)]     // SQLITE_BUSY_SNAPSHOT (5 | 2 << 8)
    [InlineData(262)]     // SQLITE_LOCKED_SHAREDCACHE (6 | 1 << 8)
    public void Belegt_behaelt_den_Store(int code)
    {
        var h = new Harness();
        var store = h.Guard.Open();
        h.Guard.StoreFailed(new SqliteException("belegt", code), log: true);
        Assert.Same(store, h.Guard.Current);
        Assert.Equal(0, store.Disposed);
        Assert.Equal(["SqliteException"], h.Errors);
    }

    [Fact]
    public void Anderer_Fehler_schliesst_den_Store_und_das_naechste_Open_oeffnet_neu()
    {
        var h = new Harness();
        var store = h.Guard.Open();
        h.Guard.StoreFailed(new SqliteException("kaputt", 11), log: false);   // SQLITE_CORRUPT
        Assert.Null(h.Guard.Current);
        Assert.Equal(1, store.Disposed);
        Assert.Empty(h.Errors);                                                // ohne log keine Zeile
        Assert.NotSame(store, h.Guard.Open());
        Assert.Equal(2, h.Opened.Count);

        h.Guard.StoreFailed(new IOException("weg"), log: true);
        Assert.Null(h.Guard.Current);
        Assert.Equal(["IOException"], h.Errors);
    }

    [Fact]
    public void Waehrend_eines_Laufs_schliesst_erst_CloseAfterScan()
    {
        var h = new Harness();
        var store = h.Guard.Open();
        h.Guard.Scanning = true;
        h.Guard.StoreFailed(new UnauthorizedAccessException(), log: true);
        Assert.Same(store, h.Guard.Current);                                   // der Leser hält ihn noch
        Assert.Equal(0, store.Disposed);
        h.Guard.Scanning = false;
        h.Guard.CloseAfterScan();
        Assert.Null(h.Guard.Current);
        Assert.Equal(1, store.Disposed);

        var next = h.Guard.Open();
        h.Guard.CloseAfterScan();                                              // ohne Fehler im Lauf: nichts
        Assert.Same(next, h.Guard.Current);
    }

    [Fact]
    public void Belegt_waehrend_eines_Laufs_schliesst_auch_danach_nicht()
    {
        var h = new Harness();
        var store = h.Guard.Open();
        h.Guard.Scanning = true;
        h.Guard.StoreFailed(new SqliteException("belegt", 5), log: false);
        h.Guard.Scanning = false;
        h.Guard.CloseAfterScan();
        Assert.Same(store, h.Guard.Current);
        Assert.Equal(0, store.Disposed);
    }

    [Fact]
    public void Fehler_des_Stores_sind_genau_vier_Arten()
    {
        Assert.True(StoreGuard.IsFailure(new SqliteException("x", 1)));
        Assert.True(StoreGuard.IsFailure(new IOException()));
        Assert.True(StoreGuard.IsFailure(new FileNotFoundException()));        // abgeleitet von IOException
        Assert.True(StoreGuard.IsFailure(new UnauthorizedAccessException()));
        Assert.True(StoreGuard.IsFailure(new ObjectDisposedException("store")));
        Assert.False(StoreGuard.IsFailure(new InvalidOperationException()));
        Assert.False(StoreGuard.IsFailure(new ArgumentException()));
    }

    [Fact]
    public void Fail_nach_der_Schranke_und_ShouldLog_zaehlt_mit()
    {
        var h = new Harness();
        for (var i = 0; i < 3; i++) h.Guard.Fail(new IOException());
        Assert.Equal(3, h.Errors.Count);
        Assert.False(h.Guard.ShouldLog());                                      // der 4. Fehler: still
        for (var i = 5; i < 100; i++) h.Guard.Fail(new IOException());
        Assert.Equal(3, h.Errors.Count);
        h.Guard.Fail(new InvalidOperationException());                          // der 100.
        Assert.Equal(["IOException", "IOException", "IOException", "InvalidOperationException"], h.Errors);
    }

    [Fact]
    public void Failed_sperrt_und_StepSucceeded_hebt_nur_nach_einem_Schritt_mit_dem_Store_auf()
    {
        var h = new Harness();
        Assert.Equal(S(10), h.Guard.Failed(S(0)));
        Assert.Equal(S(20), h.Guard.Failed(S(10)));                             // in Folge doppelt
        Assert.Equal(S(20), h.Schedule.StoreWait(S(10)));

        h.Guard.StartStep();
        h.Guard.StepSucceeded();                                                // ohne Store: die Sperre bleibt
        Assert.Equal(S(20), h.Schedule.StoreWait(S(10)));

        h.Guard.StartStep();
        h.Guard.Open();
        h.Guard.StepSucceeded();
        Assert.Null(h.Schedule.StoreWait(S(10)));
        Assert.Equal(S(10), h.Guard.Failed(S(10)));                             // wieder ab 10 s
    }

    [Fact]
    public void Release_meldet_einen_Fehler_beim_Schliessen_Close_schweigt()
    {
        var h = new Harness { ThrowOnDispose = true };
        h.Guard.Open();
        h.Guard.Close();
        Assert.Null(h.Guard.Current);
        Assert.Empty(h.Errors);

        h.Guard.Open();
        h.Guard.Release();
        Assert.Null(h.Guard.Current);
        Assert.Equal(["InvalidOperationException"], h.Errors);

        h.Guard.Release();                                                      // ohne Store: nichts
        Assert.Single(h.Errors);
        Assert.Equal(2, h.Opened.Count);
        Assert.All(h.Opened, s => Assert.Equal(1, s.Disposed));
    }
}
