# markdown-it 15.0.3 – lokale Kopie für das Cockpit

Stand: 2026-12-09 (öffentliche Quellen der Angaben, Schritte zum Aktualisieren ergänzt; davor 2026-11-01)

Damit beim Build und zur Laufzeit weder Node.js noch Internet nötig sind, liegt die fertige Browser-Datei hier. `ClaudeCockpit.App.csproj` bindet sie per MSBuild-Item unverändert als `wwwroot\vendor\markdown-it\` ins Ausgabeverzeichnis ein; `index.html` lädt sie als klassisches Skript vor `js/main.js` (die Agentenseite nicht). Die JsTests verlinken `markdown-it.umd.min.js` als `vendor\markdown-it\markdown-it.umd.min.js` für `MarkdownRenderTests` (Prüfsumme, Lauf in Jint, die eigenen Regeln aus `markdown-render.js`).

| Datei | Paket (npm) | Version | Veröffentlicht |
|---|---|---|---|
| `markdown-it.umd.min.js` | `markdown-it` | 15.0.3 | 2026-10-16 |

Quelle: npm-Registry, Tarball `https://registry.npmjs.org/markdown-it/-/markdown-it-15.0.3.tgz`, am 2026-11-01 geladen und gegen `dist.integrity` geprüft (`sha512-+Az7Ojz3iRGu8KYMvJ6xVhvrxP3eE+vEtJX75Ow88XBpcQNV/0lGX5ZynIIBftREo4DC2jsveAMDaeltmm8QvQ==`); übernommen ist `package/dist/browser/markdown-it.umd.min.js` (UMD-Build ohne Abhängigkeiten, als `<script>` einbindbar; globaler Name `markdownit`). Lizenz: MIT (`LICENSE`, aus `package/LICENSE`, byte-gleich mit 15.0.2). 15.0.3 behebt gegenüber 15.0.2 zwei Fälle quadratischer Laufzeit (GHSA-gfr2-rv44-r23c, mit unseren Optionen betroffen; GHSA-vfgh-jcmw-g37q, nur mit `html: true`). Quellen (abgerufen 2026-11-01): Paketdaten `https://registry.npmjs.org/markdown-it/15.0.3`, Änderungen `https://raw.githubusercontent.com/markdown-it/markdown-it/master/CHANGELOG.md` und `https://github.com/markdown-it/markdown-it/compare/15.0.2...15.0.3`, Sicherheitsmeldungen `https://github.com/markdown-it/markdown-it/security/advisories`.

Der Browser-Build von 15.0.3 ruft kein `atob` mehr auf (15.0.2 tat es beim Laden, gebündeltes `entities` 8.0); `MarkdownRenderTests` lädt ihn deshalb ohne Ersatz in Jint.

SHA-256:

```
391f2aa638e75e6c7859d0a5c5650ef0956722a45998f17e05b83bc655778e1e  markdown-it.umd.min.js
792c48c5a849a15fdf9e37e8bcf9e6d1dd13b32b46c642a748a0a46a9919d473  LICENSE
```

Aktualisieren: Version und Sicherheitsmeldungen auf npm und GitHub prüfen (nur Versionen, die mindestens zwei Wochen alt sind). Tarball von der npm-Registry in einen leeren Ordner laden, gegen `dist.integrity` prüfen, `package/dist/browser/markdown-it.umd.min.js` und `package/LICENSE` unverändert nach `vendor/markdown-it-<version>/` übernehmen (`git mv` des alten Ordners). Danach das Änderungsdatum beider Dateien auf jetzt setzen: npm-Tarbälle tragen 1985-10-26, und `PreserveNewest` ließe sonst die alte Kopie im Ausgabeverzeichnis stehen (bei 15.0.3 so gesehen). Die Verweise in `src/ClaudeCockpit.App/ClaudeCockpit.App.csproj` und `tests/ClaudeCockpit.App.JsTests/ClaudeCockpit.App.JsTests.csproj` umstellen, Tabelle und Prüfsummen hier anpassen, die Prüfsumme in `MarkdownRenderTests.Vendor_Datei_hat_die_geprüfte_Prüfsumme` anpassen und `MarkdownRenderTests` laufen lassen. Danach die übrigen Versionsangaben nachziehen (Abschnitt 2 in `installer/THIRD-PARTY-NOTICES.txt` samt Lizenztext, die Liste der Paketstände des Projekts) und die Markdown-Vorschau im Cockpit von Hand prüfen: eine Markdown-Datei mit Überschriften, Listen, Tabelle, Codeblock und Link öffnen.
