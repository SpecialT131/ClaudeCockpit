// ShellProcess.cs – Windows-Teil des Weiterleiters: Abbild des Elternprozesses und der Nutzerbefehl in einem Job-Objekt
// Zweck: ParentImagePath liefert die Shell, aus der Claude den Weiterleiter aufrief (Toolhelp-Momentaufnahme für die
//        Elternnummer, dann QueryFullProcessImageNameW); unter Git Bash ist das „…\Git\usr\bin\bash.exe“.
//        Run startet die Shell mit der Befehlszeile angehalten (CREATE_SUSPENDED), hängt sie an ein Job-Objekt mit
//        JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE und lässt sie dann laufen: Wird der Weiterleiter beendet (Claude bricht eine
//        laufende Statuszeile ab, statusline-Doku), schließt Windows den Griff des Jobs und beendet den Befehl samt
//        seinen Kindern mit. Endet der Befehl normal, nimmt Run die Regel vor dem Schließen zurück: Was er im Hintergrund
//        gestartet hat, läuft weiter wie ohne Cockpit.
//        stdin des Kindes ist ein eigenes Rohr mit Claudes Eingabe (ein Hintergrund-Thread schreibt sie und schließt es;
//        das Schreib-Ende ist nicht vererbbar, sonst sähe das Kind nie das Ende); stdout und stderr sind vererbbare Kopien
//        der eigenen (byte-genau, Kopf von Program.cs). Arbeitsordner und Umgebung erbt das Kind.
// Stand: 2026-11-10
using System.Runtime.InteropServices;

namespace ClaudeCockpit.StatusLine;

internal static unsafe partial class ShellProcess
{
    private const uint Th32csSnapProcess = 0x2;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;
    private const uint HandleFlagInherit = 0x1;
    private const uint DuplicateSameAccess = 0x2;
    private const int StartfUseStdHandles = 0x100;
    private const uint CreateSuspended = 0x4;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint Infinite = 0xFFFFFFFF;
    private const nint InvalidHandleValue = -1;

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

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int nLength;
        public nint lpSecurityDescriptor;
        public int bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformationData
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    /// <summary>Voller Pfad des Elternprozesses; null, wenn er nicht zu finden oder nicht zu öffnen ist.</summary>
    internal static string? ParentImagePath()
    {
        var parent = ParentProcessId((uint)Environment.ProcessId);
        if (parent == 0) return null;
        var process = OpenProcess(ProcessQueryLimitedInformation, false, parent);
        if (process == 0) return null;
        try
        {
            var buffer = new char[32768];
            var size = (uint)buffer.Length;
            fixed (char* p = buffer)
            {
                return QueryFullProcessImageNameW(process, 0, p, &size) ? new string(p, 0, (int)size) : null;
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static uint ParentProcessId(uint self)
    {
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == InvalidHandleValue || snapshot == 0) return 0;
        try
        {
            ProcessEntry32W entry = default;
            entry.dwSize = (uint)sizeof(ProcessEntry32W);
            if (!Process32FirstW(snapshot, &entry)) return 0;
            do
            {
                if (entry.th32ProcessID == self) return entry.th32ParentProcessID;
                entry.dwSize = (uint)sizeof(ProcessEntry32W);
            }
            while (Process32NextW(snapshot, &entry));
            return 0;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    /// <summary>Startet <paramref name="fileName"/> mit <paramref name="commandLine"/> (Kopf der Datei), gibt ihm
    /// <paramref name="input"/> auf stdin und wartet auf sein Ende. Rückgabe: sein Exit-Code; 1 mit einer Zeile auf
    /// stderr, wenn er nicht startet.</summary>
    internal static int Run(string fileName, string commandLine, byte[] input)
    {
        var job = CreateKillOnCloseJob();
        nint stdinRead = 0, stdinWrite = 0, stdout = 0, stderr = 0;
        ProcessInformation pi = default;
        try
        {
            var sa = new SecurityAttributes { nLength = sizeof(SecurityAttributes), bInheritHandle = 1 };
            if (!CreatePipe(&stdinRead, &stdinWrite, &sa, 0)) return Failed(fileName, Marshal.GetLastPInvokeError());
            SetHandleInformation(stdinWrite, HandleFlagInherit, 0);
            stdout = DuplicateInheritable(GetStdHandle(StdOutputHandle));
            stderr = DuplicateInheritable(GetStdHandle(StdErrorHandle));
            var si = new StartupInfoW
            {
                cb = sizeof(StartupInfoW), dwFlags = StartfUseStdHandles,
                hStdInput = stdinRead, hStdOutput = stdout, hStdError = stderr,
            };
            // CreateProcessW darf den Puffer der Befehlszeile verändern: veränderbare Kopie mit Abschluss-Null.
            var line = (commandLine + "\0").ToCharArray();
            bool started;
            fixed (char* pLine = line)
            {
                started = CreateProcessW(fileName, pLine, 0, 0, true, CreateSuspended, 0, null, &si, &pi);
            }
            if (!started) return Failed(fileName, Marshal.GetLastPInvokeError());
            if (job != 0) AssignProcessToJobObject(job, pi.hProcess);   // scheitert es, läuft der Befehl ohne Job
            ResumeThread(pi.hThread);
        }
        finally
        {
            // Die Enden des Kindes gehören jetzt ihm; eigene Kopien zu, sonst hielte der Weiterleiter Claudes Rohr offen.
            Close(stdinRead);
            Close(stdout);
            Close(stderr);
            Close(pi.hThread);
            if (pi.hProcess == 0)
            {
                Close(stdinWrite);
                Close(job);
            }
        }

        var writeEnd = stdinWrite;
        if (input.Length == 0) Close(writeEnd);
        else new Thread(() => WriteAndClose(writeEnd, input)) { IsBackground = true, Name = "stdin" }.Start();

        WaitForSingleObject(pi.hProcess, Infinite);
        var exitCode = GetExitCodeProcess(pi.hProcess, out var code) ? unchecked((int)code) : 1;
        CloseHandle(pi.hProcess);
        ReleaseJob(job);
        return exitCode;
    }

    private static int Failed(string fileName, int error)
    {
        try { Console.Error.WriteLine($"cockpit-statusline: Shell nicht gestartet: {fileName} (Fehler {error})"); }
        catch (IOException) { }
        return 1;
    }

    private static nint CreateKillOnCloseJob()
    {
        var job = CreateJobObjectW(0, 0);
        if (job == 0) return 0;
        var info = default(JobObjectExtendedLimitInformationData);
        info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
        if (SetInformationJobObject(job, JobObjectExtendedLimitInformation, &info, (uint)sizeof(JobObjectExtendedLimitInformationData)))
            return job;
        CloseHandle(job);
        return 0;
    }

    /// <summary>Nach einem normalen Ende: Regel „beenden beim Schließen“ zurücknehmen, dann schließen (Kopf der Datei).</summary>
    private static void ReleaseJob(nint job)
    {
        if (job == 0) return;
        var info = default(JobObjectExtendedLimitInformationData);
        SetInformationJobObject(job, JobObjectExtendedLimitInformation, &info, (uint)sizeof(JobObjectExtendedLimitInformationData));
        CloseHandle(job);
    }

    private static nint DuplicateInheritable(nint handle)
    {
        if (handle == 0 || handle == InvalidHandleValue) return 0;
        var self = GetCurrentProcess();
        nint copy;
        return DuplicateHandle(self, handle, self, &copy, 0, true, DuplicateSameAccess) ? copy : 0;
    }

    private static void WriteAndClose(nint handle, byte[] data)
    {
        try
        {
            fixed (byte* p = data)
            {
                var offset = 0;
                while (offset < data.Length)
                {
                    uint written;
                    // Liest das Kind stdin nicht und endet, scheitert WriteFile (Rohr geschlossen): dann ist nichts zu tun.
                    if (!WriteFile(handle, p + offset, (uint)(data.Length - offset), &written, 0) || written == 0) break;
                    offset += (int)written;
                }
            }
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static void Close(nint handle)
    {
        if (handle != 0 && handle != InvalidHandleValue) CloseHandle(handle);
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32FirstW(nint hSnapshot, ProcessEntry32W* lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool Process32NextW(nint hSnapshot, ProcessEntry32W* lppe);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, char* lpExeName, uint* lpdwSize);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int nStdHandle);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateHandle(nint hSourceProcessHandle, nint hSourceHandle, nint hTargetProcessHandle,
        nint* lpTargetHandle, uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwOptions);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreatePipe(nint* hReadPipe, nint* hWritePipe, SecurityAttributes* lpPipeAttributes, uint nSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint hObject, uint dwMask, uint dwFlags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateJobObjectW(nint lpJobAttributes, nint lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint hJob, int jobObjectInfoClass, void* lpJobObjectInfo, uint cbJobObjectInfoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessW(string lpApplicationName, char* lpCommandLine, nint lpProcessAttributes,
        nint lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles, uint dwCreationFlags,
        nint lpEnvironment, string? lpCurrentDirectory, StartupInfoW* lpStartupInfo, ProcessInformation* lpProcessInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint ResumeThread(nint hThread);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(nint hProcess, out uint lpExitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(nint hFile, byte* lpBuffer, uint nNumberOfBytesToWrite, uint* lpNumberOfBytesWritten, nint lpOverlapped);
}
