// AgentWindowLayout.cs – Platz des automatisch geöffneten Agentenfensters: freier Bildschirm (Spalten mehrerer Cockpits),
//                        neben dem Cockpit (das Hauptfenster wird schmaler), im Hintergrund oder gar nicht; reine Rechnung,
//                        ohne Fenster, ohne Uhr, ohne Protokoll
// Stand: 2026-12-06
using System.Globalization;

namespace ClaudeCockpit.Core.Windowing;

/// <summary>Eingang der Platzwahl beim automatischen Öffnen.</summary>
/// <param name="Screens">Alle Bildschirme in Pixeln (leer = keiner).</param>
/// <param name="MainRect">Rechteck des Hauptfensters in Pixeln (minimiert besser das Rechteck im Normalzustand, sonst
/// gilt der Bildschirm aus dem eigenen Eintrag).</param>
/// <param name="MainMaximized">Hauptfenster maximiert: „neben“ teilt den Arbeitsbereich seines Bildschirms.</param>
/// <param name="MainMinimized">Hauptfenster minimiert: kein „neben“.</param>
/// <param name="Cockpits">Einträge der Registry, auch der eigene; leer, wenn sie nicht erreichbar ist.</param>
/// <param name="OwnPid">Prozessnummer dieses Cockpits.</param>
/// <param name="SingleScreen"><c>monitor.singleScreen</c>: <c>beside</c>, <c>background</c> oder <c>never</c>.</param>
/// <param name="Screen"><c>monitor.screen</c>: <c>auto</c>, <c>primary</c> oder eine Nummer ab 1 als Text.</param>
public sealed record AutoLayoutInput(
    IReadOnlyList<ScreenInfo> Screens, PixelRect MainRect, bool MainMaximized, bool MainMinimized,
    IReadOnlyList<CockpitEntry> Cockpits, int OwnPid, string SingleScreen, string Screen);

/// <summary>Art des Platzes: freier (oder fester) Bildschirm, neben dem Cockpit, im Hintergrund, gar nicht öffnen.</summary>
public enum AutoLayoutKind { FreeScreen, Beside, Background, None }

/// <summary>Ergebnis der Platzwahl.</summary>
/// <param name="AgentRect">Rechteck des Agentenfensters in Pixeln (maximiert: der Arbeitsbereich des Bildschirms).</param>
/// <param name="AgentMaximized">Agentenfenster maximieren (allein auf dem freien Bildschirm).</param>
/// <param name="MainRect">Neues Rechteck des Hauptfensters im Normalzustand (nur bei <see cref="AutoLayoutKind.Beside"/>).</param>
/// <param name="Rule">Regel fürs Protokoll.</param>
public sealed record AutoLayout(AutoLayoutKind Kind, PixelRect AgentRect, bool AgentMaximized, PixelRect? MainRect, string Rule);

/// <summary>Spalte des eigenen Agentenfensters auf seinem freien Bildschirm.</summary>
/// <param name="Rect">Rechteck in Pixeln (allein: der Arbeitsbereich).</param>
/// <param name="Index">Stelle ab 0.</param>
/// <param name="Count">Zahl der Spalten (mindestens 1).</param>
public sealed record AutoColumn(PixelRect Rect, int Index, int Count);

/// <summary>Platz des automatisch geöffneten Agentenfensters.</summary>
public static class AgentWindowLayout
{
    /// <summary>Anteil des Agentenfensters an der Fläche „neben dem Cockpit“ (mindestens
    /// <see cref="AgentWindowPlacement.MinWidth"/> DIP).</summary>
    public const double BesideShare = 0.4;

    /// <summary>Mindestbreite des Hauptfensters „neben“ in DIP; darunter öffnet das Fenster im Hintergrund.</summary>
    public const int MinMainWidthDip = 640;

    private const string SingleScreenNever = "never";
    private const string SingleScreenBackground = "background";

    /// <summary>Wählt den Platz nach den Regeln im Kopf der Datei.</summary>
    public static AutoLayout Choose(AutoLayoutInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Screens);
        ArgumentNullException.ThrowIfNull(input.Cockpits);

        if (input.Screens.Count == 0)
            return new AutoLayout(AutoLayoutKind.None, default, false, null, "keine Bildschirme"); // de: Protokoll

        var ordered = input.Screens.OrderBy(s => s.Bounds.Left).ThenBy(s => s.Bounds.Top).ToList();
        var own = input.Cockpits.FirstOrDefault(c => c.Pid == input.OwnPid);
        var mainScreen = ScreenOf(input.Screens, input.MainRect);
        var ownScreen = mainScreen
                        ?? (own is null ? null : ordered.FirstOrDefault(s => s.Bounds == own.MainScreen));

        string prefix;
        var fixedOwn = false;   // fester Bildschirm = der des eigenen Hauptfensters: neben ohne monitor.singleScreen
        if (FixedScreen(input.Screen, ordered, out var missing) is { } fix)
        {
            if (ownScreen is null || fix.Screen.Bounds != ownScreen.Bounds)
                return OnScreen(input, own, fix.Screen, $"fester Bildschirm {fix.Number}");
            prefix = $"fester Bildschirm {fix.Number} ist der des Cockpits; "; // de: Protokoll
            fixedOwn = true;
        }
        else
        {
            prefix = missing ?? "";
            for (var i = 0; i < ordered.Count; i++)
            {
                var s = ordered[i];
                if (s.Primary || s.Bounds == ownScreen?.Bounds || input.Cockpits.Any(c => c.MainScreen == s.Bounds))
                    continue;
                var (index, count) = Slot(input, own, s);
                var column = count == 1 ? s.WorkArea : Column(s.WorkArea, index, count);
                if (column.Right - column.Left < AgentWindowPlacement.Scaled(AgentWindowPlacement.MinWidth, s.Scale))
                {
                    prefix += $"freier Bildschirm {i + 1} zu schmal (Spalte {index + 1}/{count}); ";
                    continue;
                }
                return OnScreen(input, own, s, prefix + $"freier Bildschirm {i + 1}");
            }
        }

        var host = ownScreen ?? ordered.FirstOrDefault(s => s.Primary) ?? ordered[0];
        if (!input.MainMinimized && (fixedOwn || input.SingleScreen is not (SingleScreenNever or SingleScreenBackground)))
        {
            if (mainScreen is null)
                return Background(host, prefix + "Hintergrund: Hauptfenster auf keinem Bildschirm"); // de: Protokoll
            var area = input.MainMaximized ? mainScreen.WorkArea : Intersect(input.MainRect, mainScreen.WorkArea);
            var width = area.Right - area.Left;
            var agent = Math.Max(AgentWindowPlacement.Scaled(AgentWindowPlacement.MinWidth, mainScreen.Scale),
                                 (int)Math.Round(width * BesideShare, MidpointRounding.AwayFromZero));
            var main = width - agent;
            if (main < AgentWindowPlacement.Scaled(MinMainWidthDip, mainScreen.Scale))
                return Background(host, prefix + "Hintergrund: zu schmal"); // de: Protokoll
            return new AutoLayout(AutoLayoutKind.Beside,
                                  new PixelRect(area.Right - agent, area.Top, area.Right, area.Bottom), false,
                                  new PixelRect(area.Left, area.Top, area.Left + main, area.Bottom),
                                  prefix + "neben dem Cockpit"); // de: Protokoll
        }

        if (!fixedOwn && input.SingleScreen == SingleScreenNever)
            return new AutoLayout(AutoLayoutKind.None, default, false, null, prefix + "nicht öffnen: monitor.singleScreen = never"); // de: Protokoll
        return Background(host, prefix + (input.MainMinimized
                                              ? "Hintergrund: minimiert" // de: Protokoll
                                              : "Hintergrund: monitor.singleScreen = background")); // de: Protokoll
    }

    /// <summary>Bildschirm mit dem größten Schnitt mit <paramref name="rect"/> (über <see cref="ScreenInfo.Bounds"/>; bei
    /// Gleichstand der erste der Liste); null ohne Schnitt (etwa minimiert bei (-32000, -32000)) oder ohne Bildschirme.
    /// Für den Host: <see cref="CockpitEntry.MainScreen"/> aus dem Rechteck
    /// des Hauptfensters und <see cref="CockpitEntry.AutoScreen"/> aus <see cref="AutoLayout.AgentRect"/> bei
    /// <see cref="AutoLayoutKind.FreeScreen"/> – dieselbe Rechnung wie in <see cref="Choose"/>.</summary>
    public static ScreenInfo? ScreenOf(IReadOnlyList<ScreenInfo> screens, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(screens);
        return AgentWindowPlacement.Largest(screens, rect);
    }

    /// <summary>Spalte des eigenen Cockpits auf <paramref name="screen"/> beim Nachrücken: dieselbe Rechnung wie Regel 2 in <see cref="Choose"/> – andere Einträge mit AutoScreen =
    /// dieser Bildschirm (je Pid einmal) plus das eigene, nach Started, dann Pid; allein der Arbeitsbereich, sonst
    /// <see cref="Column"/>. Prüft nicht, ob der Bildschirm noch „frei“ ist oder die Spalte breit genug: Das Fenster steht
    /// schon dort und bleibt auf seinem Bildschirm.</summary>
    public static AutoColumn ColumnOn(ScreenInfo screen, IReadOnlyList<CockpitEntry> cockpits, int ownPid)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(cockpits);
        var own = cockpits.FirstOrDefault(c => c.Pid == ownPid);
        var (index, count) = Slot(cockpits, ownPid, own, screen);
        return new AutoColumn(count == 1 ? screen.WorkArea : Column(screen.WorkArea, index, count), index, count);
    }

    private static PixelRect Intersect(PixelRect a, PixelRect b) =>
        new(Math.Max(a.Left, b.Left), Math.Max(a.Top, b.Top), Math.Min(a.Right, b.Right), Math.Min(a.Bottom, b.Bottom));

    /// <summary>Spalte <paramref name="index"/> (ab 0) von <paramref name="count"/> gleich breiten Spalten über die volle
    /// Höhe; ohne Lücke, die Rest-Pixel bekommt die letzte Spalte.</summary>
    public static PixelRect Column(PixelRect workArea, int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
        var width = (workArea.Right - workArea.Left) / count;
        var left = workArea.Left + index * width;
        var right = index == count - 1 ? workArea.Right : left + width;
        return new PixelRect(left, workArea.Top, right, workArea.Bottom);
    }

    /// <summary>Fester Bildschirm aus <c>monitor.screen</c> mit seiner Nummer; null bei auto, unbekanntem Wert oder wenn
    /// er fehlt (dann <paramref name="missing"/> = Anfang der Rule).</summary>
    private static (ScreenInfo Screen, int Number)? FixedScreen(string? screen, List<ScreenInfo> ordered, out string? missing)
    {
        missing = null;
        if (screen == "primary")
        {
            var index = ordered.FindIndex(s => s.Primary);
            if (index >= 0) return (ordered[index], index + 1);
            missing = "Hauptbildschirm fehlt; ";
            return null;
        }
        if (!int.TryParse(screen, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 1)
            return null;
        if (number <= ordered.Count) return (ordered[number - 1], number);
        missing = $"Bildschirm {number} fehlt; ";
        return null;
    }

    /// <summary>Freier bzw. fester Bildschirm: allein maximiert, sonst Spalte nach Startzeit (Regel 2).</summary>
    private static AutoLayout OnScreen(AutoLayoutInput input, CockpitEntry? own, ScreenInfo screen, string label)
    {
        var (index, count) = Slot(input, own, screen);
        var rule = $"{label}, Spalte {index + 1}/{count}";
        return count == 1
            ? new AutoLayout(AutoLayoutKind.FreeScreen, screen.WorkArea, true, null, rule)
            : new AutoLayout(AutoLayoutKind.FreeScreen, Column(screen.WorkArea, index, count), false, null, rule);
    }

    /// <summary>Spalte des eigenen Cockpits (ab 0) und Zahl der Spalten auf <paramref name="screen"/>: andere Einträge mit
    /// AutoScreen = dieser Bildschirm (je Pid einmal) plus das eigene, nach Started, dann Pid (Regel 2).</summary>
    private static (int Index, int Count) Slot(AutoLayoutInput input, CockpitEntry? own, ScreenInfo screen) =>
        Slot(input.Cockpits, input.OwnPid, own, screen);

    private static (int Index, int Count) Slot(IReadOnlyList<CockpitEntry> cockpits, int ownPid, CockpitEntry? own, ScreenInfo screen)
    {
        var order = cockpits
            .Where(c => c.Pid != ownPid && c.AutoScreen == screen.Bounds)
            .DistinctBy(c => c.Pid)
            .Select(c => (c.Started, c.Pid))
            .Append((Started: own?.Started ?? DateTimeOffset.MaxValue, Pid: ownPid))
            .OrderBy(c => c.Started).ThenBy(c => c.Pid)
            .ToList();
        return (order.FindIndex(c => c.Pid == ownPid), order.Count);
    }

    /// <summary>Standardgröße, höchstens der Arbeitsbereich, mittig auf <paramref name="screen"/>, nicht maximiert.</summary>
    private static AutoLayout Background(ScreenInfo screen, string rule) =>
        new(AutoLayoutKind.Background, Centered(screen), false, null, rule);

    /// <summary>Standardgröße (<see cref="AgentWindowPlacement.DefaultWidth"/> × <see cref="AgentWindowPlacement.DefaultHeight"/>
    /// DIP, Pixel mit der Scale von <paramref name="screen"/>), höchstens der Arbeitsbereich, mittig im Arbeitsbereich von
    /// <paramref name="screen"/> (Bildschirm-Pixel). Für „Hintergrund“ (Regel 4) und beim Öffnen von Hand für das
    /// Wiederherstellungsrechteck eines maximierten Fensters allein auf dem freien Bildschirm.</summary>
    internal static PixelRect Centered(ScreenInfo screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var wa = screen.WorkArea;
        var width = Math.Min(AgentWindowPlacement.Scaled(AgentWindowPlacement.DefaultWidth, screen.Scale), wa.Right - wa.Left);
        var height = Math.Min(AgentWindowPlacement.Scaled(AgentWindowPlacement.DefaultHeight, screen.Scale), wa.Bottom - wa.Top);
        var left = wa.Left + (wa.Right - wa.Left - width) / 2;
        var top = wa.Top + (wa.Bottom - wa.Top - height) / 2;
        return new PixelRect(left, top, left + width, top + height);
    }
}
