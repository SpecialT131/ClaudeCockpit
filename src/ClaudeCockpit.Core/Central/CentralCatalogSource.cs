// CentralCatalogSource.cs
// Stand: 2026-11-23
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Central;

/// <summary>Quelle der Zentrale (Kopf): der gewählte Umfang, keine Live-Bezüge.</summary>
public sealed class CentralCatalogSource : IArtifactCatalogSource
{
    /// <summary>Gewählter Umfang; nach dem Anlegen <see cref="CatalogScope.None"/>.</summary>
    public CatalogScope Scope { get; private set; } = CatalogScope.None;

    /// <summary>Umfang für den Dienst (Kopf): in der Zentrale nie null, leer = nichts nachlesen.</summary>
    public CatalogScope? Sweep => Scope;

    /// <summary>Gewählter Projektordner für den Takt des Dienstes: das erste genannte Projekt; null bei „alle“ oder ohne Projekt.</summary>
    public string? ProjectDir => Scope.AllProjects || Scope.ProjectDirs.Count == 0 ? null : Scope.ProjectDirs[0];

    /// <summary>Immer leer (Kopf).</summary>
    public IReadOnlyList<LiveCatalogRef> TakeRefs() => [];

    /// <summary>Neuer Umfang (Kopf); true, wenn er sich geändert hat – nach Inhalt, nicht nach den Listen der Bekannten.</summary>
    public bool Request(CatalogScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.Equals(Scope))
        {
            // Gleicher Umfang: kein Neustart; die Liste der Bekannten und der Wortlaut der Projekte bleiben aber auf dem Stand des Aufrufers
            // (ein Zuwachs an Bekannten gilt sofort), außer es ändert sich nichts.
            if (!scope.Known.SequenceEqual(Scope.Known, StringComparer.Ordinal)) Scope = Scope with { Known = scope.Known };
            return false;
        }
        Scope = scope;
        return true;
    }

    /// <summary>Darf der Dienst jetzt nachlesen: Umfang gewählt und Stufe ReadBack (Kopf).</summary>
    public bool ReadsBack(CentralReadStages stages) => stages.ReadBack && !Scope.IsEmpty;
}
