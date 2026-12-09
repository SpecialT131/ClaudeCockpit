# xterm.js 6.0.0 – lokale Kopie für das Cockpit

Stand: 2026-12-09 (öffentliche Quellen der Annahmen zu Punkt 2 und 4, Schritte zum Aktualisieren ergänzt; davor 2026-12-01)

Damit beim Build und zur Laufzeit weder Node.js noch Internet nötig sind, liegen die fertigen Browser-Dateien hier. `ClaudeCockpit.App.csproj` bindet sie per MSBuild-Item unverändert als `wwwroot\vendor\xterm\` ins Ausgabeverzeichnis ein; die JsTests verlinken `xterm.js` und `addon-search.js` für die Kanarienvögel (unten).

| Datei | Paket (npm) | Version | Veröffentlicht |
|---|---|---|---|
| `xterm.js`, `xterm.css` | `@xterm/xterm` | 6.0.0 | 2025-12-22 |
| `addon-fit.js` | `@xterm/addon-fit` | 0.11.0 | 2025-12-22 |
| `addon-webgl.js` | `@xterm/addon-webgl` | 0.19.0 | 2025-12-22 |
| `addon-unicode11.js` | `@xterm/addon-unicode11` | 0.9.0 | 2025-12-22 |
| `addon-web-links.js` | `@xterm/addon-web-links` | 0.12.0 | 2025-12-22 |
| `addon-search.js` | `@xterm/addon-search` | 0.16.0 | 2025-12-22 |

Quelle: npm-Registry, `lib/*.js` (UMD-Builds, als `<script>` einbindbar; globale Namen `Terminal`, `FitAddon.FitAddon`, `WebglAddon.WebglAddon`, `Unicode11Addon.Unicode11Addon`, `WebLinksAddon.WebLinksAddon`, `SearchAddon.SearchAddon`). Lizenz: MIT (`LICENSE-xterm`, `LICENSE-addons`).

Nicht übernommen: `@xterm/addon-clipboard` (OSC 52 behandelt das Cockpit selbst, nur Schreiben) und `@xterm/addon-image` (Claude Code gibt keine Terminal-Grafiken aus).

SHA-256:

```
14903579ff54664cd72f8e8699e6961a6272c21863ec1c3b118cdc8af5d4a972  xterm.js
854a7c0fb70e8b1a083c16797ab827299fb18744f5ad34f227b48337e33293c6  xterm.css
ba3ea256ce0620a0992a197d6c9baea64823fc93d8da07a9e366ca9943c18527  addon-fit.js
b85f8d4b3e9756bebb757e3fe47134d70f03ea3d6b187624426d2e2b65dec06c  addon-webgl.js
72353b5178e1a7382716df1cfedf8ab070eea655d38995bb9f4f284fe56e2f2b  addon-unicode11.js
b74864125ef3889753b94e61eb4dabb99b2a27f920f0c9a7bd53cbe6d10f032a  addon-web-links.js
7bc1b8c7b3549411f6f6f779524c4ded6ca621fd80d64b40a70ae7c78aefbf55  addon-search.js
```

Aktualisieren: neue Versionen von npm laden (z. B. auf einem Rechner mit Node: `npm pack @xterm/xterm@<version>`), `lib/*.js` übernehmen, Tabelle und Prüfsummen anpassen, die übrigen Versionsangaben nachziehen (Abschnitt 1 in `installer/THIRD-PARTY-NOTICES.txt` samt Lizenztexten, die Liste der Paketstände des Projekts), die Punkte unten durchgehen und Anzeige, Tastatur, Maus, Suche und Links im Terminal erneut von Hand prüfen.

## Beim Update von xterm.js

Das Cockpit benutzt an drei Stellen Interna von xterm.js (1, 2 und 5) und baut an zwei Stellen auf das Innere des Search-Addons (Code in `src/ClaudeCockpit.App/wwwroot/js/`, Tests in `tests/ClaudeCockpit.App.JsTests/`):

1. `mouse-report-filter.js` hängt sich in `term._core.coreService.triggerDataEvent` und `term._core.coreMouseService.triggerMouseEvent` ein, damit Mausmeldungen eine Auswahl nicht aufheben. Der Test `Kanarienvogel_xterm_js_hat_die_angenommenen_Interna` (`MouseReportFilterTests.cs`) liest diese `xterm.js` und wird rot, sobald die Annahmen nicht mehr stimmen. Dann den Filter an die neue Version anpassen oder, falls xterm.js Mausmeldungen nicht mehr als Nutzereingabe zählt, entfernen.
2. `decoration-list-fix.js` ersetzt `delete` der Liste `term._core._decorationService._decorations` (SortedList; benutzt dazu `_flushCleanupDeleted`, `_flushCleanupInserted` und `_array`). xterm.js 6.0.0 verliert dort Einträge, wenn das Search-Addon gleich nach einer Dekoration ihren Marker freigibt; danach fehlen ganzen Zeilen die Suchtreffer. Ein Upstream-Issue fand die Recherche nicht (Stichwortsuche); dass auch `master` den Fehler noch hat, folgt aus dem unveränderten Quelltext von `SortedList` und der Löschlogik des `DecorationService` (**Annahme**, nicht gemessen; Quellen, abgerufen 2026-10-21: Stichwortsuche in den Issues und Pull Requests von `https://github.com/xtermjs/xterm.js` nach `SortedList` und `DecorationLineCache`, Quelltext von `src/common/SortedList.ts` und `src/common/services/DecorationService.ts` auf `master`). `DecorationListFixTests.cs` lädt die Klasse aus dieser `xterm.js`: Die Kanarienvögel `Kanarienvogel_ohne_Patch_verliert_xterm_js_Dekorationen` und `Kanarienvogel_ohne_Patch_Ablauf_des_Search_Addons` zeigen den Fehler am Original und werden rot, sobald ein neues xterm.js ihn behebt – dann das Modul entfernen. `Kanarienvogel_xterm_js_und_Search_Addon_haben_die_angenommenen_Interna` wird rot, wenn sich die Annahmen in `xterm.js` oder `addon-search.js` ändern.
3. `search-session.js` ersetzt `findPrevious` am Objekt des Search-Addons. Es baut darauf, dass `_updateMatches` die Neusuche nach Ausgabe über `this.findPrevious(…)` aufruft und dass `clearDecorations()` ohne Argument den Suchtext vergisst (`addon-search.js` 0.16.0). Beides prüft derselbe Kanarienvogel für die Interna. Ändert sich eines davon, zerbricht nichts sichtbar: Das Addon sucht wieder selbst und ersetzt eine eigene Auswahl, bzw. ein Themenwechsel färbt die Treffer nicht mehr neu.
4. `terminal.js` (`searchCacheInvalidator`) verwirft über `searchAddon._lineCache.value._destroyLinesCache()` den Zeilen-Cache des Search-Addons (`SearchLineCache`), bevor `search-session.js` nach Ausgabe, Größenänderung oder Pufferwechsel sucht. `addon-search.js` 0.16.0 verwirft ihn selbst nur bei `onLineFeed`, `onCursorMove`, `onResize` oder 15 s nach der letzten Suche; Claudes Vollbildmodus zeichnet an Ort und Stelle neu, und die Suche folgte der Ausgabe nicht (upstream kein Issue gefunden, `master` unverändert; Quellen, abgerufen 2026-10-21: Stichwortsuche in `https://github.com/xtermjs/xterm.js` nach `SearchLineCache` und `_linesCache`, Quelltext von `addons/addon-search/src/SearchLineCache.ts` auf `master`; für spätere Stände **Annahme**). `SearchLineCacheTests.cs` lädt diese `addon-search.js` in Jint: `Kanarienvogel_Zeilencache_übersieht_Neuzeichnen_ohne_Zeilenvorschub` zeigt den Fehler am Original und wird rot, wenn ein neues Addon den Cache selbst bei Ausgabe verwirft – dann prüfen, ob `searchCacheInvalidator` und die Option `invalidateSearchCache` entfallen können. Sitzt eine Behebung nur in der eigenen Neusuche des Addons (200 ms nach einer Ausgabe, mit Dekorationen – der Weg des Cockpits), bleibt er grün; dafür wird `Kanarienvogel_Neusuche_mit_Dekorationen_liest_den_alten_Text` rot (geprüft mit einem nachgeahmten Verwerfen vor der Neusuche, 2026-10-24). Die Interna (`_lineCache` als `MutableDisposable`, dieselbe Instanz in der `SearchEngine`, `_destroyLinesCache`) prüft zusätzlich `Kanarienvogel_xterm_js_und_Search_Addon_haben_die_angenommenen_Interna`. Fehlen sie, schreibt das Cockpit beim Start eine Warnung ins Protokoll und verhält sich wie das Addon.
5. `link-refresh.js` (seit 2026-12-01) lässt den Linkifier (`term._core.linkifier`) beim Drücken mit Strg die Zelle unter dem Zeiger noch einmal prüfen (`_wasResized`, `_lastBufferCell`, `_handleMouseMove`), weil er sonst einen Link unter dem ruhenden Zeiger nach einer Größenänderung nicht mehr kennt. Der Kanarienvogel in `LinkRefreshTests.cs` wird rot, sobald die Annahmen nicht mehr stimmen; fehlen die Interna, steht beim Start eine Warnung im Protokoll, und der Klick verhält sich wie in xterm.js.
