// ArchiveMoverTests.cs – Ablageort verschieben: erst kopieren und prüfen (Größe, SHA-256), dann am alten Ort löschen
// Stand: 2026-11-06
using ClaudeCockpit.Core.Archive;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveMoverTests
{
    // ein Ziel in Claudes Ordner wird abgelehnt, bevor etwas angelegt ist; der alte Ort bleibt.
    [Fact]
    public void Ziel_in_Claudes_Ordner_wird_abgelehnt()
    {
        using var tmp = new TempDir();
        var from = tmp.Combine("ort");
        var claude = tmp.Combine("claude");
        var target = Path.Combine(claude, "archiv");
        using (ArchiveStore.Open(from)) { }
        Directory.CreateDirectory(claude);
        using var held = ArchiveLock.TryAcquire(from);

        var r = ArchiveMover.Move(from, target, CancellationToken.None, null, _ => 100L << 30, claude);

        Assert.Equal(ArchiveMover.UnderClaudeError, r.Error);
        Assert.Equal(0, r.Files);
        Assert.False(Directory.Exists(target));
        Assert.True(File.Exists(Path.Combine(from, ArchiveStore.DatabaseFileName)));
    }

    private static readonly DateOnly Today = new(2026, 11, 6);

    [Fact]
    public void Verschieben_loescht_erst_nach_der_Pruefung()
    {
        using var bed = MoveBed.Create();
        var before = bed.Snapshot(bed.Old);
        var target = bed.Combine("neu", "archiv");
        var oldPresentWhileVerifying = true;
        var phases = new List<string>();

        var r = ArchiveMover.Move(bed.Old, target, CancellationToken.None, new Immediate<ArchiveProgress>(x =>
        {
            if (!phases.Contains(x.Phase)) phases.Add(x.Phase);
            if (x.Phase == ArchiveMover.VerifyPhase)
                oldPresentWhileVerifying &= before.Keys.All(rel => File.Exists(Path.Combine(bed.Old, rel)));
        }));

        Assert.Null(r.Error);
        Assert.Equal(before.Count, r.Files);
        Assert.Equal(before.Values.Sum(b => (long)b.Length), r.Bytes);
        Assert.Equal([ArchiveMover.MovePhase, ArchiveMover.VerifyPhase], phases);
        Assert.True(oldPresentWhileVerifying);
        var after = bed.Snapshot(target);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (rel, bytes) in before) Assert.Equal(bytes, after[rel]);
        Assert.Equal([Path.Combine(bed.Old, ArchiveLock.FileName)], Directory.GetFileSystemEntries(bed.Old));   // gehaltene Sperre bleibt
        Assert.True(File.Exists(Path.Combine(target, ArchiveLock.FileName)));                                   // eigene Sperre des Ziels

        using (var store = ArchiveStore.Open(target))
        using (var index = new ArchiveIndex(store, new DirectorySource(store.SessionsRoot)))
            Assert.Single(index.Search(ArchiveQuery.Parse("Unten"), new ArchiveFilter(null, null, null), null).Hits);
        using var packed = PackedArchive.Open(Path.Combine(target, ArchivePacker.PackedFolderName, "archiv-2026-10-15_2026-10-15.zip"));
        Assert.Equal(1, packed.Index.Completeness);
        Assert.Single(packed.Index.Search(ArchiveQuery.Parse("Zweitfisch"), new ArchiveFilter(null, null, null), null).Hits);
    }

    [Fact]
    public void Verschieben_mit_Fehler_laesst_den_alten_Ort_heil()
    {
        using var bed = MoveBed.Create();
        var before = bed.Snapshot(bed.Old);

        // Eine Datei am Ziel steht im Weg: abgebrochen, was kopiert war, ist am Ziel wieder weg.
        var target = bed.Combine("neu");
        var conflict = Path.Combine(target, ArchiveStore.SessionsFolderName, PackBed.Project, ArchiveTree.Session + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(conflict)!);
        File.WriteAllText(conflict, "fremd");
        var r = ArchiveMover.Move(bed.Old, target, CancellationToken.None);
        Assert.NotNull(r.Error);
        Assert.Equal("fremd", File.ReadAllText(conflict));
        Assert.Equal(new[] { conflict, Path.Combine(target, ArchiveLock.FileName) }.Order(StringComparer.OrdinalIgnoreCase),
            Directory.GetFiles(target, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase));
        bed.AssertUnchanged(before);

        // Am Ziel liegt schon ein Archiv.
        var other = bed.Combine("anderes");
        using (ArchiveStore.Open(other)) { }
        Assert.Equal("Am Ziel liegt schon ein Archiv.", ArchiveMover.Move(bed.Old, other, CancellationToken.None).Error);

        // Ziel im alten Ort, derselbe Ort.
        Assert.NotNull(ArchiveMover.Move(bed.Old, Path.Combine(bed.Old, "unter"), CancellationToken.None).Error);
        Assert.NotNull(ArchiveMover.Move(bed.Old, bed.Old + "\\", CancellationToken.None).Error);
        Assert.False(Directory.Exists(Path.Combine(bed.Old, "unter")));

        // Zu wenig Platz am Ziel (über der Pause-Reserve): nichts angelegt.
        var full = bed.Combine("voll");
        Assert.StartsWith("Am Ziel ist nicht genug Platz: Gebraucht werden ",
            ArchiveMover.Move(bed.Old, full, CancellationToken.None, null, _ => ArchiveSpace.PauseBytes).Error);
        Assert.False(Directory.Exists(full));

        // Datenbank noch geöffnet: nichts kopiert, nichts gelöscht.
        var fresh = bed.Combine("frisch");
        using (ArchiveStore.Open(bed.Old))
            Assert.Equal("Eine Datenbank am Ablageort ist noch geöffnet.", ArchiveMover.Move(bed.Old, fresh, CancellationToken.None).Error);
        Assert.False(Directory.Exists(fresh));

        // Abbruch: wirft, nichts verändert.
        using (var cts = new CancellationTokenSource())
        {
            var cancelled = bed.Combine("abbruch");
            Assert.Throws<OperationCanceledException>(() => ArchiveMover.Move(bed.Old, cancelled, cts.Token,
                new Immediate<ArchiveProgress>(x => { if (x.Phase == ArchiveMover.VerifyPhase) cts.Cancel(); })));
            Assert.False(Directory.Exists(cancelled));
        }
        bed.AssertUnchanged(before);
    }

    private sealed class Immediate<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    /// <summary>Alter Ort mit laufendem Archiv (Familie), gepacktem Zip samt Index und gehaltener Sperre; Datenbanken
    /// geschlossen.</summary>
    private sealed class MoveBed : IDisposable
    {
        private readonly PackBed _bed = new();

        public string Old => _bed.Folder;

        public static MoveBed Create()
        {
            var m = new MoveBed();
            using (var family = Family()) m._bed.CopyTree(family.Root);
            m._bed.AddSession("aaaaaaaa-0000-4000-8000-000000000002", "2026-10-15T12:00:00Z", "Zweitfisch");
            m._bed.UpdateAll();
            var r = m._bed.Packer.Pack(m._bed.Packer.Preview(new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 15), Today,
                new HashSet<string>()), new HashSet<string>(), CancellationToken.None);
            using (var packed = PackedArchive.Open(r.ZipPath)) packed.Index.Rebuild(CancellationToken.None);
            m._bed.Index.Dispose();
            m._bed.Store.Dispose();
            return m;
        }

        public string Combine(params string[] parts) => _bed.Combine(parts);

        /// <summary>Alle Dateien unter <paramref name="folder"/> außer archive.lock (relativer Pfad → Inhalt).</summary>
        public Dictionary<string, byte[]> Snapshot(string folder) =>
            Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
                .Where(f => !string.Equals(Path.GetFileName(f), ArchiveLock.FileName, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(f => Path.GetRelativePath(folder, f), File.ReadAllBytes);

        public void AssertUnchanged(Dictionary<string, byte[]> before)
        {
            var now = Snapshot(Old);
            Assert.Equal(before.Keys.Order(), now.Keys.Order());
            foreach (var (rel, bytes) in before) Assert.Equal(bytes, now[rel]);
        }

        public void Dispose() => _bed.Dispose();
    }
}
