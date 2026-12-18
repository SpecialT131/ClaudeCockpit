// CentralCommands.cs – feste Befehle der registrierten Fensternachricht zwischen Zentrale und Cockpits
// Zweck: Die Zentrale schickt einem
//        Cockpit (und ein Zweitstart der Zentrale der laufenden) einen Befehl über RegisterWindowMessage(MessageName) und
//        PostMessage an das hwnd aus der Statusdatei; der Code steht im wParam. Der Empfänger liest den Code nur mit TryDecode, den lParam nur nach AcceptsLParam und führt den
//        Befehl nur aus, wenn Accept zustimmt. Rein, ohne Fenster und Plattform: RegisterWindowMessage, PostMessage,
//        AllowSetForegroundWindow und die Prüfung „hwnd gehört pid“ macht die App.
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Central;

/// <summary>Befehl der registrierten Fensternachricht <see cref="CentralCommands.MessageName"/>; der Wert ist der Code im
/// <c>wParam</c> (fest, nie umnummerieren).</summary>
public enum CentralCommand
{
    /// <summary>An ein Cockpit: nach vorn holen.</summary>
    Front = 1,

    /// <summary>An ein Cockpit: schließen, nur wenn Claude dort beendet ist.</summary>
    Close = 2,

    /// <summary>An ein Cockpit: in das Rechteck im <c>lParam</c> legen.</summary>
    Frame = 3,

    /// <summary>An ein Cockpit: aus dem Rahmen lösen und an die Lage davor zurück.</summary>
    Release = 4,

    /// <summary>An ein Cockpit: als gelöst gelten, ohne das Fenster zu bewegen.</summary>
    Detach = 5,

    /// <summary>An ein Cockpit: in das Rechteck im <c>lParam</c> legen, ohne die Z-Reihenfolge zu ändern und ohne zu aktivieren.</summary>
    FrameStay = 6,

    /// <summary>An ein Cockpit: für das Update schließen. Nur der Helfer sendet ihn, nachdem er <c>restore.json</c> angelegt hat; das Cockpit ergänzt seine Lage
    /// in der Liste und schließt dann wie „Schließen“, Hintergrund-Sitzungen laufen weiter (offene Frage gilt als „Behalten“).</summary>
    UpdateClose = 7,

    /// <summary>An die Zentrale: zeige dich.</summary>
    CentralShow = 10,

    /// <summary>An die Zentrale: Ordnerdialog öffnen.</summary>
    CentralPickFolder = 11,

    /// <summary>An die Zentrale: das Cockpit mit der Prozessnummer im <c>lParam</c> in den Rahmen legen.</summary>
    CentralFrameMe = 12,

    /// <summary>An die Zentrale: Wunsch aus <c>central-artifact-request.json</c> lesen und das Artefakt als Reiter zeigen
    /// (<c>central-show-artifact</c>; „Mehrere Artefakte“, lParam 0).</summary>
    CentralShowArtifact = 13,

    /// <summary>An die Zentrale: Reiterdatei der Anzeige leeren, wenn das Cockpit abgemeldet hat (<c>central-artifact-sign-out</c>;
    /// lParam 0).</summary>
    CentralArtifactSignOut = 14,

    /// <summary>An die Zentrale: für das Update schließen.</summary>
    CentralUpdateClose = 15,
}

/// <summary>Kodieren, Erkennen und Annehmen der Befehle (Regeln im Kopf der Datei).</summary>
public static class CentralCommands
{
    /// <summary>Name für <c>RegisterWindowMessage</c>; gleich in Zentrale und Cockpits.</summary>
    public const string MessageName = "ClaudeCockpit.Central.v1";

    /// <summary>Der <c>wParam</c> zu <paramref name="command"/> für <c>PostMessage</c>. Ein Wert außerhalb der Liste ist ein
    /// Fehler des Senders (<see cref="ArgumentOutOfRangeException"/>). Den <c>lParam</c> bildet der Sender selbst (0,
    /// <see cref="FrameLayout.EncodeRect"/> bzw. die Prozessnummer; <see cref="AcceptsLParam"/>).</summary>
    public static nint Encode(CentralCommand command) => IsKnown(command)
        ? (nint)(int)command
        : throw new ArgumentOutOfRangeException(nameof(command), command, "Unbekannter Befehl der Zentrale.");

    /// <summary>Befehl aus dem <c>wParam</c>: true nur für genau einen der 13 Codes; sonst false mit
    /// <c>default</c>. Wirft nie.</summary>
    public static bool TryDecode(nint wParam, out CentralCommand command)
    {
        command = default;
        if (wParam is < int.MinValue or > int.MaxValue) return false;
        var candidate = (CentralCommand)(int)wParam;
        if (!IsKnown(candidate)) return false;
        command = candidate;
        return true;
    }

    /// <summary>Ob der <c>lParam</c> zum Befehl passt: <see cref="CentralCommand.Frame"/> und
    /// <see cref="CentralCommand.FrameStay"/> nur mit einem Rechteck, das
    /// <see cref="FrameLayout.TryDecodeRect"/> annimmt; <see cref="CentralCommand.CentralFrameMe"/> nur mit einer
    /// Prozessnummer 1 bis <see cref="int.MaxValue"/>; jeder andere bekannte Befehl nur mit 0; ein unbekannter nie.
    /// Wirft nie.</summary>
    public static bool AcceptsLParam(CentralCommand command, nint lParam) => command switch
    {
        CentralCommand.Frame or CentralCommand.FrameStay => FrameLayout.TryDecodeRect(lParam, out _),
        CentralCommand.CentralFrameMe => lParam is > 0 and <= int.MaxValue,
        _ => IsKnown(command) && lParam == 0,
    };

    /// <summary>Ob der Empfänger den Befehl ausführt: <paramref name="isCentral"/> = der Empfänger ist die Zentrale,
    /// <paramref name="state"/> = sein Zustand (beim Cockpit der Wert der Statusdatei, <see cref="CockpitStates"/>). Front,
    /// Frame, FrameStay, Release, Detach und UpdateClose nur im Cockpit (in jedem Zustand), Close nur im Cockpit mit genau
    /// <see cref="CockpitStates.Ended"/>, CentralShow, CentralPickFolder, CentralFrameMe und CentralUpdateClose nur in der Zentrale; alles andere
    /// nie. Wirft nie (null gilt als nicht beendet).</summary>
    public static bool Accept(CentralCommand command, bool isCentral, string state) => command switch
    {
        CentralCommand.Front or CentralCommand.Frame or CentralCommand.Release or CentralCommand.Detach
            or CentralCommand.FrameStay or CentralCommand.UpdateClose => !isCentral,
        CentralCommand.Close => !isCentral && string.Equals(state, CockpitStates.Ended, StringComparison.Ordinal),
        CentralCommand.CentralShow or CentralCommand.CentralPickFolder or CentralCommand.CentralFrameMe
            or CentralCommand.CentralShowArtifact or CentralCommand.CentralArtifactSignOut
            or CentralCommand.CentralUpdateClose => isCentral,
        _ => false,
    };

    private static bool IsKnown(CentralCommand command) => command is CentralCommand.Front or CentralCommand.Close
        or CentralCommand.Frame or CentralCommand.Release or CentralCommand.Detach or CentralCommand.FrameStay
        or CentralCommand.CentralShow or CentralCommand.CentralPickFolder or CentralCommand.CentralFrameMe
        or CentralCommand.CentralShowArtifact or CentralCommand.CentralArtifactSignOut or CentralCommand.UpdateClose
        or CentralCommand.CentralUpdateClose;
}
