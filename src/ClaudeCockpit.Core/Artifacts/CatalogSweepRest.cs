// CatalogSweepRest.cs – Rest eines Durchgangs des Artefakt-Verzeichnisses über mehrere Projekte: fortsetzen statt neu beginnen
// Stand: 2026-11-23
namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Noch offene Projekte eines Durchgangs und die fertigen davor (Kopf).</summary>
public sealed record CatalogSweepRest
{
    private CatalogSweepRest(CatalogScope scope, IReadOnlyList<string> projects, int doneBefore, int lastPercent)
    {
        Scope = scope;
        Projects = projects;
        DoneBefore = doneBefore;
        LastPercent = Math.Clamp(lastPercent, 0, 99);
    }

    /// <summary>Umfang des Durchgangs (ein Rest gilt nur für denselben Umfang, CatalogScope.Equals).</summary>
    public CatalogScope Scope { get; }

    /// <summary>Projekte, die der nächste Lauf liest, in der Reihenfolge des Durchgangs.</summary>
    public IReadOnlyList<string> Projects { get; }

    /// <summary>Projekte des Durchgangs, die vor diesem Rest fertig wurden.</summary>
    public int DoneBefore { get; }

    /// <summary>Zuletzt gezeigter Anteil des Durchgangs (0–99): Map bleibt nie darunter.</summary>
    public int LastPercent { get; }

    /// <summary>Alle Projekte des Durchgangs.</summary>
    public int Total => DoneBefore + Projects.Count;

    /// <summary>Ein neuer Durchgang über <paramref name="projects"/> (Kopf).</summary>
    public static CatalogSweepRest Start(CatalogScope scope, IReadOnlyList<string> projects)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return new CatalogSweepRest(scope, ArtifactCatalogSweep.Normalize(projects), 0, 0);
    }

    /// <summary>Trägt der Rest Fortschritt – fertige Projekte oder einen gezeigten Anteil (Kopf)? Ohne ihn gleicht er einem neuen Plan.</summary>
    public bool HasProgress => DoneBefore > 0 || LastPercent > 0;

    /// <summary>Der Rest nach einem Lauf über <see cref="Projects"/> (Kopf); null = nichts fortzusetzen.</summary>
    public CatalogSweepRest? After(CatalogSweepSummary summary, int lastPercent)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return summary.Cancelled ? Interrupted(summary.Projects, lastPercent) : null;
    }

    /// <summary>Der Rest nach einer Unterbrechung des Laufs über <see cref="Projects"/> – Abbruch oder Fehler –, nachdem
    /// <paramref name="projectsDone"/> Projekte fertig wurden; null = nichts mehr offen.</summary>
    public CatalogSweepRest? Interrupted(int projectsDone, int lastPercent)
    {
        var done = Math.Clamp(projectsDone, 0, Projects.Count);
        if (done >= Projects.Count) return null;
        return new CatalogSweepRest(Scope, Projects.Skip(done).ToArray(), DoneBefore + done, lastPercent);
    }

    /// <summary>Fortschritt des Laufs über <see cref="Projects"/> als Fortschritt des ganzen Durchgangs (Kopf).</summary>
    public CatalogSweepProgress Map(CatalogSweepProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (DoneBefore == 0 && LastPercent == 0) return progress;
        var total = DoneBefore + Math.Max(0, progress.Total);
        var done = DoneBefore + Math.Clamp(progress.Done, 0, Math.Max(0, progress.Total));
        int percent;
        if (total <= 0 || done >= total)
        {
            percent = 100;
        }
        else
        {
            var part = Math.Clamp(progress.Percent, 0, 100) * (long)Math.Max(0, progress.Total);
            var whole = (int)Math.Clamp((100L * DoneBefore + part) / total, 0, 99);
            percent = Math.Max(LastPercent, whole);
        }
        return progress with { Done = done, Total = total, Percent = percent };
    }
}

/// <summary>Ruhende Reste je Art des Umfangs (Kopf, „CatalogSweepRests“): „alle Projekte“ und die Projekte der Auswahl.</summary>
public sealed class CatalogSweepRests
{
    private CatalogSweepRest? _all;         // Umfang „alle Projekte“
    private CatalogSweepRest? _selection;   // Projekte der Auswahl (Spalten des Nebeneinanders)

    /// <summary>Der Rest, der für genau diesen Umfang ruht (CatalogScope.Equals); sonst null.</summary>
    public CatalogSweepRest? For(CatalogScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var slot = scope.AllProjects ? _all : _selection;
        return slot is not null && slot.Scope.Equals(scope) ? slot : null;
    }

    /// <summary>Ergebnis eines Laufs über <paramref name="scope"/>: ein Rest mit Fortschritt ersetzt den Platz seiner Art; null oder
    /// ein Rest ohne Fortschritt räumt nur den Rest dieses Umfangs ab (Kopf).</summary>
    public void Set(CatalogScope scope, CatalogSweepRest? rest)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (rest is not null && !rest.Scope.Equals(scope))
            throw new ArgumentException("Der Rest gehört zu einem anderen Umfang.", nameof(rest));
        ref var slot = ref scope.AllProjects ? ref _all : ref _selection;
        if (rest is { HasProgress: true }) slot = rest;
        else if (slot is not null && slot.Scope.Equals(scope)) slot = null;
    }
}
