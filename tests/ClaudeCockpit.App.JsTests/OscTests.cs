// OscTests.cs – Tests für osc.js (parseOsc9, parseOsc777, parseOsc52, decodeBase64Utf8, OSC7501_REPLY,
//        isOsc7501Query, osc7501Action)
// Zweck: prüft die Auswertung der OSC-Folgen: OSC 9 Text → Hinweis, OSC 9;4
//        → Fortschritt (Regeln wie WT AdaptDispatch::DoConEmuAction), andere ConEmu-Befehle (9;9;<Ordner>, 9;12)
//        → nichts; OSC 777 nur „notify;Titel;Text“ (WT DoUrxvtAction); OSC 52 nur Schreiben, jedes Ziel außer „?“,
//        Base64 wie atob (WHATWG „forgiving-base64 decode“) und strenges UTF-8 mit eigener Dekodierung (Jint kennt
//        weder atob noch TextDecoder); OSC 7501: Abfrage „?…“ → feste
//        Antwort nur bei an, nie weiter; jede andere Meldung mit 1–4096 Zeichen (UTF-16) roh an den Host, auch bei aus.
//        Die Daten sind das, was xterm.js dem OSC-Handler gibt: alles nach „<Nummer>;“.
// Stand: 2026-11-03
namespace ClaudeCockpit.App.JsTests;

public sealed class OscTests
{
    private static void Check(string body) => JsModule.Load("osc.js").Check(body);

    [Fact]
    public void Osc9_Text_ist_Hinweis() => Check("""
        eq(parseOsc9('Build fertig'), { kind: 'notify', body: 'Build fertig' }, 'Text');
        eq(parseOsc9('Fertig; 3 Fehler'), { kind: 'notify', body: 'Fertig; 3 Fehler' }, 'Strichpunkt im Text');
        eq(parseOsc9('42 Dateien kopiert'), { kind: 'notify', body: '42 Dateien kopiert' }, 'Zahl am Anfang, kein Befehl');
        eq(parseOsc9('äöü 😀'), { kind: 'notify', body: 'äöü 😀' }, 'Unicode');
        eq(parseOsc9(''), null, 'leer');
        eq(parseOsc9(undefined), null, 'keine Daten');
        """);

    [Fact]
    public void Osc9_4_ist_Fortschritt_und_begrenzt() => Check("""
        eq(parseOsc9('4;1;150'), { kind: 'progress', state: 1, value: 100 }, 'Wert über 100 → 100');
        eq(parseOsc9('4;1;50'), { kind: 'progress', state: 1, value: 50 }, 'normal');
        eq(parseOsc9('4;0;0'), { kind: 'progress', state: 0, value: 0 }, 'aus');
        eq(parseOsc9('4;4;100'), { kind: 'progress', state: 4, value: 100 }, 'Stufe 4');
        eq(parseOsc9('4;3'), { kind: 'progress', state: 3, value: 0 }, 'ohne Wert');
        eq(parseOsc9('4'), { kind: 'progress', state: 0, value: 0 }, 'nur 4');
        eq(parseOsc9('4;;'), { kind: 'progress', state: 0, value: 0 }, 'leere Felder gelten als 0');
        eq(parseOsc9('4;2;50;x'), { kind: 'progress', state: 2, value: 50 }, 'weitere Felder ignoriert');
        eq(parseOsc9('4;1;99999999999999999999'), { kind: 'progress', state: 1, value: 100 }, 'sehr große Zahl');
        """);

    [Fact]
    public void Osc9_4_ungültig_wird_ignoriert() => Check("""
        // WT: Stufe > 4 → nichts; ein Feld, das keine vorzeichenlose Zahl ist, → nichts.
        for (const data of ['4;5;10', '4;x;10', '4;1;-5', '4;1;1.5', '4;1;5x', '4; 1;5']) {
          eq(parseOsc9(data), null, data);
        }
        """);

    [Fact]
    public void Osc9_ConEmu_Befehle_werden_ignoriert() => Check("""
        // N25: ^\d+; außer 4; ist ein ConEmu-Befehl (9;9;<Ordner> meldet den Arbeitsordner, 9;12 den Prompt), kein Text.
        for (const data of ['9;C:\\Users\\x', '9;"C:\\a b"', '12', '1;100', '10;3', '0;', '44;1;1']) {
          eq(parseOsc9(data), null, data);
        }
        """);

    [Fact]
    public void Osc777_nur_notify() => Check("""
        eq(parseOsc777('notify;Titel;Text'), { title: 'Titel', body: 'Text' }, 'Titel und Text');
        eq(parseOsc777('notify;Claude;Fertig; 2 Dateien; geändert'), { title: 'Claude', body: 'Fertig; 2 Dateien; geändert' },
           'Strichpunkte gehören zum Text');
        eq(parseOsc777('notify;Titel'), { title: 'Titel', body: '' }, 'nur Titel');
        eq(parseOsc777('notify;;Text'), { title: '', body: 'Text' }, 'nur Text');
        for (const data of ['notify;;', 'notify', 'precmd', 'preexec;x', 'Notify;a;b', 'notifyx;a;b', '', undefined]) {
          eq(parseOsc777(data), null, String(data));
        }
        """);

    [Fact]
    public void Osc52_schreibt_Umlaute() => Check("""
        eq(parseOsc52('c;w6TDtsO8'), { text: 'äöü' }, 'c;w6TDtsO8');
        eq(parseOsc52('c;8J+YgA=='), { text: '😀' }, 'Zeichen außerhalb der BMP');
        eq(parseOsc52('c;4oKsIHVuZCDwnYSe'), { text: '€ und 𝄞' }, 'gemischt');
        """);

    [Fact]
    public void Osc52_Lesen_wird_abgelehnt() => Check("""
        for (const data of ['c;?', 'p;?', ';?', 'cs;?']) eq(parseOsc52(data), null, data);
        """);

    [Fact]
    public void Osc52_jedes_Ziel_schreibt() => Check("""
        // N25: Zwischenablage (c), primäre Auswahl (p), Auswahl (s), Puffer 0–7 oder leer – alles landet in der
        // Windows-Zwischenablage; geschrieben wird nur.
        for (const target of ['c', 'p', 's', '0', '7', 'cp', '']) eq(parseOsc52(`${target};aGk=`), { text: 'hi' }, `Ziel „${target}“`);
        """);

    [Fact]
    public void Osc52_ungültig_wird_abgelehnt() => Check("""
        const cases = [
          ['aGk=', 'ohne Strichpunkt'],
          ['c;', 'leer'],
          ['c;%%%%', 'Zeichen außerhalb des Alphabets'],
          ['c;a', 'Länge mod 4 = 1'],
          ['c;aGkxa', 'Länge mod 4 = 1 nach gültigem Text'],
          ['c;aG=k', '= mitten im Text'],
          ['c;aGk===', 'drei ='],
          ['c;aGk-', 'base64url'],
          ['c;/w==', 'UTF-8: FF'],
          ['c;ww==', 'UTF-8: abgeschnittene Folge'],
          ['c;aGnD', 'UTF-8: abgeschnittene Folge nach gültigem Text (68 69 C3)'],
          ['c;wK8=', 'UTF-8: überlange Form C0 AF'],
          ['c;4ICv', 'UTF-8: überlange Form E0 80 AF'],
          ['c;7aCA', 'UTF-8: Ersatzzeichen-Bereich ED A0 80'],
          ['c;9JCAgA==', 'UTF-8: über U+10FFFF'],
        ];
        for (const [data, name] of cases) eq(parseOsc52(data), null, name);
        eq(parseOsc52(undefined), null, 'keine Daten');
        """);

    [Fact]
    public void Base64_wie_atob() => Check("""
        // forgiving-base64 decode: ASCII-Leerraum fällt weg, = am Ende darf fehlen, übrige Bits zählen nicht.
        eq(decodeBase64Utf8('aGk='), 'hi', 'mit =');
        eq(decodeBase64Utf8('aGk'), 'hi', 'ohne =');
        eq(decodeBase64Utf8('aG k=\n'), 'hi', 'Leerraum');
        eq(decodeBase64Utf8('aGl='), 'hi', 'übrige Bits');
        eq(decodeBase64Utf8(''), '', 'leer');
        eq(decodeBase64Utf8('a'), null, 'ein Zeichen (Länge mod 4 = 1) ist ungültig, nicht leer');
        eq(decodeBase64Utf8('QUJD'.repeat(20000)), 'ABC'.repeat(20000), 'langer Text (60 000 Zeichen)');
        eq(decodeBase64Utf8(42), null, 'kein Text');
        """);

    // OSC 7501: Die Abfrage („?“ am Anfang) beantwortet die Seite nach der
    // aktuellen Einstellung, jede andere Meldung bis 4096 Zeichen geht immer roh an den Host.

    [Fact]
    public void Osc7501_Abfrage_wird_beantwortet() => Check("""
        eq(osc7501Action('?', true), { reply: true, forward: null }, 'Abfrage bei an');
        eq(isOsc7501Query('?'), true, 'ist Abfrage');
        eq(isOsc7501Query('state=idle'), false, 'Meldung ist keine Abfrage');
        eq(isOsc7501Query(''), false, 'leer ist keine Abfrage');
        eq(isOsc7501Query(undefined), false, 'keine Daten');
        """);

    [Fact]
    public void Osc7501_Abfrage_mit_Zusatz_wird_beantwortet_und_nicht_weitergereicht() => Check("""
        eq(osc7501Action('?:states=idle', true), { reply: true, forward: null }, '? mit Zusatz bei an');
        eq(osc7501Action('?' + 'x'.repeat(5000), true), { reply: true, forward: null }, 'lange Abfrage');
        eq(osc7501Action('?:states=idle', false), { reply: false, forward: null }, '? mit Zusatz bei aus');
        eq(isOsc7501Query('?:states=idle'), true, 'ist Abfrage');
        """);

    [Fact]
    public void Osc7501_aus_keine_Antwort_Meldungen_gehen_weiter() => Check("""
        eq(osc7501Action('?', false), { reply: false, forward: null }, 'Abfrage bei aus');
        eq(osc7501Action('state=working:app=claude-code', false), { reply: false, forward: 'state=working:app=claude-code' },
           'Meldung einer laufenden Sitzung geht auch bei aus weiter');
        """);

    [Fact]
    public void Osc7501_Meldung_wird_weitergereicht() => Check("""
        eq(osc7501Action('state=idle:app=claude-code', true), { reply: false, forward: 'state=idle:app=claude-code' }, 'idle');
        eq(osc7501Action('state=blocked:app=claude-code:kind=permission', true),
           { reply: false, forward: 'state=blocked:app=claude-code:kind=permission' }, 'blocked');
        eq(osc7501Action('unsinn', true), { reply: false, forward: 'unsinn' }, 'roh, der Host prüft die Form');
        const max = 's'.repeat(4096);
        eq(osc7501Action(max, true), { reply: false, forward: max }, 'genau 4096 Zeichen');
        """);

    [Fact]
    public void Osc7501_leere_Meldung_geht_nicht_weiter() => Check("""
        eq(osc7501Action('', true), { reply: false, forward: null }, 'leer bei an');
        eq(osc7501Action('', false), { reply: false, forward: null }, 'leer bei aus');
        eq(osc7501Action(undefined, true), { reply: false, forward: null }, 'keine Daten');
        eq(osc7501Action(42, true), { reply: false, forward: null }, 'kein Text');
        """);

    [Fact]
    public void Osc7501_zu_lang_wird_verworfen() => Check("""
        const long = 's'.repeat(4097);
        eq(osc7501Action(long, true), { reply: false, forward: null }, '4097 Zeichen bei an');
        eq(osc7501Action(long, false), { reply: false, forward: null }, '4097 Zeichen bei aus');
        eq(osc7501Action('😀'.repeat(2049), true), { reply: false, forward: null }, 'UTF-16-Länge zählt (4098 Einheiten)');
        """);

    [Fact]
    public void Osc7501_Antwort_hat_genau_diese_Form() => Check("""
        eq(OSC7501_REPLY, '\x1b]7501;?:states=idle,working,done,blocked,error:kinds=permission,question,auth\x1b\\', 'wörtlich');
        eq(OSC7501_REPLY.length, 80, 'Länge');
        eq(osc7501Action('?:id=evil', true), { reply: true, forward: null }, 'nur ein Merker, nichts aus der Abfrage');
        """);
}
