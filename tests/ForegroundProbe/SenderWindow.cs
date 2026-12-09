// SenderWindow.cs – Rolle „sender“ des Prüfprogramms X1 (ForegroundProbe): Fenster und UI-Thread der „Zentrale“
// Zweck: Fenster, auf das sich der Sender im echten Lauf selbst klickt (Vordergrundrecht), ohne Knöpfe oder andere
//        Bedienelemente; im Trockenlauf nur angelegt (WindowInteropHelper.EnsureHandle), nie gezeigt. Auf dem UI-Thread:
//        Shell-Hook (RegisterShellHookWindow, Nachricht „SHELLHOOK“: Blinken und Aktivieren des Ziels in der Taskleiste,
//        ShellEvents), Eingabewächter (InputGuard, WH_MOUSE_LL/WH_KEYBOARD_LL) und das Zeitlimit. Den Ablauf führt
//        SenderRun auf einem eigenen Hintergrund-Thread aus (wie die Zentrale nach HeldKeys.WaitForEnterRelease auf dem
//        Thread-Pool); dessen Exit-Code beendet den Prozess.
// Stand: 2026-11-20
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ForegroundProbe;

/// <summary>Meldungen des Shell-Hooks mit Zeit (qpc in ms); nur Code und Fensternummer, keine Titel.</summary>
internal sealed class ShellEvents
{
    private readonly object _gate = new();
    private readonly List<(double Qpc, int Code, nint Hwnd)> _items = [];

    public void Add(int code, nint hwnd)
    {
        lock (_gate) _items.Add((ProbeClock.NowMs(), code, hwnd));
    }

    public int Count
    {
        get { lock (_gate) return _items.Count; }
    }

    public (int Flashes, int Activations, double? FirstActivationQpc) Since(int mark, nint hwnd)
    {
        lock (_gate)
        {
            int flashes = 0, activations = 0;
            double? first = null;
            for (var i = Math.Max(0, mark); i < _items.Count; i++)
            {
                var (qpc, code, w) = _items[i];
                if (w != hwnd) continue;
                if (code == Native.HshellFlash) flashes++;
                if (code is Native.HshellWindowActivated or Native.HshellRudeAppActivated)
                {
                    activations++;
                    first ??= qpc;
                }
            }
            return (flashes, activations, first);
        }
    }
}

internal sealed class SenderWindow : Window
{
    private readonly ProbeOptions _options;
    private readonly ProbeLog _log;
    private readonly ProbeLayout _layout;
    private readonly ShellEvents _shell = new();
    private readonly uint _shellMsg;
    private HwndSource? _source;
    private nint _hwnd;
    private bool _shellHook;
    private SenderRun? _run;
    private DispatcherTimer? _limit;
    private bool _finished;

    public SenderWindow(ProbeOptions options, ProbeLog log)
    {
        _options = options;
        _log = log;
        _layout = ProbeLayout.Compute(Native.Screens());
        _shellMsg = Native.RegisterMessage("SHELLHOOK");
        Title = "X1 Sender – Prüfprogramm der Zentrale";
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = 400;
        Height = 300;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x4D, 0x2B));
        Content = new TextBlock
        {
            Text = "X1 – Sender (steht für die Zentrale)\n\nMessung „nach vorn“ läuft (≈ 15 min).\n" +
                   "Bitte Maus und Tastatur nicht benutzen –\njede Eingabe bricht die Messung ab.",
            Foreground = Brushes.White,
            FontSize = 22,
            Margin = new Thickness(24),
            TextWrapping = TextWrapping.Wrap,
            IsHitTestVisible = false,
        };
        SourceInitialized += OnSourceInitialized;
    }

    public void Start()
    {
        _limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_options.LimitSeconds) };
        _limit.Tick += (_, _) =>
        {
            _limit.Stop();
            _log.Write("zeitlimit", ("seconds", _options.LimitSeconds));
            _run?.Stop("Zeitlimit des Senders");
            var hard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            hard.Tick += (_, _) => Finish(1);
            hard.Start();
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
        if (!_options.DryRun) Native.MoveOwnWindow(_hwnd, _layout.Sender);
        _shellHook = _shellMsg != 0 && Native.RegisterShellHook(_hwnd);
        var guard = InputGuard.Install();
        _log.Write("sender-fenster", ("hwnd", (long)_hwnd), ("shown", !_options.DryRun), ("shellHook", _shellHook),
            ("inputGuard", guard), ("rect", Native.WindowRect(_hwnd)?.ToArray()));
        _run = new SenderRun(_options, _log, _layout, _hwnd, _shell, guard);
        var thread = new Thread(() =>
        {
            var code = 1;
            try
            {
                code = _run.Run();
            }
            catch (Exception ex)
            {
                _log.Write("fehler", ("type", ex.GetType().Name), ("text", ex.Message));
            }
            Dispatcher.BeginInvoke(() => Finish(code));
        })
        {
            IsBackground = true,
            Name = "X1-Sender",
        };
        thread.Start();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_shellMsg != 0 && unchecked((uint)msg) == _shellMsg)
            _shell.Add((int)((long)wParam & 0xFFFF_FFFF), lParam);
        return 0;
    }

    private void Finish(int code)
    {
        if (_finished) return;
        _finished = true;
        _limit?.Stop();
        if (_shellHook) Native.DeregisterShellHook(_hwnd);
        InputGuard.Uninstall();
        _source?.RemoveHook(WndProc);
        _log.Write("ende", ("exit", code));
        Application.Current.Shutdown(code);
    }
}
