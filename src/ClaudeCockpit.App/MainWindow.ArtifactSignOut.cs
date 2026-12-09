// MainWindow.ArtifactSignOut.cs – „claude.ai im Cockpit: abmelden und Daten löschen“ (Menü ⚙) im Hauptfenster
// Stand: 2026-11-25
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private bool _artifactSigningOut;   // „abmelden und Daten löschen“ läuft (nur UI-Thread)

    /// <summary>„claude.ai im Cockpit: abmelden und Daten löschen“ (Kopf). Wirft nie.</summary>
    private async Task SignOutArtifactViewAsync()
    {
        if (_artifactSigningOut)
        {
            _log.Info("Anzeige claude.ai: Abmelden läuft schon; zweites Abmelden ignoriert.");
            return;
        }
        if (ArtifactViewClosing)
        {
            _log.Info("Anzeige claude.ai: Abmelden ignoriert: Das Fenster schließt gerade.");
            return;
        }
        _artifactSigningOut = true;
        try
        {
            var folder = ArtifactViewData;
            var cleared = false;
            await SignOutCentralArtifactsAsync();
            if (ArtifactViewClosing) return;
            // 2. Ein eingerichtetes Steuerelement leert die Daten seines Profils.
            if (_artifactView is { } open && _artifactViewReady)
            {
                try
                {
                    await open.ClearDataAsync();
                    cleared = true;
                }
                catch (Exception ex)
                {
                    _log.Warn($"Anzeige claude.ai: Daten der offenen Anzeige nicht geleert ({ex.GetType().Name}).");
                }
            }
            // 3. Anzeige zu, der Hinweis vor der ersten Anmeldung gilt wieder; danach das Fenster.
            var before = _artifactSession.Status;
            ReleaseCurrentTarget();
            _artifactSession.SignedOut();
            CloseArtifactWindow();
            ArtifactStateChanged(before);
            // 4.–6. Browserprozess abwarten, Ordner löschen, sonst Rückfall (Hosting/ArtifactDataEraser.cs).
            var outcome = await ArtifactDataEraser.EraseAsync(folder, _startup.Options?.ArtifactViewData, cleared,
                                                              WebViewContainer, _config.Theme, Dispatcher, _log,
                                                              () => ArtifactViewClosing);
            ReportSignOut(outcome);
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Abmelden gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
            ReportSignOut(ArtifactSignOutOutcome.Incomplete);
        }
        finally
        {
            _artifactSigningOut = false;
        }
    }

    /// <summary>Ergebnis des Abmeldens (Kopf, Schritt 7): Zeile und Hinweisleiste. Wirft nie.</summary>
    private void ReportSignOut(ArtifactSignOutOutcome outcome)
    {
        try
        {
            var (level, text) = ArtifactSignOutReport.Log(outcome, _log);
            if (!ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner(level, text));
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Ergebnis des Abmeldens nicht gemeldet ({ex.GetType().Name}).");
        }
    }
}
