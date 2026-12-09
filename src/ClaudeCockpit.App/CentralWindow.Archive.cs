// CentralWindow.Archive.cs – Archivfenster der Zentrale: nur lesen, am Agenten der ersten Fundstelle („Im Archiv öffnen“)
// Stand: 2026-12-07
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private const string ArchiveLine = "Archivfenster: ";             // nach LogPrefix: „Zentrale: Archivfenster: …“
    private const string ArchiveKeyWait = "Zentrale: Archivfenster";   // fester Name der Zeilen von HeldKeys   // de: Protokoll
    private static string CentralArchiveFolder => WindowTexts.Current.Hub;   // Titel „Archiv – Zentrale – Claude Cockpit“ (englisch „Hub“)

    // Nur UI-Thread (Kopf).
    private ArchiveWindow? _archiveWindow;               // höchstens eines
    private CentralArchiveSource? _archiveSource;        // seine Lesequelle (gibt Closed frei)
    private WindowPlacement? _sessionArchivePlacement;   // eigene Lage dieser Sitzung: nur im Prozess, null = keine
    private bool _archiveOpening;                        // ein Wunsch wird gerade bearbeitet (Warten, Orte, Öffnen bzw. nach vorn)
    private (string Key, string? Query)? _archiveWish;   // der letzte Wunsch (Schlüssel, Suchtext) während des Öffnens

    /// <summary>Die Zentrale schließt (Kopf): nichts wird mehr geöffnet.</summary>
    private bool ArchiveWindowClosing => IsClosed || _closing || _closingSideWindows;

    /// <summary>archive-agent der Seite („Im Archiv öffnen“ mit dem Schlüssel der ersten Fundstelle und dem Suchtext; Kopf). Wirft nie.</summary>
    internal void OpenArchiveAt(string key, string? query)
    {
        try
        {
            if (ArchiveWindowClosing)
            {
                Log.Info($"{LogPrefix}{ArchiveLine}Öffnen verworfen (die Zentrale schließt).");
                return;
            }
            if (!WebMessageParser.IsValidArchiveKey(key))
            {
                Log.Warn($"{LogPrefix}{ArchiveLine}Schlüssel ungültig; nichts geöffnet.");
                return;
            }
            _archiveWish = (key, query);   // der letzte Wunsch gilt
            if (_archiveOpening) return;   // das laufende Öffnen springt danach zu diesem Wunsch
            _archiveOpening = true;
            _ = OpenArchiveAsync();
        }
        catch (Exception ex)
        {
            LogFailure("Öffnen des Archivfensters", ex);   // de: Protokoll
        }
    }

    /// <summary>Tasten los, dann nach vorn und springen bzw. Orte nur lesend öffnen und das Fenster zeigen (Kopf). Wirft nie.</summary>
    private async Task OpenArchiveAsync()
    {
        var log = Log;
        try
        {
            await WaitArchiveKeysAsync();
            if (ArchiveWindowClosing) return;
            if (_archiveWindow is { } open)
            {
                open.BringToFront();
                if (_archiveWish is { } again) open.GoTo(again.Key, again.Query);
                return;
            }
            if (_startup.Options is null)
            {
                Log.Warn($"{LogPrefix}{ArchiveLine}ohne gültige Startoptionen nicht geöffnet.");
                Banner("info", HostTexts.CentralArchiveUnreadable);
                return;
            }
            var config = Config;
            var projectsDir = _projectsDir;
            var archiveDefault = _startup.ArchiveDefaultFolder;
            var (folders, roots) = await Task.Run(() => ArchivePlaces(config, projectsDir, archiveDefault));
            if (ArchiveWindowClosing) return;   // nichts öffnen; der Wunsch fällt im finally weg
            var source = await CentralArchiveSource.OpenAsync(folders, roots, archiveDefault, log);
            if (source is null)
            {
                if (ArchiveWindowClosing) return;
                Log.Info($"{LogPrefix}{ArchiveLine}kein Ablageort lesbar; nichts geöffnet.");
                Banner("info", HostTexts.CentralArchiveUnreadable);   // kein Fenster
                return;
            }
            // Ein zweiter Wunsch während des Öffnens: seine Tasten könnten noch gehalten sein (Thread-Pool, nie der UI-Thread).
            await WaitArchiveKeysAsync();
            if (ArchiveWindowClosing)
            {
                _ = source.DisposeAsync();   // Thread-Pool, nie abgewartet
                return;
            }
            ShowArchiveWindow(source);
        }
        catch (Exception ex)
        {
            LogFailure("Öffnen des Archivfensters", ex);   // de: Protokoll
            if (!ArchiveWindowClosing && _archiveWindow is null)
                Guarded("Hinweis „Archiv nicht lesbar“", () => Banner("info", HostTexts.CentralArchiveUnreadable));   // nie still nichts   // de: Protokoll
        }
        finally
        {
            _archiveOpening = false;
            _archiveWish = null;
        }
    }

    /// <summary>Wartet auf dem Thread-Pool, bis Eingabe und Leertaste los sind (Kopf); wartet nur, wenn eine gehalten ist. Wirft nie.</summary>
    private async Task WaitArchiveKeysAsync()
    {
        var log = Log;
        try
        {
            await Task.Run(() => HeldKeys.WaitForEnterAndSpaceRelease(ArchiveKeyWait, log));
        }
        catch (Exception ex)
        {
            log.Warn($"{CentralPrefix}{ArchiveLine}Warten auf das Loslassen der Tasten gescheitert ({ex.GetType().Name}).");
        }
    }

    /// <summary>Neues Archivfenster mit der Quelle (Kopf, „ShowArchiveWindow“): Lage, Fenster ohne Werkzeuge, Sprung, ShowByHand,
    /// Protokoll. Ein Fehler schließt das halb angelegte Fenster und gibt die Quelle frei. Wirft nie.</summary>
    private void ShowArchiveWindow(CentralArchiveSource source)
    {
        ArchiveWindow? created = null;
        try
        {
            var frame = WindowPosition.FrameBounds(Hwnd) ?? ScreenList.WindowRect(Hwnd)
                        ?? new PixelRect(Placement.Left, Placement.Top, Placement.Left + Placement.Width, Placement.Top + Placement.Height);
            var (placement, rule) = AgentWindowPlacement.Choose(
                _sessionArchivePlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultCentralArchiveWindowPath, Log),
                ScreenList.Query(), frame);
            created = new ArchiveWindow(source, null, Config, placement, Log, _files, CentralArchiveFolder,
                                        WindowPlacementStore.DefaultCentralArchiveWindowPath, onReady: static () => { });
            var opened = created;
            created.Closed += (_, _) => OnArchiveWindowClosed(opened, source);
            _archiveWindow = created;
            _archiveSource = source;
            if (_archiveWish is { } wish)
                created.GoTo(wish.Key, wish.Query);   // geht nach dem Handschlag der Seite hinaus (wirft nie)
            created.ShowByHand();                     // aktiviert; den Fokus legt FocusAfterActivation des Fensters
            Log.Info($"{LogPrefix}{ArchiveLine}geöffnet ({rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}; {source.Places} Orte).");
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArchiveLine}nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            if (ReferenceEquals(_archiveWindow, created))
            {
                _archiveWindow = null;
                _archiveSource = null;
            }
            try
            {
                created?.Close();
            }
            catch (Exception closeEx)
            {
                Log.Warn($"{LogPrefix}{ArchiveLine}nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
            }
            _ = source.DisposeAsync();   // Thread-Pool; ein zweites Freigeben aus Closed tut nichts
        }
    }

    /// <summary>Closed des Fensters (Kopf, „Fenster zu“): abmelden, eigene Lage dieser Sitzung, Quelle frei (Thread-Pool). Wirft nie.</summary>
    private void OnArchiveWindowClosed(ArchiveWindow window, CentralArchiveSource source)
    {
        try
        {
            if (ReferenceEquals(_archiveWindow, window))
            {
                _archiveWindow = null;
                _archiveSource = null;
            }
            if (!ArchiveWindowClosing && window.ClosedPlacement is { } placement && !window.ClosedAfterError)
                _sessionArchivePlacement = placement;
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArchiveLine}Abmelden nach dem Schließen gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        _ = source.DisposeAsync();   // Thread-Pool: ArchiveIndex.Dispose wartet auf laufende Anfragen; nie abgewartet, wirft nicht
    }

    /// <summary>Neue Konfiguration (Menü ⚙, config.json): Thema und config an das offene Fenster. Wirft nie.</summary>
    private void ApplyArchiveWindowConfig() => _archiveWindow?.ApplyConfig(Config);

    /// <summary>Closing der Zentrale (Kopf; der Merker _closingSideWindows ist schon gesetzt): das Fenster zu, Closed gibt die Orte
    /// frei. Wirft nie.</summary>
    private void CloseArchiveWindowForExit()
    {
        if (_archiveWindow is not { } window) return;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArchiveLine}beim Schließen der Zentrale nicht geschlossen ({ex.GetType().Name}).");
        }
    }

    /// <summary>Closed der Zentrale: eine übrige Quelle freigeben (normal schon im Closed des Fensters; Thread-Pool, ohne Warten).</summary>
    private void ReleaseArchiveAtExit()
    {
        if (_archiveSource is not { } source) return;
        _archiveSource = null;
        _ = source.DisposeAsync();
    }
}
