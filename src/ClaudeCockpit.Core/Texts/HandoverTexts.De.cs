// Stand: 2026-12-22
namespace ClaudeCockpit.Core.Texts;

internal sealed class HandoverTextsDe : HandoverTexts
{
    public override string Prefix => "Hinweis von Claude Cockpit (Übergabe-Routine, vom Nutzer für dieses Projekt eingeschaltet):";

    public override string Outline =>
        "Auftrag, Vorgaben des Nutzers, Stand, Erledigtes, Laufende Arbeit, Laufende Agenten und Hintergrundaufgaben, " +
        "Entscheidungen, Offene Fragen, Nächste Schritte, Erkenntnisse, Verifiziert/nicht verifiziert, Wichtige Dateien";

    private static string Form(string? template, string outline) =>
        template is null ? $"Gliederung: {outline}." : $"Gliederung wie in der Vorlage `{template}`.";

    public override string Report(int percent, int level, string path, string? template) =>
        $"{Prefix} Der Kontext dieser Sitzung liegt bei {percent} % des Fensters bis zur automatischen Verdichtung; " +
        $"ab {level} % wünscht der Nutzer einen Übergabebericht. Erwartet wird, den Bericht jetzt unter `{path}` anzulegen. " +
        $"{Form(template, Outline)} Eine Fertig-Marke gehört noch nicht hinein; sie wird erst später erbeten.";

    public override string Remind(int percent, int level, string path) =>
        $"{Prefix} Der Kontext dieser Sitzung liegt bei {percent} % des Fensters bis zur automatischen Verdichtung. " +
        $"In diesem Zyklus liegt noch kein Übergabebericht dieser Sitzung vor; ab {level} % wünscht der Nutzer ihn. " +
        $"Erwartet wird, ihn unter `{path}` anzulegen oder nachzuführen, ohne Fertig-Marke.";

    public override string Switch(int percent, int level, string path, string markLine, bool cockpitSwitches) =>
        $"{Prefix} Der Kontext dieser Sitzung liegt bei {percent} % des Fensters bis zur automatischen Verdichtung; " +
        $"ab {level} % wünscht der Nutzer den Wechsel in eine frische Sitzung. Der Übergabebericht dieser Sitzung ist `{path}`. " +
        "Erwartet wird: nichts Neues mehr beginnen (keine neuen Agenten, Reviews oder langen Läufe); laufende Agenten und " +
        "Hintergrundaufgaben fertig werden lassen, nichts stoppen und ihre Ergebnisse festhalten; fertige Arbeit committen; " +
        "den Bericht in allen Abschnitten nachführen. Läuft etwas dauerhaft (Server, Monitor) oder ist eine Frage offen, " +
        "gehört das in den Bericht und an den Nutzer, und die Marke bleibt weg. " +
        $"Erst wenn nichts mehr läuft und keine Frage an den Nutzer offen ist, genau `{markLine}` als allerletzte Zeile in den Bericht `{path}` schreiben " +
        (cockpitSwitches
            ? "und die Antwort beenden. Dann wechselt das Cockpit die Sitzung selbst (`/clear`, danach der eingestellte Folge-Prompt); die neue Sitzung bekommt den Pfad des Berichts."
            : "und die Antwort beenden, dann dem Nutzer den Wechsel empfehlen.");

    public override string Line(int percent, string path, string markLine) =>
        $"{Prefix} Erinnerung: Der Kontext liegt bei {percent} % des Fensters bis zur automatischen Verdichtung; " +
        "der Nutzer wünscht den Wechsel in eine frische Sitzung. " +
        $"Sobald nichts mehr läuft und keine Frage offen ist, wird genau `{markLine}` als allerletzte Zeile im Bericht `{path}` erwartet.";

    public override string Compact(string path, string? template) =>
        $"{Prefix} Der Kontext dieser Sitzung wurde soeben automatisch verdichtet. Der Nutzer wünscht dafür einen frischen " +
        $"Übergabebericht unter `{path}`; frühere Berichte und Marken zählen für diesen Zyklus nicht. {Form(template, Outline)} " +
        "Eine Fertig-Marke gehört noch nicht hinein.";

    public override string Pointer(string path, string writtenAt) =>
        $"{Prefix} Der neueste offene Übergabebericht dieses Projekts ist `{path}` (geschrieben {writtenAt}). " +
        "Erwartet wird: ihn zuerst ganz lesen, gegen git und Dateien prüfen, bei den nächsten Schritten weitermachen " +
        $"und ihn nach der Übernahme nach `{ArchiveFolder(path)}` verschieben.";
}
