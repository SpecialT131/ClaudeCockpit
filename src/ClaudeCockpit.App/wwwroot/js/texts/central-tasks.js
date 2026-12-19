// central-tasks.js (texts) – Textmodul „central-tasks“: Darstellung des Reiters „Aufgaben“ der Zentrale
// Stand: 2026-12-18

import { pickTexts } from './pick.js';
import de from './central-tasks.de.js';
import en from './central-tasks.en.js';

export const centralTasksTexts = pickTexts(de, en);
