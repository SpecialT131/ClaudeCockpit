// Tile.cs
// Stand: 2026-11-16
using System.Windows.Threading;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Terminal;
using ClaudeCockpit.Pty;
using ClaudeCockpit.Pty.Native;

namespace TerminalLoadProbe;

internal sealed class Tile(string id, ProbeWindow window, string renderer)
{
    private readonly OutputCoalescer _output = new();
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private PtySession? _session;
    private Dispatcher? _dispatcher;
    private long _ptyBytes;
    private int _exitCode = int.MinValue;

    public string Id { get; } = id;
    public ProbeWindow Window { get; } = window;
    public string Renderer { get; } = renderer;
    public int ProcessId { get; private set; }
    public long PtyBytes => Interlocked.Read(ref _ptyBytes);
    public int? ExitCode => Volatile.Read(ref _exitCode) is var c && c != int.MinValue ? c : null;
    public bool WasTerminated { get; private set; }

    public void Start(ConPtyApi api, ProbeOptions options, string workDir, short cols, short rows, char mode, string tag,
        Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        var commandLine = WindowsCommandLine.Build(options.TickerPath,
        [
            "ticker", "--fps", options.Fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--lines", options.Lines.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--start", mode.ToString(), "--tag", tag,
        ]);
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in ChildEnvironment.FromCurrentProcess())
            if (value is not null) environment[key] = value;
        var session = PtySession.Start(new PtyStartInfo(commandLine, workDir, environment, cols, rows), api);
        session.Output += OnOutput;
        session.Exited += code =>
        {
            Volatile.Write(ref _exitCode, code);
            _exited.TrySetResult();
        };
        _session = session;
        ProcessId = session.ProcessId;
        session.Run();
    }

    private void OnOutput(ReadOnlyMemory<byte> data)
    {
        Interlocked.Add(ref _ptyBytes, data.Length);
        if (_output.Append(data.Span))
            _dispatcher?.BeginInvoke(DispatcherPriority.Background, Flush);
    }

    private void Flush()
    {
        while (_output.Flush() is { } piece)
            Window.Post(new { type = "out", id = Id, data = piece });
    }

    public void SetMode(char mode) => _session?.Write(mode.ToString());

    public void Resize(int cols, int rows)
    {
        if (cols is < 1 or > 9999 || rows is < 1 or > 9999) return;
        _session?.Resize((short)cols, (short)rows);
    }

    public async Task StopAsync()
    {
        if (_session is not { } session) return;
        _session = null;
        session.Write("q");
        await Task.WhenAny(_exited.Task, Task.Delay(500));
        await session.CloseAsync(TimeSpan.FromSeconds(2));
        WasTerminated = session.WasTerminated;
        await session.DisposeAsync();
    }
}
