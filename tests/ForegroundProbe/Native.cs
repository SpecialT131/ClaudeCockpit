// Native.cs – Windows-Aufrufe des Prüfprogramms X1 (ForegroundProbe)
// Zweck: registrierte Fensternachrichten (RegisterWindowMessageW, PostMessageW), Vordergrund (AllowSetForegroundWindow,
//        SetForegroundWindow, GetForegroundWindow, ShowWindowAsync; nie LockSetForegroundWindow), Fensterzustand und Lage
//        (IsIconic, IsZoomed, GetWindowRect, SetWindowPos nur für eigene Fenster, MonitorFromWindow, Z-Reihenfolge über
//        GetTopWindow/GetWindow), Bildschirme (EnumDisplayMonitors, GetMonitorInfoW; physische Pixel, das Programm ist
//        PerMonitorV2), Maus (GetCursorPos, SetCursorPos nur zum Zurücksetzen, SendInput nur über InputGuard,
//        WindowFromPoint, GetAncestor), Eingabe-Hooks (SetWindowsHookExW mit WH_MOUSE_LL und WH_KEYBOARD_LL), Shell-Hook
//        (RegisterShellHookWindow: Blinken der Taskleiste, HSHELL_FLASH), GetLastInputInfo und
//        SystemParametersInfoW(SPI_GETFOREGROUNDLOCKTIMEOUT).
// Stand: 2026-11-20
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ForegroundProbe;

internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
    public bool Contains(PixelRect r) => r.Left >= Left && r.Top >= Top && r.Right <= Right && r.Bottom <= Bottom;
    public PixelRect Inset(int d) => new(Left + d, Top + d, Right - d, Bottom - d);
    public int[] ToArray() => [Left, Top, Right, Bottom];
    public override string ToString() => $"{Left},{Top},{Right},{Bottom}";
}

internal sealed record ScreenInfo(nint Monitor, PixelRect Bounds, PixelRect Work, bool Primary);

internal static unsafe partial class Native
{
    public const int SwRestore = 9;
    public const int WhKeyboardLl = 13;
    public const int WhMouseLl = 14;
    public const int HshellWindowActivated = 4;
    public const int HshellRudeAppActivated = 0x8004;
    public const int HshellFlash = 0x8006;
    public const int WmActivate = 0x0006;
    public const int WmSetFocus = 0x0007;
    public const int WmKillFocus = 0x0008;
    public const uint LlmhfInjected = 0x01;
    public const uint MouseeventfMove = 0x0001;
    public const uint MouseeventfLeftDown = 0x0002;
    public const uint MouseeventfLeftUp = 0x0004;
    public const uint MouseeventfVirtualDesk = 0x4000;
    public const uint MouseeventfAbsolute = 0x8000;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const nint HwndTopmost = -1;
    private const nint HwndNoTopmost = -2;
    private const uint GwHwndNext = 2;
    private const uint GaRoot = 2;
    private const uint MonitorDefaultToNearest = 2;
    private const uint MonitorInfoPrimary = 1;
    private const uint SpiGetForegroundLockTimeout = 0x2000;
    private const int SmXVirtualScreen = 76, SmYVirtualScreen = 77, SmCxVirtualScreen = 78, SmCyVirtualScreen = 79;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public uint cbSize; public Rect rcMonitor; public Rect rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint cbSize; public uint dwTime; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MouseInput
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public nuint dwExtraInfo;
    }

    /// <summary>INPUT mit dem Mausteil (größtes Glied der Vereinigung; x64: 40 Byte, Mausteil ab Byte 8).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Input
    {
        public uint type;
        public MouseInput mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MsllHookStruct
    {
        public Point pt;
        public uint mouseData, flags, time;
        public nuint dwExtraInfo;
    }

    [ThreadStatic] private static List<ScreenInfo>? t_screens;

    public static uint RegisterMessage(string name) => RegisterWindowMessageW(name);

    public static bool Post(nint hwnd, uint msg, nint wParam, nint lParam) => PostMessageW(hwnd, msg, wParam, lParam) != 0;

    /// <summary>Prozessnummer des Fensters oder 0 (Fenster weg).</summary>
    public static uint ProcessOf(nint hwnd)
    {
        if (IsWindow(hwnd) == 0) return 0;
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    public static (bool Ok, int Error) AllowForeground(uint pid)
    {
        var ok = AllowSetForegroundWindow(pid) != 0;
        return (ok, ok ? 0 : Marshal.GetLastPInvokeError());
    }

    public static (bool Ok, int Error) SetForeground(nint hwnd)
    {
        var ok = SetForegroundWindow(hwnd) != 0;
        return (ok, ok ? 0 : Marshal.GetLastPInvokeError());
    }

    public static nint Foreground() => GetForegroundWindow();

    public static bool RestoreAsync(nint hwnd) => ShowWindowAsync(hwnd, SwRestore) != 0;

    public static bool IsMinimized(nint hwnd) => IsIconic(hwnd) != 0;

    public static bool IsMaximized(nint hwnd) => IsZoomed(hwnd) != 0;

    public static PixelRect? WindowRect(nint hwnd)
    {
        if (GetWindowRect(hwnd, out var r) == 0) return null;
        return new PixelRect(r.Left, r.Top, r.Right, r.Bottom);
    }

    /// <summary>Setzt Lage und Größe eines eigenen Fensters in physischen Pixeln, ohne es zu aktivieren.</summary>
    public static bool MoveOwnWindow(nint hwnd, PixelRect r) =>
        SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height, SwpNoZOrder | SwpNoActivate) != 0;

    /// <summary>Hebt ein eigenes Fenster an die Spitze der nicht obersten Fenster, ohne es zu aktivieren (erst
    /// HWND_TOPMOST, dann HWND_NOTOPMOST: „Places the window above all non-topmost windows“, Learn „SetWindowPos“).</summary>
    public static bool RaiseOwnWindow(nint hwnd)
    {
        const uint flags = SwpNoMove | SwpNoSize | SwpNoActivate;
        var a = SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, flags) != 0;
        var b = SetWindowPos(hwnd, HwndNoTopmost, 0, 0, 0, 0, flags) != 0;
        return a && b;
    }

    /// <summary>Platz in der Z-Reihenfolge der Fenster oberster Ebene (0 = ganz oben) oder −1.</summary>
    public static int ZIndex(nint hwnd)
    {
        var index = 0;
        for (var w = GetTopWindow(0); w != 0 && index < 100_000; w = GetWindow(w, GwHwndNext), index++)
        {
            if (w == hwnd) return index;
        }
        return -1;
    }

    public static nint MonitorOf(nint hwnd) => MonitorFromWindow(hwnd, MonitorDefaultToNearest);

    /// <summary>Alle Bildschirme in physischen Pixeln (Reihenfolge von EnumDisplayMonitors).</summary>
    public static IReadOnlyList<ScreenInfo> Screens()
    {
        var list = new List<ScreenInfo>();
        t_screens = list;
        try
        {
            _ = EnumDisplayMonitors(0, 0, &OnMonitor, 0);
        }
        finally
        {
            t_screens = null;
        }
        return list;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int OnMonitor(nint monitor, nint hdc, Rect* clip, nint data)
    {
        var info = new MonitorInfo { cbSize = (uint)sizeof(MonitorInfo) };
        if (GetMonitorInfoW(monitor, &info) != 0)
        {
            t_screens?.Add(new ScreenInfo(monitor,
                new PixelRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
                new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom),
                (info.dwFlags & MonitorInfoPrimary) != 0));
        }
        return 1;
    }

    public static Point? CursorPosition() => GetCursorPos(out var p) != 0 ? p : null;

    /// <summary>Nur zum Zurücksetzen des Zeigers am Ende eines echten Laufs (keine Eingabe im Sinn von SendInput).</summary>
    public static bool MoveCursorBack(Point p) => SetCursorPos(p.X, p.Y) != 0;

    /// <summary>Fenster oberster Ebene unter einem Bildschirmpunkt (WindowFromPoint, dann GetAncestor GA_ROOT).</summary>
    public static nint RootWindowAt(int x, int y)
    {
        var w = WindowFromPoint(new Point { X = x, Y = y });
        return w == 0 ? 0 : GetAncestor(w, GaRoot);
    }

    /// <summary>Virtueller Bildschirm (alle Bildschirme) in physischen Pixeln.</summary>
    public static PixelRect VirtualScreen()
    {
        var x = GetSystemMetrics(SmXVirtualScreen);
        var y = GetSystemMetrics(SmYVirtualScreen);
        return new PixelRect(x, y, x + GetSystemMetrics(SmCxVirtualScreen), y + GetSystemMetrics(SmCyVirtualScreen));
    }

    /// <summary>SendInput; nur InputGuard ruft das auf. Rückgabe: Zahl der eingespeisten Ereignisse und Fehlercode.</summary>
    public static (uint Sent, int Error) Send(ReadOnlySpan<Input> inputs)
    {
        fixed (Input* p = inputs)
        {
            var sent = SendInput((uint)inputs.Length, p, sizeof(Input));
            return (sent, sent == (uint)inputs.Length ? 0 : Marshal.GetLastPInvokeError());
        }
    }

    public static int InputSize => sizeof(Input);

    public static nint InstallHook(int kind, delegate* unmanaged[Stdcall]<int, nint, nint, nint> proc) =>
        SetWindowsHookExW(kind, proc, GetModuleHandleW(null), 0);

    public static bool RemoveHook(nint hook) => hook != 0 && UnhookWindowsHookEx(hook) != 0;

    public static nint NextHook(int code, nint wParam, nint lParam) => CallNextHookEx(0, code, wParam, lParam);

    public static bool RegisterShellHook(nint hwnd) => RegisterShellHookWindow(hwnd) != 0;

    public static bool DeregisterShellHook(nint hwnd) => DeregisterShellHookWindow(hwnd) != 0;

    /// <summary>Millisekunden seit der letzten Eingabe im System (GetLastInputInfo) oder −1.</summary>
    public static long IdleMilliseconds()
    {
        var info = new LastInputInfo { cbSize = (uint)sizeof(LastInputInfo) };
        if (GetLastInputInfo(&info) == 0) return -1;
        return unchecked((uint)Environment.TickCount - info.dwTime);
    }

    /// <summary>ForegroundLockTimeout in ms (SPI_GETFOREGROUNDLOCKTIMEOUT) oder −1.</summary>
    public static long ForegroundLockTimeout()
    {
        uint value = 0;
        return SystemParametersInfoW(SpiGetForegroundLockTimeout, 0, &value, 0) != 0 ? value : -1;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string lpString);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int IsWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial int ShowWindowAsync(nint hWnd, int cmdShow);

    [LibraryImport("user32.dll")]
    private static partial int IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int IsZoomed(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint hWnd, out Rect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint GetTopWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hWnd, uint cmd);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hWnd, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplayMonitors(nint hdc, nint lprcClip,
        delegate* unmanaged[Stdcall]<nint, nint, Rect*, nint, int> lpfnEnum, nint dwData);

    [LibraryImport("user32.dll")]
    private static partial int GetMonitorInfoW(nint hMonitor, MonitorInfo* lpmi);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(Point point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint hWnd, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, Input* inputs, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetWindowsHookExW(int idHook, delegate* unmanaged[Stdcall]<int, nint, nint, nint> lpfn,
        nint hmod, uint threadId);

    [LibraryImport("user32.dll")]
    private static partial int UnhookWindowsHookEx(nint hhk);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hhk, int code, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? moduleName);

    [LibraryImport("user32.dll")]
    private static partial int RegisterShellHookWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int DeregisterShellHookWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int GetLastInputInfo(LastInputInfo* plii);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SystemParametersInfoW(uint action, uint param, uint* pvParam, uint winIni);
}
