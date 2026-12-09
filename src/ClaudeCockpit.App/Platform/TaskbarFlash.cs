// TaskbarFlash.cs – lässt die Schaltfläche des Fensters in der Taskleiste blinken (Glocke, BEL, Warten) und beendet es
// Stand: 2026-12-01
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.Diagnostics;

namespace ClaudeCockpit.App.Platform;

internal static partial class TaskbarFlash
{
    private const uint FlashwStop = 0x0;
    private const uint FlashwTray = 0x2;
    private const uint FlashwTimerNoForeground = 0xC;

    /// <summary>Blinkt, bis das Fenster wieder im Vordergrund ist.</summary>
    public static void Flash(nint hwnd) => Call(hwnd, FlashwTray | FlashwTimerNoForeground);

    /// <summary>Beendet das Blinken (FLASHW_STOP: Windows stellt den Ausgangszustand der Schaltfläche her).</summary>
    public static void Stop(nint hwnd) => Call(hwnd, FlashwStop);

    private static void Call(nint hwnd, uint flags)
    {
        using var section = UiActivity.Enter(UiSections.TaskbarFlash);
        var info = new FlashWInfo
        {
            cbSize = (uint)Marshal.SizeOf<FlashWInfo>(),
            hwnd = hwnd,
            dwFlags = flags,
            uCount = 0,
            dwTimeout = 0, // Standardtakt (Blinkrate des Cursors)
        };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashWInfo
    {
        public uint cbSize;
        public nint hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlashWindowEx(ref FlashWInfo pwfi);
}
