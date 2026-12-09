// ArtifactDataEraser.cs – „claude.ai im Cockpit: abmelden und Daten löschen“, die Schritte ohne offene Anzeige: Ende des
//                         Browserprozesses abwarten, Datenordner löschen, sonst die Daten über ein Steuerelement leeren
// Stand: 2026-11-24
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Ausgang des Abmeldens (Kopf, „Ergebnis“).</summary>
internal enum ArtifactSignOutOutcome { Deleted, Cleared, Incomplete }

/// <summary>Protokollzeile und Hinweisleiste zum Ausgang des Abmeldens (Hauptfenster und Zentrale; Texte wie bisher in
/// MainWindow.ArtifactSignOut.cs, Schritt 7).</summary>
internal static class ArtifactSignOutReport
{
    /// <summary>Schreibt die Zeile zu <paramref name="outcome"/> (mit dem Vorsatz <paramref name="prefix"/>, im Hauptfenster
    /// leer) und liefert Stufe und Text der Hinweisleiste.</summary>
    public static (string Level, string Text) Log(ArtifactSignOutOutcome outcome, FileLog log, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(prefix);
        switch (outcome)
        {
            case ArtifactSignOutOutcome.Deleted:
                log.Info($"{prefix}Anzeige claude.ai: abgemeldet, Daten gelöscht.");
                return ("info", HostTexts.ArtifactViewSignedOut);
            case ArtifactSignOutOutcome.Cleared:
                log.Warn($"{prefix}Anzeige claude.ai: abgemeldet, Ordner noch in Benutzung.");
                return ("warn", HostTexts.ArtifactViewSignedOutFolderInUse);
            default:
                log.Error($"{prefix}Anzeige claude.ai: Abmelden nicht abgeschlossen.");
                return ("error", HostTexts.ArtifactViewSignOutIncomplete);
        }
    }
}

internal static class ArtifactDataEraser
{
    /// <summary>So lange wartet das Abmelden auf das Ende des Browserprozesses und der Rückfall auf Einrichten und Leeren.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private const int DeleteAttempts = 3;
    private static readonly TimeSpan DeletePause = TimeSpan.FromMilliseconds(300);

    /// <summary>Ausgang des Rückfalls (Kopf, Schritt 6).</summary>
    private enum Fallback { Cleared, Failed, TimedOut }

    /// <summary>Schritte 4–6 (Kopf). <paramref name="cleared"/>: eine offene Anzeige hat ihre Daten schon geleert
    /// (Hauptfenster). <paramref name="testFolder"/>: Wert von <c>--cockpit-artifact-view-data</c>. <paramref name="closing"/>:
    /// der Aufrufer schließt gerade (dann kein Rückfall). <paramref name="prefix"/>: Vorsatz jeder Protokollzeile (Zentrale
    /// „Zentrale: “, Hauptfenster ""). Wirft nie außer bei null.</summary>
    public static async Task<ArtifactSignOutOutcome> EraseAsync(string folder, string? testFolder, bool cleared, Panel container,
                                                                 string theme, Dispatcher dispatcher, FileLog log,
                                                                 Func<bool> closing, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(closing);
        ArgumentNullException.ThrowIfNull(prefix);
        // 4. Ende des Browserprozesses abwarten, dann 5. den Ordner löschen (Thread-Pool).
        if (!await ArtifactViewEnvironment.ShutdownAsync(Wait))
            log.Warn($"{prefix}Anzeige claude.ai: Browserprozess nach 10 s nicht beendet.");
        var deletable = ArtifactViewRules.DeletableDataFolder(folder, testFolder, ArtifactViewEnvironment.DefaultFolder, Path.GetTempPath());
        var deleted = false;
        if (deletable is null)
            log.Warn($"{prefix}Anzeige claude.ai: Datenordner nicht gelöscht (Pfad nicht zulässig).");
        else
            deleted = await Task.Run(() => DeleteFolder(deletable, log, prefix));
        var outcome = deleted ? ArtifactSignOutOutcome.Deleted
                    : cleared ? ArtifactSignOutOutcome.Cleared
                    : ArtifactSignOutOutcome.Incomplete;
        // 6. Rückfall mit Frist: ein Steuerelement derselben Umgebung leert die Daten.
        if (!deleted && !closing())
        {
            outcome = await ClearWithoutViewAsync(container, folder, theme, dispatcher, log, prefix) switch
            {
                Fallback.Cleared => ArtifactSignOutOutcome.Cleared,
                Fallback.TimedOut => ArtifactSignOutOutcome.Incomplete,
                _ => outcome,
            };
        }
        return outcome;
    }

    /// <summary>Löscht den Datenordner (Thread-Pool; Kopf, Schritt 5): fehlt er, gilt er als gelöscht; nie eine
    /// Verknüpfung; bis zu drei Versuche bei Datei- und Zugriffsfehlern. Ins Protokoll nur Typen. Wirft nie.</summary>
    private static bool DeleteFolder(string folder, FileLog log, string prefix)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var info = new DirectoryInfo(folder);
                if (!info.Exists) return true;
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    log.Warn($"{prefix}Anzeige claude.ai: Datenordner nicht gelöscht (Verknüpfung).");
                    return false;
                }
                info.Delete(recursive: true);
                return !Directory.Exists(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < DeleteAttempts)
            {
                Thread.Sleep(DeletePause);
            }
            catch (Exception ex)
            {
                log.Warn($"{prefix}Anzeige claude.ai: Datenordner nicht gelöscht ({ex.GetType().Name}).");
                return false;
            }
        }
    }

    /// <summary>Rückfall (Kopf, Schritt 6): Steuerelement derselben Umgebung ohne Navigation, sichtbar mit Größe 0, Daten
    /// leeren – höchstens <see cref="Wait"/> –, dann freigeben. Wirft nie.</summary>
    private static async Task<Fallback> ClearWithoutViewAsync(Panel container, string folder, string theme, Dispatcher dispatcher,
                                                              FileLog log, string prefix)
    {
        // Sichtbar mit Größe 0: Das Fenster des Steuerelements entsteht so sicher, und es zeigt nichts.
        var control = new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = 0,
            Height = 0,
            Visibility = Visibility.Visible,
        };
        ArtifactViewHost? host = null;
        try
        {
            try
            {
                WindowTheme.ApplyBackground(control, theme);   // Hintergrund des Farbschemas wie bei den übrigen WebView2
            }
            catch (Exception ex)
            {
                log.Warn($"{prefix}Farbschema der Anzeige nicht angewendet ({ex.GetType().Name}).");
            }
            // Navigiert nie: kein Weg nach außen nötig.
            host = new ArtifactViewHost(control, folder, dispatcher, log, static _ => { });
            container.Children.Add(control);
            var work = InitializeAndClearAsync(host, log, prefix);
            if (await Task.WhenAny(work, Task.Delay(Wait)) != work)
            {
                log.Warn($"{prefix}Anzeige claude.ai: Daten ohne Anzeige nach 10 s nicht geleert.");
                return Fallback.TimedOut;
            }
            return await work ? Fallback.Cleared : Fallback.Failed;
        }
        catch (Exception ex)
        {
            log.Warn($"{prefix}Anzeige claude.ai: Daten ohne Anzeige nicht geleert ({ex.GetType().Name}).");
            return Fallback.Failed;
        }
        finally
        {
            if (host is not null)
                host.Close();   // gibt das WebView2 frei (läuft das Einrichten noch, nach dessen Ende)
            else
                control.Dispose();
            try
            {
                if (control.Parent is Panel panel)
                    panel.Children.Remove(control);
            }
            catch (Exception ex)
            {
                log.Warn($"{prefix}Anzeige claude.ai: Steuerelement nicht aus dem Fenster genommen ({ex.GetType().Name}).");
            }
        }
    }

    /// <summary>Einrichten und Leeren für den Rückfall (UI-Thread); true, wenn geleert. Nach Ablauf der Frist gibt der
    /// Aufrufer den Host frei – das endet hier still (ObjectDisposedException). Wirft nie.</summary>
    private static async Task<bool> InitializeAndClearAsync(ArtifactViewHost host, FileLog log, string prefix)
    {
        try
        {
            if (await host.InitializeAsync() != ArtifactViewGuardResult.Ok) return false;
            await host.ClearDataAsync();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;   // nach Ablauf der Frist freigegeben
        }
        catch (Exception ex)
        {
            log.Warn($"{prefix}Anzeige claude.ai: Daten ohne Anzeige nicht geleert ({ex.GetType().Name}).");
            return false;
        }
    }
}
