// ArchiveFilterTests.cs – Tests für archive-filter.js
// Zweck: Jeder Filter zeigt seine Arten, Einträge mit Fundstellen bleiben unter jedem Filter sichtbar; Folgen von
//        mindestens zwei grauen Einträgen (Sonstiges, Anhang, Standard-Anhang) werden eine Gruppe.
// Stand: 2026-11-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveFilterTests
{
    private const string Fixture = """
        const kinds = ['prompt', 'text', 'tool', 'fileChange', 'thinking', 'messageOut', 'attachment', 'result', 'fileRead',
          'agentCall', 'messageIn', 'agentReturn', 'other', 'workflow', 'rejected', 'standardAttachment'];
        const items = kinds.map((kind, id) => ({ id, kind }));
        const ids = list => list.map(i => i.id);
        """;

    private static void Check(string body) => JsModule.Load("archive-filter.js").Check(Fixture + body);

    [Fact]
    public void Filter_laesst_Fundstellen_sichtbar() => Check("""
        eq(ids(visibleItems(items, 'all', null)), items.map(i => i.id), 'Alles');
        eq(ids(visibleItems(items, 'messages', [])), [0, 5, 7, 9, 10, 11], 'Nachrichten: Auftrag, Agent gestartet, Nachrichten, Ergebnis');
        eq(ids(visibleItems(items, 'files', new Set())), [3, 8], 'Dateien: geändert und gelesen');
        eq(ids(visibleItems(items, 'tools', null)), [2, 3, 5, 8, 9, 13, 14], 'Werkzeuge');
        eq(ids(visibleItems(items, 'text', null)), [1, 4], 'Text und Überlegung');
        // Fundstellen in Text (1), Anhang (6) und Sonstiges (12) bleiben unter „Dateien“ sichtbar, in ihrer Folge.
        eq(ids(visibleItems(items, 'files', new Set([12, 1, 6]))), [1, 3, 6, 8, 12], 'Fundstellen bleiben sichtbar (Set)');
        eq(ids(visibleItems(items, 'text', [15])), [1, 4, 15], 'Fundstellen bleiben sichtbar (Feld)');
        eq(ids(visibleItems(items, 'unbekannt', null)).length, 16, 'unbekannter Filter = Alles');
        eq(FILTERS.map(f => f.label), ['Alles', 'Nachrichten', 'Dateien', 'Werkzeuge', 'Text'], 'Knöpfe in Folge');
        """);

    [Fact]
    public void Graue_Folgen_werden_zusammengefasst() => Check("""
        const list = [{ id: 0, kind: 'prompt' }, { id: 1, kind: 'attachment' }, { id: 2, kind: 'standardAttachment' },
          { id: 3, kind: 'other' }, { id: 4, kind: 'text' }, { id: 5, kind: 'other' }, { id: 6, kind: 'text' },
          { id: 7, kind: 'attachment' }, { id: 8, kind: 'attachment' }];
        const entries = strandEntries(list);
        eq(entries.map(e => e.type === 'group' ? `${e.id}[${ids(e.items)}]` : String(e.item.id)),
          ['0', 'g:1[1,2,3]', '4', '5', '6', 'g:7[7,8]'], 'ab zwei graue Einträge eine Gruppe; ein einzelner bleibt Eintrag');
        eq([groupLabel(entries[1].items), groupLabel(entries[5].items), groupLabel([{ kind: 'other' }, { kind: 'other' }])],
          ['3 Anhänge und Sonstiges', '2 Anhänge', '2 × Sonstiges'], 'Text der Gruppe');
        """);
}
