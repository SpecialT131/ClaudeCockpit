// CockpitOrigin.cs – Herkunft der Cockpit-Oberfläche: virtueller Host cockpit.example und die Regel, welche
//                    Adressen als eigene Seite gelten
// Zweck: wwwroot liegt unter https://cockpit.example/
//        (SetVirtualHostNameToFolderMapping), Navigation nur innerhalb https://cockpit.example/. Der Host bricht jede
//        andere Navigation ab und nimmt Nachrichten nur von eigenen Seiten an. Links öffnet nur UrlPolicy.
// Stand: 2026-12-05
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Bridge;

public static class CockpitOrigin
{
    /// <summary>Virtueller Hostname, auf den die App den Ordner <c>wwwroot</c> abbildet.</summary>
    public const string HostName = "cockpit.example";

    /// <summary>Seite, die der Host nach dem Start lädt.</summary>
    public const string StartPage = "https://" + HostName + "/index.html";

    /// <summary>Seite des Agentenfensters: eine für alle Agenten, ohne Fragment.</summary>
    public const string AgentsPage = "https://" + HostName + "/agents.html";

    /// <summary>Seite des Archivfensters: eine für alle Ansichten, ohne Fragment.</summary>
    public const string ArchivePage = "https://" + HostName + "/archive.html";

    /// <summary>Seite des Nutzungsfensters: der abgedockte Reiter „Nutzung“,
    /// ohne Fragment.</summary>
    public const string UsagePage = "https://" + HostName + "/usage.html";

    /// <summary>Kopfseite des Fensters der abgedockten Anzeige claude.ai, ohne
    /// Fragment.</summary>
    public const string ArtifactWindowPage = "https://" + HostName + "/artifact-window.html";

    /// <summary>Seite des Fensters „Aufgaben“: alle Aufgaben, ohne Fragment, höchstens
    /// ein Fenster je Cockpit.</summary>
    public const string TasksPage = "https://" + HostName + "/tasks.html";

    /// <summary>Seite des Fensters der Zentrale: ohne Fragment, höchstens eine
    /// Zentrale je Benutzer; feste Liste ihrer Nachrichten in <see cref="CentralMessages"/>.</summary>
    public const string CentralPage = "https://" + HostName + "/central.html";

    /// <summary>Seite des Vorschaufensters: eine Seite, die Kennung des Reiters im Fragment
    /// (<c>preview.html#p3</c>). Die Kennung muss <c>^[A-Za-z0-9_-]{1,40}$</c> genügen (wie <c>tab</c> der Nachrichten),
    /// sonst <see cref="ArgumentException"/>.</summary>
    public static string PreviewPage(string tab)
    {
        if (tab is null || !TabPattern.IsMatch(tab)) throw new ArgumentException("Ungültige Kennung eines Vorschau-Reiters.", nameof(tab));
        return "https://" + HostName + "/preview.html#" + tab;
    }

    // \z statt $: $ ließe ein abschließendes „\n“ zu.
    private static readonly Regex TabPattern = new(@"^[A-Za-z0-9_-]{1,40}\z", RegexOptions.CultureInvariant);

    private const string Authority = "https://" + HostName;

    /// <summary>Ob <paramref name="uri"/> eine Seite der Cockpit-Oberfläche ist (Regeln im Kopf der Datei).</summary>
    public static bool IsInternal(string? uri)
    {
        if (string.IsNullOrEmpty(uri) || !Uri.TryCreate(uri, UriKind.Absolute, out var u)) return false;

        // GetLeftPart(Authority) = Schema, Benutzerangabe, Host und ein abweichender Port (der Standardport fehlt);
        // Schema und Host sind dort klein geschrieben. Gleichheit prüft damit Schema, Host, Port und „ohne Benutzer“.
        return string.Equals(u.GetLeftPart(UriPartial.Authority), Authority, StringComparison.Ordinal);
    }

    /// <summary>Hängt die Query mit Sprache und Formatprofil (<see cref="Texts.LocaleQuery"/>) an eine Seite: vor ein Fragment
    /// (<c>#…</c>), nach einer vorhandenen Query mit „&amp;“. Eine leere Query lässt die Adresse unverändert.</summary>
    public static string WithLocale(string page, string query)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (string.IsNullOrEmpty(query)) return page;
        if (query[0] == '?') query = query[1..];
        if (query.Length == 0) return page;
        var hash = page.IndexOf('#');
        var path = hash < 0 ? page : page[..hash];
        var fragment = hash < 0 ? "" : page[hash..];
        return path + (path.Contains('?') ? "&" : "?") + query + fragment;
    }

    /// <summary>Adresse eines <c>iframe</c>-Inhalts der Markdown-Vorschau.</summary>
    private const string SrcdocUri = "about:srcdoc";

    /// <summary>Ob ein Rahmen (iframe) der Oberfläche <paramref name="uri"/> laden darf: eine eigene Seite
    /// (<see cref="IsInternal"/>) oder genau <c>about:srcdoc</c> (ordinal; Regeln im Kopf der Datei). Nur für Frames.</summary>
    public static bool IsAllowedFrame(string? uri) =>
        string.Equals(uri, SrcdocUri, StringComparison.Ordinal) || IsInternal(uri);
}
