// UpdateStateChange.cs – Hat sich der gelesene Stand sichtbar geändert?
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Update;

public static class UpdateStateChange
{
    /// <summary>true, wenn <paramref name="next"/> sich von <paramref name="previous"/> unterscheidet; ein anderer Zeitpunkt
    /// (<see cref="UpdateInstallResult.At"/>) bei sonst gleichem Ergebnis zählt nicht.</summary>
    public static bool Differs(UpdateState previous, UpdateState next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        if (previous == next) return false;
        if (previous.LastInstall is { } before && next.LastInstall is { } after && before.At != after.At)
            return previous != next with { LastInstall = after with { At = before.At } };
        return true;
    }
}
