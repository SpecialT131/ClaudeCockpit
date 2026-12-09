// ShellActions.cs – Aktionen über die Windows-Shell, nur nach UrlPolicy
// Stand: 2026-11-25
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.App.Platform;

internal static partial class ShellActions
{
    /// <summary>Öffnet <paramref name="action"/> im Standardbrowser bzw. Mailprogramm; andere Arten nie. Kehrt sofort
    /// zurück; gestartet wird im Hintergrund nach dem Loslassen der Eingabetaste (HeldKeys).</summary>
    public static void OpenInBrowser(LinkAction action, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action is not { Kind: LinkKind.Browser, Target: { } target })
            return;
        _ = Task.Run(() =>
        {
            try
            {
                HeldKeys.WaitForEnterRelease("Browser", log);
                using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                // Bewusst alles (Hintergrund, niemand beobachtet die Aufgabe). Nur Typ und Fehlercode: Die Meldung von
                // Process.Start nennt das Ziel (dotnet/runtime, Process.Win32.cs, CreateExceptionForErrorStartingProcess),
                // also einen Link aus Claudes Ausgabe.
                log.Error($"Link konnte nicht im Browser geöffnet werden ({ToolProcess.DescribeStartError(ex)}).");
            }
        });
    }

    /// <summary>
    /// Öffnet den übergeordneten Ordner von <paramref name="path"/> im Explorer und markiert den Eintrag. Kehrt sofort
    /// zurück; die Shell arbeitet auf einem eigenen STA-Thread.
    /// </summary>
    public static void RevealInExplorer(string path, FileLog log)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var thread = new Thread(() => Reveal(path, log)) { IsBackground = true, Name = "Explorer markieren" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// Öffnet den Ordner <paramref name="folder"/> selbst im Explorer: <c>explorer.exe</c>
    /// aus dem Windows-Ordner mit dem geprüften Ordner als einzigem Argument (Argumentliste, nie <c>ShellExecute</c> auf einen Pfad).
    /// Der Aufrufer übergibt einen Pfad, der die Pfadregel (<c>SessionPaths.CheckFilePath</c>) bestanden hat und als Ordner
    /// existiert; hier wird sie noch einmal geprüft, UNC und Gerätepfade scheiden dabei aus. Kehrt sofort zurück; gestartet wird
    /// im Hintergrund nach dem Loslassen der Eingabetaste (HeldKeys).
    /// </summary>
    public static void OpenFolderInExplorer(string folder, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (SessionPaths.CheckFilePath(folder) is not { } checkedFolder)
        {
            log.Info("Explorer: Ordner gesperrt; nichts geöffnet.");
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                HeldKeys.WaitForEnterRelease("Explorer", log);
                var explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                // Das Argument quotet das Cockpit selbst und prüft unmittelbar
                // vor dem Start noch einmal, dass es ein Ordner ist (eine Datei gleichen Namens würde sonst gestartet).
                if (ExplorerArgument.For(checkedFolder) is not { } argument)
                {
                    log.Info("Explorer: Ordner gesperrt; nichts geöffnet.");
                    return;
                }
                if (!System.IO.Directory.Exists(checkedFolder))
                {
                    log.Info("Explorer: kein Ordner; nichts geöffnet.");
                    return;
                }
                var start = new ProcessStartInfo(explorer)
                {
                    UseShellExecute = false,
                    Arguments = argument,
                    WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
                };
                using var _ = Process.Start(start);
            }
            catch (Exception ex)
            {
                log.Error($"Ordner konnte nicht im Explorer geöffnet werden ({ToolProcess.DescribeStartError(ex)}).");
            }
        });
    }

    private static void Reveal(string path, FileLog log)
    {
        try
        {
            HeldKeys.WaitForEnterRelease("Explorer", log);
            var hr = SHParseDisplayName(path, 0, out var pidl, 0, out _);
            if (hr < 0 || pidl == 0)
            {
                log.Warn($"Explorer: Pfad nicht auflösbar (HRESULT 0x{hr:X8}).");
                return;
            }
            try
            {
                hr = SHOpenFolderAndSelectItems(pidl, 0, 0, 0);
                if (hr < 0)
                    log.Warn($"Explorer konnte die Datei nicht zeigen (HRESULT 0x{hr:X8}).");
            }
            finally
            {
                ILFree(pidl);
            }
        }
        catch (Exception ex)
        {
            // Bewusst alles: Eine Ausnahme auf diesem Thread beendete sonst das Cockpit. Ohne Meldung (Pfad, Kopf).
            log.Error($"Explorer konnte die Datei nicht zeigen ({ToolProcess.DescribeStartError(ex)}).");
        }
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string pszName, nint pbc, out nint ppidl, uint sfgaoIn, out uint psfgaoOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(nint pidlFolder, uint cidl, nint apidl, uint dwFlags);

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(nint pidl);
}
