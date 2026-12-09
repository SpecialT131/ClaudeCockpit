// MainWindow.ArchiveFolder.cs – Archiv im Hauptfenster: Knopf „Ordner wählen …“ der Hinweisleiste „zu wenig Platz“ und Warnsymbol
//                              am Knopf „Archiv“ der Statusleiste (archive-alert)
// Stand: 2026-12-06
using System.IO;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;
using Microsoft.Win32;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private string? _archiveAlert;   // letzter Grund des Warnsymbols (room, space, null = keins); unter _archiveBannerGate

    // ── Knopf „Ordner wählen …“ der Hinweisleiste ─────────────────────────────────────────────────────────

    /// <summary>banner-action archive-folder (UI-Thread, aus dem Router über IRouterWindow.BannerAction): erst nach dem Loslassen
    /// der Eingabetaste weiter (Kopf). <paramref name="data"/> ist nach dem Parser immer <c>default</c>.</summary>
    private void OnArchiveFolderAction(string data)
    {
        if (!string.Equals(data, "default", StringComparison.Ordinal))
        {
            _log.Info("Hinweisleiste: Ordner wählen – unbekanntes Ziel verworfen.");
            return;
        }
        if (_closeState != CloseState.Open || _closed) return;
        _ = WaitThenChooseArchiveFolderAsync();
    }

    private async Task WaitThenChooseArchiveFolderAsync()
    {
        try
        {
            await Task.Run(() => HeldKeys.WaitForEnterRelease("Ordner wählen", _log)).ConfigureAwait(false); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Warn($"Hinweisleiste: Ordner wählen – Warten auf das Loslassen der Eingabetaste gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(ChooseArchiveFolderFromBanner));
        }
        catch (Exception ex)
        {
            _log.Warn($"Hinweisleiste: Ordner wählen – nicht mehr möglich ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread, über den Dispatcher nach dem Loslassen (Kopf): ohne Platzmangel nur das Archivfenster, sonst die
    /// Ordnerwahl von Windows für den Standardort. Wirft nie.</summary>
    private void ChooseArchiveFolderFromBanner()
    {
        try
        {
            if (_closeState != CloseState.Open || _closed) return;
            if (_archive.Status.Room is null)
            {
                OpenOrFocusArchiveWindow();
                _log.Info("Hinweisleiste: Ordner wählen – Archivfenster geöffnet.");
                return;
            }
            var start = _archive.DefaultFolder;
            var dialog = new OpenFolderDialog
            {
                Title = CockpitTexts.Current.ArchiveFolderDialogTitle,
                InitialDirectory = Path.GetDirectoryName(start) ?? start,   // Elternordner des Standardorts
            };
            if (dialog.ShowDialog(this) != true) return;
            _ = ApplyBannerArchiveFolderAsync(dialog.FolderName);
        }
        catch (Exception ex)
        {
            _log.Error($"Hinweisleiste: Ordner wählen gescheitert: {ex.GetType().Name}");
        }
    }

    /// <summary>Gewählten Ordner prüfen (Thread-Pool) und als Standardort schreiben (Kopf). Läuft auf dem UI-Thread weiter.</summary>
    private async Task ApplyBannerArchiveFolderAsync(string chosen)
    {
        try
        {
            var roots = _archive.ClaudeRoots;
            var error = await Task.Run(() => ArchiveFolderChoice.Check(chosen, roots));
            if (error is not null)
            {
                _log.Info("Hinweisleiste: Ordner wählen – Ordner abgelehnt (Pfadregel).");
                ShowArchiveNotice("warn", error);
                return;
            }
            var target = ArchiveLocations.CleanFolder(chosen)!;
            var suggested = _archive.DefaultFolder;   // UI-Thread; das Lambda unten läuft auf dem Thread-Pool
            string? reason;
            try
            {
                // im Zustand „zu wenig Platz“ liegt am Standardort kein Archiv – keine Frage. Den geltenden Ort rechnet das
                // Lambda erst beim Schreiben (Thread-Pool, HasArchive liest die Platte): hat ein anderes Cockpit inzwischen einen
                // archive.folder mit Archiv gesetzt, wird er früherer Ort statt still überschrieben.
                reason = await ArchiveFolderChoice.SaveAsync(_config,
                    c => ArchiveConfigEdit.SetDefault(c, ArchiveConfigEdit.EffectiveDefault(c, suggested, ArchiveRequests.HasArchive), target, moved: false, ArchiveRequests.HasArchive));
            }
            catch (Exception ex)
            {
                _log.Error($"Hinweisleiste: Ablageorte nicht gespeichert: {ex.GetType().Name}");
                reason = ex.GetType().Name;
            }
            if (reason is not null)
            {
                _log.Warn("Hinweisleiste: Ablageort nicht gespeichert.");
                ShowArchiveNotice("warn", HostTexts.ArchiveLocationsNotSaved(reason));
                return;
            }
            _log.Info("Hinweisleiste: Ablageort gewählt (Standard).");
        }
        catch (Exception ex)
        {
            _log.Error($"Hinweisleiste: Ordner wählen gescheitert: {ex.GetType().Name}");
        }
    }

    /// <summary>Hinweis an die geladene Hauptseite (UI-Thread); ohne Seite oder beim Schließen nichts.</summary>
    private void ShowArchiveNotice(string level, string text)
    {
        if (_closed || _closeState != CloseState.Open || _sink is not { } sink || !_host.IsPageLoaded) return;
        sink.Send(HostMessages.Banner(level, text));
    }

    // ── Warnsymbol am Knopf „Archiv“ (6.5) ─────────────────────────────────────────────────────────────────────

    /// <summary>Thread-Pool (aus OnArchiveStatus): Grund des Warnsymbols rechnen; nur bei einer Änderung über den Dispatcher an die
    /// Hauptseite. Wirft nie.</summary>
    private void OfferArchiveAlert(ArchiveStatus status)
    {
        try
        {
            var alert = ArchiveSchedule.Alert(status);
            lock (_archiveBannerGate)
            {
                if (string.Equals(alert, _archiveAlert, StringComparison.Ordinal)) return;
                _archiveAlert = alert;
            }
            _log.Info($"Archiv: Warnsymbol {alert ?? "aus"}.");
            _ = Dispatcher.BeginInvoke(new Action(SendArchiveAlert));
        }
        catch (Exception ex)
        {
            _log.Warn($"Archiv: Warnsymbol nicht weitergereicht ({ex.GetType().Name}).");
        }
    }

    /// <summary>UI-Thread: den neuesten Grund als archive-alert an die geladene Hauptseite (auch aus dem Handschlag). Wirft nie.</summary>
    private void SendArchiveAlert()
    {
        try
        {
            if (_closed || _closeState != CloseState.Open || _sink is not { } sink || !_host.IsPageLoaded) return;
            string? alert;
            lock (_archiveBannerGate)
                alert = _archiveAlert;
            sink.Send(HostMessages.ArchiveAlert(alert));
        }
        catch (Exception ex)
        {
            _log.Warn($"Archiv: Warnsymbol nicht gesendet ({ex.GetType().Name}).");
        }
    }
}
