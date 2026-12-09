// CentralStatsHintsTests.Actions.cs – Tests der Handlungen im Abschnitt „Hinweise“ der Statistik
// Stand: 2026-12-02
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralStatsHintsTests
{
    /// <summary>Hilfen der Handlungen: Druck mit Fokus wie mit der Maus, Nachrichten an den Host, Ansage.</summary>
    private const string ActRig = """
        const press = (h, act, f) => { const b = btn(h, act, f); b.focus(); b.fire('click', { detail: 1 }); };
        const sends = () => calls.filter(c => c[0] === 'send').map(c => ({ type: c[1], ...c[2] }));
        const liveOf = h => walk(h.node, n => n.id === 'central-stats-hints-live')[0].textContent;
        const tog = (h, key) => btn(h, 'hint-open', { key });
        const head = h => one(h.node, 'wb-stat__h');
        const visibleKeys = h => lists(h).flatMap(keysIn);
        const enter = (b, repeat) => b.fire('keydown', { key: 'Enter', repeat, ctrlKey: false, altKey: false, metaKey: false, isComposing: false });

        """;

    private static void Act(string body) =>
        JsModule.Load(Berlin, "central-stats-hints.js", "central-stats-hints-format.js", "icons.js").Check(AgentWindowDom.FakeDom + Data + Rig + ActRig + body);

    // ---------- „Gesehen“ ----------

    [Fact]   // „Gesehen“ schickt { n, action, items: [{ key, level }] } mit der gezeigten Stufe; die Zeile ist sofort weg; n beginnt beim Zeitstempel und steigt
    public void Gesehen_schickt_die_Handlung_und_die_Zeile_geht_sofort() => Act("""
        const t0 = clock;
        const h = shown({ items: [A2, A8, A7] });
        press(h, 'hint-seen', { key: 'a8' });
        const s = sends();
        eq([s.length, s[0].type, s[0].action, s[0].items, Number.isInteger(s[0].n) && s[0].n >= t0], [1, 'central-stats-hint', 'seen', [{ key: 'a8', level: 'info' }], true], 'eine Nachricht, Stufe der Zeile');
        eq([row(h, 'a8'), visibleKeys(h)], [null, ['a2', 'a7']], 'Zeile sofort weg');
        press(h, 'hints-seen-all');
        eq([sends()[1].items, sends()[1].n], [[{ key: 'a2', level: 'warn' }, { key: 'a7', level: 'info' }], sends()[0].n + 1], 'Warnung mit Stufe warn; bei gleicher Uhr steigt n um eins (streng)');
        advance(400);
        const h2 = shown({ items: [A7] });
        press(h2, 'hint-seen', { key: 'a7' });
        eq(sends()[2].n, clock, 'bei fortgeschrittener Uhr: der Zeitstempel');
        """);

    [Fact]   // 400 ms nach dem Entfernen einer Zeile wirkt kein „Gesehen“ und kein „Wieder zeigen“; Maus und Tastatur gleich
    public void Schutz_vor_dem_Doppelklick_400_ms() => Act("""
        const h = shown({ items: [A2, A8, A7], seen: [se({ key: 's1' }), se({ key: 's2' })] });
        click(h, 'hints-seen-toggle');
        press(h, 'hint-seen', { key: 'a8' });
        press(h, 'hint-seen', { key: 'a7' });
        eq(sends().length, 1, 'zweiter Klick sofort: wirkungslos');
        advance(399);
        press(h, 'hint-seen', { key: 'a7' });
        eq(sends().length, 1, 'nach 399 ms noch geschützt');
        press(h, 'hint-restore', { key: 's1' });
        eq(sends().length, 1, 'auch „Wieder zeigen“ ist geschützt');
        enter(btn(h, 'hint-seen', { key: 'a7' }), false);
        eq(sends().length, 1, 'Tastatur ebenso');
        advance(1);
        press(h, 'hint-seen', { key: 'a7' });
        eq([sends().length, tog(h, 'a7') === null], [2, true], 'nach 400 ms wirkt es');
        press(h, 'hint-restore', { key: 's1' });
        eq(sends().length, 2, '„Wieder zeigen“ nach „Gesehen“ ebenfalls geschützt');
        advance(400);
        press(h, 'hint-restore', { key: 's1' });
        eq([sends().length, sends()[2].action], [3, 'restore'], 'danach wirkt es');
        press(h, 'hint-restore', { key: 's2' });
        eq(sends().length, 3, 'und rückt es nach, ist wieder geschützt');
        """);

    [Fact]   // gehaltene Eingabetaste wirkt einmal (onPress)
    public void Gehaltene_Taste_wirkt_einmal() => Act("""
        const h = shown({ items: [A7] }, { scope: FOLDER });
        toggle(h, 'a7');
        const copyButton = btn(h, 'hint-copy', { key: 'a7' });
        enter(copyButton, false);
        enter(copyButton, true);
        enter(copyButton, true);
        eq(calls.filter(c => c[0] === 'copy').length, 1, 'Pfad kopieren: einmal');
        const src = btn(h, 'hint-source');
        enter(src, false);
        enter(src, true);
        eq(calls.filter(c => c[0] === 'open').length, 1, 'Quelle: einmal');
        const h2 = shown({ items: [A8, A7] }, { scope: FOLDER });
        const seen = btn(h2, 'hint-seen', { key: 'a8' });
        enter(seen, false);
        enter(seen, true);
        eq(sends().length, 1, '„Gesehen“: einmal');
        """);

    // ---------- Alle gezeigten ----------

    [Fact]   // „Alle gezeigten“ nur die sichtbaren Zeilen (nicht die gekürzten), mit Stufe; danach sind sie weg
    public void Alle_gezeigten_nur_sichtbare_Zeilen() => Act("""
        const h = shown({ items: [G7, A2, A7, A8, ...many(8)] });
        const vis6 = visibleKeys(h);
        eq(vis6.length, 6, 'ein Ordner mit fünf (Warnung dabei) und „Alle Projekte“ mit einer');
        press(h, 'hints-seen-all');
        const s = sends()[0];
        eq([s.action, s.items.map(i => i.key), s.items.find(i => i.key === 'a2').level, s.items.find(i => i.key === 'g7').level], ['seen', vis6, 'warn', 'info'], 'genau die gezeigten');
        eq(visibleKeys(h).some(k => vis6.includes(k)), false, 'und weg');
        eq(btn(h, 'hints-seen-all') !== null, true, 'die nächsten rücken nach');
        """);

    [Fact]   // höchstens 500 Einträge je Nachricht, der Rest bleibt stehen; „Alle wieder zeigen“ ebenso
    public void Hoechstens_500_je_Nachricht() => Act("""
        const pad = i => String(i).padStart(3, '0');
        const warns = Array.from({ length: 600 }, (_, i) => it({ key: 'w' + pad(i), rule: 'H2', level: 'warn', subject: 'SessionStart\u001Fh' + pad(i),
          days: [['2026-10-21', 3]], at: '2026-10-21' }));
        const h = shown({ items: warns }, { scope: FOLDER });
        advance(0);
        const order = keysIn(lists(h)[0]);
        eq(order.length, 600, 'alle gezeichnet');
        press(h, 'hints-seen-all');
        eq([sends()[0].items.length, sends()[0].items.map(i => i.key)], [500, order.slice(0, 500)], 'die ersten 500 in gezeigter Folge');
        eq(keysIn(lists(h)[0]), order.slice(500), 'der Rest bleibt stehen');
        press(h, 'hints-seen-all');
        eq(sends()[1].items.map(i => i.key), order.slice(500), 'der nächste Druck nimmt den Rest');

        const seen = Array.from({ length: 600 }, (_, i) => se({ key: 's' + pad(i) }));
        const g = shown({ seen });
        click(g, 'hints-seen-toggle');
        press(g, 'hints-restore-all');
        const last = sends()[2];
        eq([last.action, last.items.length, last.items[0], last.items[499]], ['restore', 500, { key: 's000', level: 'info' }, { key: 's499', level: 'info' }], 'Alle wieder zeigen: 500');
        """);

    [Fact]   // Schlüssel, die der Host verwerfen würde (leer, über 4096 Zeichen), gehen nie hinaus
    public void Unzulaessige_Schluessel_gehen_nie_hinaus() => Act("""
        const long = 'x'.repeat(4097);
        const h = shown({ items: [it({ key: long, subject: 'F:\\A\\lang\\CLAUDE.md', n: 300 }), A7] }, { scope: FOLDER });
        press(h, 'hints-seen-all');
        eq(sends().map(s => s.items.map(i => i.key)), [['a7']], 'nur der gültige Schlüssel');
        const ok = 'y'.repeat(4096);
        const g = shown({ items: [it({ key: ok, subject: 'F:\\A\\ok\\CLAUDE.md', n: 300 }), A7] }, { scope: FOLDER });
        press(g, 'hints-seen-all');
        eq(sends()[1].items.length, 2, '4096 Zeichen sind erlaubt');
        """);

    // ---------- Wieder zeigen ----------

    [Fact]   // „Wieder zeigen“ schickt restore mit Stufe, Eintrag sofort weg, Fokus auf den nächsten bzw. vorigen Eintrag, sonst h2; „Alle wieder zeigen“ → h2
    public void Wieder_zeigen_mit_Fokus() => Act("""
        const seen = [se({ key: 's1' }), se({ key: 's2' }), se({ key: 's3', level: 'warn', rule: 'H1', subject: 'F:\\A\\CLAUDE.md' })];
        const h = shown({ seen });
        click(h, 'hints-seen-toggle');
        const keys = () => keysIn(one(h.node, 'wb-stathints__panel').children[0]);
        eq(keys(), ['s1', 's2', 's3'], 'Ausgangslage');
        press(h, 'hint-restore', { key: 's1' });
        eq([sends()[0].action, sends()[0].items, keys(), document.activeElement === btn(h, 'hint-restore', { key: 's2' })], ['restore', [{ key: 's1', level: 'info' }], ['s2', 's3'], true],
          'weg, Fokus beim nächsten');
        advance(400);
        press(h, 'hint-restore', { key: 's3' });
        eq([sends()[1].items, document.activeElement === btn(h, 'hint-restore', { key: 's2' })], [[{ key: 's3', level: 'warn' }], true], 'der letzte: Fokus beim vorigen');
        advance(400);
        press(h, 'hint-restore', { key: 's2' });
        eq([btn(h, 'hint-restore'), document.activeElement === head(h)], [null, true], 'Liste leer: h2');

        const g = shown({ seen });
        click(g, 'hints-seen-toggle');
        press(g, 'hints-restore-all');
        eq([sends()[3].action, sends()[3].items.map(i => i.key), document.activeElement === head(g)], ['restore', ['s1', 's2', 's3'], true], 'Alle wieder zeigen: h2');
        """);

    // ---------- Sperre ----------

    [Fact]   // bei „neuere Fassung“ sind die vier Knöpfe fokussierbar, aber ohne Wirkung; es geht nichts hinaus
    public void Gesperrt_ohne_Wirkung() => Act("""
        const h = shown({ items: [A7, A8], seen: [se({ key: 's1' }), se({ key: 's2' })], list: 'newer' });
        click(h, 'hints-seen-toggle');
        for (const act of ['hint-seen', 'hints-seen-all', 'hint-restore', 'hints-restore-all']) {
          const b = btn(h, act);
          b.focus();
          eq(document.activeElement === b, true, act + ' fokussierbar');
          b.fire('click', { detail: 1 });
          enter(b, false);
        }
        eq([sends(), visibleKeys(h), btn(h, 'hint-restore', { key: 's1' }) !== null], [[], ['a8', 'a7', 's1', 's2'], true], 'nichts geschickt, nichts verschoben');
        """);

    // ---------- offene Handlungen, ack, Speichern ----------

    [Fact]   // eine Nachricht zwischen Handlung und ack holt die Zeile nicht zurück; mit ack ≥ n gilt der Stand des Hosts
    public void Offene_Handlung_bis_ack() => Act("""
        const items = [A2, A8, A7];
        const h = shown({ items });
        press(h, 'hint-seen', { key: 'a8' });
        const n = sends()[0].n;
        next(h, { items, ack: n - 1, checkedAt: CHECKED + 60000 });
        eq(visibleKeys(h), ['a2', 'a7'], 'Nachricht eines Durchgangs davor: Zeile bleibt weg');
        next(h, { items, ack: n, seen: [se({ key: 'a8', rule: 'H8', subject: A8.subject, name: 'x' })], checkedAt: CHECKED + 120000 });
        eq(visibleKeys(h), ['a2', 'a7'], 'bestätigt und gespeichert: weg');
        next(h, { items, ack: n, seen: [se({ key: 'a8', rule: 'H8', subject: A8.subject, name: 'x' })], checkedAt: CHECKED + 180000 });
        eq(visibleKeys(h), ['a2', 'a7'], 'bleibt weg');
        """);

    [Fact]   // kommt nach mehr als zehn Sekunden eine Nachricht mit ack < n, gilt der Stand des Hosts (Zeile wieder da)
    public void Fehlendes_ack_nach_zehn_Sekunden() => Act("""
        const items = [A2, A8, A7];
        const h = shown({ items });
        press(h, 'hint-seen', { key: 'a8' });
        advance(10000);
        next(h, { items, ack: 0, checkedAt: CHECKED + 60000 });
        eq(visibleKeys(h), ['a2', 'a7'], 'genau zehn Sekunden: noch offen');
        advance(1);
        next(h, { items, ack: 0, checkedAt: CHECKED + 120000 });
        eq(visibleKeys(h), ['a2', 'a8', 'a7'], 'danach: der Stand des Hosts gilt');
        next(h, { items, ack: 0, checkedAt: CHECKED + 180000 });
        eq(visibleKeys(h), ['a2', 'a8', 'a7'], 'und bleibt');
        """);

    [Fact]   // zwei offene Handlungen, das ack bestätigt nur die erste – die zweite bleibt offen; ein ack über n hinaus löst alle ab
    public void Zwei_offene_Handlungen_und_ein_ack_dazwischen() => Act("""
        const items = [A2, A8, A7];
        const S8 = se({ key: 'a8', rule: 'H8', subject: A8.subject, name: 'x' });
        const h = shown({ items });
        press(h, 'hint-seen', { key: 'a8' });
        advance(400);
        press(h, 'hint-seen', { key: 'a7' });
        const [n1, n2] = sends().map(s => s.n);
        eq(n2 > n1, true, 'n steigt');
        next(h, { items, ack: n1, seen: [S8], checkedAt: CHECKED + 60000 });
        eq(visibleKeys(h), ['a2'], 'erste bestätigt und gespeichert, zweite offen: beide weg');
        next(h, { items, ack: n2 + 50, seen: [S8], checkedAt: CHECKED + 120000 });
        eq(visibleKeys(h), ['a2', 'a7'], 'ack über n hinaus ohne a7 im Gesehenen: der Stand des Hosts gilt');
        """);

    [Fact]   // n liegt immer über dem ack des Hosts (Neuladen mit zurückgestellter Uhr), sonst gälte die Handlung sofort als bestätigt
    public void Nummer_ueber_dem_ack_des_Hosts() => Act("""
        const items = [A2, A8, A7];
        const ahead = clock + 1000000;
        const h = shown({ items, ack: ahead });
        press(h, 'hint-seen', { key: 'a8' });
        eq([sends()[0].n, visibleKeys(h)], [ahead + 1, ['a2', 'a7']], 'n = ack + 1, Zeile weg');
        """);

    [Fact]   // der Wiedereintritt ändert an offenen Handlungen nichts
    public void Wiedereintritt_laesst_offene_Handlungen() => Act("""
        const items = [A2, A8, A7];
        const h = shown({ items });
        press(h, 'hint-seen', { key: 'a8' });
        h.leave();
        h.enter();
        next(h, { items, ack: 0 });
        eq(visibleKeys(h), ['a2', 'a7'], 'Zeile weiter weg');
        """);

    [Fact]   // Speichern misslungen – die Zeile kommt wieder, sobald die Nachricht mit ack ≥ n sie nennt; die Leiste steht
    public void Speichern_misslungen_Zeile_kommt_wieder() => Act("""
        const items = [A2, A8, A7];
        const h = shown({ items });
        press(h, 'hint-seen', { key: 'a8' });
        const n = sends()[0].n;
        next(h, { items, ack: n, list: 'saveFailed', checkedAt: CHECKED + 60000 });
        eq([visibleKeys(h), text(h.node, 'wb-statarea__notice-title')], [['a2', 'a8', 'a7'], HINT_TEXTS.bars.saveFailed.title], 'Zeile wieder da, Leiste');
        advance(400);
        press(h, 'hint-seen', { key: 'a8' });
        const n2 = sends()[1].n;
        next(h, { items, ack: n2 - 1, list: 'saveFailed', checkedAt: CHECKED + 120000 });
        eq(visibleKeys(h), ['a2', 'a7'], 'ohne ack noch offen');
        """);

    // ---------- Fokus ----------

    [Fact]   // „Gesehen“ → nächste Meldung der Folge (auch in der nächsten Gruppe), sonst die vorige, sonst h2
    public void Fokus_nach_Gesehen() => Act("""
        const h = shown({ items: [G7, A2, A8, A7] });
        press(h, 'hint-seen', { key: 'a8' });
        eq(document.activeElement === tog(h, 'a7'), true, 'nächste Meldung derselben Liste');
        advance(400);
        press(h, 'hint-seen', { key: 'a7' });
        eq(document.activeElement === tog(h, 'a2'), true, 'die letzte: die vorige');
        advance(400);
        press(h, 'hint-seen', { key: 'g7' });
        eq(document.activeElement === tog(h, 'a2'), true, 'letzte Meldung der Gruppe „Alle Projekte“: die erste der nächsten Gruppe');
        advance(400);
        press(h, 'hint-seen', { key: 'a2' });
        eq(document.activeElement === head(h), true, 'keine Meldung mehr: h2');

        const g = shown({ items: [G7, A2, A8] });
        press(g, 'hint-seen', { key: 'a2' });
        eq(document.activeElement === tog(g, 'a8'), true, 'Warnung ganz vorn der Gruppe: die nächste');
        press(g, 'hints-seen-all');
        eq(document.activeElement === head(g), true, '„Alle gezeigten“: h2');
        """);

    [Fact]   // entfernt eine neue Nachricht die Zeile mit dem Fokus, gilt dieselbe Tabelle; fremden Fokus nie holen
    public void Fokus_wenn_eine_Nachricht_die_Zeile_entfernt() => Act("""
        const h = shown({ items: [A2, A8, A7] });
        tog(h, 'a8').focus();
        next(h, { items: [A2, A7], checkedAt: CHECKED + 60000 });
        eq(document.activeElement === tog(h, 'a7'), true, 'nächste Meldung');
        next(h, { items: [A2], checkedAt: CHECKED + 120000 });
        eq(document.activeElement === tog(h, 'a2'), true, 'Rest ist die vorige');
        btn(h, 'hint-seen', { key: 'a2' }).focus();
        next(h, { items: [], checkedAt: CHECKED + 180000 });
        eq(document.activeElement === head(h), true, 'nichts mehr: h2');

        const g = shown({ items: [A2, A8, A7] });
        const other = document.createElement('button');
        body.append(other);
        other.focus();
        next(g, { items: [A2], checkedAt: CHECKED + 60000 });
        eq(document.activeElement === other, true, 'Fokus anderswo (Terminal, anderer Abschnitt): bleibt dort');
        btn(g, 'hint-seen', { key: 'a2' }).fire('click', { detail: 1 });
        eq(document.activeElement === other, true, 'auch nach einer Handlung ohne Fokus im Abschnitt');
        const k = shown({ items: [A2, A7] });
        other.focus();
        btn(k, 'hints-seen-all').fire('click', { detail: 1 });
        eq([sends().length, document.activeElement === other, row(k, 'a2')], [2, true, null], '„Alle gezeigten“ ohne Fokus im Abschnitt: das h2 holt ihn nicht');
        """);

    // ---------- Ansagen ----------

    [Fact]   // Ansagen nur nach eigenen Handlungen; leer bis dahin; dieselbe Ansage wird neu gesagt (leeren, dann setzen); nie beim Prüfen und bei neuen Meldungen
    public void Ansagen_nach_G6() => Act("""
        const h = shown({ items: [A2, A8, A7], seen: [se({ key: 'z1' }), se({ key: 'z2' }), se({ key: 'z3' })] });
        eq(liveOf(h), '', 'nach dem Zeichnen leer');
        next(h, { items: [A2, A8, A7, G7], seen: [se({ key: 'z1' }), se({ key: 'z2' }), se({ key: 'z3' })], checkedAt: CHECKED + 60000 });
        advance(100);
        eq(liveOf(h), '', 'neue Meldung: keine Ansage');
        press(h, 'hint-seen', { key: 'a8' });
        eq(liveOf(h), '', 'erst nach einem kurzen Moment (neu vorlesen)');
        advance(50);
        eq(liveOf(h), HINT_TEXTS.announce.seen, 'Als gesehen markiert.');
        advance(400);
        press(h, 'hint-seen', { key: 'a7' });
        eq(liveOf(h), '', 'dieselbe Ansage: erst leeren');
        advance(50);
        eq(liveOf(h), 'Als gesehen markiert.', 'dann wieder setzen');
        next(h, { items: [A2, G7], seen: [se({ key: 'z1' }), se({ key: 'z2' }), se({ key: 'z3' })], checkedAt: CHECKED + 120000 });
        advance(100);
        eq(liveOf(h), 'Als gesehen markiert.', 'Prüfen und Verschwinden ändern die Ansage nicht');
        press(h, 'hints-seen-all');
        advance(50);
        eq(liveOf(h), '2 als gesehen markiert.', 'mehrere');
        advance(400);
        click(h, 'hints-seen-toggle');
        press(h, 'hint-restore', { key: 'z1' });
        advance(50);
        eq(liveOf(h), HINT_TEXTS.announce.restoredLater, 'Wieder zeigen, trifft nicht zu');
        advance(400);
        const left = walk(h.node, n => n.dataset.act === 'hint-restore').length;
        press(h, 'hints-restore-all');
        advance(50);
        eq([left >= 2, liveOf(h)], [true, left + ' werden wieder gezeigt, sobald sie zutreffen.'], 'Alle wieder zeigen');
        """);

    [Fact]   // die letzte Meldung: „Als gesehen markiert. Keine Hinweise mehr danach.“; „Wieder zeigen“ einer zutreffenden Meldung: „Wird wieder gezeigt.“
    public void Ansagen_letzte_Meldung_und_zutreffend() => Act("""
        const h = shown({ items: [A7] });
        press(h, 'hint-seen', { key: 'a7' });
        advance(50);
        eq(liveOf(h), HINT_TEXTS.announce.seenLast, 'letzte Meldung');
        const g = shown({ items: [A7], seen: [se({ key: 'a7', subject: A7.subject })] });
        click(g, 'hints-seen-toggle');
        press(g, 'hint-restore', { key: 'a7' });
        advance(50);
        eq([liveOf(g), visibleKeys(g)], [HINT_TEXTS.announce.restored, ['a7']], 'trifft zu: Wird wieder gezeigt.');
        """);

    [Fact]   // „Pfad kopieren“ → „Kopiert“ (Haken und Wort 2 s, data-copied, auch nach einem Neubau der Einzelheiten); Ansage „Kopiert“
    public void Pfad_kopieren_Kopiert() => Act("""
        const h = shown({ items: [A7] }, { scope: FOLDER });
        toggle(h, 'a7');
        const b = btn(h, 'hint-copy', { key: 'a7' });
        eq([text(b, 'wb-btn__label'), b.dataset.copied], ['Pfad kopieren', undefined], 'vorher');
        press(h, 'hint-copy', { key: 'a7' });
        eq([calls.filter(c => c[0] === 'copy'), text(b, 'wb-btn__label'), b.dataset.copied, text(b, 'wb-icon') === ICONS.check], [[['copy', 'F:\\A\\src\\Core\\CLAUDE.md']], 'Kopiert', 'true', true], 'kopiert');
        advance(50);
        eq(liveOf(h), 'Kopiert', 'Ansage');
        next(h, { items: [{ ...A7, n: 240, at: '2026-10-20' }], checkedAt: CHECKED + 60000 }, { scope: FOLDER });
        eq(text(btn(h, 'hint-copy', { key: 'a7' }), 'wb-btn__label'), 'Kopiert', 'auch nach neu gebauten Einzelheiten');
        advance(1949);
        eq(text(btn(h, 'hint-copy', { key: 'a7' }), 'wb-btn__label'), 'Kopiert', 'noch nicht zwei Sekunden');
        advance(1);
        const c = btn(h, 'hint-copy', { key: 'a7' });
        eq([text(c, 'wb-btn__label'), c.dataset.copied, text(c, 'wb-icon') === ICONS.copy], ['Pfad kopieren', undefined, true], 'nach zwei Sekunden zurück');
        """);

    // ---------- Quelle, „Alle Projekte zeigen“ ----------

    [Fact]   // die Quelle öffnet nur den Wert aus data-uri (open-link), per Klick und Eingabe; nie href
    public void Quelle_oeffnet_nur_data_uri() => Act("""
        const h = shown({ items: [A7] }, { scope: FOLDER });
        toggle(h, 'a7');
        const a = btn(h, 'hint-source');
        eq([a.getAttribute('role'), a.hasAttribute('href'), a.dataset.uri.startsWith('https://')], ['link', false, true], 'Verweis ohne Ziel');
        a.focus();
        a.fire('click', { detail: 1 });
        enter(a, false);
        eq(calls.filter(c => c[0] === 'open'), [['open', a.dataset.uri], ['open', a.dataset.uri]], 'Klick und Eingabe: genau der Wert');
        click(h, 'hints-rules-toggle');
        walk(h.node, n => n.dataset.act === 'hint-source').slice(-1)[0].fire('click', { detail: 1 });
        eq(calls.filter(c => c[0] === 'open').length, 3, 'auch die Quelle der Regeltabelle');
        """);

    [Fact]   // „Alle Projekte zeigen“ ruft onMore
    public void Alle_Projekte_zeigen_ruft_onMore() => Act("""
        const h = shown({ items: [G7, A7] }, { scope: FOLDER });
        click(h, 'hints-all-projects');
        eq(calls.filter(c => c[0] === 'more').length, 1, 'onMore');
        """);

    // ---------- Seite ----------

    [Fact]   // Seite: „Gesehen“ geht als central-stats-hint hinaus, der Fokus rückt nach, Kopieren und Quelle nutzen clipboard-write und open-link
    public void Seite_Handlungen_gehen_hinaus() => Page("""
        showStats();
        xstate();
        xhints({ items: [I1, IP, IPB] });
        const first = walk(xsections, n => n.dataset.act === 'hint-seen' && n.dataset.key === 'ip')[0];
        first.focus();
        first.fire('click', { detail: 1 });
        const m = last('central-stats-hint');
        eq([count('central-stats-hint'), m.action, m.items, Number.isInteger(m.n)], [1, 'seen', [{ key: 'ip', level: 'warn' }], true], 'Nachricht');
        eq([hrows(), document.activeElement === walk(xsections, n => n.dataset.act === 'hint-open' && n.dataset.key === 'i1')[0]], [['ipb', 'i1'], true], 'Zeile weg, Fokus bei der nächsten');
        onlyAllowed();
        """);

    [Fact]   // Seite: der Fokus bleibt nie im Nichts, wenn die Nachricht des Hosts die Zeile mit dem Fokus entfernt; Quelle und Kopieren gehen über die vorhandenen Nachrichten
    public void Seite_Fokus_Kopieren_und_Quelle() => Page("""
        showStats();
        xstate();
        xhints({ items: [I1, I2, IP] });
        const tg = key => walk(xsections, n => n.dataset.act === 'hint-open' && n.dataset.key === key)[0];
        tg('i1').focus();
        xhints({ items: [I2, IP] });
        eq(document.activeElement === tg('i2'), true, 'nächste Meldung statt Rollfläche');
        tg('i2').fire('click', { detail: 1 });
        const copy = walk(xsections, n => n.dataset.act === 'hint-copy')[0];
        copy.fire('click', { detail: 1 });
        eq([count('clipboard-write'), last('clipboard-write').text], [1, B + '\\CLAUDE.md'], 'Pfad als Text');
        const src = walk(xsections, n => n.dataset.act === 'hint-source')[0];
        src.fire('click', { detail: 1 });
        eq([count('open-link'), last('open-link').uri === src.dataset.uri], [1, true], 'open-link mit dem Wert');
        onlyAllowed();
        """);

    [Fact]   // „Alle Projekte zeigen“ wählt „Alle Projekte“ (central-select { scope: 'all' })
    public void Seite_Alle_Projekte_zeigen() => Page("""
        showStats();
        xstate();
        const IG = it({ key: 'ig', p: -1, subject: 'C:\\U\\.claude\\CLAUDE.md', folder: 'C:\\U\\.claude', n: 231 });
        xhints({ items: [I1, IG] });
        rowEl(PK).fire('click', { detail: 1 });
        const b = walk(xsections, n => n.dataset.act === 'hints-all-projects')[0];
        eq(b !== undefined, true, 'Zeile im Umfang Projekt');
        b.fire('click', { detail: 1 });
        eq(last('central-select'), { type: 'central-select', scope: 'all' }, 'Auswahl „Alle Projekte“');
        onlyAllowed();
        """);
}
