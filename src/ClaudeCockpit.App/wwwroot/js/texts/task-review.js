// task-review.js (texts) – Textmodul „taskReview“: Prüf-Dialog „Auftrag prüfen“, Einstieg und Kasten bei „bitte prüfen“
// Stand: 2026-12-13

import { pickTexts } from './pick.js';
import de from './task-review.de.js';
import en from './task-review.en.js';

export const taskReviewTexts = pickTexts(de, en);
