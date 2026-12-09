// PermissionDefaultsTests.cs – geerbter Freigabemodus (permissions.defaultMode) aus Claudes Einstellungsdateien, nur lesend
// Stand: 2026-11-17
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class PermissionDefaultsTests
{
    private const string Managed = @"C:\Program Files\ClaudeCode\managed-settings.json";
    private const string Folder = @"C:\Projekte\Beispiel";
    private const string Home = @"C:\Users\Max\.claude";
    private const string Local = @"C:\Projekte\Beispiel\.claude\settings.local.json";
    private const string Project = @"C:\Projekte\Beispiel\.claude\settings.json";
    private const string User = @"C:\Users\Max\.claude\settings.json";

    private static readonly PermissionInputs Inputs = new(Managed, Folder, Home);

    private static string Mode(string mode) => $$"""{ "permissions": { "defaultMode": "{{mode}}" } }""";

    private static Func<string, string?> Reader(Dictionary<string, string> files, List<string>? read = null) => path =>
    {
        read?.Add(path);
        return files.TryGetValue(path, out var text) ? text : null;
    };

    [Fact]
    public void Rangfolge_managed_vor_Projekt_vor_Nutzer()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Managed] = Mode("plan"),
            [Local] = Mode("acceptEdits"),
            [Project] = Mode("default"),
            [User] = Mode("bypassPermissions"),
        };

        Assert.Equal(new PermissionDefault("plan", PermissionDefaults.SourceManaged, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));

        files.Remove(Managed);
        Assert.Equal(new PermissionDefault("acceptEdits", PermissionDefaults.SourceLocal, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));

        files.Remove(Local);
        Assert.Equal(new PermissionDefault("default", PermissionDefaults.SourceProject, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));

        files.Remove(Project);
        Assert.Equal(new PermissionDefault("bypassPermissions", PermissionDefaults.SourceUser, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));

        // Ohne Pfad der managed settings zählt die Ebene nicht; eine Datei ohne defaultMode auch nicht.
        files[Managed] = Mode("plan");
        files[Local] = """{ "permissions": { "allow": ["WebSearch"] }, "model": "sonnet" }""";
        Assert.Equal(new PermissionDefault("bypassPermissions", PermissionDefaults.SourceUser, null),
            PermissionDefaults.FindDefaultMode(Inputs with { ManagedSettingsPath = null }, Reader(files)));
    }

    [Fact]
    public void Kommentare_erlaubt()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [User] = """
                // Einstellungen des Nutzers
                {
                  /* Freigaben */
                  "permissions": {
                    "defaultMode": "acceptEdits" // so arbeite ich
                  }
                }
                """,
        };

        Assert.Equal(new PermissionDefault("acceptEdits", PermissionDefaults.SourceUser, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    [Fact]
    public void Fehlt_ergibt_null()
    {
        var read = new List<string>();
        Assert.Equal(new PermissionDefault(null, null, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(new(), read)));

        // Gelesen werden genau die vier Dateien, in der Rangfolge.
        Assert.Equal([Managed, Local, Project, User], read);

        // Ein Leser, der wirft (Zugriff verweigert), zählt wie eine fehlende Datei.
        Assert.Equal(new PermissionDefault(null, null, null), PermissionDefaults.FindDefaultMode(Inputs, _ => throw new UnauthorizedAccessException()));
    }

    [Theory]
    [InlineData("{ kaputt")]
    [InlineData("""{ "permissions": { "defaultMode": "plan" }, "permissions": { "defaultMode": "auto" } }""")]   // doppelter Schlüssel
    [InlineData("""{ "permissions": { "defaultMode": "plan" } """)]
    [InlineData("""[ { "permissions": { "defaultMode": "plan" } } ]""")]
    [InlineData("""{ "permissions": { "defaultMode": 5 } }""")]
    [InlineData("""{ "permissions": { "defaultMode": "" } }""")]
    [InlineData("""{ "permissions": { "defaultMode": "  " } }""")]
    [InlineData("""{ "permissions": { "defaultMode": null } }""")]
    [InlineData("""{ "permissions": "defaultMode" }""")]
    [InlineData("""{ "defaultMode": "plan" }""")]
    [InlineData("")]
    public void Kaputtes_JSON_wird_uebergangen(string broken)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Managed] = broken,
            [Local] = broken,
            [Project] = broken,
            [User] = Mode("dontAsk"),
        };

        Assert.Equal(new PermissionDefault("dontAsk", PermissionDefaults.SourceUser, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    // Laut Doku wirken „auto“ und „bypassPermissions“ in den Projektdateien nicht (Standard statt Nutzerwert).

    [Fact]
    public void Projekt_auto_wirkt_nicht()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Project] = Mode("auto"), [User] = Mode("acceptEdits") };

        Assert.Equal(new PermissionDefault("default", PermissionDefaults.SourceProject, "auto"), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    [Fact]
    public void Projekt_bypass_wirkt_nicht()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Project] = Mode("bypassPermissions"), [User] = Mode("acceptEdits") };

        Assert.Equal(new PermissionDefault("default", PermissionDefaults.SourceProject, "bypassPermissions"), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    [Fact]
    public void Lokal_bypass_wirkt_nicht()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Local] = Mode("bypassPermissions"), [User] = Mode("plan") };

        Assert.Equal(new PermissionDefault("default", PermissionDefaults.SourceLocal, "bypassPermissions"), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    [Fact]
    public void Nutzer_bypass_wirkt()
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [User] = Mode("bypassPermissions") };

        Assert.Equal(new PermissionDefault("bypassPermissions", PermissionDefaults.SourceUser, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    [Fact]
    public void Managed_sperrt_bypass()
    {
        const string disable = """{ "permissions": { "disableBypassPermissionsMode": "disable" } }""";
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Managed] = disable, [User] = Mode("bypassPermissions") };

        Assert.Equal(new PermissionDefault("default", PermissionDefaults.SourceUser, "bypassPermissions"), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));

        // Ohne die Sperre bleibt es bei bypassPermissions; eine Sperre ändert andere Modi nicht.
        files[Managed] = """{ "permissions": { "disableBypassPermissionsMode": "allow" } }""";
        Assert.Equal(new PermissionDefault("bypassPermissions", PermissionDefaults.SourceUser, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
        files[Managed] = disable;
        files[User] = Mode("acceptEdits");
        Assert.Equal(new PermissionDefault("acceptEdits", PermissionDefaults.SourceUser, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    [Theory]
    [InlineData("manual")]
    [InlineData("einNeuerModus")]
    [InlineData("BypassPermissions")]
    public void Unbekannter_Wert_bleibt_unveraendert(string mode)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Project] = Mode(mode) };

        Assert.Equal(new PermissionDefault(mode, PermissionDefaults.SourceProject, null), PermissionDefaults.FindDefaultMode(Inputs, Reader(files)));
    }

    // Eine Ebene mit leerem oder fremdem Pfad (leerer Ordner, UNC) wird übergangen, nie relativ gelesen.
    [Fact]
    public void Leerer_oder_fremder_Pfad_wird_uebergangen()
    {
        var read = new List<string>();
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"\\server\freigabe\.claude\settings.json"] = Mode("plan"),
            [@"\\server\claude\settings.json"] = Mode("plan"),
            ["settings.json"] = Mode("plan"),
            [Path.Combine(".claude", "settings.json")] = Mode("plan"),
            [Path.Combine(".claude", "settings.local.json")] = Mode("plan"),
        };

        Assert.Equal(new PermissionDefault(null, null, null),
            PermissionDefaults.FindDefaultMode(new PermissionInputs(null, "", ""), Reader(files, read)));
        Assert.Empty(read);

        Assert.Equal(new PermissionDefault(null, null, null),
            PermissionDefaults.FindDefaultMode(new PermissionInputs(@"\\server\m\managed-settings.json", @"\\server\freigabe", @"\\server\claude"), Reader(files, read)));
        Assert.Empty(read);

        // Ein brauchbarer Nutzerordner gilt trotzdem.
        files[User] = Mode("acceptEdits");
        Assert.Equal(new PermissionDefault("acceptEdits", PermissionDefaults.SourceUser, null),
            PermissionDefaults.FindDefaultMode(new PermissionInputs(null, "", Home), Reader(files, read)));
        Assert.Equal([User], read);
    }
}
