// App.xaml.cs – Start und Ende des Prüfprogramms WebViewTabsProbe
// Zweck: liest die Befehlszeile (ProbeOptions), führt genau einen Lauf aus (ProbeRunner) und beendet sich mit dessen
//        Exit-Code: 0 = Lauf fertig, ergebnis.json geschrieben; 1 = Lauf mit Fehler oder Zeitlimit (Ergebnis soweit
//        vorhanden geschrieben); 2 = falscher Aufruf oder verbotener Ordner (Meldung in ‹out›\aufruf-fehler.txt, wenn
//        der Ordner existiert). Unbehandelte Ausnahmen des UI-Threads gehen in den Lauf und beenden ihn mit 1.
// Stand: 2026-11-25
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WebViewTabsProbe;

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

        if (options.CheckResult)
        {
            var problems = new ProbeRunner(options).CheckResultShape();
            if (problems.Count > 0)
                File.WriteAllLines(Path.Combine(options.OutDir, "check-result.txt"), problems);
            Shutdown(problems.Count == 0 ? 0 : 1);
            return;
        }

        if (options.CheckOnly)
        {
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        _runner = new ProbeRunner(options);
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
