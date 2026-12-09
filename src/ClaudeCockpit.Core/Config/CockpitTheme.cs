// CockpitTheme.cs – löst die Einstellung theme für die Fensterteile des Hosts auf (dunkle Titelleiste, Hintergrund)
// Stand: 2026-10-24
namespace ClaudeCockpit.Core.Config;

public static class CockpitTheme
{
    /// <summary>Dunkle Fensterteile? <paramref name="appsUseLightTheme"/> = Registrierungswert oder <c>null</c>.</summary>
    public static bool IsDark(string theme, int? appsUseLightTheme) => theme switch
    {
        "dark" => true,
        "light" => false,
        _ => appsUseLightTheme == 0,
    };
}
