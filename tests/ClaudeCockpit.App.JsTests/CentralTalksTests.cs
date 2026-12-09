// CentralTalksTests.cs – Tests der Gruppe „In Gesprächen“ im Band und der Fundstellen auf der Seite einer Sitzung
// Zweck: prüft im Schein-DOM (Gerüst CentralDom mit #central-talks), wie die Seite die Suche in Gesprächen bedient: genau eine
//        archive-search 350 ms nach dem letzten Zeichen, nur bei aktiver Zentrale (eine unbeantwortete Suche einmal beim nächsten
//        Aktivieren nachgeholt, nie beim Wiederherstellen ohne ausstehende), veraltete Antworten verworfen, Zeitraumwechsel sucht neu,
//        gedimmte alte Treffer während „Sucht …“, Pfeile bewegen nur den Fokus, Eingabe/Leertaste/Klick wählen die Sitzung
//        (central-select, Bereich „Sitzungen“, nie central-front), Esc ins Suchfeld der Kopfzeile, „20 weitere Treffer zeigen“ mit dem Cursor,
//        Platzhalter und Name des Suchfelds nach central-archive, Hinweis ohne Archiv mit „Einstellungen öffnen“, „Übernahme aus“,
//        Fehler, beschäftigt, teilweise, keine Treffer mit „Zeitraum: Alle“, die Ansage einmal je Suche, F6 über die Gruppe; dazu
//        die Fundstellen unter den Aktionen der Sitzung (höchstens fünf, weg bei anderem Suchtext oder anderer Auswahl), ein Treffer
//        mit verborgener Zeile und eine Sitzung nur im Archiv (Seite aus dem Treffer, „Fortsetzen“ schickt
//        central-resume). F6 aus der Gruppe auch in „Dateien“ und „Aufgaben“, der Zeitraum der Vorgabe
//        gilt für die Gruppe, ein kurzes Wort lässt die vorigen Treffer gedimmt und inaktiv stehen, ein Fehler beim Nachladen und ein
//        unlesbar gewordenes Archiv behalten die Treffer und den Fokus in der Gruppe, die leere Liste neben Treffern sagt „Kein Titel
//        und kein Ordner …“. Zeitzone der Engine Europe/Berlin; die Uhr steht am Mittwoch, 21.10.2026, 12:10 Ortszeit.
//        der Knopf „Im Archiv öffnen“ im Abschnitt „Fundstellen“ (nur mit lesbarem Archiv und einem Schlüssel; sendet archive-agent mit dem
//        Schlüssel der ersten Fundstelle mit Schlüssel und dem Suchtext, gehaltene Eingabe einmal).
//        der Hinweis ohne Archiv nennt den echten Grund – ausgeschaltet (mit
//        „Einstellungen öffnen“), zu wenig Platz auf dem Laufwerk ohne Knopf (Satz_bei_room_ohne_Knopf), sonst der allgemeine Satz –,
//        Platzhalter „Titel, Ordner und Gespräche durchsuchen“.
// Stand: 2026-12-04
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralTalksTests
{
    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js",
            "central-talks-format.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + body);

    /// <summary>Gruppe, Treffer und Antworten wie vom Host.</summary>
    internal const string Rig = """
        const tzone = byId('central-talks'), tlist = byId('central-talks-list'), tcount = byId('central-talks-count');
        const tnotes = byId('central-talks-notes'), tlive = byId('central-talks-live');
        const hits = () => walk(tlist, n => n.getAttribute('role') === 'option' && n.dataset.session !== undefined);
        const hitEl = id => hits().find(n => n.dataset.session === id) ?? null;
        const moreEl = () => walk(tlist, n => n.dataset.act === 'more-talks')[0] ?? null;
        const noteTexts = () => walk(tnotes, n => n.className.split(' ').includes('wb-hits__text')).map(n => n.textContent);
        const noteBtn = act => walk(tnotes, n => n.tagName === 'BUTTON' && n.dataset.act === act)[0] ?? null;
        const archive = (f = {}) => host('central-archive', { enabled: true, readable: 1, places: 1, ...f });
        const typeHead = v => { search.value = v; search.fire('input', {}); };
        const searches = () => sent().filter(m => m.type === 'archive-search');
        const spot = (f = {}) => ({ main: true, name: null, at: iso(-900), text: 'Der Rahmen hält die Cockpits.', ...f });
        const thit = (id, f = {}) => ({ sessionId: id, title: 'Treffer ' + id.slice(-2), cwd: 'C:\\Projekte\\Alpha', newest: iso(-900), events: 2,
          agentEvents: 0, agentNames: [], agentCount: 0, spots: [spot()], ...f });
        const reply = (list, f = {}) => {
          const req = searches().slice(-1)[0];
          host('central-talks', { query: req.query, from: req.from ?? null, to: req.to ?? null, cursor: req.cursor ?? null, total: list.length, next: null,
            error: null, partial: false, hits: list, ...f });
        };
        const A1 = G(1), A2 = G(2), A3 = G(3), ARCH = 'a7f1c2d3-0000-4abc-9def-000000000101';
        const rows3 = () => [
          row(A1, { source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Rahmen der Zentrale' }),
          row(A2, { title: 'Kontrast prüfen', cwd: 'D:\\Beta' }),
          row(A3, { title: 'Doku' }),
        ];
        const begin = () => { open(); config(); state(rows3()); archive(); };
        const fund = () => one(view(), 'wb-hitspots') ?? null;
        const minimize = () => { win.fire('blur'); document.visibilityState = 'hidden'; document.fire('visibilitychange', {}); };
        const restore = () => { document.visibilityState = 'visible'; document.fire('visibilitychange', {}); win.fire('focus'); };

        """;

    [Fact]   // 350 ms nach dem letzten Zeichen genau eine Anfrage; Leerraum am Ende ändert nichts
    public void Fuenf_Zeichen_schnell_genau_eine_Suche_nach_350_ms() => Check("""
        begin();
        eq([tzone.hidden, TALKS_DELAY_MS], [true, 350], 'ohne Suchtext keine Gruppe; Verzögerung 350 ms');
        for (const v of ['R', 'Ra', 'Rah', 'Rahm', 'Rahme']) { typeHead(v); advance(100); }
        eq(searches().length, 0, 'während des Tippens keine Anfrage');
        advance(249);
        eq(searches().length, 0, 'vor Ablauf der Ruhe nichts');
        advance(1);
        eq(searches(), [{ type: 'archive-search', query: 'Rahme', from: null, to: null, cursor: null }], 'genau eine nach 350 ms Ruhe, Zeitraum „Alle“ ohne Grenzen');
        eq([tzone.hidden, tcount.textContent], [false, 'Sucht …'], 'Gruppe mit „Sucht …“ (ohne Drehen)');
        advance(5000);
        eq(searches().length, 1, 'keine weitere ohne Eingabe');
        typeHead('Rahme  ');
        advance(400);
        eq(searches().length, 1, 'Leerraum am Ende ändert die Suche nicht');
        typeHead('');
        eq(tzone.hidden, true, 'leerer Suchtext: Gruppe weg');
        onlyAllowed();
        """);

    [Fact]   // 5.6: Antworten zu einem älteren Suchtext verwirft die Seite
    public void Antwort_zu_altem_Suchtext_verworfen() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        const old = searches()[0];
        typeHead('Kontrast');
        advance(350);
        host('central-talks', { query: old.query, from: null, to: null, cursor: null, total: 1, next: null, error: null, partial: false, hits: [thit(A1)] });
        eq([hits().length, tcount.textContent], [0, 'Sucht …'], 'Antwort zu „Rahmen“ verworfen');
        host('central-talks', { query: 'Kontrast', from: '2026-10-21', to: '2026-10-21', cursor: null, total: 1, next: null, error: null, partial: false, hits: [thit(A1)] });
        eq(hits().length, 0, 'anderer Zeitraum im Echo: verworfen');
        host('central-talks', { query: 'Kontrast', from: null, to: null, cursor: '20', total: 1, next: null, error: null, partial: false, hits: [thit(A1)] });
        eq(hits().length, 0, 'anderer Cursor im Echo: verworfen');
        reply([thit(A2)]);
        eq([hits().map(h => h.dataset.session), tcount.textContent], [[A2], '1 Treffer'], 'die passende Antwort zählt');
        reply([thit(A3)]);
        eq(hits().map(h => h.dataset.session), [A2], 'eine zweite Antwort derselben Anfrage ändert nichts');
        """);

    [Fact]   // nur bei aktiver Zentrale; die unbeantwortete Suche einmal beim nächsten Aktivieren
    public void Nicht_aktiv_keine_Suche_und_einmal_nachgeholt() => Check("""
        begin();
        win.fire('blur');
        typeHead('Rahmen');
        advance(400);
        eq([searches().length, tcount.textContent], [0, 'Sucht …'], 'nicht aktiv: keine Anfrage, die Eingabe wartet sichtbar');
        win.fire('focus');
        eq(searches().length, 1, 'beim nächsten Aktivieren genau einmal nachgeholt');
        win.fire('blur');
        win.fire('focus');
        eq(searches().length, 1, 'noch unterwegs (nur inaktiv): kein zweites Mal');
        reply([thit(A1)]);
        win.fire('blur');
        win.fire('focus');
        eq(searches().length, 1, 'beantwortet: nie beim Wiederaktivieren');
        typeHead('Kontrast');
        win.fire('blur');
        advance(400);
        eq(searches().length, 1, 'vor Ablauf der 350 ms inaktiv geworden: keine Anfrage');
        win.fire('focus');
        eq([searches().length, searches()[1].query], [2, 'Kontrast'], 'einmal nachgeholt');
        minimize();
        restore();
        eq([searches().length, searches()[2].query], [3, 'Kontrast'], 'minimiert bricht der Host ab: die offene Suche einmal nachgeholt');
        reply([]);
        minimize();
        restore();
        eq(searches().length, 3, 'ohne ausstehende Suche: nichts beim Wiederherstellen');
        typeHead('Doku Rahmen');
        advance(350);
        minimize();
        reply([thit(A3)]);
        restore();
        eq([searches().length, hits().map(h => h.dataset.session)], [4, [A3]], 'kam die Antwort noch an, wird nichts nachgeholt');
        onlyAllowed();
        """);

    [Fact]   // Zeitraum der Kopfzeile wirkt; ein Wechsel mit Suchtext sucht neu, sofort
    public void Zeitraumwechsel_mit_Suchtext_sucht_neu() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1), thit(A2)]);
        eq(tcount.textContent, '2 Treffer', 'Zahl ohne Zeitraum');
        byId('central-period').children.find(b => b.dataset.value === '30d').fire('click', {});
        eq(searches().slice(-1)[0], { type: 'archive-search', query: 'Rahmen', from: '2026-09-22', to: '2026-10-21', cursor: null }, 'neuer Zeitraum: sofort neu gesucht');
        reply([thit(A1)]);
        eq(tcount.textContent, '1 Treffer in 30 Tagen', 'Zahl mit Zeitraum');
        byId('central-period').children.find(b => b.dataset.value === 'today').fire('click', {});
        reply([thit(A1)]);
        eq([searches().slice(-1)[0].from, tcount.textContent], ['2026-10-21', '1 Treffer heute'], 'heute');
        typeHead('');
        const n = searches().length;
        byId('central-period').children.find(b => b.dataset.value === 'all').fire('click', {});
        eq(searches().length, n, 'ohne Suchtext sucht ein Zeitraumwechsel nicht');
        """);

    [Fact]   // 5.5: während „Sucht …“ bleiben die vorigen Treffer gedimmt stehen (kein Flackern, kein Drehen)
    public void Gedimmte_alte_Treffer_waehrend_Sucht() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1), thit(A2)]);
        const first = hitEl(A1);
        eq(tlist.className.split(' ').includes('wb-hits__list--busy'), false, 'fertig: nicht gedimmt');
        typeHead('Rahmen Kon');
        eq([tcount.textContent, tlist.className.split(' ').includes('wb-hits__list--busy'), hits().length, hitEl(A1) === first, tlist.getAttribute('aria-busy')],
          ['Sucht …', true, 2, true, 'true'], 'alte Treffer bleiben gedimmt stehen, dieselben Knoten');
        eq(hits().map(h => h.getAttribute('aria-disabled')), ['true', 'true'], 'gedimmte Treffer sind als inaktiv gekennzeichnet (UX-K2)');
        advance(350);
        reply([thit(A2)]);
        eq([tcount.textContent, tlist.className.split(' ').includes('wb-hits__list--busy'), hits().map(h => h.dataset.session), tlist.getAttribute('aria-busy'),
            hitEl(A2).getAttribute('aria-disabled')], ['1 Treffer', false, [A2], null, null], 'neue Antwort ersetzt');
        """);

    [Fact]   // 10: ↑ ↓ Pos1 Ende bewegen nur den Fokus (wählen nicht, kein central-select, kein central-front)
    public void Pfeile_bewegen_nur_den_Fokus() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1), thit(A2), thit(A3)]);
        eq([tlist.getAttribute('role'), tlist.getAttribute('aria-label'), hits().map(h => h.getAttribute('tabindex'))],
          ['listbox', 'Treffer in Gesprächen', ['0', '-1', '-1']], 'listbox mit rollendem tabindex');
        const selects = count('central-select');
        const fronts = count('central-front');
        hitEl(A1).focus();
        press(hitEl(A1), 'ArrowDown');
        eq([document.activeElement === hitEl(A2), hitEl(A2).getAttribute('tabindex'), hitEl(A1).getAttribute('tabindex')], [true, '0', '-1'], '↓ bewegt den Fokus');
        press(hitEl(A2), 'End');
        eq(document.activeElement === hitEl(A3), true, 'Ende');
        press(hitEl(A3), 'ArrowDown');
        eq(document.activeElement === hitEl(A3), true, 'am Ende bleibt der Fokus');
        press(hitEl(A3), 'Home');
        eq(document.activeElement === hitEl(A1), true, 'Pos1');
        press(hitEl(A1), 'ArrowUp');
        eq(document.activeElement === hitEl(A1), true, 'am Anfang bleibt der Fokus');
        eq([count('central-select') - selects, count('central-front') - fronts, hits().map(h => h.getAttribute('aria-selected')), view().dataset.view],
          [0, 0, ['false', 'false', 'false'], 'all'], 'nichts gewählt, die Detailseite bleibt');
        """);

    [Fact]   // Eingabe, Leertaste, Klick wählen: Bereich „Sitzungen“, central-select, nie central-front; Fokus bleibt
    public void Eingabe_Leertaste_Klick_waehlen_ohne_central_front() => Check("""
        begin();
        byId('central-tab-artifacts').fire('click', { detail: 1 });
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1, { events: 3 }), thit(A2), thit(A3)]);
        const fronts = count('central-front');
        hitEl(A1).focus();
        press(hitEl(A1), 'Enter');
        eq([last('central-select'), last('central-area'), count('central-front') - fronts, document.activeElement === hitEl(A1)],
          [{ type: 'central-select', scope: 'session', key: A1 }, { type: 'central-area', area: 'sessions' }, 0, true],
          'Eingabe: Sitzung gewählt, Bereich „Sitzungen“, kein Cockpit nach vorn (auch bei laufender Sitzung), Fokus bleibt');
        eq([hitEl(A1).getAttribute('aria-selected'), view().dataset.view, view().dataset.key, rowEl('s:' + A1).getAttribute('aria-selected'), search.value],
          ['true', 'session', 's:' + A1, 'true', 'Rahmen'], 'Treffer und Zeile markiert, Seite der Sitzung, der Suchtext bleibt');
        const selects = count('central-select');
        press(hitEl(A1), 'Enter', { repeat: true });
        eq(count('central-select'), selects, 'gehaltene Eingabe wirkt einmal');
        press(hitEl(A2), ' ');
        eq([last('central-select').key, hitEl(A2).getAttribute('aria-selected'), hitEl(A1).getAttribute('aria-selected')], [A2, 'true', 'false'], 'Leertaste');
        pointerClick(hitEl(A3), 1);
        pointerClick(hitEl(A3), 2);
        eq([last('central-select').key, view().dataset.key, count('central-front') - fronts, document.activeElement === hitEl(A3)], [A3, 's:' + A3, 0, true],
          'Klick (auch doppelt) wählt nur');
        onlyAllowed();
        """);

    [Fact]   // 10: Esc im Treffer legt den Fokus ins Suchfeld der Kopfzeile
    public void Esc_im_Treffer_geht_ins_Suchfeld() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1)]);
        hitEl(A1).focus();
        press(hitEl(A1), 'Escape');
        eq([document.activeElement === search, search.value], [true, 'Rahmen'], 'Fokus im Suchfeld, Text bleibt');
        """);

    [Fact]   // „20 weitere Treffer zeigen“ mit cursor „20“, „40“ …, nur solange next ≠ null; Fokus auf den ersten neuen Treffer
    public void Zwanzig_weitere_zeigen_mit_Cursor() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        const page = (from, n) => Array.from({ length: n }, (_, i) => thit(`0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c${String(from + i).padStart(4, '0')}`));
        reply(page(0, 20), { total: 45, next: 20 });
        eq([hits().length, text(moreEl(), 'wb-hit__morel'), moreEl().getAttribute('role'), moreEl().dataset.session, tcount.textContent],
          [20, '20 weitere Treffer zeigen', 'option', undefined, '45 Treffer'], 'zwanzig, dann „20 weitere Treffer zeigen“ als letzte Zeile der Liste');
        moreEl().fire('click', { detail: 1 });
        eq(searches().slice(-1)[0], { type: 'archive-search', query: 'Rahmen', from: null, to: null, cursor: '20' }, 'Cursor „20“');
        eq(hits().length, 20, 'bis zur Antwort bleiben die zwanzig');
        reply(page(20, 20), { total: 45, next: 40 });
        eq([hits().length, text(moreEl(), 'wb-hit__morel')], [40, '5 weitere Treffer zeigen'], 'angehängt; am Ende der Rest');
        moreEl().focus();
        press(moreEl(), 'Enter');
        press(moreEl(), 'Enter', { repeat: true });
        eq([searches().length, searches().slice(-1)[0].cursor], [3, '40'], 'Eingabe, gehalten einmal');
        reply(page(40, 5), { total: 45, next: null });
        eq([hits().length, moreEl(), document.activeElement === hits()[40]], [45, null, true], 'ohne next keine Zeile mehr; der Fokus nimmt der erste neue Treffer');
        typeHead('Rahmen Kontrast');
        advance(350);
        reply(page(0, 20), { total: 30, next: 20, cursor: '20' });
        eq([tcount.textContent, tlist.className.split(' ').includes('wb-hits__list--busy'), hits().length], ['Sucht …', true, 45],
          'eine Folgeseite zu einer neuen Suche wird verworfen (die alten Treffer bleiben gedimmt)');
        """);

    [Fact]   // Platzhalter und Name des Suchfelds nach central-archive
    public void Platzhalter_und_Name_des_Suchfelds_nach_central_archive() => Check("""
        open();
        config();
        state(rows3());
        const labels = () => [search.getAttribute('placeholder'), search.getAttribute('aria-label')];
        archive();
        eq(labels(), ['Titel, Ordner und Gespräche durchsuchen', 'In Titeln, Ordnern und Gesprächen suchen'], 'lesbares Archiv');
        archive({ enabled: false, readable: 1 });
        eq(labels(), ['Titel, Ordner und Gespräche durchsuchen', 'In Titeln, Ordnern und Gesprächen suchen'], 'Übernahme aus: weiter lesbar');
        archive({ enabled: true, readable: 0, places: 1 });
        eq(labels(), ['Titel oder Ordner suchen', 'In Titeln und Ordnern suchen'], 'kein lesbarer Ort: wie bisher');
        """);

    [Fact]   // 5.5: kein lesbarer Ort – „Volltext braucht das Agenten-Archiv.“ mit „Einstellungen öffnen“ (open-config), keine Anfrage
    public void Ohne_lesbares_Archiv_Hinweis_mit_Einstellungen_oeffnen() => Check("""
        open();
        config();
        state(rows3());
        archive({ enabled: false, readable: 0, places: 0 });
        typeHead('Rahmen');
        advance(400);
        eq([searches().length, tzone.hidden, tcount.textContent, tlist.hidden], [0, false, '', true], 'keine Anfrage, nur der Hinweis');
        eq([text(tnotes, 'wb-hits__notetitle'), noteTexts(), text(tnotes, 'wb-icon')],
          [null, ['Das Archiv ist ausgeschaltet – die Zentrale sucht nur in Titeln und Ordnern.'], ''],
          'ausgeschaltet: Satz mit Symbol E946');
        archive({ enabled: true, readable: 0, places: 0, room: null });
        eq([text(tnotes, 'wb-hits__notetitle'), noteTexts()],
          ['Volltext braucht das Agenten-Archiv.', ['Ohne Archiv sucht die Zentrale nur in Titeln und Ordnern.']], 'anderer Grund');
        archive({ enabled: false, readable: 0, places: 0, room: null });
        noteBtn('open-config').fire('click', { detail: 1 });
        press(noteBtn('open-config'), 'Enter', { repeat: true });
        eq([count('open-config'), last('open-config')], [1, { type: 'open-config' }], '„Einstellungen öffnen“ schickt open-config, gehalten einmal');
        archive();
        eq(searches().length, 1, 'wird ein Ort lesbar, sucht die Seite die offene Eingabe einmal');
        onlyAllowed();
        """);

    [Fact]   // zu wenig Platz – Satz mit Warnsymbol, kein Knopf
    public void Satz_bei_room_ohne_Knopf() => Check("""
        open();
        config();
        state(rows3());
        archive({ readable: 0, places: 0, room: { drive: 'C:', freeBytes: 1, neededBytes: 2 } });
        typeHead('abc');
        advance(400);
        eq([searches().length, noteTexts(), text(tnotes, 'wb-icon'), noteBtn('open-config')],
          [0, ['Das Archiv ist nicht eingerichtet: zu wenig Platz auf C:. Anderen Ordner wählen: in einem Cockpit „Archiv“ › „Ablageorte …“.'], '', null],
          'Satz sichtbar, kein Knopf');
        eq(walk(tnotes, n => n.tagName === 'BUTTON').length, 0, 'überhaupt kein Knopf in der Notiz');
        archive({ readable: 0, places: 0, room: null });
        eq(noteTexts(), ['Ohne Archiv sucht die Zentrale nur in Titeln und Ordnern.'], 'Platz wieder da: allgemeiner Satz');
        onlyAllowed();
        """);

    [Fact]   // 5.5: Übernahme aus, Orte lesbar – es wird gesucht, am Ende der Satz
    public void Uebernahme_aus_Satz_am_Ende() => Check("""
        open();
        config();
        state(rows3());
        archive({ enabled: false, readable: 2, places: 2 });
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1)]);
        eq([searches().length, hits().length, noteTexts().slice(-1)[0]], [1, 1, 'Die Übernahme ins Archiv ist aus – neuere Sitzungen fehlen in dieser Suche.'],
          'gesucht, Satz am Ende der Gruppe');
        """);

    [Fact]   // 5.5, 10: Ansage „In Gesprächen: ‹n› Treffer.“ einmal je abgeschlossener Suche
    public void Ansage_einmal_je_Suche() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        eq(tlive.textContent, '', 'während der Suche keine Ansage');
        reply([thit(A1), thit(A2)]);
        advance(60);
        eq([tlive.textContent, tlive.getAttribute('role')], ['In Gesprächen: 2 Treffer.', 'status'], 'nach der Antwort');
        tlive.textContent = 'gehört';
        state(rows3());
        hitEl(A1).focus();
        press(hitEl(A1), 'ArrowDown');
        advance(60);
        eq(tlive.textContent, 'gehört', 'neuer Stand und Pfeile sagen nichts neu an');
        typeHead('Ra');
        advance(400);
        eq(tlive.textContent, 'gehört', 'zu kurz: kein Live-Bereich');
        typeHead('Doku');
        advance(350);
        reply([]);
        advance(60);
        eq(tlive.textContent, 'Kein Gespräch enthält „Doku“.', 'keine Treffer: der Satz');
        """);

    [Fact]   // 5.5: zu kurz – nur der Kopf und der Satz, keine Anfrage
    public void Kurz_ohne_Suche_mit_Satz() => Check("""
        begin();
        typeHead('Ra');
        advance(400);
        eq([searches().length, tzone.hidden, tcount.textContent, noteTexts(), tlist.hidden],
          [0, false, '', ['Ab 3 Zeichen je Wort sucht die Zentrale auch in Gesprächen.'], true], 'Satz statt Suche');
        typeHead('Rahmen ab');
        advance(400);
        eq(searches().length, 0, 'ein kurzes Wort genügt');
        typeHead('"Rahmen ab"');
        advance(350);
        eq(searches().map(s => s.query), ['"Rahmen ab"'], 'als Phrase ist es ein Begriff');
        """);

    [Fact]   // 5.5: Fehler und beschäftigt mit „Erneut versuchen“, teilweise mit Vermerk
    public void Fehler_beschaeftigt_teilweise_und_Erneut_versuchen() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([], { error: 'failed' });
        eq([noteTexts(), text(tnotes, 'wb-icon'), tcount.textContent, tlist.hidden],
          [['Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.'], '\uE7BA', '', true], 'Fehler');
        noteBtn('retry-talks').fire('click', { detail: 1 });
        eq([searches().length, searches()[1].cursor, tcount.textContent], [2, null, 'Sucht …'], '„Erneut versuchen“ sucht neu');
        reply([], { error: 'busy' });
        eq(noteTexts(), ['Das Archiv ist gerade beschäftigt – gleich noch einmal versuchen.'], 'beschäftigt');
        noteBtn('retry-talks').focus();
        press(noteBtn('retry-talks'), 'Enter');
        reply([thit(A1)], { partial: true });
        eq([hits().length, noteTexts()], [1, ['Ein Teil des Archivs ließ sich nicht lesen – Treffer oder Ausschnitte von dort können in dieser Suche fehlen.']], 'teilweise: Treffer mit Vermerk (Wortlaut R9-1)');
        advance(60);
        eq(tlive.textContent, 'In Gesprächen: 1 Treffer. Ein Teil des Archivs ließ sich nicht lesen – Treffer oder Ausschnitte von dort können in dieser Suche fehlen.', 'die Ansage hängt den Satz an');
        eq(document.activeElement === tzone || tzone.contains(document.activeElement) || document.activeElement === search, true,
          'der Fokus fällt nicht ins Nichts, wenn „Erneut versuchen“ verschwindet');
        """);

    [Fact]   // 5.5: keine Treffer – mit Zeitraum der Satz und „Zeitraum: Alle“
    public void Keine_Treffer_mit_Zeitraum_Alle() => Check("""
        open();
        config({ period: '7d' });
        state(rows3());
        archive();
        typeHead('Rahmen');
        advance(350);
        eq([searches()[0].from, searches()[0].to], ['2026-10-15', '2026-10-21'], 'Zeitraum der Kopfzeile');
        reply([]);
        eq([noteTexts(), tcount.textContent], [['Kein Gespräch enthält „Rahmen“ in 7 Tagen.'], '0 Treffer in 7 Tagen'], 'Satz mit Zeitraum');
        noteBtn('period-all').fire('click', { detail: 1 });
        eq([last('central-prefs').period, searches().slice(-1)[0].from, searches().length], ['all', null, 2], '„Zeitraum: Alle“ wählt wie die Kopfzeile und sucht neu');
        reply([]);
        eq([noteTexts(), noteBtn('period-all')], [['Kein Gespräch enthält „Rahmen“.'], null], 'ohne Zeitraum kein Textknopf');
        """);

    [Fact]   // 10: F6 – Suchfeld → Liste des Bands → Treffer (wenn da) → Detailseite
    public void F6_ueber_die_Gruppe() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1), thit(A2)]);
        search.focus();
        docKey('F6', 117);
        eq(items().includes(document.activeElement), true, 'Liste');
        docKey('F6', 117);
        eq(document.activeElement === hitEl(A1), true, 'Treffer (der Halt der Liste)');
        docKey('F6', 117);
        eq(document.activeElement === byId('central-detail'), true, 'Detailseite');
        docKey('F6', 117, { shiftKey: true });
        eq(document.activeElement === hitEl(A1), true, 'zurück zu den Treffern');
        // Fix-Runde 1 (Code-W1): aus der Gruppe in jedem Bereich – „Dateien“ (mit Ordner) und „Aufgaben“, vorwärts und rückwärts.
        rowEl('p:c:\\projekte\\alpha').fire('click', { detail: 1 });
        byId('central-tab-files').fire('click', { detail: 1 });
        host('central-files', { state: 'ready' });
        hitEl(A1).focus();
        docKey('F6', 117);
        eq(document.activeElement === byId('central-files-search'), true, 'Dateien: aus den Treffern ins Suchfeld „Dateien“');
        hitEl(A1).focus();
        docKey('F6', 117, { shiftKey: true });
        eq(items().includes(document.activeElement), true, 'Dateien: aus den Treffern zurück in die Liste');
        byId('central-tab-tasks').fire('click', { detail: 1 });
        hitEl(A1).focus();
        docKey('F6', 117);
        eq(document.activeElement === byId('central-tasks-search'), true, 'Aufgaben: aus den Treffern ins Suchfeld „Aufgaben“');
        hitEl(A1).focus();
        docKey('F6', 117, { shiftKey: true });
        eq(items().includes(document.activeElement), true, 'Aufgaben: aus den Treffern zurück in die Liste');
        byId('central-tab-sessions').fire('click', { detail: 1 });
        typeHead('');
        search.focus();
        docKey('F6', 117);
        docKey('F6', 117);
        eq(document.activeElement === byId('central-detail'), true, 'ohne Gruppe übersprungen');
        """);

    [Fact]   // die Vorgabe „30 Tage“ der Ansicht gilt auch für die Gruppe, ohne Wechsel in der Kopfzeile
    public void Zeitraum_der_Vorgabe_gilt_fuer_die_Gruppe() => Check("""
        open();
        state(rows3());
        archive();
        typeHead('Rahmen');
        advance(350);
        eq([searches()[0].from, searches()[0].to], ['2026-09-22', '2026-10-21'], 'vor dem ersten config: die Vorgabe der Ansicht (30 Tage)');
        reply([]);
        eq([tcount.textContent, noteTexts(), noteBtn('period-all') !== null], ['0 Treffer in 30 Tagen', ['Kein Gespräch enthält „Rahmen“ in 30 Tagen.'], true],
          'Kopf und Satz nennen den Zeitraum, „Zeitraum: Alle“ ist da');
        config({ period: '30d' });
        typeHead('Rahmen Glas');
        advance(350);
        eq(searches().slice(-1)[0].from, '2026-09-22', 'config mit demselben Zeitraum (keine Änderung der Ansicht): die Gruppe bleibt bei 30 Tagen');
        """);

    [Fact]   // ein kurzes zweites Wort lässt die vorigen Treffer gedimmt und inaktiv stehen – kein Springen beim Tippen
    public void Kurzes_Wort_laesst_die_vorigen_Treffer_gedimmt_stehen() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1), thit(A2)]);
        const first = hitEl(A1);
        typeHead('Rahmen G');
        advance(400);
        eq([hits().length, hitEl(A1) === first, tlist.className.split(' ').includes('wb-hits__list--busy'), hits().map(h => h.getAttribute('aria-disabled')),
            tcount.textContent, noteTexts(), searches().length],
          [2, true, true, ['true', 'true'], '', ['Ab 3 Zeichen je Wort sucht die Zentrale auch in Gesprächen.'], 1],
          'kurz: die vorigen Treffer bleiben gedimmt und inaktiv stehen, der Kopf ist leer, der Satz darunter, keine Anfrage');
        const selects = count('central-select');
        pointerClick(hitEl(A1), 1);
        press(hitEl(A1), 'Enter');
        eq([count('central-select'), hitEl(A1).getAttribute('aria-selected')], [selects, 'false'], 'ein gedimmter Treffer wählt nicht');
        typeHead('Rahmen Gla');
        eq([hits().length, tcount.textContent], [2, 'Sucht …'], 'ab drei Zeichen wieder „Sucht …“ – dieselben Treffer');
        advance(350);
        reply([thit(A1)]);
        eq([hits().map(h => [h.dataset.session, h.getAttribute('aria-disabled')]), noteTexts()], [[[A1, null]], []], 'die Antwort ersetzt');
        """);

    [Fact]   // scheitert eine Folgeseite, bleiben Treffer und „weitere“; Fehler darunter, Fokus bleibt
    public void Fehler_beim_Nachladen_behaelt_die_Treffer() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        const page = (from, n) => Array.from({ length: n }, (_, i) => thit(`0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c${String(from + i).padStart(4, '0')}`));
        reply(page(0, 20), { total: 45, next: 20 });
        moreEl().focus();
        press(moreEl(), 'Enter');
        reply([], { error: 'failed', total: 0 });
        eq([hits().length, moreEl() !== null, document.activeElement === moreEl(), noteTexts(), noteBtn('retry-talks') !== null, tcount.textContent],
          [20, true, true, ['Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.'], true, '45 Treffer'],
          'die zwanzig und „weitere“ bleiben, der Fehler mit „Erneut versuchen“ darunter, der Fokus bleibt auf „weitere“');
        advance(60);
        eq(tlive.textContent, 'Die Suche im Archiv ist gescheitert. Einzelheiten stehen im Protokoll der Zentrale.', 'angesagt');
        noteBtn('retry-talks').fire('click', { detail: 1 });
        eq(searches().slice(-1)[0], { type: 'archive-search', query: 'Rahmen', from: null, to: null, cursor: '20' }, '„Erneut versuchen“ wiederholt nur die Seite');
        reply([], { error: 'busy', total: 0 });
        eq([hits().length, noteTexts()], [20, ['Das Archiv ist gerade beschäftigt – gleich noch einmal versuchen.']], 'beschäftigt ebenso');
        press(moreEl(), 'Enter');
        eq(searches().slice(-1)[0].cursor, '20', '„weitere“ wiederholt die Seite auch');
        reply(page(20, 20), { total: 45, next: 40 });
        eq([hits().length, noteTexts()], [40, []], 'geladen: der Satz geht');
        """);

    [Fact]   // wird das Archiv unlesbar, bleiben die Treffer; der Fokus fällt nie auf body
    public void Archiv_unlesbar_und_Fehler_lassen_den_Fokus_in_der_Gruppe() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A1), thit(A2)]);
        hitEl(A2).focus();
        archive({ enabled: true, readable: 0, places: 1 });
        eq([hits().length, document.activeElement === hitEl(A2), noteTexts().length, noteBtn('open-config') !== null],
          [2, true, 1, true], 'unlesbar mitten in der Suche: Treffer bleiben, Satz mit „Einstellungen öffnen“ darunter, Fokus bleibt');
        pointerClick(hitEl(A2), 1);
        eq(last('central-select').key, A2, 'die gezeigten Treffer bleiben wählbar (ihr Ergebnis gilt)');
        archive();
        hitEl(A1).focus();
        byId('central-period').children.find(b => b.dataset.value === '7d').fire('click', {});
        hitEl(A1).focus();
        reply([], { error: 'failed' });
        eq([hits().length, document.activeElement === noteBtn('retry-talks')], [0, true], 'die Zeile mit dem Fokus ging: der Fokus nimmt „Erneut versuchen“ (nie body)');
        noteBtn('retry-talks').focus();
        typeHead('Ra');
        eq(document.activeElement === search, true, 'ohne Knopf und Treffer: ins Suchfeld der Kopfzeile');
        """);

    [Fact]   // leere Liste neben Treffern – „Kein Titel und kein Ordner passt …“, Hinweis rechts, Gruppe bis 70 %
    public void Leere_Liste_neben_Treffern_in_Gespraechen() => Check("""
        begin();
        typeHead('Rahmen Glas');
        const emptyTitle = () => { const e = one(listEl, 'wb-list-empty'); return e ? walk(e, n => n.tagName === 'B').map(n => n.textContent)[0] ?? null : null; };
        const detailEmpty = () => { const e = one(view(), 'wb-empty-text'); return e ? e.children.map(n => n.textContent) : null; };
        eq([emptyTitle(), detailEmpty()], ['Kein Titel und kein Ordner passt zu „Rahmen Glas“.', ['Kein Titel und kein Ordner passt zu „Rahmen Glas“.', 'Suche leeren']],
          'mit lesbarem Archiv: der Satz nennt, worin gesucht wurde');
        eq(byId('central-band').getAttribute('data-list-empty'), 'true', 'die Liste zeigt nur ihren leeren Zustand: Kennzeichen am Band');
        advance(350);
        reply([thit(A1)]);
        eq(detailEmpty(), ['Kein Titel und kein Ordner passt zu „Rahmen Glas“.', 'Treffer in Gesprächen stehen links unter der Liste.', 'Suche leeren'],
          'solange die Gruppe Treffer zeigt: der Hinweis rechts');
        typeHead('Rahmen G');
        eq(detailEmpty(), ['Kein Titel und kein Ordner passt zu „Rahmen G“.', 'Suche leeren'],
          'gedimmte (veraltete) Treffer: kein Hinweis auf sie (UX-N2 von Task 9)');
        typeHead('Rahmen Glas');
        advance(350);
        reply([thit(A1)]);
        eq(detailEmpty().length, 3, 'wieder ungedimmt: der Hinweis kehrt zurück');
        archive({ enabled: false, readable: 0, places: 0 });
        eq([emptyTitle(), detailEmpty()], ['Keine Sitzung passt zu „Rahmen Glas“.', ['Keine Sitzung passt zu „Rahmen Glas“.', 'Suche leeren']], 'ohne lesbares Archiv wie bisher');
        typeHead('');
        eq(byId('central-band').getAttribute('data-list-empty'), null, 'mit Zeilen kein Kennzeichen');
        """);

    [Fact]   // ein Treffer leert den Suchtext nie; die Seite zeigt die Sitzung auch bei verborgener Zeile
    public void Treffer_mit_verborgener_Zeile_behaelt_Suchtext_und_zeigt_Fundstellen() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A2, { title: 'Kontrast prüfen', cwd: 'D:\\Beta' })]);
        eq(rowEl('s:' + A2), null, 'die Zeile ist durch den Suchtext verborgen');
        pointerClick(hitEl(A2), 1);
        eq([search.value, view().dataset.view, view().dataset.key, items().filter(n => n.getAttribute('aria-selected') === 'true').length,
            hitEl(A2).getAttribute('aria-selected'), fund() !== null, last('central-select')],
          ['Rahmen', 'session', 's:' + A2, 0, 'true', true, { type: 'central-select', scope: 'session', key: A2 }],
          'Suchtext bleibt, links nichts markiert, Treffer markiert, Seite der Sitzung mit Fundstellen');
        onlyAllowed();
        """);

    [Fact]   // der Knopf nur mit lesbarem Archiv und mindestens einer Fundstelle mit Schlüssel
    public void Fundstellen_Knopf_nur_mit_lesbarem_Archiv_und_Schluessel() => Check("""
        begin();
        const openBtn = () => fund() ? walk(fund(), n => n.tagName === 'BUTTON' && n.dataset.act === 'archive-open')[0] ?? null : null;
        typeHead('Rahmen');
        advance(350);
        reply([thit(A3, { spots: [spot({ key: 's3/main' })] }), thit(A2, { spots: [spot()] })]);
        pointerClick(hitEl(A3), 1);
        const b = openBtn();
        eq([b !== null, b && text(b, 'wb-btn__label'), b && walk(b, n => n.className.split(' ').includes('wb-icon'))[0].textContent, b && b.getAttribute('type')],
          [true, 'Im Archiv öffnen', '', 'button'], 'Knopf mit Wort und Symbol E8F1');
        eq(byClass(fund(), 'wb-hint').slice(-1)[0].textContent, 'Ausschnitte aus dem Agenten-Archiv.', 'der Quellsatz bleibt, der Knopf steht danach');
        pointerClick(hitEl(A2), 1);
        eq([fund() !== null, openBtn()], [true, null], 'keine fundstelle mit Schlüssel: kein Knopf');
        pointerClick(hitEl(A3), 1);
        eq(openBtn() !== null, true, 'wieder da');
        archive({ readable: 0 });
        eq(openBtn(), null, 'ohne lesbaren Ort kein Knopf');
        archive({ readable: 1 });
        eq(openBtn() !== null, true, 'mit lesbarem Ort wieder');
        onlyAllowed();
        """);

    [Fact]   // Schlüssel der ersten Fundstelle mit Schlüssel und der Suchtext der Seite
    public void Im_Archiv_oeffnen_sendet_archive_agent_mit_Schluessel_der_ersten_Fundstelle_und_Suchtext() => Check("""
        begin();
        const openBtn = () => walk(fund(), n => n.tagName === 'BUTTON' && n.dataset.act === 'archive-open')[0];
        typeHead('Rahmen');
        advance(350);
        reply([thit(A3, { spots: [spot(), spot({ main: false, name: 'P', key: 's3/p' }), spot({ main: false, name: 'Q', key: 's3/q' })] })]);
        pointerClick(hitEl(A3), 1);
        const before = sent().length;
        pointerClick(openBtn(), 1);
        eq(sent().slice(before), [{ type: 'archive-agent', key: 's3/p', query: 'Rahmen' }], 'zweite Fundstelle ist die erste mit Schlüssel');
        onlyAllowed();
        """);

    [Fact]   // gehaltene Eingabe wirkt einmal
    public void Gehaltene_Eingabe_sendet_einmal() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(A3, { spots: [spot({ key: 's3/main' })] })]);
        pointerClick(hitEl(A3), 1);
        const btn = walk(fund(), n => n.tagName === 'BUTTON' && n.dataset.act === 'archive-open')[0];
        const before = sent().length;
        press(btn, 'Enter');
        press(btn, 'Enter', { repeat: true });
        press(btn, 'Enter', { repeat: true });
        eq(sent().slice(before).map(m => m.type), ['archive-agent'], 'genau eine Nachricht trotz Wiederholungen');
        btn.fire('click', { type: 'click', detail: 1 });
        btn.fire('click', { type: 'click', detail: 2 });
        eq(sent().slice(before).map(m => m.type), ['archive-agent', 'archive-agent'], 'ein Doppelklick wirkt einmal (der zweite Klick zählt nicht)');
        onlyAllowed();
        """);

    [Fact]   // 5.4: Abschnitt unter den Aktionen, höchstens fünf Zeilen, „und ‹n› weitere Fundstellen“; weg bei anderer Suche oder Auswahl
    public void Fundstellen_unter_den_Aktionen_und_weg_bei_anderer_Suche_oder_Auswahl() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        const five = [spot(), spot({ main: false, name: 'Prüfer', at: iso(-86400), text: 'Prüfer: RAHMEN geprüft <b>fett</b>.' }),
          spot({ main: false, name: 'B' }), spot({ main: false, name: 'C' }), spot({ main: false, name: 'D' })];
        reply([thit(A3, { events: 9, agentEvents: 7, agentNames: ['Prüfer', 'B', 'C', 'D'], agentCount: 4, spots: five }), thit(A2)]);
        eq(fund(), null, 'vor der Wahl keine Fundstellen');
        pointerClick(hitEl(A3), 1);
        const sec = fund();
        const kids = view().children.map(n => n.className);
        const at = kids.indexOf('wb-slot wb-slot--spots');
        eq([kids[at - 2], kids[at - 1].split(' ')[0]], ['wb-actions', 'wb-hint'], 'direkt unter den Aktionen (und ihrem Hinweis)');
        eq([sec.tagName, sec.getAttribute('aria-labelledby'), byId('central-h-spots').tagName, text(sec, 'wb-h2__text'), text(sec, 'wb-count')],
          ['SECTION', 'central-h-spots', 'H2', 'Fundstellen zu „Rahmen“', '9'], 'section mit Überschrift und Zähler');
        const rowsOf = () => byClass(fund(), 'wb-hitspots__row');
        eq(rowsOf().map(r => [text(r, 'wb-hitspots__name'), text(r, 'wb-hitspots__at')]),
          [['Hauptsitzung', '11:45'], ['Agent „Prüfer“', 'gestern 12:00'], ['Agent „B“', '11:45'], ['Agent „C“', '11:45'], ['Agent „D“', '11:45']], 'höchstens fünf, wer und wann');
        eq([walk(rowsOf()[1], n => n.tagName === 'MARK').map(m => m.textContent), text(rowsOf()[1], 'wb-hitspots__text'), walk(sec, n => n.tagName === 'B').length],
          [['RAHMEN'], 'Prüfer: RAHMEN geprüft <b>fett</b>.', 0], 'markiert als Text, nie HTML');
        eq(byClass(sec, 'wb-hint').map(n => n.textContent), ['und 4 weitere Fundstellen', 'Ausschnitte aus dem Agenten-Archiv.'], 'Rest und Quelle');
        eq(one(sec, 'wb-hitspots__list').tagName, 'UL', 'Einträge als Liste');
        state(rows3());
        eq(fund() === sec, true, 'ein neuer Stand lässt den Abschnitt stehen');
        typeHead('Rahmen der');
        eq([fund(), view().dataset.key], [null, 's:' + A3], 'anderer Suchtext: weg, die Sitzung bleibt gewählt');
        typeHead('Rahmen');
        advance(350);
        reply([thit(A3, { spots: five })]);
        eq(fund(), null, 'dieselbe Suche wieder: erst ein neuer Treffer zeigt Fundstellen');
        pointerClick(hitEl(A3), 1);
        eq(fund() !== null, true, 'wieder gewählt');
        rowEl('s:' + A1).fire('click', { detail: 1 });
        eq([fund(), view().dataset.key, hitEl(A3).getAttribute('aria-selected')], [null, 's:' + A1, 'false'], 'links etwas anderes gewählt: weg, Treffer nicht mehr markiert');
        pointerClick(hitEl(A3), 1);
        typeHead('');
        eq([fund(), tzone.hidden], [null, true], 'Suche geleert: weg');
        """);

    [Fact]   // eine Sitzung nur im Archiv – Seite aus dem Treffer; „Fortsetzen“ schickt central-resume
    public void Sitzung_nur_im_Archiv_Seite_aus_dem_Treffer() => Check("""
        begin();
        typeHead('Rahmen');
        advance(350);
        reply([thit(ARCH, { title: 'Mockup der Startseite', newest: '2026-09-01T08:00:00Z' })]);
        pointerClick(hitEl(ARCH), 1);
        const chips = walk(view(), n => n.className.split(' ').includes('wb-chip__text')).map(n => n.textContent);
        eq([view().dataset.view, view().dataset.key, text(view(), 'wb-d__title'), chips, text(one(view(), 'wb-d__badge'), 'wb-icon')],
          ['session', 's:' + ARCH, 'Mockup der Startseite', ['Früher, zuletzt aktiv Di 01.09.2026, 10:00', 'aus dem Archiv'], '\uEA3A'],
          'Kopf mit „früher“ und Chips „Früher, zuletzt aktiv …“ und „aus dem Archiv“');
        eq(walk(view(), n => n.className.split(' ').includes('wb-chip')).map(c => text(c, 'wb-icon')).slice(1), ['\uE8F1'], 'Chip „aus dem Archiv“ mit E8F1');
        eq([walk(one(view(), 'wb-facts'), n => n.tagName === 'DT').map(n => n.textContent), walk(one(view(), 'wb-facts'), n => n.tagName === 'DD').map(n => n.textContent)],
          [['Ordner', 'Kennung', 'Quelle'], ['C:\\Projekte\\Alpha', ARCH, 'Agenten-Archiv']], 'Fakten Ordner, Kennung, Quelle');
        eq([walk(one(view(), 'wb-actions'), n => n.tagName === 'BUTTON').map(b => b.dataset.act), act('messages'), fund() !== null],
          [['resume', 'reveal', 'copy'], null, true], 'Aktionen einer früheren Sitzung, keine „Letzten Nachrichten“, Fundstellen');
        eq([items().filter(n => n.getAttribute('aria-selected') === 'true').length, hitEl(ARCH).getAttribute('aria-selected')], [0, 'true'], 'links nichts, Treffer markiert');
        act('resume').fire('click', { detail: 1 });
        eq([last('central-resume'), label(act('resume'))], [{ type: 'central-resume', sessionId: ARCH }, 'Startet …'], '„Fortsetzen“ schickt central-resume');
        act('reveal').fire('click', { detail: 1 });
        act('copy').fire('click', { detail: 1 });
        eq([last('central-reveal'), last('central-copy-id')], [{ type: 'central-reveal', cwd: 'C:\\Projekte\\Alpha' }, { type: 'central-copy-id', sessionId: ARCH }],
          'Explorer und Kennung wie bisher');
        typeHead('Rahmen der');
        eq([view().dataset.key, fund()], ['s:' + ARCH, null], 'anderer Suchtext: die Seite bleibt, die Fundstellen gehen');
        rowEl('all').fire('click', { detail: 1 });
        eq(view().dataset.view, 'all', 'andere Auswahl: die Seite aus dem Treffer ist weg');
        onlyAllowed();
        """);
}
