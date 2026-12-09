// CentralArtifactSignOutPlan.cs – Entscheidung beim Abmelden im Cockpit: was geschieht mit den gemerkten Reitern der Zentrale
// Stand: 2026-11-25
namespace ClaudeCockpit.Core.Central;

/// <summary>Nächster Schritt beim Abmelden im Cockpit (<see cref="CentralArtifactSignOutPlan.Decide"/>).</summary>
public enum CentralArtifactSignOutStep
{
    /// <summary>Der Zentrale Befehl 14 schicken und auf die leere Reiterdatei warten.</summary>
    AskCentral,

    /// <summary>Fertig: die Zentrale hat ihre Reiter vergessen.</summary>
    Done,

    /// <summary>Keine Zentrale erreichbar: das Cockpit löscht die Reiterdatei selbst.</summary>
    DeleteFile,

    /// <summary>Eine Zentrale läuft, antwortet aber nicht: Datei stehen lassen (bekannte Grenze), Warnzeile.</summary>
    LeaveStanding,
}

public static class CentralArtifactSignOutPlan
{
    /// <summary>Entscheidung (Regeln im Kopf). <paramref name="centralRunning"/> = eine Zentrale lebt jetzt (frisch gesucht);
    /// <paramref name="asked"/> = Befehl 14 wurde schon versucht; <paramref name="delivered"/> = er ist angekommen;
    /// <paramref name="emptyInTime"/> = die Datei nannte in der Frist keinen Reiter mehr.</summary>
    public static CentralArtifactSignOutStep Decide(bool centralRunning, bool asked, bool delivered, bool emptyInTime)
    {
        if (!asked)
            return centralRunning ? CentralArtifactSignOutStep.AskCentral : CentralArtifactSignOutStep.DeleteFile;
        if (delivered && emptyInTime) return CentralArtifactSignOutStep.Done;
        return centralRunning ? CentralArtifactSignOutStep.LeaveStanding : CentralArtifactSignOutStep.DeleteFile;
    }
}
