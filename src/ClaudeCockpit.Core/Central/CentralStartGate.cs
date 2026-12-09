// CentralStartGate.cs – ob die Zentrale einen Start annimmt (Neue Sitzung, Letzte fortsetzen, Ordner ziehen, Ordnerdialog),
//                       mit festem Grund fürs Protokoll und der Hinweisleiste, wenn ein Start noch läuft
// Stand: 2026-12-07
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Central;

/// <summary>Grund, aus dem die Zentrale einen Start verwirft (<see cref="None"/> = annehmen).</summary>
public enum CentralStartRefusal { None, Closing, Busy, NoOptions, DialogOpen }

/// <summary>Annehmen eines Starts in der Zentrale (Regeln im Kopf der Datei).</summary>
public static class CentralStartGate
{
    /// <summary>Grund zum Verwerfen, sonst <see cref="CentralStartRefusal.None"/>.</summary>
    public static CentralStartRefusal Check(bool closing, bool busy, bool hasOptions, bool dialogOpen) =>
        closing ? CentralStartRefusal.Closing
        : dialogOpen ? CentralStartRefusal.DialogOpen
        : busy ? CentralStartRefusal.Busy
        : !hasOptions ? CentralStartRefusal.NoOptions
        : CentralStartRefusal.None;

    /// <summary>Fester Grund für die Protokollzeile; null bei <see cref="CentralStartRefusal.None"/>.</summary>
    public static string? Reason(CentralStartRefusal refusal) => refusal switch
    {
        CentralStartRefusal.None => null,
        CentralStartRefusal.Closing => "das Fenster schließt", // de: Protokoll
        CentralStartRefusal.DialogOpen => "der Ordnerdialog ist offen", // de: Protokoll
        CentralStartRefusal.Busy => "ein Start läuft schon", // de: Protokoll
        CentralStartRefusal.NoOptions => "Startoptionen ungültig", // de: Protokoll
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, "Unbekannter Grund."),
    };

    /// <summary>Text der Hinweisleiste (Stufe info) an die Seite; nur bei <see cref="CentralStartRefusal.Busy"/>.</summary>
    public static string? Banner(CentralStartRefusal refusal) =>
        refusal == CentralStartRefusal.Busy ? HostTexts.CentralStartBusy : null;
}
