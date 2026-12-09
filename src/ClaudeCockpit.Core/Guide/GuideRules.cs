// GuideRules.cs – reine Regeln der Anleitung
// Zweck: Gültigkeit von Kennung und Version, Entscheidung Bestand/neu (EA12), Grundstand, „gesehen“,
//        Zurücksetzen, Angebot nach drei Starts (EA13, EA14). Alle Funktionen sind rein: sie liefern einen neuen Zustand
//        oder, wenn sich nichts ändert, dasselbe Objekt (ReferenceEquals), und wirfen nie.
// Stand: 2026-12-04
namespace ClaudeCockpit.Core.Guide;

public static class GuideRules
{
    /// <summary>Kennung des Angebots im Cockpit („nach 3 Starts ohne Antwort gesehen“).</summary>
    public const string OfferId = "cockpit.offer";

    /// <summary>Kennung des Hinweises „Neu: Anleitung“; eine Neuinstallation sieht ihn nie.</summary>
    public const string WhatsNewId = "whatsnew.guide";

    /// <summary>Starts, nach denen ein unbeantwortetes Angebot als gesehen gilt (EA13).</summary>
    public const int OfferLimit = 3;

    /// <summary>Höchstzahl der Einträge in „seen“.</summary>
    public const int MaxEntries = 64;

    /// <summary>Höchste gültige Version.</summary>
    public const int MaxVersion = 999;

    private const int MaxIdLength = 64;
    private const int MaxIdParts = 4;

    /// <summary>Kennung <c>^[a-z]+(\.[a-z]+){1,3}$</c>, höchstens 64 Zeichen (ohne Regex, ohne Zeilenende-Ausnahme).</summary>
    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxIdLength) return false;
        var parts = 1;
        var partLength = 0;
        foreach (var c in id)
        {
            if (c is >= 'a' and <= 'z') { partLength++; continue; }
            if (c != '.' || partLength == 0) return false;
            parts++;
            partLength = 0;
        }
        return partLength > 0 && parts is >= 2 and <= MaxIdParts;
    }

    public static bool IsValidVersion(int v) => v is >= 1 and <= MaxVersion;

    /// <summary>EA12: Bestand, wenn <c>config.json</c> schon vor dem Start dieses Prozesses entstand; sonst neu.</summary>
    public static GuideInstall DecideInstall(DateTime? configCreatedUtc, DateTime processStartUtc) =>
        DecideInstall(configCreatedUtc, null, processStartUtc);

    /// <summary>Bestand auch, wenn <c>window.json</c> (im Ordner von <c>guide.json</c>) vor dem Start dieses Prozesses
    /// zuletzt geschrieben wurde. Grund: <c>ConfigStore</c> ersetzt <c>config.json</c> über eine Temp-Datei und <c>File.Move</c>; die
    /// Erstellungszeit kann danach jünger sein als der Prozess, obwohl der Nutzer die Datei lange hat. Beide fehlen oder sind nicht älter als
    /// der Start: neu.</summary>
    public static GuideInstall DecideInstall(DateTime? configCreatedUtc, DateTime? windowWrittenUtc, DateTime processStartUtc) =>
        (configCreatedUtc is { } created && created < processStartUtc) || (windowWrittenUtc is { } written && written < processStartUtc)
            ? GuideInstall.Existing
            : GuideInstall.New;

    public static GuideState Fresh(GuideInstall install) =>
        new(install, Baselined: false, new Dictionary<string, GuideSeen>(StringComparer.Ordinal), OfferStarts: 0, OfferAccepted: false);

    public static GuideState Baseline(GuideState s, IReadOnlyList<GuideItem> known, DateOnly today)
    {
        if (s.Baselined) return s;
        var items = s.Install == GuideInstall.Existing
            ? known.Where(i => i.Id != WhatsNewId).ToList()
            : known.Where(i => i.Id == WhatsNewId).ToList();
        return MarkSeen(s, items, today) with { Baselined = true };
    }

    /// <summary>Trägt gesehene Hinweise ein; die Version sinkt nie, ungültige Einträge entfallen, ab 64 Einträgen kommen keine
    /// neuen hinzu.</summary>
    public static GuideState MarkSeen(GuideState s, IReadOnlyList<GuideItem> items, DateOnly today)
    {
        Dictionary<string, GuideSeen>? copy = null;
        var at = Day(today);
        foreach (var item in items)
        {
            if (!IsValidId(item.Id) || !IsValidVersion(item.V)) continue;
            var current = (IReadOnlyDictionary<string, GuideSeen>?)copy ?? s.Seen;
            if (current.TryGetValue(item.Id, out var old))
            {
                if (old.V >= item.V) continue;
            }
            else if (current.Count >= MaxEntries)
            {
                continue;
            }
            copy ??= new Dictionary<string, GuideSeen>(s.Seen, StringComparer.Ordinal);
            copy[item.Id] = new GuideSeen(item.V, at);
        }
        return copy is null ? s : s with { Seen = copy };
    }

    /// <summary>leere Liste = alles vergessen (auch das Angebot); sonst nur diese Kennungen. Entscheidung und
    /// <c>Baselined</c> bleiben.</summary>
    public static GuideState Reset(GuideState s, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0)
            return s with { Seen = new Dictionary<string, GuideSeen>(StringComparer.Ordinal), OfferStarts = 0, OfferAccepted = false };
        var copy = new Dictionary<string, GuideSeen>(s.Seen, StringComparer.Ordinal);
        var changed = false;
        foreach (var id in ids) changed |= copy.Remove(id);
        return changed ? s with { Seen = copy } : s;
    }

    /// <summary>EA13: ein weiterer Start mit sichtbarem Angebot; beim <see cref="OfferLimit"/>-ten gilt es als gesehen.</summary>
    public static GuideState OfferShown(GuideState s, int offerVersion, DateOnly today)
    {
        var next = s with { OfferStarts = s.OfferStarts + 1 };
        return next.OfferStarts >= OfferLimit ? MarkSeen(next, [new GuideItem(OfferId, offerVersion)], today) : next;
    }

    /// <summary>EA14: Antwort des Nutzers; der Zähler beginnt neu.</summary>
    public static GuideState OfferAccepted(GuideState s) => s with { OfferAccepted = true, OfferStarts = 0 };

    public static bool IsSeen(GuideState s, string id, int v) => s.Seen.TryGetValue(id, out var seen) && seen.V >= v;

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
