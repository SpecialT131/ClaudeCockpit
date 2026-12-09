// ArtifactViewSession.cs – Zustand der Anzeige claude.ai im Cockpit
// Zweck: Ein Automat ohne Fenster für Hinweis vor der ersten Anmeldung, Laden, Anzeigen, Fehler, Sperre und Abdocken. Der Host fragt
//        ihn bei jeder Nachricht der Seite und jedem Ereignis der Anzeige und schickt danach HostMessages.ArtifactView(Status)
//        an die Hauptseite (abgedockt auch ans Fenster); Request und Consent sagen, ob er jetzt laden soll.
// Stand: 2026-11-24
namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Phase der Anzeige: zu, Hinweis vor der ersten Anmeldung, lädt, angezeigt, Fehler, gesperrt.</summary>
public enum ArtifactViewPhase { Closed, Consent, Loading, Shown, Failed, Blocked }

/// <summary>Was die Seite von der Anzeige erfährt (<c>artifact-view</c>); nie die Adresse der Anzeige als eigenes Feld
/// (<paramref name="Key"/> ist der Schlüssel des Trackers, kann Linkform haben, oder <c>link:‹Hex›</c>). <paramref name="Reason"/> nur bei
/// <see cref="ArtifactViewPhase.Failed"/> und <see cref="ArtifactViewPhase.Blocked"/> (<see cref="ArtifactViewReasons"/>).</summary>
public sealed record ArtifactViewStatus(ArtifactViewPhase Phase, string? Key, string? Title, bool Detached, string? Reason);

/// <summary>Gründe von Fehler und Sperre als Kennungen (die Seite bildet daraus ihre Texte).</summary>
public static class ArtifactViewReasons
{
    /// <summary>Gesperrt: Der Browserprozess trägt einen Debug-Schalter.</summary>
    public const string DebugSwitch = "debug-switch";

    /// <summary>Gesperrt: Die Umgebung läuft in einem fremden Datenordner.</summary>
    public const string Folder = "folder";

    /// <summary>Gesperrt: Die Prüfung war nicht möglich.</summary>
    public const string Unreadable = "unreadable";

    /// <summary>Fehler: Die Seite ließ sich nicht laden.</summary>
    public const string LoadFailed = "load-failed";

    /// <summary>Fehler: Die Anzeige ist abgestürzt.</summary>
    public const string Crashed = "crashed";

    /// <summary>Grund der Sperre zu einem Ergebnis der Prüfung; null bei <see cref="ArtifactViewGuardResult.Ok"/>,
    /// ein unbekanntes Ergebnis gilt als <see cref="Unreadable"/>.</summary>
    public static string? ForGuard(ArtifactViewGuardResult result) => result switch
    {
        ArtifactViewGuardResult.Ok => null,
        ArtifactViewGuardResult.DebugSwitch => DebugSwitch,
        ArtifactViewGuardResult.FolderMismatch => Folder,
        _ => Unreadable,
    };
}

public sealed class ArtifactViewSession
{
    private readonly bool _alwaysDetached;

    private readonly ArtifactViewStatus _closedStatus;

    /// <summary><paramref name="alwaysDetached"/> = Fenster der Zentrale – jede Phase ist abgedockt,
    /// <see cref="Undock"/> und <see cref="Dock"/> ändern nichts, <see cref="WindowClosed"/> schließt; sonst unverändert.</summary>
    public ArtifactViewSession(bool alwaysDetached = false)
    {
        _alwaysDetached = alwaysDetached;
        _closedStatus = new ArtifactViewStatus(ArtifactViewPhase.Closed, null, null, alwaysDetached, null);
        Status = _closedStatus;
    }

    /// <summary>In diesem Lauf gab es ein „Weiter“ (oder der Datenordner bestand): kein Hinweis mehr bis zum Abmelden.</summary>
    private bool _consented;

    /// <summary>Seit dem letzten Abmelden gab es kein „Weiter“: ein bestehender Datenordner zählt nicht als Zustimmung.</summary>
    private bool _signedOut;

    /// <summary>Stand für die Seite (<c>artifact-view</c>).</summary>
    public ArtifactViewStatus Status { get; private set; }

    /// <summary>Der normalisierte Artefakt-Link, den der Host lädt; null, solange zu. Nie an die Seite.</summary>
    public string? Url { get; private set; }

    /// <summary>Ein Artefakt zeigen (Liste, „Anzeigen“, Strg+Klick, „Neu laden“); true, wenn der Host jetzt laden soll.</summary>
    public bool Request(string key, string url, string? title, bool dataFolderExists)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (!ArtifactLinks.TryNormalize(url, out var link)) return false;
        var phase = Status.Phase;
        if (phase is ArtifactViewPhase.Loading or ArtifactViewPhase.Shown or ArtifactViewPhase.Consent
            && string.Equals(Status.Key, key, StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(title) && title != Status.Title) Status = Status with { Title = title };
            return false;
        }

        // Nach einem Abmelden in diesem Lauf gilt ein bestehender Ordner nicht als Zustimmung: erst „Weiter“.
        if (dataFolderExists && !_signedOut) _consented = true;
        Url = link;
        var next = _consented ? ArtifactViewPhase.Loading : ArtifactViewPhase.Consent;
        // Abgedockt heißt: in diesem Lauf schon geladen, also ohne Hinweis – das Fenster lädt den neuen Eintrag.
        Status = new ArtifactViewStatus(next, key, title, Status.Detached, null);
        return next == ArtifactViewPhase.Loading;
    }

    /// <summary>„Weiter“ im Hinweis vor der ersten Anmeldung; true, wenn der Host jetzt laden soll.</summary>
    public bool Consent()
    {
        if (Status.Phase != ArtifactViewPhase.Consent) return false;
        _consented = true;
        _signedOut = false;
        Status = Status with { Phase = ArtifactViewPhase.Loading };
        return true;
    }

    /// <summary>Die Seite ist geladen.</summary>
    public void Loaded()
    {
        if (Status.Phase == ArtifactViewPhase.Loading) Status = Status with { Phase = ArtifactViewPhase.Shown };
    }

    /// <summary>Laden gescheitert oder Anzeige abgestürzt (<see cref="ArtifactViewReasons.LoadFailed"/>,
    /// <see cref="ArtifactViewReasons.Crashed"/>).</summary>
    public void Failed(string reason)
    {
        if (Status.Phase is not (ArtifactViewPhase.Loading or ArtifactViewPhase.Shown or ArtifactViewPhase.Failed)) return;
        var r = reason is ArtifactViewReasons.Crashed ? ArtifactViewReasons.Crashed : ArtifactViewReasons.LoadFailed;
        Status = Status with { Phase = ArtifactViewPhase.Failed, Reason = r };
    }

    /// <summary>Die Prüfung der Umgebung sperrt die Anzeige (<see cref="ArtifactViewReasons.DebugSwitch"/>,
    /// <see cref="ArtifactViewReasons.Folder"/>, <see cref="ArtifactViewReasons.Unreadable"/>).</summary>
    public void Blocked(string reason)
    {
        if (Status.Phase is not (ArtifactViewPhase.Loading or ArtifactViewPhase.Shown or ArtifactViewPhase.Failed)) return;
        var r = reason is ArtifactViewReasons.DebugSwitch or ArtifactViewReasons.Folder ? reason : ArtifactViewReasons.Unreadable;
        Status = Status with { Phase = ArtifactViewPhase.Blocked, Reason = r };
    }

    /// <summary>„← Liste“ oder Anzeige aus: alles zu, auch ein abgedocktes Fenster.</summary>
    public void Close()
    {
        Status = _closedStatus;
        Url = null;
    }

    /// <summary>„⧉ Abdocken“ aus Laden, Anzeigen oder Fehler; true, wenn der Host das Fenster öffnen und dort neu laden soll.</summary>
    public bool Undock()
    {
        if (_alwaysDetached || Status.Detached || Status.Phase is not (ArtifactViewPhase.Loading or ArtifactViewPhase.Shown or ArtifactViewPhase.Failed))
            return false;
        Status = Status with { Phase = ArtifactViewPhase.Loading, Detached = true, Reason = null };
        return true;
    }

    /// <summary>„⇤ Andocken“; true, wenn der Host das Fenster schließen und in der Schublade neu laden soll. Erst Dock(), dann das Fenster schließen.</summary>
    public bool Dock()
    {
        if (_alwaysDetached || !Status.Detached) return false;
        Status = Status with { Phase = ArtifactViewPhase.Loading, Detached = false, Reason = null };
        return true;
    }

    /// <summary>Das Fenster der abgedockten Anzeige ist zu (✕); nach dem Andocken ohne Wirkung.</summary>
    public void WindowClosed()
    {
        if (Status.Detached) Close();
    }

    /// <summary>„Abmelden und Daten löschen“ (jeder Ausgang, auch „Ordner noch in Benutzung“ oder „nicht abgeschlossen“): zu,
    /// der Hinweis vor der ersten Anmeldung gilt wieder – bis zum nächsten „Weiter“ unabhängig davon, ob der Datenordner
    /// besteht.</summary>
    public void SignedOut()
    {
        Close();
        _consented = false;
        _signedOut = true;
    }

    /// <summary>Lädt oder zeigt die Anzeige gerade genau diesen Schlüssel?</summary>
    public bool ShowsKey(string key) =>
        Status.Phase is ArtifactViewPhase.Loading or ArtifactViewPhase.Shown && string.Equals(Status.Key, key, StringComparison.Ordinal);
}
