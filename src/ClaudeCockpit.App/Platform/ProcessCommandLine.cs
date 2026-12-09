// ProcessCommandLine.cs – Befehlszeile eines anderen Prozesses lesen (nur lesend), für die Prüfung der Anzeige claude.ai
// Stand: 2026-11-12
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.App.Platform;

internal static partial class ProcessCommandLine
{
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;
    private const uint MaxBytes = 128 * 1024;

    /// <summary>Größe des UNICODE_STRING am Anfang des Puffers: zwei USHORT, Ausrichtung, ein Zeiger.</summary>
    private static int HeaderSize => 2 * IntPtr.Size;

    /// <summary>Befehlszeile des Prozesses <paramref name="processId"/>; null, wenn sie sich nicht lesen lässt.</summary>
    public static string? Read(int processId)
    {
        if (processId <= 0) return null;
        nint buffer = 0;
        try
        {
            using var process = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
            if (process.IsInvalid) return null;

            // Erster Aufruf nur für die Größe; sein Status ist ein Fehler (Puffer zu klein), zählt hier nicht.
            _ = NtQueryInformationProcess(process, ProcessCommandLineInformation, 0, 0, out var needed);
            if (needed < HeaderSize || needed > MaxBytes) return null;

            buffer = Marshal.AllocHGlobal((int)needed);
            var status = NtQueryInformationProcess(process, ProcessCommandLineInformation, buffer, needed, out var written);
            if (status < 0 || written < HeaderSize || written > needed) return null;

            var length = (ushort)Marshal.ReadInt16(buffer);
            if (length % 2 != 0) return null;
            if (length == 0) return "";
            var text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
            var start = (long)buffer + HeaderSize;
            var end = (long)buffer + written;
            if ((long)text < start || (long)text + length > end) return null;
            return Marshal.PtrToStringUni(text, length / 2);
        }
        catch (Exception)
        {
            return null;   // bewusst alles: Die Prüfung wertet null als „nicht prüfbar“ und sperrt
        }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(SafeProcessHandle processHandle, int processInformationClass,
        nint processInformation, uint processInformationLength, out uint returnLength);
}
