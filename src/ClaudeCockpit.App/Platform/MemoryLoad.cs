// MemoryLoad.cs – belegter Arbeitsspeicher des PCs in Prozent
// Zweck: Hänger-Diagnose: Die Zeile „UI-Thread antwortet seit … nicht“ nennt
//        die Auslastung in diesem Moment. GC.GetGCMemoryInfo taugt dafür nicht: MemoryLoadBytes ist der Stand der letzten
//        Garbage Collection (in einem untätigen Cockpit Minuten alt).
// Stand: 2026-12-01
using System.Runtime.InteropServices;

namespace ClaudeCockpit.App.Platform;

internal static partial class MemoryLoad
{
    /// <summary>Belegter Arbeitsspeicher in Prozent (0–100); null, wenn Windows ihn nicht nennt.</summary>
    public static int? Percent()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (int)status.Load : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
