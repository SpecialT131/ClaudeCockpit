// MarkdownImagesTests.cs – Tests für markdown-images.js (Bildspeicher der Markdown-Vorschau eines Reiters)
// Zweck: hält fest, wie die Seite Bilder einer Markdown-Datei beim Host anfragt und zeigt: Ziel relativ zur Datei bzw. Wurzel-Link gegen den Arbeitsordner (resolveFileTarget), nicht auflösbar →
//        gesperrt mit Grund; preview-image mit eigener Kennung je Anfrage, dieselbe Datei nur einmal; Antworten nur
//        zugeordnet, Blob aus Base64 mit dem MIME-Typ für alle Bilder derselben Datei, Gründe je Zustand; Zwischenspeicher
//        über ein neues render, Freigabe nicht mehr gebrauchter Blobs und aller beim Schließen; Zwischenspeicher nur für
//        das gezeigte Dokument und höchstens 20 MiB je Reiter; offene Anfrage über ein neues render.
//        Schein-Objekte: Blob, URL (createObjectURL zählt, revokeObjectURL merkt), atob, eine Ansicht mit setImage.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class MarkdownImagesTests
{
    private const string Fakes = """
        const blobs = [];
        const revoked = [];
        globalThis.Blob = class { constructor(parts, options) { this.parts = parts; this.type = options && options.type; } };
        globalThis.URL = {
          createObjectURL: blob => { blobs.push(blob); return 'blob:https://cockpit.example/' + blobs.length; },
          revokeObjectURL: url => revoked.push(url),
        };
        globalThis.atob = text => { if (text === '!') throw new Error('kein Base64'); return 'PN'; };
        const sent = [];
        const PLAN = 'C:\\p\\docs\\plan.md';
        const make = () => createMarkdownImages({
          tab: 'p1', send: (type, fields) => sent.push([type, fields]), resolve: src => resolveFileTarget(PLAN, 'C:\\p', src),
        });
        const makeView = () => {
          const set = [];
          return { set, setImage(id, url, reason) { set.push([id, url, reason]); } };
        };
        const asked = () => sent.filter(([t]) => t === 'preview-image').map(([, f]) => f);
        const rendered = images => ({ html: '', links: [], images, headings: [], tooLarge: false });
        const needAll = (store, view, images) => { store.keep(rendered(images)); for (const image of images) store.need(view, image); };

        """;

    private static void Check(string body) => JsModule.Load("markdown-images.js", "file-kinds.js").Check(Fakes + body);

    [Fact]
    public void Anfrage_je_Datei_und_Zuordnung_der_Antworten() => Check("""
        const images = [{ id: 'I1', src: 'img/logo.png', alt: 'Logo' }, { id: 'I2', src: '/bild.png', alt: 'B' }, { id: 'I3', src: '../../../x.png', alt: 'X' },
          { id: 'I4', src: 'img\\LOGO.png', alt: 'L' }, { id: 'I5', src: '/../y.png', alt: 'Y' }];
        const store = make();
        const view = makeView();
        needAll(store, view, images);
        eq(asked(), [{ tab: 'p1', id: 'i1', path: 'C:\\p\\docs\\img\\logo.png' }, { tab: 'p1', id: 'i2', path: 'C:\\p\\bild.png' }],
           'relativ zur Datei bzw. zum Arbeitsordner (Wurzel-Link); gleiche Datei nur einmal');
        eq(view.set, [['I3', null, 'außerhalb des Laufwerks'], ['I5', null, 'außerhalb des Arbeitsordners']], 'nicht auflösbar: gesperrt mit Grund');

        store.answer({ type: 'preview-image', tab: 'p1', id: 'i7', state: 'ok', mime: 'image/png', data: 'iVBO' }, view);
        store.answer(null, view);
        eq([blobs.length, view.set.length], [0, 2], 'unbekannte Anfrage: verworfen');
        store.answer({ type: 'preview-image', tab: 'p1', id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' }, view);
        eq([blobs.length, blobs[0].type, Array.from(blobs[0].parts[0]), view.set.slice(2).map(([id, url]) => [id, url])],
           [1, 'image/png', [80, 78], [['I1', 'blob:https://cockpit.example/1'], ['I4', 'blob:https://cockpit.example/1']]],
           'ok: Bytes aus Base64 als Blob mit dem MIME-Typ, beide Bilder derselben Datei');
        store.answer({ type: 'preview-image', tab: 'p1', id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' }, view);
        eq(blobs.length, 1, 'zweite Antwort auf dieselbe Anfrage verworfen');
        store.answer({ type: 'preview-image', tab: 'p1', id: 'i2', state: 'denied' }, view);
        eq(view.set.at(-1), ['I2', null, 'außerhalb des Arbeitsordners'], 'denied');
        store.need(null, images[0]);
        store.need(view, null);
        eq([view.set.length, asked().length], [5, 2], 'ohne Ansicht oder Bild: nichts');
        """);

    [Fact]
    public void Zwischenspeicher_über_ein_neues_render_und_Freigabe() => Check("""
        const store = make();
        const view = makeView();
        needAll(store, view, [{ id: 'I1', src: 'img/logo.png', alt: 'Logo' }, { id: 'I2', src: '/bild.png', alt: 'B' }]);
        store.answer({ id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' }, view);
        store.answer({ id: 'i2', state: 'denied' }, view);

        const view2 = makeView();
        needAll(store, view2, [{ id: 'I1', src: 'img/logo.png', alt: 'Logo' }, { id: 'I2', src: '/bild.png', alt: 'B' }]);
        eq([asked().length, asked().at(-1), view2.set], [3, { tab: 'p1', id: 'i3', path: 'C:\\p\\bild.png' }, [['I1', 'blob:https://cockpit.example/1', '']]],
           'neu gerendert: Blob aus dem Zwischenspeicher, nur das abgelehnte neu angefragt (neue Kennung)');

        store.keep(rendered([{ id: 'I1', src: 'a.png', alt: 'A' }]));
        eq(revoked, ['blob:https://cockpit.example/1'], 'Blob, den das neue Ergebnis nicht braucht, freigegeben');
        store.need(view2, { id: 'I1', src: 'a.png', alt: 'A' });
        store.answer({ id: asked().at(-1).id, state: 'ok', mime: 'image/gif', data: 'R0lG' }, view2);
        store.dispose();
        eq(revoked.at(-1), 'blob:https://cockpit.example/2', 'Schließen gibt die Blobs frei');
        """);

    // Der Zwischenspeicher hält nur, was das aktuelle render braucht, und höchstens
    // IMAGE_CACHE_MAX_BYTES Bilddaten je Reiter (wie das Budget des Hosts je preview); darüber zeigt er das Bild, ohne
    // es zu behalten, und gibt es beim nächsten render frei. Grenze im Test klein (maxCacheBytes), atob = Text.
    [Fact]
    public void Zwischenspeicher_nur_für_das_gezeigte_Dokument_und_höchstens_20_MiB() => Check("""
        eq(IMAGE_CACHE_MAX_BYTES, 20 * 1024 * 1024, '20 MiB je Reiter (Plan Stufe 2b, Vorschlag 15)');
        globalThis.atob = text => text;
        const store = createMarkdownImages({ tab: 'p1', send: (type, fields) => sent.push([type, fields]),
          resolve: src => resolveFileTarget(PLAN, 'C:\\p', src), maxCacheBytes: 5 });
        const view = makeView();
        const a = { id: 'I1', src: 'a.png', alt: 'A' };
        const b = { id: 'I2', src: 'b.png', alt: 'B' };
        needAll(store, view, [a]);
        store.keep(rendered([b]));
        store.answer({ id: 'i1', state: 'ok', mime: 'image/png', data: 'aaa' }, view);
        eq([blobs.length, view.set], [0, []], 'späte Antwort für ein Bild, das das neue render nicht mehr braucht: kein Blob, nichts gespeichert');
        needAll(store, view, [a]);
        eq(asked().length, 2, 'a.png nicht im Zwischenspeicher: neu angefragt');

        needAll(store, view, [a, b]);
        store.answer({ id: 'i2', state: 'ok', mime: 'image/png', data: 'aaa' }, view);
        store.answer({ id: 'i3', state: 'ok', mime: 'image/png', data: 'bbb' }, view);
        eq([blobs.length, view.set.map(([id, url]) => [id, url])], [2, [['I1', 'blob:https://cockpit.example/1'], ['I2', 'blob:https://cockpit.example/2']]],
           'beide gezeigt');
        const view2 = makeView();
        needAll(store, view2, [a, b]);
        eq([revoked, view2.set.map(([id, url]) => [id, url]), asked().at(-1).path], [['blob:https://cockpit.example/2'], [['I1', 'blob:https://cockpit.example/1']], 'C:\\p\\docs\\b.png'],
           'über der Grenze (3 + 3 > 5): b gezeigt, nicht behalten, beim nächsten render freigegeben und neu angefragt');
        store.dispose();
        eq(revoked, ['blob:https://cockpit.example/2', 'blob:https://cockpit.example/1'], 'Schließen gibt den Rest frei');
        """);

    // Eine offene Anfrage überdauert ein neues render – keine zweite Anfrage für dieselbe Datei,
    // die Antwort geht an die Bilder des neuen Dokuments.
    [Fact]
    public void Offene_Anfrage_über_ein_neues_render() => Check("""
        const store = make();
        const view = makeView();
        const logo = id => ({ id, src: 'img/logo.png', alt: 'Logo' });
        needAll(store, view, [logo('I1')]);
        const view2 = makeView();
        needAll(store, view2, [{ id: 'I1', src: 'x.png', alt: 'X' }, logo('I2')]);
        eq(asked().map(f => [f.id, f.path]), [['i1', 'C:\\p\\docs\\img\\logo.png'], ['i2', 'C:\\p\\docs\\x.png']], 'logo.png nicht zweimal angefragt');
        store.answer({ id: 'i1', state: 'ok', mime: 'image/png', data: 'iVBO' }, view2);
        eq([view.set, view2.set.map(([id, url]) => [id, url])], [[], [['I2', 'blob:https://cockpit.example/1']]], 'Antwort an das Bild des neuen Dokuments');
        """);

    [Fact]
    public void Gründe_einer_Antwort() => Check("""
        const store = make();
        const view = makeView();
        const kinds = ['missing', 'unsupported', 'too-large', 'svg', 'base64', 'seltsam'];
        needAll(store, view, kinds.map((alt, i) => ({ id: 'I' + (i + 1), src: alt + '.png', alt })));
        const answers = [{ state: 'missing' }, { state: 'unsupported' }, { state: 'too-large' }, { state: 'ok', mime: 'image/svg+xml', data: 'PHN2Zz4=' },
          { state: 'ok', mime: 'image/png', data: '!' }, { state: 'gibt-es-nicht' }];
        answers.forEach((a, i) => store.answer({ id: asked()[i].id, ...a }, view));
        eq(view.set.map(([, url, reason]) => [url, reason]), [
          [null, 'nicht gefunden'], [null, 'Format nicht unterstützt (PNG, JPEG, GIF, WebP)'],
          [null, 'zu groß (höchstens 5 MB je Bild, 20 MB je Datei)'], [null, 'Format nicht unterstützt (PNG, JPEG, GIF, WebP)'],
          [null, 'Bilddaten ungültig'], [null, 'unbekannter Zustand']], 'Gründe');
        eq([blobs.length, Object.isFrozen(IMAGE_REASONS)], [0, true], 'kein Blob ohne gültige Daten');
        """);

    /// <summary>Gründe eines nicht geladenen Bildes in Englisch.</summary>
    [Fact]
    public void Bildgruende_englisch() => JsModule.LoadWithQuery("?lang=en", "markdown-images.js", "file-kinds.js").Check(Fakes + """
        const store = make();
        const view = makeView();
        const kinds = ['missing', 'unsupported', 'too-large', 'denied', 'base64', 'seltsam', 'drive', 'root'];
        needAll(store, view, [...kinds.slice(0, 6).map((alt, i) => ({ id: 'I' + (i + 1), src: alt + '.png', alt })),
          { id: 'I7', src: '../../../x.png', alt: 'x' }, { id: 'I8', src: '/../y.png', alt: 'y' }]);
        const answers = [{ state: 'missing' }, { state: 'unsupported' }, { state: 'too-large' }, { state: 'denied' },
          { state: 'ok', mime: 'image/png', data: '!' }, { state: 'gibt-es-nicht' }];
        answers.forEach((a, i) => store.answer({ id: asked()[i].id, ...a }, view));
        eq(view.set.map(([, , reason]) => reason), ['outside the drive', 'outside the working folder', 'not found', 'format not supported (PNG, JPEG, GIF, WebP)',
          'too large (at most 5 MB per image, 20 MB per file)', 'outside the working folder', 'invalid image data', 'unknown state'], 'Gründe');
        """);
}
