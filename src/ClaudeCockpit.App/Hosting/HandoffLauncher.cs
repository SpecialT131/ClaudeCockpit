// HandoffLauncher.cs – startet einen neuen Prozess dieses Programms (Cockpit oder Zentrale) und wartet auf sein Fenster
// Stand: 2026-11-21
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Ausgang des Wartens auf das Fenster des neuen Cockpits.</summary>
internal enum HandoffWindow { Shown, Exited, TimedOut }

internal sealed partial class HandoffLauncher(FileLog log)
{
    /// <summary>So lange wartet das alte Fenster höchstens auf das neue.</summary>
    public static readonly TimeSpan WindowWait = TimeSpan.FromSeconds(5);

    /// <summary>Takt der Abfrage von MainWindowHandle.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Startet das neue Cockpit (Kopf). true mit <paramref name="process"/>; false, wenn es nicht startet. Wirft nie.</summary>
    public bool Start(IReadOnlyList<string> args, out Process? process)
    {
        ArgumentNullException.ThrowIfNull(args);
        process = null;
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            log.Error("Übergabe: Pfad des eigenen Programms unbekannt; kein neues Cockpit gestartet.");
            return false;
        }
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = HandoffArguments.ProcessDirectory(args, ProgramDirectory(exe)),
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException or IOException)
        {
            log.Error($"Übergabe: neues Cockpit nicht gestartet ({ToolProcess.DescribeStartError(ex)}).");
            return false;
        }
        if (process is null)
        {
            log.Error("Übergabe: neues Cockpit nicht gestartet (kein Prozess).");
            return false;
        }
        log.Info($"Übergabe: neues Cockpit gestartet (Prozess {process.Id}).");
        return true;
    }

    /// <summary>Programmordner (Ordner der eigenen exe, vollständig), ersatzweise <see cref="AppContext.BaseDirectory"/>.</summary>
    internal static string ProgramDirectory(string exe) =>
        Path.GetDirectoryName(exe) is { Length: > 0 } dir && Path.IsPathFullyQualified(dir) ? dir : AppContext.BaseDirectory;

    /// <summary>Wartet im Hintergrund auf das Fenster von <paramref name="process"/> (Kopf).</summary>
    public static Task<HandoffWindow> WaitForWindowAsync(Process process, TimeSpan timeout, TimeSpan interval,
                                                        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(process);
        return Task.Run(async () =>
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                token.ThrowIfCancellationRequested();
                switch (Probe(process))
                {
                    case HandoffWindow.Shown:
                        return HandoffWindow.Shown;
                    case HandoffWindow.Exited:
                        return HandoffWindow.Exited;
                }
                if (watch.Elapsed >= timeout) return HandoffWindow.TimedOut;
                await Task.Delay(interval, token).ConfigureAwait(false);
            }
        }, token);
    }

    /// <summary>Ein Blick auf den Prozess: Fenster da (Shown), beendet (Exited) oder noch nichts (TimedOut als „weiter“).</summary>
    private static HandoffWindow Probe(Process process)
    {
        try
        {
            if (process.HasExited) return HandoffWindow.Exited;
            process.Refresh();   // MainWindowHandle ist sonst zwischengespeichert
            return IsWpfWindow(process.MainWindowHandle) ? HandoffWindow.Shown : HandoffWindow.TimedOut;
        }
        catch (InvalidOperationException)
        {
            return HandoffWindow.Exited;   // der Prozess ist weg (zwischen HasExited und MainWindowHandle)
        }
        catch (Win32Exception)
        {
            return HandoffWindow.TimedOut; // nicht abfragbar: weiter warten bis zur Frist
        }
    }

    /// <summary>true, wenn <paramref name="hwnd"/> ein WPF-Fenster ist.</summary>
    private static unsafe bool IsWpfWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        char* buffer = stackalloc char[256];
        var length = GetClassNameW(hwnd, buffer, 256);
        return length > 0 && new string(buffer, 0, length).StartsWith("HwndWrapper", StringComparison.Ordinal);
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassNameW(nint hwnd, char* className, int maxCount);
}
