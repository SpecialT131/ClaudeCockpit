// WorkflowScriptMetaTests.cs
// Stand: 2026-10-24
using ClaudeCockpit.Core.Agents;

namespace ClaudeCockpit.Core.Tests;

public sealed class WorkflowScriptMetaTests
{
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    private static IReadOnlyList<WorkflowPhase>? Read(string? script) => WorkflowScriptMeta.ReadPhases(script);

    // ---------- WorkflowScriptMeta ----------

    [Fact]
    public void Meta_von_review_branch()
    {
        // Geschweifte Klammern und " in Texten ({"base": "main"}), „…“, abschließende Kommas; Kopfkommentar davor
        var phases = Read(File.ReadAllText(FixturePath("workflow-meta-review-branch.js")));
        Assert.Equal(new WorkflowPhase[]
        {
            new("Umfang", "auflisten, was sich auf dem Branch geändert hat"),
            new("Review", "ein Prüfer je Dimension"),
            new("Gegenprüfung", "je Befund ein Skeptiker, der ihn zu widerlegen versucht"),
        }, phases);
    }

    [Fact]
    public void Einzeiliges_meta()
    {
        var phases = Read("export const meta = { name: 'live-probe', description: '…', phases: [{ title: 'Eins' }, { title: 'Zwei' }] }\nphase('Eins')\n…");
        Assert.Equal(new WorkflowPhase[] { new("Eins", null), new("Zwei", null) }, phases);
    }

    [Fact]
    public void Doppelte_Anführungszeichen_Backticks_Kommentare()
    {
        var script = """
            /* Kopf
               über zwei Zeilen */
            // noch ein Kommentar mit export const meta = { phases: ['X'] }
            export /* a */ const // b
              meta = {
              "name": "probe", // Name
              'description': `Text mit "Anführungszeichen", 'Apostroph' und $ ohne Klammer
            über zwei Zeilen`,
              /* Phasen */ phases: [
                { "title": "Eins", detail: 'it\'s \\ "ok"\nzweite' },
                { title: `Zwei`, /* ohne Detail */ },
                { 'title': "Drei", "detail": "sagt \"ja\"" },
              ],
            }
            phase('Eins')
            """;
        Assert.Equal(new WorkflowPhase[]
        {
            new("Eins", "it's \\ \"ok\"\nzweite"),
            new("Zwei", null),
            new("Drei", "sagt \"ja\""),
        }, Read(script));
    }

    [Fact]
    public void Platzhalter_im_Backtick_ergibt_null()
    {
        Assert.Null(Read("export const meta = { name: `a ${b}`, phases: ['A'] }"));
        Assert.Null(Read("export const meta = { name: 'p', phases: [{ title: `Phase ${n}` }] }"));
    }

    [Fact]
    public void Ohne_meta_null()
    {
        Assert.Null(Read(null));
        Assert.Null(Read(""));
        Assert.Null(Read("phase('Eins')\nconst a = await agent('x')\nreturn a"));
        Assert.Null(Read("export const metadata = { phases: ['A'] }"));
        Assert.Null(Read("export const meta = Object.freeze({ phases: ['A'] })"));
    }

    [Fact]
    public void meta_ist_die_erste_Anweisung()
    {
        // Doku Workflows („Edit a saved script“): „keep export const meta as the first statement“ – davor nur
        // Leerraum und Kommentare; ein meta im Kommentar zählt nicht.
        Assert.Equal(new WorkflowPhase[] { new("A", null) },
            Read("// export const meta = { phases: ['X'] }\n\n  export const meta = { phases: ['A'] }"));
        Assert.Null(Read("const x = 1\nexport const meta = { phases: ['A'] }"));
        Assert.Null(Read("// export const meta = { phases: ['X'] }\nconst y = 2"));
        Assert.Null(Read("/* export const meta = { phases: ['X'] } */ phase('A')"));
    }

    [Theory]
    [InlineData("export const meta = { name: 'probe', description: 'd' }")]
    [InlineData("export const meta = { name: 'probe', phases: [] }")]
    [InlineData("export const meta = { name: 'probe', phases: 'Eins' }")]
    [InlineData("export const meta = { name: 'probe', phases: { title: 'Eins' } }")]
    [InlineData("export const meta = { name: 'probe', phases: null }")]
    [InlineData("export const meta = {}")]
    public void Ohne_phases_leer(string script)   // fehlt, leer oder kein Array
    {
        var phases = Read(script);
        Assert.NotNull(phases);
        Assert.Empty(phases);
    }

    [Fact]
    public void phases_als_Texte()
    {
        Assert.Equal(new WorkflowPhase[] { new("A", null), new("B", null) },
            Read("export const meta = { name: 'p', phases: ['A', 'B'] }"));
    }

    [Fact]
    public void Ungültige_Einträge_in_phases_entfallen()
    {
        // Einträge ohne Text-Titel (Zahl, null, Objekt ohne title, title kein Text, leerer Titel) werden übergangen
        Assert.Equal(new WorkflowPhase[] { new("A", null), new("B", "d"), new("C", null) },
            Read("export const meta = { phases: ['A', 5, null, { detail: 'x' }, { title: 7 }, '  ', { title: 'B', detail: 'd' }, { title: 'C', detail: 3 }] }"));
    }

    [Fact]
    public void Zahlen_Wahrheitswerte_null_als_Werte()
    {
        var script = "export const meta = { name: 'p', retries: 3, ratio: -1.5e3, half: .5, plus: +2, flag: true, off: false, none: null, "
                   + "nested: { list: [1, 2.5, true, null, 'x', [], {}], deep: { a: 0 } }, phases: [{ title: 'Eins', weight: 2 }] }";
        Assert.Equal(new WorkflowPhase[] { new("Eins", null) }, Read(script));
    }

    [Theory]
    [InlineData("export const meta = { name: 'p', phases: [{ title: 'Eins' }]")]
    [InlineData("export const meta = { name: 'p")]
    [InlineData("export const meta = { phases: [ 'A' ")]
    [InlineData("export const meta = { phases: [ 'A' ] /* offen }")]
    [InlineData("export const meta = { phases: [ `A ] }")]
    [InlineData("export const meta = ")]
    [InlineData("export const meta")]
    [InlineData("/* offen export const meta = { phases: ['A'] }")]
    public void Nicht_geschlossen_null(string script)
    {
        Assert.Null(Read(script));
    }

    [Theory]
    [InlineData("export const meta = { name: base }")]                    // Variable
    [InlineData("export const meta = { name: f() }")]                     // Aufruf
    [InlineData("export const meta = { ...base, phases: ['A'] }")]        // Spread
    [InlineData("export const meta = { name }")]                          // Kurzform
    [InlineData("export const meta = { [k]: 'v' }")]                      // berechneter Schlüssel
    [InlineData("export const meta = { 1: 'v' }")]                        // Zahl als Schlüssel
    [InlineData("export const meta = { `k`: 'v' }")]                      // Backtick als Schlüssel
    [InlineData("export const meta = { phases: ['A',, 'B'] }")]           // Lücke im Array
    [InlineData("export const meta = { name: 'a\\tb' }")]                 // anderes Escape als \' \" \\ \n
    [InlineData("export const meta = { name: 'a\\u00e4' }")]
    [InlineData("export const meta = { name: 'zwei\nZeilen' }")]          // Zeilenumbruch in '…'
    [InlineData("export const meta = { n: 0x10 }")]                       // Hex-Zahl
    [InlineData("export const meta = { n: 1_000 }")]
    [InlineData("export const meta = { n: 10n }")]
    [InlineData("export const meta = { n: undefined }")]
    [InlineData("export const meta = { a: 1 b: 2 }")]                     // Komma fehlt
    [InlineData("export const meta = { a: 1,, b: 2 }")]
    [InlineData("export const meta = { , }")]
    [InlineData("export const meta = { a: nullish }")]
    public void Andere_Ausdrücke_ergeben_null(string script)
    {
        Assert.Null(Read(script));
    }

    [Fact]
    public void Tiefe_bis_32()
    {
        // meta selbst ist Tiefe 1; 31 verschachtelte Arrays = Tiefe 32 (gelesen), 32 = Tiefe 33 (null)
        static string Nested(int arrays) =>
            "export const meta = { x: " + new string('[', arrays) + new string(']', arrays) + ", phases: ['A'] }";
        Assert.Equal(new WorkflowPhase[] { new("A", null) }, Read(Nested(31)));
        Assert.Null(Read(Nested(32)));
    }

    [Fact]
    public void Zu_lang_null()
    {
        const string meta = "export const meta = { name: 'p', phases: ['A'] }\n";
        var exact = meta + new string(' ', WorkflowScriptMeta.MaxScriptChars - meta.Length);
        Assert.Equal(WorkflowScriptMeta.MaxScriptChars, exact.Length);
        Assert.Equal(new WorkflowPhase[] { new("A", null) }, Read(exact));
        Assert.Null(Read(exact + " "));
    }

    [Fact]
    public void Doppelter_Schlüssel_der_letzte_gilt()
    {
        Assert.Equal(new WorkflowPhase[] { new("B", null) },
            Read("export const meta = { phases: ['A'], phases: ['B'] }"));
    }

    [Fact]
    public void Zeilenenden_CRLF_und_BOM()
    {
        var script = "\uFEFF// Kopf\r\nexport const meta = {\r\n  phases: [\r\n    { title: `Eins\r\nzwei` },\r\n  ],\r\n}\r\n";
        Assert.Equal(new WorkflowPhase[] { new("Eins\nzwei", null) }, Read(script));   // Template: CR LF → LF wie in JS
    }
}
