// TargetWindow.cs – Rolle „target“ des Prüfprogramms X1 (ForegroundProbe): steht für ein Cockpit
// Zweck: ein WPF-Fenster mit HwndSource-Hook auf zwei registrierte Nachrichten:
//          „ClaudeCockpit.Central.v1“: Code 1 = nach vorn wie SideWindow.BringToFront bzw.
//            MainWindow.BringMainToFront – aus „minimiert“ in den Zustand davor (_restoreState, über StateChanged gemerkt),
//            dann Activate(); protokolliert Empfang, Rückgabe von Activate(), ob das Fenster danach Vordergrund ist und
//            150 ms später noch einmal. Andere Codes werden nur protokolliert („central-ignoriert“).
//          „ClaudeCockpit.ForegroundProbe.v1“ (nur das Prüfprogramm): 0 = Ping, 1 = Fall vorbereiten (Fallnummer, Lage,
//            Verzögerung – so viel später reagiert das Ziel auf den nächsten Code 1, wie ein beschäftigtes Cockpit),
//            2 = Ende.
//        Lagen (nur im echten Lauf; im Trockenlauf abgelehnt): normal, maximiert, minimiert, minimiert-max, verdeckt (das
//        Ziel liegt ganz innerhalb des Senders, der sich beim Klick darüberlegt), anderer-bildschirm. Das Ziel stellt sie
//        selbst her (WindowState, SetWindowPos ohne Aktivieren nur auf das eigene Fenster).
//        Dazu Protokoll von WM_ACTIVATE, WM_SETFOCUS, WM_KILLFOCUS, Activated, Deactivated und StateChanged.
//        Trockenlauf: Das Fenster wird nur angelegt (WindowInteropHelper.EnsureHandle), nie gezeigt.
//        Bereit-Datei ‹out›\target-ready.json mit Prozessnummer und Fensternummer (atomar ersetzt).
// Stand: 2026-11-20
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ForegroundProbe;

internal sealed class TargetWindow : Window
{
    private readonly ProbeOptions _options;
    private readonly ProbeLog _log;
    private readonly ProbeLayout _layout;
    private readonly uint _centralMsg;
    private readonly uint _controlMsg;
    private HwndSource? _source;
    private nint _hwnd;
    private WindowState _restoreState = WindowState.Normal;
    private int _case;
    private int _delayMs;
    private DispatcherTimer? _limit;

    public TargetWindow(ProbeOptions options, ProbeLog log)
    {
        _options = options;
        _log = log;
        _layout = ProbeLayout.Compute(Native.Screens());
        _centralMsg = Native.RegisterMessage(ProbeMessages.CentralName);
        _controlMsg = Native.RegisterMessage(ProbeMessages.ControlName);
        Title = "X1 Ziel – Prüfprogramm der Zentrale";
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = 400;
        Height = 300;
        Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x3A, 0x5F));
        Content = new TextBlock
        {
            Text = "X1 – Ziel (steht für ein Cockpit)\n\nMessung der Zentrale läuft.\nBitte Maus und Tastatur nicht benutzen.",
            Foreground = Brushes.White,
            FontSize = 22,
            Margin = new Thickness(24),
            TextWrapping = TextWrapping.Wrap,
        };
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized) _restoreState = WindowState;
            _log.Write("state", ("case", _case), ("state", WindowState.ToString()), ("restore", _restoreState.ToString()));
        };
        Activated += (_, _) => _log.Write("activated", ("case", _case));
        Deactivated += (_, _) => _log.Write("deactivated", ("case", _case));
        SourceInitialized += OnSourceInitialized;
    }

    public void Start()
    {
        _log.Write("start", ("role", "target"), ("pid", Environment.ProcessId), ("dryRun", _options.DryRun),
            ("centralMsg", _centralMsg), ("controlMsg", _controlMsg), ("layout", _layout.Describe()));
        if (_centralMsg == 0 || _controlMsg == 0)
        {
            _log.Write("fehler", ("text", "RegisterWindowMessage gescheitert"));
            Application.Current.Shutdown(1);
            return;
        }
        _limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_options.LimitSeconds) };
        _limit.Tick += (_, _) =>
        {
            _limit.Stop();
            _log.Write("zeitlimit", ("seconds", _options.LimitSeconds));
            Application.Current.Shutdown(1);
        };
        _limit.Start();
        if (_options.DryRun)
            new WindowInteropHelper(this).EnsureHandle();   // nur anlegen, nie zeigen (löst SourceInitialized aus)
        else
            Show();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        if (!_options.DryRun) Native.MoveOwnWindow(_hwnd, _layout.TargetNormal);
        var ready = Path.Combine(_options.OutDir, "target-ready.json");
        var tmp = ready + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["pid"] = Environment.ProcessId,
            ["hwnd"] = (long)_hwnd,
            ["dryRun"] = _options.DryRun,
        }));
        File.Move(tmp, ready, overwrite: true);
        _log.Write("bereit", ("hwnd", (long)_hwnd), ("hook", _source is not null), ("shown", !_options.DryRun));
    }

    protected override void OnClosed(EventArgs e)
    {
        _source?.RemoveHook(WndProc);
        base.OnClosed(e);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        var m = unchecked((uint)msg);
        if (m == _centralMsg)
        {
            handled = true;
            OnCentral(wParam, lParam);
            return 0;
        }
        if (m == _controlMsg)
        {
            handled = true;
            OnControl(wParam, lParam);
            return 0;
        }
        switch (msg)
        {
            case Native.WmActivate:
                _log.Write("wm-activate", ("case", _case), ("state", (int)((long)wParam & 0xFFFF)),
                    ("minimized", (((long)wParam >> 16) & 0xFFFF) != 0));
                break;
            case Native.WmSetFocus:
                _log.Write("wm-setfocus", ("case", _case));
                break;
            case Native.WmKillFocus:
                _log.Write("wm-killfocus", ("case", _case));
                break;
        }
        return 0;
    }

    private void OnCentral(nint wParam, nint lParam)
    {
        var received = ProbeClock.NowMs();
        var code = (long)wParam;
        _log.Write("central", ("case", _case), ("code", code), ("lParam", (long)lParam), ("delayMs", _delayMs));
        if (code != ProbeMessages.CodeFront)
        {
            _log.Write("central-ignoriert", ("case", _case), ("code", code), ("text", "unbekannter Code"));
            return;
        }
        var caseNo = _case;
        var delay = _delayMs;
        if (delay <= 0)
        {
            BringToFront(caseNo, received);
            return;
        }
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(delay) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            BringToFront(caseNo, received);
        };
        timer.Start();
    }

    /// <summary>Wie SideWindow.BringToFront und MainWindow.BringMainToFront: aus „minimiert“ in den Zustand davor, dann
    /// Activate(); dazu Messwerte.</summary>
    private void BringToFront(int caseNo, double received)
    {
        try
        {
            var before = WindowState;
            if (WindowState == WindowState.Minimized)
                WindowState = _restoreState;
            var activated = Activate();
            var fg = Native.Foreground() == _hwnd;
            _log.Write("front", ("case", caseNo), ("activate", activated), ("fgSelf", fg), ("before", before.ToString()),
                ("after", WindowState.ToString()), ("msAfterReceive", Math.Round(ProbeClock.NowMs() - received, 1)));
            var later = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(150) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                _log.Write("front-danach", ("case", caseNo), ("fgSelf", Native.Foreground() == _hwnd),
                    ("state", WindowState.ToString()));
            };
            later.Start();
        }
        catch (Exception ex)
        {
            _log.Write("front-fehler", ("case", caseNo), ("type", ex.GetType().Name));
        }
    }

    private void OnControl(nint wParam, nint lParam)
    {
        switch ((long)wParam)
        {
            case ProbeMessages.ControlPing:
                _log.Write("ping", ("case", _case));
                break;
            case ProbeMessages.ControlCase:
                var (caseNo, position, delayMs) = ProbeMessages.UnpackCase(lParam);
                _case = caseNo;
                _delayMs = delayMs;
                if (_options.DryRun)
                {
                    _log.Write("lage", ("case", caseNo), ("position", ProbeOptions.Name(position)), ("ok", false),
                        ("note", "im Trockenlauf abgelehnt"));
                    break;
                }
                ApplyPosition(caseNo, position);
                break;
            case ProbeMessages.ControlEnd:
                _log.Write("ende", ("case", _case));
                _limit?.Stop();
                Application.Current.Shutdown(0);
                break;
            default:
                _log.Write("steuer-unbekannt", ("code", (long)wParam));
                break;
        }
    }

    private void ApplyPosition(int caseNo, ProbePosition position)
    {
        var name = ProbeOptions.Name(position);
        try
        {
            var rect = _layout.TargetRect(position);
            if (rect is null)
            {
                _log.Write("lage", ("case", caseNo), ("position", name), ("ok", false), ("note", "kein zweiter Bildschirm"));
                return;
            }
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            var moved = Native.MoveOwnWindow(_hwnd, rect.Value);
            var raised = false;
            switch (position)
            {
                case ProbePosition.Maximized:
                    WindowState = WindowState.Maximized;
                    raised = Native.RaiseOwnWindow(_hwnd);
                    break;
                case ProbePosition.Minimized:
                    WindowState = WindowState.Minimized;
                    break;
                case ProbePosition.MinimizedFromMaximized:
                    WindowState = WindowState.Maximized;
                    WindowState = WindowState.Minimized;
                    break;
                case ProbePosition.Covered:
                    break;   // der Sender legt sich mit seinem Klick darüber
                default:
                    raised = Native.RaiseOwnWindow(_hwnd);
                    break;
            }
            _log.Write("lage", ("case", caseNo), ("position", name), ("ok", moved), ("raised", raised),
                ("state", WindowState.ToString()), ("restore", _restoreState.ToString()),
                ("iconic", Native.IsMinimized(_hwnd)), ("zoomed", Native.IsMaximized(_hwnd)),
                ("rect", Native.WindowRect(_hwnd)?.ToArray()),
                ("monitorOk", Native.MonitorOf(_hwnd) == _layout.ExpectedMonitor(position)));
        }
        catch (Exception ex)
        {
            _log.Write("lage", ("case", caseNo), ("position", name), ("ok", false), ("note", ex.GetType().Name));
        }
    }
}
