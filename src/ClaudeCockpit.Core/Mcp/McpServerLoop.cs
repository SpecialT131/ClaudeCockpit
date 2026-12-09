// McpServerLoop.cs – Schleife des MCP-Servers „cockpit-aufgaben“ über stdio
// Stand: 2026-11-18
using System.Text;

namespace ClaudeCockpit.Core.Mcp;

public static class McpServerLoop
{
    /// <summary>Exit-Code am Ende der Eingabe und beim Stoppsignal.</summary>
    private const int ExitOk = 0;

    /// <summary>Exit-Code, wenn Schreiben oder Lesen scheitert.</summary>
    private const int ExitFailed = 1;

    /// <summary>Ab so vielen gemerkten Anfragen werden die fertigen entfernt.</summary>
    private const int PruneThreshold = 32;

    /// <summary>So lange wartet das Ende höchstens auf ein Schreiben, das schon läuft.</summary>
    internal static readonly TimeSpan CloseWait = TimeSpan.FromMilliseconds(200);

    /// <summary>Läuft, bis die Eingabe endet (Exit 0 nach höchstens <paramref name="drainWait"/>), das Stoppsignal kommt
    /// oder <paramref name="ct"/> abbricht (sofort Exit 0) oder die Ausgabe scheitert (Exit 1).</summary>
    public static Task<int> RunAsync(Stream input, Stream output, McpDispatcher dispatcher, Func<bool> stopRequested,
        TimeSpan stopPoll, TimeSpan drainWait, CancellationToken ct) =>
        RunAsync(input, output, dispatcher, stopRequested, stopPoll, drainWait, ct, McpLineReader.MaxLineBytes);

    /// <summary>Wie die öffentliche Überladung, mit eigener Zeilengrenze und eigener Frist für ein laufendes
    /// Schreiben beim Ende.</summary>
    internal static Task<int> RunAsync(Stream input, Stream output, McpDispatcher dispatcher, Func<bool> stopRequested,
        TimeSpan stopPoll, TimeSpan drainWait, CancellationToken ct, int maxLineBytes, TimeSpan? closeWait = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(stopRequested);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(stopPoll, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(drainWait, TimeSpan.Zero);
        // Task.Delay nimmt höchstens uint.MaxValue - 1 ms (≈ 49,7 Tage)
        var maxDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stopPoll, maxDelay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(drainWait, maxDelay);
        var close = closeWait ?? CloseWait;
        ArgumentOutOfRangeException.ThrowIfLessThan(close, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(close, maxDelay);
        var reader = new McpLineReader(input, maxLineBytes);   // prüft maxLineBytes
        return RunCoreAsync(reader, new LineWriter(output), dispatcher, stopRequested, stopPoll, drainWait, close, ct);
    }

    private static async Task<int> RunCoreAsync(McpLineReader reader, LineWriter writer, McpDispatcher dispatcher,
        Func<bool> stopRequested, TimeSpan stopPoll, TimeSpan drainWait, TimeSpan closeWait, CancellationToken ct)
    {
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var stop = WatchStopAsync(stopRequested, stopPoll, watching.Token);
        var pending = new List<Task>();
        try
        {
            var readFailed = false;
            while (true)
            {
                var read = reader.ReadAsync(ct);
                await Task.WhenAny(read, stop, writer.Broken).ConfigureAwait(false);
                if (stop.IsCompleted || ct.IsCancellationRequested)
                {
                    Observe(read);
                    return ExitOk;   // sofort, ohne auf das Lesen oder offene Antworten zu warten
                }
                if (writer.Broken.IsCompleted)
                {
                    Observe(read);
                    return ExitFailed;
                }

                McpLine? line;
                try
                {
                    line = await read.ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return ExitOk;
                }
                catch (Exception)
                {
                    readFailed = true;   // Lesefehler: wie das Ende der Eingabe behandeln, aber Exit 1
                    line = null;
                }
                if (line is null)
                    break;

                if (line.Problem != McpLineProblem.None)
                {
                    var write = writer.WriteAsync(dispatcher.Problem(line.Problem));
                    await Task.WhenAny(write, stop).ConfigureAwait(false);
                    if (stop.IsCompleted || ct.IsCancellationRequested)
                        return ExitOk;
                    if (!await write.ConfigureAwait(false))
                        return ExitFailed;
                    continue;
                }

                if (pending.Count >= PruneThreshold)
                    pending.RemoveAll(static task => task.IsCompleted);
                var text = line.Text!;
                pending.Add(Task.Run(() => AnswerAsync(dispatcher, writer, text, ct), CancellationToken.None));
            }

            // Ende der Eingabe: höchstens drainWait auf offene Antworten warten.
            pending.RemoveAll(static task => task.IsCompleted);
            if (pending.Count > 0)
            {
                var drain = Task.Delay(drainWait, watching.Token);
                await Task.WhenAny(Task.WhenAll(pending), drain, stop, writer.Broken).ConfigureAwait(false);
            }
            if (writer.Broken.IsCompleted && !stop.IsCompleted)
                return ExitFailed;
            return readFailed ? ExitFailed : ExitOk;
        }
        finally
        {
            writer.Close();          // keine neue Zeile nach dem Ende
            watching.Cancel();       // beendet die Prüfung des Stoppsignals
            await writer.WhenIdleAsync(closeWait).ConfigureAwait(false);   // ein laufendes Schreiben bis 200 ms
        }
    }

    /// <summary>Endet, sobald das Signal kommt oder <paramref name="token"/> abbricht (dann als abgebrochene Task).</summary>
    private static async Task WatchStopAsync(Func<bool> stopRequested, TimeSpan poll, CancellationToken token)
    {
        while (!IsRequested(stopRequested))
            await Task.Delay(poll, token).ConfigureAwait(false);
    }

    private static bool IsRequested(Func<bool> stopRequested)
    {
        try
        {
            return stopRequested();
        }
        catch (Exception)
        {
            return false;   // Regel im Kopf: eine Ausnahme ist kein Signal
        }
    }

    private static async Task AnswerAsync(McpDispatcher dispatcher, LineWriter writer, string line, CancellationToken ct)
    {
        string? answer;
        try
        {
            answer = await dispatcher.HandleAsync(line, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return;   // HandleAsync fängt alles selbst und protokolliert; hier nur, damit keine Task unbeobachtet scheitert
        }
        if (answer is not null)
            await writer.WriteAsync(answer).ConfigureAwait(false);
    }

    /// <summary>Beobachtet ein verlassenes Lesen, damit sein späterer Fehler nicht als unbeobachtet gemeldet wird.</summary>
    private static void Observe(Task task) =>
        task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    /// <summary>Schreibt Antworten als je eine Zeile UTF-8 ohne BOM mit \n, eine zur Zeit.</summary>
    private sealed class LineWriter(Stream output)
    {
        private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly TaskCompletionSource _broken = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _closed;

        /// <summary>Fertig, sobald ein Schreiben scheiterte.</summary>
        public Task Broken => _broken.Task;

        /// <summary>False, wenn nicht geschrieben wurde (geschlossen oder gescheitert).</summary>
        public async Task<bool> WriteAsync(string line)
        {
            var bytes = new byte[Utf8.GetByteCount(line) + 1];
            Utf8.GetBytes(line, bytes);
            bytes[^1] = (byte)'\n';
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_closed)
                    return false;
                await output.WriteAsync(bytes).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
                return true;
            }
            catch (Exception)
            {
                // Rohr geschlossen oder Ausgabe beendet: nichts mehr schreiben, die Schleife endet mit Exit 1.
                _closed = true;
                _broken.TrySetResult();
                return false;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>Danach beginnt kein Schreiben mehr; ein laufendes darf zu Ende gehen (<see cref="WhenIdleAsync"/>).</summary>
        public void Close() => _closed = true;

        /// <summary>Wartet höchstens <paramref name="maxWait"/>, bis ein laufendes Schreiben fertig ist; scheitert
        /// nie. Nach <see cref="Close"/> geben wartende Schreiber die Sperre gleich wieder frei.</summary>
        public async Task WhenIdleAsync(TimeSpan maxWait)
        {
            if (await _gate.WaitAsync(maxWait).ConfigureAwait(false))
                _gate.Release();
        }
    }
}
