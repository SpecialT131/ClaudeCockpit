// Kernel32.cs – P/Invoke-Deklarationen aus kernel32.dll für Pseudokonsole und Prozessstart
// Zweck: Pipes, Attributliste, CreateProcessW, Lesen/Schreiben, Exit-Code und Beenden. Die ConPTY-Funktionen selbst (Create/Resize/Release/Close) lädt
//        ConPtyApi dynamisch, weil sie aus conpty.dll oder aus kernel32.dll kommen.
// Stand: 2026-11-17
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Pty.Native;

/// <summary>Größe in Zeichenzellen (Win32 <c>COORD</c>): X = Spalten, Y = Zeilen.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly struct Coord(short x, short y)
{
    public readonly short X = x;
    public readonly short Y = y;
}

/// <summary>Win32 <c>STARTUPINFOW</c>; Zeichenketten als Zeiger, damit die Struktur blittable bleibt.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct StartupInfo
{
    public int cb;
    public nint lpReserved;
    public nint lpDesktop;
    public nint lpTitle;
    public int dwX;
    public int dwY;
    public int dwXSize;
    public int dwYSize;
    public int dwXCountChars;
    public int dwYCountChars;
    public int dwFillAttribute;
    public uint dwFlags;
    public short wShowWindow;
    public short cbReserved2;
    public nint lpReserved2;
    public nint hStdInput;
    public nint hStdOutput;
    public nint hStdError;
}

/// <summary>Win32 <c>STARTUPINFOEXW</c>: StartupInfo plus Attributliste (für die Pseudokonsole).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct StartupInfoEx
{
    public StartupInfo StartupInfo;
    public nint lpAttributeList;
}

/// <summary>Win32 <c>SECURITY_ATTRIBUTES</c> (ohne Sicherheitsbeschreibung; nur für vererbbare Griffe).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SecurityAttributes
{
    public int nLength;
    public nint lpSecurityDescriptor;
    public int bInheritHandle;
}

/// <summary>Win32 <c>PROCESS_INFORMATION</c>; beide Handles gehören danach dem Aufrufer.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ProcessInformation
{
    public nint hProcess;
    public nint hThread;
    public int dwProcessId;
    public int dwThreadId;
}

internal static unsafe partial class Kernel32
{
    private const string Dll = "kernel32.dll";

    // CreateProcessW
    public const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    public const uint STARTF_USESTDHANDLES = 0x00000100;
    public const uint CREATE_NO_WINDOW = 0x08000000;
    public const uint BELOW_NORMAL_PRIORITY_CLASS = 0x00004000;
    public const uint CREATE_BREAKAWAY_FROM_JOB = 0x01000000;

    // CreateFileW
    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint FILE_SHARE_DELETE = 0x00000004;
    public const uint CREATE_NEW = 1;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    // OpenProcess (PROCESS_QUERY_LIMITED_INFORMATION steht in ProcessNetwork)
    public const uint PROCESS_TERMINATE = 0x00000001;
    public const uint SYNCHRONIZE = 0x00100000;

    // WaitForSingleObject
    public const uint WAIT_OBJECT_0 = 0x00000000;
    public const uint WAIT_TIMEOUT = 0x00000102;

    // UpdateProcThreadAttribute
    public const nuint PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;
    public const nuint PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x00020002;

    // CreatePseudoConsole (inc/conpty.h des NuGet-Pakets 1.25.260930003): nur bei der gebündelten ConPTY
    // (Global Constraints, „ConPTY“), passend zum Unicode11-Addon von xterm.js.
    public const uint PSEUDOCONSOLE_GLYPH_WIDTH_WCSWIDTH = 0x10;

    // GetExitCodeProcess
    public const uint STILL_ACTIVE = 259;

    // DuplicateHandle
    public const uint DUPLICATE_SAME_ACCESS = 0x00000002;

    // Fehlercodes (GetLastError)
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_FILE_EXISTS = 80;
    public const int ERROR_BROKEN_PIPE = 109;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int ERROR_NO_DATA = 232;
    public const int ERROR_DIRECTORY = 267;

    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CreatePipe(out SafeFileHandle hReadPipe, out SafeFileHandle hWritePipe,
        nint lpPipeAttributes, int nSize);

    /// <summary>Erst mit <c>lpAttributeList = 0</c> aufrufen (liefert false, ERROR_INSUFFICIENT_BUFFER und die
    /// Größe), dann mit eigenem Speicher dieser Größe.</summary>
    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool InitializeProcThreadAttributeList(nint lpAttributeList, int dwAttributeCount,
        int dwFlags, ref nuint lpSize);

    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UpdateProcThreadAttribute(nint lpAttributeList, uint dwFlags, nuint attribute,
        nint lpValue, nuint cbSize, nint lpPreviousValue, nint lpReturnSize);

    [LibraryImport(Dll)]
    public static partial void DeleteProcThreadAttributeList(nint lpAttributeList);

    [LibraryImport(Dll, EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CreateProcess(string? lpApplicationName, char* lpCommandLine,
        nint lpProcessAttributes, nint lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags, char* lpEnvironment, string? lpCurrentDirectory, ref StartupInfoEx lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseHandle(nint hObject);

    /// <summary>Öffnet oder legt eine Datei bzw. ein Gerät (z. B. <c>NUL</c>) an; ungültiger Griff bei einem Fehler
    /// (Code über GetLastError).</summary>
    [LibraryImport(Dll, EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        ref SecurityAttributes lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes,
        nint hTemplateFile);

    /// <summary>Wartet höchstens <paramref name="dwMilliseconds"/> auf das Ende des Prozesses (Recht SYNCHRONIZE).</summary>
    [LibraryImport(Dll, SetLastError = true)]
    public static partial uint WaitForSingleObject(SafeProcessHandle hHandle, uint dwMilliseconds);

    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetExitCodeProcess(SafeProcessHandle hProcess, out uint lpExitCode);

    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TerminateProcess(SafeProcessHandle hProcess, uint uExitCode);

    /// <summary>Pseudo-Handle des eigenen Prozesses (muss nicht geschlossen werden).</summary>
    [LibraryImport(Dll)]
    public static partial nint GetCurrentProcess();

    /// <summary>Kopie eines Handles im eigenen Prozess (mit <c>DUPLICATE_SAME_ACCESS</c>, nicht vererbbar).</summary>
    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DuplicateHandle(nint hSourceProcessHandle, SafeProcessHandle hSourceHandle,
        nint hTargetProcessHandle, out SafeWaitHandle lpTargetHandle, uint dwDesiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwOptions);

    /// <summary>Synchrones Lesen (ohne OVERLAPPED, wie die ConPTY es verlangt). Am Ende der Ausgabe: false mit
    /// ERROR_BROKEN_PIPE (oder true mit 0 Bytes).</summary>
    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReadFile(SafeFileHandle hFile, byte* lpBuffer, int nNumberOfBytesToRead,
        out int lpNumberOfBytesRead, nint lpOverlapped);

    /// <summary>Synchrones Schreiben; nach dem Ende der Pseudokonsole false mit ERROR_NO_DATA oder
    /// ERROR_BROKEN_PIPE.</summary>
    [LibraryImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WriteFile(SafeFileHandle hFile, byte* lpBuffer, int nNumberOfBytesToWrite,
        out int lpNumberOfBytesWritten, nint lpOverlapped);
}
