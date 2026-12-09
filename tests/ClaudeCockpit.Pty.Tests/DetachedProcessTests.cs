// DetachedProcessTests.cs – Start eines Laufs ohne Terminal und ohne Fenster, Prüfen und Beenden samt Kindprozessen
// Stand: 2026-11-17
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Pty.Native;

namespace ClaudeCockpit.Pty.Tests;

public sealed class DetachedProcessTests : IDisposable
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TempDir _dir = new();
    private readonly List<(int Pid, long Ticks)> _started = [];

    private string StdoutPath => _dir.Combine("output.jsonl");
    private string StderrPath => _dir.Combine("stderr.log");

    public void Dispose()
    {
        // Nur die eigenen Läufe (Nummer und Startzeit aus Start), samt ihren Kindern.
        foreach (var (pid, ticks) in _started)
        {
            if (DetachedProcess.IsAlive(pid, ticks))
                DetachedProcess.KillTree(pid, ticks);
        }
        _dir.Dispose();
    }

    [Fact]
    public void Ausgabe_landet_in_Dateien()
    {
        using var run = Start("/c echo hallo& echo fehler 1>&2");

        WaitForExit(run);

        Assert.Equal("hallo", ReadShared(StdoutPath).Trim());
        Assert.Equal("fehler", ReadShared(StderrPath).Trim());
    }

    [Fact]
    public void Exit_Code_wird_gemeldet()
    {
        using var run = Start("/c exit 7");

        WaitForExit(run);

        Assert.True(run.HasExited);
        Assert.Equal(7, run.ExitCode);
    }

    [Fact]
    public void Prioritaet_unter_normal()
    {
        // ≈ 14 s Laufzeit, damit WaitForChild das Kind auch unter Last noch findet; beendet wird es am Ende.
        using var run = Start("/c ping -n 15 127.0.0.1 >nul");

        // Der Lauf hält den Griff: Die Nummer gehört bis zum Dispose diesem Prozess.
        using (var process = Process.GetProcessById(run.Pid))
            Assert.Equal(ProcessPriorityClass.BelowNormal, process.PriorityClass);
        Assert.False(run.HasExited, "Lauf schon beendet – Priorität nicht während des Laufs gelesen");
        Assert.Null(run.ExitCode);

        // Die Kinder erben sie.
        using var ping = WaitForChild(run, "ping");
        Assert.Equal(ProcessPriorityClass.BelowNormal, ping.PriorityClass);
        Assert.True(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks));
    }

    [Fact]
    public void Kein_Fenster()
    {
        using var run = Start("/c ping -n 15 127.0.0.1 >nul");
        using var ping = WaitForChild(run, "ping");
        Thread.Sleep(500);   // einem Fenster Zeit lassen, zu erscheinen

        Assert.False(run.HasExited, "Lauf schon beendet – Fenster nicht während des Laufs geprüft");
        using (var process = Process.GetProcessById(run.Pid))
            Assert.Equal(nint.Zero, process.MainWindowHandle);
        // Auch kein Kind (ping, die Konsole conhost.exe) hat ein sichtbares Fenster.
        foreach (var pid in Tree(run))
        {
            try
            {
                using var child = Process.GetProcessById(pid);
                Assert.True(child.MainWindowHandle == 0, $"Fenster bei {child.ProcessName} ({pid})");
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                // inzwischen beendet
            }
        }
        Assert.True(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks));
    }

    [Fact]
    public void Umgebung_wird_gesetzt()
    {
        var environment = CurrentEnvironment();
        environment["AUFGABE_TEST"] = "wert-42";

        using var run = Start("/c echo %AUFGABE_TEST%", environment);
        WaitForExit(run);

        Assert.Equal("wert-42", ReadShared(StdoutPath).Trim());
    }

    [Fact]
    public void Stdin_ist_leer()
    {
        var watch = Stopwatch.StartNew();
        using var run = Start("/c set /p x= & echo fertig");

        WaitForExit(run);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Lauf endete erst nach {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal("fertig", ReadShared(StdoutPath).Trim());
    }

    [Fact]
    public async Task Nur_die_drei_Griffe_werden_vererbt()
    {
        // Ein vererbbarer Griff des Testprozesses (Schreibende eines Rohrs): Erbte der Lauf ihn, käme das Ende der
        // Daten erst mit dem Ende des Laufs (≈ 10 s), nicht gleich nach dem Schließen der eigenen Kopie.
        using var pipe = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var run = Start("/c ping -n 11 127.0.0.1 >nul");
        using var ping = WaitForChild(run, "ping");
        pipe.DisposeLocalCopyOfClientHandle();

        var watch = Stopwatch.StartNew();
        // Synchron auf einem eigenen Thread: Ein anonymes Rohr kennt kein echtes asynchrones Lesen.
        var read = await Task.Run(() => pipe.Read(new byte[1], 0, 1)).WaitAsync(Limit);

        Assert.Equal(0, read);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Ende der Daten erst nach {watch.Elapsed.TotalSeconds:0.0} s");
        Assert.False(run.HasExited, "Ende der Daten erst mit dem Ende des Laufs: der Lauf hat den Griff geerbt");
        Assert.True(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks));
        WaitForExit(run);
    }

    [Fact]
    public void Vorhandene_Ausgabedatei_wird_nicht_ueberschrieben()
    {
        File.WriteAllText(StdoutPath, "alt");

        var error = Assert.Throws<Win32Exception>(() => Start("/c echo neu"));

        Assert.Equal(80, error.NativeErrorCode);   // ERROR_FILE_EXISTS
        Assert.Equal("alt", ReadShared(StdoutPath));
        Assert.False(File.Exists(StderrPath));
    }

    [Fact]
    public void Fehlender_Arbeitsordner_wirft()
    {
        var error = Assert.Throws<Win32Exception>(() => DetachedProcess.Start(Cmd, $"\"{Cmd}\" /c exit 0",
            _dir.Combine("fehlt"), CurrentEnvironment(), StdoutPath, StderrPath));

        Assert.Equal(267, error.NativeErrorCode);   // ERROR_DIRECTORY
    }

    [Fact]
    public void Nur_volle_Pfade_und_exe()
    {
        var env = CurrentEnvironment();
        Assert.Throws<ArgumentException>(() => DetachedProcess.Start("cmd.exe", "cmd.exe /c exit 0", _dir.Root, env, StdoutPath, StderrPath));
        Assert.Throws<ArgumentException>(() => DetachedProcess.Start(Path.ChangeExtension(Cmd, ".bat"), "x /c exit 0", _dir.Root, env, StdoutPath, StderrPath));
        Assert.Throws<ArgumentException>(() => DetachedProcess.Start(Cmd, $"\"{Cmd}\" /c exit 0", "relativ", env, StdoutPath, StderrPath));
        Assert.Throws<ArgumentException>(() => DetachedProcess.Start(Cmd, $"\"{Cmd}\" /c exit 0", _dir.Root, env, "output.jsonl", StderrPath));
        Assert.Throws<ArgumentException>(() => DetachedProcess.Start(Cmd, $"\"{Cmd}\" /c exit 0", _dir.Root, env, StdoutPath, "stderr.log"));
        Assert.False(File.Exists(StdoutPath));
    }

    [Fact]
    public void IsAlive_prueft_die_Startzeit()
    {
        using var run = Start("/c ping -n 30 127.0.0.1 >nul");

        Assert.True(DetachedProcess.IsAlive(run.Pid, run.CreatedUtcTicks));
        Assert.True(DetachedProcess.IsAlive(run.Pid, run.CreatedUtcTicks + TimeSpan.TicksPerSecond / 2));
        Assert.False(DetachedProcess.IsAlive(run.Pid, run.CreatedUtcTicks + 2 * TimeSpan.TicksPerSecond));
        Assert.False(DetachedProcess.IsAlive(run.Pid, run.CreatedUtcTicks - 2 * TimeSpan.TicksPerSecond));
        Assert.False(DetachedProcess.IsAlive(0, run.CreatedUtcTicks));

        Assert.True(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks));
        WaitForExit(run);
        // Beendet, auch wenn der Griff des Laufs das Prozessobjekt noch hält.
        Assert.False(DetachedProcess.IsAlive(run.Pid, run.CreatedUtcTicks));
    }

    [Fact]
    public void KillTree_nur_mit_passender_Startzeit()
    {
        using var run = Start("/c ping -n 60 127.0.0.1 >nul");
        using var ping = WaitForChild(run, "ping");

        Assert.False(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks + 10 * TimeSpan.TicksPerSecond));
        Assert.False(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks - 10 * TimeSpan.TicksPerSecond));
        Assert.False(DetachedProcess.KillTree(0, run.CreatedUtcTicks));
        Thread.Sleep(300);
        Assert.False(run.HasExited, "falsche Startzeit hat den Lauf beendet");
        Assert.False(ping.HasExited, "falsche Startzeit hat das Kind beendet");

        Assert.True(DetachedProcess.KillTree(run.Pid, run.CreatedUtcTicks));

        WaitForExit(run);
        Assert.True(ping.WaitForExit(Limit), "Kind ping lief weiter");
        Assert.Equal(1, run.ExitCode);
        Assert.False(DetachedProcess.IsAlive(run.Pid, run.CreatedUtcTicks));
    }

    [Fact]
    public void Laeuft_nach_Dispose_weiter()
    {
        var run = Start("/c ping -n 30 127.0.0.1 >nul");
        var (pid, ticks) = (run.Pid, run.CreatedUtcTicks);

        run.Dispose();
        run.Dispose();   // mehrfach: wirkungslos
        Thread.Sleep(500);

        Assert.True(DetachedProcess.IsAlive(pid, ticks), "Dispose hat den Lauf beendet");
        Assert.Throws<ObjectDisposedException>(() => run.HasExited);
        Assert.True(DetachedProcess.KillTree(pid, ticks));
        var deadline = DateTime.UtcNow + Limit;
        while (DetachedProcess.IsAlive(pid, ticks))
        {
            Assert.True(DateTime.UtcNow < deadline, "Lauf endete nach KillTree nicht");
            Thread.Sleep(25);
        }
    }

    private DetachedRun Start(string arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        var run = DetachedProcess.Start(Cmd, $"\"{Cmd}\" {arguments}", _dir.Root, environment ?? CurrentEnvironment(),
            StdoutPath, StderrPath);
        _started.Add((run.Pid, run.CreatedUtcTicks));
        Assert.True(run.Pid > 0);
        Assert.True(run.CreatedUtcTicks > 0);
        return run;
    }

    private static Dictionary<string, string> CurrentEnvironment()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in ChildEnvironment.FromCurrentProcess())
        {
            if (value is not null) result[name] = value;
        }
        return result;
    }

    private static void WaitForExit(DetachedRun run)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (!run.HasExited)
        {
            Assert.True(DateTime.UtcNow < deadline, $"Lauf {run.Pid} endete nicht binnen {Limit.TotalSeconds:0} s");
            Thread.Sleep(25);
        }
    }

    /// <summary>Nachkommen des Laufs nach der Regel von ProcessTreeRules (nur lesend).</summary>
    private static IReadOnlyList<int> Tree(DetachedRun run) =>
        ProcessTreeRules.Descendants(run.Pid, ProcessNetwork.ReadParents(),
            pid => pid == run.Pid ? run.CreatedUtcTicks : ProcessNetwork.CreatedUtcTicks(pid));

    /// <summary>Wartet auf ein Kind namens <paramref name="name"/> im Baum des Laufs; sein Griff ist offen (die Nummer
    /// bleibt ihm), die Startzeit ist geprüft.</summary>
    private static Process WaitForChild(DetachedRun run, string name)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (true)
        {
            foreach (var pid in Tree(run))
            {
                Process? process = null;
                try
                {
                    process = Process.GetProcessById(pid);
                    _ = process.Handle;   // Griff offen: die Nummer gehört jetzt sicher diesem Prozess
                    if (string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase)
                        && process.StartTime.ToUniversalTime().Ticks >= run.CreatedUtcTicks)
                        return process;
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
                {
                    // inzwischen beendet oder kein Zugriff
                }
                process?.Dispose();
            }
            Assert.True(DateTime.UtcNow < deadline, $"Kind {name} erschien nicht binnen {Limit.TotalSeconds:0} s");
            Thread.Sleep(25);
        }
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
