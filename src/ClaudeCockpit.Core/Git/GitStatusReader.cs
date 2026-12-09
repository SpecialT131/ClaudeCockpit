// GitStatusReader.cs – zerlegt die Ausgabe der festen git-Aufrufe und baut daraus den Stand der Git-Anzeige
// Stand: 2026-12-06
using System.Globalization;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Git;

/// <summary>Ein Eintrag aus <c>git status --porcelain=v2 -z</c>: XY (z. B. „.M“, „R.“, „UU“, „??“), Pfad relativ zur
/// Repo-Wurzel mit „/“, bei Umbenennen/Kopieren der Ursprung.</summary>
public sealed record GitStatusEntry(string XY, string RelPath, string? OrigPath, bool Conflict, bool Untracked);

/// <summary>Zerlegte Ausgabe von <c>git status --porcelain=v2 --branch -z</c>.</summary>
public sealed record GitStatusParse(string? Oid, string? Head, string? Upstream, int Ahead, int Behind, IReadOnlyList<GitStatusEntry> Entries);

/// <summary>Lage eines Repositorys: Wurzel des Worktrees, sein git-Ordner und der gemeinsame git-Ordner (bei verknüpften
/// Worktrees verschieden). Beobachten: <c>GitDir\HEAD</c>, <c>GitDir\index</c>, <c>CommonDir\refs</c>,
/// <c>CommonDir\packed-refs</c>.</summary>
public sealed record GitLayout(string WorkTree, string GitDir, string CommonDir);

public static class GitStatusReader
{
    /// <summary>Ab dieser Version gibt es <c>--no-lazy-fetch</c>; Grundlage von
    /// <see cref="HostTexts.GitTooOld"/>.</summary>
    public static readonly Version MinVersion = new(2, 45, 0);

    /// <summary>Zeitlimit je git-Lauf; danach beendet GitService (App) den Prozessbaum.
    /// Grundlage von <see cref="HostTexts.GitFailed"/>.</summary>
    public static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Höchstens so viel stdout je git-Lauf; darüber Abbruch wie beim Zeitlimit. Grundlage von
    /// <see cref="HostTexts.GitFailedTooLarge"/>.</summary>
    public const int MaxOutputBytes = 32 * 1024 * 1024;

    /// <summary>Höchstens so viele Einträge in <see cref="GitSnapshot.Changed"/>; <see cref="GitSnapshot.ChangedTotal"/>
    /// zählt alle.</summary>
    public const int MaxChanges = 2000;

    /// <summary>Höchstens so viele Commits in <see cref="GitSnapshot.Commits"/>.</summary>
    private const int MaxCommits = 3;

    /// <summary>Längster Betreff eines Commits, mit „…“ (Notizen 5A, Nr. 3).</summary>
    private const int MaxSubjectChars = 200;


    // ------------------------------------------------------------------ feste Aufrufe

    /// <summary><c>git --version</c> (einmal je Programm, liest kein Repository).</summary>
    public static IReadOnlyList<string> VersionArgs { get; } = ["--version"];

    /// <summary><c>git … status --porcelain=v2 --branch -z</c>.</summary>
    public static IReadOnlyList<string> StatusArgs { get; } =
        ["--no-optional-locks", "--no-lazy-fetch", "status", "--porcelain=v2", "--branch", "-z"];

    /// <summary><c>git … log --no-show-signature -n 3 "--format=%h %s"</c>: ohne Signaturprüfung, auch bei
    /// <c>log.showSignature = true</c> – sonst startet git gpg bzw. ssh-keygen, dessen Ausgabe vor den Commits auf stdout
    /// steht, und gpg legt <c>%USERPROFILE%\.gnupg</c> an.</summary>
    public static IReadOnlyList<string> LogArgs { get; } =
        ["--no-optional-locks", "--no-lazy-fetch", "log", "--no-show-signature", "-n", "3", "--format=%h %s"];

    /// <summary><c>git … ls-files --cached --others --exclude-standard -z</c>.</summary>
    public static IReadOnlyList<string> LsFilesArgs { get; } =
        ["--no-optional-locks", "--no-lazy-fetch", "ls-files", "--cached", "--others", "--exclude-standard", "-z"];

    private static readonly string[] DiffPrefix =
        ["--no-optional-locks", "--no-lazy-fetch", "-c", "diff.autoRefreshIndex=false", "diff", "--no-color", "--no-ext-diff",
         "--no-textconv", "HEAD", "--"];

    /// <summary><c>git … -c diff.autoRefreshIndex=false diff --no-color --no-ext-diff --no-textconv HEAD -- &lt;pfad&gt;</c>
    /// für <paramref name="relativePath"/> relativ zur Wurzel des Worktrees. <c>-c diff.autoRefreshIndex=false</c> gilt nur für diesen Lauf: Sonst frischt
    /// <c>diff</c> den Index auf, wenn eine Datei nur einen neuen Zeitstempel hat, und schreibt ihn über
    /// <c>index.lock</c> – <c>--no-optional-locks</c> verhindert das nicht.
    /// <paramref name="originRelativePath"/> (Ursprung einer Umbenennung, relativ wie der Pfad) kommt als zweiter Pfad
    /// dazu: Schließt die Pfadangabe ihn aus, erkennt git die Umbenennung nicht und zeigt die Datei als ganz neu angelegt.</summary>
    public static IReadOnlyList<string> DiffArgs(string relativePath, string? originRelativePath = null)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        return originRelativePath is null
            ? [.. DiffPrefix, relativePath.Replace('\\', '/')]
            : [.. DiffPrefix, relativePath.Replace('\\', '/'), originRelativePath.Replace('\\', '/')];
    }

    /// <summary>Ursprung (absolut) der umbenannten Datei <paramref name="path"/> aus dem Stand: Eintrag mit diesem Pfad
    /// (ohne Beachtung der Schreibweise), Art „renamed“ und OrigPath. OrigPath ist ein Anzeigepfad (Combine, Display):
    /// relativ zu <paramref name="displayBase"/> (dem Arbeitsordner, mit dem der Stand gebaut wurde) oder voll. null, wenn
    /// es keinen gibt oder er die Pfadregel nicht besteht. Eine Kopie („copied“) braucht ihn nicht: ihr Ursprung bleibt.</summary>
    public static string? RenameOrigin(IReadOnlyList<GitChange> changed, string path, string displayBase)
    {
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(displayBase);
        foreach (var c in changed)
        {
            if (c.Kind != "renamed" || c.OrigPath is not { } orig || !string.Equals(c.Path, path, StringComparison.OrdinalIgnoreCase))
                continue;
            return UrlPolicy.CheckLocalPath(Path.IsPathRooted(orig) ? orig : Path.Join(displayBase, orig));
        }
        return null;
    }

    /// <summary>Version aus <c>git --version</c> („git version 2.49.0.windows.1“ → 2.49.0); null, wenn die Ausgabe nicht
    /// mit „git version a.b.c“ beginnt.</summary>
    public static Version? ParseVersion(string stdout)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        const string prefix = "git version ";
        if (!stdout.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var rest = stdout.AsSpan(prefix.Length);
        var parts = new int[3];
        for (var i = 0; i < 3; i++)
        {
            var digits = 0;
            while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
            if (digits == 0 || !int.TryParse(rest[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i])) return null;
            rest = rest[digits..];
            if (i < 2)
            {
                if (rest.IsEmpty || rest[0] != '.') return null;
                rest = rest[1..];
            }
        }
        return new Version(parts[0], parts[1], parts[2]);
    }

    /// <summary>Zerlegt <c>git status --porcelain=v2 --branch -z</c> (Kopf der Datei).</summary>
    public static GitStatusParse ParseStatus(string stdoutZ)
    {
        ArgumentNullException.ThrowIfNull(stdoutZ);
        string? oid = null, head = null, upstream = null;
        int ahead = 0, behind = 0;
        var entries = new List<GitStatusEntry>();
        var sections = stdoutZ.Split('\0');
        for (var i = 0; i < sections.Length; i++)
        {
            var line = sections[i];
            if (line.Length < 2) continue;   // leer (etwa hinter dem letzten NUL) oder kaputt
            switch (line[0])
            {
                case '#':
                    ReadHeader(line, ref oid, ref head, ref upstream, ref ahead, ref behind);
                    break;
                case '1' when line[1] == ' ':
                    if (Entry(line, 9, conflict: false) is { } changed) entries.Add(changed);
                    break;
                case '2' when line[1] == ' ':
                    // Der nächste Abschnitt ist der Ursprung – er gehört zu dieser Zeile, auch wenn sie kaputt ist.
                    if (i + 1 >= sections.Length) break;
                    var orig = sections[++i];
                    if (Entry(line, 10, conflict: false) is { } renamed && orig.Length > 0) entries.Add(renamed with { OrigPath = orig });
                    break;
                case 'u' when line[1] == ' ':
                    if (Entry(line, 11, conflict: true) is { } conflicted) entries.Add(conflicted);
                    break;
                case '?' when line[1] == ' ':
                    if (line.Length > 2) entries.Add(new GitStatusEntry("??", line[2..], null, false, true));
                    break;
            }
        }
        return new GitStatusParse(oid, head, upstream, ahead, behind, entries);
    }

    /// <summary>Eintrag mit <paramref name="fields"/> Teilen (Pflichtfelder + Pfad, der Rest nach dem letzten
    /// Pflichtfeld); XY ist das zweite Feld. null bei zu wenigen Feldern, XY nicht aus zwei Zeichen oder leerem Pfad.</summary>
    private static GitStatusEntry? Entry(string line, int fields, bool conflict)
    {
        var parts = line.Split(' ', fields);
        if (parts.Length < fields || parts[1].Length != 2 || parts[^1].Length == 0) return null;
        return new GitStatusEntry(parts[1], parts[^1], null, conflict, false);
    }

    private static void ReadHeader(string line, ref string? oid, ref string? head, ref string? upstream, ref int ahead, ref int behind)
    {
        if (Value(line, "# branch.oid ") is { } o) oid = o == "(initial)" ? null : o;
        else if (Value(line, "# branch.head ") is { } h) head = h == "(detached)" ? null : h;
        else if (Value(line, "# branch.upstream ") is { } u) upstream = u;
        else if (Value(line, "# branch.ab ") is { } ab)
        {
            // „+a -b“; kaputt → beides bleibt 0
            var parts = ab.Split(' ');
            if (parts.Length == 2 && parts[0].StartsWith('+') && parts[1].StartsWith('-') &&
                int.TryParse(parts[0].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var a) &&
                int.TryParse(parts[1].AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var b))
            {
                ahead = a;
                behind = b;
            }
        }
    }

    private static string? Value(string line, string prefix) =>
        line.Length > prefix.Length && line.StartsWith(prefix, StringComparison.Ordinal) ? line[prefix.Length..] : null;

    /// <summary>Zerlegt <c>git log -n 3 "--format=%h %s"</c>: je Zeile (ohne „\r“, leere übergangen) der Hash bis zum
    /// ersten Leerzeichen, danach der Betreff (ohne Leerzeichen: leerer Betreff; Steuerzeichen und Länge wie
    /// <see cref="Subject"/>). Nur Zeilen, deren erstes Feld ein Hash ist (<see cref="IsHash"/>); alles andere – etwa
    /// die Ausgabe von gpg, falls doch eine Signaturprüfung läuft – entfällt.</summary>
    public static IReadOnlyList<GitCommit> ParseLog(string stdout)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        var commits = new List<GitCommit>();
        foreach (var raw in stdout.Split('\n'))
        {
            var line = raw.EndsWith('\r') ? raw[..^1] : raw;
            if (line.Length == 0) continue;
            var space = line.IndexOf(' ');
            var hash = space < 0 ? line : line[..space];
            if (!IsHash(hash)) continue;
            commits.Add(new GitCommit(hash, space < 0 ? "" : Subject(line[(space + 1)..])));
        }
        return commits;
    }

    /// <summary>Abgekürzter oder ganzer Hash, wie <c>%h</c> ihn schreibt: 4–64 Zeichen <c>0-9a-f</c> (kleingeschrieben;
    /// 4 ist das kleinste <c>core.abbrev</c>, 64 die volle Länge in SHA-256-Repositorys).</summary>
    private static bool IsHash(string field)
    {
        if (field.Length is < 4 or > 64) return false;
        foreach (var c in field)
            if (!char.IsAsciiHexDigitLower(c)) return false;   // [0-9a-f]
        return true;
    }

    /// <summary>Betreff für die Anzeige: Steuerzeichen außer dem Tabulator (auch C1, <see cref="char.IsControl(char)"/>)
    /// → Leerzeichen; höchstens <see cref="MaxSubjectChars"/> Zeichen, gekürzt mit „…“, nie zwischen den Hälften eines
    /// Ersatzpaars (Notizen 5A, Nr. 3: ein Betreff von vielen KiB ginge sonst ganz an die Seite).</summary>
    private static string Subject(string raw)
    {
        var text = raw.Any(IsReplacedControl)
            ? string.Create(raw.Length, raw, static (span, s) =>
              {
                  for (var i = 0; i < s.Length; i++)
                      span[i] = IsReplacedControl(s[i]) ? ' ' : s[i];
              })
            : raw;
        return TextUtil.TruncateWithin(text, MaxSubjectChars, "…");
    }

    private static bool IsReplacedControl(char c) => c != '\t' && char.IsControl(c);

    /// <summary>
    /// Unified Diff (<c>git diff HEAD -- &lt;pfad&gt;</c>) → <see cref="DiffLine"/>: Kopf je Datei von <c>diff --git</c> bis
    /// zum ersten <c>@@</c> entfällt (dort „Binary files … differ“ → Op „@“ „Binärdatei: kein Text-Diff“); <c>@@ … @@</c>
    /// → Op „@“ mit der ganzen Zeile; danach „+“, „-“, „ “ als Op, eine leere Zeile als leerer Kontext,
    /// <c>\ No newline at end of file</c> entfällt; ein „\r“ am Zeilenende entfällt. Grenzen wie
    /// <see cref="DiffBuilder"/> (<see cref="DiffBuilder.MaxLines"/>, <see cref="DiffBuilder.MaxLineChars"/>).
    /// </summary>
    public static IReadOnlyList<DiffLine> ParseDiff(string stdout) => ParseDiffCounted(stdout).Lines;

    /// <summary>Wie <see cref="ParseDiff"/>, dazu die Zahl der „+“- und „-“-Zeilen über die <b>ganze</b> Ausgabe, auch
    /// hinter der Kürzung; Kopf-, Hinweis- und Kontextzeilen zählen nicht.</summary>
    public static GitDiffResult ParseDiffCounted(string stdout)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        var counts = new int[2];
        var lines = DiffBuilder.Limit(DiffLines(stdout, counts));
        return new GitDiffResult(lines, counts[0], counts[1]);
    }

    /// <summary>Einträge des Diffs der Reihe nach. Hinter den ersten <see cref="DiffBuilder.MaxLines"/> zählt
    /// <see cref="DiffBuilder.Limit"/> nur noch (es zeigt sie nie); dafür kommt ein gemeinsamer Platzhalter, ohne einen
    /// Text je Zeile zu kopieren.</summary>
    private static IEnumerable<DiffLine> DiffLines(string stdout, int[] counts)
    {
        var inHeader = true;   // vor dem ersten „@@“ ist alles Kopf
        var yielded = 0;
        var start = 0;
        while (start < stdout.Length)
        {
            var nl = stdout.IndexOf('\n', start);
            var end = nl < 0 ? stdout.Length : nl;
            var next = nl < 0 ? stdout.Length : nl + 1;
            var lineEnd = end > start && stdout[end - 1] == '\r' ? end - 1 : end;
            var line = stdout.AsSpan(start, lineEnd - start);
            start = next;

            string? op;
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                inHeader = true;
                continue;
            }
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                inHeader = false;
                op = "@";
            }
            else if (inHeader)
            {
                if (!(line.StartsWith("Binary files ", StringComparison.Ordinal) && line.EndsWith(" differ", StringComparison.Ordinal))) continue;
                if (yielded++ < DiffBuilder.MaxLines) yield return new DiffLine("@", FileTexts.Current.BinaryHint);
                else yield return Hidden;
                continue;
            }
            else if (line.IsEmpty) op = " ";   // leere Kontextzeile (diff.suppressBlankEmpty)
            else
            {
                op = line[0] switch { '+' => "+", '-' => "-", ' ' => " ", _ => null };
                if (op is null) continue;   // „\ No newline at end of file“ und Unbekanntes
                if (op == "+") counts[0]++;
                else if (op == "-") counts[1]++;
            }

            if (yielded++ >= DiffBuilder.MaxLines)
            {
                yield return Hidden;
                continue;
            }
            yield return op == "@" ? new DiffLine("@", line.ToString()) : new DiffLine(op, line.IsEmpty ? "" : line[1..].ToString());
        }
    }

    /// <summary>Platzhalter für Einträge hinter der Grenze; <see cref="DiffBuilder.Limit"/> zählt ihn nur.</summary>
    private static readonly DiffLine Hidden = new(" ", "");

    /// <summary>
    /// Stand der Git-Anzeige aus <paramref name="status"/> und <paramref name="commits"/> (Kopf der Datei).
    /// <paramref name="repoRoot"/> = <see cref="GitLayout.WorkTree"/>, <paramref name="workingDir"/> = Arbeitsordner der
    /// Sitzung (beide geprüft; zur Sicherheit noch einmal durch die Pfadregel). <paramref name="agentNamesOf"/> bekommt den
    /// geprüften absoluten Pfad (<c>AgentTracker.AgentNamesOfFile</c>), für einen nicht verfolgten Ordner mit „\“ am Ende
    /// (dann die Workfiles darunter).
    /// </summary>
    public static GitSnapshot Combine(GitStatusParse status, IReadOnlyList<GitCommit> commits, string repoRoot, string? workingDir,
        Func<string, IReadOnlyList<string>> agentNamesOf, int version, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(commits);
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(agentNamesOf);
        var root = UrlPolicy.CheckLocalPath(repoRoot);
        var cwd = UrlPolicy.CheckLocalPath(workingDir);

        var changes = new List<GitChange>(status.Entries.Count);
        if (root is not null)
        {
            foreach (var entry in status.Entries)
            {
                if (Absolute(root, entry.RelPath) is not { } path) continue;   // besteht die Pfadregel nicht
                var orig = entry.OrigPath is { } o && Absolute(root, o) is { } origPath ? Display(origPath, root, cwd) : null;
                var (staged, unstaged) = entry.Untracked ? (false, true) : (entry.XY[0] != '.', entry.XY[1] != '.');
                changes.Add(new GitChange(path, Display(path, root, cwd), KindOf(entry), orig, staged, unstaged, []));
            }
        }
        changes.Sort(static (a, b) =>
        {
            var c = StringComparer.OrdinalIgnoreCase.Compare(a.RelPath, b.RelPath);
            return c != 0 ? c : StringComparer.Ordinal.Compare(a.RelPath, b.RelPath);
        });
        var total = changes.Count;
        if (changes.Count > MaxChanges) changes.RemoveRange(MaxChanges, changes.Count - MaxChanges);
        for (var i = 0; i < changes.Count; i++)
            changes[i] = changes[i] with { Agents = agentNamesOf(changes[i].Path).Distinct(StringComparer.Ordinal).ToList() };

        return new GitSnapshot(
            State: "ok",
            Hint: null,
            Branch: status.Head,
            Head: status.Oid is { } oid ? oid[..Math.Min(7, oid.Length)] : null,
            Upstream: status.Upstream,
            Ahead: status.Ahead,
            Behind: status.Behind,
            Changed: changes,
            ChangedTotal: total,
            Commits: commits.Take(MaxCommits).ToList(),
            Version: version,
            At: at);
    }

    /// <summary>Absoluter Pfad eines Eintrags (relativ zur Wurzel, „/“) nach der Pfadregel; null, wenn er sie nicht
    /// besteht.</summary>
    private static string? Absolute(string root, string rel) => UrlPolicy.CheckLocalPath(Path.Join(root, rel.Replace('/', '\\')));

    /// <summary>Anzeigepfad wie bei den Workfiles: relativ zum
    /// Arbeitsordner, außerhalb davon der volle Pfad – so trägt eine Datei in beiden Listen dieselbe Form, und zwei
    /// Dateien gleichen Namens innerhalb und außerhalb sehen nicht gleich aus. Ohne Arbeitsordner (fehlt oder besteht die
    /// Pfadregel nicht) relativ zur Wurzel (mit „\“), sonst der volle Pfad.</summary>
    private static string Display(string path, string root, string? cwd) =>
        cwd is not null
            ? SessionPaths.Relative(path, cwd) ?? path
            : SessionPaths.Relative(path, root) ?? path;

    /// <summary>Art nach XY mit Vorrang conflict > deleted > renamed/copied > added > typechange > modified.</summary>
    private static string KindOf(GitStatusEntry e)
    {
        if (e.Conflict) return "conflict";
        if (e.Untracked) return "untracked";
        var xy = e.XY;
        if (xy.Contains('D')) return "deleted";
        if (xy.Contains('R')) return "renamed";
        if (xy.Contains('C')) return "copied";
        if (xy.Contains('A')) return "added";
        if (xy.Contains('T')) return "typechange";
        return "modified";
    }
}
