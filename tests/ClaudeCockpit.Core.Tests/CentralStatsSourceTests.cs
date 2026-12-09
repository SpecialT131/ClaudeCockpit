// CentralStatsSourceTests.cs – Quelltext-Tests des Dienstes „Statistik“ und seiner Verdrahtung in der Zentrale (App)
// Stand: 2026-12-02
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralStatsSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text.Replace("\r\n", "\n"), "");

    private static string Service() => Code(App("Hosting", "StatsService.cs"));

    private static string Hints() => Code(App("Hosting", "StatsService.Hints.cs"));

    /// <summary>Rumpf der Methode, deren Kopf <paramref name="head"/> enthält: bis zur nächsten Zeile, die mit vier Leerzeichen und
    /// einem Zugriffswort oder „///“ beginnt.</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = Regex.Match(text[(from + head.Length)..], @"\n    (private|public|internal|///)");
        return next.Success ? text.Substring(from, head.Length + next.Index) : text[from..];
    }

    private static IEnumerable<string> WindowFiles()
    {
        var root = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        return Directory.EnumerateFiles(root, "CentralWindow*.cs", SearchOption.TopDirectoryOnly);
    }

    [Fact]
    public void Store_Durchgang_und_Katalog_nur_im_Dienst()
    {
        foreach (var file in WindowFiles())
        {
            var code = Code(File.ReadAllText(file));
            var name = Path.GetFileName(file);
            Assert.False(code.Contains("StatsStore", StringComparison.Ordinal), $"{name} nutzt StatsStore");
            Assert.False(code.Contains("StatsSweep", StringComparison.Ordinal), $"{name} nutzt StatsSweep");
            Assert.False(code.Contains("StatsScanner", StringComparison.Ordinal), $"{name} nutzt StatsScanner");
            Assert.False(code.Contains("ClaudeModelCatalog", StringComparison.Ordinal), $"{name} liest den Modellkatalog");
        }
        var service = Service();
        Assert.Contains("StatsStore.Open(", service);
        Assert.Contains("StatsSweep.Run(", service);
        Assert.Contains("ArtifactCatalogSweep.Candidates(", service);
        Assert.Contains("ClaudeModelCatalog.Load(", service);
        Assert.Contains("internal sealed partial class StatsService : IDisposable", service);   // partiell
    }

    [Fact]
    public void ThreadCpuClock_nur_als_Delegat_und_Drossel_auf_dem_Thread()
    {
        var sessions = Code(App("CentralWindow.Sessions.cs"));
        var create = Regex.Match(sessions, @"new StatsService\((?<args>[^;]*)\);");
        Assert.True(create.Success, "new StatsService(...) fehlt in CentralWindow.Sessions.cs");
        var args = create.Groups["args"].Value;
        Assert.Matches(@"threadCpu: ThreadCpuClock\.Current\s*,", args);   // ohne Klammern: nur die Uhr
        Assert.Contains("maxCores: CatalogThrottle.DefaultMaxCores", args);

        var service = Service();
        Assert.DoesNotContain("ThreadCpuClock", service);
        // eine Drossel für Durchgang und Gegenprobe der Hinweise, auf dem Thread angelegt
        Assert.Contains("_throttle ??= new CatalogThrottle(_maxCores, _threadCpu, () => _clock.Elapsed)", Body(service, "private CatalogThrottle Throttle("));
        Assert.Single(Regex.Matches(service + Hints(), @"new CatalogThrottle\("));
        var sweep = Body(service, "private bool Sweep(");
        var throttle = sweep.IndexOf("Throttle();", StringComparison.Ordinal);
        Assert.True(throttle >= 0 && throttle < sweep.IndexOf("StatsSweep.Run(", StringComparison.Ordinal), "die Drossel steht vor dem Durchgang");
        Assert.DoesNotContain("CatalogThrottle(", Body(service, "public StatsService("));
        Assert.DoesNotContain("ThreadCpuClock", Hints());
    }

    [Fact]
    public void Thread_mit_dem_ersten_Wunsch_oder_der_ersten_Stufe_Live()
    {
        var service = Service();
        Assert.DoesNotContain("LowPriorityThread", service);   // den Thread startet nur der gemeinsame Helfer
        Assert.Contains("private const string ThreadName = \"Statistik\";", service);
        Assert.Equal(2, Regex.Matches(service, @"_worker\.Start\(\)").Count);

        // SetStage: Live startet ihn (Zählen), Watch nur mit offenem Wunsch (Off → Watch, etwa minimiert gestartet), Off nie.
        var set = Body(service, "public void SetStage(");
        Assert.Contains("if (stage == ArtifactsStage.Live || (stage == ArtifactsStage.Watch && Volatile.Read(ref _overviewWanted) == 1)) _worker.Start();", set);
        // RequestOverview: Wunsch merken, minimiert (Off) bleibt er stehen, sonst den Thread starten und wecken.
        var request = Body(service, "public void RequestOverview(");
        var wish = request.IndexOf("Interlocked.Exchange(ref _overviewWanted, 1);", StringComparison.Ordinal);
        var off = request.IndexOf("if (_stage == ArtifactsStage.Off) return;", StringComparison.Ordinal);
        var start = request.IndexOf("_worker.Start();", StringComparison.Ordinal);
        Assert.True(wish >= 0 && off > wish && start > off, "erst der Wunsch, minimiert zurück, dann der Thread");
        foreach (var head in new[] { "public void SetFirst(", "public void SetKnown(", "public StatsService(" })
            Assert.DoesNotContain("_worker.Start(", Body(service, head));

        // Ein Wunsch liest nur eine vorhandene stats.db: fehlt sie, eine leere Übersicht ohne Öffnen (und ohne Modellkatalog).
        var read = Body(service, "private bool TryOverview(");
        var missing = read.IndexOf("if (_guard.Current is null && !File.Exists(_databasePath))", StringComparison.Ordinal);
        var open = read.IndexOf("OpenStore().Overview(recentFrom)", StringComparison.Ordinal);
        var catalog = read.IndexOf("LoadCatalog();", StringComparison.Ordinal);
        Assert.True(missing >= 0 && open > missing && catalog > missing, "fehlende Datei vor dem Öffnen und vor dem Modellkatalog");
        Assert.Contains("logged = false;", read[missing..catalog]);   // leer ohne Datei: keine Zeile „Übersicht …“ beim Start

        // Der Helfer startet den Thread genau an einer Stelle, beim ersten Aufruf.
        var worker = Code(App("Hosting", "TranscriptStoreWorker.cs"));
        Assert.Single(Regex.Matches(worker, @"LowPriorityThread\.Start\("));
        Assert.Contains("_thread ??= LowPriorityThread.Start(", Body(worker, "public void Start("));
    }

    [Fact]
    public void Thread_Store_und_Fehlersperre_gemeinsam_mit_dem_Verzeichnis()
    {
        var stats = Service();
        var catalog = Code(App("Hosting", "ArtifactCatalogService.cs")) + Code(App("Hosting", "ArtifactCatalogService.Central.cs"));
        Assert.Contains("new TranscriptStoreWorker<StatsStore>(ThreadName, Step, OpenNewStore,", stats);
        Assert.Contains("new TranscriptStoreWorker<ArtifactCatalogStore>(ThreadName, Step, OpenNewStore,", catalog);
        foreach (var (name, code) in new[] { ("StatsService.cs", stats), ("ArtifactCatalogService", catalog) })
        {
            foreach (var copy in new[] { "WaitHandle.WaitAny(", "LowPriorityThread", "FailureLogGate _failures", "_closeAfterScan",
                                         "private void CloseStore(", "private void Fail(", "private TimeSpan Failed(",
                                         "private static bool IsStoreFailure(", "private void StoreFailed(", "private void WriteLog(",
                                         "Pause(TimeSpan pause, CancellationToken token)", "ArchiveSchedule.Locations(", "_store?.Dispose()" })
                Assert.False(code.Contains(copy, StringComparison.Ordinal), $"{name} enthält noch „{copy}“ (gemeinsam: TranscriptStoreWorker, StoreGuard)");
        }
        var worker = Code(App("Hosting", "TranscriptStoreWorker.cs"));
        Assert.Contains("WaitHandle.WaitAny([_wake, stop.WaitHandle], wait ?? Timeout.InfiniteTimeSpan);", worker);
        Assert.Contains("ArchiveSchedule.Locations(", worker);
        Assert.Contains("new StoreGuard<TStore>(", worker);
        var loop = Body(worker, "private void Run(");
        Assert.Contains("Guard.Fail(ex);", loop);        // Programmfehler: Zeile nach der Schranke und die Sperre
        Assert.Contains("Guard.Failed(_clock())", loop);
        Assert.Contains("Guard.Release();", loop);       // den Store schließt nur der Thread selbst
    }

    [Fact]
    public void Zaehlen_nur_in_Live_und_minimiert_nichts()
    {
        var service = Service();
        var step = Body(service, "private TimeSpan? Step(");
        var off = step.IndexOf("if (state.Stage == ArtifactsStage.Off) return null;", StringComparison.Ordinal);
        var overview = step.IndexOf("TryOverview(", StringComparison.Ordinal);
        var sweep = step.IndexOf("Sweep(", StringComparison.Ordinal);
        Assert.True(off >= 0 && off < overview && off < sweep, "minimiert (Off) vor jeder Übersicht und jedem Zählen zurück");
        Assert.Contains("state.Stage == ArtifactsStage.Live && state.Visibility is { } visibility && _schedule.IsDue(visibility, _clock.Elapsed)", step);
        Assert.Single(Regex.Matches(service, @"[^.\w]Sweep\(visibility, "));   // nur dort wird gezählt

        // Ein Wechsel aus Live bricht den Durchgang über das Token der Sichtbarkeit ab (je Zeile, Pausen ebenso).
        var set = Body(service, "public void SetStage(");
        Assert.Contains("retired?.Cancel();", set);
        Assert.Contains("_throttle, _worker.Pause, visible, runDone.Add)", Body(service, "private bool Sweep("));
        // Nach dem Durchgang beim Schließen nichts mehr; minimiert bleibt der Wunsch nach einer Übersicht stehen.
        var stop = step.IndexOf("if (stop.IsCancellationRequested) return null;", sweep, StringComparison.Ordinal);
        Assert.True(stop > sweep && stop < step.LastIndexOf("TryOverview(", StringComparison.Ordinal), "nach dem Durchgang fehlt die Prüfung auf stop");
        Assert.Contains("Volatile.Read(ref _state).Stage != ArtifactsStage.Off && Interlocked.Exchange(ref _overviewWanted, 0) == 1", step);
    }

    [Fact]
    public void Eine_Grenze_fuer_Uebersicht_und_Nachricht()
    {
        var service = Service();
        Assert.Single(Regex.Matches(service, @"CentralStats\.RecentFrom\("));
        var read = Body(service, "private bool TryOverview(");
        Assert.Contains("var recentFrom = CentralStats.RecentFrom(DateTimeOffset.Now, TimeZoneInfo.Local);", read);
        Assert.Contains(".Overview(recentFrom)", read);
        Assert.Contains("View(failed: false, recentFrom)", read);
        // gescheitert: die letzte Übersicht mit ihrer eigenen Grenze
        Assert.Contains("FailedView(_lastOverview?.RecentFrom ?? recentFrom)", read);
        var failedView = Body(service, "private StatsView FailedView(");
        Assert.Contains("View(failed: true, recentFrom)", failedView);
        // wirft die Lage der Ablageorte, geht failed trotzdem an die Seite
        Assert.Contains("return new(true, _rebuilt, _firstPass, false, recentFrom, _catalog);", failedView);
    }

    [Fact]
    public void Jede_Ausnahme_der_Uebersicht_ergibt_failed_Zeile_und_Sperre()
    {
        var read = Body(Service(), "private bool TryOverview(");
        Assert.Matches(@"catch \(Exception ex\)\s*(//[^\n]*)?\n", read);   // ohne Filter: jede Ausnahme
        Assert.DoesNotContain("catch (Exception ex) when", read);
        var failed = read.IndexOf("FailedView(", StringComparison.Ordinal);
        var store = read.IndexOf("if (StoreGuard.IsFailure(ex)) _guard.StoreFailed(ex, log: true);", StringComparison.Ordinal);
        var other = read.IndexOf("else _guard.Fail(ex);", StringComparison.Ordinal);
        Assert.True(failed >= 0 && store > failed && other > store, "erst failed = true an die Seite, dann Zeile (und beim Store Schließen)");
        Assert.Contains("return false;", read[other..]);   // Step setzt danach die Sperre (_guard.Failed)
        Assert.Contains("if (!ok) return _guard.Failed(_clock.Elapsed);", Body(Service(), "private TimeSpan? Step("));
    }

    [Fact]
    public void Nach_dem_Durchgang_eine_Uebersicht_nur_bei_Neuem()
    {
        var sweep = Body(Service(), "private bool Sweep(");
        Assert.Contains("if (overviewDue || summary is { NewRefs: > 0 } || (_firstPass, _rebuilt) != _shownFlags)", sweep);
        Assert.DoesNotContain("completed ||", sweep);
        Assert.DoesNotContain("{ Files: > 0 }", sweep);
        // Welche Flags die Seite zuletzt sah, merkt sich die gelungene Übersicht.
        Assert.Contains("_shownFlags = (view.FirstPass, view.Rebuilt);", Body(Service(), "private bool TryOverview("));
    }

    [Fact]
    public void Abgebrochene_Token_gibt_der_Thread_nach_dem_Lauf_frei()
    {
        var service = Service();
        var set = Body(service, "public void SetStage(");
        var write = set.IndexOf("Volatile.Write(ref _state", StringComparison.Ordinal);
        var retire = set.IndexOf("_retired.Enqueue(retired);", StringComparison.Ordinal);
        Assert.True(write >= 0 && retire > write, "erst der neue Stand, dann das alte Token zum Freigeben (kein Schritt liest es danach)");
        var step = Body(service, "private TimeSpan? Step(");
        var release = step.IndexOf("ReleaseRetired();", StringComparison.Ordinal);
        var state = step.IndexOf("Volatile.Read(ref _state)", StringComparison.Ordinal);
        Assert.True(release >= 0 && state > release, "freigeben vor dem Lesen des Stands (der vorige Schritt ist fertig)");
        Assert.Contains("cts.Dispose();", Body(service, "private void ReleaseRetired("));
        var stop = Body(service, "public void Stop(");
        Assert.True(stop.IndexOf("ReleaseRetired();", StringComparison.Ordinal) > stop.IndexOf(".Join(StopWait)", StringComparison.Ordinal),
                    "beim Beenden erst nach dem Ende des Threads freigeben");
    }

    [Fact]
    public void Uebersicht_und_Zaehlstand_auf_dem_Relay_serialisiert()
    {
        var service = Service();
        Assert.Contains("new SerialRelay<OverviewOut>(SerializeOverview)", service);
        Assert.Contains("new SerialRelay<ReadingOut>(SerializeReading)", service);
        Assert.Single(Regex.Matches(service, @"HostMessages\.CentralStats\("));
        Assert.Single(Regex.Matches(service, @"HostMessages\.CentralStatsReading\("));
        var serialize = Body(service, "private void SerializeOverview(");
        Assert.Contains("HostMessages.CentralStats(", serialize);
        Assert.Contains("string.Equals(json, _overviewJson, StringComparison.Ordinal)", serialize);
        Assert.Contains("HostMessages.CentralStatsReading(", Body(service, "private void SerializeReading("));
        // auf dem UI-Thread nur noch die fertigen Zeichenketten
        Assert.DoesNotContain("HostMessages", Body(service, "private void ShowOverview("));
        Assert.DoesNotContain("HostMessages", Body(service, "private void ShowReading("));
        // Takt: im Durchgang höchstens alle 5 s eine Übersicht, der Zählstand höchstens je Sekunde, pausiert beim Abbruch
        Assert.Contains("new UpdateThrottle(CentralStats.OverviewEvery)", service);
        Assert.Contains("private static readonly TimeSpan ReadingEvery = TimeSpan.FromSeconds(1);", service);
        Assert.Contains("new UpdateThrottle(ReadingEvery)", service);
        Assert.Contains("with { Paused = true }", Body(service, "private bool Sweep("));
    }

    [Fact]
    public void Protokoll_nur_aus_StatsLog()
    {
        var service = Service();
        var lines = Regex.Matches(service, @"PostLog\((?:true|false), (?<arg>[^;]*)\);");
        Assert.NotEmpty(lines);
        foreach (Match m in lines) Assert.StartsWith("StatsLog.", m.Groups["arg"].Value);
        var warns = Regex.Matches(service, @"WarnNow\((?<arg>[^;)]*)");
        foreach (Match m in warns)
            if (!m.Groups["arg"].Value.StartsWith("string ", StringComparison.Ordinal))   // die Definition
                Assert.StartsWith("StatsLog.", m.Groups["arg"].Value);
        // geschrieben wird nur über die beiden Wege (WriteLog auf dem Relay, WarnNow auf dem UI-Thread)
        var writes = Regex.Matches(service, @"_log\.(?:Info|Warn)\((?<arg>[^)]*)\)");
        Assert.NotEmpty(writes);
        foreach (Match m in writes) Assert.Contains(m.Groups["arg"].Value, new[] { "line", "line.Text" });
        Assert.DoesNotContain("_log.Info($", service);
        Assert.DoesNotContain("_log.Warn($", service);
        Assert.DoesNotContain("PostLog(true, $", service);
        Assert.DoesNotContain("PostLog(false, $", service);
        // Rebuilt und SetAside mit Zeile, Created ohne
        Assert.Contains("private StatsStore OpenStore() => _guard.Open();", service);
        var open = Body(service, "private StatsStore OpenNewStore(");
        Assert.Contains("StatsLog.Rebuilt(reason, StatsStore.SchemaVersion)", open);
        Assert.Contains("StatsLog.SetAside(reason)", open);
        Assert.Contains("case StatsOpened.Created:", open);
    }

    [Fact]
    public void Stop_wartet_hoechstens_2_s()
    {
        var service = Service();
        Assert.Contains("private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);", service);
        var stop = Body(service, "public void Stop(");
        Assert.Contains("_worker.Cancel();", stop);
        Assert.Contains(".Join(StopWait)", stop);
        Assert.Contains("StatsLog.NotEnded", stop);
        Assert.Contains("Stop();", Body(service, "public void Dispose("));
    }

    [Fact]
    public void Fenster_verdrahtet_Stufe_Folge_Handschlag_und_Schliessen()
    {
        var sessions = Code(App("CentralWindow.Sessions.cs"));
        Assert.Contains("UpdateStatsStage();", Body(sessions, "private void UpdateStages("));
        Assert.Contains("UpdateStatsStage();", Body(sessions, "private void ClearSelection("));
        Assert.Contains("RefreshStatsOrder();", Body(sessions, "private void Select("));
        Assert.Contains("RefreshStatsOrder();", Body(sessions, "private void ApplyBookChange("));
        Assert.Contains("options.StatsData is { } statsFolder", sessions);
        Assert.Contains("StatsPaths.ForTesting(statsFolder)", sessions);
        Assert.Contains("StatsPaths.Default(", sessions);
        Assert.Contains("_stats?.SetStage(ArtifactsStage.Off);", Body(sessions, "private void StopSessionParts("));

        var frame = Code(App("CentralWindow.Frame.cs"));
        var area = Body(frame, "private void SetCentralArea(");
        var request = area.IndexOf("_stats?.RequestOverview();", StringComparison.Ordinal);
        var stage = area.IndexOf("UpdateStatsStage();", StringComparison.Ordinal);
        Assert.True(request >= 0 && stage > request, "erst die Übersicht wünschen, dann die Stufe (die Übersicht kommt vor dem Zählen)");
        Assert.Contains("RefreshStatsOrder();", frame);   // neue Spalten des Nebeneinanders

        var stats = Code(App("CentralWindow.Stats.cs"));
        Assert.Contains("CentralStats.StageFor(_centralArea, minimized, IsActive && !minimized)", Body(stats, "private void UpdateStatsStage("));
        var order = Body(stats, "private void RefreshStatsOrder(");
        Assert.Contains("CentralStats.FirstProjects(", order);
        Assert.Contains("stats.SetFirst(", order);
        Assert.Contains("stats.SetKnown(", order);
        var hs = Body(stats, "private void SendStatsHandshake(");
        var line = hs.IndexOf("_statsLine", StringComparison.Ordinal);
        var reading = hs.IndexOf("_statsReadingLine", StringComparison.Ordinal);
        var wish = hs.IndexOf("_stats?.RequestOverview();", StringComparison.Ordinal);
        var hints = hs.IndexOf("_hintsLine", StringComparison.Ordinal);
        Assert.True(line >= 0 && reading > line && hints > reading && wish > hints,
                    "Handschlag: letzte central-stats, central-stats-reading, central-stats-hints, dann eine neue Übersicht");

        var window = Code(App("CentralWindow.xaml.cs"));
        Assert.Contains("SendStatsHandshake(sink);", Body(window, "private void SendHandshake("));
        var release = Body(window, "private protected override void ReleaseOwnResources(");
        var stop = release.IndexOf("StopStats", StringComparison.Ordinal);
        foreach (var other in new[] { "ReleaseArtifactViewAtExit", "ReleaseArchiveAtExit", "ReleaseRunnerParts", "ReleaseSessionParts", "ReleaseFrameParts" })
            Assert.True(stop >= 0 && stop < release.IndexOf(other, StringComparison.Ordinal), $"Statistik vor {other} beenden");
        Assert.Contains("_stats?.Dispose()", Body(stats, "private void StopStats("));
    }

    // ---- Hinweise

    [Fact]
    public void Hinweise_Liste_der_gesehenen_nur_im_Rueckruf_des_Relays()
    {
        var hints = Hints();
        var relay = Body(hints, "private void HandleHints(");
        Assert.Single(Regex.Matches(hints, @"\bStatsHintSeen\b"));
        Assert.Contains("_hintFeed ??= new StatsHintFeed(StatsHintSeen.Load(_hintsSeenPath))", relay);
        // der Stand selbst gehört ebenso nur dem Rückruf und den Helfern, die nur er ruft
        foreach (var head in new[] { "public void EnterHints(", "public void HintAction(", "public void FinishHints(", "private void ShowHints(",
                                     "private bool CheckHints(", "private HintFacts ReadHintFacts(", "private bool PauseHints(", "private void FailHints(" })
        {
            var body = Body(hints, head);
            Assert.DoesNotContain("_hintFeed", body);
            Assert.DoesNotContain("StatsHintSeen", body);
        }
        Assert.DoesNotContain("StatsHintSeen", Service());
        Assert.DoesNotContain("_hintFeed", Service());
        Assert.Contains("new SerialRelay<HintsWork>(HandleHints)", Service());
    }

    [Fact]
    public void Hinweise_Gegenprobe_nur_in_Live_vor_und_nach_dem_Durchgang()
    {
        var step = Body(Service(), "private TimeSpan? Step(");
        var before = step.IndexOf("if (state.Stage == ArtifactsStage.Live && HintsWanted)\n", StringComparison.Ordinal);
        var sweep = step.IndexOf("ok = Sweep(visibility, state.Visible, stop, out finished);", StringComparison.Ordinal);
        var after = step.IndexOf("if (ok && finished) ok = CheckHints(state.Visible);", StringComparison.Ordinal);
        Assert.True(before >= 0 && sweep > before && after > sweep, "offener Wunsch vor dem Durchgang, danach noch einmal");
        Assert.Equal(2, Regex.Matches(step, @"CheckHints\(state\.Visible\)").Count);
        Assert.Contains("!state.Visible.IsCancellationRequested", step[before..sweep]);   // nach einem Abbruch kein Durchgang
        var last = step.LastIndexOf("if (stop.IsCancellationRequested) return null;", after, StringComparison.Ordinal);
        Assert.True(last > sweep && step.IndexOf("TryOverview(", last, after - last, StringComparison.Ordinal) < 0, "nach Stop keine Gegenprobe");
        // scheitert schon die Übersicht oder ruht der Store, meldet der Host failed statt „wird geprüft …“
        Assert.Contains("else FailHints();", step[before..sweep]);
        var blocked = step.IndexOf("_schedule.StoreWait(", StringComparison.Ordinal);
        var failBlocked = step.IndexOf("if (state.Stage == ArtifactsStage.Live && HintsWanted) FailHints();", StringComparison.Ordinal);
        Assert.True(blocked >= 0 && failBlocked > blocked && failBlocked < step.IndexOf("return blocked;", StringComparison.Ordinal));

        var run = Body(Service(), "private bool Sweep(");
        Assert.Matches(@"finally\s*\{[^}]*_hintDirty\.Ran\(summary\?\.Bytes\);[^}]*\}", run);   // im finally: auch nach Abbruch und Fehler
        Assert.Contains("finished = error is null && summary is { Cancelled: false };", run);
        Assert.Contains("_passFinished = true;", Body(Service(), "private void CompletePass("));
    }

    [Fact]
    public void Hinweise_Gegenprobe_verwirft_bei_Abbruch_und_haelt_Merker_und_Wunsch()
    {
        var check = Body(Hints(), "private bool CheckHints(");
        var entry = check.IndexOf("var entry = Volatile.Read(ref _hintsEntry);", StringComparison.Ordinal);
        var cancelled = check.IndexOf("if (visible.IsCancellationRequested) return true;", StringComparison.Ordinal);
        var facts = check.IndexOf("ReadHintFacts(", StringComparison.Ordinal);
        var begin = check.IndexOf("_hintDisk.Begin();", StringComparison.Ordinal);
        var build = check.IndexOf("StatsHintBuilder.Build(", StringComparison.Ordinal);
        var drop = check.IndexOf("if (report is null || visible.IsCancellationRequested) return true;", StringComparison.Ordinal);
        var clear = check.IndexOf("_hintDirty.Clear();", StringComparison.Ordinal);
        var served = check.IndexOf("_hintsServed = entry;", StringComparison.Ordinal);
        var post = check.IndexOf("_toHints.Post(new HintsChecked(", StringComparison.Ordinal);
        Assert.True(entry >= 0 && cancelled > entry && facts > cancelled && begin > facts && build > begin && drop > build
                    && clear > drop && served > drop && post > clear, "Reihenfolge der Gegenprobe");
        Assert.Single(Regex.Matches(Hints(), @"_hintDisk\.Begin\(\)"));
        Assert.Single(Regex.Matches(Hints(), @"_hintDirty\.Clear\(\)"));
        Assert.Contains("_hintDirty.IsSet", check);
        Assert.Contains("StoreGuard.IsFailure(ex)", check);
        Assert.Contains("new HintsChecked(entry, report, folders, !_passFinished || _firstPass, ", check);
        // Fehler: der Wunsch gilt als bedient, die Seite erfährt es, und nur ein Fehler des Stores hält diesen Schritt auf
        var failed = check[check.IndexOf("catch (Exception ex)", StringComparison.Ordinal)..];
        Assert.Matches(@"^catch \(Exception ex\)\s*\{\s*_hintsServed = entry;[^\n]*\n\s*_toHints\.Post\(new HintsFailed\(entry\)\);", failed);
        Assert.Matches(@"if \(StoreGuard\.IsFailure\(ex\)\)\s*\{\s*_guard\.StoreFailed\(ex, log: true\);\s*return false;\s*\}"
                       + @"\s*_guard\.Fail\(ex\);\s*return true;", failed);
        // fehlt die Datei: leere Fakten, ohne sie anzulegen
        var read = Body(Hints(), "private HintFacts ReadHintFacts(");
        var missing = read.IndexOf("if (_guard.Current is null && !File.Exists(_databasePath))", StringComparison.Ordinal);
        Assert.True(missing >= 0 && read.IndexOf("OpenStore()", StringComparison.Ordinal) > missing);
        // Drossel wie der Zähler, abbrechbar über das Token des Zeitraums
        var pause = Body(Hints(), "private bool PauseHints(");
        Assert.Contains("Throttle().NextPause()", pause);
        Assert.Contains("_worker.Pause(pause, _hintVisible)", pause);
        Assert.Contains("_hintDisk = new StatsHintDisk(PauseHints);", Body(Service(), "public StatsService("));   // ein Feld
        Assert.Single(Regex.Matches(Service() + Hints(), @"new StatsHintDisk\("));
    }

    [Fact]
    public void Hinweise_auf_dem_UI_Thread_nur_einreihen()
    {
        var hints = Hints();
        foreach (var head in new[] { "public void EnterHints(", "public void HintAction(" })
        {
            var body = Body(hints, head);
            Assert.Contains("_dispatcher.VerifyAccess();", body);
            Assert.Contains("if (_stopped) return;", body);
            Assert.Contains("_toHints.Post(", body);
            Assert.DoesNotContain(".Wait(", body);
            Assert.DoesNotContain("HostMessages", body);
        }
        // erst der Eintritt ins Relay, dann die Nummer: ein Bericht mit der neuen Nummer kommt nie vor dem Eintritt an
        var enter = Body(hints, "public void EnterHints(");
        Assert.True(enter.IndexOf("_toHints.Post(new HintsEntered(", StringComparison.Ordinal) >= 0
                    && enter.IndexOf("Volatile.Write(ref _hintsEntry, entry);", StringComparison.Ordinal)
                    > enter.IndexOf("_toHints.Post(new HintsEntered(", StringComparison.Ordinal));
        Assert.DoesNotContain("HostMessages", Body(hints, "private void ShowHints("));
        Assert.Contains("_dispatcher.BeginInvoke(DispatcherPriority.Background,", Body(hints, "private void HandleHints("));
        // gewartet wird nur beim Schließen, begrenzt
        Assert.Single(Regex.Matches(hints, @"\.Wait\("));
        Assert.Contains("_hintsFlushed.Task.Wait(wait)", Body(hints, "public void FinishHints("));
    }

    [Fact]
    public void Hinweise_Protokoll_nur_aus_StatsLog()
    {
        var hints = Hints();
        var lines = Regex.Matches(hints, @"(?:PostLog\((?:true|false), |WarnNow\()(?<arg>[^;]*)\);");
        Assert.NotEmpty(lines);
        foreach (Match m in lines) Assert.StartsWith("StatsLog.", m.Groups["arg"].Value);
        Assert.DoesNotContain("_log.", hints);
    }

    [Fact]
    public void Hinweise_Fenster_verdrahtet_Eintritt_Handlung_und_Schliessen()
    {
        var stats = Code(App("CentralWindow.Stats.cs"));
        Assert.DoesNotContain("File.", stats);
        Assert.DoesNotContain("StatsHintSeen", stats);
        Assert.DoesNotContain("StatsHintDisk", stats);
        var area = Body(Code(App("CentralWindow.Frame.cs")), "private void SetCentralArea(");
        var enter = area.IndexOf("_stats?.EnterHints();", StringComparison.Ordinal);
        var request = area.IndexOf("_stats?.RequestOverview();", StringComparison.Ordinal);
        Assert.True(enter >= 0 && request > enter, "EnterHints vor RequestOverview");
        Assert.True(area.IndexOf("if (!SetTasksArea(area)) return;", StringComparison.Ordinal) < enter, "nur bei einem Wechsel des Bereichs (P-9)");
        Assert.Contains("_stats?.HintAction(hint)", Body(Code(App("CentralWindow.xaml.cs")), "private void RouteCentral("));
        Assert.Contains("hints: OnStatsHints", Code(App("CentralWindow.Sessions.cs")));
        // Schließen: Stop reiht das Ende ein (nach allen Handlungen), danach wartet das Fenster begrenzt wie beim Kontingent
        var stop = Body(Service(), "public void Stop(");
        Assert.True(stop.IndexOf("_toHints.Post(HintsFlush.Instance);", StringComparison.Ordinal) >= 0
                    && stop.IndexOf("_toHints.Post(HintsFlush.Instance);", StringComparison.Ordinal) < stop.IndexOf(".Join(StopWait)", StringComparison.Ordinal));
        Assert.Contains("_stats?.FinishHints(StatusRemoveWait)", Body(Code(App("CentralWindow.Sessions.cs")), "private void ReleaseSessionParts("));
    }

    // ---- Nachzählen auf Bitte des Statistik-Servers

    private static string Refresh() => Code(App("Hosting", "StatsService.Refresh.cs"));

    private static int At(string text, string part, int from = 0) => text.IndexOf(part, from, StringComparison.Ordinal);

    [Fact]
    public void Bitte_Thread_startet_nur_der_UI_Thread_im_Rueckruf()
    {
        var service = Service();
        var refresh = Refresh();
        Assert.Equal(2, Regex.Matches(service, @"_worker\.Start\(\)").Count);   // unverändert: SetStage und RequestOverview
        Assert.Single(Regex.Matches(refresh, @"_worker\.Start\(\)"));
        var callback = Body(refresh, "private void OnRequest(");
        var invoke = At(callback, "_dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>");
        var stopped = At(callback, "if (_stopped) return;");
        var start = At(callback, "_worker.Start();");
        Assert.True(invoke >= 0 && stopped > invoke && start > stopped,
                    "den Thread startet nur der UI-Thread im BeginInvoke des Rückrufs, nach der Prüfung auf _stopped");
        Assert.Contains("Interlocked.Exchange(ref _refreshWanted, 1);", callback[..invoke]);   // erst der Merker
        Assert.Contains("_worker.Wake();", callback[..invoke]);                                // läuft der Thread, genügt Wecken
        foreach (var forbidden in new[] { "SetStage(", "RequestOverview(", "TakeAll(", "StepRefresh(", "RefreshSweep(" })
            Assert.False(callback.Contains(forbidden, StringComparison.Ordinal), $"der Rückruf ruft „{forbidden}“");
        // Error setzt nur den Merker
        var lost = Body(refresh, "private void OnRequestsLost(");
        Assert.Contains("Interlocked.Exchange(ref _refreshWanted, 1);", lost);
        Assert.DoesNotContain("Wake", lost);
        Assert.DoesNotContain("BeginInvoke", lost);
    }

    [Fact]
    public void Bitte_Beobachter_nur_in_StartRequests_gleich_nach_dem_Anlegen_des_Dienstes()
    {
        var service = Service();
        var refresh = Refresh();
        Assert.DoesNotContain("FileSystemWatcher", service + Hints());
        Assert.Single(Regex.Matches(refresh, @"new FileSystemWatcher\("));
        var start = Body(refresh, "public void StartRequests(");
        Assert.Contains("_dispatcher.VerifyAccess();", start);
        var folder = At(start, "Directory.CreateDirectory(_requestsFolder);");
        var clear = At(start, "StatsRefreshRequest.Clear(_requestsFolder);");
        var watcher = At(start, "new FileSystemWatcher(_requestsFolder, \"*.json\")");
        Assert.True(folder >= 0 && clear > folder && watcher > clear, "Ordner anlegen, vorhandene Bitten löschen, dann beobachten (P-8)");
        Assert.Contains(".Created += OnRequest;", start);
        Assert.Contains(".Renamed += OnRequest;", start);
        Assert.Contains(".Error += OnRequestsLost;", start);
        foreach (var head in new[] { "public void SetStage(", "public StatsService(", "public void RequestOverview(" })
            Assert.DoesNotContain("StartRequests", Body(service, head));
        // Stop gibt ihn frei, bevor der Thread endet
        var stop = Body(service, "public void Stop(");
        Assert.True(At(stop, "StopRequests();") >= 0 && At(stop, "StopRequests();") < At(stop, ".Join(StopWait)"));
        Assert.Contains(".Dispose();", Body(refresh, "private void StopRequests("));
        // Fenster: gleich nach dem Anlegen (nie in SetStage), damit auch eine dauerhaft minimierte Zentrale Bitten annimmt
        var sessions = Code(App("CentralWindow.Sessions.cs"));
        Assert.Matches(@"_stats = new StatsService\([^;]*\);\s*_stats\.StartRequests\(\);", sessions);
        foreach (var file in WindowFiles())
            Assert.Equal(Path.GetFileName(file) == "CentralWindow.Sessions.cs" ? 1 : 0,
                         Regex.Matches(Code(File.ReadAllText(file)), @"StartRequests\(").Count);
    }

    [Fact]
    public void Bitte_in_Step_vor_der_Off_Rueckkehr_und_nach_der_Sperre()
    {
        var step = Body(Service(), "private TimeSpan? Step(");
        var release = At(step, "ReleaseRetired();");
        var take = At(step, "TakeRequests();");
        var refresh = At(step, "var refreshWait = StepRefresh(state.Stage, stop);");
        var off = At(step, "if (state.Stage == ArtifactsStage.Off) return null;");
        Assert.True(release >= 0 && take > release && refresh > take && off > refresh, "Merken und Folge der Bitte vor der Off-Rückkehr");
        Assert.Contains("if (state.Stage == ArtifactsStage.Off && refreshWait is { } due) return due;", step[refresh..off]);
        Assert.Contains("? _schedule.Wait(next.Visibility, _clock.Elapsed) : refreshWait;", step);   // Watch: Wartezeit der Bitte
        // ein Bitte-Durchgang dauert – danach gilt die Stufe von jetzt, vor der Off-Rückkehr und vor jeder
        // Nachricht an die Seite (minimiert nie eine)
        var reread = At(step, "state = Volatile.Read(ref _state);", refresh);
        var offDue = At(step, "if (state.Stage == ArtifactsStage.Off && refreshWait is { } due) return due;");
        Assert.True(reread > refresh && offDue > reread, "K2: die Stufe nach StepRefresh neu lesen, vor der Off-Rückkehr");
        Assert.True(At(step, "TryOverview(") > off && At(step, "CheckHints(") > off, "K2: Übersicht und Hinweise erst nach der Off-Rückkehr");

        // die Entscheidungen stehen in Core (StatsRefreshPending.Next, StatsRefreshPendingTests: Stufe, Verfall, Sperre, Stand,
        // erstes Zählen, Abstand); hier nur der Aufruf mit Stufe, Uhr, Sperre, Stand und „zählt erst“ und die Folge seiner Antwort
        var folge = Body(Refresh(), "private TimeSpan? StepRefresh(");
        var decide = At(folge, "var next = _refreshPending.Next(stage, DateTimeOffset.UtcNow, _schedule.StoreWait(_clock.Elapsed), () => StatsStandFile.Read(_standPath),");
        var first = At(folge, "() => _firstPass || (_guard.Current is null && !File.Exists(_databasePath)));");   // nie stats.db anlegen
        var skipped = At(folge, "if (next.Skipped is { } reason) SkipRefresh(reason);");
        var run = At(folge, "if (next.Run is not { } startedAt) return next.Wait;");
        var start = At(folge, "_guard.StartStep();");
        var pass = At(folge, "if (!RefreshSweep(startedAt, stop)) return _guard.Failed(_clock.Elapsed);");   // Fehler: die Sperre wie im regulären Schritt
        Assert.True(decide >= 0 && first > decide && skipped > first && run > skipped && start > run && pass > start,
                    "Folge nach P-7: Entscheidung (Core), ohne Wirkung mit Zeile, sonst warten oder der Bitte-Durchgang");
        var all = Service() + Refresh() + Hints();
        Assert.Single(Regex.Matches(all, @"_refreshPending\.Next\("));
        Assert.Equal(2, Regex.Matches(all, @"\bRefreshSweep\(").Count);   // die Erklärung und dieser eine Aufruf
        foreach (var gone in new[] { "_refreshPendingSince", "_lastRefreshStart", "StatsRefreshRule." })
            Assert.False(all.Contains(gone, StringComparison.Ordinal), $"„{gone}“: die Regeln der Bitte nur noch über StatsRefreshPending");

        // Bitten nur zwischen den Durchgängen – genau ein Holen, am Anfang von Step (oben)
        var takeAll = Body(Refresh(), "private void TakeRequests(");
        Assert.Contains("Interlocked.Exchange(ref _refreshWanted, 0) == 0", takeAll);
        Assert.Contains("_refreshPending.Take(StatsRefreshRequest.TakeAll(_requestsFolder, ", takeAll);
        Assert.Single(Regex.Matches(all, @"TakeRequests\(\);"));
        Assert.Single(Regex.Matches(all, @"StatsRefreshRequest\.TakeAll\("));
        Assert.Single(Regex.Matches(all, @"_refreshPending\.Take\("));
        var skip = Body(Refresh(), "private void SkipRefresh(");
        Assert.Contains("_refreshPending.Drop();", skip);
        Assert.Contains("if (_refreshSkipsLogged.Add(reason)) PostLog(false, StatsLog.RefreshSkipped(reason));", skip);   // einmal je Grund
    }

    [Fact]
    public void Bitte_Durchgang_ohne_Seite_Plan_Hinweise_und_Zeilen_der_Stufen()
    {
        var pass = Body(Refresh(), "private bool RefreshSweep(");
        foreach (var forbidden in new[] { "_toOverview.Post", "_toReading.Post", "ReportReading(", "TryOverview(", "CheckHints", "_schedule.",
                                         "StatsLog.Started", "StatsLog.Resumed", "StatsLog.Finished", "StatsLog.Cancelled", "_overviewWanted",
                                         "_pass." })
            Assert.False(pass.Contains(forbidden, StringComparison.Ordinal), $"der Bitte-Durchgang nennt „{forbidden}“");
        // gedrosselt wie das Zählen (die eine Drossel des Threads), alle Kandidaten, eigenes Token
        var throttle = At(pass, "Throttle();");
        Assert.True(throttle >= 0 && throttle < At(pass, "StatsSweep.Run("));
        Assert.Contains("_throttle, _worker.Pause, refresh.Token);", pass);
        // nur das eigene Token zählt (SetStage(Live) bricht es ab); stop nur vor dem Anlegen und in der Verknüpfung
        Assert.Equal(3, Regex.Matches(pass, @"\bstop\b").Count);   // Parameter, Prüfung vor dem Anlegen, CreateLinkedTokenSource
        // der Beginn kommt aus der Entscheidung (vor dem Öffnen und dem Zählen), nie später gesetzt
        Assert.StartsWith("private bool RefreshSweep(DateTimeOffset startedAt, CancellationToken stop)", pass);
        Assert.DoesNotContain("DateTimeOffset.UtcNow", pass);
        Assert.DoesNotContain("startedAt =", pass);
        Assert.Contains("var all = Candidates(folders);", pass);
        Assert.Contains("StatsSweep.Order(Volatile.Read(ref _first), all)", pass);
        Assert.Matches(@"finally\s*\{[^}]*_hintDirty\.Ran\(summary\?\.Bytes\);[^}]*\}", pass);   // wie Sweep
        var complete = At(pass, "CompletePass();");
        var stand = At(pass, "StandAfterPass(startedAt, onRequest: true);");
        var log = At(pass, "PostLog(false, StatsLog.Refresh(");
        Assert.True(complete >= 0 && stand > complete && log > stand, "fertig: Rest vergessen, Stand, dann die Zeile");
        // auch ein abgebrochener Bitte-Durchgang merkt seine festgeschriebenen Antworten für die Seite
        var failed = At(pass, "if (error is not null)");
        var counted = At(pass, "if (summary is { NewRefs: > 0 }) _refreshCounted = true;");
        var cancelled = At(pass, "if (summary is not { Cancelled: false } done) return true;");
        Assert.True(failed >= 0 && counted > failed && cancelled > counted, "K1: der Merker vor der Rückkehr bei Abbruch");
        Assert.Contains("if (_firstPass)", pass);   // nie das erste Zählen (eben angelegt oder neu aufgebaut)
        // Token: vor dem Anlegen _stopped und stop, veröffentlicht, danach Stufe und Stop noch einmal; freigeben, wer es zuletzt hält
        var check = At(pass, "if (Volatile.Read(ref _stopped) || stop.IsCancellationRequested) return true;");
        var create = At(pass, "CancellationTokenSource.CreateLinkedTokenSource(stop)");
        var publish = At(pass, "Interlocked.Exchange(ref _refreshCts, refresh);");
        var again = At(pass, "if (Volatile.Read(ref _state).Stage == ArtifactsStage.Live || Volatile.Read(ref _stopped)) return true;");
        Assert.True(check >= 0 && create > check && publish > create && again > publish, "Token nach P-7");
        Assert.Contains("Interlocked.Exchange(ref _refreshCts, null)?.Dispose();", pass);
        // Die Seite erfährt neue Antworten erst, wenn sie den Bereich zeigt, nie minimiert
        Assert.Contains("_refreshCounted = true;", pass);
        Assert.Contains("if (state.Stage == ArtifactsStage.Live && _refreshCounted)", Body(Service(), "private TimeSpan? Step("));
        Assert.Contains("_refreshCounted = false;", Body(Service(), "private bool TryOverview("));
        Assert.Single(Regex.Matches(Service() + Refresh(), @"_refreshCounted = true;"));
    }

    [Fact]
    public void Bitte_SetStage_Live_und_Stop_brechen_den_Bitte_Durchgang_ab()
    {
        var service = Service();
        var set = Body(service, "public void SetStage(");
        var write = At(set, "Volatile.Write(ref _state");
        var retire = At(set, "if (stage == ArtifactsStage.Live) RetireRefresh();");
        Assert.True(write >= 0 && retire > write, "erst der neue Stand, dann das Token (K2)");
        var stop = Body(service, "public void Stop(");
        var stopped = At(stop, "_stopped = true;");
        var cancel = At(stop, "RetireRefresh();");
        var join = At(stop, ".Join(StopWait)");
        var release = At(stop, "ReleaseRetired();");
        Assert.True(stopped >= 0 && cancel > stopped && join > cancel && release > join,
                    "Stop: _stopped, dann abbrechen, warten, danach freigeben");
        var retireBody = Body(Refresh(), "private void RetireRefresh(");
        var take = At(retireBody, "Interlocked.Exchange(ref _refreshCts, null)");
        var cancelled = At(retireBody, ".Cancel();");
        var enqueue = At(retireBody, "_retired.Enqueue(");
        Assert.True(take >= 0 && cancelled > take && enqueue > cancelled);
    }

    [Fact]
    public void Bitte_stopped_liest_der_Thread_nur_mit_Volatile_Read()
    {
        var service = Service();
        var refresh = Refresh();
        // der Thread „Statistik“ liest _stopped nur im Bitte-Durchgang, dort nur mit Volatile.Read (nach seinem Interlocked.Exchange)
        var pass = Body(refresh, "private bool RefreshSweep(");
        Assert.Equal(2, Regex.Matches(pass, @"Volatile\.Read\(ref _stopped\)").Count);
        Assert.Equal(2, Regex.Matches(pass, @"_stopped\b").Count);
        foreach (var head in new[] { "private TimeSpan? Step(", "private bool Sweep(", "private bool TryOverview(", "private StatsStore OpenNewStore(",
                                     "private void CompletePass(" })
            Assert.DoesNotContain("_stopped", Body(service, head));
        foreach (var head in new[] { "private void TakeRequests(", "private TimeSpan? StepRefresh(", "private void SkipRefresh(",
                                     "private void StandAfterPass(", "private void WriteStand(" })
            Assert.DoesNotContain("_stopped", Body(refresh, head));
        // geschrieben nur in Stop (UI-Thread), vor RetireRefresh (Interlocked.Exchange); erklärt unter „zwischen den Threads“
        Assert.Single(Regex.Matches(service + refresh + Hints(), @"_stopped = true;"));
        var raw = App("Hosting", "StatsService.cs").Replace("\r\n", "\n");
        var declared = At(raw, "    private bool _stopped;");
        Assert.True(declared > At(raw, "    // zwischen den Threads") && declared < At(raw, "    // nur Thread „Statistik“"),
                    "K4: _stopped steht unter „zwischen den Threads“");
    }

    [Fact]
    public void Bitte_Stand_nach_jedem_fertigen_Durchgang_und_beim_Neuanlegen()
    {
        var service = Service();
        var sweep = Body(service, "private bool Sweep(");
        var opened = At(sweep, "store = OpenStore();");
        var started = At(sweep, "var startedAt = _pass.StartRun(DateTimeOffset.UtcNow);");   // Beginn des ersten Laufs des Durchgangs
        var run = At(sweep, "StatsSweep.Run(");
        var complete = At(sweep, "CompletePass();");
        var stand = At(sweep, "StandAfterPass(startedAt, onRequest: false);");
        Assert.True(opened >= 0 && started > opened && run > started && complete > run && stand > complete,
                    "regulär: Beginn nach dem Öffnen (eine neue Datei vergisst den Rest) und vor dem Zählen, Stand nach CompletePass");
        Assert.Single(Regex.Matches(sweep, @"StandAfterPass\("));
        Assert.Single(Regex.Matches(service + Refresh() + Hints(), @"_pass\.StartRun\("));
        Assert.Equal(2, Regex.Matches(service + Refresh() + Hints(), @"StandAfterPass\(startedAt, onRequest: (true|false)\);").Count);
        var after = Body(Refresh(), "private void StandAfterPass(");
        Assert.Contains("_refreshPending.PassFinished(startedAt, onRequest);", after);   // erledigt nur, was nicht vor dem Beginn kam (Core)
        Assert.Contains("WriteStand(startedAt, DateTimeOffset.UtcNow, complete: !_firstPass);", after);
        var write = Body(Refresh(), "private void WriteStand(");
        Assert.Contains("StatsStandFile.Write(_standPath, StatsStandFile.Build(startedAt, finishedAt, complete, _catalog), out failure)", write);
        Assert.Contains("_standFailuresLogged.Add(", write);
        Assert.Contains("StatsLog.StandFailed(", write);
        Assert.Single(Regex.Matches(service + Refresh() + Hints(), @"StatsStandFile\.Write\("));
        // Created, Rebuilt, SetAside: sofort complete false, ohne Zeiten
        var open = Body(service, "private StatsStore OpenNewStore(");
        var block = At(open, "if (opened != StatsOpened.Existing)");
        Assert.True(block >= 0);
        foreach (var branch in new[] { "case StatsOpened.Created:", "case StatsOpened.Rebuilt:", "case StatsOpened.SetAside:" })
            Assert.True(At(open, branch) >= 0 && At(open, branch) < block, branch);
        Assert.Contains("WriteStand(null, null, complete: false);", open[block..]);
    }

    [Fact]
    public void Bitte_Protokoll_nur_aus_StatsLog()
    {
        var refresh = Refresh();
        var lines = Regex.Matches(refresh, @"(?:PostLog\((?:true|false), |WarnNow\()(?<arg>[^;]*)\);");
        Assert.NotEmpty(lines);
        foreach (Match m in lines) Assert.StartsWith("StatsLog.", m.Groups["arg"].Value);
        Assert.DoesNotContain("_log.", refresh);
    }

    [Fact]
    public void Bericht_der_Hinweise_nur_im_Rueckruf_des_Relays()
    {
        var all = Service() + Refresh() + Hints();
        Assert.Single(Regex.Matches(all, @"StatsHintReportFile\.Write\("));
        Assert.Single(Regex.Matches(all, @"StatsHintReportFile\.Build\("));
        var write = Body(Hints(), "private void WriteHintReport(");
        Assert.Contains("StatsHintReportFile.Write(", write);
        Assert.Contains("StatsPaths.ReportPath(_databasePath)", write);
        Assert.Contains("_hintReportFailuresLogged.Add(", write);
        Assert.Contains("StatsLog.HintReportFailed(", write);
        // gerufen wird er nur aus HandleHints, nach der Zeile an die Seite (nie davor, nie ohne geänderte Zeile)
        Assert.Single(Regex.Matches(all, @"WriteHintReport\(feed\)"));
        var relay = Body(Hints(), "private void HandleHints(");
        var line = relay.IndexOf("feed.Line(always) is not { } json) return;", StringComparison.Ordinal);
        var show = relay.IndexOf("_dispatcher.BeginInvoke(", StringComparison.Ordinal);
        var report = relay.IndexOf("WriteHintReport(feed);", StringComparison.Ordinal);
        Assert.True(line >= 0 && show > line && report > show, "Bericht nach der gesendeten Zeile");
        foreach (var head in new[] { "public void EnterHints(", "public void HintAction(", "private void ShowHints(", "private bool CheckHints(" })
            Assert.DoesNotContain("WriteHintReport", Body(Hints(), head));
    }
}
