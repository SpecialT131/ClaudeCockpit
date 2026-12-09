// SurrogateJoinerTests.cs – Tests für surrogate-joiner.js (createSurrogateJoiner) und createInputSender aus terminal.js
// Zweck: Zeichen außerhalb der BMP aus der Emoji-Leiste (Win+.) liefert Chromium als zwei keypress-Ereignisse, je eines
//        je UTF-16-Einheit; xterm.js gibt jede Einheit einzeln an onData.
//        Einzeln gesendet ersetzte der Host jede Hälfte durch U+FFFD („?“ in Claudes Eingabe). Der Joiner hält eine
//        erste Hälfte zurück, bis die zweite kommt, wie Windows Terminal (TerminalInput::HandleKey).
// Stand: 2026-10-20
namespace ClaudeCockpit.App.JsTests;

public sealed class SurrogateJoinerTests
{
    /// <summary>UTF-16-Einheiten als Hex – JSON.stringify vergliche einzelne Hälften sonst nicht verlässlich.</summary>
    private const string Units = "const units = s => Array.from({ length: s.length }, (_, i) => s.charCodeAt(i).toString(16));\n";

    private static void Check(string body) => JsModule.Load("surrogate-joiner.js").Check(Units + body);

    [Fact]
    public void Emoji_in_zwei_Teilen_geht_als_ein_Paar_hinaus() => Check("""
        const sent = [];
        const join = createSurrogateJoiner(d => sent.push(units(d)));
        join('\ud83d');
        eq(sent, [], 'erste Hälfte wartet');
        join('\ude0a');
        eq(sent, [['d83d', 'de0a']], 'beide Hälften in einer Sendung');
        """);

    [Fact]
    public void Text_und_ganzes_Paar_gehen_sofort_unverändert_hinaus() => Check("""
        const sent = [];
        const join = createSurrogateJoiner(d => sent.push(units(d)));
        join('a😊b');
        join('\x1b[13;2u');
        eq(sent, [['61', 'd83d', 'de0a', '62'], ['1b', '5b', '31', '33', '3b', '32', '75']], 'unverändert, je eine Sendung');
        """);

    [Fact]
    public void Text_vor_einer_ersten_Hälfte_geht_sofort_hinaus() => Check("""
        const sent = [];
        const join = createSurrogateJoiner(d => sent.push(units(d)));
        join('ab\ud83d');
        eq(sent, [['61', '62']], 'ab sofort, die Hälfte wartet');
        join('\ude0acd');
        eq(sent, [['61', '62'], ['d83d', 'de0a', '63', '64']], 'Paar mit dem folgenden Text');
        """);

    [Fact]
    public void Erste_Hälfte_ohne_zweite_wird_verworfen_wie_in_WT() => Check("""
        const sent = [];
        const join = createSurrogateJoiner(d => sent.push(units(d)));
        join('\ud83d');
        join('x');
        eq(sent, [['78']], 'Hälfte verworfen, x unverändert');
        join('\ud83d');
        join('\ud83d');
        join('\ude0a');
        eq(sent, [['78'], ['d83d', 'de0a']], 'von zwei ersten Hälften zählt die letzte');
        """);

    [Fact]
    public void Einzelne_zweite_Hälfte_geht_unverändert_hinaus() => Check("""
        const sent = [];
        const join = createSurrogateJoiner(d => sent.push(units(d)));
        join('\ude0a');
        eq(sent, [['de0a']], 'der Host ersetzt sie, wie bisher');
        """);

    [Fact]
    public void Leere_Daten_senden_nichts_und_lassen_die_wartende_Hälfte_stehen() => Check("""
        const sent = [];
        const join = createSurrogateJoiner(d => sent.push(units(d)));
        join('');
        eq(sent, [], 'nichts gesendet');
        join('\ud83d');
        join('');
        join('\ude0a');
        eq(sent, [['d83d', 'de0a']], 'Paar trotz leerer Daten dazwischen');
        """);

    [Fact]
    public void InputSender_schickt_über_den_Joiner_an_input_main() => JsModule.Load("terminal.js").Check(Units + """
        const calls = [];
        const send = createInputSender({ send: (type, fields) => calls.push([type, fields.term, units(fields.data)]) });
        send('\ud83d');
        send('\ude0a');
        send('a');
        eq(calls, [['input', 'main', ['d83d', 'de0a']], ['input', 'main', ['61']]], 'ein Paar, dann a');
        """);
}
