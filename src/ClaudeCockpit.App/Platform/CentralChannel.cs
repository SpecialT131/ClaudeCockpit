// CentralChannel.cs – registrierte Fensternachricht zwischen Zentrale und Cockpits: registrieren, senden, nach vorn holen
// Zweck: Cockpits empfangen die Befehle im WndProc ihres Hauptfensters (MainWindow.Central.cs), die
//        Zentrale schickt sie mit Send bzw. holt ein Cockpit mit BringToFront nach vorn. Der Code steht im wParam
//        (CentralCommands.Encode), lParam ist 0; PostMessage, nie SendMessage oder WM_COPYDATA (ein hängendes Cockpit hielte
//        sonst den UI-Thread der Zentrale, Falle c-5).
// Stand: 2026-11-22
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.App.Platform;

internal static partial class CentralChannel
{
    /// <summary>Wartezeit zwischen Weg (b) und Weg (a) beim Nach-vorn-Holen.</summary>
    public static readonly TimeSpan FrontWait = CentralFrontWait.Wait;

    private const int SwRestore = 9;
    private static uint _message;

    /// <summary>Nummer der registrierten Nachricht <see cref="CentralCommands.MessageName"/>; 0 bei einem Fehler. Einmal je
    /// Prozess registriert, danach gemerkt.</summary>
    public static uint Register()
    {
        var known = Volatile.Read(ref _message);
        if (known != 0) return known;
        var id = RegisterWindowMessageW(CentralCommands.MessageName);
        if (id != 0) Volatile.Write(ref _message, id);
        return id;
    }

    public static bool Send(long hwnd, int pid, CentralCommand command) => Send(hwnd, pid, command, 0);

    /// <summary>Wie <see cref="Send(long, int, CentralCommand)"/> mit dem <paramref name="lParam"/> des Befehls; ein lParam, den
    /// <see cref="CentralCommands.AcceptsLParam"/> für den Befehl nicht annimmt, geht nicht hinaus (false). Wirft nie.</summary>
    public static bool Send(long hwnd, int pid, CentralCommand command, nint lParam)
    {
        if (!Owned(hwnd, pid) || !CentralCommands.AcceptsLParam(command, lParam)) return false;
        var message = Register();
        if (message == 0) return false;
        nint wParam;
        try
        {
            wParam = CentralCommands.Encode(command);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
        _ = AllowSetForegroundWindow((uint)pid);   // ohne Vordergrundrecht der Zentrale wirkungslos; Front trägt dann Weg (a)
        return PostMessageW((nint)hwnd, message, wParam, lParam) != 0;
    }

    /// <summary>Holt das Hauptfenster <paramref name="hwnd"/> des Cockpits <paramref name="pid"/> nach vorn: Weg (b) mit Abfrage alle 15 ms in der Frist, Weg (a) nur, wenn
    /// das Ziel nie vorn war und das Hauptfenster der Zentrale <paramref name="central"/> am Ende selbst vorn liegt. Nur aus der Zentrale; nicht auf dem UI-Thread. Wirft nur
    /// OperationCanceledException bei abgebrochenem <paramref name="ct"/>.</summary>
    public static Task<CentralFrontResult> BringToFront(long hwnd, int pid, long central, CancellationToken ct = default)
    {
        if (!Owned(hwnd, pid)) return Task.FromResult(new CentralFrontResult(CentralFrontOutcome.Gone, Sent: false, WaitedMs: 0));
        var handle = (nint)hwnd;
        return CentralFrontWait.RunAsync(new CentralFrontSteps(
            SendFront: () => Send(hwnd, pid, CentralCommand.Front),
            Foreground: () => CentralFrontWait.Classify(GetForegroundWindow(), hwnd, central),
            Force: () => Force(hwnd, pid),
            NowMs: () => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000),
            Delay: Task.Delay), ct);
    }

    /// <summary>Weg (a): noch dem Cockpit, sichtbar, aus „minimiert“ wiederherstellen, SetForegroundWindow.</summary>
    private static CentralFrontForce Force(long hwnd, int pid)
    {
        if (!Owned(hwnd, pid)) return CentralFrontForce.Gone;   // inzwischen geschlossen oder die Nummer neu vergeben
        var handle = (nint)hwnd;
        if (IsWindowVisible(handle) == 0) return CentralFrontForce.Hidden;   // ausgeblendet: das Cockpit schließt
        if (IsIconic(handle) != 0) _ = ShowWindowAsync(handle, SwRestore);
        return SetForegroundWindow(handle) != 0 ? CentralFrontForce.Called : CentralFrontForce.Refused;
    }

    /// <summary>Das Fenster gehört noch dem Prozess <paramref name="pid"/> und ist sichtbar (WS_VISIBLE; minimiert zählt als
    /// sichtbar, ausgeblendet oder zerstört nicht). Der Zweitstart der Zentrale prüft damit nach <see cref="Send"/> und
    /// <see cref="FrontWait"/>, ob der Befehl ein lebendes Fenster erreicht hat. Wirft nie.</summary>
    public static bool IsShown(long hwnd, int pid) => Owned(hwnd, pid) && IsWindowVisible((nint)hwnd) != 0;

    /// <summary>Das Fenster gibt es und es gehört dem Prozess <paramref name="pid"/> (Fensternummern werden wiederverwendet).</summary>
    private static bool Owned(long hwnd, int pid)
    {
        if (hwnd == 0 || pid <= 0) return false;
        return GetWindowThreadProcessId((nint)hwnd, out var owner) != 0 && owner == (uint)pid;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint RegisterWindowMessageW(string lpString);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int ShowWindowAsync(nint hWnd, int nCmdShow);
}
