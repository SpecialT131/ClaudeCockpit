// MainWindow.CentralArtifact.cs – das Cockpit und die Reiter der Anzeige claude.ai in der Zentrale
// Stand: 2026-12-06
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    /// <summary>So lange wartet das Abmelden höchstens darauf, dass die Zentrale ihre Reiter freigibt.</summary>
    private static readonly TimeSpan CentralSignOutWait = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan CentralSignOutPoll = TimeSpan.FromMilliseconds(150);

    private const string CentralArtifactKeyWait = "Reiter der Zentrale"; // de: Protokoll

    private bool _centralArtifactSending;   // eine Zustellung an die Zentrale läuft (nur UI-Thread)
    private readonly CentralArtifactFlights _centralArtifactFlights = new();   // laufende Sprünge, je Link einer (nur UI-Thread)

    // ── „Als Reiter in der Zentrale öffnen“ ─────────────────────────────────────────────────────────────────────────

    void IRouterWindow.ArtifactTabToCentral(string key) => OpenArtifactInCentral(key);

    /// <summary>Warum gerade nichts an die Zentrale geht (fester Text), null = es geht.</summary>
    private string? CentralArtifactRefusal() =>
        ArtifactViewClosing ? "das Cockpit schließt" // de: Protokoll
        : !_config.ArtifactsInApp ? "Einstellung aus" // de: Protokoll
        : _artifactSigningOut ? "Abmelden läuft" // de: Protokoll
        : _startup.Options is null || _startup.CockpitsFolder is null ? "keine Startoptionen" // de: Protokoll
        : _centralArtifactSending ? "eine Zustellung läuft schon" // de: Protokoll
        : null;

    private void OpenArtifactInCentral(string key)
    {
        try
        {
            if (CentralArtifactRefusal() is { } refusal)
            {
                _log.Info($"Anzeige claude.ai: Reiter in der Zentrale verworfen ({refusal}).");
                return;
            }
            if (LookupArtifact(key) is not { Deleted: false } entry || !ArtifactLinks.TryNormalize(entry.Url, out var url))
            {
                _log.Info("Anzeige claude.ai: Eintrag unbekannt oder gelöscht; keine Anforderung an die Zentrale.");
                return;
            }
            SendArtifactToCentral(entry.Key, url, entry.Title, startIfMissing: true);
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Reiter in der Zentrale nicht angefordert ({ex.GetType().Name}).");
        }
    }

    /// <summary>Wunsch ablegen und die Zentrale bitten (Kopf, „Ablauf der Zustellung“); ohne laufende Zentrale mit
    /// <paramref name="startIfMissing"/> eine starten. Beginnt auf dem UI-Thread, die Arbeit im Thread-Pool; wirft nie.</summary>
    private void SendArtifactToCentral(string key, string url, string? title, bool startIfMissing)
    {
        if (_startup.CockpitsFolder is not { } folder || _startup.Options is not { } options || _centralArtifactSending) return;
        _centralArtifactSending = true;
        _ = DeliverAsync();

        async Task DeliverAsync()
        {
            try
            {
                var central = await Task.Run(() => FindRunningCentral(folder));
                var delivered = await Task.Run(() => DeliverToCentral(folder, options, central, key, url, title, startIfMissing,
                                                                     "Anzeige claude.ai: Reiter in der Zentrale angefordert.")); // de: Protokoll
                if (!delivered && startIfMissing && !_closed && !_artifactSigningOut && _sink is { } sink && _host.IsPageLoaded)
                    sink.Send(HostMessages.Banner("warn", HostTexts.ArtifactTabToCentralFailed, "artifact-tab-central"));
            }
            catch (Exception ex)
            {
                _log.Error($"Anzeige claude.ai: Reiter in der Zentrale nicht angefordert ({ex.GetType().Name}).");
            }
            finally
            {
                _centralArtifactSending = false;   // zurück auf dem UI-Thread (await ohne ConfigureAwait(false))
            }
        }
    }

    private static CockpitStatus? FindRunningCentral(string folder) =>
        CentralHandoff.FindCentral(CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false));

    /// <summary>Thread-Pool: Tasten abwarten, Wunsch ablegen, Befehl 13 an <paramref name="central"/> oder – mit
    /// <paramref name="startIfMissing"/> – eine neue Zentrale starten. true, wenn die Zentrale den Wunsch bekommen kann
    /// (Befehl angekommen oder Zentrale gestartet). <paramref name="onCtrlHeld"/> läuft einmal (Thread-Pool), wenn sie wirklich auf
    /// das Loslassen von Strg wartet (Kopf, „Wartefall“). Wirft nie.</summary>
    private bool DeliverToCentral(string folder, LaunchOptions? options, CockpitStatus? central, string key, string url,
                                  string? title, bool startIfMissing, string sentLine, Action? onCtrlHeld = null)
    {
        try
        {
            if (central is null && !startIfMissing) return false;
            HeldKeys.WaitForEnterAndSpaceRelease(CentralArtifactKeyWait, _log);
            HeldKeys.WaitForRelease(KeyRelease.Ctrl, CentralArtifactKeyWait, _log, onCtrlHeld);
            if (Volatile.Read(ref _artifactSigningOut))   // das Warten auf die Tasten kann dauern: ein Abmelden hat inzwischen begonnen
            {
                _log.Info("Anzeige claude.ai: Zustellung an die Zentrale verworfen (Abmelden läuft).");
                return false;
            }
            if (!CentralArtifactRequest.Save(folder, new CentralArtifactRequestData(key, url, title, TimeProvider.System.GetUtcNow())))
            {
                _log.Warn("Anzeige claude.ai: Wunsch an die Zentrale nicht gespeichert.");
                return false;
            }
            if (Volatile.Read(ref _artifactSigningOut))   // unmittelbar vor dem Senden noch einmal (Save lag dazwischen)
            {
                CentralArtifactRequest.Discard(folder);
                _log.Info("Anzeige claude.ai: Zustellung an die Zentrale verworfen (Abmelden läuft).");
                return false;
            }
            if (central is not null && CentralChannel.Send(central.Hwnd, central.Pid, CentralCommand.CentralShowArtifact))
            {
                _log.Info(sentLine);
                return true;
            }
            if (!startIfMissing || options is null)
            {
                CentralArtifactRequest.Discard(folder);   // Rückfall im Cockpit: den Wunsch nicht für eine spätere Zentrale liegen lassen
                return false;
            }
            var launcher = new HandoffLauncher(_log);
            if (!launcher.Start(CentralOpen.StartArguments(options), out var started) || started is null)
            {
                CentralArtifactRequest.Discard(folder);
                _log.Warn("Anzeige claude.ai: Zentrale für einen Reiter nicht gestartet.");
                return false;
            }
            using (started)
                _log.Info("Anzeige claude.ai: Zentrale gestartet für einen Reiter.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Zustellung an die Zentrale gescheitert ({ex.GetType().Name}).");
            return false;
        }
    }

    // ── Sprung in die Zentrale ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Zeigt das Artefakt in der Zentrale, wenn es dort schon als Reiter steht; sonst im Cockpit selbst (danach
    /// <paramref name="afterLocal"/>). Beginnt auf dem UI-Thread; der Aufrufer wartet nicht. Wirft nie.</summary>
    private void ShowArtifactJumpingOrLocal(string key, string url, string? title, Action? afterLocal)
    {
        if (_startup.Options is null || _startup.CockpitsFolder is not { } folder
            || !ArtifactLinks.TryNormalize(url, out var normalized))
        {
            ShowArtifactLocal(key, url, title, afterLocal);
            return;
        }
        // Mehrfachklick (2026-12-01): läuft zu diesem Link schon ein Sprung (er wartet etwa auf das Loslassen von Strg), zeigt
        // der laufende dasselbe. Sonst belegte jeder Klick einen Pool-Thread und schickte der Zentrale einen eigenen Befehl.
        if (_centralArtifactFlights.Begin(normalized, afterLocal) is not { } flight)
        {
            if (_centralArtifactFlights.TakeWaitHint(normalized))
                ShowCentralWaitHint();   // der laufende wartet wirklich auf Strg: einmal je Sprung sagen (Kopf, „Wartefall“)
            return;
        }
        _ = JumpAsync();

        async Task JumpAsync()
        {
            var jumped = false;
            try
            {
                jumped = await Task.Run(() =>
                {
                    var tabs = CentralArtifactTabsFile.Load(folder);
                    if (tabs is null) return false;   // billig zuerst: keine Reiter, kein Sprung
                    var entries = CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false);
                    return CentralArtifactJump.Target(entries, tabs, key, normalized) is { } central
                           && DeliverToCentral(folder, null, central, key, normalized, title, startIfMissing: false,
                                               "Anzeige claude.ai: Sprung in die Zentrale.", onCtrlHeld: NoteWaiting); // de: Protokoll
                });
            }
            catch (Exception ex)
            {
                _log.Error($"Anzeige claude.ai: Sprung in die Zentrale gescheitert ({ex.GetType().Name}).");
            }
            finally
            {
                if (_centralArtifactFlights.End(flight))   // zurück auf dem UI-Thread (await ohne ConfigureAwait(false))
                    ClearCentralWaitHint();
            }
            // Zurück auf dem UI-Thread. Das Cockpit hat sich inzwischen vielleicht geändert: dann nicht mehr zeigen.
            if (jumped || ArtifactOpenRefusal() is not null) return;
            try
            {
                ShowArtifactLocal(key, url, title, flight.AfterLocal);
            }
            catch (Exception ex)
            {
                _log.Error($"Anzeige claude.ai: Anzeige im Cockpit gescheitert ({ex.GetType().Name}).");
            }
        }

        // Thread-Pool: Der Sprung wartet jetzt auf das Loslassen von Strg (Kopf, „Wartefall“).
        void NoteWaiting() => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_centralArtifactFlights.Waiting(flight))
                ShowCentralWaitHint();
        }));
    }

    /// <summary>Hinweis „sobald du Strg loslässt“ an die Hauptseite (Kopf, „Wartefall“); wirft nie (Senke).</summary>
    private void ShowCentralWaitHint()
    {
        if (!ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
            sink.Send(HostMessages.Banner("info", HostTexts.ArtifactCentralWait, HostMessages.ArtifactCentralWaitScope));
    }

    /// <summary>Der wartende Sprung ist zu Ende: den Hinweis wieder entfernen; wirft nie (Senke).</summary>
    private void ClearCentralWaitHint()
    {
        if (!ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
            sink.Send(HostMessages.BannerClear(HostMessages.ArtifactCentralWaitScope));
    }

    // ── Abmelden ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Vor dem Löschen der Daten (Kopf, „Abmelden“): die Zentrale gibt ihre Reiter frei, höchstens 5 s warten; ohne
    /// erreichbare Zentrale löscht das Cockpit die Reiterdatei selbst. Wirft nie.</summary>
    private async Task SignOutCentralArtifactsAsync()
    {
        if (_startup.CockpitsFolder is not { } folder) return;
        try
        {
            await Task.Run(() => SignOutCentralArtifacts(folder));
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Abmelden: Zentrale nicht gefragt ({ex.GetType().Name}).");
        }
    }

    /// <summary>Thread-Pool: der Ablauf nach CentralArtifactSignOutPlan.Decide. Wirft nie (der Aufrufer fängt).</summary>
    private void SignOutCentralArtifacts(string folder)
    {
        var central = FindRunningCentral(folder);
        var step = CentralArtifactSignOutPlan.Decide(central is not null, asked: false, delivered: false, emptyInTime: false);
        if (step == CentralArtifactSignOutStep.DeleteFile)
        {
            // Unmittelbar vor dem Löschen noch einmal suchen: eine Zentrale, die inzwischen läuft, schriebe die Datei neu.
            central = FindRunningCentral(folder);
            step = CentralArtifactSignOutPlan.Decide(central is not null, asked: false, delivered: false, emptyInTime: false);
        }
        if (step == CentralArtifactSignOutStep.AskCentral && central is not null)
        {
            HeldKeys.WaitForEnterAndSpaceRelease(CentralArtifactKeyWait, _log);
            HeldKeys.WaitForRelease(KeyRelease.Ctrl, CentralArtifactKeyWait, _log);
            var delivered = CentralChannel.Send(central.Hwnd, central.Pid, CentralCommand.CentralArtifactSignOut);
            var empty = false;
            if (delivered)
            {
                var waited = System.Diagnostics.Stopwatch.StartNew();
                while (!empty && waited.Elapsed < CentralSignOutWait)
                {
                    if (CentralArtifactTabsFile.Load(folder) is not { Tabs.Count: > 0 })
                        empty = true;
                    else
                        Thread.Sleep(CentralSignOutPoll);
                }
            }
            else
            {
                _log.Info("Anzeige claude.ai: Abmelden: Befehl an die Zentrale nicht angekommen.");
            }
            step = CentralArtifactSignOutPlan.Decide(FindRunningCentral(folder) is not null, asked: true, delivered, empty);
        }
        switch (step)
        {
            case CentralArtifactSignOutStep.Done:
                _log.Info("Anzeige claude.ai: Abmelden: Die Zentrale hat ihre Reiter freigegeben.");
                break;
            case CentralArtifactSignOutStep.DeleteFile:
                if (CentralArtifactTabsFile.Delete(folder))
                    _log.Info("Anzeige claude.ai: Abmelden: keine Zentrale erreichbar, Reiterdatei gelöscht.");
                else
                    _log.Warn("Anzeige claude.ai: Abmelden: keine Zentrale erreichbar, Reiterdatei nicht gelöscht.");
                break;
            case CentralArtifactSignOutStep.LeaveStanding:
                _log.Warn("Anzeige claude.ai: Abmelden: Die Zentrale hat ihre Reiter nicht in 5 s freigegeben; Reiterdatei bleibt.");
                break;
        }
    }
}
