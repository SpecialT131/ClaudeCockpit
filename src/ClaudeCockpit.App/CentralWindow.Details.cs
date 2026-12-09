// CentralWindow.Details.cs – Wege der Detailseite in der Zentrale: „📁 Explorer“, „⧉ Kennung kopieren“, „Letzte Nachrichten“
//                            und das Speichern der Ansicht (Ordnung der Liste, Zeitraum, „Nur aktive“)
// Stand: 2026-12-07
using System.Diagnostics;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private readonly ConfigSaveQueue _centralPrefsSaves;
    private string? _artifactsSortChosen;   // zuletzt in diesem Fenster gewählte Sortierung
    private readonly FailureLogGate _revealLog = new(first: 10);
    private readonly FailureLogGate _copyLog = new(first: 10);
    private readonly FailureLogGate _messagesOkLog = new(first: 10);
    private readonly FailureLogGate _messagesMissingLog = new();
    private readonly FailureLogGate _messagesFailedLog = new();

    // Nur UI-Thread.
    private CancellationTokenSource? _messagesReading;   // laufendes Lesen der „Letzten Nachrichten“ (die neueste Anfrage gewinnt)

    // ── central-reveal ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>„📁 Explorer“ (Kopf): der Weg von reveal-file.</summary>
    private void RevealFolder(string cwd)
    {
        if (IsClosed || _closing) return;
        if (_revealLog.ShouldLog()) Log.Info($"{LogPrefix}„📁 Explorer“ angefordert.");
        WithReply(reply => _files.Reveal(cwd, reply));
    }

    // ── central-copy-id ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>„⧉ Kennung kopieren“ (Kopf): nur die Zwischenablage.</summary>
    private void CopySessionId(string sessionId)
    {
        if (IsClosed || _closing) return;
        if (ClipboardAccess.SetText(sessionId, Log) && _copyLog.ShouldLog())
            Log.Info($"{LogPrefix}Kennung in die Zwischenablage gelegt.");
    }

    // ── central-messages ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>„Letzte Nachrichten“ aufgeklappt (Kopf): ein laufendes Lesen abbrechen, neu lesen, Antwort an diese Seite.</summary>
    private void RequestRecentMessages(string sessionId)
    {
        if (IsClosed || _closing) return;
        _messagesReading?.Cancel();
        _messagesReading = null;
        if (_startup.Options is null)
        {
            if (_messagesFailedLog.ShouldLog()) Log.Warn($"{LogPrefix}Letzte Nachrichten: ohne gültige Startoptionen nicht gelesen.");
            WithReply(reply => reply.Send(HostMessages.CentralMessages(sessionId, [], CentralMessagesErrors.Failed)));
            return;
        }
        var projectDir = _book.Find(sessionId)?.ProjectDir;
        var projectsDir = _projectsDir;
        var config = Config;
        WithReply(reply =>
        {
            var reading = CancellationTokenSource.CreateLinkedTokenSource(_sessionsLifetime.Token);   // gibt das Lesen frei
            _messagesReading = reading;
            _ = ReadRecentMessagesAsync(sessionId, projectDir, projectsDir, config, reading, reply);
        });
    }

    /// <summary>Lesen im Thread-Pool, Antwort auf dem UI-Thread; abgebrochen (neuere Anfrage, Schließen) → keine Antwort.
    /// Wirft nie.</summary>
    private async Task ReadRecentMessagesAsync(string sessionId, string? projectDir, string? projectsDir, CockpitConfig config,
                                               CancellationTokenSource reading, IBridgeSink reply)
    {
        var clock = Stopwatch.StartNew();
        CentralRecentResult result;
        try
        {
            var token = reading.Token;
            var archiveDefault = _startup.ArchiveDefaultFolder;
            result = await Task.Run(() =>
            {
                var (folders, roots) = ArchivePlaces(config, projectsDir, archiveDefault);
                return CentralRecentMessages.Load(sessionId, projectsDir, projectDir, folders, roots, token);
            }, token);
        }
        catch (OperationCanceledException) when (reading.IsCancellationRequested)
        {
            return;   // neuere Anfrage oder das Fenster schließt
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Letzte Nachrichten nicht gelesen: {ex.GetType().Name}\n{ex.StackTrace}");
            result = new CentralRecentResult([], CentralMessagesErrors.Failed, CentralRecentSource.None);
        }
        finally
        {
            if (ReferenceEquals(_messagesReading, reading)) _messagesReading = null;
            reading.Dispose();
        }
        try
        {
            if (IsClosed || _closing) return;
            LogRecentMessages(result, clock.ElapsedMilliseconds);
            reply.Send(HostMessages.CentralMessages(sessionId, result.Items, result.Error));
        }
        catch (Exception ex)
        {
            LogFailure("Antwort „Letzte Nachrichten“", ex);   // de: Protokoll
        }
    }

    /// <summary>Feste Zeilen je Ausgang (Kopf), ohne Pfad, Titel oder Kennung.</summary>
    private void LogRecentMessages(CentralRecentResult result, long milliseconds)
    {
        switch (result.Error)
        {
            case null when _messagesOkLog.ShouldLog():
                var source = result.Source == CentralRecentSource.Archive ? "Archiv" : "Claudes Ordner";   // de: Protokoll
                Log.Info($"{LogPrefix}Letzte Nachrichten gelesen ({result.Items.Count} Einträge, {source}, {milliseconds} ms).");
                break;
            case CentralMessagesErrors.NotFound when _messagesMissingLog.ShouldLog():
                Log.Info($"{LogPrefix}Letzte Nachrichten: kein Protokoll zur Sitzung.");
                break;
            case CentralMessagesErrors.Failed when _messagesFailedLog.ShouldLog():
                Log.Warn($"{LogPrefix}Letzte Nachrichten nicht gelesen ({result.Failure ?? "unbekannt"}).");
                break;
        }
    }

    // ── central-prefs ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Wahl der Ansicht (Kopf): sofort übernehmen, config zurück, im Hintergrund speichern.</summary>
    private void SetCentralPrefs(CentralPrefsMessage message)
    {
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Ansicht der Zentrale ignoriert: Das Fenster schließt gerade.");
            return;
        }
        CentralPrefs prefs;
        try
        {
            // artifactsSort mit; fehlt es, bleibt der Wert – auch in der Datei: Eine Wahl, deren
            // Speichern eine neuere ohne Sortierung noch ablösen kann (ConfigSaveQueue: die neueste gewinnt), geht mit dieser mit.
            prefs = new CentralPrefs(message.ListMode, message.Period, message.OnlyActive, message.ArtifactsSort ?? _artifactsSortChosen);
        }
        catch (ArgumentException)
        {
            return;   // der Parser lässt nur bekannte Werte durch; eine zweite Sicherung vor dem Schreiben in die Datei
        }
        if (message.ArtifactsSort is { } sort) _artifactsSortChosen = sort;
        Log.Info($"{LogPrefix}Ansicht der Zentrale gewählt ({Describe(prefs)}).");
        ApplyChosen(prefs.ApplyTo(Config));       // config an die Seite
        _centralPrefsSaves.Request(prefs.Encode());   // auch bei gleichem Wert: eine gescheiterte Wahl lässt sich so wiederholen
    }

    private string? SaveCentralPrefs(string value) => Save("Ansicht der Zentrale",   // de: Protokoll
        () => ConfigStore.SaveJsonValues(StartupState.ConfigPath, CentralPrefs.Decode(value).ConfigValues()));

    private void OnCentralPrefsSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
            ReportSaved("Ansicht der Zentrale", Describe(CentralPrefs.Decode(value)), reason, superseded, HostTexts.CentralPrefsNotSaved)));   // de: Protokoll

    private static string Describe(CentralPrefs prefs) =>
        $"{prefs.ListMode}, {prefs.Period}, nur aktive {OnOff(prefs.OnlyActive)}"
        + (prefs.ArtifactsSort is { } sort ? $", Artefakte {sort}" : "");   // feste Werte (CockpitConfig.CentralArtifactsSortValues)   // de: Protokoll
}
