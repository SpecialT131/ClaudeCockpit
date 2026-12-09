// App.xaml.cs
// Zweck: liest die Befehlszeile (ProbeOptions), führt genau einen Lauf aus (ProbeRunner) und beendet sich mit dessen
//        Exit-Code: 0 = Lauf fertig, Ergebnisse geschrieben; 1 = Lauf mit Fehler oder Zeitlimit (Ergebnisse soweit
//        vorhanden geschrieben); 2 = falscher Aufruf (Meldung in ‹out›\aufruf-fehler.txt, wenn der Ordner existiert).
//        Unbehandelte Ausnahmen des UI-Threads gehen in den Lauf (Fehlerliste) und beenden ihn mit 1.
// Stand: 2026-11-16
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace TerminalLoadProbe;

public partial class App : Application
{
    private ProbeRunner? _runner;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ProbeOptions options;
        try
        {
            options = ProbeOptions.Parse(e.Args);
        }
        catch (ArgumentException ex)
        {
            TryWriteUsageError(e.Args, ex.Message);
            Shutdown(2);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        _runner = new ProbeRunner(options, Dispatcher);
        _ = RunAndExitAsync(_runner);
    }

    private async Task RunAndExitAsync(ProbeRunner runner)
    {
        var code = await runner.RunAsync();
        Shutdown(code);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _runner?.ReportUnhandled(e.Exception);
        e.Handled = true;
    }

    private static void TryWriteUsageError(string[] args, string message)
    {
        var index = Array.IndexOf(args, "--out");
        if (index < 0 || index + 1 >= args.Length || !Directory.Exists(args[index + 1])) return;
        try
        {
            File.WriteAllText(Path.Combine(args[index + 1], "aufruf-fehler.txt"), message + Environment.NewLine + ProbeOptions.Usage);
        }
        catch (IOException)
        {
            // nichts weiter: Exit-Code 2 genügt
        }
    }
}
