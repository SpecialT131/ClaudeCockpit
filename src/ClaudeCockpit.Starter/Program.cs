// Program.cs – Starter cockpit.exe
// Zweck: Startet ..\ClaudeCockpit.exe (relativ zu bin\) mit dem unveränderten Rest der eigenen Befehlszeile per
//        CreateProcessW – ohne Shell, ohne Warten; Umgebung und aktueller Ordner werden geerbt. Fehlt das Ziel oder
//        scheitert der Start, zeigt ein Meldungsfenster den Grund (Exit 1).
// Stand: 2026-11-09
using System.ComponentModel;
using System.Runtime.InteropServices;
using ClaudeCockpit.Starter;

string target = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "ClaudeCockpit.exe"));
if (!File.Exists(target))
{
    Native.Show($"Claude Cockpit wurde nicht gefunden: {target}");
    return 1;
}

string rest = StarterCommandLine.Rest(Marshal.PtrToStringUni(Native.GetCommandLineW()) ?? "");
string commandLine = "\"" + target + "\"" + (rest.Length > 0 ? " " + rest : " ");

var si = new Native.STARTUPINFOW { cb = Marshal.SizeOf<Native.STARTUPINFOW>() };
// CreateProcessW darf den Puffer der Befehlszeile verändern: veränderbare Kopie übergeben.
if (!Native.CreateProcessW(target, commandLine.ToCharArray().Append('\0').ToArray(), IntPtr.Zero, IntPtr.Zero, false, 0,
        IntPtr.Zero, null, ref si, out var pi))
{
    Native.Show("Claude Cockpit konnte nicht gestartet werden: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
    return 1;
}
Native.CloseHandle(pi.hProcess);
Native.CloseHandle(pi.hThread);
return 0;

internal static partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct STARTUPINFOW
    {
        public int cb; public IntPtr lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [LibraryImport("kernel32.dll")] internal static partial IntPtr GetCommandLineW();

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CreateProcessW(string lpApplicationName, char[] lpCommandLine, IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles, int dwCreationFlags,
        IntPtr lpEnvironment, string? lpCurrentDirectory, ref STARTUPINFOW lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    internal static void Show(string text) => MessageBoxW(IntPtr.Zero, text, "Claude Cockpit", 0x10);
}
