// Native.cs – Windows-Abfragen des Prüfprogramms WebViewTabsProbe
// Zweck: Bildschirme (EnumDisplayMonitors, physische Pixel), Lage und Z-Reihenfolge der eigenen Fenster (SetWindowPos mit
//        SWP_NOACTIVATE, nie ein fremdes Fenster), direkte Kindfenster eines eigenen Fensters in Z-Reihenfolge (GetWindow
//        GW_CHILD/GW_HWNDNEXT, oberstes zuerst) mit Klasse und Sichtbarkeit, Fokusfenster (GetFocus), Befehlszeile eines
//        Prozesses (NtQueryInformationProcess, ProcessCommandLineInformation = 60), Speicher (K32GetProcessMemoryInfo mit
//        PROCESS_MEMORY_COUNTERS_EX2: privater Arbeitssatz, private Bytes) und CPU-Zeit (GetProcessTimes).
// Stand: 2026-11-25
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WebViewTabsProbe;

internal readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public override string ToString() => $"{Left},{Top},{Right},{Bottom}";
}

internal sealed record ScreenInfo(ScreenRect Bounds, ScreenRect Work, bool Primary);

internal sealed record MemoryInfo(long PrivateWorkingSet, long PrivateBytes, long WorkingSet);

internal static unsafe partial class Native
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint ProcessVmRead = 0x0010;
    private const int ProcessCommandLineInformation = 60;
    private const uint StatusInfoLengthMismatch = 0xC0000004;
    private const uint MonitorInfoPrimary = 1;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint GwHwndNext = 2;
    private const uint GwChild = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public uint cbSize; public Rect rcMonitor; public Rect rcWork; public uint dwFlags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString { public ushort Length; public ushort MaximumLength; public char* Buffer; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCountersEx2
    {
        public uint cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [ThreadStatic] private static List<ScreenInfo>? t_screens;

    /// <summary>Alle Bildschirme in physischen Pixeln (Reihenfolge von EnumDisplayMonitors).</summary>
    public static IReadOnlyList<ScreenInfo> Screens()
    {
        var list = new List<ScreenInfo>();
        t_screens = list;
        try
        {
            EnumDisplayMonitors(0, 0, &OnMonitor, 0);
        }
        catch (Exception)
        {
            // leer lassen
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
            t_screens?.Add(new ScreenInfo(
                new ScreenRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
                new ScreenRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom),
                (info.dwFlags & MonitorInfoPrimary) != 0));
        }
        return 1;
    }

    /// <summary>Setzt Lage und Größe eines eigenen Fensters in physischen Pixeln, ohne es zu aktivieren.</summary>
    public static bool MoveOwnWindow(nint hwnd, ScreenRect r) =>
        SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height, SwpNoZOrder | SwpNoActivate) != 0;

    /// <summary>Legt ein eigenes Kindfenster ganz nach oben (HWND_TOP), ohne Lage, Größe und Aktivierung zu ändern.</summary>
    public static bool RaiseOwnChild(nint hwnd) =>
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate) != 0;

    /// <summary>Direkte Kindfenster in Z-Reihenfolge, das oberste zuerst (nur Handle, Klasse, Sichtbarkeit).</summary>
    public static List<(nint Handle, string Class, bool Visible)> DirectChildren(nint parent)
    {
        var list = new List<(nint, string, bool)>();
        try
        {
            var h = GetWindow(parent, GwChild);
            while (h != 0 && list.Count < 256)
            {
                list.Add((h, ClassOf(h), IsWindowVisible(h) != 0));
                h = GetWindow(h, GwHwndNext);
            }
        }
        catch (Exception)
        {
            // halbe Liste
        }
        return list;
    }

    public static string ClassOf(nint hwnd)
    {
        var buffer = stackalloc char[256];
        var length = GetClassNameW(hwnd, buffer, 256);
        return length > 0 ? new string(buffer, 0, length) : "";
    }

    /// <summary>Fokusfenster des aufrufenden Threads (0 = keins).</summary>
    public static nint FocusWindow() => GetFocus();

    /// <summary>true, wenn <paramref name="child"/> ein (auch tiefer) Nachkomme von <paramref name="parent"/> ist.</summary>
    public static bool IsDescendant(nint parent, nint child) => parent != 0 && child != 0 && IsChild(parent, child) != 0;

    /// <summary>Befehlszeile des Prozesses oder null.</summary>
    public static string? CommandLine(int pid)
    {
        try
        {
            using var handle = OpenProcess(ProcessQueryLimitedInformation, 0, (uint)pid);
            if (handle.IsInvalid) return null;
            var size = 4096;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var buffer = (byte*)NativeMemory.Alloc((nuint)size);
                try
                {
                    var status = (uint)NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, size, out var needed);
                    if (status == 0)
                    {
                        var text = (UnicodeString*)buffer;
                        return text->Buffer == null ? "" : new string(text->Buffer, 0, text->Length / 2);
                    }
                    if (status != StatusInfoLengthMismatch || needed <= size) return null;
                    size = needed + 256;
                }
                finally
                {
                    NativeMemory.Free(buffer);
                }
            }
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Speicher des Prozesses oder null.</summary>
    public static MemoryInfo? Memory(int pid)
    {
        try
        {
            using var handle = OpenQuery(pid, withVmRead: true);
            if (handle is null) return null;
            var counters = new ProcessMemoryCountersEx2 { cb = (uint)sizeof(ProcessMemoryCountersEx2) };
            if (K32GetProcessMemoryInfo(handle, &counters, counters.cb) == 0) return null;
            return new MemoryInfo((long)counters.PrivateWorkingSetSize, (long)counters.PrivateUsage, (long)counters.WorkingSetSize);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>CPU-Zeit (Kernel + Benutzer) in 100 ns und Startzeit (FILETIME, UTC) oder null.</summary>
    public static (long Cpu, long Created)? Times(int pid)
    {
        try
        {
            using var handle = OpenQuery(pid, withVmRead: false);
            if (handle is null) return null;
            if (GetProcessTimes(handle, out var created, out _, out var kernel, out var user) == 0) return null;
            return (kernel + user, created);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static SafeProcessHandle? OpenQuery(int pid, bool withVmRead)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation | (withVmRead ? ProcessVmRead : 0), 0, (uint)pid);
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        if (!withVmRead) return null;
        handle = OpenProcess(ProcessQueryLimitedInformation, 0, (uint)pid);   // Rückfall ohne VM_READ
        if (!handle.IsInvalid) return handle;
        handle.Dispose();
        return null;
    }

    [LibraryImport("user32.dll")]
    private static partial int EnumDisplayMonitors(nint hdc, nint lprcClip,
        delegate* unmanaged[Stdcall]<nint, nint, Rect*, nint, int> lpfnEnum, nint dwData);

    [LibraryImport("user32.dll")]
    private static partial int GetMonitorInfoW(nint hMonitor, MonitorInfo* lpmi);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hWnd, uint uCmd);

    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial int IsChild(nint hWndParent, nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassNameW(nint hWnd, char* lpClassName, int nMaxCount);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint dwDesiredAccess, int bInheritHandle, uint dwProcessId);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(SafeProcessHandle processHandle, int processInformationClass,
        void* processInformation, int processInformationLength, out int returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int K32GetProcessMemoryInfo(SafeProcessHandle process, ProcessMemoryCountersEx2* ppsmemCounters, uint cb);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetProcessTimes(SafeProcessHandle hProcess, out long lpCreationTime, out long lpExitTime,
        out long lpKernelTime, out long lpUserTime);
}
