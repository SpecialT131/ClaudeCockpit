// CodeColorsTests.cs – Prism 1.30.0 aus vendor/ und code-colors.js
// Stand: 2026-11-23
using System.Security.Cryptography;

namespace ClaudeCockpit.App.JsTests;

public sealed class CodeColorsTests
{
    private static readonly string PrismDir = Path.Combine(AppContext.BaseDirectory, "vendor", "prism");

    private static readonly string[] Components =
        ["core", "clike", "markup", "css", "javascript", "typescript", "json", "csharp", "powershell", "bash", "python",
         "yaml", "sql"];

    private static JsModule Load()
    {
        var js = JsModule.Load("code-colors.js");
        js.Engine.Execute(File.ReadAllText(Path.Combine(JsModule.Root, "prism-setup.js")));
        // Jint hat kein window: Prism liest die Einstellung dort nicht (_self = {}), sie gilt nur in der Seite; hier
        // halten wir fest, dass die Datei sie setzt.
        js.Engine.Execute("globalThis.__prismConfig = JSON.stringify(globalThis.Prism);");
        foreach (var name in Components)
            js.Engine.Execute(File.ReadAllText(Path.Combine(PrismDir, $"prism-{name}.min.js")));
        return js;
    }

    private static void Check(string body) => Load().Check(body);

    [Fact]
    public void Prüfsummen_der_Prism_Dateien_stimmen()
    {
        var expected = new Dictionary<string, string>
        {
            ["prism-core.min.js"] = "6caad316dd991f24f8004e0b9c19c055cb5829ff65e973fbee406f96d81b8e7e",
            ["prism-clike.min.js"] = "c76ba4e240932bdc75546be30e550f5ba5e13815ff71511c76e9e27ac3072444",
            ["prism-markup.min.js"] = "879fc9d256c352d980e053857fa707330853b8bfb67ce284ea661a24dec5756e",
            ["prism-css.min.js"] = "8c9760dba7f26ea842016919544dd9b73a78a36d5b07a1e9842c333ed18ab6ae",
            ["prism-javascript.min.js"] = "0345ea83e12b7b974e953c79a64dea35a40308309449db70b82020fb688ac321",
            ["prism-typescript.min.js"] = "852f5513bb9ca9db247f86ecfce74acc91c541749d34929157240518fef8152a",
            ["prism-json.min.js"] = "956d86baa5ae7ec4106758f354ac2d140bdcd7fc103dece02f73ed12b8d663e4",
            ["prism-csharp.min.js"] = "f4eca14394e584a4a3a747fe6dc0a93ddbc657880f7dbac3f8d119ccb206107e",
            ["prism-powershell.min.js"] = "1ed401e08fc42847849774f9c9e171545ead0e0495958ea050aa9188db6c9849",
            ["prism-bash.min.js"] = "6260814110e5182f2956e3bd257429548d9dbf2a9b66a63719b26cf9fac966a7",
            ["prism-python.min.js"] = "ed4385685bcf2d4935c8dbbab4bde16603da1329e092d2bf36c3dadd67e9a85c",
            ["prism-yaml.min.js"] = "719c8e8b8c344dc9de510c729f65ba840b1502a0a8e7e25e2ad19ee715f65c02",
            ["prism-sql.min.js"] = "3fc5f8ce69950ec73adc972f061df42aaea78faa4864709134ea2adc083f3a33",
            ["LICENSE"] = "2b947f0901a7ffcf08a89957da9783c0e9c6e72cb6ce8e959f501ab5409e4d2b",
        };
        foreach (var (file, sha) in expected)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(PrismDir, file))));
            Assert.True(sha == hash, $"{file}: erwartet {sha}, erhalten {hash}");
        }
    }

    [Fact]
    public void Prism_läuft_manuell_und_kennt_die_Sprachen() => Check("""
        eq(JSON.parse(__prismConfig), { manual: true, disableWorkerMessageHandler: true }, 'prism-setup.js');
        eq(typeof Prism.tokenize, 'function', 'tokenize');
        const keys = Object.keys(Prism.languages);
        for (const k of ['javascript', 'typescript', 'json', 'csharp', 'powershell', 'bash', 'python', 'markup', 'css', 'yaml', 'sql'])
          eq(keys.includes(k), true, 'kennt ' + k);
        eq(keys.includes('markdown'), false, 'ohne markdown');
        eq(keys.includes('diff'), false, 'ohne diff');
        """);

    [Fact]
    public void languageOf_mit_Aliasen() => Check("""
        const cases = [['ts', 'typescript'], ['PS1', 'powershell'], ['pwsh', 'powershell'], ['sh', 'bash'],
          ['console', 'bash'], ['c#', 'csharp'], ['yml', 'yaml'], ['xaml', 'markup'], ['diff', 'diff'],
          ['json title="x"', 'json'], ['', null], [null, null], ['rust', null]];
        for (const [info, lang] of cases) eq(languageOf(info), lang, 'languageOf ' + info);
        """);

    [Fact]
    public void canColor_Grenzen() => Check("""
        eq(canColor('a'.repeat(1000)), true, '1000 Zeichen');
        eq(canColor('a'.repeat(1001)), false, '1001 Zeichen');
        eq(canColor('a\n'.repeat(2499) + 'a'), true, '2500 Zeilen');
        eq(canColor('a\n'.repeat(2500) + 'a'), false, '2501 Zeilen');
        eq(canColor(('a'.repeat(99) + '\n').repeat(1000).slice(0, 100000)), true, '100000 Zeichen');
        eq(canColor(('a'.repeat(99) + '\n').repeat(1000) + 'ab'), false, '100001 Zeichen');
        eq(CODE_MAX_LINE_CHARS, 1000, 'Konstante Zeile');
        eq(CODE_MAX_LINES, 2500, 'Konstante Zeilen');
        eq(CODE_MAX_CHARS, 100000, 'Konstante Zeichen');
        """);

    [Fact]
    public void colorRuns_ergibt_den_Text_und_Klassen() => Check("""
        const code = 'const a = "x"; // k';
        const runs = colorRuns(Prism, code, 'javascript');
        eq(runs.map(r => r.text).join(''), code, 'Verkettung');
        eq(runs.find(r => r.text === 'const').cls, 'tok-keyword', 'keyword');
        eq(runs.find(r => r.text === '"x"').cls, 'tok-string', 'string');
        eq(runs.find(r => r.text === '// k').cls, 'tok-comment', 'comment');
        eq(runs.find(r => r.text === ' ').cls, null, 'Text');
        """);

    [Fact]
    public void colorRuns_wirft_nie() => Check("""
        eq(colorRuns(null, 'x', 'javascript'), [{ text: 'x', cls: null }], 'ohne Prism');
        eq(colorRuns(Prism, 'x', 'rust'), [{ text: 'x', cls: null }], 'unbekannte Sprache');
        eq(colorRuns(Prism, 'x', 'diff'), [{ text: 'x', cls: null }], 'diff');
        """);

    [Fact]
    public void colorRuns_verschachtelt_mit_Aliasen() => Check("""
        const fake = { languages: { x: {} }, tokenize: () => ['a',
          { type: 'outer', alias: 'o', content: ['b', { type: 'inner', alias: ['y', 'z'], content: 'c' }, ''] },
          { type: 'wrap', content: { type: 'deep', content: 'd' } }, { type: 'leer', content: '' }] };
        eq(colorRuns(fake, 'abcd', 'x'), [{ text: 'a', cls: null }, { text: 'b', cls: 'tok-outer tok-o' },
          { text: 'c', cls: 'tok-inner tok-y tok-z' }, { text: 'd', cls: 'tok-deep' }],
          'Text im Behälter mit dessen Klassen, innerstes Token mit allen Aliasen, leere Teile ohne Lauf');
        const code = 'const s = `a${b}`;';
        const runs = colorRuns(Prism, code, 'javascript');
        eq(runs.map(r => r.text).join(''), code, 'Template-String: Verkettung');
        eq(runs.filter(r => r.text === '`').map(r => r.cls), ['tok-template-punctuation tok-string', 'tok-template-punctuation tok-string'],
          'Template-String: Alias string an den Backticks');
        eq(runs.find(r => r.text === '${').cls, 'tok-interpolation-punctuation tok-punctuation', 'Interpolation: Alias punctuation');
        """);

    [Fact]
    public void colorRuns_Rueckfall_bei_Wurf_und_falscher_Verkettung() => Check("""
        const throwing = { languages: { x: {} }, tokenize: () => { throw new RangeError('kaputt'); } };
        eq(colorRuns(throwing, 'abc', 'x'), [{ text: 'abc', cls: null }], 'tokenize wirft: ein Lauf mit dem ganzen Text');
        const lossy = { languages: { x: {} }, tokenize: () => ['ab', { type: 'k', content: 'X' }] };
        eq(colorRuns(lossy, 'abc', 'x'), [{ text: 'abc', cls: null }], 'Läufe ergeben nicht die Eingabe: ein Lauf mit dem Text');
        const odd = { languages: { x: {} }, tokenize: () => [{ type: 'k', content: 42 }] };
        eq(colorRuns(odd, 'abc', 'x'), [{ text: 'abc', cls: null }], 'fremder Inhalt (Zahl): ein Lauf mit dem Text');
        const empty = { languages: { x: {} }, tokenize: () => [] };
        eq(colorRuns(empty, '', 'x'), [{ text: '', cls: null }], 'leerer Code: ein leerer Lauf');
        """);

    [Fact]   // „sofort“ als Zählung der gelesenen Zeichen statt einer festen Frist
    public void canColor_lehnt_eine_sehr_lange_Zeile_sofort_ab() => Check("""
        const long = '{"a":1,'.repeat(71429);
        const line = 'a'.repeat(99999);
        const orig = String.prototype.charCodeAt;
        let calls = 0;
        String.prototype.charCodeAt = function (i) { calls++; return orig.call(this, i); };
        let results, reads;
        try {
          results = [canColor(long)];
          reads = [calls];
          calls = 0;
          results.push(canColor(line));
          reads.push(calls);
          calls = 0;
          results.push(canColor('a\n'.repeat(3000)));
          reads.push(calls);
        } finally {
          String.prototype.charCodeAt = orig;
        }
        eq(results, [false, false, false], 'abgelehnt');
        eq(reads[0], 0, 'über 100 000 Zeichen: ohne ein Zeichen zu lesen');
        eq(reads[1] <= line.length, true, 'eine Zeile von 99 999 Zeichen: ein Durchgang, nie mehr (linear bis zur Grenze von 100 000 Zeichen)');
        eq([reads[2] > 4000, reads[2] <= 5002], [true, true], '3000 Zeilen: nach höchstens 2501 Zeilen (und die Zählung wirkt)');
        """);
}
