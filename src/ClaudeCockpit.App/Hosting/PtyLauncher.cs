// PtyLauncher.cs – Adapter von der Sitzungssteuerung (Core: IPtyLauncher, IPtyProcess) auf ClaudeCockpit.Pty.PtySession
// Stand: 2026-12-03
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Pty;
using ClaudeCockpit.Pty.Native;

namespace ClaudeCockpit.App.Hosting;

internal sealed class PtyLauncher(ConPtyApi api, FileLog log, Action? onExited = null, Action<int>? onStarted = null) : IPtyLauncher
{
    private long _starts; // Zahl der erfolgreichen Starts; der zuletzt gestartete Prozess hat diese Nummer

    public IPtyProcess Start(LaunchPlan plan, int cols, int rows)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var info = new PtyStartInfo(plan.CommandLine, plan.WorkingDirectory, plan.Environment, checked((short)cols), checked((short)rows));
        PtySession session;
        try
        {
            ClaudeProgramFile.EnsureStartable(plan.Executable);   // Platzhalter des npm-Pakets: kein Start, kein 16-Bit-Dialog (Kopf)
            session = PtySession.Start(info, api);
        }
        catch (Exception ex)
        {
            log.Error($"Claude konnte nicht gestartet werden (Programm „{plan.Executable}“, Arbeitsordner „{plan.WorkingDirectory}“).", ex);
            throw;
        }

        log.Info($"Claude gestartet: Prozess {session.ProcessId}, {cols} × {rows}, {session.Variant.Description}.");
        var number = Interlocked.Increment(ref _starts);
        if (onStarted is not null && Volatile.Read(ref _starts) == number) // nur der zuletzt gestartete Prozess
        {
            try
            {
                onStarted(session.ProcessId);
            }
            catch (Exception ex)
            {
                log.Error($"Start von Claude (Prozess {session.ProcessId}) nicht an den Tracker gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }
        Action? exited = onExited is null ? null : () =>
        {
            if (Volatile.Read(ref _starts) == number) // nur der zuletzt gestartete Prozess
                onExited();
        };
        return new PtyProcess(session, log, exited);
    }
}

/// <summary>Ein Claude-Prozess in der ConPTY als <see cref="IPtyProcess"/> (Regeln im Kopf der Datei).</summary>
internal sealed class PtyProcess : IPtyProcess
{
    private readonly PtySession _session;
    private readonly FileLog _log;

    /// <param name="onExited">Rückruf beim Ende (Pty-Thread, nach der Protokollzeile); Ausnahmen fängt er hier.</param>
    public PtyProcess(PtySession session, FileLog log, Action? onExited = null)
    {
        _session = session;
        _log = log;
        var processId = session.ProcessId;
        session.Exited += code =>
        {
            log.Info($"Claude beendet: Prozess {processId}, Exit-Code {code}.");
            if (onExited is null) return;
            try
            {
                onExited();
            }
            catch (Exception ex)
            {
                log.Error($"Ende von Claude (Prozess {processId}) nicht an den Tracker gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        };
    }

    public event Action<ReadOnlyMemory<byte>>? Output
    {
        add => _session.Output += value;
        remove => _session.Output -= value;
    }

    public event Action<int>? Exited
    {
        add => _session.Exited += value;
        remove => _session.Exited -= value;
    }

    public void Run()
    {
        try
        {
            _session.Run();
        }
        catch (Exception ex)
        {
            _log.Error($"Lesen der Ausgabe von Claude (Prozess {_session.ProcessId}) konnte nicht beginnen.", ex);
            throw;
        }
    }

    public void Write(string text) => _session.Write(text);

    public void WriteBytes(ReadOnlySpan<byte> data) => _session.Write(data);

    public void Resize(int cols, int rows) => _session.Resize(checked((short)cols), checked((short)rows));

    public async Task CloseAsync(TimeSpan wait)
    {
        await _session.CloseAsync(wait).ConfigureAwait(false);
        if (_session.WasTerminated) // erst nach dem Ende von CloseAsync gültig (Kopf)
            _log.Warn($"Claude (Prozess {_session.ProcessId}) lief nach {wait.TotalSeconds:0.#} s noch und wurde mit TerminateProcess beendet.");
    }

    public ValueTask DisposeAsync() => _session.DisposeAsync();
}
