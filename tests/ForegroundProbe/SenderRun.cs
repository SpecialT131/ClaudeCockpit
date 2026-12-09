// SenderRun.cs
// Stand: 2026-11-20
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace ForegroundProbe;

internal sealed record ProbeCase(int No, int Rep, ProbePosition Position, ProbeDelay Delay, ProbeWay Way);

internal sealed class SenderRun
{
    public const string DryText = "nicht gemessen (Trockenlauf)";
    public const string AbortText = "nicht gemessen (abgebrochen)";
    public const string OneScreenText = "nicht messbar (nur ein Bildschirm)";
    public const string PreText = "Vorbedingung verfehlt";
    public const string ViaB = "vorn über (b)";
    public const string ViaA = "vorn über (a)";
    public const string NotFront = "nicht vorn";

    private readonly ProbeOptions _o;
    private readonly ProbeLog _log;
    private readonly ProbeLayout _layout;
    private readonly nint _self;
    private readonly ShellEvents _shell;
    private readonly bool _guard;
    private readonly uint _centralMsg;
    private readonly uint _controlMsg;
    private readonly JsonlTail _targetLog;
    private readonly List<Dictionary<string, object?>> _results = [];
    private volatile string? _stopReason;
    private nint _target;
    private uint _targetPid;
    private int _foreignBaseline;

    public SenderRun(ProbeOptions options, ProbeLog log, ProbeLayout layout, nint self, ShellEvents shell, bool guard)
    {
        _o = options;
        _log = log;
        _layout = layout;
        _self = self;
        _shell = shell;
        _guard = guard;
        _centralMsg = Native.RegisterMessage(ProbeMessages.CentralName);
        _controlMsg = Native.RegisterMessage(ProbeMessages.ControlName);
        _targetLog = new JsonlTail(Path.Combine(options.OutDir, "target.jsonl"));
    }

    public void Stop(string reason) => _stopReason ??= reason;

    public int Run()
    {
        var plan = Plan();
        var environment = DescribeEnvironment();
        _log.Write("start", ("role", "sender"), ("pid", System.Environment.ProcessId), ("dryRun", _o.DryRun),
            ("sendInput", _o.SendInput), ("environment", environment), ("layout", _layout.Describe()),
            ("waitMs", _o.WaitMs), ("cases", plan.Count), ("estimateSeconds", EstimateSeconds(plan, _o.WaitMs)));
        using var results = new ProbeLog(Path.Combine(_o.OutDir, "ergebnis.jsonl"));
        var code = 0;
        string? abort = null;
        try
        {
            if (_centralMsg == 0 || _controlMsg == 0) return Fail("RegisterWindowMessage gescheitert");
            if (!FindTarget()) return Fail("Ziel nicht gefunden oder Prozessnummer passt nicht");
            if (!TestChannel()) return Fail("Kanal zum Ziel antwortet nicht");
            if (_o.DryRun)
            {
                foreach (var c in plan)
                {
                    var note = c.Position == ProbePosition.OtherScreen && _layout.Other is null ? "nur ein Bildschirm" : null;
                    Write(results, c, DryText, note);
                }
            }
            else
            {
                abort = RunReal(plan, results);
                if (abort is not null) code = 1;
            }
        }
        finally
        {
            EndTarget();
            ProbeSummary.Write(Path.Combine(_o.OutDir, "zusammenfassung.md"), _o, environment, _layout, _results, abort);
        }
        _log.Write("lauf-ende", ("exit", code), ("abort", abort), ("written", _results.Count));
        return code;
    }

    private int Fail(string text)
    {
        _log.Write("fehler", ("text", text));
        return 1;
    }

    // ---- Plan ---------------------------------------------------------------------------------------------------------

    private List<ProbeCase> Plan()
    {
        var list = new List<ProbeCase>();
        var no = 0;
        for (var rep = 1; rep <= _o.Repeat; rep++)
            foreach (var position in _o.Positions)
                foreach (var delay in _o.Delays)
                    foreach (var way in _o.Ways)
                        list.Add(new ProbeCase(++no, rep, position, delay, way));
        return list;
    }

    /// <summary>Grobe Dauer in Sekunden: je Fall ≈ 1,6 s Aufbau und Klick plus Beobachtung (Verzögerung + 1,2 s).</summary>
    public static int EstimateSeconds(IReadOnlyList<ProbeCase> plan, int waitMs) =>
        (int)Math.Ceiling(plan.Sum(c => 1.6 + (Math.Max(c.Delay.Ms, c.Way == ProbeWay.Chain ? waitMs : 0) + 1200) / 1000.0)) + 15;

    private static Dictionary<string, object?> DescribeEnvironment()
    {
        string? build = null, display = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            build = $"{key?.GetValue("CurrentBuild")}.{key?.GetValue("UBR")}";
            display = key?.GetValue("DisplayVersion") as string;
        }
        catch (Exception)
        {
            // nur Beiwerk
        }
        return new Dictionary<string, object?>
        {
            ["os"] = System.Environment.OSVersion.VersionString,
            ["build"] = build,
            ["displayVersion"] = display,
            ["screens"] = Native.Screens().Count,
            ["foregroundLockTimeoutMs"] = Native.ForegroundLockTimeout(),
        };
    }

    // ---- Ziel und Kanal -----------------------------------------------------------------------------------------------

    private bool FindTarget()
    {
        var ready = Path.Combine(_o.OutDir, "target-ready.json");
        var sw = Stopwatch.StartNew();
        while (!File.Exists(ready) && sw.ElapsedMilliseconds < 10_000) Thread.Sleep(50);
        if (!File.Exists(ready)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(ready));
            _targetPid = (uint)doc.RootElement.GetProperty("pid").GetInt32();
            _target = (nint)doc.RootElement.GetProperty("hwnd").GetInt64();
        }
        catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException
                                       or FormatException)
        {
            _log.Write("ziel-gefunden", ("ok", false), ("type", ex.GetType().Name));
            return false;
        }
        var owner = Native.ProcessOf(_target);
        var ok = _target != 0 && _targetPid != 0 && owner == _targetPid;
        _log.Write("ziel-gefunden", ("ok", ok), ("pid", _targetPid), ("hwnd", (long)_target), ("pidOk", owner == _targetPid));
        return ok;
    }

    private bool TestChannel()
    {
        _targetLog.Poll();
        var mark = _targetLog.Items.Count;
        var t0 = ProbeClock.NowMs();
        var posted = Native.Post(_target, _controlMsg, ProbeMessages.ControlPing, 0);
        var ping = _targetLog.WaitFor(e => JsonlTail.Str(e, "ev") == "ping", 3000, mark);
        _log.Write("kanal-ping", ("posted", posted), ("ok", ping is not null),
            ("ms", ping is { } p ? Math.Round((JsonlTail.Double(p, "qpc") ?? t0) - t0, 1) : null));

        mark = _targetLog.Items.Count;
        t0 = ProbeClock.NowMs();
        var postedCentral = Owned() && Native.Post(_target, _centralMsg, 0, 0);
        var ignored = _targetLog.WaitFor(e => JsonlTail.Str(e, "ev") == "central-ignoriert" && JsonlTail.Long(e, "code") == 0,
            3000, mark);
        _log.Write("kanal-unbekannter-code", ("posted", postedCentral), ("ok", ignored is not null),
            ("ms", ignored is { } q ? Math.Round((JsonlTail.Double(q, "qpc") ?? t0) - t0, 1) : null));
        return ping is not null && ignored is not null;
    }

    /// <summary>Gehört das Fenster noch dem Ziel (Fensternummern werden wiederverwendet)?</summary>
    private bool Owned() => Native.ProcessOf(_target) == _targetPid;

    private void EndTarget()
    {
        if (_target == 0 || !Owned()) return;
        _targetLog.Poll();
        var mark = _targetLog.Items.Count;
        Native.Post(_target, _controlMsg, ProbeMessages.ControlEnd, 0);
        var end = _targetLog.WaitFor(e => JsonlTail.Str(e, "ev") == "ende", 3000, mark);
        _log.Write("ziel-beendet", ("ok", end is not null));
    }

    // ---- Echter Lauf --------------------------------------------------------------------------------------------------

    private bool Foreign() => InputGuard.ForeignCount > _foreignBaseline;

    private string? RunReal(List<ProbeCase> plan, ProbeLog results)
    {
        if (!_guard || !InputGuard.Installed)
        {
            WriteRest(results, plan, 0);
            return "Eingabewächter nicht eingerichtet – kein SendInput";
        }
        InputGuard.AllowSend();
        var quiet = WaitQuiet();
        if (quiet is not null)
        {
            WriteRest(results, plan, 0);
            return quiet;
        }
        _foreignBaseline = InputGuard.ForeignCount;
        var cursor = Native.CursorPosition();
        var self = SelfTest();
        if (self is not null)
        {
            WriteRest(results, plan, 0);
            return self;
        }
        var misses = 0;
        string? abort = null;
        for (var i = 0; i < plan.Count; i++)
        {
            if (Foreign()) abort = "fremde Eingabe (Owner am Rechner?)";
            else if (_stopReason is { } stop) abort = stop;
            else if (!Owned()) abort = "Ziel-Fenster weg";
            if (abort is not null)
            {
                WriteRest(results, plan, i);
                break;
            }
            var (status, note, fields) = RunCase(plan[i]);
            if (status == AbortText)
            {
                abort = note ?? "abgebrochen";
                Write(results, plan[i], status, note, fields);
                WriteRest(results, plan, i + 1);
                break;
            }
            Write(results, plan[i], status, note, fields);
            misses = status == PreText ? misses + 1 : 0;
            if (misses >= 3)
            {
                abort = "dreimal in Folge Vorbedingung verfehlt (Sitzung gesperrt oder Eingabe blockiert?)";
                WriteRest(results, plan, i + 1);
                break;
            }
        }
        if (abort is not null) _log.Write("abbruch", ("text", abort), ("foreign", InputGuard.ForeignCount - _foreignBaseline));
        if (cursor is { } c && !Foreign()) Native.MoveCursorBack(c);
        return abort;
    }

    private string? WaitQuiet()
    {
        var need = _o.StartQuietSeconds * 1000L;
        var sw = Stopwatch.StartNew();
        _log.Write("warte-auf-ruhe", ("seconds", _o.StartQuietSeconds));
        while (true)
        {
            if (_stopReason is { } stop) return stop;
            var idle = Native.IdleMilliseconds();
            if (idle < 0) return "GetLastInputInfo gescheitert";
            if (idle >= need)
            {
                _log.Write("ruhe-erreicht", ("idleMs", idle), ("waitedMs", sw.ElapsedMilliseconds));
                return null;
            }
            if (sw.Elapsed.TotalSeconds > Math.Max(60, _o.LimitSeconds - 60)) return "keine Ruhe vor dem Zeitlimit";
            Thread.Sleep(250);
        }
    }

    /// <summary>Eine eigene Mausbewegung auf die Mitte des Senders muss der Wächter als eigene sehen.</summary>
    private string? SelfTest()
    {
        var rect = Native.WindowRect(_self);
        if (rect is null) return "Sender-Fenster ohne Lage";
        var before = InputGuard.OwnCount;
        var (ok, error) = InputGuard.MoveTo(rect.Value.CenterX, rect.Value.CenterY);
        var sw = Stopwatch.StartNew();
        while (InputGuard.OwnCount == before && sw.ElapsedMilliseconds < 1000) Thread.Sleep(10);
        var seen = InputGuard.OwnCount > before;
        _log.Write("selbsttest-waechter", ("sent", ok), ("error", error), ("seen", seen), ("foreign", Foreign()));
        if (!ok) return $"SendInput gescheitert (Fehler {error})";
        if (!seen) return "Eingabewächter sieht die eigene Eingabe nicht";
        return Foreign() ? "fremde Eingabe (Owner am Rechner?)" : null;
    }

    private (string Status, string? Note, Dictionary<string, object?> Fields) RunCase(ProbeCase c)
    {
        var f = new Dictionary<string, object?>();
        if (c.Position == ProbePosition.OtherScreen && _layout.Other is null) return (OneScreenText, null, f);
        _log.Write("fall", ("case", c.No), ("position", ProbeOptions.Name(c.Position)), ("delay", c.Delay.Name),
            ("way", ProbeOptions.Name(c.Way)));

        // 1. Lage beim Ziel
        _targetLog.Poll();
        var mark = _targetLog.Items.Count;
        var targetDelay = c.Way == ProbeWay.OnlyA ? 0 : c.Delay.Ms;
        if (!Owned()) return (AbortText, "Ziel-Fenster weg", f);
        Native.Post(_target, _controlMsg, ProbeMessages.ControlCase, ProbeMessages.PackCase(c.No, c.Position, targetDelay));
        var lage = _targetLog.WaitFor(e => JsonlTail.Str(e, "ev") == "lage" && JsonlTail.Long(e, "case") == c.No, 5000, mark);
        if (lage is null) return (PreText, "Ziel meldet die Lage nicht", f);
        if (JsonlTail.Bool(lage.Value, "ok") != true) return (PreText, "Lage nicht hergestellt: " + JsonlTail.Str(lage.Value, "note"), f);
        Thread.Sleep(400);
        var before = State(c.Position);
        f["before"] = before.Describe();
        if (!before.Matches(c.Position, afterFront: false)) return (PreText, "Lage von außen nicht wie erwartet", f);

        // 2. Klick auf den Sender
        if (Foreign()) return (AbortText, "fremde Eingabe (Owner am Rechner?)", f);
        Native.RaiseOwnWindow(_self);
        var senderRect = Native.WindowRect(_self);
        if (senderRect is null) return (PreText, "Sender-Fenster ohne Lage", f);
        var cx = senderRect.Value.CenterX;
        var cy = senderRect.Value.CenterY;
        var move = InputGuard.MoveTo(cx, cy);
        Thread.Sleep(60);
        var pos = Native.CursorPosition();
        if (!move.Ok || pos is null || !senderRect.Value.Contains(pos.Value.X, pos.Value.Y))
            return (PreText, "Zeiger nicht über dem Sender", f);
        if (Native.RootWindowAt(pos.Value.X, pos.Value.Y) != _self) return (PreText, "Klickpunkt liegt nicht auf dem Sender", f);
        if (Foreign()) return (AbortText, "fremde Eingabe (Owner am Rechner?)", f);
        var click = InputGuard.ClickLeft();
        f["click"] = new Dictionary<string, object?> { ["ok"] = click.Ok, ["error"] = click.Error };
        var sw = Stopwatch.StartNew();
        while (Native.Foreground() != _self && sw.ElapsedMilliseconds < 1000) Thread.Sleep(5);
        f["senderFgMs"] = sw.ElapsedMilliseconds;
        if (Native.Foreground() != _self) return (PreText, "Sender nach dem Klick nicht Vordergrund", f);
        if (c.Position == ProbePosition.Covered)
        {
            var tr = Native.WindowRect(_target);
            var covered = tr is { } t && senderRect.Value.Contains(t) && Native.ZIndex(_self) >= 0
                          && Native.ZIndex(_self) < Native.ZIndex(_target);
            if (!covered) return (PreText, "Ziel liegt nicht verdeckt unter dem Sender", f);
        }
        Thread.Sleep(150);
        if (Foreign()) return (AbortText, "fremde Eingabe (Owner am Rechner?)", f);

        // 3. Weg
        _targetLog.Poll();
        mark = _targetLog.Items.Count;
        var shellMark = _shell.Count;
        var t0 = ProbeClock.NowMs();
        double? tPost = null, tA = null, tFront = null;
        bool? restoreCalled = null;
        (bool Ok, int Error)? allow = null, setFg = null;
        var observeMs = (c.Way == ProbeWay.OnlyA ? c.Delay.Ms
            : Math.Max(c.Delay.Ms, c.Way == ProbeWay.Chain ? _o.WaitMs : 0)) + 1200;
        if (c.Way != ProbeWay.OnlyA)
        {
            if (!Owned()) return (AbortText, "Ziel-Fenster weg", f);
            allow = Native.AllowForeground(_targetPid);
            Native.Post(_target, _centralMsg, ProbeMessages.CodeFront, 0);
            tPost = ProbeClock.NowMs();
        }
        var moves = 0;
        var movesOverSender = 0;
        var nextMove = t0 + 100;
        var aDone = false;
        var samples = 0;
        var foreign = false;
        while (true)
        {
            var now = ProbeClock.NowMs();
            var elapsed = now - t0;
            if (Native.Foreground() == _target) tFront ??= now;
            samples++;
            if (c.Delay.Mouse && elapsed < c.Delay.Ms + 100 && now >= nextMove)
            {
                var angle = moves * Math.PI / 4;
                var mx = cx + (int)Math.Round(40 * Math.Cos(angle));
                var my = cy + (int)Math.Round(40 * Math.Sin(angle));
                if (Native.RootWindowAt(mx, my) == _self) movesOverSender++;
                InputGuard.MoveTo(mx, my);
                moves++;
                nextMove += 100;
            }
            var dueA = c.Way switch
            {
                ProbeWay.Chain => tFront is null && elapsed >= _o.WaitMs,
                ProbeWay.OnlyA => elapsed >= c.Delay.Ms,
                _ => false,
            };
            if (!aDone && dueA)
            {
                aDone = true;
                if (Owned())
                {
                    tA = ProbeClock.NowMs();   // vor dem Aufruf: „vorn über (a)“ = vorn ab Beginn von Weg (a)
                    if (Native.IsMinimized(_target)) restoreCalled = Native.RestoreAsync(_target);
                    setFg = Native.SetForeground(_target);
                }
            }
            if (Foreign())
            {
                foreign = true;
                break;
            }
            if (elapsed >= observeMs) break;
            Thread.Sleep(5);
        }
        var t1 = ProbeClock.NowMs();
        Thread.Sleep(300);
        _targetLog.Poll();

        // 4. Ergebnis
        var after = State(c.Position);
        var zTarget = Native.ZIndex(_target);
        var zSelf = Native.ZIndex(_self);
        var (flashes, activations, _) = _shell.Since(shellMark, _target);
        f["after"] = after.Describe();
        f["positionOk"] = after.Matches(c.Position, afterFront: true);
        f["fgAtEnd"] = Native.Foreground() == _target;
        f["targetAboveSender"] = zTarget >= 0 && zSelf >= 0 && zTarget < zSelf;
        f["allow"] = allow is { } al ? new Dictionary<string, object?> { ["ok"] = al.Ok, ["error"] = al.Error } : null;
        f["aCalledAtMs"] = tA is { } ta ? Math.Round(ta - (tPost ?? t0), 1) : null;
        f["restoreCalled"] = restoreCalled;
        f["setForeground"] = setFg is { } sf ? new Dictionary<string, object?> { ["ok"] = sf.Ok, ["error"] = sf.Error } : null;
        f["flashes"] = flashes;
        f["activations"] = activations;
        f["moves"] = moves;
        f["movesOverSender"] = movesOverSender;
        f["sampleMs"] = samples > 0 ? Math.Round((t1 - t0) / samples, 1) : null;
        f["target"] = TargetFacts(mark, c.No, tPost);
        if (foreign) return (AbortText, "fremde Eingabe (Owner am Rechner?)", f);
        string status;
        string? note = null;
        double? ms = null;
        if (tFront is null) status = NotFront;
        else if (tA is { } ta2 && tFront >= ta2)
        {
            status = ViaA;
            ms = tFront - ta2;
        }
        else if (c.Way == ProbeWay.OnlyA)
        {
            status = ViaA;
            ms = tFront - t0;
            note = "schon vor dem Aufruf von Weg (a) vorn";
        }
        else
        {
            status = ViaB;
            ms = tFront - (tPost ?? t0);
        }
        f["msToFront"] = ms is { } m2 ? Math.Round(m2, 1) : null;
        return (status, note, f);
    }

    private Dictionary<string, object?> TargetFacts(int mark, int caseNo, double? tPost)
    {
        Dictionary<string, object?> facts = new();
        var items = _targetLog.Items;
        int wmActivate = 0, focus = 0;
        for (var i = mark; i < items.Count; i++)
        {
            var e = items[i];
            if (JsonlTail.Long(e, "case") != caseNo) continue;
            switch (JsonlTail.Str(e, "ev"))
            {
                case "central" when JsonlTail.Long(e, "code") == ProbeMessages.CodeFront:
                    facts["msToReceive"] = tPost is { } tp && JsonlTail.Double(e, "qpc") is { } q ? Math.Round(q - tp, 1) : null;
                    break;
                case "front":
                    facts["activate"] = JsonlTail.Bool(e, "activate");
                    facts["fgAfterActivate"] = JsonlTail.Bool(e, "fgSelf");
                    facts["stateBefore"] = JsonlTail.Str(e, "before");
                    facts["stateAfter"] = JsonlTail.Str(e, "after");
                    facts["reactedAtMs"] = tPost is { } tr && JsonlTail.Double(e, "qpc") is { } q2 ? Math.Round(q2 - tr, 1) : null;
                    break;
                case "front-danach":
                    facts["fg150ms"] = JsonlTail.Bool(e, "fgSelf");
                    break;
                case "front-fehler":
                    facts["error"] = JsonlTail.Str(e, "type");
                    break;
                case "wm-activate":
                    wmActivate++;
                    break;
                case "wm-setfocus":
                case "wm-killfocus":
                    focus++;
                    break;
            }
        }
        facts["wmActivate"] = wmActivate;
        facts["focusMessages"] = focus;
        return facts;
    }

    private TargetState State(ProbePosition position) => new(
        Native.IsMinimized(_target), Native.IsMaximized(_target),
        Native.MonitorOf(_target) == _layout.ExpectedMonitor(position), Native.WindowRect(_target));

    // ---- Schreiben ----------------------------------------------------------------------------------------------------

    private void WriteRest(ProbeLog results, List<ProbeCase> plan, int from)
    {
        for (var i = from; i < plan.Count; i++) Write(results, plan[i], AbortText, null);
    }

    private void Write(ProbeLog results, ProbeCase c, string status, string? note, Dictionary<string, object?>? fields = null)
    {
        var map = new Dictionary<string, object?>
        {
            ["t"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture),
            ["qpc"] = ProbeClock.NowMs(),
            ["ev"] = "fall",
            ["case"] = c.No,
            ["rep"] = c.Rep,
            ["position"] = ProbeOptions.Name(c.Position),
            ["delay"] = c.Delay.Name,
            ["delayMs"] = c.Delay.Ms,
            ["mouse"] = c.Delay.Mouse,
            ["way"] = ProbeOptions.Name(c.Way),
            ["result"] = status,
            ["note"] = note,
        };
        if (fields is not null)
            foreach (var (key, value) in fields) map[key] = value;
        results.WriteMap(map);
        _results.Add(map);
    }
}

internal sealed record TargetState(bool Iconic, bool Zoomed, bool MonitorOk, PixelRect? Rect)
{
    public Dictionary<string, object?> Describe() => new()
    {
        ["iconic"] = Iconic,
        ["zoomed"] = Zoomed,
        ["monitorOk"] = MonitorOk,
        ["rect"] = Rect?.ToArray(),
    };

    /// <summary>Vorher: die hergestellte Lage. Nachher: nicht minimiert, maximiert nur aus maximiert bzw.
    /// minimiert-max (_restoreState), jeweils auf dem erwarteten Bildschirm.</summary>
    public bool Matches(ProbePosition position, bool afterFront)
    {
        if (!MonitorOk) return false;
        if (!afterFront)
        {
            return position switch
            {
                ProbePosition.Minimized or ProbePosition.MinimizedFromMaximized => Iconic,
                ProbePosition.Maximized => Zoomed && !Iconic,
                _ => !Iconic && !Zoomed,
            };
        }
        return position switch
        {
            ProbePosition.Maximized or ProbePosition.MinimizedFromMaximized => Zoomed && !Iconic,
            _ => !Iconic && !Zoomed,
        };
    }
}
