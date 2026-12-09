// ProbeRunner.cs
// Zweck: a (8–20 WebGL), b (4 WebGL + 16 DOM), c (zweites
//        Fenster), d1–d5 (30-mal öffnen und schließen: nur dispose, mit loseContext, mit Speicherbereinigung; d4/d5 mit 14
//        festen Kacheln nahe der Grenze), e1/e2
//        (Kosten je Kachel WebGL/DOM in Ruhe, nur Spinner, mit Ausgabe).
// Stand: 2026-11-16
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ClaudeCockpit.Pty.Native;
using Microsoft.Web.WebView2.Core;

namespace TerminalLoadProbe;

internal sealed class ProbeRunner
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly string[] WebView2Variables =
    [
        "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", "WEBVIEW2_USER_DATA_FOLDER",
        "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", "WEBVIEW2_WAIT_FOR_SCRIPT_DEBUGGER",
    ];
    // Umlaute lesbar lassen (nur Ausgabe in eigene Dateien, nie in HTML).
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ProbeOptions _o;
    private readonly Dispatcher _dispatcher;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private readonly List<ProbeWindow> _windows = [];
    private readonly Dictionary<string, Tile> _tiles = new(StringComparer.Ordinal);
    private readonly List<(Tile Tile, double AddMs, bool WebglAtStart, double StartedS)> _allTiles = [];
    private readonly JsonArray _steps = [];
    private readonly JsonArray _events = [];
    private readonly JsonArray _logEntries = [];
    private readonly JsonArray _errors = [];
    private readonly List<string> _protocol = [];
    private readonly StringBuilder _table = new();
    private readonly CancellationTokenSource _limit;
    private readonly string _contentFolder = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    private readonly string _shotDir;
    private readonly string _workDir;
    private readonly int _hostPid = Environment.ProcessId;
    private readonly long _hostCreated;
    private readonly TaskCompletionSource _browserExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CoreWebView2Environment? _env;
    private ConPtyApi? _api;
    private string _browserVersion = "";
    private string _conPty = "";
    private int _eventCursor;
    private int _webglWarnings;
    private int _webglWarningsCursor;
    private bool _aborted;
    private string _browserExitNote = "";
    private JsonArray _leftovers = [];
    private JsonArray? _cycles;
    private int _loseUsed;
    private int _rejectedTiles;
    private int _errorsBeforeCleanup;
    private JsonObject? _selfTest;
    private readonly List<Tile> _orphans = [];   // nur Selbsttest s2: Kacheln, die CleanupAsync absichtlich nicht beendet
    private bool _cleanupLeftovers;
    private bool _orphansStopped;
    private IReadOnlyList<ScreenInfo> _screens = [];
    private ScreenRect _area;
    private string _areaNote = "";

    public ProbeRunner(ProbeOptions options, Dispatcher dispatcher)
    {
        _o = options;
        _dispatcher = dispatcher;
        _limit = new CancellationTokenSource(TimeSpan.FromSeconds(options.LimitSeconds));
        _shotDir = Path.Combine(options.OutDir, "bilder");
        _workDir = Path.Combine(options.OutDir, "arbeit");
        _hostCreated = Native.Times(_hostPid)?.Created ?? 0;
    }

    public void ReportUnhandled(Exception ex) => Error("Unbehandelt: " + ex);

    public async Task<int> RunAsync()
    {
        try
        {
            Directory.CreateDirectory(_o.DataDir);
            Directory.CreateDirectory(_shotDir);
            Directory.CreateDirectory(_workDir);
            ChooseScreen();
            foreach (var name in WebView2Variables) Environment.SetEnvironmentVariable(name, null);
            _api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled: true);
            _conPty = _api.Variant.Description;
            var arguments = _o.Port is { } port ? $"--remote-debugging-port={port}" : null;
            var options = new CoreWebView2EnvironmentOptions(additionalBrowserArguments: arguments);
            _env = await CoreWebView2Environment.CreateAsync(null, _o.DataDir, options);
            _env.BrowserProcessExited += (_, _) => _browserExited.TrySetResult();
            _browserVersion = _env.BrowserVersionString;
            Log($"Lauf {_o.Run}: WebView2-Runtime {_browserVersion}, {_conPty}, Fläche {_area} ({_areaNote}), Ticker {_o.Fps} Bilder/s, {_o.Lines} Zeilen/s");

            switch (_o.Run)
            {
                case "a": await RunAAsync(); break;
                case "b": await RunBAsync(); break;
                case "c": await RunCAsync(); break;
                case "d1": await RunDAsync(lose: false, collectGarbage: false, fixedTiles: 10); break;
                case "d2": await RunDAsync(lose: true, collectGarbage: false, fixedTiles: 10); break;
                case "d3": await RunDAsync(lose: false, collectGarbage: true, fixedTiles: 10); break;
                case "d4": await RunDAsync(lose: false, collectGarbage: false, fixedTiles: 14); break;
                case "d5": await RunDAsync(lose: true, collectGarbage: false, fixedTiles: 14); break;
                case "e1": await RunEAsync("webgl"); break;
                case "e2": await RunEAsync("dom"); break;
                case "s1": await RunSelfTestRejectAsync(); break;
                case "s2": await RunSelfTestCleanupAsync(); break;
            }
        }
        catch (TileRejectedException)
        {
            // Steht schon in der Fehlerliste (AddTileAsync); eine abgelehnte Kachel beendet den Lauf.
        }
        catch (OperationCanceledException) when (_limit.IsCancellationRequested)
        {
            _aborted = true;
            Error($"Zeitlimit von {_o.LimitSeconds} s erreicht; Lauf abgebrochen.");
        }
        catch (Exception ex)
        {
            Error(ex.ToString());
        }

        // Ergebnis und Exit-Code erst nach dem Aufräumen: Fehler dort (ConPTYs, Browserprozess, Reste des eigenen Baums)
        // machen den Lauf ebenfalls falsch.
        _errorsBeforeCleanup = _errors.Count;
        await CleanupAsync();
        var ok = _errors.Count == 0 && !_aborted;
        var exitCode = ok ? 0 : 1;
        if (_selfTest is not null) FinishSelfTest(exitCode);
        WriteResults(ok);
        return exitCode;
    }

    /// <summary>Die Seite hat eine Kachel abgelehnt oder falsch gemeldet; der Fehler steht schon in der Liste.</summary>
    private sealed class TileRejectedException(string message) : Exception(message);

    // ---- Varianten -------------------------------------------------------------------------------------------------

    private async Task RunAAsync()
    {
        var w = await OpenWindowAsync(1, _area, 5, 4);
        var n = 0;
        foreach (var target in new[] { 8, 12, 16, 17, 20 })
        {
            while (n < target)
            {
                n++;
                await AddTileAsync(w, $"a{n:00}", "webgl", 'g');
                await Delay(150);
            }
            await MeasureAsync($"a-{target}", $"{target} WebGL-Kacheln, Ausgabe", 4000, 6000);
        }
    }

    private async Task RunBAsync()
    {
        var w = await OpenWindowAsync(1, _area, 5, 4);
        for (var i = 1; i <= 20; i++)
        {
            await AddTileAsync(w, $"b{i:00}", i <= 4 ? "webgl" : "dom", 'g');
            await Delay(150);
        }
        await MeasureAsync("b-20-g", "4 WebGL + 16 DOM, Ausgabe", 4000, 6000);
        SetModeAll('s');
        await MeasureAsync("b-20-s", "4 WebGL + 16 DOM, nur Spinner", 2000, 6000);
        SetModeAll('p');
        await MeasureAsync("b-20-p", "4 WebGL + 16 DOM, Ruhe", 2000, 6000);
    }

    private async Task RunCAsync()
    {
        var half = _area.Width / 2;
        var left = _area with { Right = _area.Left + half };
        var right = _area with { Left = _area.Left + half };
        var w1 = await OpenWindowAsync(1, left, 4, 4);
        for (var i = 1; i <= 16; i++)
        {
            await AddTileAsync(w1, $"f1-{i:00}", "webgl", 'g');
            await Delay(150);
        }
        await MeasureAsync("c-16", "Fenster 1: 16 WebGL", 4000, 6000);
        var w2 = await OpenWindowAsync(2, right, 4, 2);
        for (var i = 1; i <= 8; i++)
        {
            await AddTileAsync(w2, $"f2-{i:00}", "webgl", 'g');
            await Delay(150);
        }
        await MeasureAsync("c-16+8", "Fenster 1: 16 WebGL, Fenster 2: 8 WebGL", 4000, 6000);
    }

    private async Task RunDAsync(bool lose, bool collectGarbage, int fixedTiles)
    {
        var w = await OpenWindowAsync(1, _area, 4, 4);
        // Feste Kacheln (wie Hauptterminal und Teammates): ungerade mit Ausgabe, gerade in Ruhe – zeigt, ob der Verlust nach
        // Alter oder nach Nutzung geht. Mit f festen und einer neuen Kachel entzieht Chromium einen Kontext, sobald noch
        // 16 − f Kontexte geschlossener Kacheln aktiv sind (10 fest: 6; 14 fest: 2).
        for (var i = 1; i <= fixedTiles; i++)
        {
            await AddTileAsync(w, $"P{i:00}", "webgl", i % 2 == 1 ? 'g' : 'p');
            await Delay(150);
        }
        await MeasureAsync("d-start", $"{fixedTiles} feste WebGL-Kacheln", 3000, 3000);
        var loseUsed = 0;
        var cycles = new JsonArray();
        for (var i = 1; i <= 30; i++)
        {
            var tile = await AddTileAsync(w, $"z{i:00}", "webgl", 'g');
            await Delay(600);
            var reply = await CloseTileAsync(tile, lose);
            if (reply.TryGetProperty("loseUsed", out var used) && used.GetBoolean()) loseUsed++;
            var cycle = new JsonObject
            {
                ["i"] = i, ["tS"] = Math.Round(_clock.Elapsed.TotalSeconds, 2),
                ["closedAlive"] = reply.TryGetProperty("closedAlive", out var a) ? a.GetInt32() : -1,
                ["closedActive"] = reply.TryGetProperty("closedActive", out var c) ? c.GetInt32() : -1,
            };
            if (collectGarbage)
            {
                await w.DevToolsAsync("HeapProfiler.collectGarbage");
                var state = await w.RequestAsync("closedState", null, RequestTimeout);
                cycle["afterGcAlive"] = state.TryGetProperty("closedAlive", out var ga) ? ga.GetInt32() : -1;
                cycle["afterGcActive"] = state.TryGetProperty("closedActive", out var gc) ? gc.GetInt32() : -1;
            }
            cycles.Add(cycle);
            await Delay(150);
        }
        _cycles = cycles;
        _loseUsed = loseUsed;
        Log($"30 Kacheln geöffnet und geschlossen ({DMode()}); geschlossene Leinwände lebend/aktiv je Zyklus: {CycleText()}.");
        await MeasureAsync("d-nach-30", "nach 30-mal Öffnen und Schließen", 4000, 3000);
        var added = 16 - fixedTiles;
        for (var i = 1; i <= added; i++)
        {
            await AddTileAsync(w, $"n{i:00}", "webgl", 'g');
            await Delay(150);
        }
        await MeasureAsync($"d-plus-{added}", $"{fixedTiles} feste + {added} neue WebGL", 4000, 6000);
    }

    private string DMode() => _o.Run switch
    {
        "d2" or "d5" => $"loseContext {_loseUsed}-mal, dann dispose",
        "d3" => "nur dispose, nach jedem Schließen HeapProfiler.collectGarbage",
        _ => "nur dispose",
    };

    private string CycleText() => _cycles is null ? "" : string.Join(" ", _cycles.Select(x =>
        $"{x!["i"]}: {x["closedAlive"]}/{x["closedActive"]}" +
        (x["afterGcAlive"] is { } ga ? $" (GC {ga}/{x["afterGcActive"]})" : "")));
    private async Task RunEAsync(string renderer)
    {
        var w = await OpenWindowAsync(1, _area, 4, 2);
        await MeasureAsync("e-0", "leere Seite", 3000, 6000);
        for (var i = 1; i <= 8; i++)
        {
            await AddTileAsync(w, $"e{i}", renderer, 'p');
            await Delay(150);
        }
        await MeasureAsync("e-8-p", $"8 {Label(renderer)}, Ruhe", 4000, 6000);
        SetModeAll('s');
        await MeasureAsync("e-8-s", $"8 {Label(renderer)}, nur Spinner", 3000, 6000);
        SetModeAll('g');
        await MeasureAsync("e-8-g", $"8 {Label(renderer)}, Ausgabe", 3000, 6000);
    }

    private static string Label(string renderer) => renderer == "webgl" ? "WebGL" : "DOM";

    // ---- Bausteine -------------------------------------------------------------------------------------------------

    private void ChooseScreen()
    {
        _screens = Native.Screens();
        var target = _screens.FirstOrDefault(s => !s.Primary);
        if (target is not null)
        {
            _areaNote = "erster Nicht-Hauptbildschirm";
        }
        else
        {
            target = _screens.FirstOrDefault(s => s.Primary) ?? _screens.FirstOrDefault();
            _areaNote = "Hauptbildschirm (kein zweiter)";
        }
        _area = target?.Work ?? new ScreenRect(0, 0, 1600, 900);
    }

    private async Task<ProbeWindow> OpenWindowAsync(int number, ScreenRect bounds, int cols, int rows)
    {
        var w = new ProbeWindow(number, bounds);
        w.PageMessage += OnPageMessage;
        w.LogEntry += OnLogEntry;
        _windows.Add(w);
        var url = $"https://{ProbeWindow.HostName}/index.html?win={number}&build={Environment.OSVersion.Version.Build}";
        await w.InitializeAsync(_env!, _contentFolder, url, RequestTimeout);
        await w.RequestAsync("layout", new { cols, rows }, RequestTimeout);
        Log($"Fenster {number} offen: {bounds}, Raster {cols} × {rows}.");
        return w;
    }

    /// <summary>
    /// Legt eine Kachel auf der Seite an und startet erst danach ihre ConPTY. Jede Abweichung der Antwort – Fehler der
    /// Seite (Ausnahme in probe.js, Antwort mit error), anderer Renderer, WebGL nicht geladen oder Leinwand nicht
    /// gefunden, DOM-Kachel mit WebGL, ungültige Größe – ist ein Fehler des Laufs: Die Kachel startet nicht, die Seite
    /// räumt sie weg (bei error schon selbst, sonst über close mit loseContext), und TileRejectedException beendet den
    /// Lauf. Einen stillen Rückfall auf DOM gibt es nicht; Rückfälle nach Kontextverlust zählt die Zusammenfassung.
    /// </summary>
    private async Task<Tile> AddTileAsync(ProbeWindow w, string id, string renderer, char mode)
    {
        _limit.Token.ThrowIfCancellationRequested();
        var started = _clock.Elapsed;
        var reply = await w.RequestAsync("add", new { id, renderer }, RequestTimeout);
        var addMs = (_clock.Elapsed - started).TotalMilliseconds;
        if (reply.TryGetProperty("error", out var e) && e.ValueKind != JsonValueKind.Null)
            throw Reject($"Kachel {id} ({renderer}): Seite meldet Fehler „{e}“; nicht gestartet.");
        if (CheckAddReply(reply, renderer, out var cols, out var rows) is { } problem)
        {
            try
            {
                await w.RequestAsync("close", new { id, lose = true }, RequestTimeout);
            }
            catch (Exception ex) when (ex is TimeoutException or TaskCanceledException)
            {
                Log($"Kachel {id}: Schließen auf der Seite ohne Antwort.");
            }
            throw Reject($"Kachel {id} ({renderer}): {problem}; nicht gestartet.");
        }
        var tile = new Tile(id, w, renderer);
        _tiles[id] = tile;
        tile.Start(_api!, _o, _workDir, (short)cols, (short)rows, mode, $"p2-{_o.Run}-{id}", _dispatcher);
        _allTiles.Add((tile, addMs, renderer == "webgl", started.TotalSeconds));
        return tile;
    }

    private TileRejectedException Reject(string message)
    {
        _rejectedTiles++;
        Error(message);
        return new TileRejectedException(message);
    }

    /// <returns>null, wenn die Antwort auf add zur angeforderten Kachel passt, sonst die Abweichung.</returns>
    private static string? CheckAddReply(JsonElement reply, string renderer, out int cols, out int rows)
    {
        static int Int(JsonElement r, string key) =>
            r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
        static bool Flag(JsonElement r, string key) => r.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

        cols = Int(reply, "cols");
        rows = Int(reply, "rows");
        var answered = reply.TryGetProperty("renderer", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        if (answered != renderer) return $"Antwort nennt Renderer „{answered ?? "–"}“";
        if (cols is < 1 or > 9999 || rows is < 1 or > 9999) return $"ungültige Größe {cols} × {rows}";
        if (renderer == "webgl" && !Flag(reply, "webgl")) return "WebGL nicht geladen";
        if (renderer == "webgl" && !Flag(reply, "glFound")) return "Leinwand des WebGL-Addons nicht gefunden";
        if (renderer == "dom" && (Flag(reply, "webgl") || Flag(reply, "glFound"))) return "DOM-Kachel meldet WebGL";
        return null;
    }

    // ---- Selbsttests (belegen die Fehlerwege; erwartet: Exit 1 und selfTest.ok) ------------------------------------

    /// <summary>s1: eine Kachel mit schon vergebener Kennung – probe.js wirft, die Antwort trägt error. Erwartet: genau
    /// ein Fehler, keine zweite ConPTY, die erste Kachel unberührt, Exit 1.</summary>
    private async Task RunSelfTestRejectAsync()
    {
        _selfTest = new JsonObject { ["art"] = "abgelehnte Kachel (doppelte Kennung)" };
        var w = await OpenWindowAsync(1, _area, 2, 1);
        await AddTileAsync(w, "k1", "dom", 'p');
        await Delay(500);
        var tickers = CountTickers();
        var tiles = _allTiles.Count;
        var errors = _errors.Count;
        var rejected = false;
        try
        {
            await AddTileAsync(w, "k1", "dom", 'p');
        }
        catch (TileRejectedException)
        {
            rejected = true;
        }
        await Delay(500);
        _selfTest["abgelehnt"] = rejected;
        _selfTest["fehlerVermerkt"] = _errors.Count == errors + 1;
        _selfTest["nichtGestartet"] = _allTiles.Count == tiles && CountTickers() == tickers;
        _selfTest["ersteKachelUnberuehrt"] = _tiles.ContainsKey("k1") && tickers == 1;
    }

    /// <summary>s2: Fehler nur beim Aufräumen – eine Kachel wird aus der Liste genommen, CleanupAsync beendet sie nicht,
    /// die Restesuche findet ihre ConPTY. Erwartet: kein Fehler vor dem Aufräumen, danach einer, Exit 1; die verwaiste
    /// Kachel beendet das Prüfprogramm nach der Restesuche selbst.</summary>
    private async Task RunSelfTestCleanupAsync()
    {
        _selfTest = new JsonObject { ["art"] = "Fehler beim Aufräumen (verwaiste ConPTY)" };
        var w = await OpenWindowAsync(1, _area, 2, 1);
        await AddTileAsync(w, "k1", "dom", 'p');
        var orphan = await AddTileAsync(w, "k2", "dom", 'p');
        _tiles.Remove("k2");
        _orphans.Add(orphan);
        await Delay(1000);
    }

    private int CountTickers() => ProcessMeter.Sample(_hostPid, _hostCreated, _o.DataDir).Count(p => p.Group == "ticker");

    private void FinishSelfTest(int exitCode)
    {
        var s = _selfTest!;
        s["fehlerVorDemAufraeumen"] = _errorsBeforeCleanup;
        s["fehlerNachDemAufraeumen"] = _errors.Count;
        s["exitCode"] = exitCode;
        bool Flag(string key) => s[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        s["ok"] = _o.Run == "s1"
            ? Flag("abgelehnt") && Flag("fehlerVermerkt") && Flag("nichtGestartet") && Flag("ersteKachelUnberuehrt")
              && _errorsBeforeCleanup == 1 && _errors.Count == 1 && exitCode == 1
            : _errorsBeforeCleanup == 0 && _cleanupLeftovers && _errors.Count > 0 && _orphansStopped && exitCode == 1;
    }

    /// <returns>Antwort der Seite: loseUsed, closedAlive, closedActive.</returns>
    private async Task<JsonElement> CloseTileAsync(Tile tile, bool lose)
    {
        var reply = await tile.Window.RequestAsync("close", new { id = tile.Id, lose }, RequestTimeout);
        _tiles.Remove(tile.Id);
        await tile.StopAsync();
        return reply;
    }

    private void SetModeAll(char mode)
    {
        foreach (var tile in _tiles.Values) tile.SetMode(mode);
        Log($"Ticker aller Kacheln auf {mode}.");
    }

    private Task Delay(int ms) => ms <= 0 ? Task.CompletedTask : Task.Delay(ms, _limit.Token);

    private void OnPageMessage(ProbeWindow w, JsonElement message)
    {
        var type = message.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "event":
                var item = JsonNode.Parse(message.GetRawText())!.AsObject();
                item.Remove("type");
                item["tS"] = Math.Round(_clock.Elapsed.TotalSeconds, 3);
                item["win"] = w.Number;
                _events.Add(item);
                Log($"Ereignis F{w.Number}: {item.ToJsonString()}");
                break;
            case "resize":
                if (message.TryGetProperty("id", out var id) && id.GetString() is { } key && _tiles.TryGetValue(key, out var tile))
                    tile.Resize(message.GetProperty("cols").GetInt32(), message.GetProperty("rows").GetInt32());
                break;
            case "error":
                Error($"Seite F{w.Number}: {(message.TryGetProperty("message", out var m) ? m.GetString() : "?")}");
                break;
        }
    }

    private void OnLogEntry(ProbeWindow w, string level, string text)
    {
        var webgl = text.Contains("WebGL", StringComparison.OrdinalIgnoreCase);
        if (webgl) _webglWarnings++;
        if ((webgl || level == "error") && _logEntries.Count < 500)
        {
            _logEntries.Add(new JsonObject
            {
                ["tS"] = Math.Round(_clock.Elapsed.TotalSeconds, 3), ["win"] = w.Number, ["level"] = level,
                ["text"] = text.Length > 300 ? text[..300] : text,
            });
        }
    }

    private async Task MeasureAsync(string name, string label, int settleMs, int measureMs)
    {
        await Delay(settleMs);
        using var gpu = GpuCounters.TryOpen();
        var before = ProcessMeter.Sample(_hostPid, _hostCreated, _o.DataDir);
        foreach (var w in _windows) await w.RequestAsync("stats", new { reset = true }, RequestTimeout);
        var t0 = _clock.Elapsed;
        await Delay(measureMs);
        var after = ProcessMeter.Sample(_hostPid, _hostCreated, _o.DataDir);
        var wallMs = (_clock.Elapsed - t0).TotalMilliseconds;
        var gpuSample = gpu?.CollectAndRead();

        var pages = new JsonArray();
        foreach (var w in _windows)
            pages.Add(JsonNode.Parse((await w.RequestAsync("stats", new { reset = false }, RequestTimeout)).GetRawText()));
        var renderers = await RendererMapAsync();
        var shots = new JsonArray();
        foreach (var w in _windows)
        {
            var file = $"{_o.Run}-{name}-f{w.Number}.png";
            if (await w.ScreenshotAsync(Path.Combine(_shotDir, file))) shots.Add(file);
        }

        var processes = BuildProcesses(before, after, wallMs, gpuSample, out var groups);
        var events = new JsonArray();
        for (var i = _eventCursor; i < _events.Count; i++) events.Add(_events[i]!.DeepClone());
        _eventCursor = _events.Count;
        var warnings = _webglWarnings - _webglWarningsCursor;
        _webglWarningsCursor = _webglWarnings;

        var step = new JsonObject
        {
            ["name"] = name, ["label"] = label, ["tS"] = Math.Round(t0.TotalSeconds, 2), ["measureMs"] = Math.Round(wallMs),
            ["pages"] = pages, ["renderers"] = renderers, ["groups"] = groups, ["processes"] = processes,
            ["events"] = events, ["webglWarnings"] = warnings, ["screenshots"] = shots, ["gpuCounters"] = gpuSample is not null,
        };
        _steps.Add(step);
        AppendRow(step);
        Log($"Messung {name} ({label}) fertig: {RowText(step)}");
    }

    private async Task<JsonArray> RendererMapAsync()
    {
        var list = new JsonArray();
        try
        {
            var infos = await _env!.GetProcessExtendedInfosAsync();
            foreach (var info in infos)
            {
                var frames = new JsonArray();
                foreach (var frame in info.AssociatedFrameInfos)
                    frames.Add(new JsonObject { ["source"] = frame.Source, ["kind"] = frame.FrameKind.ToString() });
                list.Add(new JsonObject
                {
                    ["pid"] = info.ProcessInfo.ProcessId, ["kind"] = info.ProcessInfo.Kind.ToString(), ["frames"] = frames,
                });
            }
        }
        catch (Exception ex)
        {
            list.Add(new JsonObject { ["error"] = ex.Message });
        }
        return list;
    }

    private static JsonArray BuildProcesses(List<ProcSample> before, List<ProcSample> after, double wallMs, GpuSample? gpu,
        out JsonObject groups)
    {
        var earlier = before.ToDictionary(p => p.Pid);
        var list = new JsonArray();
        var sums = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var p in after)
        {
            var delta = earlier.TryGetValue(p.Pid, out var b) ? p.Cpu100ns - b.Cpu100ns : p.Cpu100ns;
            var cpuPct = wallMs > 0 ? delta / (wallMs * 10_000.0) * 100.0 : 0;
            var privWs = (p.Memory?.PrivateWorkingSet ?? 0) / 1048576.0;
            var priv = (p.Memory?.PrivateBytes ?? 0) / 1048576.0;
            var ded = (gpu?.Dedicated.GetValueOrDefault(p.Pid) ?? 0) / 1048576.0;
            var shared = (gpu?.Shared.GetValueOrDefault(p.Pid) ?? 0) / 1048576.0;
            var g3d = gpu?.Engine3D.GetValueOrDefault(p.Pid) ?? 0;
            list.Add(new JsonObject
            {
                ["pid"] = p.Pid, ["parent"] = p.ParentPid, ["name"] = p.Name, ["group"] = p.Group,
                ["dataDirInCommandLine"] = p.DataDirMatch, ["cpuPct"] = Math.Round(cpuPct, 2),
                ["privateWorkingSetMB"] = Math.Round(privWs, 1), ["privateBytesMB"] = Math.Round(priv, 1),
                ["workingSetMB"] = Math.Round((p.Memory?.WorkingSet ?? 0) / 1048576.0, 1),
                ["gpuDedicatedMB"] = Math.Round(ded, 1), ["gpuSharedMB"] = Math.Round(shared, 1),
                ["gpu3dPct"] = Math.Round(g3d, 2), ["gpuAllPct"] = Math.Round(gpu?.EngineAll.GetValueOrDefault(p.Pid) ?? 0, 2),
            });
            var keys = new List<string> { p.Group, "alle" };
            if (p.Name.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase)) keys.Add("webview2");
            if (p.Group is "openconsole" or "ticker") keys.Add("pty");
            foreach (var key in keys)
            {
                if (!sums.TryGetValue(key, out var s)) sums[key] = s = new double[7];
                s[0]++; s[1] += cpuPct; s[2] += privWs; s[3] += priv; s[4] += ded; s[5] += shared; s[6] += g3d;
            }
        }
        groups = new JsonObject();
        foreach (var (key, s) in sums)
        {
            groups[key] = new JsonObject
            {
                ["count"] = (int)s[0], ["cpuPct"] = Math.Round(s[1], 2), ["privateWorkingSetMB"] = Math.Round(s[2], 1),
                ["privateBytesMB"] = Math.Round(s[3], 1), ["gpuDedicatedMB"] = Math.Round(s[4], 1),
                ["gpuSharedMB"] = Math.Round(s[5], 1), ["gpu3dPct"] = Math.Round(s[6], 2),
            };
        }
        return list;
    }

    // ---- Zusammenfassung -------------------------------------------------------------------------------------------

    /// <summary>Zahl aus einem Feld; Werte aus der Seite (JsonElement) und eigene (int, long, double) gleichermaßen.</summary>
    private static double Num(JsonNode? node, string key)
    {
        if (node is not JsonObject o || o[key] is not JsonValue v) return 0;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return 0;
    }

    private static string F(double value, int digits = 1) => value.ToString("F" + digits.ToString(CultureInfo.InvariantCulture), De);

    private static string G(JsonObject step, string group, string key, int digits = 1) =>
        step["groups"]?[group] is { } g ? F(Num(g, key), digits) : "–";

    private string RendererText(JsonObject step)
    {
        var parts = new List<string>();
        var renderers = step["renderers"]!.AsArray();
        var count = renderers.Count(r => r?["kind"]?.GetValue<string>() == "Renderer");
        foreach (var w in _windows)
        {
            var pid = renderers.FirstOrDefault(r => r?["frames"] is JsonArray frames && frames.Any(f =>
                f?["source"]?.GetValue<string>() is { } s && s.Contains($"win={w.Number}&", StringComparison.Ordinal)))?["pid"];
            parts.Add($"F{w.Number}→{pid?.ToString() ?? "?"}");
        }
        return $"{count} ({string.Join(", ", parts)})";
    }

    private static string LossText(JsonObject step)
    {
        var events = step["events"]!.AsArray();
        string Ids(string kind, bool closed) => string.Join(" ", events
            .Where(e => e?["kind"]?.GetValue<string>() == kind && (e["closed"]?.GetValue<bool>() ?? false) == closed)
            .Select(e => e!["id"]?.GetValue<string>()));
        var parts = new List<string>();
        foreach (var (kind, label) in new[] { ("lost", "verloren"), ("contextLoss", "Rückfall DOM"), ("restored", "wiederhergestellt") })
        {
            var open = Ids(kind, closed: false);
            if (open.Length > 0) parts.Add($"{label}: {open}");
            var closed = Ids(kind, closed: true);
            if (closed.Length > 0) parts.Add($"{label} (geschlossen): {closed}");
        }
        var intentional = events.Count(e => e?["kind"]?.GetValue<string>() == "lostIntentional");
        if (intentional > 0) parts.Add($"loseContext: {intentional}");
        var warnings = (int)Num(step, "webglWarnings");
        if (warnings > 0) parts.Add($"Warnungen: {warnings}");
        return parts.Count == 0 ? "–" : string.Join("; ", parts);
    }

    private static string FpsText(JsonObject step) => string.Join("; ", step["pages"]!.AsArray().Select(p =>
    {
        var f = p?["fps"];
        return $"F{Num(p, "win")}: {F(Num(f, "fps"))} · {F(Num(f, "p95"))} · {F(Num(f, "max"))}";
    }));

    private static string LongTaskText(JsonObject step) => string.Join("; ", step["pages"]!.AsArray().Select(p =>
    {
        var l = p?["longTasks"];
        return $"{Num(l, "count")} / {F(Num(l, "totalMs"), 0)}";
    }));

    private static string TileText(JsonObject step)
    {
        double webgl = 0, all = 0;
        foreach (var p in step["pages"]!.AsArray())
        {
            webgl += Num(p, "activeWebgl");
            all += p?["tiles"]?.AsArray().Count ?? 0;
        }
        var closed = step["pages"]!.AsArray().Sum(p => p?["closed"]?.AsArray().Count ?? 0);
        if (closed == 0) return $"{webgl} / {all}";
        var alive = step["pages"]!.AsArray().Sum(p => Num(p, "closedAlive"));
        var active = step["pages"]!.AsArray().Sum(p => Num(p, "closedActive"));
        return $"{webgl} / {all}; zu {closed}: lebend {alive}, aktiv {active}";
    }

    private string RowText(JsonObject step) =>
        $"| {step["name"]} | {step["label"]} | {TileText(step)} | {LossText(step)} | {RendererText(step)} | {FpsText(step)} | " +
        $"{LongTaskText(step)} | {G(step, "alle", "cpuPct")} · {G(step, "webview2", "cpuPct")} · {G(step, "gpu-process", "cpuPct")} · " +
        $"{G(step, "renderer", "cpuPct")} · {G(step, "openconsole", "cpuPct")} · {G(step, "ticker", "cpuPct")} · {G(step, "host", "cpuPct")} | " +
        $"{G(step, "webview2", "privateWorkingSetMB", 0)} · {G(step, "gpu-process", "privateWorkingSetMB", 0)} · " +
        $"{G(step, "renderer", "privateWorkingSetMB", 0)} · {G(step, "openconsole", "privateWorkingSetMB", 0)} · " +
        $"{G(step, "ticker", "privateWorkingSetMB", 0)} · {G(step, "host", "privateWorkingSetMB", 0)} | " +
        $"{G(step, "webview2", "privateBytesMB", 0)} | {G(step, "alle", "gpuDedicatedMB", 0)} · {G(step, "alle", "gpuSharedMB", 0)} | " +
        $"{G(step, "alle", "gpu3dPct")} |";

    private void AppendRow(JsonObject step) => _table.AppendLine(RowText(step));

    /// <summary>Bewusste Rückfälle auf DOM: onContextLoss an Kacheln, die noch offen waren.</summary>
    private int DomFallbacks() => _events.Count(e => e?["kind"]?.GetValue<string>() == "contextLoss"
        && !(e["closed"] is JsonValue c && c.TryGetValue<bool>(out var closed) && closed));

    private string Summary(bool ok)
    {
        var s = new StringBuilder();
        s.AppendLine($"# P2 viele Terminals – Lauf {_o.Run}");
        s.AppendLine();
        s.AppendLine($"- Ergebnis: {(ok ? "fertig" : _aborted ? "abgebrochen (Zeitlimit)" : "mit Fehlern")}; Dauer {F(_clock.Elapsed.TotalSeconds)} s; Beginn {_startedUtc:yyyy-MM-dd HH:mm:ss} UTC");
        s.AppendLine($"- WebView2-Runtime {_browserVersion}; {_conPty}; Windows {Environment.OSVersion.Version}; {Environment.ProcessorCount} logische Kerne");
        s.AppendLine($"- Fläche {_area} ({_areaNote}); Bildschirme: {string.Join("; ", _screens.Select(x => $"{x.Bounds}{(x.Primary ? " Haupt" : "")}"))}");
        s.AppendLine($"- Ticker je Kachel: {_o.Fps} Bilder/s, {_o.Lines} Zeilen/s im Modus g (p = Ruhe, s = nur Spinner)");
        s.AppendLine($"- Browserprozess: {_browserExitNote}; Reste des eigenen Baums nach dem Aufräumen: {(_leftovers.Count == 0 ? "keine" : _leftovers.ToJsonString(Compact))}");
        s.AppendLine($"- Konsolenmeldungen des Browsers mit „WebGL“: {_webglWarnings}");
        s.AppendLine($"- Kacheln abgelehnt (nicht gestartet, Fehler): {_rejectedTiles}; Rückfälle auf DOM nach Kontextverlust (`onContextLoss` offener Kacheln): {DomFallbacks()}; Fehler vor dem Aufräumen {_errorsBeforeCleanup}, danach {_errors.Count}");
        if (_selfTest is not null)
            s.AppendLine($"- Selbsttest {_o.Run}: {(_selfTest["ok"] is JsonValue v && v.TryGetValue<bool>(out var passed) && passed ? "ok" : "ABWEICHUNG")} – {_selfTest.ToJsonString(Compact)}");
        s.AppendLine();
        s.AppendLine("Spalten: WebGL aktiv / Kacheln; Verluste im Schritt (Kennungen; „geschlossen“ = Kachel war schon zu); Renderer-Prozesse (Fenster → PID); Bildrate je Fenster: Bilder/s Ø · p95 · max Abstand in ms (requestAnimationFrame); lange Aufgaben Anzahl / ms; CPU in % eines Kerns: alle · WebView2 gesamt · GPU-Prozess · Renderer · OpenConsole · Ticker · Prüfprogramm; privater Arbeitssatz MB: WebView2 gesamt · GPU · Renderer · OpenConsole · Ticker · Prüfprogramm; private Bytes WebView2 MB; GPU-Speicher MB dediziert · geteilt; GPU 3D % (Summe der Prozesse).");
        s.AppendLine();
        s.AppendLine("| Schritt | Inhalt | WebGL / Kacheln | Verluste | Renderer | Bilder/s · p95 · max | lange Aufgaben | CPU % | priv. AS MB | priv. Bytes MB | GPU MB | GPU 3D % |");
        s.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|");
        s.Append(_table);
        s.AppendLine();
        s.AppendLine("## Ereignisse der Seiten");
        s.AppendLine();
        if (_events.Count == 0) s.AppendLine("keine");
        foreach (var e in _events)
        {
            s.AppendLine($"- {F(Num(e, "tS"), 2)} s · F{Num(e, "win")} · {e?["id"]?.GetValue<string>() ?? "–"} · {e?["kind"]?.GetValue<string>()}" +
                $"{((e?["closed"]?.GetValue<bool>() ?? false) ? " (geschlossen)" : "")}{(e?["state"] is { } st ? " " + st : "")}");
        }
        s.AppendLine();
        s.AppendLine("## Konsolenmeldungen des Browsers (WebGL oder Fehler, höchstens 500)");
        s.AppendLine();
        if (_logEntries.Count == 0) s.AppendLine("keine");
        foreach (var e in _logEntries.Take(60))
            s.AppendLine($"- {F(Num(e, "tS"), 2)} s · F{Num(e, "win")} · {e?["level"]} · {e?["text"]}");
        if (_logEntries.Count > 60) s.AppendLine($"- … {_logEntries.Count - 60} weitere im JSON");
        if (_o.Run is "e1" or "e2") AppendPerTile(s);
        if (_cycles is not null)
        {
            s.AppendLine();
            s.AppendLine($"## 30-mal Öffnen und Schließen ({DMode()})");
            s.AppendLine();
            s.AppendLine("Geschlossene WebGL-Leinwände nach jedem Schließen, lebend / mit aktivem Kontext (WeakRef, isContextLost); bei d3 dahinter nach der erzwungenen Speicherbereinigung:");
            s.AppendLine();
            s.AppendLine(CycleText());
        }
        if (_errors.Count > 0)
        {
            s.AppendLine();
            s.AppendLine("## Fehler");
            s.AppendLine();
            foreach (var e in _errors) s.AppendLine($"- {e}");
        }
        return s.ToString();
    }

    /// <summary>Kosten je Kachel: (Schritt − leere Seite) / 8.</summary>
    private void AppendPerTile(StringBuilder s)
    {
        var baseline = _steps.FirstOrDefault(x => x?["name"]?.GetValue<string>() == "e-0")?.AsObject();
        if (baseline is null) return;
        s.AppendLine();
        s.AppendLine("## Kosten je Kachel ((Schritt − leere Seite) / 8)");
        s.AppendLine();
        s.AppendLine("| Schritt | CPU % WebView2 | CPU % OpenConsole + Ticker | priv. AS MB WebView2 | davon GPU | davon Renderer | priv. Bytes MB WebView2 | priv. AS MB OpenConsole | priv. AS MB Ticker | GPU MB dediziert | GPU 3D % |");
        s.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var node in _steps)
        {
            var step = node!.AsObject();
            if (step["name"]?.GetValue<string>() == "e-0") continue;
            double D(string group, string key) => (Num(step["groups"]?[group], key) - Num(baseline["groups"]?[group], key)) / 8.0;
            s.AppendLine($"| {step["name"]} | {F(D("webview2", "cpuPct"), 2)} | {F(D("pty", "cpuPct"), 2)} | {F(D("webview2", "privateWorkingSetMB"))} | " +
                $"{F(D("gpu-process", "privateWorkingSetMB"))} | {F(D("renderer", "privateWorkingSetMB"))} | {F(D("webview2", "privateBytesMB"))} | " +
                $"{F(D("openconsole", "privateWorkingSetMB"))} | {F(D("ticker", "privateWorkingSetMB"))} | {F(D("alle", "gpuDedicatedMB"))} | {F(D("alle", "gpu3dPct"), 2)} |");
        }
    }

    // ---- Ende ------------------------------------------------------------------------------------------------------

    /// <summary>Beendet alle ConPTYs, schließt die Fenster, wartet auf das Ende des Browserprozesses und sucht Reste des
    /// eigenen Baums. Jede Störung dabei ist ein Fehler des Laufs (Exit 1). Wirft nie.</summary>
    private async Task CleanupAsync()
    {
        try
        {
            try
            {
                await Task.WhenAll(_tiles.Values.ToList().Select(t => t.StopAsync()));
            }
            catch (Exception ex)
            {
                Error("Aufräumen: Beenden der ConPTYs gescheitert: " + ex.Message);
            }
            _tiles.Clear();
            foreach (var w in _windows) w.CloseView();
            if (_env is null)
            {
                _browserExitNote = "nicht gestartet";
            }
            else
            {
                var done = await Task.WhenAny(_browserExited.Task, Task.Delay(TimeSpan.FromSeconds(15)));
                _browserExitNote = done == _browserExited.Task ? "beendet" : "nach 15 s nicht beendet";
                if (done != _browserExited.Task) Error("Aufräumen: Browserprozess nach 15 s nicht beendet.");
            }
            await Task.Delay(500);
            _leftovers = [];
            foreach (var p in ProcessMeter.Sample(_hostPid, _hostCreated, _o.DataDir).Where(p => p.Pid != _hostPid))
                _leftovers.Add(new JsonObject { ["pid"] = p.Pid, ["name"] = p.Name, ["group"] = p.Group });
            Log($"Aufgeräumt: Browserprozess {_browserExitNote}, Reste {_leftovers.Count}.");
            if (_leftovers.Count > 0)
            {
                _cleanupLeftovers = true;
                Error($"Aufräumen: {_leftovers.Count} Prozess(e) des eigenen Baums laufen noch ({string.Join(", ",
                    _leftovers.Select(x => $"{x!["name"]} {x["pid"]}"))}).");
            }
            if (_orphans.Count > 0)
            {
                // Nur Selbsttest s2: die absichtlich verwaisten Kacheln jetzt doch beenden und nachsehen.
                await Task.WhenAll(_orphans.Select(t => t.StopAsync()));
                await Task.Delay(500);
                _orphansStopped = !ProcessMeter.Sample(_hostPid, _hostCreated, _o.DataDir).Any(p => p.Pid != _hostPid);
                Log($"Selbsttest: verwaiste Kacheln beendet, Baum danach {(_orphansStopped ? "leer" : "nicht leer")}.");
            }
        }
        catch (Exception ex)
        {
            Error("Aufräumen: " + ex.Message);
        }
    }

    private void WriteResults(bool ok)
    {
        try
        {
            var tiles = new JsonArray();
            foreach (var (tile, addMs, webgl, startedS) in _allTiles)
            {
                tiles.Add(new JsonObject
                {
                    ["id"] = tile.Id, ["win"] = tile.Window.Number, ["renderer"] = tile.Renderer, ["webglAtStart"] = webgl,
                    ["addMs"] = Math.Round(addMs, 1), ["startedS"] = Math.Round(startedS, 2), ["pid"] = tile.ProcessId,
                    ["ptyBytes"] = tile.PtyBytes, ["exitCode"] = tile.ExitCode, ["terminated"] = tile.WasTerminated,
                });
            }
            var result = new JsonObject
            {
                ["run"] = _o.Run, ["ok"] = ok, ["aborted"] = _aborted, ["startedUtc"] = _startedUtc.ToString("O"),
                ["durationS"] = Math.Round(_clock.Elapsed.TotalSeconds, 1),
                ["runtime"] = new JsonObject
                {
                    ["browserVersion"] = _browserVersion, ["conpty"] = _conPty, ["os"] = Environment.OSVersion.Version.ToString(),
                    ["processors"] = Environment.ProcessorCount, ["hello"] = _windows.Count > 0 && _windows[0].Hello.ValueKind == JsonValueKind.Object
                        ? JsonNode.Parse(_windows[0].Hello.GetRawText()) : null,
                },
                ["options"] = new JsonObject { ["fps"] = _o.Fps, ["lines"] = _o.Lines, ["port"] = _o.Port, ["limitS"] = _o.LimitSeconds },
                ["area"] = _area.ToString(), ["areaNote"] = _areaNote,
                ["screens"] = new JsonArray(_screens.Select(x => (JsonNode)new JsonObject
                {
                    ["bounds"] = x.Bounds.ToString(), ["work"] = x.Work.ToString(), ["primary"] = x.Primary,
                }).ToArray()),
                ["steps"] = _steps.DeepClone(), ["events"] = _events.DeepClone(), ["logEntries"] = _logEntries.DeepClone(),
                ["tiles"] = tiles, ["browserExit"] = _browserExitNote, ["leftovers"] = _leftovers.DeepClone(),
                ["webglWarnings"] = _webglWarnings, ["errors"] = _errors.DeepClone(), ["cycles"] = _cycles?.DeepClone(),
                ["loseContextUsed"] = _loseUsed, ["rejectedTiles"] = _rejectedTiles, ["domFallbacks"] = DomFallbacks(),
                ["errorsBeforeCleanup"] = _errorsBeforeCleanup, ["selfTest"] = _selfTest?.DeepClone(),
            };
            File.WriteAllText(Path.Combine(_o.OutDir, $"{_o.Run}.json"), result.ToJsonString(Indented), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(_o.OutDir, $"{_o.Run}-zusammenfassung.md"), Summary(ok), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            _protocol.Add("Ergebnis nicht geschrieben: " + ex);
        }
        try
        {
            File.WriteAllLines(Path.Combine(_o.OutDir, $"{_o.Run}-protokoll.txt"), _protocol, new UTF8Encoding(false));
        }
        catch (IOException)
        {
            // nichts weiter
        }
    }

    private void Log(string text) => _protocol.Add($"{_clock.Elapsed.TotalSeconds,8:F2} s  {text}");

    private void Error(string text)
    {
        _errors.Add(text);
        Log("FEHLER: " + text);
    }
}
