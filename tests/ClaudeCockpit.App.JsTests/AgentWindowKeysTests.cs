// AgentWindowKeysTests.cs – Tests für agent-window-keys.js (Tastenregeln des Agentenfensters)
// Zweck: windowKey (Taste × Lage → Aktion), isOpenFileRelease, nextView, nearest (räumliche Nachbarn), firstFullyVisible,
//        KEY_HELP. Reine Regeln ohne DOM; die Ereignisse sind nachgebaut.
//        vier Ansichten mit „Verlauf“, dort wie in „Nachrichten“.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentWindowKeysTests
{
    private const string Helpers = """
        function key(k, fields) {
          return { type: 'keydown', key: k, code: '', keyCode: 0, shiftKey: false, ctrlKey: false, altKey: false,
                   metaKey: false, repeat: false, isComposing: false, ...fields };
        }
        const ctrlTab = f => key('Tab', { keyCode: 9, ctrlKey: true, ...f });
        const altF4 = key('F4', { keyCode: 115, altKey: true });
        const ctx = f => ({ view: 'tiles', inInput: false, inDetail: false, overlay: null, ...f });
        const R = (left, top, right, bottom) => ({ left, top, right, bottom });
        const C = (k, l, t, r, b) => ({ key: k, rect: R(l, t, r, b) });
        """;

    private static void Check(string body) => JsModule.Load("agent-window-keys.js").Check(Helpers + "\n" + body);

    [Fact]
    public void Pfeile_nur_in_Kacheln_und_Liste() => Check("""
        eq(windowKey(key('ArrowLeft'), ctx()), 'left', 'Kacheln ←');
        eq(windowKey(key('ArrowRight'), ctx()), 'right', 'Kacheln →');
        eq(windowKey(key('ArrowUp'), ctx()), 'up', 'Kacheln ↑');
        eq(windowKey(key('ArrowDown'), ctx()), 'down', 'Kacheln ↓');
        eq(windowKey(key('ArrowLeft'), ctx({ view: 'list' })), null, 'Liste ←');
        eq(windowKey(key('ArrowRight'), ctx({ view: 'list' })), null, 'Liste →');
        eq(windowKey(key('ArrowDown'), ctx({ view: 'list' })), 'down', 'Liste ↓');
        eq(windowKey(key('ArrowUp'), ctx({ view: 'list' })), 'up', 'Liste ↑');
        eq(windowKey(key('ArrowDown'), ctx({ view: 'messages' })), null, 'Nachrichten ↓');
        eq(windowKey(key('ArrowDown', { shiftKey: true }), ctx()), null, 'Umschalt+↓');
        eq(windowKey(key('ArrowDown', { ctrlKey: true }), ctx()), null, 'Strg+↓');
        eq(windowKey(key('ArrowDown', { altKey: true }), ctx()), null, 'Alt+↓');
        eq(windowKey(key('ArrowDown', { repeat: true }), ctx()), 'down', 'Wiederholung ↓ wirkt');
        eq(windowKey(key('PageDown', { repeat: true }), ctx()), 'page-down', 'Wiederholung Bild↓ wirkt');
        eq(windowKey(key('PageUp'), ctx({ view: 'list' })), 'page-up', 'Bild↑ in der Liste');
        eq(windowKey(key('Home', { repeat: true }), ctx()), 'home', 'Pos1');
        eq(windowKey(key('End'), ctx({ view: 'list' })), 'end', 'Ende in der Liste');
        eq(windowKey(key('Home'), ctx({ view: 'messages' })), null, 'Pos1 in Nachrichten');
        """);

    [Fact]
    public void Enter_Leertaste_O_und_Fragezeichen() => Check("""
        eq(windowKey(key('Enter'), ctx()), 'enter', 'Enter');
        eq(windowKey(key(' '), ctx()), 'peek', 'Leertaste');
        eq(windowKey(key('o'), ctx()), 'open-file-arm', 'o');
        eq(windowKey(key('O', { shiftKey: true }), ctx()), 'open-file-arm', 'O');
        eq(windowKey(key('o', { ctrlKey: true }), ctx()), null, 'Strg+O');
        eq(windowKey(key('o', { altKey: true }), ctx()), null, 'Alt+O');
        eq(windowKey(key('o', { metaKey: true }), ctx()), null, 'Win+O');
        eq(windowKey(key('?', { shiftKey: true }), ctx()), 'help', '?');
        eq(windowKey(key('Escape'), ctx()), null, 'Esc ohne Einblendung schließt nie das Fenster');
        eq(windowKey(key('Tab', { keyCode: 9 }), ctx()), null, 'Tab bleibt Fokusfolge');
        eq(windowKey(key('Tab', { keyCode: 9, shiftKey: true }), ctx()), null, 'Umschalt+Tab');
        eq(windowKey(key('Enter'), ctx({ view: 'list' })), 'enter', 'Enter in der Liste');
        eq(windowKey(key('x'), ctx()), null, 'andere Buchstaben');
        eq(windowKey(key('o', { type: 'keyup' }), ctx()), null, 'keyup');
        eq(windowKey(key('Enter', { isComposing: true }), ctx()), null, 'IME');
        eq(windowKey(null, ctx()), null, 'kein Ereignis');
        """);

    [Fact]
    public void Wiederholung_von_Enter_wirkt_nicht() => Check("""
        eq(windowKey(key('Enter', { repeat: true }), ctx()), 'swallow', 'Enter');
        eq(windowKey(key(' ', { repeat: true }), ctx()), 'swallow', 'Leertaste');
        eq(windowKey(key('o', { repeat: true }), ctx()), null, 'o');
        eq(windowKey(key('O', { repeat: true, shiftKey: true }), ctx()), null, 'O');
        eq(windowKey(key('?', { repeat: true, shiftKey: true }), ctx()), null, '?');
        eq(windowKey(key('o', { repeat: true }), ctx({ inDetail: true })), null, 'o im Detail');
        """);

    [Fact]
    public void Wiederholung_in_Kacheln_wird_geschluckt() => Check("""
        for (const k of ['Enter', ' ']) {
          eq(windowKey(key(k, { repeat: true }), ctx({ view: 'tiles' })), 'swallow', `${k} tiles`);
          eq(windowKey(key(k, { repeat: true }), ctx({ view: 'list' })), 'swallow', `${k} list`);
          eq(windowKey(key(k, { repeat: true }), ctx({ view: 'messages' })), null, `${k} messages`);
          eq(windowKey(key(k, { repeat: true }), ctx({ inInput: true })), null, `${k} inInput`);
          eq(windowKey(key(k, { repeat: true }), ctx({ inDetail: true })), null, `${k} inDetail`);
          eq(windowKey(key(k, { repeat: true }), ctx({ overlay: 'peek' })), null, `${k} overlay`);
        }
        eq(windowKey(key('Enter'), ctx()), 'enter', 'erstes Drücken wirkt');
        """);

    [Fact]
    public void Eingabefeld_lässt_Buchstaben_durch() => Check("""
        const c = ctx({ inInput: true });
        eq(windowKey(key('o'), c), null, 'o');
        eq(windowKey(key('?', { shiftKey: true }), c), null, '?');
        eq(windowKey(key(' '), c), null, 'Leertaste');
        eq(windowKey(key('Enter'), c), null, 'Enter');
        eq(windowKey(key('ArrowDown'), c), null, '↓');
        eq(windowKey(key('Escape'), c), 'escape', 'Esc');
        eq(windowKey(ctrlTab(), c), 'next-view', 'Strg+Tab');
        eq(windowKey(altF4, c), 'close', 'Alt+F4');
        """);

    [Fact]
    public void Detail_nimmt_Esc_und_O() => Check("""
        const c = ctx({ inDetail: true });
        eq(windowKey(key('Escape'), c), 'escape', 'Esc');
        eq(windowKey(key('o'), c), 'open-file-arm', 'o');
        eq(windowKey(key('ArrowDown'), c), null, '↓');
        eq(windowKey(key('ArrowLeft'), c), null, '←');
        eq(windowKey(key('Enter'), c), null, 'Enter');
        eq(windowKey(key(' '), c), null, 'Leertaste');
        eq(windowKey(key('PageDown'), c), null, 'Bild↓');
        eq(windowKey(key('?', { shiftKey: true }), c), 'help', '?');
        eq(windowKey(key('?', { shiftKey: true, repeat: true }), c), null, '? gehalten');
        eq(windowKey(ctrlTab({ shiftKey: true }), c), 'prev-view', 'Strg+Umschalt+Tab');
        eq(windowKey(altF4, c), 'close', 'Alt+F4');
        """);

    [Fact]
    public void Detail_nimmt_Esc_O_und_Hilfe_in_jeder_Ansicht() => Check("""
        for (const view of ['tiles', 'list', 'messages', 'history']) {
          const c = ctx({ view, inDetail: true });
          eq(windowKey(key('Escape'), c), 'escape', `Esc ${view}`);
          eq(windowKey(key('o'), c), 'open-file-arm', `o ${view}`);
          eq(windowKey(key('O', { shiftKey: true }), c), 'open-file-arm', `O ${view}`);
          eq(windowKey(key('o', { repeat: true }), c), null, `o gehalten ${view}`);
          eq(windowKey(key('o', { ctrlKey: true }), c), null, `Strg+o ${view}`);
          eq(windowKey(key('?', { shiftKey: true }), c), 'help', `? ${view}`);
          eq(windowKey(key('Enter'), c), null, `Enter ${view}`);
          eq(windowKey(key(' '), c), null, `Leertaste ${view}`);
          const field = ctx({ view, inDetail: true, inInput: true });
          eq(windowKey(key('o'), field), null, `o im Feld ${view}`);
          eq(windowKey(key('?', { shiftKey: true }), field), null, `? im Feld ${view}`);
        }
        """);

    [Fact]
    public void Hilfe_und_Kurzblick_schließen_mit_Esc() => Check("""
        eq(windowKey(key('Escape'), ctx({ overlay: 'help' })), 'escape', 'Hilfe Esc');
        eq(windowKey(key('Escape'), ctx({ overlay: 'peek' })), 'escape', 'Kurzblick Esc');
        eq(windowKey(key(' '), ctx({ overlay: 'peek' })), 'peek', 'Leertaste schließt den Kurzblick');
        eq(windowKey(key(' '), ctx({ overlay: 'help' })), null, 'Leertaste in der Hilfe');
        eq(windowKey(key('ArrowDown'), ctx({ overlay: 'peek' })), null, '↓ bei Kurzblick');
        eq(windowKey(key('o'), ctx({ overlay: 'help' })), null, 'o bei Hilfe');
        eq(windowKey(key('Enter'), ctx({ overlay: 'help' })), null, 'Enter bei Hilfe');
        eq(windowKey(key('Escape'), ctx({ overlay: 'peek', inDetail: true })), 'escape', 'Esc vor Detail');
        eq(windowKey(ctrlTab(), ctx({ overlay: 'help' })), 'next-view', 'Strg+Tab');
        eq(windowKey(altF4, ctx({ overlay: 'help' })), 'close', 'Alt+F4');
        """);

    [Fact]
    public void Nachrichten_lassen_Enter_und_Leertaste_durch() => Check("""
        const c = ctx({ view: 'messages' });
        eq(windowKey(key('Enter'), c), null, 'Enter');
        eq(windowKey(key(' '), c), null, 'Leertaste');
        eq(windowKey(key('o'), c), null, 'o');
        eq(windowKey(key('PageDown'), c), null, 'Bild↓');
        eq(windowKey(key('Escape'), c), null, 'Esc ohne Einblendung (Filterfeld nimmt es selbst)');
        eq(windowKey(key('Escape'), ctx({ view: 'messages', overlay: 'help' })), 'escape', 'Esc bei Hilfe');
        eq(windowKey(key('?', { shiftKey: true }), c), 'help', '?');
        eq(windowKey(key('?', { shiftKey: true }), ctx({ view: 'messages', inInput: true })), null, '? im Eingabefeld');
        eq(windowKey(ctrlTab(), c), 'next-view', 'Strg+Tab');
        eq(windowKey(altF4, c), 'close', 'Alt+F4');
        """);

    [Fact]
    public void Alt_F4_immer_close() => Check("""
        for (const view of ['tiles', 'list', 'messages', 'history']) {
          eq(windowKey(altF4, ctx({ view })), 'close', view);
        }
        eq(windowKey(altF4, ctx({ inInput: true, inDetail: true, overlay: 'peek' })), 'close', 'alles zugleich');
        eq(windowKey(key('F4', { keyCode: 115 }), ctx()), null, 'F4 allein');
        """);

    [Fact]
    public void Strg_Tab_wechselt_die_Ansicht_immer() => Check("""
        eq(windowKey(ctrlTab(), ctx()), 'next-view', 'vor');
        eq(windowKey(ctrlTab({ shiftKey: true }), ctx()), 'prev-view', 'zurück');
        eq(windowKey(ctrlTab({ repeat: true }), ctx()), 'next-view', 'Wiederholung');
        eq(windowKey(ctrlTab({ altKey: true }), ctx()), null, 'Strg+Alt+Tab');
        eq(windowKey(ctrlTab({ metaKey: true }), ctx()), null, 'Strg+Win+Tab');
        eq(windowKey(ctrlTab(), ctx({ inDetail: true, overlay: 'peek', inInput: true, view: 'messages' })), 'next-view', 'überall');
        """);

    [Fact]
    public void Tab_bleibt_Fokusfolge() => Check("""
        for (const view of ['tiles', 'list', 'messages', 'history']) {
          eq(windowKey(key('Tab', { keyCode: 9 }), ctx({ view })), null, view);
        }
        eq(windowKey(key('Tab', { keyCode: 9 }), ctx({ inDetail: true })), null, 'Detail');
        eq(windowKey(key('Tab', { keyCode: 9 }), ctx({ overlay: 'help' })), null, 'Hilfe');
        """);

    [Fact]
    public void O_erst_beim_Loslassen() => Check("""
        eq(isOpenFileRelease(key('o', { type: 'keyup' })), true, 'keyup o');
        eq(isOpenFileRelease(key('O', { type: 'keyup', shiftKey: true })), true, 'keyup O');
        eq(isOpenFileRelease(key('o')), false, 'keydown');
        eq(isOpenFileRelease(key('o', { type: 'keyup', ctrlKey: true })), false, 'Strg+O');
        eq(isOpenFileRelease(key('o', { type: 'keyup', altKey: true })), false, 'Alt+O');
        eq(isOpenFileRelease(key('o', { type: 'keyup', metaKey: true })), false, 'Win+O');
        eq(isOpenFileRelease(key('x', { type: 'keyup' })), false, 'andere Taste');
        eq(isOpenFileRelease(null), false, 'kein Ereignis');
        """);

    [Fact]
    public void Strg_Tab_läuft_über_vier_Ansichten() => Check("""
        // Plan Stufe 3b, Task 13 (L-C3): „Verlauf“ als vierte Ansicht nach „Nachrichten“.
        eq(JSON.stringify(VIEWS), '["tiles","list","messages","history"]', 'VIEWS');
        eq(nextView('messages', 1), 'history', 'Nachrichten → Verlauf');
        eq(nextView('history', 1), 'tiles', 'vor vom Ende');
        eq(nextView('tiles', -1), 'history', 'zurück vom Anfang');
        eq(nextView('history', -1), 'messages', 'Verlauf → Nachrichten');
        eq(nextView('tiles', 1), 'list', 'vor');
        eq(nextView('list', -1), 'tiles', 'zurück');
        eq(windowKey(ctrlTab(), ctx({ view: 'history' })), 'next-view', 'Strg+Tab im Verlauf');
        eq(windowKey(ctrlTab({ shiftKey: true }), ctx({ view: 'history' })), 'prev-view', 'Strg+Umschalt+Tab im Verlauf');
        """);

    [Fact]
    public void Verlauf_lässt_Pfeile_und_Enter_der_Liste() => Check("""
        // Wie „Nachrichten“ (L-C8): Die Liste des Verlaufs nimmt ↑/↓/Pos1/Ende und Enter selbst (P-C3).
        const c = ctx({ view: 'history' });
        for (const k of ['ArrowDown', 'ArrowUp', 'ArrowLeft', 'Home', 'End', 'PageDown', 'Enter', ' ', 'o']) eq(windowKey(key(k), c), null, k);
        eq(windowKey(key('Enter', { repeat: true }), c), null, 'Wiederholung von Enter');
        eq(windowKey(key('Escape'), c), null, 'Esc ohne Einblendung');
        eq(windowKey(key('Escape'), ctx({ view: 'history', overlay: 'help' })), 'escape', 'Esc bei Hilfe');
        eq(windowKey(key('?', { shiftKey: true }), c), 'help', '?');
        eq(windowKey(altF4, c), 'close', 'Alt+F4');
        """);

    [Fact]
    public void Nachbar_im_Raster() => Check("""
        const a = C('a', 0, 0, 100, 100), b = C('b', 110, 0, 210, 100);
        const c = C('c', 0, 110, 100, 210), d = C('d', 110, 110, 210, 210);
        const all = [a, b, c, d];
        eq(nearest(a, all, 'right'), 'b', 'rechts von a');
        eq(nearest(a, all, 'down'), 'c', 'unten von a');
        eq(nearest(d, all, 'left'), 'c', 'links von d');
        eq(nearest(d, all, 'up'), 'b', 'oben von d');
        eq(nearest(b, all, 'down'), 'd', 'unten von b');
        """);

    [Fact]
    public void Nachbar_über_Rahmen_hinweg_und_ungleich_hoch() => Check("""
        // Rahmen 1: zwei Kacheln nebeneinander; Rahmen 2 darunter: eine Kachel; rechts daneben eine hohe Kachel
        const a = C('a', 0, 0, 100, 100), b = C('b', 110, 0, 210, 100);
        const e = C('e', 0, 150, 100, 250);
        const tall = C('tall', 220, 0, 320, 300);
        eq(nearest(a, [a, b, e, tall], 'down'), 'e', 'Kachel im nächsten Rahmen unten');
        eq(nearest(b, [a, b, e], 'down'), 'e', 'keine Überlappung: nach Abstand der Mitten');
        eq(nearest(b, [a, b, e, tall], 'down'), 'tall', 'die Mitte der hohen liegt unter b und ist näher');
        eq(nearest(e, [a, b, e, tall], 'up'), 'a', 'zurück nach oben');
        eq(nearest(b, [a, b, e, tall], 'right'), 'tall', 'hohe Kachel rechts');
        eq(nearest(tall, [a, b, e, tall], 'left'), 'b', 'von der hohen nach links: die nächste Kante');
        // kompakte Kachel unter der Wurzel (eingerückt)
        const root = C('root', 0, 0, 300, 100), kid = C('kid', 20, 110, 300, 140), other = C('o', 320, 0, 400, 100);
        eq(nearest(root, [root, kid, other], 'down'), 'kid', 'kompakte unter Wurzel');
        eq(nearest(kid, [root, kid, other], 'up'), 'root', 'zurück zur Wurzel');
        // näher in Richtung gewinnt unter den Überlappenden
        const n1 = C('n1', 0, 110, 100, 160), n2 = C('n2', 0, 170, 100, 220);
        eq(nearest(a, [a, n2, n1], 'down'), 'n1', 'die nähere');
        """);

    [Fact]
    public void Kein_Nachbar_am_Rand() => Check("""
        const a = C('a', 0, 0, 100, 100), b = C('b', 110, 0, 210, 100);
        eq(nearest(a, [a, b], 'left'), null, 'links am linken Rand');
        eq(nearest(a, [a, b], 'up'), null, 'oben');
        eq(nearest(b, [a, b], 'right'), null, 'rechts');
        eq(nearest(a, [a], 'down'), null, 'allein');
        eq(nearest(a, [], 'down'), null, 'leer');
        """);

    [Fact]
    public void Erste_ganz_sichtbare() => Check("""
        const vp = R(0, 100, 400, 500);
        const cs = [C('a', 0, 40, 100, 140), C('b', 110, 120, 210, 220), C('c', 0, 120, 100, 220), C('d', 0, 450, 100, 550)];
        eq(firstFullyVisible(cs, vp), 'c', 'kleinstes top, dann left: b und c gleich, c hat left 0');
        eq(firstFullyVisible([C('x', 0, 450, 100, 550), C('y', 0, 0, 100, 150)], vp), null, 'keine ganz sichtbare');
        eq(firstFullyVisible([], vp), null, 'leer');
        eq(firstFullyVisible([C('e', 0, 100, 100, 500)], vp), 'e', 'Kanten zählen');
        """);

    [Fact]
    public void Hilfetexte_folgen_der_Tabelle() => Check("""
        eq(KEY_HELP.length, 12, 'Zeilen');
        eq(KEY_HELP[0].keys, '← ↑ ↓ →', 'erste');
        eq(KEY_HELP[1].text, 'Kachel: Fokus in die Detailansicht; Rahmenkopf, Zeilen „… fertig“ und „… untätig“, Laufzeile: auf- bzw. zuklappen', 'Zeile Enter');
        eq(KEY_HELP[KEY_HELP.length - 1].keys, 'Pos1 / Ende', 'letzte');
        eq(KEY_HELP[KEY_HELP.length - 1].text, 'erster / letzter Eintrag', 'letzter Text');
        eq(KEY_HELP.every(h => typeof h.keys === 'string' && h.keys && typeof h.text === 'string' && h.text), true, 'gefüllt');
        eq(KEY_HELP.some(h => h.keys === 'Strg+Tab / Strg+Umschalt+Tab'), true, 'Ansicht');
        eq(KEY_HELP.some(h => h.keys === 'Alt+F4'), true, 'Alt+F4');
        eq(KEY_LINE.startsWith('←↑↓→ wählen'), true, 'KEY_LINE');
        """);

    [Fact]
    public void F6_nur_mit_offener_Blase() => Check("""
        eq(windowKey(key('F6'), ctx({ guideOpen: true })), 'guide', 'F6');
        eq(windowKey(key('F6', { shiftKey: true }), ctx({ guideOpen: true })), 'guide', 'Umschalt+F6');
        eq(windowKey(key('F6'), ctx({ guideOpen: false })), null, 'ohne offene Blase');
        eq(windowKey(key('F6'), ctx()), null, 'ohne guideOpen');
        eq(windowKey(key('F6', { ctrlKey: true }), ctx({ guideOpen: true })), null, 'Strg+F6');
        eq(windowKey(key('F6', { altKey: true }), ctx({ guideOpen: true })), null, 'Alt+F6');
        eq(windowKey(key('F6'), ctx({ guideOpen: true, view: 'messages' })), 'guide', 'auch in Nachrichten');
        eq(windowKey(key('F6'), ctx({ guideOpen: true, inInput: true })), 'guide', 'auch aus der Blase');
        eq(windowKey(key('F6'), ctx({ guideOpen: true, overlay: 'help' })), 'guide', 'auch bei offener Hilfe');
        """);

    [Fact]
    public void Hilfe_nennt_F6() => Check("""
        eq(KEY_HELP.length, 12, 'Zeilen');
        eq(KEY_HELP[KEY_HELP.length - 2].keys, 'F6', 'vorletzte Taste');
        eq(KEY_HELP[KEY_HELP.length - 2].text, 'in die Hinweis-Blase und zurück', 'vorletzter Text');
        eq(KEY_HELP[KEY_HELP.length - 1].keys, 'Pos1 / Ende', 'letzte bleibt');
        """);

    private static string Root => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ClaudeCockpit.App", "wwwroot"));

    private static string ReadSource(string relative)
    {
        var path = Path.Combine(Root, relative);
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "wwwroot", relative);
        return File.ReadAllText(path);
    }

    [Fact]
    public void Agentenfenster_hat_Host_der_Blase_und_Ansage_Region()
    {
        var html = ReadSource("agents.html");
        Assert.Contains("id=\"aw-guide-host\"", html);
        var live = html.IndexOf("id=\"aw-guide-live\"", StringComparison.Ordinal);
        Assert.True(live > 0, "Ansage-Region");
        Assert.Contains("role=\"status\"", html[Math.Max(0, live - 80)..(live + 120)]);
    }

    [Fact]
    public void Agentenseite_verdrahtet_Anleitung()
    {
        var js = ReadSource("js/agents-page.js");
        Assert.Contains("createGuide({", js);
        Assert.Contains("win: 'agents'", js);
        Assert.Contains("bridge.on('guide-state'", js);
        Assert.Contains("guide.setEnabled(", js);
        Assert.Contains("guide.openWindow()", js);
        Assert.Contains("guide-reset", js);
        Assert.Contains("GUIDE_SERIES.agents", js);
        Assert.Contains("startSeries({ force: true, all: true })", js);
        Assert.Contains("guideKey(", js);
        Assert.Contains("guideOpen: guide.isOpen()", js);
    }

    [Fact]
    public void Tastenzeile_aus_Paaren() => Check("""
        // UX Teil 3, Task 6 (R0-12): sieben Paare, KEY_LINE entsteht daraus und bleibt Zeichen für Zeichen der alte Text.
        eq(KEY_LINE, '←↑↓→ wählen · Enter Detail · Leertaste Kurzblick · O Datei öffnen · Bild↓ blättern · Strg+Tab Ansicht · ? Hilfe', 'Wortlaut');
        eq(KEY_LINE_PARTS.length, 7, 'sieben Paare');
        eq([KEY_LINE_PARTS[0].keys, KEY_LINE_PARTS[0].word], ['←↑↓→', 'wählen'], 'erstes');
        eq([KEY_LINE_PARTS[6].keys, KEY_LINE_PARTS[6].word], ['?', 'Hilfe'], 'letztes');
        eq(Object.isFrozen(KEY_LINE_PARTS), true, 'eingefroren');
        """);

    [Fact]
    public void Tastenhilfe_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-window-keys.js").Check(Helpers + """
        eq(KEY_LINE_PARTS.map(p => p.keys), ['←↑↓→', 'Enter', 'Space', 'O', 'Page down', 'Ctrl+Tab', '?'], 'Tasten der Zeile');
        eq(KEY_LINE_PARTS.map(p => p.word), ['select', 'details', 'quick look', 'open file', 'scroll', 'view', 'help'], 'Wörter der Zeile');
        eq(KEY_LINE.startsWith('←↑↓→ select · Enter details · Space quick look'), true, 'Zeile als Text');
        eq(KEY_HELP.length, 12, 'zwölf Zeilen');
        eq(KEY_HELP.map(h => h.keys), ['← ↑ ↓ →', 'Enter', 'Esc', 'Space', 'O', 'Page up / Page down', 'Ctrl+Tab / Ctrl+Shift+Tab', 'Tab', '?', 'Alt+F4', 'F6', 'Home / End'],
          'Tastennamen nach den Schreibregeln');
        eq(KEY_HELP[11].text, 'first / last entry', 'Home / End');
        eq([...KEY_LINE_PARTS.map(p => p.keys + p.word), ...KEY_HELP.map(h => h.keys + h.text)].every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        eq(windowKey(key('Tab', { keyCode: 9, ctrlKey: true }), ctx()), 'next-view', 'Regeln unverändert');
        """);
}
