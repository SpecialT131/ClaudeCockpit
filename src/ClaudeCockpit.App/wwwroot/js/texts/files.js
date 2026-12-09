// files.js (texts) – Textmodul „files“: Dateiliste, Git-Anzeige, Dateimenü, Dialog „Öffnen mit …“ und Änderungen der Vorschau
// Zweck: bindet beide Sprachen statisch ein und wählt über pickTexts. Exportname: filesTexts.
//        Schlüsselgruppen: mode, folder, git, menu, editor, changes. „Im Editor öffnen“, „Im Explorer zeigen“, „Pfad kopieren“ und
//        „Relativen Pfad kopieren“ stehen in agentDetailTexts (openInEditor, workfiles) und werden von dort genutzt.
// Stand: 2026-12-06

import { pickTexts } from './pick.js';
import de from './files.de.js';
import en from './files.en.js';

export const filesTexts = pickTexts(de, en);
