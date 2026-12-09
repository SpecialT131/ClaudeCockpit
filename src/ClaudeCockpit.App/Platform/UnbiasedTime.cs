// UnbiasedTime.cs – Betriebszeit des PCs ohne Standby (QueryUnbiasedInterruptTime)
// Zweck: Hänger-Diagnose (Fix „Mehrfachklick auf ein Artefakt“, 2026-12-01). Environment.TickCount64 zählt den Standby mit; die
//        Differenz zu dieser Uhr sagt dem Wächter des UI-Threads (Hosting/UiStallWatch.cs), wie viel einer Verspätung Standby war.
//        Quelle: learn.microsoft.com/windows/win32/sysinfo/interrupt-time („unbiased interrupt time“: ohne Standby und Ruhezustand).
// Stand: 2026-12-01
using System.Runtime.InteropServices;

namespace ClaudeCockpit.App.Platform;

internal static partial class UnbiasedTime
{
    /// <summary>Millisekunden seit dem Start von Windows ohne Standby; null, wenn Windows sie nicht nennt.</summary>
    public static long? Milliseconds() => QueryUnbiasedInterruptTime(out var ticks) ? (long)(ticks / 10_000) : null;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);
}
