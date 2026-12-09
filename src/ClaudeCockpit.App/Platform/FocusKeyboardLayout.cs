// FocusKeyboardLayout.cs – Tastaturlayout (HKL) des Threads, dem das Fokusfenster im Cockpit-Fenster gehört
// Stand: 2026-10-31
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.Terminal;

namespace ClaudeCockpit.App.Platform;

internal static partial class FocusKeyboardLayout
{
    /// <summary>
    /// HKL des Threads mit dem Fokusfenster in <paramref name="window"/>, wenn es nicht der UI-Thread des Fensters ist;
    /// sonst 0.
    /// </summary>
    public static nint Query(nint window)
    {
        if (window == 0)
            return 0;
        var uiThread = GetWindowThreadProcessId(window, out _);
        ReadOnlySpan<uint> threads = [uiThread, 0];
        foreach (var thread in threads)
        {
            var focus = FocusWindow(thread);
            if (focus == 0 || (focus != window && !IsChild(window, focus)))
                continue;
            var focusThread = GetWindowThreadProcessId(focus, out _);
            var layout = KeymapTracker.ObservableLayout(focusThread, uiThread, GetKeyboardLayout(focusThread));
            if (layout != 0)
                return (nint)layout;
        }
        return 0;
    }

    private static nint FocusWindow(uint thread)
    {
        var info = new GuiThreadInfo { CbSize = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) ? info.HwndFocus : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    // GUITHREADINFO (winuser.h); cbSize muss vor dem Aufruf gesetzt sein.
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint CbSize;
        public uint Flags;
        public nint HwndActive;
        public nint HwndFocus;
        public nint HwndCapture;
        public nint HwndMenuOwner;
        public nint HwndMoveSize;
        public nint HwndCaret;
        public Rect RcCaret;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo pgui);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsChild(nint hWndParent, nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint idThread);
}
