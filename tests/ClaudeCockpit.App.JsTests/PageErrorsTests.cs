// PageErrorsTests.cs – Tests für page-errors.js (installPageErrorLog) mit Schein-Fenster und Schein-Dokument
// Zweck: belegt, dass error, unhandledrejection und securitypolicyviolation je genau eine log-Nachricht über die Bridge
//        erzeugen (Texte wie bisher in main.js) und dass die Drosselung der Bridge greift (gleiche Meldung höchstens
//        20-mal). Jint hat kein DOM; die Schein-Ziele halten nur die angemeldeten Empfänger.
// Stand: 2026-10-23
namespace ClaudeCockpit.App.JsTests;

public sealed class PageErrorsTests
{
    private const string Setup = """
        function targets() {
          const listeners = {};
          const mk = name => ({ addEventListener(type, h) { (listeners[type] ??= []).push(h); where[type] = name; } });
          const where = {};
          return { win: mk('win'), doc: mk('doc'), where, fire: (type, ev) => (listeners[type] ?? []).forEach(h => h(ev)), listeners };
        }
        function setup() {
          const posted = [];
          const bridge = createBridge(json => posted.push(JSON.parse(json)));
          const t = targets();
          installPageErrorLog(bridge, { win: t.win, doc: t.doc });
          return { posted, t };
        }
        """;

    private static void Check(string body) => JsModule.Load("bridge.js", "page-errors.js").Check(Setup + "\n" + body);

    [Fact]
    public void Jedes_der_drei_Ereignisse_erzeugt_genau_eine_Protokoll_Nachricht() => Check("""
        const { posted, t } = setup();
        t.fire('error', { message: 'kaputt', filename: 'http://x/js/a.js', lineno: 7 });
        eq(posted, [{ type: 'log', level: 'error', text: 'kaputt (a.js:7)' }], 'error mit Ort');
        posted.length = 0;
        t.fire('error', { message: '' });
        eq(posted, [{ type: 'log', level: 'error', text: 'Fehler' }], 'error ohne Text und Ort');
        posted.length = 0;
        t.fire('unhandledrejection', { reason: new Error('weg') });
        eq(posted, [{ type: 'log', level: 'error', text: 'Unbehandelte Ablehnung: weg' }], 'Ablehnung mit Fehler');
        posted.length = 0;
        t.fire('unhandledrejection', { reason: 'nur Text' });
        eq(posted, [{ type: 'log', level: 'error', text: 'Unbehandelte Ablehnung: nur Text' }], 'Ablehnung mit Text');
        posted.length = 0;
        t.fire('securitypolicyviolation', { effectiveDirective: 'script-src', blockedURI: 'inline' });
        eq(posted, [{ type: 'log', level: 'warn', text: 'Content-Security-Policy: script-src blockiert inline' }], 'CSP');
        posted.length = 0;
        t.fire('securitypolicyviolation', { effectiveDirective: 'img-src', blockedURI: '' });
        eq(posted, [{ type: 'log', level: 'warn', text: 'Content-Security-Policy: img-src blockiert (inline)' }], 'CSP ohne URI');
        """);

    [Fact]
    public void Empfänger_hängen_error_und_unhandledrejection_am_Fenster_und_die_CSP_Meldung_am_Dokument() => Check("""
        const { t } = setup();
        eq(t.where, { error: 'win', unhandledrejection: 'win', securitypolicyviolation: 'doc' }, 'drei Ereignisse');
        """);

    [Fact]
    public void Die_Drosselung_der_Bridge_greift() => Check("""
        const { posted, t } = setup();
        for (let i = 0; i < 50; i++) t.fire('error', { message: 'immer gleich' });
        eq(posted.length <= 21, true, 'gleiche Meldung höchstens 20-mal (plus Hinweiszeile): ' + posted.length);
        eq(posted.length >= 20, true, 'mindestens die ersten 20 kommen an');
        """);
}
