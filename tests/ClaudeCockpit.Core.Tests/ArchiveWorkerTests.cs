// ArchiveWorkerTests.cs – Kern des Archivdienstes
// Zweck: Run auf einem eigenen Thread mit stehender Uhr (Läufe nur auf Anfrage), Quelle und Orte in TempDir, nie im
//        echten ~/.claude oder %LOCALAPPDATA%: Anfrage während der Übernahme (unterbricht, läuft weiter), Stop mit
//        wartender Anfrage, gescheitertes und abgebrochenes Verschieben, erfolgreiches Verschieben, Ziel in
//        Claudes Ordner, ApplyConfig während der Übernahme, ausgeschaltetes
//        Archiv, fehlende Quelle, Packen je Ort ein Ergebnis. Nachprüfung: Abbruch beim Öffnen,
//        Tausch des Index vor der Meldung, Farbwechsel und hin-und-zurück, Öffnen erst nach 5 s, Neuversuch
//        bei ausgeschaltetem Archiv, korrigierter Tippfehler. ungültiger Wert
//        von --cockpit-archive-source.
//        WorkerBed mit autoDefault, defaultFree, Default und Entries (Stufe je Zeile) für
//        ArchiveWorkerDefaultTests; die Tests hier laufen wie bisher ohne automatischen Standardort.
// Stand: 2026-12-07
using System.Collections.Concurrent;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveWorkerTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Anfrage_waehrend_der_Uebernahme_unterbricht_und_laeuft_weiter()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Session("s2", "Zweitfisch");
        Task<ArchiveMoveResult>? request = null;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase == ArchiveProgress.Copy && request is null)
                request = bed.Worker.MoveAsync(bed.Tmp.Combine("gibt-es-nicht"), bed.Tmp.Combine("ziel"));
        };
        bed.Start();

        bed.TickUntil(() => bed.Hits("Erstfisch") == 1 && bed.Hits("Zweitfisch") == 1);

        Assert.NotNull(request);
        var answered = await request!.WaitAsync(Patience);
        Assert.Equal(ArchiveMover.MissingError, answered.Error);
        Assert.Contains(bed.Log, l => l.Contains("Übernahme unterbrochen", StringComparison.Ordinal));
    }

    [Fact]
    public void Stop_mit_wartender_Anfrage_haengt_nicht()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Session("s2", "Zweitfisch");
        Task<ArchiveMoveResult>? waiting = null;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveProgress.Copy || waiting is not null) return;
            waiting = bed.Worker.MoveAsync(bed.Folder, bed.Tmp.Combine("ziel"));
            bed.Worker.Stop();
        };
        bed.Start();
        bed.Worker.RequestSync();

        Assert.True(bed.Thread!.Join(Patience));
        Assert.NotNull(waiting);
        Assert.True(SpinWait.SpinUntil(() => waiting!.IsCompleted, Patience));
        Assert.True(waiting!.IsCanceled);
        Assert.Equal(ArchiveStatus.OffPhase, bed.Worker.Status.Phase);
        Assert.False(bed.Worker.IsRunning);
        Assert.Empty(bed.Worker.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2)).Sessions);
        var late = bed.Worker.MoveAsync(bed.Folder, bed.Tmp.Combine("ziel"));
        Assert.True(late.IsFaulted);
        bed.Worker.Dispose();
        bed.Worker.RequestSync();   // nach Dispose kein Wurf
        bed.Worker.ApplyConfig(bed.Config);
    }

    [Fact]
    public async Task Gescheitertes_und_abgebrochenes_Verschieben_laesst_den_Ort_schreibend()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Session("s2", "Zweitfisch");
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1);
        var occupied = bed.Tmp.Combine("besetzt");
        using (ArchiveStore.Open(occupied)) { }

        var failed = await bed.Worker.MoveAsync(bed.Folder, occupied);

        Assert.Equal(ArchiveMover.TargetArchiveError, failed.Error);
        Assert.Null(ArchiveLock.TryAcquire(bed.Folder));   // Sperre nie abgegeben
        Assert.Single(bed.Worker.LiveIndexes);
        Assert.Equal(1, bed.Hits("Erstfisch"));

        using var cancel = new CancellationTokenSource();
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase == ArchiveMover.MovePhase) cancel.Cancel();
        };
        var target = bed.Tmp.Combine("neu");
        var cancelled = bed.Worker.MoveAsync(bed.Folder, target, cancel.Token);

        Assert.True(SpinWait.SpinUntil(() => cancelled.IsCompleted, Patience));
        Assert.True(cancelled.IsCanceled);
        bed.Worker.ProgressHook = null;
        bed.Session("s3", "Drittfisch");
        bed.TickUntil(() => bed.Hits("Drittfisch") == 1);   // schreibt weiter
        Assert.Null(ArchiveLock.TryAcquire(bed.Folder));
        Assert.False(File.Exists(Path.Combine(target, ArchiveStore.DatabaseFileName)));
    }

    [Fact]
    public async Task Verschieben_gibt_den_alten_Ort_frei()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1);
        var target = bed.Tmp.Combine("neu");

        var moved = await bed.Worker.MoveAsync(bed.Folder, target);

        Assert.Null(moved.Error);
        Assert.True(moved.Files > 0);
        Assert.False(Directory.Exists(bed.Folder));   // archive.lock und leerer Ordner weg
        bed.Tick();
        Assert.False(Directory.Exists(bed.Folder));   // öffnet sich in dieser Sitzung nicht wieder
        Assert.Empty(bed.Worker.Status.Busy);         // nicht „ein anderes Cockpit“
        Assert.Empty(bed.Worker.Status.Unreachable);
    }

    [Fact]
    public async Task Ziel_in_Claudes_Ordner_legt_nichts_an()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch");
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1);
        var target = Path.Combine(bed.Claude, "archiv");

        var r = await bed.Worker.MoveAsync(bed.Folder, target);

        Assert.Equal(ArchiveMover.UnderClaudeError, r.Error);
        Assert.False(Directory.Exists(target));
        Assert.Null(ArchiveLock.TryAcquire(bed.Folder));
        Assert.Single(bed.Worker.LiveIndexes);
    }

    [Fact]
    public void ApplyConfig_waehrend_der_Uebernahme_wirkt_sofort()
    {
        using var bed = new WorkerBed();
        for (var i = 1; i <= 4; i++) bed.Session($"s{i}", $"Fisch{i}a");
        var second = bed.Tmp.Combine("ort2");
        var applied = false;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveProgress.Copy || applied) return;
            applied = true;
            bed.Worker.ApplyConfig(bed.Config with { ArchiveFolder = second });
        };
        bed.Start();

        bed.TickUntil(() => Directory.Exists(Path.Combine(second, "sessions"))
                            && Directory.GetFiles(Path.Combine(second, "sessions"), "*.jsonl", SearchOption.AllDirectories).Length == 4);

        var old = Directory.Exists(Path.Combine(bed.Folder, "sessions"))
            ? Directory.GetFiles(Path.Combine(bed.Folder, "sessions"), "*.jsonl", SearchOption.AllDirectories).Length
            : 0;
        Assert.True(old < 4, $"am alten Ort {old} Kopien");
        using var free = ArchiveLock.TryAcquire(bed.Folder);   // der alte Ort ist nur noch lesend: keine Sperre
        Assert.NotNull(free);
        Assert.Equal(2, bed.Worker.LiveIndexes.Count);
    }

    [Fact]
    public void Ausgeschaltet_bleiben_die_Orte_lesbar_ohne_Uebernahme()
    {
        using var first = new WorkerBed();
        first.Session("s1", "Erstfisch");
        first.Start();
        first.TickUntil(() => first.Hits("Erstfisch") == 1);
        first.StopAndJoin();
        using var bed = first.Reuse(first.Config with { ArchiveEnabled = false });
        bed.Session("s2", "Zweitfisch");
        bed.Start();

        bed.Worker.RequestSync();   // Orte sofort
        Assert.True(SpinWait.SpinUntil(() => bed.Worker.LiveIndexes.Count == 1, Patience));
        var preview = bed.Worker.Preview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2));   // Rundlauf durch die Schleife

        Assert.Equal(ArchivePacker.EmptyRefusal, preview.Refusal?.Text);
        Assert.Equal(1, bed.Hits("Erstfisch"));
        Assert.Equal(0, bed.Hits("Zweitfisch"));   // keine Übernahme
        Assert.Equal(ArchiveStatus.OffPhase, bed.Worker.Status.Phase);
        Assert.False(File.Exists(Path.Combine(bed.Folder, "sessions", "C--P", "s2.jsonl")));
    }

    [Fact]
    public void Fehlende_Quelle_wird_gemeldet()
    {
        using var bed = new WorkerBed(sourceMissing: true);
        bed.Start();

        bed.Tick();

        Assert.Equal(bed.SourceOption, bed.Worker.Status.InvalidSource);
        Assert.Contains(bed.Log, l => l.Contains("Quelle fehlt", StringComparison.Ordinal));
    }

    [Fact]
    public void Ungueltige_Quelle_aus_der_Option_wird_beim_Start_gemeldet_und_nichts_uebernommen()
    {
        const string option = @"relativ\quelle";
        Assert.Null(ClaudeHome.ProjectsDir(option, _ => null));
        using var bed = new WorkerBed(invalidOption: option);
        bed.Session("s1", "Erstfisch", old: true);
        bed.Start();

        bed.Tick();

        Assert.Single(bed.Log, l => l == "Archiv: Quelle aus --cockpit-archive-source ungültig; es wird nichts übernommen.");
        Assert.Equal(option, bed.Worker.Status.InvalidSource);
        Assert.False(Directory.Exists(Path.Combine(bed.Folder, "sessions")));
    }

    [Fact]
    public async Task Packen_liefert_je_Ort_ein_Ergebnis()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch", old: true);
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1 && bed.Worker.Status.Completeness >= 1);
        var day = WorkerBed.OldDay;

        Assert.Equal(["s1"], bed.Worker.Preview(day, day).Sessions);
        var results = await bed.Worker.PackAsync(day, day);

        var result = Assert.Single(results);
        Assert.Equal(1, result.Sessions);
        Assert.False(result.Cancelled);
        Assert.True(File.Exists(result.ZipPath));
        Assert.Equal(0, bed.Hits("Erstfisch"));
        Assert.Equal(1, bed.Worker.Status.PackedCount);
    }

    // Bricht der Aufrufer das Öffnen ab, gibt der Dienst das schon geöffnete Archiv frei (sonst scheiterte
    // das Verschieben an der offenen Datenbank neben dem Zip).
    [Fact]
    public async Task Abbruch_beim_Oeffnen_gibt_das_gepackte_Archiv_frei()
    {
        using var bed = new WorkerBed();
        bed.Session("s1", "Erstfisch", old: true);
        bed.Start();
        bed.TickUntil(() => bed.Hits("Erstfisch") == 1 && bed.Worker.Status.Completeness >= 1);
        var zip = Assert.Single(await bed.Worker.PackAsync(WorkerBed.OldDay, WorkerBed.OldDay)).ZipPath;
        using (await bed.Worker.OpenPackedAsync(zip)) { }   // baut den Index neben dem Zip
        using var cancel = new CancellationTokenSource();
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase == ArchiveStatus.IdlePhase) cancel.Cancel();   // am Ende des Öffnens, vor der Rückgabe
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bed.Worker.OpenPackedAsync(zip, cancel.Token));

        bed.Worker.ProgressHook = null;
        var moved = await bed.Worker.MoveAsync(bed.Folder, bed.Tmp.Combine("neu"));
        Assert.Null(moved.Error);
    }

    // Beim Übernehmen der Sperre steht der geschlossene, nur lesende Index nie mehr in LiveIndexes.
    [Fact]
    public void Uebernommene_Sperre_tauscht_den_Index_vor_der_Meldung()
    {
        using var bed = new WorkerBed();
        using (ArchiveStore.Open(bed.Folder)) { }
        var other = ArchiveLock.TryAcquire(bed.Folder);
        var stale = 0;
        bed.OnLog = text =>
        {
            if (!text.Contains("schreibend", StringComparison.Ordinal)) return;
            foreach (var index in bed.Worker.LiveIndexes)
            {
                try
                {
                    _ = index.Completeness;
                }
                catch (ObjectDisposedException)
                {
                    stale++;
                }
            }
        };
        bed.Start();
        bed.Tick();
        Assert.Single(bed.Worker.LiveIndexes);   // nur lesend
        other!.Dispose();

        bed.Tick();

        Assert.Contains(bed.Log, l => l.Contains("Ablageort 1 schreibend", StringComparison.Ordinal));
        Assert.Equal(0, stale);
        Assert.Null(ArchiveLock.TryAcquire(bed.Folder));
    }

    // Ein Farbwechsel (kein Archiv-Schlüssel) bricht die Übernahme nicht ab.
    [Fact]
    public void Farbwechsel_bricht_die_Uebernahme_nicht_ab()
    {
        using var bed = new WorkerBed();
        for (var i = 1; i <= 4; i++) bed.Session($"s{i}", $"Farbfisch{i}");
        var applied = false;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveProgress.Copy || applied) return;
            applied = true;
            bed.Worker.ApplyConfig(bed.Config with { Theme = "light" });
        };
        bed.Start();

        bed.Tick();

        Assert.True(applied);
        Assert.DoesNotContain(bed.Log, l => l.Contains("unterbrochen", StringComparison.Ordinal));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(bed.Folder, "sessions"), "*.jsonl", SearchOption.AllDirectories).Length);
    }

    // Bricht eine Änderung das Nachführen ab, läuft der Rest gleich weiter – auch wenn die Orte am Ende dieselben sind
    // (hin und zurück), also ohne neuen Takt der Konfiguration.
    [Fact]
    public void Abgebrochenes_Nachfuehren_laeuft_gleich_weiter()
    {
        using var bed = new WorkerBed();
        for (var i = 1; i <= 4; i++) bed.Session($"s{i}", $"Nachfisch{i}");
        var applied = false;
        bed.Worker.ProgressHook = p =>
        {
            if (p.Phase != ArchiveIndex.IndexPhase || applied) return;
            applied = true;
            bed.Worker.ApplyConfig(bed.Config with { ArchiveFormerFolders = [bed.Tmp.Combine("alt")] });
            bed.Worker.ApplyConfig(bed.Config);
        };
        bed.Start();

        bed.Worker.RequestSync();   // ein einziger Anstoß; die Uhr steht

        Assert.True(SpinWait.SpinUntil(() => Enumerable.Range(1, 4).All(i => bed.Hits($"Nachfisch{i}") == 1), Patience),
            string.Join(" | ", bed.Log));
        Assert.True(applied);
    }

    // Orte öffnen erst 5 s nach dem Start, auch ausgeschaltet.
    [Fact]
    public void Orte_oeffnen_erst_nach_fuenf_Sekunden()
    {
        using var bed = new WorkerBed();
        using var published = new ManualResetEventSlim();
        bed.Worker.StatusChanged += _ => published.Set();
        bed.Worker.ApplyConfig(bed.Config with { ArchiveEnabled = false });
        bed.Start();

        Assert.True(published.Wait(Patience));
        Assert.False(Directory.Exists(bed.Folder));
        Assert.Empty(bed.Worker.LiveIndexes);

        bed.Clock.Advance(ArchiveSchedule.FirstDelay);
        bed.Worker.ApplyConfig(bed.Config with { ArchiveEnabled = false, Theme = "light" });   // weckt, bricht nichts ab
        Assert.True(SpinWait.SpinUntil(() => bed.Worker.LiveIndexes.Count == 1, Patience));
    }

    // Ausgeschaltet versucht der Dienst einen belegten Ort je Minute erneut ...
    [Fact]
    public void Ausgeschaltet_wird_ein_belegter_Ort_je_Minute_erneut_versucht()
    {
        using var bed = new WorkerBed();
        using (ArchiveStore.Open(bed.Folder)) { }
        var other = ArchiveLock.TryAcquire(bed.Folder);
        bed.Worker.ApplyConfig(bed.Config with { ArchiveEnabled = false });
        bed.Start();
        bed.Worker.RequestSync();   // Archivfenster: Orte sofort öffnen
        Assert.True(SpinWait.SpinUntil(() => bed.Worker.LiveIndexes.Count == 1, Patience));
        other!.Dispose();

        bed.Clock.Advance(TimeSpan.FromMinutes(1));
        bed.Worker.ApplyConfig(bed.Config with { ArchiveEnabled = false, Theme = "light" });   // weckt

        Assert.True(SpinWait.SpinUntil(() => bed.Log.Any(l => l.Contains("Ablageort 1 schreibend", StringComparison.Ordinal)), Patience));
    }

    // ... und vor jeder Anfrage (Verschieben, Packen, Neuaufbau).
    [Fact]
    public async Task Ausgeschaltet_holt_das_Verschieben_die_frei_gewordene_Sperre()
    {
        using var bed = new WorkerBed();
        using (ArchiveStore.Open(bed.Folder)) { }
        var other = ArchiveLock.TryAcquire(bed.Folder);
        bed.Worker.ApplyConfig(bed.Config with { ArchiveEnabled = false });
        bed.Start();
        bed.Worker.RequestSync();
        Assert.True(SpinWait.SpinUntil(() => bed.Worker.LiveIndexes.Count == 1, Patience));
        other!.Dispose();

        var moved = await bed.Worker.MoveAsync(bed.Folder, bed.Tmp.Combine("neu"));

        Assert.Null(moved.Error);
    }

    [Fact]
    public void Korrigierter_Tippfehler_bleibt_nicht_unerreichbar()
    {
        using var bed = new WorkerBed();
        var blocker = bed.Tmp.Combine("datei");
        File.WriteAllText(blocker, "kein Ordner");
        var typo = Path.Combine(blocker, "archiv");
        var gone = bed.Tmp.Combine("frueher-weg");
        bed.Worker.ApplyConfig(bed.Config with { ArchiveFolder = typo });
        bed.Start();
        bed.TickUntil(() => bed.Worker.Status.Unreachable.Contains(typo));

        bed.Worker.ApplyConfig(bed.Config with { ArchiveFormerFolders = [gone] });
        bed.TickUntil(() => bed.Worker.Status.Unreachable.SequenceEqual([gone]) && bed.Worker.LiveIndexes.Count == 1);

        Assert.Equal([gone], bed.Worker.Status.Unreachable);
        Assert.Single(bed.Worker.LiveIndexes);
    }
}

/// <summary>Quelle, Orte und ein ArchiveWorker mit stehender Uhr in einem TempDir; Run auf einem eigenen Thread.</summary>
internal sealed class WorkerBed : IDisposable
{
    private readonly bool _keep;
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<(ArchiveLogLevel, string)> _entries = new();

    /// <param name="invalidOption">Wert von <c>--cockpit-archive-source</c>, den <see cref="ClaudeHome.ProjectsDir"/> ablehnt
    /// (dann projectsDir = null, wie in <c>MainWindow.CreateArchiveService</c>).</param>
    /// <param name="autoDefault">Standardort automatisch einrichten; standardmäßig aus wie bisher.</param>
    /// <param name="defaultFree">Freier Platz am Standardort (Fälschung); null = wie die Orte (100 GiB).</param>
    public WorkerBed(CockpitConfig? config = null, bool keep = false, bool sourceMissing = false, TempDir? tmp = null, string? invalidOption = null,
        bool autoDefault = false, Func<string, long?>? defaultFree = null)
    {
        _keep = keep;
        Tmp = tmp ?? new TempDir();
        Claude = Tmp.Combine("claude");
        Projects = Path.Combine(Claude, "projects");
        if (!sourceMissing) Directory.CreateDirectory(Projects);
        Folder = Tmp.Combine("ort");
        Default = Tmp.Combine("vorschlag");
        SourceOption = invalidOption ?? (sourceMissing ? Claude : null);
        Config = config ?? CockpitConfig.Default with { ArchiveFolder = Folder };
        Worker = new ArchiveWorker(Config, invalidOption is null ? Projects : null, SourceOption, [Claude], Default,
            (level, text) =>
            {
                _log.Enqueue(text);
                _entries.Enqueue((level, text));
                OnLog?.Invoke(text);
            }, Clock, _ => 100L << 30, autoDefault, defaultFree);
    }

    /// <summary>Vor drei Tagen mittags (Ortszeit): Tag zum Packen, sicher vor heute.</summary>
    public static readonly DateOnly OldDay = DateOnly.FromDateTime(DateTime.Now.AddDays(-3));

    private static DateTimeOffset OldStamp => new(OldDay.ToDateTime(new TimeOnly(12, 0)), TimeZoneInfo.Local.GetUtcOffset(DateTime.Now));

    public TempDir Tmp { get; }
    public string Claude { get; }
    public string Projects { get; }
    public string Folder { get; }

    /// <summary>Standardort des Workers (<c>Tmp\vorschlag</c>), nie der echte unter %LOCALAPPDATA%.</summary>
    public string Default { get; }
    public string? SourceOption { get; }
    public CockpitConfig Config { get; }
    public ArchiveWorker Worker { get; }
    public Thread? Thread { get; private set; }
    public StandingClock Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Jede Protokollzeile, auf dem Thread des Workers.</summary>
    public Action<string>? OnLog { get; set; }
    public IReadOnlyList<string> Log => _log.ToArray();

    /// <summary>Jede Protokollzeile mit ihrer Stufe.</summary>
    public IReadOnlyList<(ArchiveLogLevel Level, string Text)> Entries => _entries.ToArray();

    public void Start()
    {
        Thread = new Thread(Worker.Run) { IsBackground = true, Name = "Archiv-Test" };
        Thread.Start();
    }

    /// <summary>Hauptprotokoll <c>projects\C--P\‹id›.jsonl</c> mit einer Zeile; <paramref name="old"/> = vor zwei Tagen
    /// geändert.</summary>
    public void Session(string id, string text, bool old = false)
    {
        var path = Path.Combine(Projects, "C--P", id + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var stamp = old ? OldStamp : DateTimeOffset.UtcNow;
        File.WriteAllText(path, ArchiveTree.User($"{text} in einer Zeile", stamp.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")) + "\n");
        if (old) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
    }

    /// <summary>Ein Lauf auf Anfrage; wartet auf sein Ende.</summary>
    public void Tick()
    {
        using var done = new ManualResetEventSlim();
        Worker.AfterTick = () => done.Set();
        Worker.RequestSync();
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "kein Lauf");
        Worker.AfterTick = null;
    }

    public void TickUntil(Func<bool> condition)
    {
        for (var i = 0; i < 10 && !condition(); i++) Tick();
        Assert.True(condition(), "Bedingung nach 10 Läufen nicht erreicht: " + string.Join(" | ", Log));
    }

    public int Hits(string term) => Worker.LiveIndexes
        .Sum(index => Retry(() => index.Search(ArchiveQuery.Parse(term), new ArchiveFilter(null, null, null), null).Hits.Count));

    public void StopAndJoin()
    {
        Worker.Stop();
        Assert.True(Thread?.Join(TimeSpan.FromSeconds(30)) ?? true);
        Worker.Dispose();
    }

    /// <summary>Neuer Worker über denselben Ordnern (Neustart des Cockpits).</summary>
    public WorkerBed Reuse(CockpitConfig config) => new(config, tmp: Tmp, keep: true);

    public void Dispose()
    {
        Worker.Stop();
        Thread?.Join(TimeSpan.FromSeconds(30));
        Worker.Dispose();
        if (!_keep) Tmp.Dispose();
    }

    // Ein Index, den der Worker gerade schließt, wirft ObjectDisposedException; dann zählt er nicht.
    private static int Retry(Func<int> read)
    {
        try
        {
            return read();
        }
        catch (ObjectDisposedException)
        {
            return 0;
        }
    }

    /// <summary>Uhr, die nur auf Advance weitergeht.</summary>
    internal sealed class StandingClock(DateTimeOffset start) : TimeProvider
    {
        private long _ticks = start.UtcTicks;
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
    }
}
