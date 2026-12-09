// NativeProcess.cs – Windows-Teil des Ersatzes tmux.exe: Teammate starten, prüfen, beenden; Eltern
// Zweck: Lauf B startet claude.exe ohne Shell in einem eigenen Konsolenfenster (CreateProcessW mit CREATE_NEW_CONSOLE
//        und CREATE_UNICODE_ENVIRONMENT, eigener Umgebungsblock, Arbeitsordner aus „cd“, keine geerbten Griffe – sonst
//        hielte claude.exe das stdout-Rohr dieses Aufrufs offen, und Claude wartete auf sein Ende). Gemerkt werden
//        Prozessnummer und Erstellungszeit (GetProcessTimes, FILETIME UTC); KillTree beendet nur, wenn beide passen und
//        das Abbild claude.exe heißt, dazu die Nachkommen (Toolhelp-Momentaufnahme, Kind nur mit Erstellungszeit nicht vor
//        der des Elternteils, sonst wäre die Nummer neu vergeben). Parent liefert Nummer und Abbild des Aufrufers
//        (Prüfpunkt 2 der Notiz), InJob, ob dieser Aufruf in einem Job-Objekt läuft (entscheidet, ob ein Teammate seinen
//        Aufrufer überleben kann).
// Stand: 2026-11-15
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Launch;

namespace TmuxProbe;

/// <summary>Ergebnis von <see cref="NativeProcess.KillTree"/>.</summary>
internal enum KillOutcome
{
    /// <summary>Prozess (und Nachkommen) beendet.</summary>
    Killed,
    /// <summary>Prozess war schon beendet.</summary>
    AlreadyExited,
    /// <summary>Nummer gehört jetzt einem anderen Prozess (Erstellungszeit oder Abbild passt nicht): nichts beendet.</summary>
    Mismatch,
    /// <summary>Kein Prozess mit dieser Nummer (oder nicht zu öffnen).</summary>
    NotFound,
}

internal static unsafe partial class NativeProcess
{
    private const uint CreateNewConsole = 0x10;
    private const uint CreateUnicodeEnvironment = 0x400;
    private const uint ProcessTerminate = 0x1;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x100000;
    private const uint Th32csSnapProcess = 0x2;
    private const uint WaitObject0 = 0;
    private const nint InvalidHandleValue = -1;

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

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoW
    {
        public int cb;
        public nint lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public nint lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    /// <summary>Startet <paramref name="program"/> in einem eigenen Konsolenfenster (Kopf der Datei). Rückgabe:
    /// Prozessnummer und Erstellungszeit; null mit <paramref name="error"/> (GetLastError), wenn der Start scheitert.</summary>
    internal static (int Pid, long Creation)? Start(string program, IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string> environment, string workingDirectory, string title, out int error)
    {
        error = 0;
        var line = (WindowsCommandLine.Build(program, arguments) + "\0").ToCharArray();
        var block = EnvironmentBlock(environment).ToCharArray();
        var titleChars = (title + "\0").ToCharArray();
        ProcessInformation pi = default;
        bool started;
        fixed (char* pLine = line)
        fixed (char* pEnv = block)
        fixed (char* pTitle = titleChars)
        {
            var si = new StartupInfoW { cb = sizeof(StartupInfoW), lpTitle = (nint)pTitle };
            started = CreateProcessW(program, pLine, 0, 0, false, CreateNewConsole | CreateUnicodeEnvironment, pEnv,
                workingDirectory, &si, &pi);
        }
        if (!started)
        {
            error = Marshal.GetLastPInvokeError();
            return null;
        }
        try
        {
            return GetProcessTimes(pi.hProcess, out var creation, out _, out _, out _)
                ? (pi.dwProcessId, creation)
                : (pi.dwProcessId, 0L);
        }
        finally
        {
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
    }

    /// <summary>Umgebungsblock für CreateProcessW: „Name=Wert\0“ je Eintrag, sortiert, am Ende ein weiteres \0.</summary>
    internal static string EnvironmentBlock(IReadOnlyDictionary<string, string> environment)
    {
        var sb = new StringBuilder();
        foreach (var name in environment.Keys.OrderBy(k => k.ToUpperInvariant(), StringComparer.Ordinal))
        {
            sb.Append(name).Append('=').Append(environment[name]).Append('\0');
        }
        if (sb.Length == 0) sb.Append('\0');
        sb.Append('\0');
        return sb.ToString();
    }

    /// <summary>Läuft <paramref name="pid"/> noch als derselbe Prozess (Erstellungszeit gleich)?</summary>
    internal static bool IsSameAndAlive(int pid, long creation)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, (uint)pid);
        if (h == 0) return false;
        try
        {
            return GetProcessTimes(h, out var c, out _, out _, out _) && c == creation && WaitForSingleObject(h, 0) != WaitObject0;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>Beendet <paramref name="pid"/> samt Nachkommen, nur wenn Erstellungszeit und Abbild (claude.exe) passen
    /// (Kopf der Datei). Rückgabe: Ergebnis und Zahl der beendeten Nachkommen.</summary>
    internal static (KillOutcome Outcome, int Descendants) KillTree(int pid, long creation)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation | ProcessTerminate | Synchronize, false, (uint)pid);
        if (h == 0) return (KillOutcome.NotFound, 0);
        try
        {
            if (!GetProcessTimes(h, out var c, out _, out _, out _) || c != creation) return (KillOutcome.Mismatch, 0);
            if (WaitForSingleObject(h, 0) == WaitObject0) return (KillOutcome.AlreadyExited, 0);
            if (!string.Equals(Path.GetFileName(ImagePath(h)), "claude.exe", StringComparison.OrdinalIgnoreCase))
                return (KillOutcome.Mismatch, 0);
            var descendants = Descendants(pid, creation);
            var killed = 0;
            for (var i = descendants.Count - 1; i >= 0; i--)
            {
                if (TerminateIfSame(descendants[i].Pid, descendants[i].Creation)) killed++;
            }
            TerminateProcess(h, 1);
            WaitForSingleObject(h, 500);
            return (KillOutcome.Killed, killed);
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>Nummer und Abbild des aufrufenden Prozesses; (0, null), wenn nicht zu ermitteln.</summary>
    internal static (int Pid, string? Image) Parent()
    {
        var self = (uint)Environment.ProcessId;
        foreach (var (pid, parent) in Snapshot())
        {
            if (pid != self) continue;
            var h = OpenProcess(ProcessQueryLimitedInformation, false, parent);
            if (h == 0) return ((int)parent, null);
            try
            {
                return ((int)parent, ImagePath(h));
            }
            finally
            {
                CloseHandle(h);
            }
        }
        return (0, null);
    }

    /// <summary>Läuft dieser Prozess in einem Job-Objekt? null, wenn die Abfrage scheitert.</summary>
    internal static bool? InJob()
        => IsProcessInJob(GetCurrentProcess(), 0, out var result) ? result != 0 : null;

    private static bool TerminateIfSame(int pid, long creation)
    {
        var h = OpenProcess(ProcessQueryLimitedInformation | ProcessTerminate, false, (uint)pid);
        if (h == 0) return false;
        try
        {
            return GetProcessTimes(h, out var c, out _, out _, out _) && c == creation && TerminateProcess(h, 1);
        }
        finally
        {
            CloseHandle(h);
        }
    }

    /// <summary>Nachkommen von <paramref name="pid"/> in Breitensuche (Eltern vor Kindern).</summary>
    private static List<(int Pid, long Creation)> Descendants(int pid, long creation)
    {
        var all = Snapshot();
        var result = new List<(int Pid, long Creation)>();
        var queue = new Queue<(int Pid, long Creation)>();
        queue.Enqueue((pid, creation));
        while (queue.Count > 0 && result.Count < 256)
        {
            var (parentPid, parentCreation) = queue.Dequeue();
            foreach (var (child, parent) in all)
            {
                if (parent != (uint)parentPid || child == (uint)parentPid) continue;
                var h = OpenProcess(ProcessQueryLimitedInformation, false, child);
                if (h == 0) continue;
                try
                {
                    if (!GetProcessTimes(h, out var c, out _, out _, out _) || c < parentCreation) continue;
                    if (result.Any(r => r.Pid == (int)child)) continue;
                    result.Add(((int)child, c));
                    queue.Enqueue(((int)child, c));
                }
                finally
                {
                    CloseHandle(h);
                }
            }
        }
        return result;
    }

    private static List<(uint Pid, uint Parent)> Snapshot()
    {
        var list = new List<(uint, uint)>();
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue || snapshot == 0) return list;
        try
        {
            ProcessEntry32W entry = default;
            entry.dwSize = (uint)sizeof(ProcessEntry32W);
            if (!Process32FirstW(snapshot, &entry)) return list;
            do
            {
                list.Add((entry.th32ProcessID, entry.th32ParentProcessID));
                entry.dwSize = (uint)sizeof(ProcessEntry32W);
            }
            while (Process32NextW(snapshot, &entry));
            return list;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    private static string? ImagePath(nint process)
    {
        var buffer = new char[32768];
        var size = (uint)buffer.Length;
        fixed (char* p = buffer)
        {
            return QueryFullProcessImageNameW(process, 0, p, &size) ? new string(p, 0, (int)size) : null;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(string lpApplicationName, char* lpCommandLine, nint lpProcessAttributes,
        nint lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles, uint dwCreationFlags,
        char* lpEnvironment, string lpCurrentDirectory, StartupInfoW* lpStartupInfo, ProcessInformation* lpProcessInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint hProcess, out long lpCreationTime, out long lpExitTime,
        out long lpKernelTime, out long lpUserTime);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(nint hProcess, uint uExitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessInJob(nint processHandle, nint jobHandle, out int result);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, char* lpExeName, uint* lpdwSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(nint hSnapshot, ProcessEntry32W* lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(nint hSnapshot, ProcessEntry32W* lppe);
}
