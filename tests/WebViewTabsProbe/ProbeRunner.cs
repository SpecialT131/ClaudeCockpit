// ProbeRunner.cs
// Stand: 2026-11-25
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace WebViewTabsProbe;

internal sealed class ProbeRunner
{
    private const string LoginUrl = "https://claude.ai/login";
    private static readonly TimeSpan NavigationTimeout = TimeSpan.FromSeconds(60);
    private static readonly string[] WebView2Variables =
    [
        "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", "WEBVIEW2_USER_DATA_FOLDER",
        "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", "WEBVIEW2_WAIT_FOR_SCRIPT_DEBUGGER",
    ];
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // Zeitgeberseite des Modus ticks; @TAG@ wird je Steuerelement ersetzt.
    private const string TickPage = """
        <!doctype html><html><head><meta charset="utf-8"><title>tick @TAG@</title></head><body style="background:#123;color:#fff;font:14px sans-serif">
        <p>M9c Zeitgeberseite @TAG@</p>
        <script>
        const tag = '@TAG@';
        window.__timer = 0; window.__raf = 0;
        setInterval(() => { window.__timer++; }, 100);
        (function frame() { window.__raf++; requestAnimationFrame(frame); })();
        const t0 = performance.now();
        setInterval(() => {
          chrome.webview.postMessage({ tag, t: Math.round(performance.now() - t0), timer: window.__timer, raf: window.__raf, vis: document.visibilityState });
        }, 1000);
        </script></body></html>
        """;

    private readonly ProbeOptions _o;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTime _startedUtc = DateTime.UtcNow;
    private readonly JsonObject _result = new();
    private readonly JsonArray _errors = [];
    private readonly JsonArray _log = [];
    private readonly List<WebView2> _views = [];
    private readonly Dictionary<string, List<Post>> _posts = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _browserExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IReadOnlyList<ScreenInfo> _screens = [];
    private ScreenRect _area;
    private string _areaNote = "";
    private ProbeWindow? _window;
    private CoreWebView2Environment? _env;
    private string _browserVersion = "?";
    private CancellationToken _ct;
    private bool _aborted;
    private string _browserExitNote = "nicht geprüft";
    private int _leftover;

    internal readonly record struct Post(long HostMs, long T, long Timer, long Raf, string Vis);

    public ProbeRunner(ProbeOptions options) => _o = options;

    public void ReportUnhandled(Exception ex) => Error("Unbehandelte Ausnahme: " + ex);

    public async Task<int> RunAsync()
    {
        try
        {
            Directory.CreateDirectory(_o.DataDir);
            ChooseScreen();
            foreach (var name in WebView2Variables) Environment.SetEnvironmentVariable(name, null);
            _env = await CoreWebView2Environment.CreateAsync(null, _o.DataDir);
            _env.BrowserProcessExited += (_, _) => _browserExited.TrySetResult();
            _browserVersion = _env.BrowserVersionString;
            Log($"Lauf {_o.Mode} n={_o.N}: WebView2-Runtime {_browserVersion}, Fläche {_area} ({_areaNote})");

            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(_o.LimitSeconds));
            _ct = limit.Token;
            _window = new ProbeWindow(_area);
            _window.Show();
            if (_o.Mode == "login") await RunLoginAsync(); else await RunTicksAsync();
        }
        catch (OperationCanceledException)
        {
            _aborted = true;
            Error($"Zeitlimit von {_o.LimitSeconds} s erreicht");
        }
        catch (Exception ex)
        {
            Error("Lauf gescheitert: " + ex);
        }
        finally
        {
            await CleanupAsync();
            WriteResult();
        }
        return _errors.Count == 0 && !_aborted ? 0 : 1;
    }

    // ---- Modus login -------------------------------------------------------------------------------------------

    private async Task RunLoginAsync()
    {
        var loads = new JsonArray();
        for (var i = 0; i < _o.N; i++)
        {
            if (_views.Count > 0) _views[^1].Visibility = Visibility.Collapsed;
            var view = AddView();
            loads.Add(await LoadAsync(view, i, core => core.Navigate(LoginUrl), tag: null));
        }
        Put("loads", loads);
        await Delay(5000);
        Put("afterLoad", await SnapshotAsync("nach dem Laden (5 s Ruhe)"));

        // IsVisible und visibilityState: erst der Zustand der verdeckten Steuerelemente, dann das vordere mit Collapsed und Visible.
        var collapse = new JsonArray();
        for (var i = 0; i < _views.Count; i++)
            collapse.Add(await VisibilityRecordAsync(i, "Zustand nach dem Laden (nicht vorn: von uns auf Collapsed gesetzt)"));
        var front = _views[^1];
        front.Visibility = Visibility.Collapsed;
        await Delay(500);
        collapse.Add(await VisibilityRecordAsync(_views.Count - 1, "vorderes Steuerelement jetzt Collapsed"));
        front.Visibility = Visibility.Visible;
        await Delay(500);
        collapse.Add(await VisibilityRecordAsync(_views.Count - 1, "vorderes Steuerelement wieder Visible"));
        Put("collapse", collapse);

        // Wechsel des sichtbaren Steuerelements durch alle: Z-Reihenfolge und Fokus ohne und mit HWND_TOP.
        var switches = new JsonArray();
        var current = _views.Count - 1;
        for (var target = 0; target < _views.Count; target++)
        {
            _views[current].Visibility = Visibility.Collapsed;
            _views[target].Visibility = Visibility.Visible;
            await Delay(400);
            var record = new JsonObject { ["from"] = current, ["to"] = target };
            record["ohneHwndTop"] = new JsonObject { ["z"] = ZState(target), ["fokus"] = FocusState() };
            Native.RaiseOwnChild(_views[target].Handle);
            await Delay(200);
            var withTop = new JsonObject { ["z"] = ZState(target), ["fokus"] = FocusState() };
            _views[target].Focus();
            await Delay(200);
            withTop["fokusNachFocusAufruf"] = FocusState();
            record["mitHwndTop"] = withTop;
            record["controllerIsVisibleZiel"] = ControllerIsVisible(_views[target]);
            if (current != target) record["controllerIsVisibleVorher"] = ControllerIsVisible(_views[current]);
            switches.Add(record);
            current = target;
        }
        Put("switches", switches);
        await Delay(2000);
        Put("afterSwitches", await SnapshotAsync("nach den Wechseln"));
    }

    private async Task<JsonObject> VisibilityRecordAsync(int index, string label)
    {
        var view = _views[index];
        var record = new JsonObject
        {
            ["view"] = index, ["label"] = label,
            ["wpfVisibility"] = view.Visibility.ToString(), ["wpfIsVisible"] = view.IsVisible,
            ["controllerIsVisible"] = ControllerIsVisible(view),
        };
        try
        {
            var text = await view.CoreWebView2.ExecuteScriptAsync("document.visibilityState").WaitAsync(TimeSpan.FromSeconds(5), _ct);
            record["documentVisibilityState"] = JsonSerializer.Deserialize<string>(text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            record["documentVisibilityState"] = "Fehler: " + ex.GetType().Name;
        }
        return record;
    }

    /// <summary>Kindfenster des Fensters in Z-Reihenfolge (oberstes zuerst) mit Zuordnung zum Steuerelement und Sichtbarkeit.</summary>
    private JsonObject ZState(int front)
    {
        var handles = _views.Select((v, i) => (Handle: v.Handle, Index: i)).ToDictionary(x => x.Handle, x => x.Index);
        var children = new JsonArray();
        var topVisible = -2;   // -2: kein sichtbares Kind
        var frontZ = -1;
        var z = 0;
        foreach (var (handle, cls, visible) in Native.DirectChildren(_window!.Hwnd))
        {
            var view = handles.TryGetValue(handle, out var index) ? index : -1;
            children.Add(new JsonObject { ["z"] = z, ["view"] = view, ["class"] = cls, ["visible"] = visible });
            if (visible && topVisible == -2) topVisible = view;
            if (view == front) frontZ = z;
            z++;
        }
        return new JsonObject
        {
            ["children"] = children, ["front"] = front, ["frontZ"] = frontZ, ["topVisibleView"] = topVisible,
            ["frontIsTopVisible"] = topVisible == front,
        };
    }

    /// <summary>Fokus nur als Typ und Index, nie Inhalte.</summary>
    private JsonObject FocusState()
    {
        var element = Keyboard.FocusedElement;
        var focus = Native.FocusWindow();
        var focusView = -1;
        for (var i = 0; i < _views.Count; i++)
        {
            var handle = _views[i].Handle;
            if (focus != 0 && (focus == handle || Native.IsDescendant(handle, focus))) { focusView = i; break; }
        }
        return new JsonObject
        {
            ["windowActive"] = _window!.IsActive,
            ["wpfFocusedElementType"] = element?.GetType().Name,
            ["wpfFocusedView"] = element is WebView2 w ? _views.IndexOf(w) : -1,
            ["win32Focus"] = focus != 0,
            ["win32FocusClass"] = focus != 0 ? Native.ClassOf(focus) : null,
            ["win32FocusView"] = focusView,
        };
    }

    // ---- Modus ticks -------------------------------------------------------------------------------------------

    private async Task RunTicksAsync()
    {
        string[] tags = ["A", "B", "C"];
        var loads = new JsonArray();
        for (var i = 0; i < tags.Length; i++)
        {
            var tag = tags[i];
            _posts[tag] = [];
            var view = AddView();   // alle drei bleiben sichtbar, bis die Zustände gesetzt werden (Zustand „vorher“)
            loads.Add(await LoadAsync(view, i, core => core.NavigateToString(TickPage.Replace("@TAG@", tag, StringComparison.Ordinal)), tag));
        }
        Put("loads", loads);
        await Delay(5000);
        var steps = new JsonArray { await SnapshotAsync("vorher (alle drei sichtbar)") };

        // Zustände: A sichtbar (Normal), B Collapsed, C Collapsed + Low.
        _views[1].Visibility = Visibility.Collapsed;
        _views[2].Visibility = Visibility.Collapsed;
        _views[2].CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        Native.RaiseOwnChild(_views[0].Handle);
        await Delay(500);
        var states = new JsonArray();
        for (var i = 0; i < tags.Length; i++)
        {
            states.Add(new JsonObject
            {
                ["tag"] = tags[i], ["wpfVisibility"] = _views[i].Visibility.ToString(),
                ["controllerIsVisible"] = ControllerIsVisible(_views[i]),
                ["memoryUsageTargetLevel"] = _views[i].CoreWebView2.MemoryUsageTargetLevel.ToString(),
            });
        }
        Put("states", states);

        var t0 = _clock.Elapsed;
        var windows = new JsonArray();
        foreach (var checkpoint in new[] { 10, 120, 360 })
        {
            var wait = t0 + TimeSpan.FromSeconds(checkpoint) - _clock.Elapsed;
            if (wait > TimeSpan.Zero) await Delay((int)wait.TotalMilliseconds);
            windows.Add(await MeasureWindowAsync(checkpoint, tags, TimeSpan.FromSeconds(10)));
            steps.Add(await SnapshotAsync($"nach {checkpoint} s (hinter dem Messfenster)"));
        }
        Put("windows", windows);
        Put("steps", steps);
        var posts = new JsonObject();
        foreach (var tag in tags) posts[tag] = _posts[tag].Count;
        Put("postsTotal", posts);
    }

    /// <summary>Zähler je Sekunde über ein Messfenster aus zwei Abfragen der kumulierten Zähler (Uhr der Seite).</summary>
    private async Task<JsonObject> MeasureWindowAsync(int checkpointSeconds, string[] tags, TimeSpan length)
    {
        var first = await ReadCountersAsync(tags);
        var hostA = _clock.ElapsedMilliseconds;
        await Delay((int)length.TotalMilliseconds);
        var second = await ReadCountersAsync(tags);
        var hostB = _clock.ElapsedMilliseconds;
        var counts = tags.ToDictionary(tag => tag, tag => _posts[tag].Count(p => p.HostMs >= hostA && p.HostMs <= hostB));
        return BuildWindow(checkpointSeconds, length.TotalSeconds, tags, first, second, tag => counts[tag], (hostB - hostA) / 1000.0);
    }

    /// <summary>Ein Messfenster als JSON (Felder, die ma-m9-messung.ps1 liest: nachSekunden, views.‹Tag›.zeitgeberProSekunde, rafProSekunde, meldungenProSekunde, sichtbarkeitSeite).</summary>
    internal static JsonObject BuildWindow(int checkpointSeconds, double lengthSeconds, string[] tags, Post?[] first, Post?[] second, Func<string, int> postsInWindow, double hostSeconds)
    {
        var perView = new JsonObject();
        for (var i = 0; i < tags.Length; i++)
        {
            var a = first[i];
            var b = second[i];
            var seconds = a is null || b is null ? 0 : (b.Value.T - a.Value.T) / 1000.0;
            var posts = postsInWindow(tags[i]);
            perView[tags[i]] = new JsonObject
            {
                ["seitenSekunden"] = Math.Round(seconds, 2),
                ["zeitgeberProSekunde"] = seconds > 0 ? Math.Round((b!.Value.Timer - a!.Value.Timer) / seconds, 2) : null,
                ["rafProSekunde"] = seconds > 0 ? Math.Round((b!.Value.Raf - a!.Value.Raf) / seconds, 2) : null,
                ["sichtbarkeitSeite"] = b?.Vis,
                ["meldungenImFenster"] = posts,
                ["meldungenProSekunde"] = Math.Round(posts / Math.Max(0.001, hostSeconds), 2),
                ["kumuliertTimer"] = b?.Timer, ["kumuliertRaf"] = b?.Raf,
            };
        }
        return new JsonObject { ["nachSekunden"] = checkpointSeconds, ["fensterSekunden"] = lengthSeconds, ["views"] = perView };
    }
    private async Task<Post?[]> ReadCountersAsync(string[] tags)
    {
        var list = new Post?[tags.Length];
        for (var i = 0; i < tags.Length; i++)
        {
            try
            {
                const string script = "JSON.stringify({t:Math.round(performance.now()),timer:window.__timer,raf:window.__raf,vis:document.visibilityState})";
                var text = await _views[i].CoreWebView2.ExecuteScriptAsync(script).WaitAsync(TimeSpan.FromSeconds(10), _ct);
                var inner = JsonSerializer.Deserialize<string>(text);
                using var doc = JsonDocument.Parse(inner!);
                var root = doc.RootElement;
                list[i] = new Post(_clock.ElapsedMilliseconds, root.GetProperty("t").GetInt64(), root.GetProperty("timer").GetInt64(),
                    root.GetProperty("raf").GetInt64(), root.GetProperty("vis").GetString() ?? "");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Error($"Zähler von {tags[i]} nicht lesbar: {ex.GetType().Name}");
            }
        }
        return list;
    }

    // ---- Bausteine ---------------------------------------------------------------------------------------------------

    private WebView2 AddView()
    {
        var view = new WebView2();
        _window!.Root.Children.Add(view);
        _views.Add(view);
        return view;
    }

    private async Task<JsonObject> LoadAsync(WebView2 view, int index, Action<CoreWebView2> navigate, string? tag)
    {
        var watch = Stopwatch.StartNew();
        await view.EnsureCoreWebView2Async(_env).WaitAsync(NavigationTimeout, _ct);
        var ensureMs = watch.Elapsed.TotalMilliseconds;
        var core = view.CoreWebView2;
        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.AreHostObjectsAllowed = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        if (tag is not null) core.WebMessageReceived += (_, e) => OnTickMessage(e);
        var done = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationCompleted += (_, e) => done.TrySetResult(e);
        watch.Restart();
        navigate(core);
        var result = new JsonObject { ["view"] = index, ["ensureMs"] = Math.Round(ensureMs, 1) };
        try
        {
            var e = await done.Task.WaitAsync(NavigationTimeout, _ct);
            result["navMs"] = Math.Round(watch.Elapsed.TotalMilliseconds, 1);
            result["isSuccess"] = e.IsSuccess;
            result["webErrorStatus"] = e.WebErrorStatus.ToString();
        }
        catch (TimeoutException)
        {
            result["navMs"] = null;
            result["isSuccess"] = false;
            Error($"Steuerelement {index}: NavigationCompleted nach {NavigationTimeout.TotalSeconds} s nicht gekommen");
        }
        result["source"] = SafeSource(core.Source);
        return result;
    }

    private void OnTickMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var tag = root.GetProperty("tag").GetString() ?? "";
            if (_posts.TryGetValue(tag, out var list))
                list.Add(new Post(_clock.ElapsedMilliseconds, root.GetProperty("t").GetInt64(), root.GetProperty("timer").GetInt64(),
                    root.GetProperty("raf").GetInt64(), root.GetProperty("vis").GetString() ?? ""));
        }
        catch (Exception)
        {
            // unlesbare Meldung übergehen
        }
    }

    /// <summary>Prozesse des Datenordners mit Speicher, je Gruppe summiert, und Zuordnung Renderer → Steuerelement.</summary>
    private async Task<JsonObject> SnapshotAsync(string label)
    {
        var samples = ProcessMeter.Sample(_o.DataDir);
        var items = new JsonArray();
        var sums = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var p in samples)
        {
            var privateWs = (p.Memory?.PrivateWorkingSet ?? 0) / 1048576.0;
            var privateBytes = (p.Memory?.PrivateBytes ?? 0) / 1048576.0;
            items.Add(new JsonObject
            {
                ["pid"] = p.Pid, ["parent"] = p.ParentPid, ["group"] = p.Group,
                ["createdUtc"] = p.Created > 0 ? DateTime.FromFileTimeUtc(p.Created).ToString("HH:mm:ss.fff") : null,
                ["cpuSeconds"] = Math.Round(p.Cpu100ns / 1e7, 2),
                ["privateWorkingSetMB"] = Math.Round(privateWs, 1), ["privateBytesMB"] = Math.Round(privateBytes, 1),
                ["workingSetMB"] = Math.Round((p.Memory?.WorkingSet ?? 0) / 1048576.0, 1),
            });
            foreach (var key in p.Group == "host" ? new[] { "host" } : new[] { p.Group, "webview2" })
            {
                if (!sums.TryGetValue(key, out var s)) sums[key] = s = new double[3];
                s[0]++;
                s[1] += privateWs;
                s[2] += privateBytes;
            }
        }
        var groups = new JsonObject();
        foreach (var (key, s) in sums)
            groups[key] = new JsonObject { ["count"] = (int)s[0], ["privateWorkingSetMB"] = Math.Round(s[1], 1), ["privateBytesMB"] = Math.Round(s[2], 1) };
        var snapshot = new JsonObject
        {
            ["label"] = label, ["tS"] = Math.Round(_clock.Elapsed.TotalSeconds, 1), ["groups"] = groups, ["processes"] = items,
            ["rendererMap"] = await RendererMapAsync(),
        };
        Log($"Momentaufnahme „{label}“: webview2 {groups["webview2"]?["count"]} Prozesse, {groups["webview2"]?["privateWorkingSetMB"]} MB privater Arbeitssatz");
        return snapshot;
    }

    /// <summary>Renderer-Prozess → Seiten (Adresse nur ohne Abfrage und Fragment), dazu je Steuerelement die passenden Prozesse.</summary>
    private async Task<JsonObject> RendererMapAsync()
    {
        var result = new JsonObject();
        try
        {
            var infos = await _env!.GetProcessExtendedInfosAsync();
            var processes = new JsonArray();
            var byView = new List<int>[_views.Count];
            for (var i = 0; i < byView.Length; i++) byView[i] = [];
            var sources = _views.Select(v => v.CoreWebView2?.Source ?? "").ToArray();
            foreach (var info in infos)
            {
                var frames = new JsonArray();
                foreach (var frame in info.AssociatedFrameInfos)
                {
                    frames.Add(new JsonObject { ["source"] = SafeSource(frame.Source), ["kind"] = frame.FrameKind.ToString(), ["hash"] = Hash(frame.Source) });
                    for (var i = 0; i < sources.Length; i++)
                        if (sources[i].Length > 0 && string.Equals(sources[i], frame.Source, StringComparison.Ordinal) && !byView[i].Contains(info.ProcessInfo.ProcessId))
                            byView[i].Add(info.ProcessInfo.ProcessId);
                }
                processes.Add(new JsonObject { ["pid"] = info.ProcessInfo.ProcessId, ["kind"] = info.ProcessInfo.Kind.ToString(), ["frames"] = frames });
            }
            result["processes"] = processes;
            var views = new JsonArray();
            for (var i = 0; i < byView.Length; i++)
                views.Add(new JsonObject { ["view"] = i, ["hash"] = Hash(sources[i]), ["pids"] = new JsonArray(byView[i].Select(p => (JsonNode)p).ToArray()) });
            result["views"] = views;
        }
        catch (Exception ex)
        {
            result["error"] = ex.GetType().Name + ": " + ex.Message;
        }
        return result;
    }

    /// <summary>
    /// `CoreWebView2Controller.IsVisible` des Steuerelements. Das WPF-WebView2 (SDK 1.0.4258.31) macht den Controller nicht
    /// öffentlich; gelesen wird deshalb über Reflection das Feld `m_webview2Base` und dessen Eigenschaft
    /// `CoreWebView2Controller` (nur im Prüfprogramm). null, wenn es sie nicht gibt oder der Controller fehlt.
    /// </summary>
    private static bool? ControllerIsVisible(WebView2 view)
    {
        try
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var baseObject = typeof(WebView2).GetField("m_webview2Base", any)?.GetValue(view);
            var property = baseObject?.GetType().GetProperty("CoreWebView2Controller", any);
            return (property?.GetValue(baseObject) as CoreWebView2Controller)?.IsVisible;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)))[..8];

    /// <summary>Nur Schema, Host und Pfad (keine Abfrage, kein Fragment); Daten-Adressen ohne Inhalt.</summary>
    private static string SafeSource(string? source)
    {
        if (string.IsNullOrEmpty(source)) return "";
        if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return "data:";
        return Uri.TryCreate(source, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Path) : "?";
    }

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

    private Task Delay(int milliseconds) => Task.Delay(milliseconds, _ct);

    private void Log(string text)
    {
        var line = $"[{_clock.Elapsed.TotalSeconds:F1} s] {text}";
        _log.Add(line);
    }

    private void Error(string text)
    {
        Log("FEHLER: " + text);
        _errors.Add(text);
    }

    // ---- Ende --------------------------------------------------------------------------------------------------------

    private async Task CleanupAsync()
    {
        try
        {
            foreach (var view in _views)
            {
                try { view.Dispose(); } catch (Exception) { /* schon frei */ }
            }
            _views.Clear();
            _window?.Close();
            var finished = await Task.WhenAny(_browserExited.Task, Task.Delay(TimeSpan.FromSeconds(15)));
            _browserExitNote = finished == _browserExited.Task ? "Browserprozess beendet" : "Browserprozess nach 15 s nicht beendet";
            if (finished != _browserExited.Task) _errors.Add(_browserExitNote);
            await Task.Delay(500);
            _leftover = ProcessMeter.Sample(_o.DataDir).Count(p => p.Group != "host");
            if (_leftover > 0) _errors.Add($"{_leftover} Prozess(e) des Datenordners nach dem Aufräumen noch da");
        }
        catch (Exception ex)
        {
            _errors.Add("Aufräumen: " + ex.Message);
        }
    }

    /// <summary>Schreibt einen Schlüssel ins Ergebnis; ein schon vorhandener Schlüssel wird nie überschrieben, sondern ist ein Fehler.</summary>
    private void Put(string key, JsonNode? value)
    {
        if (_result.ContainsKey(key)) { Error($"Ergebnis: doppelter Schlüssel „{key}“"); return; }
        _result[key] = value;
    }

    /// <summary>Schlüssel, die die Abläufe (RunLoginAsync, RunTicksAsync) ins Ergebnis schreiben; muss zu ihnen passen.</summary>
    private static readonly Dictionary<string, string[]> FlowKeys = new()
    {
        ["login"] = ["loads", "afterLoad", "collapse", "switches", "afterSwitches"],
        ["ticks"] = ["loads", "states", "windows", "steps", "postsTotal"],
    };

    /// <summary>
    /// Selbsttest ohne Fenster (--check-result): setzt ein Muster-Ergebnis aus den Schlüsseln des Ablaufs und dem Kopf
    /// (WriteResult) zusammen und meldet doppelte Schlüssel, fehlende Felder und falsche Typen. Leere Liste = in Ordnung.
    /// </summary>
    public List<string> CheckResultShape()
    {
        var problems = new List<string>();
        foreach (var key in FlowKeys[_o.Mode])
        {
            JsonNode value = key switch
            {
                "windows" => new JsonArray(BuildWindow(10, 10, ["A", "B", "C"],
                    [new Post(0, 1000, 10, 60, "visible"), new Post(0, 1000, 10, 0, "hidden"), new Post(0, 1000, 10, 0, "hidden")],
                    [new Post(0, 11000, 110, 660, "visible"), new Post(0, 11000, 20, 0, "hidden"), new Post(0, 11000, 20, 0, "hidden")],
                    _ => 10, 10.0)),
                _ => new JsonArray(),
            };
            Put(key, value);
        }
        FillHeader();
        if (_errors.Count > 0) problems.AddRange(_errors.Select(e => e?.GetValue<string>() ?? "?"));
        foreach (var key in FlowKeys[_o.Mode].Concat(["tool", "mode", "ok", "osVersion", "errors", "log", "screens"]))
            if (!_result.ContainsKey(key)) problems.Add($"Schlüssel „{key}“ fehlt");
        if (_o.Mode == "ticks")
        {
            if (_result["windows"] is not JsonArray { Count: > 0 } windows) { problems.Add("windows ist keine Liste"); return problems; }
            var window = windows[0]!.AsObject();
            if (window["nachSekunden"] is null) problems.Add("windows[].nachSekunden fehlt");
            foreach (var tag in new[] { "A", "B", "C" })
                foreach (var field in new[] { "zeitgeberProSekunde", "rafProSekunde", "meldungenProSekunde", "sichtbarkeitSeite" })
                    if (window["views"]?[tag]?[field] is null) problems.Add($"windows[].views.{tag}.{field} fehlt");
        }
        return problems;
    }
    private void WriteResult()
    {
        try
        {
            FillHeader();
            File.WriteAllText(Path.Combine(_o.OutDir, "ergebnis.json"), _result.ToJsonString(Indented), new UTF8Encoding(false));
            File.WriteAllLines(Path.Combine(_o.OutDir, "protokoll.txt"), _log.Select(l => l?.GetValue<string>() ?? ""), new UTF8Encoding(false));
        }
        catch (Exception)
        {
            // Ergebnis nicht schreibbar: der Exit-Code zeigt es
            _errors.Add("ergebnis.json nicht schreibbar");
        }
    }

    /// <summary>Kopf des Ergebnisses (alles außer den Schlüsseln der Abläufe); jeder Schlüssel nur einmal (Put).</summary>
    private void FillHeader()
    {
        Put("tool", "WebViewTabsProbe");
        Put("mode", _o.Mode);
        Put("n", _o.N);
        Put("aborted", _aborted);
        Put("startedUtc", _startedUtc.ToString("yyyy-MM-dd HH:mm:ss"));
        Put("durationS", Math.Round(_clock.Elapsed.TotalSeconds, 1));
        Put("webView2Runtime", _browserVersion);
        Put("osVersion", Environment.OSVersion.Version.ToString());
        Put("logicalCores", Environment.ProcessorCount);
        Put("area", _area.ToString());
        Put("areaNote", _areaNote);
        Put("screens", new JsonArray(_screens.Select(x => (JsonNode)new JsonObject
        {
            ["bounds"] = x.Bounds.ToString(), ["work"] = x.Work.ToString(), ["primary"] = x.Primary,
        }).ToArray()));
        Put("browserExit", _browserExitNote);
        Put("leftoverProcesses", _leftover);
        Put("ok", _errors.Count == 0 && !_aborted);
        Put("errors", _errors.DeepClone());
        Put("log", _log.DeepClone());
    }
}
