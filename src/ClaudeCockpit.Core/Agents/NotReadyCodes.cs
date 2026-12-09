// NotReadyCodes.cs – Codes für „der Schalter ist gesperrt“ (Zustand „nicht bereit“ der Hauptsitzung)
// Stand: 2026-12-05

namespace ClaudeCockpit.Core.Agents;

/// <summary>Gründe, aus denen die Hauptsitzung nicht bereit ist (Wert von <c>SessionStateDto.NotReady</c>); <c>null</c> = bereit.</summary>
public static class NotReadyCodes
{
    /// <summary>Noch kein Hook-Ereignis gesehen („Claude startet noch“).</summary>
    public const string Starting = "starting";

    /// <summary>Sitzung beendet („Sitzung beendet“).</summary>
    public const string Ended = "ended";

    /// <summary>Eine Frage ist offen („Frage offen“).</summary>
    public const string Question = "question";

    /// <summary>Eine Freigabe ist offen („Freigabe offen“).</summary>
    public const string Permission = "permission";

    /// <summary>Claude arbeitet („Claude arbeitet“); die Anleitung wertet diesen Code als „erstes Enter“.</summary>
    public const string Working = "working";
}
