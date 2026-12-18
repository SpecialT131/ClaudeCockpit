// UpdateInstallSequence.cs – Schrittfolge des Auslösers der Installation, rein mit eingespeisten Funktionen
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Update;

/// <summary>Eingaben der Folge: Orte, Versionen, Auslöser und Optionen des Prozesses.</summary>
/// <param name="Paths">Pfade der Update-Funktion.</param>
/// <param name="Installed">Installierte Version (Name der Kopie).</param>
/// <param name="AppPath">Voller Pfad von ClaudeCockpit.exe dieses Prozesses (<c>--app</c>; der Programmordner ist sein Ordner).</param>
/// <param name="Data">Prüf-Ordner (<c>--data</c>), nur mit Prüf-Optionen.</param>
/// <param name="Key">Prüfschlüssel (<c>--key</c>), nur zusammen mit <paramref name="Data"/>.</param>
/// <param name="CockpitsDir">Prüf-Ordner der Statusdateien (<c>--cockpits</c>).</param>
/// <param name="TestArguments">Prüf-Optionen dieses Prozesses für den Eintrag des Auslösers in restore.json.</param>
/// <param name="Self">Dieser Prozess (Pid und Startzeit in Unix-ms).</param>
/// <param name="Now">Zeitpunkt des Versuchs.</param>
public sealed record UpdateInstallInput(UpdatePaths Paths, UpdateVersion Installed, string AppPath, string? Data, byte[]? Key,
    string? CockpitsDir, IReadOnlyList<string> TestArguments, UpdateProcessRef Self, DateTimeOffset Now);

/// <summary>Die Schritte, die die App verdrahtet (alle dürfen werfen, außer wo es heißt, sie tun es nie).</summary>
/// <param name="ChangeState">Zustand ändern (<see cref="UpdateStateStore.TryChange"/>); null = nicht geschrieben.</param>
/// <param name="Living">Lebende Statusdateien (Fenster dieser Maschine), je Aufruf frisch.</param>
/// <param name="WriteRestore">restore.json neu schreiben; false = nicht geschrieben.</param>
/// <param name="DeleteRestore">restore.json löschen (wirft nie).</param>
/// <param name="CopyHelper">Datei kopieren (Quelle, Ziel), überschreiben; legt den Zielordner an.</param>
/// <param name="StartHelper">Helfer losgelöst starten (Programm, Argumente); liefert den Prozess.</param>
/// <param name="Notify">Benachrichtigung: true = „wird aktualisiert“, false = Start des Helfers fehlgeschlagen.</param>
/// <param name="SendClose">UpdateClose an die anderen lebenden Fenster; liefert (gesendet, fehlgeschlagen).</param>
/// <param name="CloseSelf">Das eigene Fenster schließen.</param>
/// <param name="Log">Protokollzeile (Information).</param>
public sealed record UpdateInstallActions(
    Func<Func<UpdateState, UpdateState>, UpdateState?> ChangeState,
    Func<IReadOnlyList<CockpitStatus>> Living,
    Func<UpdateRestoreFile, bool> WriteRestore,
    Action DeleteRestore,
    Action<string, string> CopyHelper,
    Func<string, IReadOnlyList<string>, UpdateProcessRef> StartHelper,
    Action<bool> Notify,
    Func<(int Sent, int Failed)> SendClose,
    Action CloseSelf,
    Action<string> Log);

public static class UpdateInstallSequence
{
    /// <summary>Name des Hilfsprogramms im Programmordner.</summary>
    public const string HelperProgramName = "cockpit-update.exe";

    /// <summary>Versuche für Schritt 5.</summary>
    public const int InstallerAttempts = 3;

    /// <summary>Läuft die Folge (Kopf). true = die Installation läuft (der Helfer ist gestartet), false = nichts oder zurückgerollt.</summary>
    public static bool Run(UpdateInstallInput input, UpdateInstallActions actions)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actions);

        // 1. installing, nur aus ready oder waitingIdle mit Angebot.
        var applied = false;
        var started = actions.ChangeState(s =>
        {
            if (s.Phase is not (UpdatePhase.Ready or UpdatePhase.WaitingIdle) || s.Offer is null) return s;
            applied = true;
            return s with { Phase = UpdatePhase.Installing, Installer = input.Self };
        });
        if (started is null || !applied || started.Offer is not { } offer)
        {
            actions.Log("Update: Installation nicht begonnen (Stand nicht bereit oder nicht geschrieben).");   // de: Protokoll
            return false;
        }

        // 2 bis 4: Liste, Kopie, Start. Jeder Fehler rollt zurück.
        UpdateProcessRef helper;
        try
        {
            var plan = UpdateReopen.Plan(actions.Living(), input.TestArguments);
            if (!actions.WriteRestore(plan)) throw new IOException("restore.json nicht geschrieben");   // de: Protokoll
            var source = Path.Combine(Path.GetDirectoryName(input.AppPath) ?? "", HelperProgramName);
            var copy = input.Paths.HelperFile(input.Installed);   // nur die Kopie läuft, nie die Datei im Programmordner
            actions.CopyHelper(source, copy);
            var args = new UpdateHelperArgs(input.Paths.SetupFile(offer.Manifest.Version), offer.Manifest.Version, input.AppPath,
                input.Data, input.Data is null ? null : input.Key, input.CockpitsDir);
            helper = actions.StartHelper(copy, args.ToArguments());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            actions.Log($"Update: Hilfsprogramm nicht gestartet ({e.GetType().Name}); nichts wird geschlossen.");   // de: Protokoll
            RollBack(input, actions, offer);
            return false;
        }

        // 5. installer = Helfer (der Auslöser endet gleich; ohne lebenden installer gälte der Stand als „Hilfsprogramm beendet“).
        var recorded = false;
        for (var attempt = 1; attempt <= InstallerAttempts && !recorded; attempt++)
        {
            var result = actions.ChangeState(s => s.Phase == UpdatePhase.Installing ? s with { Installer = helper } : s);
            recorded = result is not null;
        }
        if (!recorded)
            actions.Log("Update: Prozess des Hilfsprogramms nicht in den Stand eingetragen; die Installation läuft trotzdem.");   // de: Protokoll

        // 6 bis 8.
        actions.Notify(true);
        var (sent, failed) = actions.SendClose();
        actions.Log($"Update: Schließen-Befehl an {sent} Fenster geschickt, {failed} fehlgeschlagen.");   // de: Protokoll
        actions.CloseSelf();
        return true;
    }

    private static void RollBack(UpdateInstallInput input, UpdateInstallActions actions, UpdateOfferInfo offer)
    {
        try
        {
            actions.ChangeState(s => s.Phase == UpdatePhase.Installing && s.Installer == input.Self
                ? s with
                {
                    Phase = UpdatePhase.Ready, Installer = null,
                    LastInstall = new UpdateInstallResult(offer.Manifest.Version, UpdateInstallOutcome.Failed,
                        UpdateInstallReason.HelperNotStarted, null, input.Now, ReleasePage: offer.ReleasePage, ShowBy: input.Self),
                }
                : s);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            actions.Log($"Update: Zustand nach dem Fehlstart nicht zurückgesetzt ({e.GetType().Name}).");   // de: Protokoll
        }
        try { actions.DeleteRestore(); } catch (Exception e) when (e is not OutOfMemoryException) { }
        try { actions.Notify(false); } catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}
