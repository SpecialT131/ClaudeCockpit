// ArtifactViewSourceTests.cs – Quelltext-Prüfung der Anzeige claude.ai: keine Bridge, keine Entwicklerwerkzeuge
// Stand: 2026-12-01
using System.Text.RegularExpressions;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactViewSourceTests
{
    private static readonly string[] Forbidden =
    [
        "WebMessageReceived",
        "AddHostObjectToScript",
        "AddScriptToExecuteOnDocumentCreated",
        "ExecuteScript",
        "CookieManager",
        "CallDevToolsProtocolMethod",
        "OpenDevToolsWindow",
        "WebResourceRequested",
        "UserAgent",
        "AdditionalBrowserArguments",
        // Rahmen-Navigation, CDP lesend, Antworten samt Kopfzeilen, Nachrichten an die
        // Seite, eigene Erstellungseigenschaften.
        "FrameNavigationStarting",
        "GetDevToolsProtocolEventReceiver",
        "WebResourceResponseReceived",
        "PostWebMessage",
        "CreationProperties",
    ];

    // Adresse am WPF-Steuerelement: Sie stieße ein eigenes Einrichten mit einer Standardumgebung an; der Host lädt nur über Navigate.
    // Zuweisung an .Source mit beliebigem Leerraum, nicht der Vergleich „==“ (der Host prüft „Source is null“).
    private static readonly Regex SourceAssignment = new(@"\.Source\s*=(?!=)", RegexOptions.CultureInvariant);

    // Im XAML: das Attribut Source mit beliebigem Leerraum vor dem Gleichheitszeichen.
    private static readonly Regex XamlSourceAttribute = new(@"\bSource\s*=", RegexOptions.CultureInvariant);

    // Nur im Host: dieselbe Sperre auch über die Abhängigkeitseigenschaft (SetValue).
    private static readonly string[] ForbiddenInHost = ["SourceProperty"];

    private static readonly string[] CallerForbidden =
    [
        "SourceProperty", ".CoreWebView2", "EnsureCoreWebView2Async",
        "NavigationStarting", "NavigationCompleted", "SourceChanged", "ContentLoading", "WebMessage",
    ];

    // Rahmen des Fensters mit dem Router der Kopfseite: alle Sperren der Aufrufer außer „WebMessage“ (RouteCore nimmt
    // die Nachrichten der Kopfseite artifact-window.html; die Anzeige darunter hat keine Bridge).
    private static readonly string[] FrameForbidden = [.. CallerForbidden.Where(w => w != "WebMessage")];

    // Im XAML des Fensters: kein WebView2 aus dem XAML – beide WebView2 legt der Code an (die Adresse sperrt
    // XamlSourceAttribute).
    private static readonly string[] XamlForbidden = ["Microsoft.Web.WebView2"];

    /// <summary>Datei relativ zu src/ClaudeCockpit.App, die Namen, die darin nicht stehen dürfen, und die regulären
    /// Ausdrücke, die darin nichts treffen dürfen.</summary>
    private static readonly (string File, string[] Words, Regex[] Patterns)[] Files =
    [
        (Path.Combine("Hosting", "ArtifactViewHost.cs"), [.. Forbidden, .. ForbiddenInHost], [SourceAssignment]),
        (Path.Combine("Hosting", "ArtifactViewEnvironment.cs"), Forbidden, []),
        ("MainWindow.ArtifactView.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        ("MainWindow.ArtifactSignOut.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        // die Schritte 4–6 des Abmeldens für Hauptfenster und Zentrale (aus MainWindow.ArtifactSignOut.cs).
        (Path.Combine("Hosting", "ArtifactDataEraser.cs"), [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        ("MainWindow.ArtifactWindow.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        ("ArtifactWindow.View.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        ("ArtifactWindow.xaml", [.. Forbidden, .. CallerForbidden, .. XamlForbidden], [SourceAssignment, XamlSourceAttribute]),
        ("ArtifactWindow.xaml.cs", [.. Forbidden, .. FrameForbidden], [SourceAssignment]),
        // das Fenster der Anzeige in der Zentrale (Steuerelement, Host, Fenster; ohne „WebMessage“).
        ("CentralWindow.ArtifactView.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        // das Abmelden der Zentrale ruft ClearDataAsync am Steuerelement der Anzeige.
        ("CentralWindow.Settings.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        // die Reiter der Zentrale (je Reiter ein Steuerelement, Frist, Datei, Befehle 13 und 14).
        ("CentralWindow.ArtifactTabs.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
        // das Cockpit schickt Wunsch und Befehle an die Zentrale (Sprung, Menüeintrag, Abmelden).
        ("MainWindow.CentralArtifact.cs", [.. Forbidden, .. CallerForbidden], [SourceAssignment]),
    ];

    private static string AppSource(string relative)
    {
        var path = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", relative);
        if (!File.Exists(path))
            Assert.Fail($"Quelldatei der Anzeige nicht gefunden: „{path}“.");
        return File.ReadAllText(path);
    }

    [Fact]
    public void Anzeige_hat_keine_Bridge()
    {
        var hits = new List<string>();
        foreach (var (file, words, patterns) in Files)
        {
            var text = AppSource(file);
            foreach (var word in words)
            {
                if (text.Contains(word, StringComparison.Ordinal))
                    hits.Add($"{file}: {word}");
            }
            foreach (var pattern in patterns)
            {
                if (pattern.Match(text) is { Success: true } match)
                    hits.Add($"{file}: {match.Value} ({pattern})");
            }
        }
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData("control.Source = uri;", true)]
    [InlineData("control.Source=uri;", true)]
    [InlineData("x.Source\t=\turi", true)]
    [InlineData("view.Source  =new Uri(u)", true)]
    [InlineData("if (control.Source is not null)", false)]
    [InlineData("_control.Source == null", false)]
    [InlineData("control.SourceChanged += h;", false)]
    [InlineData("new TaskCompletionSource(x)", false)]
    public void Sperre_der_Adresse_trifft_jede_Schreibweise(string code, bool hit)
    {
        Assert.Equal(hit, SourceAssignment.IsMatch(code));
    }

    [Theory]
    [InlineData("<wv:WebView2 Source=\"https://x\" />", true)]
    [InlineData("<wv:WebView2 Source = \"https://x\" />", true)]
    [InlineData("Quelltext-Test ArtifactViewSourceTests", false)]
    public void Sperre_der_Adresse_im_XAML(string xaml, bool hit)
    {
        Assert.Equal(hit, XamlSourceAttribute.IsMatch(xaml));
    }

    /// <summary>Zentrale und Cockpit teilen den Datenordner der Anzeige nur mit gleich
    /// angelegter Umgebung – abweichende Optionen scheitern beim Einrichten des zweiten Steuerelements (0x8007139F). Die Zentrale
    /// legt deshalb keine Umgebung selbst an, sondern nur ArtifactViewHost, der sie über ArtifactViewEnvironment.GetAsync holt;
    /// dort entsteht sie ohne Optionen.</summary>
    [Fact]
    public void Anzeige_der_Zentrale_ohne_Umgebungsoptionen()
    {
        var central = AppSource("CentralWindow.ArtifactView.cs");
        Assert.DoesNotContain("CoreWebView2Environment", central, StringComparison.Ordinal);   // weder Optionen noch eigenes Anlegen
        Assert.Contains("new ArtifactViewHost(", central, StringComparison.Ordinal);
        Assert.DoesNotContain("ArtifactViewEnvironment.GetAsync(", central, StringComparison.Ordinal);   // kein eigener Aufruf

        var host = AppSource(Path.Combine("Hosting", "ArtifactViewHost.cs"));
        Assert.Contains("await ArtifactViewEnvironment.GetAsync(_dataFolder, _log)", host, StringComparison.Ordinal);
        Assert.DoesNotContain("CoreWebView2EnvironmentOptions", host, StringComparison.Ordinal);

        var environment = AppSource(Path.Combine("Hosting", "ArtifactViewEnvironment.cs"));
        Assert.DoesNotContain("CoreWebView2EnvironmentOptions", environment, StringComparison.Ordinal);
        Assert.Contains("CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: folder)", environment,
                        StringComparison.Ordinal);
    }

    /// <summary>Mehrfachklick (2026-12-01): „reveal“ nach dem Stand, nur nach der Regel, nur bei geladener Seite und nicht beim
    /// Schließen; abgedockt weiter das Fenster nach vorn. Der Wartefall zeigt seinen Hinweis nur nach CentralArtifactFlights.</summary>
    [Fact]
    public void Mehrfachklick_Reaktion_im_Hauptfenster()
    {
        var view = AppSource("MainWindow.ArtifactView.cs");
        var from = view.IndexOf("private void ShowArtifactLocal(", StringComparison.Ordinal);
        Assert.True(from >= 0);
        var body = view[from..view.IndexOf("private void ConsentArtifactView(", StringComparison.Ordinal)];
        var state = body.IndexOf("ArtifactStateChanged(before);", StringComparison.Ordinal);
        var reveal = body.IndexOf("ArtifactViewRules.RevealAfterRequest(before, _artifactSession.Status)", StringComparison.Ordinal);
        Assert.True(state >= 0 && reveal > state, "erst der Stand, dann „reveal“");
        Assert.Contains("BringArtifactWindowToFront();", body, StringComparison.Ordinal);
        Assert.Contains("!ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink", body, StringComparison.Ordinal);
        Assert.Contains("HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Reveal)", body, StringComparison.Ordinal);

        var central = AppSource("MainWindow.CentralArtifact.cs");
        Assert.Contains("_centralArtifactFlights.TakeWaitHint(normalized)", central, StringComparison.Ordinal);
        Assert.Contains("_centralArtifactFlights.Waiting(flight)", central, StringComparison.Ordinal);
        Assert.Contains("if (_centralArtifactFlights.End(flight))", central, StringComparison.Ordinal);
    }

    [Fact]
    public void Anzeige_setzt_die_Einstellungen_aus_PB12()
    {
        var text = AppSource(Path.Combine("Hosting", "ArtifactViewHost.cs"));
        string[] settings =
        [
            "AreDevToolsEnabled = false",
            "AreHostObjectsAllowed = false",
            "IsWebMessageEnabled = false",
            "IsReputationCheckingRequired = false",
            "IsPasswordAutosaveEnabled = false",
            "IsGeneralAutofillEnabled = false",
            "AreBrowserAcceleratorKeysEnabled = true",
            "AreDefaultContextMenusEnabled = true",
        ];
        var missing = settings.Where(s => !text.Contains(s, StringComparison.Ordinal)).ToList();
        Assert.Empty(missing);
    }
}
