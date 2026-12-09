// MainWindow.RecentFolders.cs – Ordnerliste und Sprungliste im Hauptfenster: Ordner nach jedem Start eintragen, Sprungliste
//                               neu setzen
// Stand: 2026-12-06
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private readonly CancellationTokenSource _lifetime = new();   // OnClosed bricht ab (StopLifetime)
    private RecentFoldersRecorder? _recentFolderList;             // Ordnerliste (Core; auch die Zentrale nutzt ihn)

    /// <summary>Ordnerliste dieses Prozesses.</summary>
    private RecentFoldersRecorder RecentFolderList =>
        _recentFolderList ??= new RecentFoldersRecorder(_startup.RecentFoldersPath, _startup.Options?.RecentFoldersFile is not null);

    /// <summary>Launched (UI-Thread, nach einem erfolgreichen Prozessstart): Ordner eintragen, Sprungliste neu setzen.
    /// Wirft nie; Protokoll mit Typ, nie mit Pfaden.</summary>
    private void OnClaudeLaunched()
    {
        try
        {
            _ = RecordLaunchAsync(_startup.WorkingDirectory);
        }
        catch (Exception ex)
        {
            _log.Error($"Ordnerliste: Eintrag nach dem Start nicht angestoßen: {ex.GetType().Name}");
        }
    }

    private async Task RecordLaunchAsync(string folder)
    {
        try
        {
            var written = await RecentFolderList.RecordAsync(folder, DateTimeOffset.UtcNow, _lifetime.Token);
            _log.Info(written
                ? "Ordner in die Ordnerliste eingetragen." // de: Protokoll
                : "Ordnerliste nicht geändert (gesperrt, nicht lesbar oder nicht schreibbar)."); // de: Protokoll
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _log.Error($"Ordnerliste: Eintrag nach dem Start fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        await RefreshJumpListAsync();
    }

    /// <summary>Sprungliste aus der Ordnerliste neu setzen: Lesen und Prüfen im Hintergrund, Apply auf dem UI-Thread.
    /// Nur mit der Standard-Ordnerliste. Wirft nie.</summary>
    private async Task RefreshJumpListAsync()
    {
        if (_closed) return;
        try
        {
            var entries = await RecentFolderList.JumpEntriesAsync(_lifetime.Token);
            if (entries is null)
            {
                _log.Info("Sprungliste nicht gesetzt: Prüf-Ordnerliste.");
                return;
            }
            if (_closed) return;
            CockpitJumpList.Apply(entries, _log);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Fenster geschlossen
        }
        catch (Exception ex)
        {
            _log.Error($"Sprungliste nicht gesetzt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>OnClosed: wartende Listenzugriffe und das Warten auf eine neue Zentrale abbrechen; wirft nie.</summary>
    private void StopLifetime()
    {
        try
        {
            _lifetime.Cancel();
        }
        catch (Exception ex)
        {
            _log.Warn($"Hauptfenster: Abbruch der Hintergrundarbeit gescheitert ({ex.GetType().Name}).");
        }
    }
}
