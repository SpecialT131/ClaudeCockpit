// TaskRunLegacy.cs – erkennt die gepinnten Sätze der Läufe (run.json „detail“) und formuliert sie in der Sprache des Lesers
// Stand: 2026-12-18
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

public static partial class TaskRunLegacy
{
    private enum Family { None, NeedsReview, ReviewStale, AllowStale }

    /// <summary>Der Text <paramref name="detail"/> so, wie ihn der Leser sehen soll (Kopf der Datei); null/leer unverändert.</summary>
    public static string? Reword(string? detail, NoteSurface surface)
    {
        if (string.IsNullOrEmpty(detail)) return detail;
        var parts = detail.Split(AutoTaskRunPolicy.DetailSeparator);
        var changed = false;
        for (var i = 0; i < parts.Length; i++)
        {
            var reworded = RewordPart(parts[i], surface);
            if (!string.Equals(reworded, parts[i], StringComparison.Ordinal))
            {
                parts[i] = reworded;
                changed = true;
            }
        }
        return changed ? string.Join(AutoTaskRunPolicy.DetailSeparator, parts) : detail;
    }

    private static string RewordPart(string part, NoteSurface surface)
    {
        var current = TaskRunTexts.Current;
        var german = ReferenceEquals(current, TaskRunTexts.German);
        var family = FamilyOf(part, out var isGerman);
        switch (family)
        {
            case Family.NeedsReview:
                if (surface == NoteSurface.Central) return current.CentralNeedsReview;
                return isGerman && german ? part : current.NeedsReview;
            case Family.ReviewStale:
                if (surface == NoteSurface.Central) return current.CentralReviewStale;
                return isGerman && german ? part : current.ReviewStale;
            case Family.AllowStale:
                return isGerman && german ? part : current.AllowStale;
            default:
                return part;
        }
    }

    private static Family FamilyOf(string part, out bool isGerman)
    {
        isGerman = true;
        if (string.Equals(part, NeedsReview, StringComparison.Ordinal) || string.Equals(part, NeedsReviewBefore, StringComparison.Ordinal))
            return Family.NeedsReview;
        if (string.Equals(part, ReviewStale, StringComparison.Ordinal) || string.Equals(part, ReviewStaleBefore, StringComparison.Ordinal))
            return Family.ReviewStale;
        if (string.Equals(part, AllowStale, StringComparison.Ordinal)) return Family.AllowStale;
        isGerman = false;
        var english = TaskRunTexts.English;
        if (string.Equals(part, english.NeedsReview, StringComparison.Ordinal)) return Family.NeedsReview;
        if (string.Equals(part, english.ReviewStale, StringComparison.Ordinal)) return Family.ReviewStale;
        if (string.Equals(part, english.AllowStale, StringComparison.Ordinal)) return Family.AllowStale;
        return Family.None;
    }
}
