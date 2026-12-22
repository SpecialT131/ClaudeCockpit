// CentralDom.cs – Schein-Gerüst der Seite der Zentrale (central.html) für CentralPageTests und CentralStartTests
// Zweck: baut im Schein-DOM (AgentWindowDom.FakeDom) die Elemente mit den Kennungen, die central-page.js und central-start.js
//        über byId lesen – dieselben Kennungen, Rollen und Segmente wie central.html (PageMarkupTests.Central.cs hält das Markup
//        fest). Dazu eine Schein-Bridge (createBridge mit Rekorder), Host-Nachrichten über host(type, fields), Zeilen wie vom
//        Host und das Öffnen der Seite (open). Uhr: FakeDom (10:10 UTC am 21.10.2026, in
//        Europe/Berlin 12:10); iso(s) = Sekunden ab 10:00 UTC.
//        dritter Reiter „Aufgaben“ (#central-tab-tasks mit Zahl und Punkt) und sein Bereich
//        #central-panel-tasks mit dem festen Gerüst aus central.html (Kopf, Leisten, Werkzeugleiste, Platz des Fahrplans, Liste,
//        Detail, Formularplatz); der Knopf „Aufgaben“ der Kopfzeile ist weg; allowed spiegelt die Tür:
//        central-task-continue und die zehn task-* des Bereichs, ohne central-tasks-open.
//        Rollfläche #central-tasks-scroll um Kopf, Teilung und leeren Zustand; die Ausführerzeile
//        startet sichtbar.
//        pointerClick(target, detail) – Mausweg wie im Browser mit Klickzahl.
//        die Rückfrage vor dem Löschen einer Aufgabe #central-tasks-confirm (Titel, Text, „Löschen“, „Abbrechen“)
//        in der App nach dem Dialog „Voraussetzungen“ wie central.html.
//        vierter Reiter „Artefakte“ #central-tab-artifacts zwischen „Dateien“ und
//        „Aufgaben“ (mit Zahl, ohne Punkt) und sein Bereich #central-panel-artifacts mit dem festen Gerüst aus central.html (Kopf,
//        Quellen- und Lesezeile, Leisten, Werkzeugleiste mit Suchfeld, Sortierung und Schalter, Liste, Detail, leerer Zustand);
//        allowed spiegelt die Tür mit archive-search und artifact-open-browser.
//        die Gruppe „In Gesprächen“ #central-talks im Band zwischen Liste und Ansage (Kopf mit #central-talks-count,
//        listbox #central-talks-list, Hinweise #central-talks-notes, Ansage #central-talks-live) wie central.html.
//        fünfter Reiter „Statistik“ #central-tab-stats (E9D2, ohne Zahl und Punkt) und sein Bereich
//        #central-panel-stats mit dem festen Gerüst aus central.html (Rollfläche, Kopf mit h1 und Chips, Quellen- und Zählzeile, Leisten,
//        Sprungleiste, Inhalt mit drei stillen Platzhaltern, leerem Zustand und Abschnitten).
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

internal static class CentralDom
{
    /// <summary>Gerüst wie central.html (nach FakeDom).</summary>
    public const string Build = """
        const app = node('div', 'app', 'app wb-app');
        const head = node('header', 'central-head', 'wb-head');
        const searchBox = node('div', 'central-search-box', 'wb-search');
        const search = node('input', 'central-search', 'wb-search__input');
        const searchKbd = node('span', 'central-search-kbd', 'wb-kbd');
        const searchClear = node('button', 'central-search-clear', 'wb-iconbtn'); searchClear.hidden = true;
        searchBox.append(search, searchKbd, searchClear);
        const seg = (id, values, labels) => {
          const g = node('div', id, 'wb-seg');
          g.setAttribute('role', 'radiogroup');
          values.forEach((v, i) => {
            const b = node('button', null, 'wb-seg__opt');
            b.setAttribute('role', 'radio'); b.setAttribute('aria-checked', 'false'); b.setAttribute('tabindex', '-1');
            b.dataset.value = v; b.append(labels[i]); g.append(b);
          });
          return g;
        };
        const period = seg('central-period', ['today', '7d', '30d', 'all'], ['Heute', '7 Tage', '30 Tage', 'Alle']);
        const onlyActive = node('button', 'central-only-active', 'wb-switch'); onlyActive.setAttribute('role', 'switch'); onlyActive.setAttribute('aria-checked', 'false');
        const badge = node('button', 'central-badge', 'wb-badge'); badge.hidden = true;
        const badgeText = node('span', 'central-badge-text', 'wb-badge__text');
        const badgeCount = node('span', 'central-badge-count', 'wb-badge__count');
        badge.append(badgeText, badgeCount);
        // Knopf „claude.ai-Reiter“ („Mehrere Artefakte“, Task 5): verborgen, bis Anzeige und gemerkte Reiter da sind.
        const artifactTabsBtn = node('button', 'central-artifact-tabs', 'wb-iconbtn'); artifactTabsBtn.hidden = true;
        artifactTabsBtn.setAttribute('aria-label', 'claude.ai-Reiter öffnen'); artifactTabsBtn.setAttribute('title', 'claude.ai-Reiter');
        const refresh = node('button', 'central-refresh', 'wb-iconbtn');
        const gear = node('button', 'central-settings', 'wb-iconbtn'); gear.setAttribute('aria-haspopup', 'menu');
        const updateBtn = node('button', 'central-update', 'wb-iconbtn wb-iconbtn--update'); updateBtn.hidden = true;
        updateBtn.append(node('span', null, 'wb-icon'), node('span', null, 'wb-update__text'));
        head.append(searchBox, period, onlyActive, badge, artifactTabsBtn, refresh, updateBtn, gear);
        const prereq = node('div', 'central-prereq', 'wb-prereq-zone');
        const areas = node('div', 'central-areas', 'wb-areas');
        const tabSessions = node('button', 'central-tab-sessions', 'wb-tab'); tabSessions.setAttribute('role', 'tab');
        tabSessions.setAttribute('aria-selected', 'true'); tabSessions.setAttribute('tabindex', '0');
        const tabFiles = node('button', 'central-tab-files', 'wb-tab'); tabFiles.setAttribute('role', 'tab');
        tabFiles.setAttribute('aria-selected', 'false'); tabFiles.setAttribute('tabindex', '-1'); tabFiles.setAttribute('aria-disabled', 'true');
        const tabTasks = node('button', 'central-tab-tasks', 'wb-tab'); tabTasks.setAttribute('role', 'tab');
        tabTasks.setAttribute('aria-selected', 'false'); tabTasks.setAttribute('tabindex', '-1'); tabTasks.setAttribute('aria-label', 'Aufgaben');
        const tabTasksCount = node('span', null, 'wb-count'); tabTasksCount.setAttribute('aria-hidden', 'true'); tabTasksCount.hidden = true;
        const tabTasksDot = node('span', null, 'wb-dot'); tabTasksDot.setAttribute('aria-hidden', 'true'); tabTasksDot.hidden = true;
        tabTasks.append('Aufgaben', tabTasksCount, tabTasksDot);
        // Reiter „Artefakte“ (Zentrale 7c-1, Task 7; G4 a): zwischen „Dateien“ und „Aufgaben“, nie gesperrt, Zahl ohne Punkt.
        const tabArtifacts = node('button', 'central-tab-artifacts', 'wb-tab'); tabArtifacts.setAttribute('role', 'tab');
        tabArtifacts.setAttribute('aria-selected', 'false'); tabArtifacts.setAttribute('tabindex', '-1'); tabArtifacts.setAttribute('aria-label', 'Artefakte');
        const tabArtifactsCount = node('span', null, 'wb-count'); tabArtifactsCount.setAttribute('aria-hidden', 'true'); tabArtifactsCount.hidden = true;
        tabArtifacts.append('Artefakte', tabArtifactsCount);
        // Reiter „Statistik“ (Zentrale 7d, Task 10; Nachtrag 4.1): fünfter und letzter, nie gesperrt, ohne Zahl und Punkt.
        const tabStats = node('button', 'central-tab-stats', 'wb-tab'); tabStats.setAttribute('role', 'tab');
        tabStats.setAttribute('aria-selected', 'false'); tabStats.setAttribute('tabindex', '-1'); tabStats.setAttribute('aria-controls', 'central-panel-stats');
        const tabStatsIcon = node('span', null, 'wb-icon'); tabStatsIcon.setAttribute('aria-hidden', 'true'); tabStatsIcon.append('');
        tabStats.append(tabStatsIcon, 'Statistik');
        areas.append(tabSessions, tabFiles, tabArtifacts, tabTasks, tabStats);
        const panel = node('div', 'central-panel', 'wb-panel');
        const band = node('nav', 'central-band', 'wb-band');
        const order = seg('central-order', ['project', 'time'], ['Nach Projekt', 'Nach Zeit']);
        const listEl = node('div', 'central-list', 'wb-list');
        const notes = node('div', 'central-notes', 'wb-band__notes');
        const openFolder = node('button', 'central-open-folder', 'wb-rowbtn');
        const quotaToggle = node('button', 'central-quota-toggle', 'wb-rowbtn'); quotaToggle.setAttribute('aria-expanded', 'true');
        const quotaSum = node('span', 'central-quota-sum', 'wb-quota__sum'); quotaToggle.append('Kontingent', quotaSum);
        const quotaBody = node('div', 'central-quota-body', 'wb-quota__body');
        const versionEl = node('p', 'central-version', 'wb-band__version'); versionEl.hidden = true;
        const bandLive = node('span', 'central-band-live', 'visually-hidden'); bandLive.setAttribute('role', 'status');
        // Gruppe „In Gesprächen“ (Zentrale 7c-1, Task 9; Nachtrag 5.2): zwischen Liste und Hinweisen, verborgen ohne Suchtext.
        const tkZone = node('section', 'central-talks', 'wb-hits'); tkZone.hidden = true; tkZone.setAttribute('aria-labelledby', 'central-talks-title');
        const tkHead = node('div', null, 'wb-hits__head');
        const tkIcon = node('span', null, 'wb-icon'); tkIcon.setAttribute('aria-hidden', 'true'); tkIcon.append('\uE721');
        const tkTitle = node('h2', 'central-talks-title', 'wb-hits__title'); tkTitle.append('In Gesprächen');
        const tkCount = node('span', 'central-talks-count', 'wb-hits__n');
        tkHead.append(tkIcon, tkTitle, tkCount);
        const tkList = node('ul', 'central-talks-list', 'wb-hits__list'); tkList.setAttribute('role', 'listbox');
        tkList.setAttribute('aria-label', 'Treffer in Gesprächen'); tkList.hidden = true;
        const tkNotes = node('div', 'central-talks-notes', 'wb-hits__notes');
        const tkLive = node('span', 'central-talks-live', 'visually-hidden'); tkLive.setAttribute('role', 'status');
        tkZone.append(tkHead, tkList, tkNotes, tkLive);
        band.append(order, listEl, tkZone, bandLive, notes, openFolder, quotaToggle, quotaBody, versionEl);
        const pane = node('div', 'central-panel-sessions', 'wb-detail-pane');
        const detail = node('main', 'central-detail', 'wb-detail'); detail.setAttribute('tabindex', '-1');
        pane.append(detail);
        const paneFiles = node('div', 'central-panel-files', 'wb-detail-pane'); paneFiles.hidden = true;
        const filesMain = node('main', 'central-files', 'wb-detail wb-detail--files'); filesMain.setAttribute('tabindex', '-1');
        paneFiles.append(filesMain);
        // Bereich „Aufgaben“ (Teil 7b, Task 7): festes Gerüst wie central.html.
        const paneTasks = node('div', 'central-panel-tasks', 'wb-detail-pane'); paneTasks.hidden = true;
        paneTasks.setAttribute('role', 'tabpanel');
        const tasksMain = node('main', 'central-tasks-area', 'wb-detail wb-tarea'); tasksMain.setAttribute('tabindex', '-1');
        const tasksTop = node('div', 'central-tasks-top', 'wb-tarea__top');
        const tasksHead = node('div', null, 'wb-tarea__head');
        const tasksTitle = node('h1', 'central-tasks-title', 'wb-tarea__title'); tasksTitle.append('Aufgaben');
        tasksTitle.setAttribute('aria-describedby', 'central-tasks-chips');
        const tasksChips = node('span', 'central-tasks-chips', 'wb-chips wb-tarea__chips');
        const tasksNew = node('button', 'central-tasks-new', 'wb-btn wb-btn--primary');
        const tasksNewLabel = node('span', null, 'wb-btn__label'); tasksNewLabel.append('Neue Aufgabe'); tasksNew.append(tasksNewLabel);
        tasksHead.append(tasksTitle, tasksChips, tasksNew);
        const tasksRunner = node('p', 'central-tasks-runner', 'wb-tarea__runner');
        const tasksBars = node('div', 'central-tasks-bars', 'wb-tarea__bars');
        const tasksToolbar = node('div', 'central-tasks-toolbar', 'wb-tarea__bar');
        const tasksFilter = node('div', 'central-tasks-filter', 'wb-seg wb-tarea__filter'); tasksFilter.setAttribute('role', 'radiogroup');
        [['all', 'Alle'], ['active', 'Aktiv'], ['paused', 'Pausiert'], ['review', 'Bitte prüfen']].forEach(([v, l], i) => {
          const b = node('button', null, 'wb-seg__opt');
          b.setAttribute('role', 'radio'); b.setAttribute('aria-checked', i === 0 ? 'true' : 'false'); b.setAttribute('tabindex', i === 0 ? '0' : '-1');
          b.dataset.filter = v;
          if (v === 'review') { const w = node('span', null, 'wb-icon wb-tarea__warn'); w.setAttribute('aria-hidden', 'true'); w.hidden = true; b.append(w); }
          const n = node('span', null, 'wb-tarea__n'); n.setAttribute('aria-hidden', 'true');
          b.append(l, n); tasksFilter.append(b);
        });
        const tasksSearchBox = node('div', null, 'wb-search wb-tarea__search'); tasksSearchBox.setAttribute('role', 'search');
        const tasksSearch = node('input', 'central-tasks-search', 'wb-search__input');
        const tasksSearchClear = node('button', 'central-tasks-search-clear', 'wb-iconbtn wb-iconbtn--small'); tasksSearchClear.hidden = true;
        tasksSearchBox.append(tasksSearch, tasksSearchClear);
        tasksToolbar.append(tasksFilter, tasksSearchBox);
        const tasksPlanSlot = node('div', 'central-tasks-plan-slot', 'wb-tarea__plan'); tasksPlanSlot.hidden = true;
        tasksTop.append(tasksHead, tasksRunner, tasksBars, tasksToolbar, tasksPlanSlot);
        const tasksSplit = node('div', 'central-tasks-split', 'wb-tarea__split');
        const tasksListScroll = node('div', 'central-tasks-list-scroll', 'wb-tarea__list');
        const tasksLoading = node('div', 'central-tasks-loading', 'wb-tarea__loading');
        for (let i = 0; i < 6; i++) { const s = node('div', null, 'wb-tarea__skel'); s.setAttribute('aria-hidden', 'true'); tasksLoading.append(s); }
        const tasksLoadingText = node('span', null, 'visually-hidden'); tasksLoadingText.setAttribute('role', 'status');
        tasksLoadingText.append('Aufgaben werden gelesen …'); tasksLoading.append(tasksLoadingText);
        const tasksTree = node('ul', 'central-tasks-tree', 'wb-tarea__tree'); tasksTree.setAttribute('role', 'tree');
        tasksTree.setAttribute('aria-label', 'Aufgaben und Läufe'); tasksTree.setAttribute('aria-busy', 'true');
        const tasksEmpty = node('div', 'central-tasks-empty', 'wb-tarea__empty'); tasksEmpty.hidden = true;
        const tasksSub = node('p', 'central-tasks-sub', 'wb-tarea__sub'); tasksSub.hidden = true; tasksSub.setAttribute('role', 'presentation');
        const tasksSubText = node('span', 'central-tasks-sub-text');
        const tasksSubButton = node('button', null, 'wb-linkbtn'); tasksSubButton.dataset.act = 'all-projects'; tasksSubButton.append('Alle Projekte zeigen');
        tasksSub.append(tasksSubText, ' ', tasksSubButton);
        tasksListScroll.append(tasksLoading, tasksTree, tasksEmpty, tasksSub);
        const tasksDetail = node('div', 'central-tasks-detail', 'wb-tarea__detail'); tasksDetail.setAttribute('tabindex', '-1');
        const tasksForm = node('div', 'central-tasks-form', 'wb-tarea__form'); tasksForm.hidden = true;
        tasksSplit.append(tasksListScroll, tasksDetail, tasksForm);
        const tasksWide = node('div', 'central-tasks-wide', 'wb-tarea__wide'); tasksWide.hidden = true;
        const tasksScroll = node('div', 'central-tasks-scroll', 'wb-tarea__scroll');
        tasksScroll.append(tasksTop, tasksSplit, tasksWide);
        tasksMain.append(tasksScroll);
        paneTasks.append(tasksMain);
        // Bereich „Artefakte“ (Zentrale 7c-1, Task 7): festes Gerüst wie central.html.
        const paneArtifacts = node('div', 'central-panel-artifacts', 'wb-detail-pane'); paneArtifacts.hidden = true;
        paneArtifacts.setAttribute('role', 'tabpanel');
        const artMain = node('main', 'central-artifacts-area', 'wb-detail wb-artarea'); artMain.setAttribute('tabindex', '-1');
        const artScroll = node('div', 'central-artifacts-scroll', 'wb-artarea__scroll');
        const artTop = node('div', 'central-artifacts-top', 'wb-artarea__top');
        const artHead = node('div', null, 'wb-artarea__head');
        const artTitle = node('h1', 'central-artifacts-title', 'wb-artarea__title'); artTitle.append('Artefakte');
        artTitle.setAttribute('aria-describedby', 'central-artifacts-chips');
        const artChips = node('span', 'central-artifacts-chips', 'wb-chips wb-artarea__chips');
        artHead.append(artTitle, artChips);
        const artSource = node('p', 'central-artifacts-source', 'wb-artarea__src');
        artSource.append('Aus den Sitzungen auf diesem Rechner; Titel und „gelöscht“ nach ihrem letzten Stand.');
        const artRead = node('div', 'central-artifacts-reading', 'wb-artarea__read'); artRead.hidden = true;
        const artReadText = node('span', 'central-artifacts-reading-text', 'wb-artarea__readtext');
        const artReadBar = node('div', 'central-artifacts-reading-bar', 'wb-progress wb-artarea__progress');
        artReadBar.setAttribute('role', 'progressbar'); artReadBar.setAttribute('aria-label', 'Nachlesen');
        artReadBar.setAttribute('aria-valuemin', '0'); artReadBar.setAttribute('aria-valuemax', '100');
        artReadBar.append(node('i', null, 'wb-progress__fill'));
        artRead.append(artReadText, artReadBar);
        const artBars = node('div', 'central-artifacts-bars', 'wb-artarea__bars');
        const artToolbar = node('div', 'central-artifacts-toolbar', 'wb-artarea__bar');
        const artSearchBox = node('div', null, 'wb-search wb-artarea__search'); artSearchBox.setAttribute('role', 'search');
        const artSearch = node('input', 'central-artifacts-search', 'wb-search__input');
        const artSearchClear = node('button', 'central-artifacts-search-clear', 'wb-iconbtn wb-iconbtn--small'); artSearchClear.hidden = true;
        artSearchBox.append(artSearch, artSearchClear);
        const artSort = node('div', 'central-artifacts-sort', 'wb-seg wb-artarea__sort'); artSort.setAttribute('role', 'radiogroup');
        artSort.setAttribute('aria-label', 'Sortierung');
        [['recent', 'Zuletzt'], ['name', 'Name'], ['created', 'Erstellt']].forEach(([v, l], i) => {
          const b = node('button', null, 'wb-seg__opt');
          b.setAttribute('role', 'radio'); b.setAttribute('aria-checked', i === 0 ? 'true' : 'false'); b.setAttribute('tabindex', i === 0 ? '0' : '-1');
          b.dataset.sort = v; b.append(l); artSort.append(b);
        });
        const artDeleted = node('button', 'central-artifacts-deleted', 'wb-switch wb-artarea__deleted'); artDeleted.hidden = true;
        artDeleted.setAttribute('role', 'switch'); artDeleted.setAttribute('aria-checked', 'false');
        const artDeletedTrack = node('span', null, 'wb-switch__track'); artDeletedTrack.setAttribute('aria-hidden', 'true');
        const artDeletedN = node('span', null, 'wb-artarea__n'); artDeletedN.setAttribute('aria-hidden', 'true');
        artDeleted.append(artDeletedTrack, 'Gelöschte zeigen', artDeletedN);
        artToolbar.append(artSearchBox, artSort, artDeleted);
        artTop.append(artHead, artSource, artRead, artBars, artToolbar);
        const artSplit = node('div', 'central-artifacts-split', 'wb-artarea__split');
        const artListScroll = node('div', 'central-artifacts-list-scroll', 'wb-artarea__list');
        const artLoading = node('div', 'central-artifacts-loading', 'wb-artarea__loading');
        for (let i = 0; i < 6; i++) { const s = node('div', null, 'wb-artarea__skel'); s.setAttribute('aria-hidden', 'true'); artLoading.append(s); }
        const artLoadingText = node('span', null, 'visually-hidden'); artLoadingText.setAttribute('role', 'status');
        artLoadingText.append('Artefakte werden gelesen …'); artLoading.append(artLoadingText);
        const artTree = node('ul', 'central-artifacts-tree', 'wb-artarea__tree'); artTree.setAttribute('role', 'tree');
        artTree.setAttribute('aria-label', 'Artefakte und Bezüge'); artTree.setAttribute('aria-busy', 'true');
        const artEmpty = node('div', 'central-artifacts-empty', 'wb-artarea__empty'); artEmpty.hidden = true;
        const artSub = node('p', 'central-artifacts-sub', 'wb-artarea__sub'); artSub.hidden = true; artSub.setAttribute('role', 'presentation');
        const artSubText = node('span', 'central-artifacts-sub-text');
        const artSubAct = node('button', 'central-artifacts-sub-act', 'wb-linkbtn'); artSubAct.dataset.act = 'all-projects'; artSubAct.append('Alle Projekte zeigen');
        artSub.append(artSubText, ' ', artSubAct);
        artListScroll.append(artLoading, artTree, artEmpty, artSub);
        const artDetail = node('div', 'central-artifacts-detail', 'wb-artarea__detail'); artDetail.setAttribute('tabindex', '-1');
        artSplit.append(artListScroll, artDetail);
        const artWide = node('div', 'central-artifacts-wide', 'wb-artarea__wide'); artWide.hidden = true;
        artScroll.append(artTop, artSplit, artWide);
        artMain.append(artScroll);
        paneArtifacts.append(artMain);
        // Bereich „Statistik“ (Zentrale 7d, Task 10; Nachtrag 4.4, 4.5, 4.14): festes Gerüst wie central.html.
        const paneStats = node('div', 'central-panel-stats', 'wb-detail-pane'); paneStats.hidden = true;
        paneStats.setAttribute('role', 'tabpanel');
        const statsMain = node('main', 'central-stats-area', 'wb-detail wb-statarea');
        const statsScroll = node('div', 'central-stats-scroll', 'wb-statarea__scroll'); statsScroll.setAttribute('tabindex', '-1');
        const statsTop = node('div', 'central-stats-top', 'wb-statarea__top');
        const statsHead = node('div', null, 'wb-statarea__head');
        const statsTitle = node('h1', 'central-stats-title', 'wb-statarea__title'); statsTitle.append('Statistik');
        statsTitle.setAttribute('tabindex', '-1'); statsTitle.setAttribute('aria-describedby', 'central-stats-chips');
        const statsChips = node('span', 'central-stats-chips', 'wb-chips wb-statarea__chips');
        statsHead.append(statsTitle, statsChips);
        const statsSource = node('p', 'central-stats-source', 'wb-statarea__src');
        const statsRead = node('div', 'central-stats-reading', 'wb-statarea__read'); statsRead.hidden = true;
        const statsReadText = node('span', 'central-stats-reading-text', 'wb-statarea__readtext');
        const statsReadBar = node('div', 'central-stats-reading-bar', 'wb-progress wb-statarea__progress');
        statsReadBar.setAttribute('role', 'progressbar'); statsReadBar.setAttribute('aria-label', 'Zählen');
        statsReadBar.setAttribute('aria-valuemin', '0'); statsReadBar.setAttribute('aria-valuemax', '100');
        statsReadBar.append(node('i', null, 'wb-progress__fill'));
        statsRead.append(statsReadText, statsReadBar);
        const statsBars = node('div', 'central-stats-bars', 'wb-statarea__bars');
        statsTop.append(statsHead, statsSource, statsRead, statsBars);
        const statsJump = node('div', 'central-stats-jump', 'wb-statarea__nav'); statsJump.hidden = true;
        statsJump.setAttribute('role', 'toolbar'); statsJump.setAttribute('aria-label', 'Abschnitte');
        const statsBody = node('div', 'central-stats-body', 'wb-statarea__in'); statsBody.setAttribute('aria-busy', 'true');
        const statsLoading = node('div', 'central-stats-loading', 'wb-statarea__loading');
        for (const tall of [false, true, true]) {
          const s = node('div', null, tall ? 'wb-statarea__skel wb-statarea__skel--tall' : 'wb-statarea__skel'); s.setAttribute('aria-hidden', 'true'); statsLoading.append(s);
        }
        const statsLoadingText = node('span', null, 'visually-hidden'); statsLoadingText.setAttribute('role', 'status');
        statsLoadingText.append('Statistik wird gelesen …'); statsLoading.append(statsLoadingText);
        const statsEmpty = node('div', 'central-stats-empty', 'wb-statarea__empty'); statsEmpty.hidden = true;
        const statsSections = node('div', 'central-stats-sections', 'wb-statarea__sections'); statsSections.hidden = true;
        statsBody.append(statsLoading, statsEmpty, statsSections);
        statsScroll.append(statsTop, statsJump, statsBody);
        statsMain.append(statsScroll);
        paneStats.append(statsMain);
        const toasts = node('div', 'central-toasts', 'wb-toasts wb-glass banner-stack'); toasts.setAttribute('role', 'status');
        panel.append(band, pane, paneFiles, paneArtifacts, paneTasks, paneStats, toasts);
        const dialog = node('div', 'central-dialog', 'wb-scrim'); dialog.hidden = true;
        const dialogBox = node('div', 'central-dialog-box', 'wb-dialog wb-glass');
        const dialogChecking = node('p', 'central-dialog-checking'); dialogChecking.hidden = true;
        const dialogList = node('ul', 'central-dialog-list', 'wb-req');
        const dialogRecheck = node('button', 'central-dialog-recheck', 'wb-btn');
        const dialogClose = node('button', 'central-dialog-close', 'wb-btn wb-btn--primary');
        dialogBox.append(dialogChecking, dialogList, dialogRecheck, dialogClose);
        dialog.append(dialogBox);
        const drop = node('div', 'central-drop', 'wb-drop'); drop.hidden = true;
        const dropIcon = node('span', 'central-drop-icon', 'wb-icon');
        const dropTitle = node('b', 'central-drop-title', 'wb-drop__title'); dropTitle.append('Ordner hier ablegen');
        const dropText = node('span', 'central-drop-text', 'wb-drop__text'); dropText.append('Claude beginnt darin eine neue Sitzung.');
        drop.append(dropIcon, dropTitle, dropText);
        // Rückfrage vor dem Löschen einer Aufgabe (Teil 7b, Task 8; Gestaltungsnachtrag 4.9): Glas über --wb-scrim in der App.
        const tasksConfirm = node('div', 'central-tasks-confirm', 'wb-scrim wb-tarea__confirm'); tasksConfirm.hidden = true;
        const tasksConfirmBox = node('div', null, 'wb-dialog wb-glass wb-tarea__dialog');
        tasksConfirmBox.setAttribute('role', 'alertdialog'); tasksConfirmBox.setAttribute('aria-modal', 'true');
        tasksConfirmBox.setAttribute('aria-labelledby', 'central-tasks-confirm-title'); tasksConfirmBox.setAttribute('aria-describedby', 'central-tasks-confirm-text');
        const tasksConfirmTitle = node('h2', 'central-tasks-confirm-title', 'wb-dialog__title');
        const tasksConfirmText = node('p', 'central-tasks-confirm-text', 'wb-dialog__text');
        const tasksConfirmFoot = node('div', null, 'wb-dialog__foot');
        const tasksConfirmYes = node('button', 'central-tasks-confirm-yes', 'wb-btn wb-tarea__danger');
        const tasksConfirmYesLabel = node('span', null, 'wb-btn__label'); tasksConfirmYesLabel.append('Löschen'); tasksConfirmYes.append(tasksConfirmYesLabel);
        const tasksConfirmNo = node('button', 'central-tasks-confirm-no', 'wb-btn wb-btn--primary');
        const tasksConfirmNoLabel = node('span', null, 'wb-btn__label'); tasksConfirmNoLabel.append('Abbrechen'); tasksConfirmNo.append(tasksConfirmNoLabel);
        tasksConfirmFoot.append(tasksConfirmYes, tasksConfirmNo);
        tasksConfirmBox.append(tasksConfirmTitle, tasksConfirmText, tasksConfirmFoot);
        tasksConfirm.append(tasksConfirmBox);
        const editorChoiceRoot = node('div', 'editor-choice', 'editor-choice'); editorChoiceRoot.hidden = true;
        editorChoiceRoot.setAttribute('role', 'dialog'); editorChoiceRoot.setAttribute('aria-modal', 'true');
        // Update-Funktion Teil 2, Task 9: Knopf neben ⚙ (verborgen bis „bereit“) und Wurzel des Dialogs wie central.html.
        const updateRoot = node('div', 'update-dialog', 'update-dialog'); updateRoot.hidden = true;
        updateRoot.setAttribute('role', 'dialog'); updateRoot.setAttribute('aria-modal', 'true');
        app.append(head, prereq, areas, panel, dialog, tasksConfirm, editorChoiceRoot, updateRoot, drop);
        document.body.append(app);
        const byId = id => document.getElementById(id);

        """;

    /// <summary>Bridge, Host, Daten und Öffnen der Seite (nach Build).</summary>
    public const string Rig = """
        const posted = [];
        const bridge = createBridge(json => posted.push(json));
        const sent = () => posted.map(j => JSON.parse(j));
        const types = () => sent().map(m => m.type);
        const last = type => sent().filter(m => m.type === type).slice(-1)[0] ?? null;
        const count = type => sent().filter(m => m.type === type).length;
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));
        const dropped = [];
        const webview = { postMessageWithAdditionalObjects: (json, files) => dropped.push([JSON.parse(json), files]) };
        const win = { listeners: {}, addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); },
          fire(type) { for (const fn of this.listeners[type] ?? []) fn({ type }); } };
        const themes = [];
        let theme = 'system';
        const iso = s => new Date(BASE + s * 1000).toISOString();
        const G = n => `0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d${String(n).padStart(2, '0')}`;
        const row = (id, f = {}) => ({ sessionId: id, source: 'past', open: 'notOpen', cwd: 'C:\\Projekte\\Alpha', title: 'Titel ' + id,
          state: 'ended', waitingFor: null, lastActivity: iso(-3600), pid: null, context: null, model: null, effort: null,
          backgroundId: null, endHint: null, attached: false, endedCockpit: false, ...f });
        const folder = (path, f = {}) => ({ path, name: path.split('\\').pop(), branch: null, lastUsed: iso(-7200), exists: true, ...f });
        const okPrereqs = [{ id: 'claude', state: 'ok', detail: '2.1.330 · C:\\x\\claude.exe', hint: null, link: null },
          { id: 'webview2', state: 'ok', detail: '140.0', hint: null, link: null }];
        const state = (sessions, f = {}) => host('central-state', { version: '1.1.0', sessions, folders: [], prerequisites: okPrereqs,
          canStart: true, quota: null, reading: null, agents: 'ok', selected: null, ...f });
        const config = (central = {}, f = {}) => host('config', { terminal: { theme: 'dark' }, sidebar: { artifactsInApp: false, tasksMcp: false },
          central: { listMode: 'project', period: 'all', onlyActive: false, agentsPoll: 60, ...central }, ...f });
        const press = (target, key, f = {}) => target.fire('keydown', { type: 'keydown', key, repeat: false, ctrlKey: false, altKey: false,
          shiftKey: false, metaKey: false, isComposing: false, keyCode: 0, ...f });
        // Taste am Dokument wie aus dem Browser (Ziel: das Element mit dem Fokus).
        const docKey = (key, keyCode, f = {}) => document.fire('keydown', { type: 'keydown', key, keyCode, ctrlKey: false, altKey: false,
          shiftKey: false, metaKey: false, repeat: false, isComposing: false, target: document.activeElement ?? document.body,
          prevented: false, defaultPrevented: false, preventDefault() { this.prevented = true; this.defaultPrevented = true; },
          stopPropagation() {}, ...f });
        // Mausklick wie im Browser (Teil 7b, Task 7, Fix-Runde 2): pointerdown, mousedown, Fokus auf das nächste fokussierbare
        // Element (nur, wenn mousedown nicht verhindert ist), pointerup, mouseup, click – alle mit der Klickzahl detail, die
        // Windows vergibt (2 = zweiter Klick eines Doppelklicks); detail 2 schickt danach dblclick.
        const pointerClick = (target, detail = 1) => {
          const at = { button: 0, buttons: 1, detail, clientX: 500, clientY: 300 };
          target.fire('pointerdown', { ...at });
          const down = target.fire('mousedown', { ...at });
          const focusable = target.closest('[tabindex], button, input, a');
          if (!down.defaultPrevented && focusable) focusable.focus();
          target.fire('pointerup', { ...at, buttons: 0 });
          target.fire('mouseup', { ...at, buttons: 0 });
          target.fire('click', { ...at, buttons: 0 });
          if (detail === 2) target.fire('dblclick', { ...at, buttons: 0 });
        };
        const items = () => walk(listEl, n => n.getAttribute('role') === 'treeitem');
        const rowEl = key => items().find(n => n.dataset.key === key) ?? null;
        const view = () => detail.children[0] ?? null;
        const act = name => walk(detail, n => n.tagName === 'BUTTON' && n.dataset.act === name)[0] ?? null;
        const label = button => button ? text(button, 'wb-btn__label') : null;
        const allowed = ['central-ready', 'central-select', 'central-front', 'central-resume', 'central-new', 'central-continue-last',
          'central-attach', 'central-open-folder', 'central-drop-folder', 'central-hide', 'central-unhide', 'central-reveal', 'central-copy-id',
          'central-messages', 'central-refresh', 'central-prefs', 'central-recheck', 'log', 'set-theme',
          'open-config', 'open-link', 'tasks-mcp', 'artifacts-in-app', 'artifact-view-signout', 'command',
          // Teil 7b, Task 3/7: Bereich „Aufgaben“ (CentralMessages.Accepts, Q-11; Pre-flight K-5) – ohne central-tasks-open
          'central-task-continue', 'task-run-now', 'task-stop', 'task-set-active', 'task-delete', 'task-save', 'task-preview', 'task-allow',
          'task-seen', 'task-detail', 'task-open-folder',
          // Aufgaben-Freigaben, Task 10: Prüf-Dialog (CentralMessages.Accepts); Task 12B: Regelhinweise im Dialog „Erlauben“
          'task-review', 'task-rule-check',
          // Teil 7a-2, Task 6: Rahmen (CentralMessages.Accepts)
          'central-frame-bounds', 'central-side-toggle', 'central-side-front', 'central-side-end', 'central-release', 'central-reframe',
          'central-area', 'central-side-with',
          // Teil 7a-2, Task 8: Bereich „Dateien“ (CentralMessages.Accepts)
          'search', 'preview-open', 'preview-close', 'preview-image', 'git-diff', 'open-file', 'reveal-file', 'editor-chosen',
          'clipboard-write',
          // Zentrale 7c-1, Task 3/7: Suche in Gesprächen und „Im Browser öffnen“ (CentralMessages.Accepts, Q-5; Pre-flight K-3)
          'archive-search', 'artifact-open-browser',
          // Zentrale 7c-2, Task 1/2: „Anzeigen“ (CentralMessages.Accepts; der Host zeigt das Artefakt im Fenster der Anzeige)
          'artifact-view-open',
          // Zentrale 7c-2, Task 1/5: „Im Archiv öffnen“ (CentralMessages.Accepts; der Host öffnet das Archivfenster der Zentrale)
          'archive-agent',
          // Statistik-Hinweise, Task 7/9b: „gesehen“ und „wieder zeigen“ (CentralMessages.Accepts)
          'central-stats-hint',
          // „Mehrere Artefakte“, Task 5: Knopf „claude.ai-Reiter“ (CentralMessages.Accepts nimmt artifact-tab, die Seite sendet nur window)
          'artifact-tab',
          // „Erste Anleitung“, Task 6: Hinweise der Zentrale (CentralMessages.Accepts)
          'guide-request', 'guide-seen', 'guide-reset', 'guide-enabled'];
        const onlyAllowed = () => eq(sent().filter(m => !allowed.includes(m.type) || (m.type === 'command' && m.name !== 'close')).map(m => m.type), [],
          'nur Nachrichten der Tür der Zentrale (CentralMessages.Accepts)');
        const open = (extra = {}) => {
          const page = createCentralPage({ bridge, byId, doc: document, win, webview, startBridge: () => {},
            setTheme: t => { themes.push(t); theme = t; }, getTheme: () => theme, markdownit: null, prism: null, ...extra });
          page.start();
          return page;
        };

        """;
}
