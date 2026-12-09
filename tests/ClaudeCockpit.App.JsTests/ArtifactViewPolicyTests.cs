// ArtifactViewPolicyTests.cs – Tests für artifact-view-policy.js
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ArtifactViewPolicyTests
{
    private static void Check(string body) => JsModule.Load("artifact-view-policy.js").Check(body);

    private const string Rects = """
        const rect = (left, top, right, bottom) => ({ left, top, right, bottom, width: right - left, height: bottom - top });
        const placeholder = rect(1300.4, 80.6, 1900.2, 860.5);
        const base = { placeholder, handle: null, sidebarOpen: true, tab: 'artifacts', overlaps: () => false };
        const hidden = { visible: false, x: 0, y: 0, width: 0, height: 0 };

        """;

    [Fact]
    public void Breite_nach_PB6()   // 900 → 480 (nicht 540)
        => Check("""
        eq([artifactViewWidth(2560), artifactViewWidth(1200), artifactViewWidth(900), artifactViewWidth(700), artifactViewWidth(600)],
           [1280, 600, 480, 340, 320], 'PB6: max(50 %, 480), höchstens Fenster − 360, mindestens 320');
        eq([artifactViewWidth(1921), artifactViewWidth(960), artifactViewWidth(840)], [960, 480, 480], 'Hälfte abgerundet, Untergrenze 480');
        eq([artifactViewWidth(NaN), artifactViewWidth(undefined), artifactViewWidth(-5)], [320, 320, 320],
           'ohne gültige Fensterbreite: die kleinste Breite');
        """);

    [Fact]
    public void Ziehen_bleibt_in_den_Grenzen() => Check("""
        eq([clampArtifactViewWidth(2000, 1200), clampArtifactViewWidth(100, 1200), clampArtifactViewWidth(700.6, 1200)],
           [840, 480, 701], 'Fenster 1200: 480 bis 840, gerundet');
        eq([clampArtifactViewWidth(500, 700), clampArtifactViewWidth(100, 700)], [340, 340], 'schmal: Fenster − 360 gilt vor 480');
        eq([clampArtifactViewWidth(500, 600), clampArtifactViewWidth(1, 600)], [320, 320], 'sehr schmal: mindestens 320');
        eq(clampArtifactViewWidth(NaN, 1200), 600, 'ungültige Breite: die Breite nach PB6');
        eq([ARTIFACT_VIEW_LIMITS.clamp(1200, 5000), ARTIFACT_VIEW_LIMITS.clamp(1200, ARTIFACT_VIEW_LIMITS.min),
            ARTIFACT_VIEW_LIMITS.clamp(1200, ARTIFACT_VIEW_LIMITS.max)], [840, 480, 840],
           'Grenzen für den Griff der Seitenleiste (clamp(Fensterbreite, Wunsch), Pos1/Ende)');
        """);

    [Fact]
    public void Rechtecke_ueberschneiden_sich_nur_mit_Flaeche() => Check(Rects + """
        const a = rect(0, 0, 100, 100);
        eq([rectsOverlap(a, rect(50, 50, 150, 150)), rectsOverlap(a, rect(100, 0, 200, 100)), rectsOverlap(a, rect(0, 100, 100, 200))],
           [true, false, false], 'echte Überschneidung ja, nur Kante nein');
        eq([rectsOverlap(a, rect(10, 10, 10, 90)), rectsOverlap(a, null), rectsOverlap(undefined, a), rectsOverlap(a, rect(NaN, 0, 50, 50))],
           [false, false, false, false], 'ohne Fläche, fehlend oder ungültig: nein');
        eq(rectsOverlap(a, rect(-50, -50, 500, 500)), true, 'umschließt');
        """);

    [Fact]
    public void Sichtbar_deckungsgleich_mit_der_Flaeche() => Check(Rects + """
        eq(artifactViewBounds(base), { visible: true, x: 1300, y: 81, width: 600, height: 780 },
           'ganze Pixel: Ränder gerundet, Breite und Höhe aus den gerundeten Rändern');
        eq(artifactViewBounds({ ...base, placeholder: null }), hidden, 'ohne Fläche verborgen');
        eq(artifactViewBounds({ ...base, placeholder: rect(10, 10, 10.4, 300) }), hidden, 'Breite unter 1 verborgen');
        eq(artifactViewBounds({ ...base, placeholder: rect(-20, -5, 300, 400) }), { visible: true, x: 0, y: 0, width: 300, height: 400 },
           'nie negativ: links und oben am Rand abgeschnitten');
        eq(artifactViewBounds({ ...base, overlaps: undefined }), { visible: true, x: 1300, y: 81, width: 600, height: 780 },
           'ohne Abfrage der Überdeckung: sichtbar');
        """);

    [Fact]
    public void Zu_und_anderer_Reiter_verbergen() => Check(Rects + """
        eq(artifactViewBounds({ ...base, sidebarOpen: false }), hidden, 'Schublade zu');
        eq(artifactViewBounds({ ...base, tab: 'files' }), hidden, 'anderer Reiter');
        eq(artifactViewBounds({ ...base, tab: 'agents' }), hidden, 'Reiter „Agenten“');
        eq(artifactViewBounds({ ...base }).visible, true, 'sonst sichtbar');
        """);

    [Fact]
    public void Ueberdeckung_verbirgt_die_Anzeige() => Check(Rects + """
        const asked = [];
        const menu = rect(1700, 600, 1900, 860);
        const beside = rect(1000, 600, 1290, 860);
        const at = r => { asked.push([r.left, r.top, r.right, r.bottom]); return rectsOverlap(r, menu); };
        eq(artifactViewBounds({ ...base, overlaps: at }), hidden, 'Menü schneidet die Fläche: verborgen');
        eq(asked, [[1300, 81, 1900, 861]], 'gefragt wird mit dem Rechteck, das gemeldet würde');
        eq(artifactViewBounds({ ...base, overlaps: r => rectsOverlap(r, beside) }).visible, true, 'Menü daneben: sichtbar');
        eq(artifactViewBounds({ ...base, overlaps: () => { throw new Error('x'); } }), hidden, 'Abfrage wirft: sicher verborgen');
        """);

    [Fact]
    public void Flaeche_in_der_Karte_rechts_vom_Spalt() => Check(Rects + """
        // UX Teil 2 (U2): Der Griff liegt im Spalt (Schublade ab 1300, Griff 1300–1308); die Karte hat 1 px Rand, die Fläche
        // 6 px Abstand: 1300 + 8 + 1 + 6 = 1315.
        const handle = rect(1300, 0, 1308, 900);
        const b = artifactViewBounds({ ...base, placeholder: rect(1315, 81, 1900, 861), handle });
        eq(b.visible, true, 'sichtbar');
        eq(b.x, 1315, 'x = Spalt + Rand + 6');
        eq([b.x, b.width], [1315, 585], 'Breite unverändert aus dem Platzhalter');
        eq(artifactViewBounds({ ...base, handle: rect(0, 0, 0, 0) }).x, 1300, 'verborgener Griff (keine Fläche) zählt nicht');
        eq(artifactViewBounds({ ...base, placeholder: rect(1300, 81, 1305, 861), handle }), hidden, 'ganz unter dem Griff: verborgen');
        """);

    [Fact]
    public void Gleiche_Meldung_erkennen() => Check("""
        const a = { visible: true, x: 1, y: 2, width: 3, height: 4 };
        eq([sameBounds(a, { ...a }), sameBounds(a, { ...a, x: 2 }), sameBounds(a, null), sameBounds(null, null)],
           [true, false, false, false], 'gleich nur bei allen fünf Werten');
        eq(HIDDEN_BOUNDS, { visible: false, x: 0, y: 0, width: 0, height: 0 }, 'verborgen: Rechteck 0');
        """);

    [Fact]
    public void Zustand_aus_der_Nachricht_des_Hosts() => Check("""
        eq(artifactViewState({ phase: 'shown', key: 'k1', title: 'Plan', detached: false, reason: null }),
           { phase: 'shown', key: 'k1', title: 'Plan', detached: false, reason: null, docked: true }, 'angedockt');
        eq(artifactViewState({ phase: 'loading', key: 'link:0123456789abcdef', title: null, detached: true }),
           { phase: 'loading', key: 'link:0123456789abcdef', title: '', detached: true, reason: null, docked: false },
           'abgedockt, Schlüssel link:‹Hex› wie jeder andere (R-P2), ohne Titel');
        eq(artifactViewState({ phase: 'unbekannt', key: 'k' }).phase, 'closed', 'unbekannte Phase gilt als zu');
        eq(artifactViewState(null), { phase: 'closed', key: null, title: '', detached: false, reason: null, docked: false }, 'ohne Nachricht');
        eq(artifactViewState({ phase: 'closed', key: 'k', detached: true }).docked, false, 'zu ist nie angedockt');
        eq(viewTitle({ title: 'Plan' }), 'Plan', 'Titel');
        eq([viewTitle({ title: '' }), viewTitle({ title: '   ' }), viewTitle(null)], ['claude.ai', 'claude.ai', 'claude.ai'],
           'ohne Titel: „claude.ai“');
        """);

    [Fact]
    public void Texte_je_Zustand_genau() => Check("""
        eq(stateView('consent', null), { level: 'info', icon: STATE_ICONS.consent,
           text: 'Du meldest dich direkt bei claude.ai an. Das Cockpit liest keine Anmeldedaten. claude.ai setzt eigene Cookies, auch zur Analyse (im Banner ablehnbar).',
           actions: ['consent'] }, 'Hinweis vor der ersten Anmeldung mit „Weiter“');
        eq(stateView('loading', null), { level: 'loading', icon: STATE_ICONS.loading, text: 'claude.ai lädt …', actions: [] }, 'Laden');
        eq(stateView('failed', 'load-failed'), { level: 'error', icon: STATE_ICONS.failed, text: 'Die Seite ließ sich nicht laden.',
           actions: ['reload', 'browser'] }, 'Fehler beim Laden');
        eq(stateView('failed', 'crashed').text, 'Die Anzeige ist abgestürzt.', 'Absturz');
        eq(stateView('failed', 'irgendwas').text, 'Die Seite ließ sich nicht laden.', 'unbekannter Grund: Fehler beim Laden');
        eq(stateView('blocked', 'debug-switch'), { level: 'warn', icon: STATE_ICONS.blocked,
           text: 'Anzeige gesperrt: Debug-Schalter im Browserprozess. Das Artefakt öffnet im Browser.', actions: ['browser'] }, 'gesperrt');
        eq([stateView('blocked', 'folder').text, stateView('blocked', 'unreadable').text, stateView('blocked', 'neu').text],
           ['Anzeige gesperrt: fremder Datenordner. Das Artefakt öffnet im Browser.',
            'Anzeige gesperrt: Prüfung nicht möglich. Das Artefakt öffnet im Browser.',
            'Anzeige gesperrt: Prüfung nicht möglich. Das Artefakt öffnet im Browser.'], 'Gründe der Sperre');
        eq([stateView('shown', null), stateView('closed', null)], [null, null], 'angezeigt und zu: kein Kasten');
        eq(STATE_ICONS, { consent: 'info', loading: 'running', failed: 'error', blocked: 'warn' }, 'Namen der Zustandssymbole (UX Teil 4, Task 8, R0-17: Laden = running)');
        eq(stateView('loading', null).icon, 'running', 'Laden zeigt „läuft“ (dreht im Kopf)');
        eq(VIEW_TEXT.loading, 'Lädt …', 'Wort des Kopfs beim Laden (U13-5)');
        eq(new Set(Object.values(STATE_ICONS)).size, 4, 'jeder Zustand trägt ein eigenes Symbol');
        const texts = [VIEW_TEXT.loading, ...['consent', 'loading', 'failed', 'blocked'].flatMap(p => ['crashed', 'load-failed', 'folder', 'debug-switch', 'unreadable', null].map(r => (stateView(p, r) || { text: '' }).text))];
        eq(texts.filter(t => plainWords(t) !== t.trim()), [], 'kein Text der Zustände enthält ein Zeichen der Wächterliste');
        eq(typeof STATE_SYMBOLS, 'undefined', 'die Zeichentabelle entfällt');
        eq([canUndock('loading'), canUndock('shown'), canUndock('failed'), canUndock('consent'), canUndock('blocked'), canUndock('closed')],
           [true, true, true, false, false, false], '„Abdocken“ nur, wenn etwas angezeigt wird (wie ArtifactViewSession.Undock)');
        const words = Object.fromEntries(['back', 'browser', 'undock', 'dock', 'consent', 'reload', 'detached'].map(k => [k, VIEW_TEXT[k]]));
        eq(words, { back: 'Liste', browser: 'Im Browser öffnen', undock: 'Abdocken', dock: 'Andocken', consent: 'Weiter',
           reload: 'Neu laden', detached: 'Im eigenen Fenster' }, 'Knöpfe nur als Wörter, das Symbol steht im eigenen Element (P-14)');
        eq(VIEW_ICONS, { back: 'back', browser: 'external', undock: 'release', dock: 'reframe', reload: 'refresh' }, 'Symbolnamen der Knöpfe');
        eq([VIEW_TEXT.load, VIEW_TEXT.tabsNone, VIEW_TEXT.close, VIEW_TEXT.closeOthers, VIEW_TEXT.closeTab('Plan')],
           ['Laden', 'Keine Reiter', 'Schließen', 'Andere schließen', 'Plan schließen'], 'Texte der Reiterleiste (Mehrere Artefakte, Task 5)');
        """);

    // nur key, title, phase und reason kommen aus der Nachricht, nie ein Link.
    [Fact]
    public void Reiter_aus_artifact_tabs_ohne_Link() => JsModule.Load("artifact-view-policy.js").Check("""
        const s = artifactTabsState({ type: 'artifact-tabs', front: 'b', tabs: [
          { key: 'a', title: 'Eins', phase: 'shown', reason: null, url: 'https://claude.ai/artifact/x' },
          { key: 'b', title: 7, phase: 'seltsam', reason: '' }, { key: '', title: 'ohne' }, { key: 'a', title: 'doppelt' }, null, 5 ] });
        eq(s, { front: 'b', tabs: [{ key: 'a', title: 'Eins', phase: 'shown', reason: null },
          { key: 'b', title: '', phase: 'not-loaded', reason: null }] }, 'Felder gefiltert, Unbekanntes wird „nicht geladen“, Doppelte entfallen');
        eq(artifactTabsState({ front: 'zz', tabs: [{ key: 'q', title: 'Q', phase: 'failed', reason: 'crashed' }] }),
           { front: 'q', tabs: [{ key: 'q', title: 'Q', phase: 'failed', reason: 'crashed' }] }, 'unbekannter vorderer: der erste');
        eq([artifactTabsState(null), artifactTabsState({ tabs: 'x' })], [{ front: null, tabs: [] }, { front: null, tabs: [] }], 'leer');
        eq(['not-loaded', 'consent', 'loading', 'shown', 'failed', 'blocked', 'x'].map(p => tabMark(p).symbol),
           ['\uEA3A', '', '', '', '', '', '\uEA3A'], 'Symbole: Codepunkte der Symbolschrift (R-RB3)');
        eq(['loading', 'shown', 'blocked'].map(p => tabMark(p).word), ['lädt', '', 'gesperrt'], 'Wörter');
        """);

    // Tooltip mit Zustand, Hilfetexte, Symbole nur als Codepunkte der Symbolschrift.
    [Fact]
    public void Tooltip_Texte_und_Symbole_der_Leiste() => Check("""
        eq(['not-loaded', 'loading', 'failed', 'blocked', 'consent', 'shown'].map(p => tabTooltip('Plan', p)),
           ['Plan – nicht geladen', 'Plan – lädt', 'Plan – Fehler', 'Plan – gesperrt', 'Plan – wartet auf Bestätigung', 'Plan'], 'Tooltip nennt den Zustand');
        eq([VIEW_TEXT.notLoaded, VIEW_TEXT.tabsNoneHelp],
           ['Noch nicht geladen. Der Reiter lädt erst, wenn du auf „Laden“ drückst.', 'Öffne ein Artefakt im Bereich „Artefakte“.'], 'Hilfetexte');
        eq(TAB_CLOSE_SYMBOL, '', 'Schließen-Symbol aus der Symbolschrift');
        // P-14: Texte, die weiterwandern (Menü, Tooltip, aria-label), tragen kein Zeichen der Oberfläche (plainWords streicht sie).
        const plain = Object.values(VIEW_TEXT).filter(v => typeof v === 'string').concat([VIEW_TEXT.closeTab('Plan')]);
        eq(plain.filter(t => plainWords(t) !== t.trim()), [], 'VIEW_TEXT ohne Zeichen');
        eq(['not-loaded', 'loading', 'failed', 'blocked', 'consent', 'shown'].map(p => tabTooltip('Plan', p)).filter(t => plainWords(t) !== t), [], 'Tooltips ohne Zeichen');
        const all = ['not-loaded', 'consent', 'loading', 'failed', 'blocked'].map(p => tabMark(p).symbol).concat([TAB_CLOSE_SYMBOL]);
        eq(all.every(s => s.length === 1 && s.charCodeAt(0) >= 0xE000 && s.charCodeAt(0) <= 0xF8FF), true, 'alle im privaten Bereich der Symbolschrift');
        """);

    /// <summary>Wörter der Anzeige, Zustände und Reiter in Englisch; Titel ohne Eintrag bleibt „claude.ai“.</summary>
    [Fact]
    public void Texte_englisch() => JsModule.LoadWithQuery("?lang=en", "artifact-view-policy.js").Check("""
        eq(['back', 'browser', 'undock', 'dock', 'consent', 'reload', 'loading', 'detached'].map(k => VIEW_TEXT[k]),
           ['Back', 'Open in browser', 'Undock', 'Dock', 'Continue', 'Reload', 'Loading…', 'In its own window'], 'Knöpfe');
        eq([VIEW_TEXT.load, VIEW_TEXT.tabsNone, VIEW_TEXT.close, VIEW_TEXT.closeOthers, VIEW_TEXT.closeTab('Plan'), VIEW_TEXT.tabList],
           ['Load', 'No tabs', 'Close', 'Close others', 'Close Plan', 'Tabs of the claude.ai view'], 'Reiterleiste');
        eq([VIEW_TEXT.notLoaded, VIEW_TEXT.tabsNoneHelp, VIEW_TEXT.alreadyOpen],
           ['Not loaded yet. The tab loads only when you press "Load".', 'Open an artifact in the "Artifacts" area.',
            'This artifact is already open: on the right, in the claude.ai view.'], 'Hilfetexte');
        eq(stateView('failed', 'crashed').text, 'The view has crashed.', 'Absturz');
        eq(stateView('failed', null).text, 'The page could not be loaded.', 'Laden gescheitert');
        eq(stateView('loading', null).text, 'claude.ai is loading…', 'lädt');
        eq(stateView('consent', null).text.startsWith('You sign in to claude.ai directly.'), true, 'Hinweis vor der Anmeldung');
        eq(['folder', 'debug-switch', 'unreadable', null].map(r => stateView('blocked', r).text),
           ['View blocked: foreign data folder. The artifact opens in the browser.',
            'View blocked: debug switch in the browser process. The artifact opens in the browser.',
            'View blocked: check not possible. The artifact opens in the browser.',
            'View blocked: check not possible. The artifact opens in the browser.'], 'Gründe der Sperre');
        eq(['not-loaded', 'loading', 'failed', 'blocked', 'consent', 'shown'].map(p => tabTooltip('Plan', p)),
           ['Plan – not loaded', 'Plan – loading', 'Plan – error', 'Plan – blocked', 'Plan – waiting for confirmation', 'Plan'], 'Tooltip nennt den Zustand');
        eq([viewTitle(null), viewTitle({ title: '' }), viewTitle({ title: 'Plan' })], ['claude.ai', 'claude.ai', 'Plan'], 'Titel: die Marke bleibt');
        """);
}
