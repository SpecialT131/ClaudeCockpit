// DetachedProcess.cs – Start eines Laufs ohne Terminal und ohne Fenster; Lebendprüfung und Beenden samt Kindprozessen
// Stand: 2026-11-17
using System.ComponentModel;
using System.Runtime.InteropServices;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Pty.Native;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Pty;

/// <summary>
/// Ein gestarteter Lauf (<see cref="DetachedProcess.Start"/>). Hält den Griff des Prozesses: Bis <see cref="Dispose"/>
/// vergibt Windows seine Nummer nicht neu. <see cref="Dispose"/> beendet den Prozess nicht.
/// </summary>
public sealed class DetachedRun : IDisposable
{
    private readonly SafeProcessHandle _process;

    internal DetachedRun(SafeProcessHandle process, int pid, long createdUtcTicks, bool breakawayDenied)
    {
        _process = process;
        Pid = pid;
        CreatedUtcTicks = createdUtcTicks;
        BreakawayDenied = breakawayDenied;
    }

    public int Pid { get; }

    /// <summary>Startzeit in UTC-Ticks (<see cref="DateTime.Ticks"/>), aus dem Griff gelesen.</summary>
    public long CreatedUtcTicks { get; }

    /// <summary>true, wenn ein Job den Austritt verweigerte und der Lauf ohne <c>CREATE_BREAKAWAY_FROM_JOB</c> lief
    /// (für das Protokoll des Ausführers).</summary>
    public bool BreakawayDenied { get; }

    /// <exception cref="ObjectDisposedException">nach <see cref="Dispose"/>.</exception>
    public bool HasExited
    {
        get
        {
            ObjectDisposedException.ThrowIf(_process.IsClosed, this);
            return Kernel32.WaitForSingleObject(_process, 0) switch
            {
                Kernel32.WAIT_OBJECT_0 => true,
                Kernel32.WAIT_TIMEOUT => false,
                _ => throw new Win32Exception(Marshal.GetLastPInvokeError()),
            };
        }
    }

    /// <summary>Exit-Code nach dem Ende, sonst null.</summary>
    /// <exception cref="ObjectDisposedException">nach <see cref="Dispose"/>.</exception>
    public int? ExitCode
    {
        get
        {
            if (!HasExited) return null;
            if (!Kernel32.GetExitCodeProcess(_process, out var code))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            return unchecked((int)code);
        }
    }

    /// <summary>Gibt nur den Griff frei; der Prozess läuft weiter. Mehrfach aufrufbar.</summary>
    public void Dispose() => _process.Dispose();
}

public static class DetachedProcess
{
    private const string NulDevice = @"\\.\NUL";
    private const uint TerminatedExitCode = 1;
    private const uint BaseFlags = Kernel32.EXTENDED_STARTUPINFO_PRESENT | Kernel32.CREATE_UNICODE_ENVIRONMENT
        | Kernel32.CREATE_NO_WINDOW | Kernel32.BELOW_NORMAL_PRIORITY_CLASS;
    private const uint ShareAll = Kernel32.FILE_SHARE_READ | Kernel32.FILE_SHARE_WRITE | Kernel32.FILE_SHARE_DELETE;
    private const uint QueryAccess = ProcessNetwork.ProcessQueryLimitedInformation;
    private const uint TerminateAccess = Kernel32.PROCESS_TERMINATE | ProcessNetwork.ProcessQueryLimitedInformation;
    private const long StartTolerance = TimeSpan.TicksPerSecond;
    private const uint RootExitWaitMs = 1000;

    /// <summary>Startet <paramref name="executable"/> ohne Terminal und ohne Fenster (Regeln im Kopf der Datei).</summary>
    /// <exception cref="ArgumentException">ein Pfad nicht voll qualifiziert, Programm ohne .exe, leere Angaben.</exception>
    /// <exception cref="Win32Exception">Datei, Attributliste oder CreateProcessW scheitert (Code in
    /// <see cref="Win32Exception.NativeErrorCode"/>).</exception>
    public static unsafe DetachedRun Start(string executable, string commandLine, string workingDirectory,
        IReadOnlyDictionary<string, string> environment, string stdoutPath, string stderrPath)
    {
        RequireFullPath(executable, nameof(executable));
        if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Nur ein Programm mit der Endung .exe.", nameof(executable));
        ArgumentException.ThrowIfNullOrEmpty(commandLine);
        RequireFullPath(workingDirectory, nameof(workingDirectory));
        ArgumentNullException.ThrowIfNull(environment);
        RequireFullPath(stdoutPath, nameof(stdoutPath));
        RequireFullPath(stderrPath, nameof(stderrPath));

        // Endet schon auf "\0\0"; wird angeheftet als char* übergeben (CreateProcessW ändert ihn nicht).
        var environmentBlock = ChildEnvironment.ToBlock(environment);
        var inherit = new SecurityAttributes { nLength = sizeof(SecurityAttributes), bInheritHandle = 1 };
        // Die Liste der vererbten Griffe muss bis DeleteProcThreadAttributeList bestehen.
        var handles = stackalloc nint[3];
        SafeFileHandle? input = null, output = null, error = null;
        nint attributeList = 0;
        var attributesInitialized = false;
        try
        {
            input = OpenFile(NulDevice, Kernel32.GENERIC_READ, Kernel32.FILE_SHARE_READ | Kernel32.FILE_SHARE_WRITE,
                Kernel32.OPEN_EXISTING, ref inherit);
            output = OpenFile(stdoutPath, Kernel32.GENERIC_WRITE, ShareAll, Kernel32.CREATE_NEW, ref inherit);
            error = OpenFile(stderrPath, Kernel32.GENERIC_WRITE, ShareAll, Kernel32.CREATE_NEW, ref inherit);
            handles[0] = input.DangerousGetHandle();
            handles[1] = output.DangerousGetHandle();
            handles[2] = error.DangerousGetHandle();

            nuint size = 0;
            if (!Kernel32.InitializeProcThreadAttributeList(0, 1, 0, ref size)
                && Marshal.GetLastPInvokeError() is var sizeError and not Kernel32.ERROR_INSUFFICIENT_BUFFER)
                throw new Win32Exception(sizeError);
            attributeList = Marshal.AllocHGlobal((nint)size);
            if (!Kernel32.InitializeProcThreadAttributeList(attributeList, 1, 0, ref size))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            attributesInitialized = true;
            if (!Kernel32.UpdateProcThreadAttribute(attributeList, 0, Kernel32.PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                    (nint)handles, (nuint)(3 * sizeof(nint)), 0, 0))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            var startup = default(StartupInfoEx);
            startup.StartupInfo.cb = sizeof(StartupInfoEx);
            startup.StartupInfo.dwFlags = Kernel32.STARTF_USESTDHANDLES;
            startup.StartupInfo.hStdInput = handles[0];
            startup.StartupInfo.hStdOutput = handles[1];
            startup.StartupInfo.hStdError = handles[2];
            startup.lpAttributeList = attributeList;

            var breakawayDenied = false;
            if (!TryCreate(executable, commandLine, environmentBlock, workingDirectory, ref startup,
                    BaseFlags | Kernel32.CREATE_BREAKAWAY_FROM_JOB, out var process, out var code))
            {
                if (code != Kernel32.ERROR_ACCESS_DENIED) throw new Win32Exception(code);
                breakawayDenied = true;
                if (!TryCreate(executable, commandLine, environmentBlock, workingDirectory, ref startup, BaseFlags,
                        out process, out code))
                    throw new Win32Exception(code);
            }

            Kernel32.CloseHandle(process.hThread);
            var handle = new SafeProcessHandle(process.hProcess, ownsHandle: true);
            if (ProcessNetwork.CreatedUtcTicks(handle) is not { } created)
            {
                Kernel32.TerminateProcess(handle, TerminatedExitCode);
                handle.Dispose();
                throw new Win32Exception("Die Startzeit des Laufs ließ sich nicht lesen; der Lauf ist beendet.");
            }
            return new DetachedRun(handle, process.dwProcessId, created, breakawayDenied);
        }
        finally
        {
            // Der Lauf hat eigene Kopien; unsere schließen (auch im Fehlerfall).
            input?.Dispose();
            output?.Dispose();
            error?.Dispose();
            if (attributesInitialized)
                Kernel32.DeleteProcThreadAttributeList(attributeList);
            if (attributeList != 0)
                Marshal.FreeHGlobal(attributeList);
        }
    }

    /// <summary>Läuft der Prozess <paramref name="pid"/> mit dieser Startzeit (± 1 s) noch? Wirft nie.</summary>
    public static bool IsAlive(int pid, long createdUtcTicks)
    {
        if (pid <= 0 || createdUtcTicks <= 0) return false;
        using var handle = ProcessNetwork.Open(pid, QueryAccess | Kernel32.SYNCHRONIZE);
        return handle is not null && ProcessNetwork.CreatedUtcTicks(handle) is { } actual
            && IsNear(actual, createdUtcTicks) && IsRunning(handle);
    }

    /// <summary>
    /// Beendet den Prozess <paramref name="pid"/> samt seinen Nachkommen, nur wenn seine Startzeit ± 1 s passt
    /// (Regeln im Kopf der Datei). true, wenn die Wurzel passte und danach beendet ist. Wirft nie; blockiert bis ≈ 1 s.
    /// </summary>
    public static bool KillTree(int pid, long createdUtcTicks)
    {
        if (pid <= 0 || createdUtcTicks <= 0 || pid == Environment.ProcessId) return false;
        try
        {
            using var root = ProcessNetwork.Open(pid, TerminateAccess | Kernel32.SYNCHRONIZE);
            if (root is null) return false;
            if (ProcessNetwork.CreatedUtcTicks(root) is not { } rootTicks || !IsNear(rootTicks, createdUtcTicks))
                return false;

            TerminateDescendants(pid, rootTicks);
            var ended = Kernel32.TerminateProcess(root, TerminatedExitCode) || !IsRunning(root);
            Kernel32.WaitForSingleObject(root, RootExitWaitMs);
            TerminateDescendants(pid, rootTicks);   // Nachzügler
            return ended;
        }
        catch (Exception)
        {
            return false;   // z. B. eine fehlende DLL; nie eine Ausnahme an den Ausführer
        }
    }

    /// <summary>Ein Durchgang über die Nachkommen in zwei Schritten (Kopf der Datei).</summary>
    private static void TerminateDescendants(int rootPid, long rootTicks)
    {
        var pinned = new Dictionary<int, (SafeProcessHandle Handle, long Ticks)>();
        try
        {
            // (1) Kandidaten nach der Regel; jeden befragten Prozess anheften und seine Startzeit über den Griff lesen.
            var candidates = ProcessTreeRules.Descendants(rootPid, ProcessNetwork.ReadParents(), pid =>
            {
                if (pid == rootPid) return rootTicks;
                if (pinned.TryGetValue(pid, out var known)) return known.Ticks;   // höchstens ein Griff je Nummer
                var handle = ProcessNetwork.Open(pid, QueryAccess);
                if (handle is null) return null;
                if (ProcessNetwork.CreatedUtcTicks(handle) is not { } ticks)
                {
                    handle.Dispose();
                    return null;
                }
                pinned[pid] = (handle, ticks);
                return ticks;
            });
            if (candidates.Count == 0) return;

            // (2) Nach dem Anheften: Der Eintrag einer angehefteten Nummer gehört zu genau diesem Prozess.
            var confirmed = ProcessTreeRules.Descendants(rootPid, ProcessNetwork.ReadParents(),
                pid => pid == rootPid ? rootTicks : pinned.TryGetValue(pid, out var p) ? p.Ticks : null);

            foreach (var pid in confirmed)
            {
                if (pid == Environment.ProcessId) continue;
                // Die Nummer ist angeheftet: Dieser Griff gehört zu demselben Prozess; trotzdem vor dem Beenden prüfen.
                using var target = ProcessNetwork.Open(pid, TerminateAccess);
                if (target is null) continue;
                if (ProcessNetwork.CreatedUtcTicks(target) != pinned[pid].Ticks) continue;
                Kernel32.TerminateProcess(target, TerminatedExitCode);
            }
        }
        finally
        {
            foreach (var (handle, _) in pinned.Values)
                handle.Dispose();
        }
    }

    private static unsafe bool TryCreate(string executable, string commandLine, string environmentBlock,
        string workingDirectory, ref StartupInfoEx startup, uint flags, out ProcessInformation process, out int error)
    {
        // CreateProcessW darf lpCommandLine ändern: eigener Puffer mit '\0' am Ende, je Versuch neu.
        var line = new char[commandLine.Length + 1];
        commandLine.CopyTo(line);
        bool created;
        fixed (char* linePointer = line)
        fixed (char* environmentPointer = environmentBlock)
        {
            created = Kernel32.CreateProcess(executable, linePointer, 0, 0, bInheritHandles: true, flags,
                environmentPointer, workingDirectory, ref startup, out process);
        }
        error = created ? 0 : Marshal.GetLastPInvokeError();
        return created;
    }

    private static SafeFileHandle OpenFile(string path, uint access, uint share, uint disposition,
        ref SecurityAttributes inherit)
    {
        var handle = Kernel32.CreateFile(path, access, share, ref inherit, disposition, Kernel32.FILE_ATTRIBUTE_NORMAL, 0);
        if (!handle.IsInvalid) return handle;
        var code = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(code);
    }

    private static void RequireFullPath(string path, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(path, name);
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("Nur ein voll qualifizierter Pfad.", name);
    }

    /// <summary>Beide Werte ≥ 0 (vom Aufrufer geprüft bzw. aus GetProcessTimes): kein Überlauf.</summary>
    private static bool IsNear(long actual, long expected) =>
        (actual > expected ? actual - expected : expected - actual) <= StartTolerance;

    private static bool IsRunning(SafeProcessHandle handle) =>
        Kernel32.WaitForSingleObject(handle, 0) == Kernel32.WAIT_TIMEOUT;
}
