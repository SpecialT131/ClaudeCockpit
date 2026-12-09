// GuideSeriesGate.cs – Freigabe einer Folge der Anleitung je Prozess
// Zweck: Je Prozess zeigt höchstens ein Fenster eine automatische Folge (Zentrale beim Öffnen, Agentenfenster, Angebot im Cockpit).
//        Wer zuerst fragt, bekommt sie; derselbe Besitzer darf erneut fragen; ein anderer wartet. „Take“ nimmt sie auch gegen einen
//        Besitzer (vom Nutzer angestoßene Folgen). „Leave“ gibt nur der Besitzer frei. Reine Logik ohne Fenster; der Host ruft sie auf dem
//        UI-Thread, ein Schloss schützt sie trotzdem gegen den Thread-Pool.
// Stand: 2026-12-04
namespace ClaudeCockpit.Core.Guide;

/// <summary>Namen der Besitzer einer Folge (feste Texte, nie aus der Seite).</summary>
public static class GuideOwners
{
    public const string Main = "main";
    public const string Agents = "agents";
    public const string Central = "central";
}

/// <summary>Freigabe einer Folge je Prozess (siehe Kopf).</summary>
public sealed class GuideSeriesGate
{
    private readonly object _lock = new();
    private string? _holder;

    /// <summary>Besitzer der Folge oder null.</summary>
    public string? Holder { get { lock (_lock) return _holder; } }

    /// <summary>Freigabe, wenn niemand sie hält oder <paramref name="owner"/> sie schon hält.</summary>
    public bool TryEnter(string owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (_lock)
        {
            if (_holder is not null && _holder != owner) return false;
            _holder = owner;
            return true;
        }
    }

    /// <summary>Nimmt die Freigabe auch gegen einen anderen Besitzer.</summary>
    public void Take(string owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (_lock) _holder = owner;
    }

    /// <summary>Gibt die Freigabe nur frei, wenn <paramref name="owner"/> sie hält.</summary>
    public void Leave(string owner)
    {
        lock (_lock)
        {
            if (_holder == owner) _holder = null;
        }
    }
}