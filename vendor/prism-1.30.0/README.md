# Prism 1.30.0 – lokale Kopie für das Cockpit

Stand: 2026-12-09 (Schritte zum Aktualisieren ergänzt; davor 2026-11-07)

Syntaxfarben für Codeblöcke in Agententexten. Damit beim Build und zur Laufzeit weder Node.js noch Internet nötig sind, liegen die minifizierten Einzeldateien hier. `ClaudeCockpit.App.csproj` bindet sie per MSBuild-Item unverändert als `wwwroot\vendor\prism\` ins Ausgabeverzeichnis ein; die Seiten laden sie als klassische Skripte nach `js/prism-setup.js` und vor `js/main.js`. Die JsTests verlinken dieselben Dateien als `vendor\prism\…` für `CodeColorsTests` (Prüfsumme, Lauf in Jint, `code-colors.js`).

| Dateien | Paket (npm) | Version |
|---|---|---|
| `prism-<name>.min.js` (core, clike, markup, css, javascript, typescript, json, csharp, powershell, bash, python, yaml, sql) | `prismjs` | 1.30.0 |

Quelle: npm-Registry, `npm pack prismjs@1.30.0` am 2026-11-07 in einen leeren Ordner, gegen `dist.integrity` geprüft (`sha512-DEvV2ZF2r2/63V+tK8hQvrR2ZGn10srHbXviTlcv7Kpzw8jWiNTqbVgjO3IY8RxrrOUF8VPMQQFysYYYv0YZxw==`); übernommen sind `package/components/prism-<name>.min.js` und `package/LICENSE` unverändert. Lizenz: MIT. Nicht mitgeliefert: `prism-markdown` und `prism-diff` (Diffs färbt das Cockpit selbst) und alle Plugins.

Ladereihenfolge (Abhängigkeiten): core, clike, markup, css, javascript, typescript, json, csharp, powershell, bash, python, yaml, sql. Vorher setzt `js/prism-setup.js` `globalThis.Prism = { manual: true, disableWorkerMessageHandler: true }`.

SHA-256:

```
6caad316dd991f24f8004e0b9c19c055cb5829ff65e973fbee406f96d81b8e7e  prism-core.min.js
c76ba4e240932bdc75546be30e550f5ba5e13815ff71511c76e9e27ac3072444  prism-clike.min.js
879fc9d256c352d980e053857fa707330853b8bfb67ce284ea661a24dec5756e  prism-markup.min.js
8c9760dba7f26ea842016919544dd9b73a78a36d5b07a1e9842c333ed18ab6ae  prism-css.min.js
0345ea83e12b7b974e953c79a64dea35a40308309449db70b82020fb688ac321  prism-javascript.min.js
852f5513bb9ca9db247f86ecfce74acc91c541749d34929157240518fef8152a  prism-typescript.min.js
956d86baa5ae7ec4106758f354ac2d140bdcd7fc103dece02f73ed12b8d663e4  prism-json.min.js
f4eca14394e584a4a3a747fe6dc0a93ddbc657880f7dbac3f8d119ccb206107e  prism-csharp.min.js
1ed401e08fc42847849774f9c9e171545ead0e0495958ea050aa9188db6c9849  prism-powershell.min.js
6260814110e5182f2956e3bd257429548d9dbf2a9b66a63719b26cf9fac966a7  prism-bash.min.js
ed4385685bcf2d4935c8dbbab4bde16603da1329e092d2bf36c3dadd67e9a85c  prism-python.min.js
719c8e8b8c344dc9de510c729f65ba840b1502a0a8e7e25e2ad19ee715f65c02  prism-yaml.min.js
3fc5f8ce69950ec73adc972f061df42aaea78faa4864709134ea2adc083f3a33  prism-sql.min.js
2b947f0901a7ffcf08a89957da9783c0e9c6e72cb6ce8e959f501ab5409e4d2b  LICENSE
```

Aktualisieren: Version und Sicherheitsmeldungen auf npm und GitHub prüfen (nur Versionen, die mindestens zwei Wochen alt sind). Tarball von der npm-Registry in einen leeren Ordner laden, gegen `dist.integrity` prüfen, die 13 Dateien und `LICENSE` unverändert nach `vendor/prism-<version>/` übernehmen (`git mv` des alten Ordners). Danach das Änderungsdatum der Dateien auf jetzt setzen: npm-Tarbälle tragen 1985-10-26, und `PreserveNewest` ließe sonst die alte Kopie im Ausgabeverzeichnis stehen. Die Verweise in beiden `.csproj` umstellen, Prüfsummen hier und in `CodeColorsTests.Prüfsummen_der_Prism_Dateien_stimmen` anpassen, `CodeColorsTests` laufen lassen. Danach die übrigen Versionsangaben nachziehen (Abschnitt 3 in `installer/THIRD-PARTY-NOTICES.txt` samt Lizenztext, die Liste der Paketstände des Projekts) und die Syntaxfarben im Cockpit von Hand an Codeblöcken der genannten Sprachen prüfen.
