// TerminalSessionController.cs – Sitzungssteuerung eines Terminals: Claude starten, Eingaben weiterreichen,
//                                Ausgabe gebündelt senden, Ende melden, neu starten, schließen
// Stand: 2026-12-05
using System.Diagnostics;
using System.Text;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Terminal;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Session;

public sealed class TerminalSessionController(
    string term, LaunchPlan plan, IPtyLauncher launcher, IBridgeSink sink, Func<TimeSpan, Task>? delay = null)
{
    /// <summary>Höchstens so viele <c>output</c>-Nachrichten sendet ein <see cref="Flush"/>.</summary>
    public const int MaxMessagesPerFlush = 4;

    /// <summary>
    /// Pause zwischen Zwischengröße und gemeldeter Größe beim Neuzeichnen nach dem Neuverbinden der Seite. Ohne Pause
    /// zeichnet Claude nicht (beide Größen verschmelzen, das Terminal blieb leer); 20, 50 und 100 ms wirkten; 100 ms für Abstand.
    /// </summary>
    public static readonly TimeSpan RedrawPause = TimeSpan.FromMilliseconds(100);

    private const int DefaultCols = 120;
    private const int DefaultRows = 30;
    private const int MaxDimension = 9999;

    /// <summary>Wartezeit für den alten Prozess bei <see cref="Restart"/> (wie beim Schließen des Fensters, 4.4).</summary>
    private static readonly TimeSpan RestartCloseWait = TimeSpan.FromSeconds(3);

    private readonly string _term = term ?? throw new ArgumentNullException(nameof(term));
    private readonly LaunchPlan _plan = plan ?? throw new ArgumentNullException(nameof(plan));
    private readonly IPtyLauncher _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    private readonly IBridgeSink _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    private readonly Func<TimeSpan, Task> _delay = delay ?? (pause => Task.Delay(pause));

    private int _flushRequested;  // Schalter für FlushRequested: 0 = nichts angefordert, 1 = angefordert
    private int _currentNumber;   // Startnummer der aktuellen Generation; UI schreibt, Pty-Threads lesen
    private Generation? _current; // nur UI-Thread
    private int _cols = DefaultCols; // letzte gültige Größe, nur UI-Thread
    private int _rows = DefaultRows;
    private int _forwardedSizes; // Zahl der an Prozesse gereichten Größen, nur UI-Thread

    /// <summary>Es wartet etwas zum Senden; <see cref="Flush"/> soll bald auf dem UI-Thread laufen. Vor dem ersten
    /// <c>ready</c> abonnieren: Feuert es ohne Abonnenten, bleibt der Schalter gesetzt, und ohne einen
    /// <see cref="Flush"/> von anderer Seite kommt es nie wieder; die Ausgabe stünde.</summary>
    public event Action? FlushRequested;

    /// <summary>Claude ist gestartet (Start und Run ohne Ausnahme; nicht nach einem Startfehler wie 267 „Arbeitsordner
    /// fehlt“); feuert bei jedem Start, auch nach <see cref="Restart"/>, auf dem Thread von <c>Launch</c> (UI-Thread).
    /// Die App trägt damit den Arbeitsordner in die Ordnerliste ein.</summary>
    public event Action? Launched;

    /// <summary>Das Ende eines Starts ist gesendet: nach <c>exit</c> (aus <see cref="Flush"/>) und nach einem Startfehler
    /// (nach banner „error“ und <c>exit -1</c>); einmal je Start, auf dem UI-Thread; nicht bei <see cref="ReplayEnd"/>
    /// und nicht für einen Prozess, den <see cref="Restart"/> ersetzt. Die App meldet damit „beendet“ in ihrer Statusdatei. Wirft ein Abonnent, geht die
    /// Ausnahme an den Aufrufer; das Ende gilt trotzdem als gesendet.</summary>
    public event Action? EndSent;

    /// <summary>Regel für den Hinweis am Ende: bekommt die Laufzeit des Prozesses (vom
    /// Start bis zum gesendeten Ende) und den Code; liefert den Wert für <c>hint</c> an <c>exit</c> oder null. Vor dem
    /// ersten <c>ready</c> setzen. Läuft auf dem UI-Thread im Aufruf von Flush; sie darf nicht werfen.</summary>
    public Func<TimeSpan, int, string?>? ExitHint { get; set; }

    /// <summary><c>hint</c> des zuletzt gesendeten Endes (nur UI-Thread); null ohne Hinweis oder vor dem ersten Ende.
    /// Die App gibt es als <c>endHint</c> der Statusdatei an die Zentrale weiter.</summary>
    public string? EndHint => _current is { ExitSent: true } gen ? gen.SentHint : null;

    /// <summary>Ein Prozess ist gestartet und sein <c>exit</c> noch nicht gesendet.</summary>
    public bool IsRunning => _current is { Process: not null, ExitSent: false };

    /// <summary>Sendet die gesammelte Ausgabe (höchstens vier Nachrichten) und danach ein vorgemerktes Ende.</summary>
    public void Flush()
    {
        Interlocked.Exchange(ref _flushRequested, 0); // zuerst zurücksetzen, dann leeren
        if (_current is not { ExitSent: false } gen)
            return;

        for (var sent = 0; sent < MaxMessagesPerFlush; sent++)
        {
            var piece = gen.TakeNext(out var exitCode);
            if (piece is null)
            {
                if (exitCode is { } code)
                    SendExit(gen, code);
                return;
            }
            _sink.Send(HostMessages.Output(_term, piece));
        }

        // Vier Nachrichten gesendet: Rest oder Ende kommen im nächsten Flush, Eingaben dazwischen dran.
        if (gen.Output.HasPending || gen.TryGetExit(out _))
            RequestFlush();
    }

    /// <summary>Nachricht der Oberfläche; nur <c>ready</c>, <c>input</c>, <c>binary</c> und <c>resize</c> dieses Terminals.</summary>
    public void Handle(WebMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        switch (message)
        {
            case ReadyMessage m when m.Term == _term:
                if (_current is null)
                {
                    Remember(m.Cols, m.Rows);
                    Launch(NewGeneration());
                }
                else
                {
                    Reconnect(m.Cols, m.Rows);
                }
                break;
            case InputMessage m when m.Term == _term:
                RunningProcess()?.Write(m.Data);
                break;
            case BinaryMessage m when m.Term == _term:
                RunningProcess()?.WriteBytes(Encoding.Latin1.GetBytes(m.Data));
                break;
            case ResizeMessage m when m.Term == _term:
                Resize(m.Cols, m.Rows);
                break;
        }
    }

    /// <summary>Startet Claude neu mit der letzten Größe; ein noch laufender Prozess wird geschlossen (ohne Warten).</summary>
    public void Restart()
    {
        var old = _current;
        var next = NewGeneration(); // ab hier verwerfen die Handler alle Ereignisse von old
        if (old is { ExitSent: false, Process: { } process })
            _ = CloseAndReleaseAsync(old, process);
        Launch(next);
    }

    /// <summary>
    /// Seite neu geladen: Ist das Ende dieses Starts schon gesendet, geht es noch einmal hinaus (nach einem Startfehler
    /// zuerst dessen banner „error“, dann exit mit demselben Code); sonst nichts. Gibt nichts frei. true, wenn ein Ende
    /// hinausging; <see cref="EndSent"/>
    /// feuert hier nicht.
    /// </summary>
    public bool ReplayEnd()
    {
        if (_current is not { ExitSent: true } gen)
            return false;
        if (gen.StartFailureText is { } text)
            _sink.Send(HostMessages.Banner("error", text));
        _sink.Send(HostMessages.Exit(_term, gen.SentExitCode, gen.SentHint));
        return true;
    }

    /// <summary>Schließt den laufenden Prozess (höchstens <paramref name="wait"/> warten, dann beenden) und gibt ihn frei.</summary>
    public async Task CloseAsync(TimeSpan wait)
    {
        if (_current is not { ExitSent: false, Process: { } process } gen)
            return;
        try
        {
            await process.CloseAsync(wait).ConfigureAwait(true); // Freigabe auf dem Thread des Aufrufers (Kopf)
        }
        finally
        {
            Release(gen);
        }
    }

    private Generation NewGeneration()
    {
        var gen = new Generation(Interlocked.Increment(ref _currentNumber));
        _current = gen;
        return gen;
    }

    private void Launch(Generation gen)
    {
        IPtyProcess process;
        try
        {
            process = _launcher.Start(_plan, _cols, _rows);
        }
        catch (Exception error)
        {
            ReportStartFailure(gen, error);
            return;
        }

        gen.Process = process;
        gen.StartedAt = Stopwatch.GetTimestamp();
        process.Output += data => OnOutput(gen, data);
        process.Exited += code => OnExited(gen, code);
        try
        {
            process.Run();
        }
        catch (Exception error)
        {
            ReportStartFailure(gen, error);
            return;
        }

        // Außerhalb des try: Eine Ausnahme eines Abonnenten ist kein Startfehler (Claude läuft) und geht an den Aufrufer.
        Launched?.Invoke();
    }

    private void ReportStartFailure(Generation gen, Exception error)
    {
        gen.ExitSent = true;
        gen.SentExitCode = -1;
        gen.StartFailureText = StartFailureText(error);
        Release(gen);
        _sink.Send(HostMessages.Banner("error", gen.StartFailureText));
        _sink.Send(HostMessages.Exit(_term, -1));
        EndSent?.Invoke();
    }

    private string StartFailureText(Exception error)
    {
        var reason = error.Message.Trim();
        if (reason.Length == 0)
            reason = error.GetType().Name;
        if (!reason.EndsWith('.') && !reason.EndsWith('!') && !reason.EndsWith('?'))
            reason += ".";
        return CockpitTexts.Current.ClaudeStartFailed(reason, _plan.Executable, _plan.WorkingDirectory);
    }

    private void SendExit(Generation gen, int code)
    {
        gen.ExitSent = true;
        gen.SentExitCode = code;
        gen.SentHint = ExitHint?.Invoke(Stopwatch.GetElapsedTime(gen.StartedAt), code);
        Release(gen); // vor Send, wie in ReportStartFailure: Wirft die Senke doch, bleibt kein Prozess liegen
        _sink.Send(HostMessages.Exit(_term, code, gen.SentHint));
        EndSent?.Invoke();
    }

    private void Resize(int cols, int rows)
    {
        if (!Remember(cols, rows))
            return;
        if (RunningProcess() is { } process)
            Forward(process, cols, rows);
    }

    /// <summary>
    /// <c>ready</c> einer neu verbundenen Seite (Neuladen nach einem Absturz des Renderers, Neuaufbau nach einem
    /// Absturz des Browserprozesses): Die Größe gilt wie bei <c>resize</c>; läuft Claude, muss es seinen Bildschirm
    /// neu zeichnen, denn die neue Seite ist leer. <c>ResizePseudoConsole</c> mit unveränderter Größe zeichnet nichts; bei gleicher Größe geht deshalb erst eine Zwischengröße hinaus (eine
    /// Zeile weniger, bei einer Zeile eine mehr) und nach <see cref="RedrawPause"/> die gemeldete. Eine andere Größe ist
    /// schon eine echte Änderung und geht nur einmal hinaus. Verglichen wird mit der letzten gültigen Größe: Solange
    /// der Prozess läuft, hat jede davon auch die ConPTY erreicht (oder erreicht sie nach der Pause).
    /// </summary>
    private void Reconnect(int cols, int rows)
    {
        var unchanged = cols == _cols && rows == _rows;
        if (!Remember(cols, rows))
            return;
        if (RunningProcess() is not { } process)
            return;
        if (!unchanged)
        {
            Forward(process, cols, rows);
            return;
        }
        Forward(process, cols, rows == 1 ? rows + 1 : rows - 1);
        _ = FinishRedrawAsync(process, _forwardedSizes);
    }

    /// <summary>Reicht eine Größe an den laufenden Prozess und zählt sie (eine spätere Größe überholt das Neuzeichnen).</summary>
    private void Forward(IPtyProcess process, int cols, int rows)
    {
        _forwardedSizes++;
        process.Resize(cols, rows);
    }

    /// <summary>
    /// Zweiter Schritt des Neuzeichnens: nach der Pause die gemerkte Größe, nur wenn derselbe Prozess noch läuft und
    /// keine andere Größe dazwischen kam (sie gilt dann schon). Fortsetzung im Kontext des Aufrufers (Kopf).
    /// </summary>
    private async Task FinishRedrawAsync(IPtyProcess process, int forwardedSizes)
    {
        try
        {
            await _delay(RedrawPause).ConfigureAwait(true); // zurück auf den UI-Thread (Kopf)
            if (forwardedSizes == _forwardedSizes && ReferenceEquals(RunningProcess(), process))
                Forward(process, _cols, _rows);
        }
        catch (Exception)
        {
            // verworfen: Wie eine Größe nach dem Ende ändert ein gescheitertes Neuzeichnen am Terminal nichts
            // (PtySession.Resize wirft nur bei Größen unter 1, die der Controller nie weiterreicht).
        }
    }

    /// <summary>Merkt sich eine gültige Größe für <see cref="Restart"/>; ungültige → false.</summary>
    private bool Remember(int cols, int rows)
    {
        if (cols is < 1 or > MaxDimension || rows is < 1 or > MaxDimension)
            return false;
        _cols = cols;
        _rows = rows;
        return true;
    }

    /// <summary>Der Prozess, der Eingaben bekommt: gestartet, Ende weder vorgemerkt noch gesendet, nicht freigegeben.</summary>
    private IPtyProcess? RunningProcess() =>
        _current is { ExitSent: false, Process: { } process } gen && !gen.TryGetExit(out _) && !gen.IsReleased
            ? process
            : null;

    // --- Pty-Threads ---

    private void OnOutput(Generation gen, ReadOnlyMemory<byte> data)
    {
        if (!IsCurrent(gen))
            return;
        if (gen.Output.Append(data.Span))
            RequestFlush();
    }

    private void OnExited(Generation gen, int code)
    {
        if (!IsCurrent(gen))
            return;
        gen.MarkExited(code);
        RequestFlush();
    }

    private bool IsCurrent(Generation gen) => gen.Number == Volatile.Read(ref _currentNumber);

    /// <summary>Setzt den Schalter und feuert nur, wenn er vorher nicht gesetzt war (beliebiger Thread).</summary>
    private void RequestFlush()
    {
        if (Interlocked.Exchange(ref _flushRequested, 1) == 0)
            FlushRequested?.Invoke();
    }

    // --- Freigeben ---

    private static async Task CloseAndReleaseAsync(Generation old, IPtyProcess process)
    {
        try
        {
            await process.CloseAsync(RestartCloseWait).ConfigureAwait(true); // Freigabe auf dem Thread des Aufrufers (Kopf)
        }
        catch (Exception)
        {
            // verworfen: Der alte Prozess gehört nicht mehr zum Terminal.
        }
        Release(old);
    }

    private static void Release(Generation gen)
    {
        if (gen.Process is { } process && gen.TryMarkReleased())
            _ = DisposeQuietlyAsync(process);
    }

    private static async Task DisposeQuietlyAsync(IPtyProcess process)
    {
        try
        {
            await process.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // verworfen: Das Freigeben einer beendeten Sitzung ändert am Terminal nichts mehr.
        }
    }

    /// <summary>Zustand eines Starts. Process, ExitSent, SentExitCode, StartFailureText: nur UI-Thread; Ende und
    /// Freigabe: thread-sicher.</summary>
    private sealed class Generation(int number)
    {
        private int _exitPending; // 0/1, nach _exitCode geschrieben
        private int _exitCode;
        private int _released;    // 0/1

        public int Number { get; } = number;
        public OutputCoalescer Output { get; } = new();
        public IPtyProcess? Process { get; set; }
        public bool ExitSent { get; set; }

        /// <summary>Code des gesendeten exit (gilt, wenn <see cref="ExitSent"/>; -1 nach einem Startfehler).</summary>
        public int SentExitCode { get; set; }

        /// <summary>hint des gesendeten exit (ExitHint) oder null.</summary>
        public string? SentHint { get; set; }

        /// <summary>Zeitstempel (Stopwatch) des Starts von Claude; für die Laufzeit der Regel ExitHint.</summary>
        public long StartedAt { get; set; }

        /// <summary>Text des banner „error“ nach einem Startfehler, sonst null.</summary>
        public string? StartFailureText { get; set; }
        public bool IsReleased => Volatile.Read(ref _released) != 0;

        public void MarkExited(int code)
        {
            _exitCode = code;
            Volatile.Write(ref _exitPending, 1);
        }

        public bool TryGetExit(out int code)
        {
            if (Volatile.Read(ref _exitPending) != 0)
            {
                code = _exitCode;
                return true;
            }
            code = 0;
            return false;
        }

        /// <summary>
        /// Nächstes Stück der Ausgabe (höchstens 65 536 Zeichen) oder <c>null</c>, wenn keine wartet; dann in
        /// <paramref name="exitCode"/> das vorgemerkte Ende, falls es eines gibt. Die Reihenfolge ist Absicht: erst das
        /// Ende lesen, dann leeren. Exited kommt nach der letzten Output; ist es vorgemerkt, steckt also alle Ausgabe
        /// schon im Coalescer. Umgekehrt könnte zwischen einem leeren Flush und dem Lesen des Endes noch die letzte
        /// Output samt Exited eintreffen, und exit ginge vor ihr hinaus.
        /// </summary>
        public string? TakeNext(out int? exitCode)
        {
            var exitPending = TryGetExit(out var code); // zuerst: siehe oben
            var piece = Output.Flush();
            exitCode = piece is null && exitPending ? code : null;
            return piece;
        }

        /// <summary>true nur beim ersten Aufruf.</summary>
        public bool TryMarkReleased() => Interlocked.Exchange(ref _released, 1) == 0;
    }
}
