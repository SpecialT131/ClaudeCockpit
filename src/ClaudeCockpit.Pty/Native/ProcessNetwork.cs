// ProcessNetwork.cs – Nur lesende Abfragen für die Absenderprobe des HookServers: TCP-Verbindungen mit Besitzer,
//                     Elternprozesse, Startzeit und Griff eines Prozesses
// Stand: 2026-11-17
using System.Collections.ObjectModel;
using System.Net;
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.Hooks;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Pty.Native;

public static unsafe partial class ProcessNetwork
{
    private const uint AfInet = 2;                              // AF_INET
    private const int TcpTableOwnerPidConnections = 4;          // TCP_TABLE_OWNER_PID_CONNECTIONS
    private const uint NoError = 0;
    private const uint ErrorInsufficientBuffer = 122;
    private const int MaxAttempts = 3;
    private const uint InitialTableBytes = 16 * 1024;           // ≈ 680 Zeilen
    private const uint TableReserveBytes = 4 * 1024;            // falls die Tabelle bis zum nächsten Versuch wächst
    private const uint MaxTableBytes = 64 * 1024 * 1024;
    private const uint Th32csSnapProcess = 0x2;                 // TH32CS_SNAPPROCESS
    internal const uint ProcessQueryLimitedInformation = 0x1000; // PROCESS_QUERY_LIMITED_INFORMATION
    private const nint InvalidHandleValue = -1;

    /// <summary>Win32 <c>MIB_TCPROW_OWNER_PID</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct TcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    /// <summary>Win32 <c>PROCESSENTRY32W</c> (blittable: Name als fester UTF-16-Puffer).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessEntry32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        public fixed char szExeFile[260];
    }

    /// <summary>Größe der Zeile in Bytes (für den Test gegen die Größe in Windows).</summary>
    internal static int TcpRowSize => sizeof(TcpRowOwnerPid);

    /// <summary>Größe von <c>PROCESSENTRY32W</c> in Bytes (für den Test gegen die Größe in Windows).</summary>
    internal static int ProcessEntrySize => sizeof(ProcessEntry32W);

    /// <summary>Alle IPv4-Verbindungen mit Besitzer (ohne lauschende Sockets); [] bei einem Fehler.</summary>
    public static IReadOnlyList<TcpRow> ReadTcpTable()
    {
        try
        {
            var size = InitialTableBytes;
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                var buffer = (byte*)NativeMemory.Alloc(size);
                try
                {
                    var needed = size;
                    var result = GetExtendedTcpTable(buffer, ref needed, false, AfInet, TcpTableOwnerPidConnections, 0);
                    if (result == NoError) return Parse(buffer, size);
                    if (result != ErrorInsufficientBuffer) return [];
                    // Reserve dazu: Zwischen zwei Aufrufen können Verbindungen hinzukommen.
                    size = needed > size ? needed + TableReserveBytes : size * 2;
                    if (size > MaxTableBytes) return [];
                }
                finally
                {
                    NativeMemory.Free(buffer);
                }
            }
            return [];
        }
        catch (Exception)
        {
            return [];   // auch DllNotFoundException, OutOfMemoryException: die Probe gilt dann als unbekannt
        }
    }

    /// <summary>Nummer → Elternnummer aller laufenden Prozesse (Momentaufnahme); leer bei einem Fehler.</summary>
    public static IReadOnlyDictionary<int, int> ReadParents()
    {
        try
        {
            var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
            if (snapshot == InvalidHandleValue || snapshot == 0) return ReadOnlyDictionary<int, int>.Empty;
            try
            {
                var parents = new Dictionary<int, int>(512);
                ProcessEntry32W entry = default;
                entry.dwSize = (uint)sizeof(ProcessEntry32W);
                if (!Process32FirstW(snapshot, &entry)) return ReadOnlyDictionary<int, int>.Empty;
                do
                {
                    parents[(int)entry.th32ProcessID] = (int)entry.th32ParentProcessID;
                    entry.dwSize = (uint)sizeof(ProcessEntry32W);
                }
                while (Process32NextW(snapshot, &entry));
                return parents;
            }
            finally
            {
                Kernel32.CloseHandle(snapshot);
            }
        }
        catch (Exception)
        {
            return ReadOnlyDictionary<int, int>.Empty;
        }
    }

    /// <summary>Startzeit des Prozesses <paramref name="pid"/> in UTC-Ticks (<see cref="DateTime.Ticks"/>); null, wenn er
    /// sich nicht öffnen lässt (beendet, kein Zugriff) oder die Zeit fehlt.</summary>
    public static long? CreatedUtcTicks(int pid)
    {
        using var handle = Open(pid, ProcessQueryLimitedInformation);
        return handle is null ? null : CreatedUtcTicks(handle);
    }

    /// <summary>Startzeit über einen offenen Griff (Recht <c>PROCESS_QUERY_LIMITED_INFORMATION</c> oder mehr) in
    /// UTC-Ticks; null, wenn sie fehlt oder der Griff ungültig ist.</summary>
    internal static long? CreatedUtcTicks(SafeProcessHandle handle)
    {
        try
        {
            if (handle.IsInvalid || handle.IsClosed) return null;
            if (!GetProcessTimes(handle, out var creation, out _, out _, out _) || creation <= 0) return null;
            return DateTime.FromFileTimeUtc(creation).Ticks;
        }
        catch (Exception)
        {
            return null;   // auch ArgumentOutOfRangeException einer unmöglichen Zeit, ObjectDisposedException
        }
    }

    /// <summary>Griff mit den Rechten <paramref name="access"/> (z. B. <c>PROCESS_TERMINATE | SYNCHRONIZE</c>); solange
    /// er offen ist, vergibt Windows die Nummer nicht neu. null, wenn der Prozess sich so nicht öffnen lässt.</summary>
    internal static SafeProcessHandle? Open(int pid, uint access)
    {
        if (pid <= 0) return null;
        try
        {
            var handle = OpenProcess(access, false, (uint)pid);
            if (!handle.IsInvalid) return handle;
            handle.Dispose();
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Griff mit <c>PROCESS_QUERY_LIMITED_INFORMATION</c>; solange er offen ist, vergibt Windows die Nummer nicht
    /// neu (Kopf der Datei). null, wenn der Prozess sich nicht öffnen lässt.</summary>
    public static SafeProcessHandle? OpenForQuery(int pid) => Open(pid, ProcessQueryLimitedInformation);

    private static TcpRow[] Parse(byte* buffer, uint size)
    {
        var count = *(uint*)buffer;
        var capacity = (size - sizeof(uint)) / (uint)sizeof(TcpRowOwnerPid);
        if (count > capacity) return [];   // widersprüchliche Angabe: lieber nichts als fremder Speicher
        var rows = new TcpRow[count];
        var native = (TcpRowOwnerPid*)(buffer + sizeof(uint));
        for (var i = 0; i < rows.Length; i++)
        {
            var row = native[i];
            rows[i] = new TcpRow(new IPAddress(row.LocalAddr), Port(row.LocalPort),
                                 new IPAddress(row.RemoteAddr), Port(row.RemotePort), (int)row.OwningPid);
        }
        return rows;
    }

    /// <summary>Port aus den unteren 16 Bit in Netzwerk-Bytefolge.</summary>
    private static int Port(uint raw) => (ushort)IPAddress.NetworkToHostOrder((short)(raw & 0xFFFF));

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(void* pTcpTable, ref uint pdwSize,
        [MarshalAs(UnmanagedType.Bool)] bool bOrder, uint ulAf, int tableClass, uint reserved);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(nint hSnapshot, ProcessEntry32W* lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(nint hSnapshot, ProcessEntry32W* lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle hProcess, out long lpCreationTime, out long lpExitTime,
        out long lpKernelTime, out long lpUserTime);
}
