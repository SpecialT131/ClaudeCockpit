// EditorDetectionTests.cs – Erkennung der Editoren aus App Paths, URL-Protokoll und bekannten Ordnern (EditorDetection)
// Stand: 2026-10-25
using ClaudeCockpit.Core.Editors;

namespace ClaudeCockpit.Core.Tests;

public sealed class EditorDetectionTests
{
    private const string Local = @"C:\Users\u\AppData\Local";
    private const string Pf = @"C:\Program Files";
    private const string CodeUser = Local + @"\Programs\Microsoft VS Code\Code.exe";

    /// <summary>Attrappe aller Quellen; merkt Zugriffe auf Dateien und Ordner.</summary>
    private sealed class Fake
    {
        public Dictionary<string, string?> Hkcu { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string?> Hklm64 { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string?> Hklm32 { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string?> Protocols { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string?> Env { get; } = new(StringComparer.OrdinalIgnoreCase) { ["LOCALAPPDATA"] = Local, ["ProgramFiles"] = Pf, ["ProgramFiles(x86)"] = @"C:\Program Files (x86)", ["SystemRoot"] = @"C:\Windows" };
        public Dictionary<string, string[]> Dirs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Touched { get; } = [];
        public Func<string, string?>? ThrowingHkcu { get; set; }
        public List<(string Source, Exception Error)> Failures { get; } = [];

        public EditorSources Sources => new(
            [
                new NamedSource("HKCU", n => ThrowingHkcu is { } t ? t(n) : Hkcu.GetValueOrDefault(n)),
                new NamedSource("HKLM 64", n => Hklm64.GetValueOrDefault(n)),
                new NamedSource("HKLM 32", n => Hklm32.GetValueOrDefault(n)),
            ],
            s => Protocols.GetValueOrDefault(s),
            n => Env.GetValueOrDefault(n),
            d => { Touched.Add(d); return Dirs.GetValueOrDefault(d) ?? []; },
            f => { Touched.Add(f); return Files.Contains(f); });

        public IReadOnlyList<DetectedEditor> Detect() => EditorDetection.Detect(Sources, (s, e) => Failures.Add((s, e)));
    }

    private static string[] Ids(IReadOnlyList<DetectedEditor> found) => found.Select(f => f.PresetId).ToArray();

    [Fact]
    public void Nichts_installiert_nichts_erkannt()
    {
        var fake = new Fake();
        Assert.Empty(fake.Detect());
        Assert.Empty(fake.Failures);
    }

    [Fact]
    public void Bekannter_Ordner_mit_Umgebungsvariable()
    {
        var fake = new Fake();
        fake.Files.Add(CodeUser);
        var found = Assert.Single(fake.Detect());
        Assert.Equal(("vscode", "Visual Studio Code", CodeUser), (found.PresetId, found.DisplayName, found.ExePath));
    }

    [Fact]
    public void App_Paths_vor_Protokoll_vor_bekanntem_Ordner()
    {
        var fake = new Fake();
        fake.Files.UnionWith([CodeUser, @"D:\proto\Code.exe", @"D:\app\Code.exe"]);
        fake.Protocols["vscode"] = "\"D:\\proto\\Code.exe\" --open-url -- \"%1\"";
        Assert.Equal(@"D:\proto\Code.exe", Assert.Single(fake.Detect()).ExePath);
        fake.Hklm32["Code.exe"] = @"D:\app\Code.exe";
        Assert.Equal(@"D:\app\Code.exe", Assert.Single(fake.Detect()).ExePath);
    }

    [Fact]
    public void HKCU_vor_HKLM_64_vor_HKLM_32()
    {
        var fake = new Fake();
        fake.Files.UnionWith([@"D:\cu\Code.exe", @"D:\lm64\Code.exe", @"D:\lm32\Code.exe"]);
        fake.Hklm32["Code.exe"] = @"D:\lm32\Code.exe";
        Assert.Equal(@"D:\lm32\Code.exe", Assert.Single(fake.Detect()).ExePath);
        fake.Hklm64["Code.exe"] = @"D:\lm64\Code.exe";
        Assert.Equal(@"D:\lm64\Code.exe", Assert.Single(fake.Detect()).ExePath);
        fake.Hkcu["Code.exe"] = @"D:\cu\Code.exe";
        Assert.Equal(@"D:\cu\Code.exe", Assert.Single(fake.Detect()).ExePath);
    }

    [Fact]
    public void Wert_von_App_Paths_in_Anführungszeichen()
    {
        const string Devenv = @"C:\Program Files\Microsoft Visual Studio\2022\Community\common7\ide\devenv.exe";
        var fake = new Fake();
        fake.Files.Add(Devenv);
        fake.Hklm64["devenv.exe"] = "\"" + Devenv + "\"";
        var found = Assert.Single(fake.Detect());
        Assert.Equal(("visualstudio", Devenv), (found.PresetId, found.ExePath));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("\"\"", null)]
    [InlineData(@"C:\x\a.exe", @"C:\x\a.exe")]
    [InlineData("  \" C:\\x\\a.exe \"  ", @"C:\x\a.exe")]
    [InlineData("\"C:\\x\\a.exe", "\"C:\\x\\a.exe")]          // nur ein Anführungszeichen: bleibt, die Pfadregel sperrt
    [InlineData("\"\"C:\\x\\a.exe\"\"", "\"C:\\x\\a.exe\"")]  // nur ein Paar
    public void App_Paths_Wert_ohne_umschließende_Anführungszeichen(string? value, string? expected)
        => Assert.Equal(expected, EditorDetection.FromAppPathsValue(value));

    [Theory]
    [InlineData(@"D:\x\Code.cmd")]          // nur .exe
    [InlineData(@"D:\x\Other.exe")]         // Name nicht in ExeNames
    [InlineData(@"D:\fehlt\Code.exe")]      // Datei fehlt
    [InlineData(@"\\server\s\Code.exe")]    // Pfadregel
    [InlineData(@"\\?\D:\x\Code.exe")]
    [InlineData(@"Code.exe")]
    [InlineData("\"D:\\x\\Code.exe")]
    public void Nur_exe_mit_passendem_Namen_auf_lokalem_Laufwerk_die_es_gibt(string value)
    {
        var fake = new Fake();
        fake.Files.UnionWith([@"D:\x\Code.cmd", @"D:\x\Other.exe", @"\\server\s\Code.exe", @"\\?\D:\x\Code.exe", "Code.exe", @"D:\x\Code.exe"]);
        fake.Hkcu["Code.exe"] = value;
        Assert.Empty(fake.Detect());
        Assert.DoesNotContain(fake.Touched, t => t.StartsWith(@"\\", StringComparison.Ordinal) || !t.Contains(':'));
    }

    [Fact]
    public void Name_ohne_Groß_und_Kleinschreibung()
    {
        var fake = new Fake();
        fake.Files.Add(@"D:\x\CODE.EXE");
        fake.Hkcu["Code.exe"] = @"D:\x\CODE.EXE";
        Assert.Equal(@"D:\x\CODE.EXE", Assert.Single(fake.Detect()).ExePath);
    }

    [Fact]
    public void Fehlende_Umgebungsvariable_überspringt_den_Pfad()
    {
        var fake = new Fake();
        fake.Env.Remove("LOCALAPPDATA");
        fake.Files.Add(CodeUser);
        fake.Files.Add(@"\Programs\Microsoft VS Code\Code.exe");
        Assert.Empty(fake.Detect());
    }

    [Fact]
    public void Umgebungsvariable_auf_UNC_ohne_Zugriff()
    {
        var fake = new Fake();
        fake.Env["ProgramFiles"] = @"\\server\pf";
        fake.Dirs[@"\\server\pf\JetBrains"] = [@"\\server\pf\JetBrains\IDEA"];
        fake.Files.Add(@"\\server\pf\JetBrains\IDEA\bin\idea64.exe");
        Assert.Empty(fake.Detect());
        Assert.DoesNotContain(fake.Touched, t => t.StartsWith(@"\\", StringComparison.Ordinal));
    }

    [Fact]
    public void Stern_Abschnitt_neuester_Unterordner_zuerst()
    {
        var fake = new Fake();
        fake.Dirs[Pf + @"\JetBrains"] = [Pf + @"\JetBrains\IntelliJ IDEA 2023.3", Pf + @"\JetBrains\IntelliJ IDEA 2024.2", Pf + @"\JetBrains\PyCharm 2025.1"];
        fake.Files.UnionWith([Pf + @"\JetBrains\IntelliJ IDEA 2023.3\bin\idea64.exe", Pf + @"\JetBrains\IntelliJ IDEA 2024.2\bin\idea64.exe",
                              Pf + @"\JetBrains\PyCharm 2025.1\bin\pycharm64.exe"]);
        var found = Assert.Single(fake.Detect());   // höchstens einer je Voreinstellung; ExeNames in ihrer Reihenfolge
        Assert.Equal(("jetbrains", Pf + @"\JetBrains\IntelliJ IDEA 2024.2\bin\idea64.exe"), (found.PresetId, found.ExePath));
    }

    [Fact]
    public void Expansion_der_bekannten_Pfade()
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["A"] = @"C:\a", ["B"] = "" };
        string[] Sub(string d) => d == @"C:\a\x" ? [@"C:\a\x\1", @"C:\a\x\3", @"C:\a\x\2"] : d.EndsWith(@"\y", StringComparison.Ordinal) ? [d + @"\z"] : [];
        Assert.Equal([@"C:\a\p.exe"], EditorDetection.ExpandKnownPath(@"%A%\p.exe", n => env.GetValueOrDefault(n), Sub));
        Assert.Equal([@"C:\a\x\3\p.exe", @"C:\a\x\2\p.exe", @"C:\a\x\1\p.exe"], EditorDetection.ExpandKnownPath(@"%A%\x\*\p.exe", n => env.GetValueOrDefault(n), Sub));
        Assert.Empty(EditorDetection.ExpandKnownPath(@"%B%\p.exe", n => env.GetValueOrDefault(n), Sub));      // leer = fehlt
        Assert.Empty(EditorDetection.ExpandKnownPath(@"%C%\p.exe", n => env.GetValueOrDefault(n), Sub));
        Assert.Equal([@"C:\p.exe"], EditorDetection.ExpandKnownPath(@"C:\p.exe", n => env.GetValueOrDefault(n), Sub));
    }

    [Fact]
    public void Notepad_zählt_nicht_und_Reihenfolge_wie_der_Katalog()
    {
        var fake = new Fake();
        fake.Files.UnionWith([@"C:\Windows\System32\notepad.exe", CodeUser, Pf + @"\Notepad++\notepad++.exe", @"D:\z\zed.exe"]);
        fake.Hkcu["notepad.exe"] = @"C:\Windows\System32\notepad.exe";
        fake.Hkcu["zed.exe"] = @"D:\z\zed.exe";
        Assert.Equal(["vscode", "notepadpp", "zed"], Ids(fake.Detect()));
    }

    [Fact]
    public void Fehler_einer_Quelle_meldet_die_Quelle_und_geht_weiter()
    {
        var fake = new Fake { ThrowingHkcu = n => n == "Code.exe" ? throw new UnauthorizedAccessException() : null };
        fake.Files.Add(@"D:\lm\Code.exe");
        fake.Hklm64["Code.exe"] = @"D:\lm\Code.exe";
        Assert.Equal(@"D:\lm\Code.exe", Assert.Single(fake.Detect()).ExePath);
        var (source, error) = Assert.Single(fake.Failures);
        Assert.Equal("App Paths HKCU (Code.exe)", source);
        Assert.IsType<UnauthorizedAccessException>(error);
    }

    [Fact]
    public void Fehler_beim_Auflisten_eines_Ordners()
    {
        var fake = new Fake();
        var sources = fake.Sources with { Subdirectories = _ => throw new IOException() };
        var failures = new List<string>();
        Assert.Empty(EditorDetection.Detect(sources, (s, _) => failures.Add(s)));
        Assert.Contains("bekannter Ordner (jetbrains)", failures);
    }
}
