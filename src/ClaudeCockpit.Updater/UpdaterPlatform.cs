// UpdaterPlatform.cs – die Windows-Seite von cockpit-update.exe
// Zweck: Setzt IUpdateHelperPlatform um: Mutexe, Dateien, Prozesse, Uhr, MessageBox und Protokoll.
// Stand: 2026-12-17
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.Updater;

internal sealed partial class UpdaterPlatform : IUpdateHelperPlatform
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private readonly int _processId = Environment.ProcessId;

    public string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public string LogsFolder => Path.Combine(LocalAppData, "ClaudeCockpit", "logs");

    public UpdateProcessRef Self
    {
        get
        {
            try
            {
                using var me = Process.GetCurrentProcess();
                return new UpdateProcessRef(me.Id, new DateTimeOffset(me.StartTime.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds());
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException or ArgumentOutOfRangeException)
            {
                return new UpdateProcessRef(_processId, 0);
            }
        }
    }

    public DateTimeOffset Now => DateTimeOffset.Now;

    public IDisposable? TryHoldMutex(string name)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(true, name, out var createdNew);
            if (createdNew) return new Held(mutex);
            try
            {
                if (mutex.WaitOne(0)) return new Held(mutex);
            }
            catch (AbandonedMutexException)
            {
                return new Held(mutex); // der frühere Halter endete ohne Freigabe: der Mutex gehört jetzt uns
            }
            mutex.Dispose();
            return null;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException
                                      or ArgumentException or ObjectDisposedException)
        {
            mutex?.Dispose();
            return null;
        }
    }

    public bool MutexExists(string name)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // es gibt ihn, wir dürfen ihn nur nicht öffnen
        }
        catch (Exception e) when (e is IOException or ArgumentException or WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    public Stream? OpenShared(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public int? RunAndWait(string exe, IReadOnlyList<string> args, TimeSpan timeout)
    {
        using var process = Process.Start(Info(exe, args, null)) ?? throw new InvalidOperationException("Prozess nicht gestartet"); // de: Protokoll
        if (process.WaitForExit(timeout))
            return process.ExitCode;
        Log("Setup nach der Zeitgrenze nicht beendet, es wird nicht abgebrochen"); // de: Protokoll
        return null;
    }

    public UpdateProcessRef? Start(string exe, IReadOnlyList<string> args, string workingDirectory)
    {
        using var process = Process.Start(Info(exe, args, workingDirectory));
        if (process is null) return null;
        // Der Prozess lief an. Endet er sofort, wirft StartTime (Win32Exception/InvalidOperationException): das ist kein
        // gescheiterter Start, die Startzeit bleibt dann 0.
        long started;
        try
        {
            started = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero).ToUnixTimeMilliseconds();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            Log("Startzeit des gestarteten Prozesses nicht lesbar; der Start gilt trotzdem als gelungen"); // de: Protokoll
            started = 0;
        }
        return new UpdateProcessRef(process.Id, started);
    }

    public UpdateVersion? FileVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileMajorPart == 0 && info.FileMinorPart == 0 && info.FileBuildPart == 0) return null;
            return new UpdateVersion(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                      or FileNotFoundException)
        {
            return null;
        }
    }

    public bool StatusFileExists(string cockpitsDir, int pid)
    {
        try
        {
            return Directory.Exists(cockpitsDir)
                && Directory.EnumerateFiles(cockpitsDir, pid.ToString(CultureInfo.InvariantCulture) + "-*.json").Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public bool IsAlive(int pid, long startedMs) => CockpitStatusStore.IsAlive(pid, startedMs);

    public bool SendClose(long hwnd, int pid, bool central)
    {
        // wie CentralChannel.Send der App (gleiche registrierte Nachricht und Kodierung aus Core, hwnd gehört pid, PostMessage).
        try
        {
            if (hwnd == 0 || pid <= 0) return false;
            if (GetWindowThreadProcessId((nint)hwnd, out var owner) == 0 || owner != (uint)pid) return false;
            var message = RegisterWindowMessageW(CentralCommands.MessageName);
            if (message == 0) return false;
            var wParam = CentralCommands.Encode(central ? CentralCommand.CentralUpdateClose : CentralCommand.UpdateClose);
            _ = AllowSetForegroundWindow((uint)pid);
            return PostMessageW((nint)hwnd, message, wParam, 0) != 0;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    public void Sleep(TimeSpan span) => Thread.Sleep(span);

    public void DeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    public void ShowMessage(string text, bool isError)
    {
        try { MessageBoxW(IntPtr.Zero, text, "Claude Cockpit", isError ? 0x10u : 0x40u); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException) { }
    }

    public void Log(string line)
    {
        try
        {
            var now = DateTime.Now;
            var text = string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss.fff} [{_processId}] INFO {line}\r\n");
            var path = Path.Combine(LogsFolder, LogFiles.UpdateFileName(DateOnly.FromDateTime(now)));
            if (OperatingSystem.IsWindows()) LogFileAppender.TryAppend(path, Utf8.GetBytes(text)); // wirft nie
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or EncoderFallbackException) { }
    }

    private static ProcessStartInfo Info(string exe, IReadOnlyList<string> args, string? workingDirectory)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        if (workingDirectory is not null) info.WorkingDirectory = workingDirectory;
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string lpString);

    [LibraryImport("user32.dll")]
    private static partial int PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [LibraryImport("user32.dll")]
    private static partial int AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    /// <summary>Hält den Mutex bis <c>Dispose</c>; Freigabe auf demselben Thread, schlägt sie fehl, bleibt nur das Schließen.</summary>
    private sealed class Held(Mutex mutex) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;   // idempotent: ein zweiter Aufruf berührt das freigegebene Handle nicht
            try { mutex.ReleaseMutex(); }
            catch (ApplicationException) { } // nicht der Besitzer-Thread: das Schließen gibt ihn beim Prozessende frei
            mutex.Dispose();
        }
    }
}
