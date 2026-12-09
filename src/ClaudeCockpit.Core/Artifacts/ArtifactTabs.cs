// ArtifactTabs.cs – Reiter-Modell der Anzeige claude.ai im Fenster der Zentrale
// Stand: 2026-11-25
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Zustand eines Reiters. <c>Consent</c> = Hinweis vor der Anmeldung (nur beim vorderen Reiter).</summary>
public enum ArtifactTabPhase { NotLoaded, Consent, Loading, Shown, Failed, Blocked }

/// <summary>Ein Eintrag für die Datei: Schlüssel, normalisierter Link, gespeicherter Titel (null = keiner).</summary>
public sealed record ArtifactTabEntry(string Key, string Url, string? Title);

/// <summary>Ein Reiter für die Seite; <paramref name="Title"/> ist nie leer, <paramref name="Reason"/> nur bei Failed und Blocked.</summary>
public sealed record ArtifactTabState(string Key, string Title, ArtifactTabPhase Phase, string? Reason);

/// <summary>Unveränderlicher Schnappschuss der Reiter in ihrer Reihenfolge und der Schlüssel des vorderen.</summary>
public sealed record ArtifactTabsView(IReadOnlyList<ArtifactTabState> Tabs, string? Front);

/// <summary>Abgleich eines eingehenden Artefakts mit den vorhandenen Reitern über die Aliase des Verzeichnisses.</summary>
public static class ArtifactTabMatch
{
    /// <summary>Schlüssel eines vorhandenen Reiters für dasselbe Artefakt oder null. Treffer: gleicher Schlüssel, gleicher Link
    /// oder gleicher Verzeichnisschlüssel (<paramref name="resolve"/>: Schlüssel oder Link → Verzeichnisschlüssel, null =
    /// unbekannt; aufgelöst wird beim Reiter sein Schlüssel oder sein Link, beim eingehenden Schlüssel oder Link).</summary>
    public static string? Existing(IReadOnlyList<ArtifactTabEntry> entries, string key, string normalizedUrl,
                                   Func<string, string?> resolve)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(resolve);
        var direct = entries.FirstOrDefault(e => string.Equals(e.Key, key, StringComparison.Ordinal))
                     ?? entries.FirstOrDefault(e => string.Equals(e.Url, normalizedUrl, StringComparison.Ordinal));
        if (direct != null) return direct.Key;
        var incoming = resolve(key) ?? resolve(normalizedUrl);
        if (incoming == null) return null;
        foreach (var e in entries)
        {
            var own = resolve(e.Key) ?? resolve(e.Url);
            if (string.Equals(own, incoming, StringComparison.Ordinal)) return e.Key;
        }
        return null;
    }
}

public sealed class ArtifactTabs
{
    private sealed class Tab(string key, string url, string? title)
    {
        public string Key { get; } = key;
        public string Url { get; } = url;
        public string? Title { get; set; } = title;
        public ArtifactTabPhase Phase { get; set; }
        public string? Reason { get; set; }
        public DateTimeOffset? NotFrontSince { get; set; }
    }

    private readonly List<Tab> _tabs = [];

    /// <summary>In diesem Lauf gab es ein „Weiter“: kein Hinweis mehr bis zum Abmelden.</summary>
    private bool _consented;

    /// <summary>Seit dem Abmelden gab es kein „Weiter“: auch ein bestehender Datenordner zählt nicht.</summary>
    private bool _signedOut;

    /// <summary>Schlüssel des vorderen Reiters; null ohne Reiter.</summary>
    public string? Front { get; private set; }

    /// <summary>Schnappschuss für die Seite (neue Listen bei jedem Aufruf).</summary>
    public ArtifactTabsView View => new(
        _tabs.Select(t => new ArtifactTabState(t.Key, TitleOf(t), t.Phase, t.Reason)).ToList(), Front);

    /// <summary>Reihenfolge für die Datei, mit dem gespeicherten Titel (nicht dem Ersatztitel).</summary>
    public IReadOnlyList<ArtifactTabEntry> Entries => _tabs.Select(t => new ArtifactTabEntry(t.Key, t.Url, t.Title)).ToList();

    /// <summary>Normalisierter Link des Reiters; null, wenn es ihn nicht gibt.</summary>
    public string? UrlOf(string key) => Get(key)?.Url;

    /// <summary>Schlüssel eines vorhandenen Reiters mit diesem Schlüssel oder diesem normalisierten Link (Ordinal); sonst null.</summary>
    public string? Find(string key, string normalizedUrl)
    {
        var t = _tabs.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.Ordinal))
                ?? _tabs.FirstOrDefault(x => string.Equals(x.Url, normalizedUrl, StringComparison.Ordinal));
        return t?.Key;
    }

    /// <summary>Ersetzt alle Reiter; alle sind NotLoaded, doppelte Schlüssel fallen weg (der erste bleibt). Ist
    /// <paramref name="front"/> null oder unbekannt, wird der erste vorn. Der Hinweis-Zustand bleibt.</summary>
    public void Restore(IReadOnlyList<ArtifactTabEntry> entries, string? front)
    {
        _tabs.Clear();
        foreach (var e in entries)
        {
            if (string.IsNullOrEmpty(e.Key) || _tabs.Any(t => t.Key == e.Key)) continue;
            _tabs.Add(new Tab(e.Key, e.Url, NullIfBlank(e.Title)));
        }
        Front = front != null && Get(front) != null ? front : _tabs.Count > 0 ? _tabs[0].Key : null;
    }

    /// <summary>Ein Artefakt zeigen: ein vorhandener Reiter (gleicher Schlüssel oder Link) wird gewählt, sonst kommt ein neuer
    /// rechts dazu und wird vorn. Rückgabe: Schlüssel, den der Host jetzt laden soll, sonst null (auch beim Hinweis).</summary>
    public string? Open(string key, string url, string? title, bool dataFolderExists, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var found = Find(key, url);
        if (found == null)
        {
            _tabs.Add(new Tab(key, url, NullIfBlank(title)));
            found = key;
        }
        return Select(found, dataFolderExists, now);
    }

    /// <summary>Einen Reiter nach vorn holen. NotLoaded lädt (Rückgabe = Schlüssel, oder null beim Hinweis), Failed und
    /// Blocked laden nicht (nur <see cref="Load"/>), ein geladener gibt null.</summary>
    public string? Select(string key, bool dataFolderExists, DateTimeOffset now)
    {
        var t = Get(key);
        if (t == null) return null;
        if (Front != key)
        {
            var old = Front == null ? null : Get(Front);
            if (old != null)
            {
                old.NotFrontSince = now;
                if (old.Phase == ArtifactTabPhase.Consent) old.Phase = ArtifactTabPhase.NotLoaded;
            }
            Front = key;
        }
        t.NotFrontSince = null;
        return t.Phase == ArtifactTabPhase.NotLoaded ? StartLoad(t, dataFolderExists) : null;
    }

    /// <summary>„Laden“ und „Neu laden“ (nicht bei Hinweis oder laufendem Laden); Rückgabe wie <see cref="Select"/>.</summary>
    public string? Load(string key, bool dataFolderExists)
    {
        var t = Get(key);
        if (t == null || t.Phase is ArtifactTabPhase.Consent or ArtifactTabPhase.Loading) return null;
        return StartLoad(t, dataFolderExists);
    }

    /// <summary>„Weiter“ im Hinweis: der vordere Reiter im Hinweis lädt (Rückgabe = sein Schlüssel); sonst null.</summary>
    public string? Consent()
    {
        var t = Front == null ? null : Get(Front);
        if (t == null || t.Phase != ArtifactTabPhase.Consent) return null;
        _consented = true;
        _signedOut = false;
        t.Phase = ArtifactTabPhase.Loading;
        t.Reason = null;
        return t.Key;
    }

    /// <summary>Der Host hat den Reiter geladen (nur aus Loading).</summary>
    public void Loaded(string key)
    {
        var t = Get(key);
        if (t is { Phase: ArtifactTabPhase.Loading }) { t.Phase = ArtifactTabPhase.Shown; t.Reason = null; }
    }

    /// <summary>Laden gescheitert (aus Loading) oder abgestürzt (<see cref="ArtifactViewReasons.Crashed"/>, auch aus Shown).</summary>
    public void Failed(string key, string reason)
    {
        var t = Get(key);
        if (t == null) return;
        if (t.Phase == ArtifactTabPhase.Loading || (t.Phase == ArtifactTabPhase.Shown && reason == ArtifactViewReasons.Crashed))
        {
            t.Phase = ArtifactTabPhase.Failed;
            t.Reason = reason;
        }
    }

    /// <summary>Die Prüfung der Umgebung sperrt den Reiter (nur aus Loading).</summary>
    public void Blocked(string key, string reason)
    {
        var t = Get(key);
        if (t is { Phase: ArtifactTabPhase.Loading }) { t.Phase = ArtifactTabPhase.Blocked; t.Reason = reason; }
    }

    /// <summary>Der Host hat den Reiter entladen: NotLoaded, Platz und Name bleiben.</summary>
    public void Unload(string key)
    {
        var t = Get(key);
        if (t == null) return;
        t.Phase = ArtifactTabPhase.NotLoaded;
        t.Reason = null;
    }

    /// <summary>Reiter schließen; war er vorn, wird der rechte Nachbar vorn, am Ende der linke (ohne ihn zu laden). Rückgabe: ob es ihn gab.</summary>
    public bool Close(string key)
    {
        var i = _tabs.FindIndex(t => t.Key == key);
        if (i < 0) return false;
        _tabs.RemoveAt(i);
        if (Front == key)
        {
            var next = _tabs.Count == 0 ? null : _tabs[Math.Min(i, _tabs.Count - 1)];
            Front = next?.Key;
            if (next != null) next.NotFrontSince = null;
        }
        return true;
    }

    /// <summary>Alle Reiter außer <paramref name="key"/> schließen; dieser wird vorn (ohne zu laden). Rückgabe: die geschlossenen Schlüssel.</summary>
    public IReadOnlyList<string> CloseOthers(string key)
    {
        var keep = Get(key);
        if (keep == null) return [];
        var closed = _tabs.Where(t => t != keep).Select(t => t.Key).ToList();
        _tabs.RemoveAll(t => t != keep);
        Front = key;
        keep.NotFrontSince = null;
        return closed;
    }

    /// <summary>Verdeckte Reiter mit Steuerelement (<see cref="ArtifactTabLayout.HoldsControl"/>: Shown, Loading und Failed
    /// außer nach einem Absturz), die seit mindestens <paramref name="after"/> nicht vorn sind. Der vordere ist nie dabei,
    /// <paramref name="after"/> ≤ 0 heißt nie.</summary>
    public IReadOnlyList<string> DueForUnload(DateTimeOffset now, TimeSpan after)
    {
        if (after <= TimeSpan.Zero) return [];
        return _tabs
            .Where(t => t.Key != Front
                        && ArtifactTabLayout.HoldsControl(t.Phase, t.Reason)
                        && t.NotFrontSince is { } since && now - since >= after)
            .Select(t => t.Key).ToList();
    }

    /// <summary>Fenster zu oder Einstellung aus: alle NotLoaded, Reihenfolge und vorderer Reiter bleiben.</summary>
    public void ReleaseAll()
    {
        foreach (var t in _tabs) { t.Phase = ArtifactTabPhase.NotLoaded; t.Reason = null; }
    }

    /// <summary>Abgemeldet: keine Reiter, <see cref="Front"/> null, der Hinweis gilt wieder (auch bei bestehendem Datenordner).</summary>
    public void SignedOut()
    {
        _tabs.Clear();
        Front = null;
        _consented = false;
        _signedOut = true;
    }

    /// <summary>Titel des Eintrags setzen; null oder leer = wieder der Ersatztitel.</summary>
    public void SetTitle(string key, string? title)
    {
        var t = Get(key);
        if (t != null) t.Title = NullIfBlank(title);
    }

    private string? StartLoad(Tab t, bool dataFolderExists)
    {
        if (_signedOut || (!_consented && !dataFolderExists))
        {
            if (Front != t.Key) return null;
            t.Phase = ArtifactTabPhase.Consent;
            t.Reason = null;
            return null;
        }
        t.Phase = ArtifactTabPhase.Loading;
        t.Reason = null;
        return t.Key;
    }

    private Tab? Get(string key) => _tabs.FirstOrDefault(t => t.Key == key);

    private static string TitleOf(Tab t)
        => t.Title ?? HostTexts.ArtifactTabFallbackTitle(ArtifactLinks.ShortId(t.Url));

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
