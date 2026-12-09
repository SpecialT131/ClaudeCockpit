// PtySession.cs – ein Prozess in einer Pseudokonsole: starten, lesen, schreiben, Größe ändern, Ende erkennen, schließen
// Stand: 2026-10-20
using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Pty.Native;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.Pty;

public sealed class PtySession : IAsyncDisposable
{
    private const int ReadBufferSize = 64 * 1024;
    private const int StackWriteLimit = 1024;

    /// <summary>So lange darf EOF nach dem Prozessende ausbleiben, bevor der Rückfall ClosePseudoConsole aufruft.</summary>
    private static readonly TimeSpan EndOfOutputGrace = TimeSpan.FromSeconds(3);

    private readonly ConPtyApi _api;
    private readonly nint _pseudoConsole;
    private readonly SafeFileHandle _input;   // Schreibende der Eingabe-Pipe
    private readonly SafeFileHandle _output;  // Leseende der Ausgabe-Pipe
    private readonly SafeProcessHandle _process;
    private readonly bool _consoleReleased;
    private readonly Lock _consoleLock = new();
    private readonly Lock _writeLock = new();
    private readonly TaskCompletionSource _processExit = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _closeRequested;            // nur unter _consoleLock
    private volatile bool _ended;
    private volatile bool _wasTerminated;
    private volatile WaitHandle? _processWait;
    private volatile RegisteredWaitHandle? _registeredWait;
    private int _running;
    private int _disposed;
    private int _processExited;
    private int _endOfOutput;
    private int _exitedRaised;
    private int _finished;
    private int _handlesReleased;
    private int _closeCount;
    private int _exitCode = -1;

    private PtySession(ConPtyApi api, nint pseudoConsole, SafeFileHandle input, SafeFileHandle output,
        SafeProcessHandle process, int processId, bool consoleReleased)
    {
        _api = api;
        _pseudoConsole = pseudoConsole;
        _input = input;
        _output = output;
        _process = process;
        ProcessId = processId;
        _consoleReleased = consoleReleased;
    }

    /// <summary>Ausgabe der Pseudokonsole, auf dem Lese-Thread; der Puffer gilt nur während des Aufrufs.</summary>
    public event Action<ReadOnlyMemory<byte>>? Output;

    /// <summary>Genau einmal mit dem Exit-Code, wenn der Prozess beendet ist und das Lesen EOF erreicht hat.</summary>
    public event Action<int>? Exited;

    public int ProcessId { get; }

    public ConPtyVariant Variant => _api.Variant;

    /// <summary>true, wenn CloseAsync oder DisposeAsync den Prozess nach Ablauf der Wartezeit mit TerminateProcess
    /// beenden musste (Exit-Code 1); die App vermerkt das im Log. Gültig erst nach dem Ende von CloseAsync bzw. nach
    /// DisposeAsync; im Exited-Handler kann es noch false sein (Exited kann vor der Rückkehr von TerminateProcess
    /// kommen).</summary>
    public bool WasTerminated => _wasTerminated;

    /// <summary>Für Tests: wie oft ClosePseudoConsole angestoßen wurde (Vertrag: höchstens einmal je Sitzung).</summary>
    internal int ClosePseudoConsoleCount => Volatile.Read(ref _closeCount);

    /// <summary>Legt Pseudokonsole und Prozess an und gibt die Pseudokonsole frei (Release). Liest und wartet noch
    /// nicht (das beginnt mit <see cref="Run"/>).</summary>
    /// <exception cref="Win32Exception">CreatePipe, die Attributliste oder CreateProcessW scheitert, z. B. 267
    /// (ERROR_DIRECTORY, Arbeitsordner fehlt) oder 5 (ERROR_ACCESS_DENIED).</exception>
    /// <exception cref="COMException">CreatePseudoConsole liefert ein Fehler-HRESULT.</exception>
    public static unsafe PtySession Start(PtyStartInfo info, ConPtyApi api)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentException.ThrowIfNullOrEmpty(info.CommandLine);
        ArgumentException.ThrowIfNullOrEmpty(info.WorkingDirectory);
        ArgumentNullException.ThrowIfNull(info.Environment);
        ArgumentOutOfRangeException.ThrowIfLessThan(info.Cols, (short)1);
        ArgumentOutOfRangeException.ThrowIfLessThan(info.Rows, (short)1);

        // CreateProcessW darf lpCommandLine ändern: eigener Puffer mit '\0' am Ende.
        var commandLine = new char[info.CommandLine.Length + 1];
        info.CommandLine.CopyTo(commandLine);
        // Endet schon auf "\0\0"; wird angeheftet als char* übergeben, ohne Marshalling.
        var environment = ChildEnvironment.ToBlock(info.Environment);

        SafeFileHandle? inputRead = null, inputWrite = null, outputRead = null, outputWrite = null;
        nint pseudoConsole = 0;
        nint attributeList = 0;
        var attributesInitialized = false;
        try
        {
            if (!Kernel32.CreatePipe(out inputRead, out inputWrite, 0, 0))
                throw LastError();
            if (!Kernel32.CreatePipe(out outputRead, out outputWrite, 0, 0))
                throw LastError();

            var hr = api.CreatePseudoConsole(info.Cols, info.Rows, inputRead, outputWrite, out pseudoConsole);
            // Die ConPTY hält eigene Kopien ihrer Enden. Unsere Kopien schließen, sonst kommt nie EOF.
            inputRead.Dispose();
            outputWrite.Dispose();
            if (hr != 0)
            {
                pseudoConsole = 0;
                throw new COMException($"CreatePseudoConsole ist gescheitert (HRESULT 0x{hr:X8}).", hr);
            }

            nuint size = 0;
            if (!Kernel32.InitializeProcThreadAttributeList(0, 1, 0, ref size)
                && Marshal.GetLastPInvokeError() is var sizeError and not Kernel32.ERROR_INSUFFICIENT_BUFFER)
                throw new Win32Exception(sizeError);
            attributeList = Marshal.AllocHGlobal((nint)size);
            if (!Kernel32.InitializeProcThreadAttributeList(attributeList, 1, 0, ref size))
                throw LastError();
            attributesInitialized = true;
            // lpValue ist hPC selbst, nicht seine Adresse (Microsoft Learn, „Creating a Pseudoconsole session“).
            if (!Kernel32.UpdateProcThreadAttribute(attributeList, 0, Kernel32.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
                    pseudoConsole, (nuint)sizeof(nint), 0, 0))
                throw LastError();

            var startup = default(StartupInfoEx);
            startup.StartupInfo.cb = sizeof(StartupInfoEx);
            startup.StartupInfo.dwFlags = Kernel32.STARTF_USESTDHANDLES; // hStdInput/-Output/-Error bleiben 0
            startup.lpAttributeList = attributeList;

            ProcessInformation process;
            bool created;
            fixed (char* commandLinePointer = commandLine)
            fixed (char* environmentPointer = environment)
            {
                created = Kernel32.CreateProcess(null, commandLinePointer, 0, 0, bInheritHandles: false,
                    Kernel32.EXTENDED_STARTUPINFO_PRESENT | Kernel32.CREATE_UNICODE_ENVIRONMENT, environmentPointer,
                    info.WorkingDirectory, ref startup, out process);
            }
            if (!created)
                throw LastError();

            Kernel32.CloseHandle(process.hThread);
            var processHandle = new SafeProcessHandle(process.hProcess, ownsHandle: true);
            // Direkt nach CreateProcessW: Die Pseudokonsole endet dann mit dem letzten Client, das Lesen sieht EOF.
            var released = api.HasRelease && api.ReleasePseudoConsole(pseudoConsole) == 0;
            return new PtySession(api, pseudoConsole, inputWrite, outputRead, processHandle, process.dwProcessId,
                released);
        }
        catch
        {
            // Niemand liest: erst die eigenen Enden schließen (die ConPTY bekommt beim Schreiben sofort einen Fehler,
            // statt an einer vollen Pipe zu hängen), dann ClosePseudoConsole im Hintergrund, ohne darauf zu warten.
            inputRead?.Dispose();
            outputWrite?.Dispose();
            inputWrite?.Dispose();
            outputRead?.Dispose();
            if (pseudoConsole != 0)
                CloseInBackground(api, pseudoConsole);
            throw;
        }
        finally
        {
            if (attributesInitialized)
                Kernel32.DeleteProcThreadAttributeList(attributeList);
            if (attributeList != 0)
                Marshal.FreeHGlobal(attributeList);
        }
    }

    /// <summary>Startet den Lese-Thread und das Warten auf das Prozessende. Mehrfacher Aufruf: wirkungslos.</summary>
    /// <exception cref="ObjectDisposedException">nach <see cref="DisposeAsync"/>.</exception>
    /// <exception cref="Win32Exception">DuplicateHandle für das Warten scheitert (dann läuft nichts).</exception>
    public void Run()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        StartReading();
    }

    private void StartReading()
    {
        if (Volatile.Read(ref _running) != 0)
            return;

        // Eigene Kopie des Prozess-Handles für den Threadpool (Kopfkommentar von Kernel32).
        var self = Kernel32.GetCurrentProcess();
        if (!Kernel32.DuplicateHandle(self, _process, self, out var waitHandle, 0, bInheritHandle: false,
                Kernel32.DUPLICATE_SAME_ACCESS))
        {
            var error = LastError();
            waitHandle.Dispose();
            throw error;
        }
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            waitHandle.Dispose();
            return;
        }

        _processWait = new ProcessWaitHandle(waitHandle);
        new Thread(ReadLoop) { IsBackground = true, Name = "PtySession: Lesen" }.Start();
        _registeredWait = ThreadPool.RegisterWaitForSingleObject(_processWait, OnProcessExited, null,
            Timeout.Infinite, executeOnlyOnce: true);
    }

    /// <summary>Schreibt Bytes in die Eingabe der Pseudokonsole (thread-sicher; blockiert bei voller Pipe).</summary>
    public unsafe void Write(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || _ended)
            return;
        lock (_writeLock)
        {
            fixed (byte* start = data)
            {
                var offset = 0;
                while (offset < data.Length && !_ended)
                {
                    bool written;
                    int count;
                    try
                    {
                        written = Kernel32.WriteFile(_input, start + offset, data.Length - offset, out count, 0);
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                    if (!written)
                    {
                        var error = Marshal.GetLastPInvokeError();
                        if (error is Kernel32.ERROR_NO_DATA or Kernel32.ERROR_BROKEN_PIPE)
                            return;
                        throw new Win32Exception(error);
                    }
                    offset += count;
                }
            }
        }
    }

    /// <summary>Schreibt Text als UTF-8 (thread-sicher; blockiert bei voller Pipe).</summary>
    public void Write(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || _ended)
            return;
        var length = Encoding.UTF8.GetByteCount(text);
        byte[]? rented = null;
        Span<byte> bytes = length <= StackWriteLimit
            ? stackalloc byte[StackWriteLimit]
            : rented = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            Write(bytes[..Encoding.UTF8.GetBytes(text, bytes)]);
        }
        finally
        {
            if (rented is not null)
                ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Ändert die Größe der Pseudokonsole; nach dem Ende wirkungslos.</summary>
    public void Resize(short cols, short rows)
    {
        lock (_consoleLock)
        {
            if (_closeRequested || _ended)
                return;
            ArgumentOutOfRangeException.ThrowIfLessThan(cols, (short)1);
            ArgumentOutOfRangeException.ThrowIfLessThan(rows, (short)1);
            // HRESULT bewusst nicht ausgewertet: Endet der Prozess gerade, kann die ConPTY schon fort sein, bevor
            // das Ende hier angekommen ist; eine Größenänderung ist dann ohne Wirkung, wie nach dem Ende.
            _ = _api.ResizePseudoConsole(_pseudoConsole, cols, rows);
        }
    }

    /// <summary>Schließt die Pseudokonsole (Claude erhält CTRL_CLOSE_EVENT) und wartet höchstens
    /// <paramref name="wait"/> auf das Prozessende; danach beendet es einen noch laufenden Prozess mit
    /// TerminateProcess (<see cref="WasTerminated"/>). Exited kommt in beiden Fällen wie sonst. Startet bei Bedarf
    /// das Lesen (<see cref="Run"/>), weil ClosePseudoConsole nur bei laufendem Lesen sicher ist. Mit
    /// <see cref="TimeSpan.Zero"/> wird zuerst beendet und dann geschlossen: gleiche Wirkung, aber ohne Wettlauf mit
    /// dem Schließ-Thread, der den Prozess sonst schon über CTRL_CLOSE_EVENT beenden könnte.</summary>
    public async Task CloseAsync(TimeSpan wait)
    {
        if (wait < TimeSpan.Zero && wait != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(wait), wait, "Die Wartezeit darf nicht negativ sein.");
        if (Volatile.Read(ref _disposed) != 0)
            return;

        Run();
        var exit = _processExit.Task;
        if (wait == TimeSpan.Zero)
        {
            TerminateIfRunning();
            RequestClose();
            return;
        }

        RequestClose();
        if (!exit.IsCompleted)
        {
            using var timeout = new CancellationTokenSource();
            await Task.WhenAny(exit, Task.Delay(wait, timeout.Token)).ConfigureAwait(false);
            await timeout.CancelAsync().ConfigureAwait(false);
        }
        TerminateIfRunning();
    }

    /// <summary>Wie <see cref="CloseAsync"/> mit <see cref="TimeSpan.Zero"/>, ohne zu warten: startet bei Bedarf das
    /// Lesen, beendet einen laufenden Prozess, schließt die Pseudokonsole und gibt die Handles frei, sobald die
    /// Sitzung im Hintergrund zu Ende ist (nach Exited). Mehrfach aufrufbar; wirft nicht.</summary>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return ValueTask.CompletedTask;

        _ended = true;
        var reading = true;
        try
        {
            StartReading(); // ClosePseudoConsole nur bei laufendem Lesen (Global Constraints, „Ende von Claude“)
        }
        catch (Win32Exception)
        {
            // DuplicateHandle gescheitert: niemand liest. Dann wie im Fehlerpfad von Start das Leseende vorher
            // schließen, damit ClosePseudoConsole nicht an einer vollen Pipe hängt.
            reading = false;
            _output.Dispose();
        }
        TerminateIfRunning(); // wie CloseAsync(TimeSpan.Zero): erst beenden, dann schließen
        RequestClose();
        _input.Dispose();
        if (!reading || Volatile.Read(ref _finished) != 0)
            ReleaseHandles();
        return ValueTask.CompletedTask;
    }

    private unsafe void ReadLoop()
    {
        var buffer = GC.AllocateUninitializedArray<byte>(ReadBufferSize, pinned: true);
        fixed (byte* pointer = buffer)
        {
            while (true)
            {
                int read;
                try
                {
                    if (!Kernel32.ReadFile(_output, pointer, buffer.Length, out read, 0) || read <= 0)
                        break; // EOF: false mit ERROR_BROKEN_PIPE oder 0 Bytes
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                Output?.Invoke(new ReadOnlyMemory<byte>(buffer, 0, read));
            }
        }

        _ended = true;
        Interlocked.Exchange(ref _endOfOutput, 1);
        TryFinish();
    }

    private void OnProcessExited(object? state, bool timedOut)
    {
        var code = -1;
        try
        {
            if (Kernel32.GetExitCodeProcess(_process, out var raw))
                code = unchecked((int)raw); // z. B. 0xC000013A → negativ
        }
        catch (ObjectDisposedException)
        {
        }
        Volatile.Write(ref _exitCode, code);
        _ended = true;
        Interlocked.Exchange(ref _processExited, 1);
        _processExit.TrySetResult();

        if (!_consoleReleased)
            RequestClose();
        else if (Volatile.Read(ref _endOfOutput) == 0)
            _ = Task.Delay(EndOfOutputGrace).ContinueWith(_ =>
            {
                if (Volatile.Read(ref _endOfOutput) == 0)
                    RequestClose();
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        TryFinish();
    }

    /// <summary>Feuert Exited genau einmal, sobald Prozessende und EOF beide vorliegen. Beide Seiten setzen ihren
    /// Schalter mit Interlocked (volle Schranke) und prüfen danach den anderen; so sieht mindestens eine beide.</summary>
    private void TryFinish()
    {
        if (Volatile.Read(ref _processExited) == 0 || Volatile.Read(ref _endOfOutput) == 0)
            return;
        if (Interlocked.Exchange(ref _exitedRaised, 1) != 0)
            return;
        try
        {
            Exited?.Invoke(Volatile.Read(ref _exitCode));
        }
        finally
        {
            Interlocked.Exchange(ref _finished, 1);
            if (Volatile.Read(ref _disposed) != 0)
                ReleaseHandles();
        }
    }

    /// <summary>ClosePseudoConsole höchstens einmal, auf einem eigenen Hintergrund-Thread.</summary>
    private void RequestClose()
    {
        lock (_consoleLock)
        {
            if (_closeRequested)
                return;
            _closeRequested = true;
        }
        _ended = true;
        Interlocked.Increment(ref _closeCount);
        CloseInBackground(_api, _pseudoConsole);
    }

    private static void CloseInBackground(ConPtyApi api, nint pseudoConsole) =>
        new Thread(() => api.ClosePseudoConsole(pseudoConsole))
        {
            IsBackground = true,
            Name = "PtySession: ClosePseudoConsole",
        }.Start();

    private void TerminateIfRunning()
    {
        if (_processExit.Task.IsCompleted)
            return;
        try
        {
            if (Kernel32.GetExitCodeProcess(_process, out var code) && code == Kernel32.STILL_ACTIVE
                && Kernel32.TerminateProcess(_process, 1))
                _wasTerminated = true;
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ReleaseHandles()
    {
        if (Interlocked.Exchange(ref _handlesReleased, 1) != 0)
            return;
        _registeredWait?.Unregister(null);
        _processWait?.Dispose(); // der Threadpool hält bis zum Abmelden eine eigene Referenz
        _input.Dispose();
        _output.Dispose();
        _process.Dispose();
    }

    private static Win32Exception LastError() => new(Marshal.GetLastPInvokeError());

    /// <summary>WaitHandle über die eigene Kopie des Prozess-Handles (gehört dieser Instanz).</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }
}
