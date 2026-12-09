// ToolProcessRunner.cs – gemeinsamer Läufer für Werkzeugprozesse mit gelesener Ausgabe (git, Claude-CLI): Start, stdin
//                        zu, stdout mit Bytegrenze, stderr nur geleert, Zeitlimit, Abbruch, Prozessbaum, Rohre
// Stand: 2026-12-06
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App.Platform;

/// <summary>Ausgang eines Werkzeuglaufs (Kopf, „Ergebnis“).</summary>
internal enum ToolRunOutcome { Exited, StartFailed, TimedOut, TooLarge, ReadFailed }

/// <summary>Ergebnis eines Werkzeuglaufs: <c>StdOut</c> nur bei <see cref="ToolRunOutcome.Exited"/> (sonst "" und
/// <c>ExitCode</c> −1); <c>Error</c> bei <see cref="ToolRunOutcome.StartFailed"/> (Ausnahme von Process.Start) und
/// <see cref="ToolRunOutcome.ReadFailed"/> (Lesefehler), sonst null.</summary>
internal sealed record ToolRun(ToolRunOutcome Outcome, int ExitCode, string StdOut, ExceptionDispatchInfo? Error);

internal static class ToolProcessRunner
{
    private static readonly TimeSpan PipeWait = TimeSpan.FromSeconds(2);   // nach dem Beenden: bis die Rohre zu sind
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Ein Lauf nach dem Kopf. <paramref name="name"/> steht vor jeder Protokollzeile („git“, „claude agents“), sie geht
    /// an <paramref name="warn"/>. Wirft <see cref="OperationCanceledException"/>, wenn <paramref name="ct"/> abbricht
    /// (der Prozessbaum ist dann beendet), <see cref="ArgumentException"/> bei ungültigen Argumenten; sonst nie.
    /// </summary>
    public static async Task<ToolRun> RunAsync(ProcessStartInfo psi, TimeSpan timeout, int maxOutputBytes, int bufferSize,
                                               string name, Action<string> warn, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(psi);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(warn);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(maxOutputBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);
        if (psi.UseShellExecute || !psi.RedirectStandardInput || !psi.RedirectStandardOutput || !psi.RedirectStandardError)
            throw new ArgumentException("Werkzeug nur ohne Shell und mit umgeleitetem stdin, stdout und stderr.", nameof(psi));
        ct.ThrowIfCancellationRequested();

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new ToolRun(ToolRunOutcome.StartFailed, -1, "", ExceptionDispatchInfo.Capture(ex));
        }

        using (process)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var tooLarge = false;
            // Jeder Abbruch beendet den Prozessbaum hier, synchron im Aufruf von Cancel (Zeitlimit, Überlauf, Aufrufer).
            using var kill = limit.Token.Register(() => KillTree(process, name, warn));
            limit.CancelAfter(timeout);
            try
            {
                process.StandardInput.Close();   // stdin sofort zu: das Werkzeug soll nie auf eine Eingabe warten
            }
            catch (IOException)
            {
                // schon beendet
            }
            var stdout = LimitedOutput.ReadAsync(process.StandardOutput.BaseStream, maxOutputBytes, bufferSize, () =>
            {
                tooLarge = true;
                try { limit.Cancel(); } catch (ObjectDisposedException) { }
            });
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);   // nur leeren (Kopf)
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                var output = await stdout.WaitAsync(limit.Token).ConfigureAwait(false);
                await stderr.WaitAsync(limit.Token).ConfigureAwait(false);
                ClosePipesIfRead(process, stdout, stderr);   // beide Lesevorgänge fertig
                if (output is null) return new ToolRun(ToolRunOutcome.TooLarge, -1, "", null);
                return new ToolRun(ToolRunOutcome.Exited, process.ExitCode,
                                   Utf8.GetString(output.GetBuffer(), 0, (int)output.Length), null);
            }
            catch (OperationCanceledException)
            {
                // Der Baum ist beendet (Registrierung); kurz warten, bis die Rohre zu sind, sonst liegen die Lesevorgänge
                // offen (ein Enkel, der das Rohr hält, lässt sie bis zu seinem Ende laufen).
                await Task.WhenAny(Task.WhenAll(stdout, stderr), Task.Delay(PipeWait, CancellationToken.None)).ConfigureAwait(false);
                ObserveQuietly(stdout);
                ObserveQuietly(stderr);
                ClosePipesIfRead(process, stdout, stderr);   // nur, wenn beide Lesevorgänge fertig sind
                ct.ThrowIfCancellationRequested();
                return new ToolRun(tooLarge ? ToolRunOutcome.TooLarge : ToolRunOutcome.TimedOut, -1, "", null);
            }
            catch (Exception ex)
            {
                KillTree(process, name, warn);   // Lesefehler: keinen Lauf zurücklassen
                ObserveQuietly(stdout);
                ObserveQuietly(stderr);
                ClosePipesIfRead(process, stdout, stderr);
                return new ToolRun(ToolRunOutcome.ReadFailed, -1, "", ExceptionDispatchInfo.Capture(ex));
            }
        }
    }

    /// <summary>Prozessbaum beenden; wirft nie (läuft in Cancel). Der Prozess kann schon beendet sein.</summary>
    private static void KillTree(Process process, string name, Action<string> warn)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // schon beendet
        }
        catch (Exception ex)
        {
            warn($"{name}: Prozessbaum nicht ganz beendet ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>stdout und stderr freigeben, sobald beide Lesevorgänge fertig sind (Kopf, „Rohre“): Läuft noch einer (ein
    /// Enkel hält das Rohr), bleibt der Strom offen. Wirft nie.</summary>
    private static void ClosePipesIfRead(Process process, Task stdout, Task stderr)
    {
        if (!stdout.IsCompleted || !stderr.IsCompleted) return;
        try
        {
            process.StandardOutput.Dispose();
            process.StandardError.Dispose();
        }
        catch (IOException)
        {
            // Rohr schon zu
        }
        catch (ObjectDisposedException)
        {
            // schon frei
        }
        catch (InvalidOperationException)
        {
            // nicht umgeleitet (prüft RunAsync vor dem Start)
        }
    }

    /// <summary>Fehler eines liegen gelassenen Lesevorgangs beobachten (nach dem Beenden des Baums).</summary>
    private static void ObserveQuietly(Task task) =>
        task.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                          TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
