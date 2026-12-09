// ArtifactViewRules.cs – reine Regeln der Anzeige claude.ai im Hauptfenster: Lage über der gemeldeten Fläche, Ziel von F6
//                        und Umschalt+F6, „reveal“ nach einem Klick ohne Neues, Ordner für „Abmelden und Daten löschen“
// Stand: 2026-12-01
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Bridge;

/// <summary>Lage der Anzeige im Behälter des Hauptfensters in DIP (links, oben, Breite, Höhe); unsichtbar = eingeklappt.</summary>
public readonly record struct ArtifactViewPlacement(bool Visible, double Left, double Top, double Width, double Height)
{
    /// <summary>Eingeklappt (Visibility.Collapsed), Rechteck 0.</summary>
    public static readonly ArtifactViewPlacement Hidden = new(false, 0, 0, 0, 0);
}

public static class ArtifactViewRules
{
    /// <summary>Name des Datenordners der Anzeige.</summary>
    public const string DataFolderName = "WebView2-claude";

    /// <summary>Lage über der gemeldeten Fläche (Kopf, „Place“); <paramref name="bounds"/> null = noch keine Meldung.</summary>
    public static ArtifactViewPlacement Place(ArtifactViewBoundsMessage? bounds, double zoomFactor, ArtifactViewStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (bounds is not { Visible: true } b || b.Width < 1 || b.Height < 1) return ArtifactViewPlacement.Hidden;
        if (status.Detached || status.Phase is not (ArtifactViewPhase.Loading or ArtifactViewPhase.Shown))
            return ArtifactViewPlacement.Hidden;
        var zoom = double.IsFinite(zoomFactor) && zoomFactor > 0 ? zoomFactor : 1.0;
        return new ArtifactViewPlacement(true, b.X * zoom, b.Y * zoom, b.Width * zoom, b.Height * zoom);
    }

    /// <summary>Link für „Öffnen ↗“ und „Öffnen“ der Liste bei <c>artifacts.inApp</c>: der normalisierte Artefakt-Link des Eintrags; null bei unbekanntem oder gelöschtem Eintrag oder einem Link, der
    /// kein Artefakt-Link ist (der Host verwirft dann mit einer Protokollzeile ohne Link). Geöffnet wird nie in der Anzeige.</summary>
    public static string? BrowserLink(ArtifactLookup? entry) =>
        entry is { Deleted: false } e && ArtifactLinks.TryNormalize(e.Url, out var link) ? link : null;

    /// <summary>Nachricht an die Seite nach F6 (<paramref name="shift"/> false) bzw. Umschalt+F6 in der Anzeige (Kopf,
    /// „BackKeyMessage“).</summary>
    public static string BackKeyMessage(bool shift, bool detached) =>
        shift
            ? HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Back)
            : detached ? HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Head) : HostMessages.Focus();

    /// <summary>Der Ordner, den „Abmelden und Daten löschen“ löschen darf (Kopf, „DeletableDataFolder“), normalisiert; null =
    /// keiner. <paramref name="folder"/> ist der Ordner der Anzeige, <paramref name="optionFolder"/> der Wert der
    /// Prüf-Option (null ohne Option), <paramref name="defaultFolder"/> der Standardordner, <paramref name="tempRoot"/> der
    /// Temp-Ordner.</summary>
    public static string? DeletableDataFolder(string? folder, string? optionFolder, string defaultFolder, string tempRoot)
    {
        if (ArtifactViewFolders.Normalize(folder) is not { } full) return null;
        if (optionFolder is not null)
            return ArtifactViewFolders.Normalize(optionFolder) is { } option && SamePath(full, option)
                   && ArtifactViewFolders.IsUnderTemp(full, tempRoot) ? full : null;
        return ArtifactViewFolders.Normalize(defaultFolder) is { } standard && SamePath(full, standard)
               && SamePath(Path.GetFileName(full), DataFolderName) ? full : null;
    }

    /// <summary>Sichtbare Reaktion auf einen Klick, der nichts Neues zeigt (Kopf, „RevealAfterRequest“): true, wenn die Anzeige mit
    /// demselben Schlüssel schon angedockt offen war und es jetzt noch ist.</summary>
    public static bool RevealAfterRequest(ArtifactViewStatus before, ArtifactViewStatus now)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(now);
        return before is { Phase: not ArtifactViewPhase.Closed, Detached: false, Key: { } key }
               && now is { Phase: not ArtifactViewPhase.Closed, Detached: false }
               && string.Equals(key, now.Key, StringComparison.Ordinal);
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
