// OwnerPlacementWatch.cs
// Stand: 2026-11-21
namespace ClaudeCockpit.Core.Windowing;

/// <summary>Was die Erkennung vom Fenster liest (App: Win32 am Handle). Pixel wie GetWindowRect.</summary>
public interface IWindowPlacementProbe
{
    /// <summary>Das Fenster ist offen und hat ein Handle (sonst fragt die Erkennung nichts).</summary>
    bool Available { get; }

    /// <summary>GetWindowRect jetzt; null = nicht lesbar.</summary>
    PixelRect? WindowRect { get; }

    /// <summary>Maximiert (IsZoomed).</summary>
    bool IsMaximized { get; }

    /// <summary>Minimiert (IsIconic).</summary>
    bool IsMinimized { get; }

    /// <summary>Angedockt (IsWindowArranged).</summary>
    bool IsArranged { get; }
}

public sealed class OwnerPlacementWatch
{
    private readonly IWindowPlacementProbe _probe;
    private readonly bool _maximizeRequested;
    private readonly bool _arrangedBaseline;
    private int _ownPlacement;              // eigene Platzierung läuft (Tiefe)
    private PixelRect? _sizeMoveStart;      // Rechteck bei WM_ENTERSIZEMOVE
    private PixelRect? _lastSetRect;        // Fensterrechteck nach der letzten eigenen Platzierung
    private bool _lastSetMaximized;         // dabei selbst maximiert gesetzt („maximiert“ allein zählt dann nicht)
    private bool _lastSetArranged;          // dabei noch angedockt (nur mit arrangedBaseline; „angedockt“ allein zählt dann nicht)

    /// <param name="probe">Werte des Fensters.</param>
    /// <param name="maximizeRequested">Das Cockpit setzt das Fenster selbst maximiert (eigene Lage „maximiert“ über
    /// WindowPlacementStore.Apply); dann gilt ein beim Merken maximiertes Fenster als selbst maximiert.</param>
    /// <param name="arrangedBaseline">Ist das Fenster beim
    /// Merken noch angedockt (Windows hebt „angedockt“ nach eigenem Setzen vielleicht nicht auf – **Annahme**, Learn
    /// „IsWindowArranged“ schweigt), zählt „angedockt“ allein nicht; dann entscheidet das Rechteck. Standard false
    /// (Nebenfenster unverändert).</param>
    public OwnerPlacementWatch(IWindowPlacementProbe probe, bool maximizeRequested, bool arrangedBaseline = false)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _maximizeRequested = maximizeRequested;
        _arrangedBaseline = arrangedBaseline;
    }

    /// <summary>Vom Einrichten bis zum Ende der ersten Platzierung (BeginPlacing … EndPlacing).</summary>
    public bool Placing { get; private set; }

    /// <summary>Die modale Schleife läuft.</summary>
    public bool SizeMove { get; private set; }

    public bool Changed { get; private set; }

    /// <summary>Beginn der ersten Platzierung (SourceInitialized).</summary>
    public void BeginPlacing() => Placing = true;

    public void EndPlacing()
    {
        Placing = false;
        RememberSetRect();
    }

    /// <summary>Eigene Platzierung: Während <paramref name="place"/> läuft, zählt keine Änderung. Gibt dessen Ergebnis
    /// zurück.</summary>
    public bool Own(Func<bool> place)
    {
        ArgumentNullException.ThrowIfNull(place);
        _ownPlacement++;
        try
        {
            return place();
        }
        finally
        {
            _ownPlacement--;
        }
    }

    /// <summary>Fensterrechteck von jetzt als zuletzt selbst gesetzt merken, samt „selbst maximiert“ (nur mit Fenster,
    /// nicht minimiert).</summary>
    public void RememberSetRect()
    {
        if (!_probe.Available || _probe.IsMinimized) return;
        if (_probe.WindowRect is { } rect)
        {
            _lastSetRect = rect;
            _lastSetMaximized = _probe.IsMaximized && _maximizeRequested;
            _lastSetArranged = _arrangedBaseline && _probe.IsArranged;
        }
    }

    /// <summary>Beim letzten Merken war das Fenster noch angedockt.</summary>
    public bool SetArranged => _lastSetArranged;

    public OwnerPlacementChange Check(PixelRect? fallback = null)
    {
        if (Changed || SizeMove || !_probe.Available) return OwnerPlacementChange.None;
        var change = OwnerPlacement.Detect(_lastSetRect ?? fallback, _probe.WindowRect, _probe.IsMaximized,
                                           _probe.IsMinimized, _probe.IsArranged && !_lastSetArranged,
                                           Placing || _ownPlacement > 0, setMaximized: _lastSetMaximized);
        if (change != OwnerPlacementChange.None)
            Changed = true;
        return change;
    }

    /// <summary>WM_ENTERSIZEMOVE: die modale Schleife beginnt.</summary>
    public void EnterSizeMove()
    {
        SizeMove = true;
        _sizeMoveStart = _probe.WindowRect;
    }

    /// <summary>WM_EXITSIZEMOVE: Ende der Schleife, dann <see cref="Check"/> mit dem Rechteck vom Anfang als Rückfall.</summary>
    public OwnerPlacementChange ExitSizeMove()
    {
        var start = _sizeMoveStart;
        SizeMove = false;
        _sizeMoveStart = null;
        return Check(start);
    }
}
