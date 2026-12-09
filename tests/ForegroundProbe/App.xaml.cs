// App.xaml.cs – Start und Ende des Prüfprogramms X1 (ForegroundProbe)
// Zweck: liest die Befehlszeile (ProbeOptions), öffnet das Protokoll der Rolle (‹out›\target.jsonl bzw. sender.jsonl) und
//        startet die Rolle (TargetWindow bzw. SenderWindow). Exit-Codes: 0 = Rolle fertig (Ziel: Ende-Nachricht erhalten;
//        Sender: alle Fälle geschrieben, ohne Abbruch); 1 = Fehler, Abbruch oder Zeitlimit; 2 = falscher Aufruf (Meldung in
//        ‹out›\aufruf-fehler-‹rolle›.txt, wenn --out ein gültiger Ordner unter %TEMP%\Cockpit Prüfung\ze-x1 ist).
//        Unbehandelte Ausnahmen des UI-Threads kommen ins Protokoll (nur der Typ) und beenden mit 1.
// Stand: 2026-11-20
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace ForegroundProbe;

public partial class App : Application
{
    private ProbeLog? _log;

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
        var file = options.Role == ProbeRole.Target ? "target.jsonl" : "sender.jsonl";
        _log = new ProbeLog(Path.Combine(options.OutDir, file));
        DispatcherUnhandledException += OnUnhandled;
        if (options.Role == ProbeRole.Target)
            new TargetWindow(options, _log).Start();
        else
            new SenderWindow(options, _log).Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Write("beendet", ("exit", e.ApplicationExitCode));
        _log?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Write("fehler", ("type", e.Exception.GetType().Name), ("text", "unbehandelte Ausnahme"));
        e.Handled = true;
        Shutdown(1);
    }

    private static void TryWriteUsageError(string[] args, string message)
    {
        var index = Array.IndexOf(args, "--out");
        if (index < 0 || index + 1 >= args.Length) return;
        try
        {
            var dir = Path.GetFullPath(args[index + 1]).TrimEnd('\\');
            var root = ProbeOptions.ResultRoot();
            if (!(dir + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase) || dir.Length + 1 <= root.Length) return;
            if (!Directory.Exists(dir)) return;
            var roleIndex = Array.IndexOf(args, "--role");
            var role = roleIndex >= 0 && roleIndex + 1 < args.Length && args[roleIndex + 1] is "target" or "sender"
                ? args[roleIndex + 1]
                : "unbekannt";
            File.WriteAllText(Path.Combine(dir, $"aufruf-fehler-{role}.txt"),
                message + Environment.NewLine + ProbeOptions.Usage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            // nichts weiter: Exit-Code 2 genügt
        }
    }
}
