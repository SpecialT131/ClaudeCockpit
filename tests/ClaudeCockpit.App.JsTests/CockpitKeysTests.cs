// CockpitKeysTests.cs – Tests für cockpit-keys.js (cockpitKeyAction)
// Zweck: Cockpit-Kürzel gelten nur außerhalb des Terminals („Unverrückbare Regeln“: Terminal-Fokus = alle Tasten an
//        Claude). F12 öffnet dort die Entwicklerwerkzeuge. Ob devTools an ist, prüft der Host
//        (MessageRouter), nicht die Seite.
//        Die Ereignisse sind nachgebaut (keydown mit keyCode wie Chromium unter Windows).
//        Reiter und Vorschau (Strg+Tab, Strg+Umschalt+Tab, Strg+Bild↓/↑, Strg+W, Strg+F, Esc) nur mit Fokus in
//        Vorschau oder Reiterleiste (drittes Argument context), nie im Terminal. Seit Fix 7:
//        Esc-Kette (previewEscapeStep), Fokuswahl (tabFocus) und das Loslassen eines Kürzels (chordRelease: erst,
//        wenn die Taste und alle Zusatztasten los sind). Strg+Umschalt+F (Ordnersuche) überall außerhalb des
//        Terminals, auch aus dem Rahmen der Markdown-Vorschau.
// Stand: 2026-11-29
namespace ClaudeCockpit.App.JsTests;

public sealed class CockpitKeysTests
{
    private const string Keys = """
        function key(fields) {
          return {
            type: 'keydown', key: 'F12', code: 'F12', keyCode: 123, shiftKey: false, ctrlKey: false, altKey: false,
            metaKey: false, repeat: false, isComposing: false, ...fields,
          };
        }
        """;

    private static void Check(string body) => JsModule.Load("cockpit-keys.js").Check(Keys + "\n" + body);

    [Fact]
    public void F12_außerhalb_des_Terminals_öffnet_die_Entwicklerwerkzeuge() => Check("""
        eq(cockpitKeyAction(key(), false), 'devtools', 'Statusleiste, Suchfeld, Ende-Anzeige');
        """);

    [Fact]
    public void F12_im_Terminal_geht_an_Claude() => Check("""
        eq(cockpitKeyAction(key(), true), null, 'Fokus im Terminal');
        """);

    [Fact]
    public void Nur_F12_ohne_Modifier_beim_ersten_Drücken() => Check("""
        eq(cockpitKeyAction(key({ shiftKey: true }), false), null, 'Umschalt+F12');
        eq(cockpitKeyAction(key({ ctrlKey: true }), false), null, 'Strg+F12');
        eq(cockpitKeyAction(key({ altKey: true }), false), null, 'Alt+F12');
        eq(cockpitKeyAction(key({ metaKey: true }), false), null, 'Win+F12');
        eq(cockpitKeyAction(key({ repeat: true }), false), null, 'gehalten (Wiederholung)');
        eq(cockpitKeyAction(key({ type: 'keyup' }), false), null, 'Loslassen');
        eq(cockpitKeyAction(key({ isComposing: true }), false), null, 'IME-Komposition');
        eq(cockpitKeyAction(key({ key: 'F11', code: 'F11', keyCode: 122 }), false), null, 'F11');
        eq(cockpitKeyAction(null, false), null, 'kein Ereignis');
        """);

    // Alt+F4: In Windows Terminal ist alt+f4 „closeWindow“ und erreicht das Programm nie
    // (defaults.json, release-1.25). Im Cockpit kodierte die Pipeline es für Claude, das Fenster blieb offen.
    private const string AltF4 = "const altF4 = f => key({ key: 'F4', code: 'F4', keyCode: 115, altKey: true, ...f });\n";

    [Fact]
    public void Alt_F4_schließt_das_Fenster_auch_mit_Fokus_im_Terminal() => Check(AltF4 + """
        eq(cockpitKeyAction(altF4(), true), 'close', 'Fokus im Terminal');
        eq(cockpitKeyAction(altF4(), false), 'close', 'Fokus außerhalb');
        eq(windowKeyAction(altF4()), 'close', 'windowKeyAction');
        """);

    [Fact]
    public void Nur_Alt_F4_wie_in_WT() => Check(AltF4 + """
        eq(windowKeyAction(altF4({ ctrlKey: true })), null, 'Strg+Alt+F4');
        eq(windowKeyAction(altF4({ shiftKey: true })), null, 'Umschalt+Alt+F4');
        eq(windowKeyAction(altF4({ metaKey: true })), null, 'Win+Alt+F4');
        eq(windowKeyAction(altF4({ altKey: false })), null, 'F4 allein');
        eq(cockpitKeyAction(altF4({ altKey: false }), true), null, 'F4 allein im Terminal geht an Claude');
        eq(windowKeyAction(altF4({ type: 'keyup' })), null, 'Loslassen');
        eq(windowKeyAction(altF4({ isComposing: true })), null, 'IME-Komposition');
        eq(windowKeyAction(altF4({ key: 'F3', code: 'F3', keyCode: 114 })), null, 'Alt+F3');
        eq(windowKeyAction(null), null, 'kein Ereignis');
        """);

    // Kürzel der Reiter und der Vorschau nur außerhalb des Terminals,
    // mit Fokus in der Vorschau oder der Reiterleiste (previewFocused); Strg+W und Strg+F zusätzlich nur bei aktivem
    // Vorschau-Reiter. Erkannt am Vk wie F12; Wiederholung nur für den Reiterwechsel.
    private const string Preview = """
        const ctx = { previewActive: true, previewFocused: true };
        const inBar = { previewActive: false, previewFocused: true };
        const ctrlTab = f => key({ key: 'Tab', code: 'Tab', keyCode: 9, ctrlKey: true, ...f });
        const ctrlW = f => key({ key: 'w', code: 'KeyW', keyCode: 0x57, ctrlKey: true, ...f });
        const ctrlF = f => key({ key: 'f', code: 'KeyF', keyCode: 0x46, ctrlKey: true, ...f });
        const esc = f => key({ key: 'Escape', code: 'Escape', keyCode: 27, ...f });
        const ctrlPgDn = f => key({ key: 'PageDown', code: 'PageDown', keyCode: 34, ctrlKey: true, ...f });
        const ctrlPgUp = f => key({ key: 'PageUp', code: 'PageUp', keyCode: 33, ctrlKey: true, ...f });

        """;

    [Fact]
    public void Reiter_Tasten_nur_mit_Fokus_in_der_Vorschau() => Check(Preview + """
        eq(cockpitKeyAction(ctrlTab(), false, ctx), 'tab-next', 'Strg+Tab');
        eq(cockpitKeyAction(ctrlTab({ repeat: true }), false, ctx), 'tab-next', 'Strg+Tab gehalten');
        eq(cockpitKeyAction(ctrlTab({ shiftKey: true }), false, ctx), 'tab-prev', 'Strg+Umschalt+Tab');
        eq(cockpitKeyAction(ctrlW(), false, ctx), 'tab-close', 'Strg+W');
        eq(cockpitKeyAction(ctrlW({ repeat: true }), false, ctx), null, 'Strg+W gehalten');
        eq(cockpitKeyAction(ctrlW(), false, inBar), null, 'Strg+W bei aktivem Terminal');
        eq(cockpitKeyAction(esc(), false, ctx), 'preview-escape', 'Esc');
        eq(cockpitKeyAction(esc({ shiftKey: true }), false, ctx), null, 'Umschalt+Esc');
        eq(cockpitKeyAction(esc({ repeat: true }), false, ctx), null, 'Esc gehalten');
        eq(cockpitKeyAction(esc(), false, { previewActive: true, previewFocused: false }), null, 'Esc ohne Fokus in der Vorschau');
        eq(cockpitKeyAction(ctrlF(), false, ctx), 'preview-find', 'Strg+F');
        eq(cockpitKeyAction(ctrlF(), false, inBar), null, 'Strg+F bei aktivem Terminal');
        eq(cockpitKeyAction(ctrlF({ shiftKey: true }), false, ctx), 'folder-search', 'Strg+Umschalt+F gehört der Ordnersuche (Task 9)');
        eq(cockpitKeyAction(ctrlW({ shiftKey: true }), false, ctx), null, 'Strg+Umschalt+W');
        for (const [name, ev] of [['Strg+Tab', ctrlTab()], ['Strg+W', ctrlW()], ['Esc', esc()], ['Strg+F', ctrlF()], ['Strg+Bild↓', ctrlPgDn()]]) {
          eq(cockpitKeyAction(ev, true, ctx), null, name + ' im Terminal geht an Claude');
          eq(cockpitKeyAction(ev, false), null, name + ' ohne drittes Argument (bisherige Aufrufer)');
        }
        eq(cockpitKeyAction(ctrlW({ altKey: true }), false, ctx), null, 'Strg+Alt+W (AltGr)');
        eq(cockpitKeyAction(ctrlTab({ altKey: true }), false, ctx), null, 'Strg+Alt+Tab');
        eq(cockpitKeyAction(ctrlTab({ metaKey: true }), false, ctx), null, 'Win+Strg+Tab');
        eq(cockpitKeyAction(ctrlTab({ isComposing: true }), false, ctx), null, 'IME-Komposition');
        eq(cockpitKeyAction(ctrlTab({ type: 'keyup' }), false, ctx), null, 'Loslassen');
        eq(cockpitKeyAction(key({ key: 'Tab', code: 'Tab', keyCode: 9 }), false, ctx), null, 'Tab allein bewegt den Fokus');
        eq(cockpitKeyAction(key({ key: 'F4', code: 'F4', keyCode: 115, altKey: true }), false, ctx), 'close', 'Alt+F4 vor allem');
        eq(cockpitKeyAction(key({ key: 'F4', code: 'F4', keyCode: 115, altKey: true }), true, ctx), 'close', 'Alt+F4 auch im Terminal');
        eq(cockpitKeyAction(key(), false, ctx), 'devtools', 'F12 bleibt');
        """);

    [Fact]
    public void Reiter_Tasten_in_der_Reiterleiste_bei_aktivem_Terminal() => Check(Preview + """
        eq(cockpitKeyAction(ctrlTab(), false, inBar), 'tab-next', 'Strg+Tab wechselt auch vom Terminal aus');
        eq(cockpitKeyAction(ctrlTab({ shiftKey: true }), false, inBar), 'tab-prev', 'Strg+Umschalt+Tab');
        eq(cockpitKeyAction(esc(), false, inBar), 'preview-escape', 'Esc → Fokus ins Terminal');
        eq(cockpitKeyAction(ctrlW(), false, inBar), null, 'Strg+W: kein Vorschau-Reiter aktiv');
        eq(cockpitKeyAction(ctrlF(), false, inBar), null, 'Strg+F: kein Vorschau-Reiter aktiv');
        eq(cockpitKeyAction(ctrlTab(), false, { previewActive: true, previewFocused: false }), null, 'Fokus anderswo (Seitenleiste, Suchfeld)');
        """);

    // Esc-Kette und Fokuswahl als reine Funktionen (main.js handleCockpitKey nutzt sie).
    [Fact]
    public void Esc_Kette_Suche_Terminal() => Check("""
        // R7-1 (UX Teil 2, Task 7, Fix-Runde 1): kein Schritt „Schublade“ mehr; ein offenes Detail liegt in der Karte und
        // verdeckt nichts, Esc aus der Vorschau schließt es nicht (P-1 zählt die Schließwege abschließend auf).
        eq(previewEscapeStep({ findOpen: true }), 'find', 'Suche im Reiter zuerst');
        eq(previewEscapeStep({ findOpen: false }), 'terminal', 'dann zum Terminal');
        eq(previewEscapeStep({ findOpen: false, drawerOpen: true }), 'terminal', 'ein offenes Detail ändert nichts: Terminal');
        eq([previewEscapeStep({}), previewEscapeStep()], ['terminal', 'terminal'], 'ohne Angaben: Terminal');
        """);

    [Fact]
    public void Fokus_nach_einem_Kürzel_der_Reiter() => Check("""
        eq(tabFocus(true), 'tab', 'aus der Reiterleiste: Fokus bleibt auf dem Reiter');
        eq(tabFocus(false), 'release', 'aus der Vorschau: in die Ansicht, ins Terminal erst nach dem Loslassen');
        """);

    [Fact]
    public void Kürzel_ist_erst_los_wenn_alle_Tasten_los_sind() => Check("""
        const up = (code, f) => ({ type: 'keyup', code, key: code, ctrlKey: false, shiftKey: false, altKey: false, metaKey: false, ...f });
        const ctrlShiftTab = key({ key: 'Tab', code: 'Tab', keyCode: 9, ctrlKey: true, shiftKey: true });
        let w = chordRelease(ctrlShiftTab);
        eq([w.up(up('Tab', { ctrlKey: true, shiftKey: true })), w.up(up('ShiftLeft', { ctrlKey: true })), w.up(up('ControlLeft'))],
           [false, false, true], 'Strg+Umschalt+Tab, los in der Reihenfolge Tab, Umschalt, Strg: erst nach Strg');
        w = chordRelease(key({ key: 'Tab', code: 'Tab', keyCode: 9, ctrlKey: true }));
        eq([w.up(up('ControlRight')), w.up(up('Tab'))], [false, true], 'Strg zuerst los, dann Tab');
        w = chordRelease(key({ key: 'Escape', code: 'Escape', keyCode: 27 }));
        eq([w.up(up('KeyA')), w.up({ ...up('Escape'), type: 'keydown' }), w.up(up('Escape'))], [false, false, true], 'andere Taste und keydown zählen nicht; Esc los');
        w = chordRelease(key({ key: 'w', code: 'KeyW', keyCode: 0x57, ctrlKey: true }));
        eq([w.up(up('KeyW', { ctrlKey: true })), w.up(up('AltLeft', { ctrlKey: true })), w.up(up('ControlLeft', { metaKey: true })), w.up(up('MetaLeft'))],
           [false, false, false, true], 'jede Zusatztaste zählt (Strg, Umschalt, Alt, Windows)');
        eq(chordRelease(null).up(up('Tab')), true, 'ohne Ereignis: das erste Loslassen ohne Zusatztaste');
        """);

    // Schließt oder betätigt eine Taste etwas außerhalb des Terminals (Esc in der
    // Schublade, Eingabe auf „Neu starten“, auf ✕ eines Hinweises, auf „Einklappen“, Esc und ✕ der Suchleiste, Esc in
    // der Auswahl des Schalters), geht der Fokus erst nach dem Loslassen ins Terminal; mit der Maus sofort.
    [Fact]
    public void Fokus_nach_einer_Bedienung_hängt_am_Auslöser() => Check("""
        const esc = key({ key: 'Escape', code: 'Escape', keyCode: 27 });
        eq(focusAfter(esc), { focus: 'release', key: esc }, 'keydown: ins Terminal erst nach dem Loslassen');
        const enter = key({ key: 'Enter', code: 'Enter', keyCode: 13, shiftKey: true });
        eq(focusAfter(enter), { focus: 'release', key: enter }, 'Umschalt+Eingabe ebenso');
        eq(focusAfter({ type: 'click', detail: 1 }), { focus: 'view', key: null }, 'Mausklick: sofort');
        eq(focusAfter({ type: 'click', detail: 0 }), { focus: 'view', key: null }, 'Klick der Leertaste (erst beim Loslassen): sofort');
        eq(focusAfter({ type: 'keyup', code: 'Escape' }), { focus: 'view', key: null }, 'keyup: sofort');
        eq([focusAfter(undefined), focusAfter(null)], [{ focus: 'view', key: null }, { focus: 'view', key: null }],
           'ohne Auslöser (Host, Wächter, Aufruf aus dem Code): sofort');
        """);

    [Fact]
    public void Strg_Bild_ab_und_auf_wechseln_den_Reiter() => Check(Preview + """
        eq(cockpitKeyAction(ctrlPgDn(), false, ctx), 'tab-next', 'Strg+Bild↓');
        eq(cockpitKeyAction(ctrlPgUp(), false, ctx), 'tab-prev', 'Strg+Bild↑');
        eq(cockpitKeyAction(ctrlPgDn({ repeat: true }), false, ctx), 'tab-next', 'gehalten');
        eq(cockpitKeyAction(ctrlPgUp(), false, inBar), 'tab-prev', 'in der Reiterleiste');
        eq(cockpitKeyAction(ctrlPgDn(), true, ctx), null, 'im Terminal an Claude');
        eq(cockpitKeyAction(ctrlPgDn({ shiftKey: true }), false, ctx), null, 'Strg+Umschalt+Bild↓');
        eq(cockpitKeyAction(ctrlPgUp({ altKey: true }), false, ctx), null, 'Strg+Alt+Bild↑');
        eq(cockpitKeyAction(key({ key: 'PageDown', code: 'PageDown', keyCode: 34 }), false, ctx), null, 'Bild↓ allein rollt die Vorschau');
        """);

    // Strg+Umschalt+F öffnet die Ordnersuche nur, wenn der
    // Fokus nicht im Terminal liegt – überall sonst (Seitenleiste, Statusleiste, Vorschau, Reiterleiste); im Terminal geht
    // die Taste an Claude. Nur das erste Drücken, ohne Alt (AltGr = Strg+Alt) und ohne Windows-Taste.
    private const string FolderSearch = """
        const f = key({ key: 'F', code: 'KeyF', keyCode: 70, ctrlKey: true, shiftKey: true });
        const fx = x => key({ key: 'F', code: 'KeyF', keyCode: 70, ctrlKey: true, shiftKey: true, ...x });

        """;

    [Fact]
    public void Strg_Umschalt_F_nur_außerhalb_des_Terminals() => Check(FolderSearch + """
        eq(cockpitKeyAction(f, false, { previewActive: false, previewFocused: false }), 'folder-search', 'Seitenleiste, Statusleiste');
        eq(cockpitKeyAction(f, false, { previewActive: true, previewFocused: true }), 'folder-search', 'Vorschau');
        eq(cockpitKeyAction(f, false, { previewActive: false, previewFocused: true }), 'folder-search', 'Reiterleiste bei aktivem Terminal');
        eq(cockpitKeyAction(f, false), 'folder-search', 'ohne drittes Argument');
        eq(cockpitKeyAction(f, true, { previewActive: true, previewFocused: false }), null, 'im Terminal geht die Taste an Claude');
        eq(cockpitKeyAction(fx({ repeat: true }), false), null, 'gehalten (Wiederholung)');
        eq(cockpitKeyAction(fx({ isComposing: true }), false), null, 'IME-Komposition');
        eq(cockpitKeyAction(fx({ altKey: true }), false), null, 'Strg+Alt+Umschalt+F (AltGr)');
        eq(cockpitKeyAction(fx({ metaKey: true }), false), null, 'Windows-Taste');
        eq(cockpitKeyAction(fx({ shiftKey: false }), false), null, 'Strg+F ohne Vorschau bleibt frei');
        eq(cockpitKeyAction(fx({ ctrlKey: false }), false), null, 'Umschalt+F tippt');
        eq(cockpitKeyAction(fx({ type: 'keyup' }), false), null, 'Loslassen');
        eq(cockpitKeyAction(fx({ key: 'f', keyCode: 0x46 }), false), 'folder-search', 'am Vk erkannt, unabhängig vom Layout');
        """);

    // Tasten aus dem Sandbox-Rahmen der Markdown-Vorschau kommen über onKey der Vorschau an
    // handleCockpitKey (main.js) mit inTerminal false und previewFocused true (Ziel ist ein Element im Dokument des
    // Rahmens) – Strg+Umschalt+F öffnet so auch dort die Ordnersuche. Die Verdrahtung in main.js prüft der Rauchtest; onKey selbst bekommt jede Taste des Rahmens (MarkdownViewTests).
    [Fact]
    public void Strg_Umschalt_F_auch_aus_dem_Rahmen_der_Markdown_Vorschau() => Check(FolderSearch + """
        const fromFrame = fx({ target: { tagName: 'P', ownerDocument: 'Rahmen' } });
        eq(cockpitKeyAction(fromFrame, false, { previewActive: true, previewFocused: true }), 'folder-search', 'aus dem Rahmen');
        """);
}
