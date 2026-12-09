// CentralReadStages.cs – Stufen, in denen die Zentrale liest
// Stand: 2026-11-20
namespace ClaudeCockpit.Core.Central;

/// <summary>Was die Zentrale gerade lesen darf (Kopf): <paramref name="Watch"/> Statusdateien, <paramref name="Poll"/>
/// Rückfall-Takt und claude agents, <paramref name="ReadBack"/> Nachlesen. Geschachtelt: ReadBack ⇒ Poll ⇒ Watch.</summary>
public readonly record struct CentralReadStages(bool Watch, bool Poll, bool ReadBack)
{
    /// <summary>Stufen aus dem Fensterzustand: offen → Watch; dazu nicht minimiert → Poll; dazu aktiv → ReadBack.</summary>
    public static CentralReadStages For(bool open, bool minimized, bool active) =>
        new(open, open && !minimized, open && !minimized && active);
}
