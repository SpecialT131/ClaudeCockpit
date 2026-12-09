// AgentModel.cs – Zustand eines Subagenten, Teammates oder Workflow-Agenten
// Zweck: Baut aus den Protokollzeilen die Ansicht AUFTRAG → ARBEIT → ERGEBNIS auf und
//        zählt Kontext-/Ausgabe-Tokens, Tools und offene Tool-Aufrufe.
//        Logik portiert aus Read-Entry/Update-Usage/Get-AgentState der PowerShell-Version.
//        Art, Zustand, Runden
//        (Restart, EndRound, Finish), Merker für den Abgleich mit background_tasks. Version steigt bei jeder
//        Änderung eines Feldes, das Kachel oder Detailansicht zeigen.
//        Pfad und Diff der Datei-Werkzeuge je Eintrag (Diff aus den Eingaben, ersetzt durch
//        toolUseResult.structuredPatch), Ausgabe höchstens MaxOutputChars Zeichen, die letzten Arbeitszeilen (Recent),
//        Modell aus drei Quellen roh (Anzeigename erst im Tracker über ModelNames.Display), cwd und
//        Worktree aus Hooks bzw. .meta.json, HasTranscript als Merker (kein Dateizugriff je Snapshot).
//        Kurzform je Werkzeug-Eintrag (WaitKey, AttentionText) und FindTool, damit das tool_result im
//        Protokoll eine offene Freigabe des Agenten beendet.
//        Phase als Index (Zahl im Journal) und ihre Herkunft; die alte Heuristik für Workflow-Agenten
//        („fertig nach 4 s Ruhe“, WorkflowDone, GetState) ist entfallen.
//        EndRound lässt einen finalen Agenten unverändert; SetResult setzt das Ergebnis mit Vorrang
//        (Journal-result eines Workflow-Agenten, auch nach beendeter Runde); Merker ProvisionalRun (vorläufige
//        Zuordnung zu einem Lauf).
//        Merker FinalReadUntil (finale Agenten werden noch eine Frist lang nachgelesen).
//        Eine tool_use_id zählt nur einmal (Werkzeuge, offene Aufrufe, Einträge), wie die Ausgabe je message.id –
//        auch wenn das Protokoll nach /clear in einer neuen Datei weitergeht.
//        Auftrag eines Workflow-Agenten aus der berechneten Aufgabe im Rahmen des Harness von Claude Code 2.1.309;
//        Merker Label (Journal-label, Ersatz beim Neustart eines Laufs) und Merker JournalKey
//        (Journal-key, Ersatz vor label); der Kennsatz der berechneten Aufgabe zählt nur am Anfang einer Nachricht.
//        Zeile zum Öffnen je Werkzeug-Eintrag (AgentEntry.Line), der Patch aus dem
//        Hook ersetzt Diff und Zeile desselben tool_use_id (ApplyHookPatch, auch vor der Protokollzeile; B-b11), und
//        Lesezugriffe für die Workfiles (TakeReads). CwdBranch (Branch aus dem
//        cwd, Rückfall für WorktreeBranch) mit dem Merker CwdProbe.
//        Runden mit Nummer (Round, ab 1) und Spannen (Rounds, höchstens
//        MaxRounds, die ältesten fallen weg). Eine neue Runde beginnt nur, wenn die laufende beendet ist (RoundEnded:
//        Rundenende, Endzustand oder untätig) – das erste SubagentStart nach dem Agent-Aufruf bleibt in Runde 1.
//        EndRound liefert, ob die Runde jetzt endete; EndRound, Finish und SetIdle beenden die Spanne. Dazu
//        RoundResultText (Text des ◀ der laufenden Runde), ApplyBriefing, AddWorkLine
//        (Arbeitszeile mit neuer Version) und die Merker ShutdownApproved, CallerId und TeamKey.
//        CallerId steht im Vertrag (AgentSummary.CallerId) und ändert darum die Version;
//        Merker SeenSpawnLink für den Abgleich, der den Aufrufer berührt.
// Stand: 2026-12-06
using System.Text.Json;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Agents;

public enum AgentKind { Subagent, Teammate, WorkflowAgent }

/// <summary>Lebenszustand eines Agenten. „wartet“ ist kein Zustand, sondern eine Überlagerung
/// über „läuft“. Final sind Done, Error, Stopped und Ended.</summary>
public enum AgentState { Running, Idle, Done, Error, Stopped, Ended }
public enum EntryKind { Briefing, Text, Tool, Result }
public enum ToolStatus { Pending, Ok, Error }

/// <summary>Ein Lesezugriff aus dem Protokoll: <c>tool_use_id</c>, roher Pfad aus den
/// Eingaben (der Tracker prüft ihn), Zeile zum Öffnen.</summary>
internal readonly record struct ReadAccess(string ToolUseId, string Path, int Line);

public sealed class AgentEntry
{
    public required int Seq { get; init; }
    public required EntryKind Kind { get; init; }
    /// <summary>Tool-Name bei Kind=Tool, sonst leer.</summary>
    public string Title { get; init; } = string.Empty;
    /// <summary>Text bzw. Kurzzeile des Tool-Aufrufs.</summary>
    public string Text { get; init; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public DetailStyle DetailStyle { get; set; }
    public string? Output { get; set; }
    public ToolStatus Status { get; set; } = ToolStatus.Pending;
    public string? ToolUseId { get; init; }
    /// <summary>Dateipfad bei Edit, Write, Read (<c>file_path</c>) und NotebookEdit (<c>notebook_path</c>), nur als Text
    /// aus den Eingaben – nichts wird gelesen.</summary>
    public string? Path { get; init; }
    /// <summary>Edit und Write: beim <c>tool_use</c> aus den Eingaben (<see cref="DiffBuilder.FromStrings"/> bzw.
    /// <see cref="DiffBuilder.FromContent"/>), ersetzt durch <see cref="DiffBuilder.FromPatch"/>, wenn das
    /// <c>tool_result</c> einen nicht leeren <c>structuredPatch</c> hat; sonst null.</summary>
    public IReadOnlyList<DiffLine>? Diff { get; set; }
    /// <summary>Zeile zum Öffnen: beim <c>tool_use</c>
    /// Read <c>max(1, offset ?? 1)</c> (<c>offset</c> nur als JSON-Ganzzahl), Write 1, sonst null; mit einem Patch (aus dem
    /// <c>tool_result</c> oder dem Hook, <see cref="AgentModel.ApplyHookPatch"/>) die erste geänderte Zeile seines ersten
    /// Abschnitts (<c>newStart</c> plus führende Kontextzeilen, <see cref="PatchHunk.FirstChangedLine"/>).</summary>
    public int? Line { get; set; }
    /// <summary>Bei Kind=Tool die Kurzform der Eingabe nach <see cref="AttentionText.Summary"/>: ordnet eine offene
    /// Freigabe (ohne <c>tool_use_id</c>) diesem Aufruf zu – gleiches Werkzeug und gleiche Kurzform. Nicht im Vertrag.</summary>
    public string? WaitKey { get; init; }
}

public sealed class AgentModel
{
    public const int MaxEntries = 2000;
    /// <summary>Höchstens so viele Zeichen Ausgabe je Eintrag, der Hinweis am Ende eingeschlossen (Vertrag
    /// <c>AgentEntryDto.Output</c>); nie mitten in einem Ersatzpaar gekürzt.</summary>
    public const int MaxOutputChars = 20_000;
    /// <summary>So viele Arbeitszeilen hält <see cref="Recent"/>.</summary>
    private const int MaxRecent = 4;
    /// <summary>Höchstens so viele Zeichen je Arbeitszeile in <see cref="Recent"/> (mit „…“).</summary>
    private const int MaxRecentChars = 120;
    /// <summary><c>message.model</c> künstlicher Antworten; kein Modell.</summary>
    private const string SyntheticModel = "<synthetic>";
    /// <summary>So viele Hook-Patches zu noch unbekannten Einträgen merkt sich ein Agent (älteste fallen zuerst weg).</summary>
    internal const int MaxPendingHookPatches = 100;
    /// <summary>So viele Spannen hält <see cref="Rounds"/>.</summary>
    public const int MaxRounds = 500;

    private readonly Dictionary<string, AgentEntry> _toolById = new(StringComparer.Ordinal);
    /// <summary>Hook-Patches (<c>tool_response.structuredPatch</c> des <c>PostToolUse</c>), deren <c>tool_use</c> noch nicht
    /// im Protokoll steht; in der Reihenfolge des Eintreffens (<see cref="ApplyHookPatch"/>).</summary>
    private readonly OrderedDictionary<string, IReadOnlyList<PatchHunk>> _pendingHookPatches = new(StringComparer.Ordinal);
    /// <summary>Lesezugriffe seit dem letzten <see cref="TakeReads"/>.</summary>
    private readonly List<ReadAccess> _reads = [];
    private readonly Dictionary<string, long> _outputByMessage = new(StringComparer.Ordinal);
    private readonly List<AgentEntry> _entries = [];
    private int _seq;
    /// <summary>Letzte Arbeitszeilen; wird bei jeder Änderung ersetzt, nie verändert (der Snapshot gibt es weiter).</summary>
    private string[] _recent = [];
    /// <summary>Die laufende Runde hat ihr Ergebnis schon (EndRound höchstens einmal je Runde).</summary>
    private bool _roundEnded;
    /// <summary>Ergebnis-Eintrag der laufenden Runde; <see cref="SetResult"/> ersetzt ihn, statt einen zweiten anzuhängen.</summary>
    private AgentEntry? _roundResult;
    /// <summary>Auftrags-Eintrag; die berechnete Aufgabe des Harness ersetzt ihn (<see cref="ApplyHarnessTask"/>).</summary>
    private AgentEntry? _briefingEntry;
    /// <summary>Die erste Nutzernachricht war der Rahmen des Harness, die berechnete Aufgabe steht noch aus (bis zur
    /// ersten Antwort des Agenten).</summary>
    private bool _awaitHarnessTask;
    /// <summary>Spannen der Runden, älteste zuerst; die letzte gehört zur laufenden Runde (<see cref="Round"/>).</summary>
    private readonly List<RoundSpan> _spans = [];

    /// <summary>Anfang jeder Rahmen-Nachricht des Workflow-Harness (Claude Code 2.1.309).</summary>
    private const string HarnessPrefix = "[Workflow harness —";
    /// <summary>Kennzeichen der Nachricht mit der vom Skript berechneten Aufgabe.</summary>
    private const string HarnessComputedTask = "[Workflow harness — computed task]";
    /// <summary>Danach folgt die berechnete Aufgabe, jede Zeile eingerückt.</summary>
    private const string HarnessTaskFollows = "The computed task text follows:";

    public AgentModel(string id, AgentKind kind, string agentType, DateTimeOffset started)
    {
        Id = id;
        Kind = kind;
        AgentType = agentType;
        Name = agentType;
        Started = started;
        _spans.Add(new RoundSpan(1, started, null));
    }

    public string Id { get; }
    /// <summary>Kann nachträglich wechseln: auf WorkflowAgent, wenn der Workflow-Start erst später gemeldet wird, auf
    /// Teammate, wenn der Agent-Aufruf (<c>teammate_spawned</c>) erst nach dem <c>SubagentStart</c> kommt.</summary>
    public AgentKind Kind { get; internal set => Change(ref field, value); }
    /// <summary>Agententyp; beim Anreichern über den Agent-Aufruf ersetzbar (Platzhalter „agent“, bei Teammates der
    /// Name aus <c>SubagentStart</c>).</summary>
    public string AgentType { get; internal set => Change(ref field, value); } = string.Empty;
    public string Name { get; set => Change(ref field, value); } = string.Empty;
    public bool NameFixed { get; set; }
    /// <summary><c>label</c> aus der Journalzeile <c>started</c> eines Workflow-Agenten (auch der Name); nach einem
    /// Neustart des Laufs ersetzt ein neuer Agent mit gleichem <c>label</c> und Gate einen gestoppten.
    /// Merker des Trackers, nicht im Vertrag.</summary>
    internal string? Label { get; set; }
    /// <summary><c>key</c> aus der Journalzeile <c>started</c> eines Workflow-Agenten: Claude gibt einem neu gestarteten
    /// Agenten denselben <c>key</c> wie dem gestoppten, den er ersetzt; vor <see cref="Label"/> der Maßstab
    /// für den Ersatz beim Neustart. Merker des Trackers, nicht im Vertrag.</summary>
    internal string? JournalKey { get; set; }
    public string? Description { get; set => Change(ref field, value); }
    public string? Task { get; private set => Change(ref field, value); }
    public string? Briefing { get; private set; }
    public string? Result { get; private set; }
    /// <summary>Modell aus <c>tool_response.resolvedModel</c> des Agent-Aufrufs; erste Quelle.</summary>
    public string? ResolvedModel { get; internal set => Change(ref field, value); }
    /// <summary><c>message.model</c> der letzten Antwort im Protokoll, roh (z. B. „claude-opus-5-5“); zweite Quelle.
    /// Künstliche Antworten zählen nicht.</summary>
    public string? TranscriptModel { get; private set => Change(ref field, value); }
    /// <summary><c>model</c> der <c>.meta.json</c> (ein Alias wie „haiku“, ohne Version); nur Rückfall.</summary>
    public string? MetaModel { get; internal set => Change(ref field, value); }
    /// <summary>Rohe Modellkennung nach Vorrang; den Anzeigenamen macht erst <c>ModelNames.Display</c>.</summary>
    public string? Model => ResolvedModel ?? TranscriptModel ?? MetaModel;
    /// <summary>Sitzung des Ereignisses, das den Agenten anlegte; danach unveränderlich.</summary>
    public string? SessionId { get; init; }
    public string? TranscriptPath { get; set => Change(ref field, value); }
    public string? WorkflowKey { get; set => Change(ref field, value); }
    /// <summary>Phase eines Workflow-Agenten: Titel aus <c>journal.jsonl</c>, sonst <c>workflowPhase</c> der
    /// <c>.meta.json</c>; bei einer Zahl im Journal der Titel an diesem Index, falls bekannt.</summary>
    public string? Phase { get; set => Change(ref field, value); }
    /// <summary><c>phase</c> als Zahl im Journal: Index in <c>meta.phases</c> (0-basiert; nie beobachtet). Bestimmt das
    /// Gate vor dem Titel.</summary>
    internal int? PhaseIndex { get; set => Change(ref field, value); }
    /// <summary>Die Phase kommt aus dem Journal; <c>workflowPhase</c> der <c>.meta.json</c> ändert sie dann nicht mehr.
    /// Merker des Trackers.</summary>
    internal bool PhaseFromJournal { get; set; }
    /// <summary><see cref="WorkflowKey"/> ist nur vorläufig; Journal und Pfad ordnen endgültig zu. Das Ende dieses Laufs beendet den Agenten nicht.
    /// Merker des Trackers, nicht im Vertrag.</summary>
    internal bool ProvisionalRun { get; set; }
    /// <summary>Hintergrund-Agent (<c>async_launched</c>) oder Teammate.</summary>
    public bool Background { get; set => Change(ref field, value); }
    /// <summary><c>tool_use_id</c> des Agent-Aufrufs (Zuordnung der Meldungen).</summary>
    public string? ToolUseId { get; set; }
    public string? TeamName { get; set => Change(ref field, value); }
    public string? Color { get; set => Change(ref field, value); }
    /// <summary><c>cwd</c> des letzten Hook-Ereignisses mit der <c>agent_id</c> dieses Agenten.</summary>
    public string? Cwd { get; set => Change(ref field, value); }
    /// <summary><c>.meta.json</c> <c>worktreeBranch</c>.</summary>
    public string? WorktreeBranch { get; set => Change(ref field, value); }
    /// <summary>Branch aus dem <see cref="Cwd"/>, wenn es in einem verknüpften Worktree liegt; nicht im Vertrag – angezeigt wird <c>WorktreeBranch ?? CwdBranch</c>.</summary>
    public string? CwdBranch { get; internal set => Change(ref field, value); }
    /// <summary>Rohes <see cref="Cwd"/>, für das der Worktree-Rückfall zuletzt entschieden hat (Merker des Trackers, ändert
    /// die Version nicht): Ein Lesen gilt nur, solange dieses cwd gilt; dasselbe cwd wird nicht noch einmal gelesen.</summary>
    internal string? CwdProbe { get; set; }
    /// <summary><c>.meta.json</c> <c>worktreePath</c>, nur als Text.</summary>
    public string? WorktreePath { get; set; }
    /// <summary>Mindestens eine Zeile des Protokolls gelesen (auch eine ohne <c>message</c>); ersetzt die Frage an das
    /// Dateisystem je Snapshot.</summary>
    public bool HasTranscript { get; internal set => Change(ref field, value); }
    /// <summary>Letzte bis zu vier Arbeitszeilen (Text: erste Zeile; Werkzeug wie <see cref="LastTool"/>), anzeigefertig
    /// (eine Zeile, höchstens 120 Zeichen, ohne Präfix), älteste zuerst (Vertrag <c>AgentSummary.Recent</c>).</summary>
    public IReadOnlyList<string> Recent => _recent;

    public AgentState State { get; private set => Change(ref field, value); }
    public bool IsFinal => State is AgentState.Done or AgentState.Error or AgentState.Stopped or AgentState.Ended;

    /// <summary>Laufende Runde, ab 1; steigt nur in <see cref="Restart"/> nach einem
    /// Rundenende.</summary>
    public int Round { get; private set => Change(ref field, value); } = 1;
    /// <summary>Spannen der Runden für <c>MessageLog.RoundsFor</c>, älteste zuerst, höchstens <see cref="MaxRounds"/> (die
    /// ältesten fallen weg); die erste beginnt mit <see cref="Started"/>, die letzte gehört zu <see cref="Round"/>. Die Liste
    /// ändert sich mit dem Agenten – nur unter der Sperre des Trackers lesen.</summary>
    public IReadOnlyList<RoundSpan> Rounds => _spans;
    /// <summary>Die laufende Runde ist beendet: Rundenende (<see cref="EndRound"/>), Endzustand oder untätig. Erst danach
    /// beginnt <see cref="Restart"/> eine neue Runde.</summary>
    internal bool RoundEnded => _roundEnded || IsFinal || State == AgentState.Idle;
    /// <summary>Text des Ergebnis-Eintrags der laufenden Runde (◀ der Nachrichten; <see cref="SetResult"/> kann ihn
    /// ersetzen) oder null; <see cref="Restart"/> leert ihn.</summary>
    internal string? RoundResultText => _roundResult?.Text;
    /// <summary>Der Teammate hat das Herunterfahren zugesagt;
    /// <see cref="Restart"/> setzt es zurück. Merker des Trackers, nicht im Vertrag.</summary>
    internal bool ShutdownApproved { get; set; }
    internal string? CallerId { get; set => Change(ref field, value); }
    /// <summary>Zuletzt abgeglichenes Paar (<see cref="ToolUseId"/>, <see cref="CallerId"/>): Ein neues Paar berührt den
    /// Aufrufer. Merker des Trackers, nicht im
    /// Vertrag.</summary>
    internal (string? ToolUseId, string? CallerId) SeenSpawnLink { get; set; }
    /// <summary>Schlüssel des Team-Rahmens oder null (Vertrag <c>AgentSummary.TeamKey</c>).</summary>
    public string? TeamKey { get; internal set => Change(ref field, value); }

    /// <summary>Abgleich mit <c>background_tasks</c>: schon einmal mit <c>status</c> <c>running</c> gelistet.
    /// Merker des Trackers, nicht im Vertrag (ändert die Version nicht); eine neue Runde und ein Wechsel der Hauptsitzung
    /// setzen ihn zurück.</summary>
    internal bool ListedRunning { get; set; }
    /// <summary>Seit wann der gelistete Hintergrund-Agent in <c>background_tasks</c> fehlt (Uhr des Trackers); null =
    /// gelistet bzw. nie gelistet. Merker des Trackers, nicht im Vertrag; eine neue Runde und ein Wechsel der
    /// Hauptsitzung setzen ihn zurück.</summary>
    internal DateTimeOffset? MissingSince { get; set; }
    /// <summary>Bis wann der Tracker das Protokoll des finalen Agenten noch nachliest (Ende + <c>FinalReadGrace</c>;
    /// ein Workflow-Agent zusätzlich, solange sein Lauf läuft, und bis <c>FinalReadGrace</c> nach
    /// dessen Ende); null = nicht final oder die Frist ist vorbei und der Tailer zu. Merker des Trackers, nicht
    /// im Vertrag; <see cref="Restart"/> setzt ihn zurück.</summary>
    internal DateTimeOffset? FinalReadUntil { get; set; }

    /// <summary>Zuletzt gelesene <c>.meta.json</c>. Merker des Trackers.</summary>
    internal AgentMeta? Meta { get; set; }
    /// <summary>Protokollpfad, für den <see cref="MetaSince"/> und <see cref="MetaRead"/> gelten; ein anderer Pfad (Suche,
    /// Workflow-Teil) beginnt das Lesen der <c>.meta.json</c> von vorn. Merker des Trackers.</summary>
    internal string? MetaForPath { get; set; }
    /// <summary>Seit wann der Pfad bekannt ist (Uhr des Trackers); so lange, wie die Suche nach Protokollen dauert, wird
    /// die <c>.meta.json</c> versucht. Merker des Trackers.</summary>
    internal DateTimeOffset MetaSince { get; set; }
    /// <summary>Die <c>.meta.json</c> zum Pfad ist gelesen (oder zu groß bzw. gesperrt): <c>Poll</c> versucht es nicht
    /// mehr. Merker des Trackers.</summary>
    internal bool MetaRead { get; set; }

    public long ContextTokens { get; private set; }
    public long OutputTokens { get; private set; }
    public int ToolCount { get; private set; }
    public int PendingTools { get; private set; }
    public int MessageCount { get; private set; }
    public string? LastText { get; private set; }
    public string? LastTool { get; private set; }

    public DateTimeOffset Started { get; set; }
    /// <summary>Ende der letzten Runde bzw. Zeitpunkt des Endzustands; null, solange eine Runde läuft.</summary>
    public DateTimeOffset? Finished { get; private set => Change(ref field, value); }
    public DateTimeOffset? LastActivity { get; private set; }
    /// <summary>Steigt bei jeder Änderung eines Feldes von AgentSummary oder AgentDetail: Protokollzeile
    /// (Apply), Zustand, Runde, Anreichern.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<AgentEntry> Entries => _entries;

    public void Apply(TranscriptLine line, DateTimeOffset now)
    {
        MessageCount++;
        LastActivity = now;
        Version++;

        if (line.IsUser)
        {
            // toolUseResult steht je Zeile einmal: Der Patch gehört nur dann sicher zu einem Eintrag, wenn die Zeile genau
            // ein Ergebnis hat.
            var results = line.Blocks.Count(b => b is ToolResultBlock);
            foreach (var block in line.Blocks)
            {
                switch (block)
                {
                    case TextBlock t when Briefing is null:
                        SetBriefing(t.Text);
                        break;
                    case TextBlock t when _awaitHarnessTask && t.Text.StartsWith(HarnessComputedTask, StringComparison.Ordinal):
                        _awaitHarnessTask = false;
                        ApplyHarnessTask(t.Text);
                        break;
                    case ToolResultBlock r when _toolById.TryGetValue(r.ToolUseId, out var entry):
                        if (entry.Status == ToolStatus.Pending) PendingTools = Math.Max(0, PendingTools - 1);
                        entry.Output = LimitOutput(r.Text);
                        entry.Status = r.IsError ? ToolStatus.Error : ToolStatus.Ok;
                        if (results == 1 && line.Patch is { Count: > 0 } patch && HasDiff(entry.Title))
                            SetPatch(entry, patch);
                        // Gelesen ist eine Datei erst mit einem Ergebnis ohne Fehler.
                        if (!r.IsError && entry.Title == "Read" && entry.Path is { } readPath)
                            _reads.Add(new ReadAccess(r.ToolUseId, readPath, entry.Line ?? 1));
                        break;
                }
            }
            return;
        }

        if (!line.IsAssistant) return;
        _awaitHarnessTask = false;   // die berechnete Aufgabe kommt vor der ersten Antwort, danach nicht mehr

        if (!string.IsNullOrEmpty(line.Model) && line.Model != SyntheticModel) TranscriptModel = line.Model;
        if (line.Usage is { } u)
        {
            if (u.ContextTokens > 0) ContextTokens = u.ContextTokens;
            _outputByMessage[line.MessageId ?? Guid.NewGuid().ToString("N")] = u.OutputTokens;
            OutputTokens = _outputByMessage.Values.Sum();
        }

        foreach (var block in line.Blocks)
        {
            switch (block)
            {
                case TextBlock t when !string.IsNullOrWhiteSpace(t.Text):
                    LastText = t.Text.Trim();
                    Add(new AgentEntry { Seq = ++_seq, Kind = EntryKind.Text, Text = LastText });
                    AddRecent(TextUtil.FirstLine(LastText));
                    break;
                case ToolUseBlock tu when !string.IsNullOrEmpty(tu.Id) && _toolById.ContainsKey(tu.Id):
                    break;   // schon gezählt: eine tool_use_id zählt einmal, wie die Ausgabe je message.id
                case ToolUseBlock tu:
                    ToolCount++;
                    PendingTools++;
                    var summary = ToolFormat.Summary(tu.Input);
                    var (detail, style) = ToolFormat.Detail(tu.Name, tu.Input);
                    var e = new AgentEntry
                    {
                        Seq = ++_seq,
                        Kind = EntryKind.Tool,
                        Title = tu.Name,
                        Text = summary,
                        Detail = detail,
                        DetailStyle = style,
                        ToolUseId = tu.Id,
                        Path = ToolPath(tu.Name, tu.Input),
                        Diff = InputDiff(tu.Name, tu.Input),
                        Line = InputLine(tu.Name, tu.Input),
                        WaitKey = AttentionText.Summary(tu.Name, tu.Input),
                    };
                    Add(e);
                    if (!string.IsNullOrEmpty(tu.Id))
                    {
                        _toolById[tu.Id] = e;
                        // Der Hook kam vor der Protokollzeile (der Regelfall bei Workflow-Agenten, B-b11).
                        if (_pendingHookPatches.Remove(tu.Id, out var hookPatch) && HasDiff(tu.Name)) SetPatch(e, hookPatch);
                    }
                    LastTool = string.IsNullOrEmpty(summary) ? tu.Name : $"{tu.Name} {summary}";
                    AddRecent(LastTool);
                    break;
            }
        }
    }

    /// <summary>Für jede Änderung außerhalb von <see cref="Apply"/>, die Kachel oder Detailansicht betrifft.
    /// Die Eigenschaften mit Änderungsprüfung rufen es selbst.</summary>
    internal void Touch() => Version++;

    /// <summary>Auftrag von außen wie aus der ersten
    /// Nutzernachricht: nur, solange <see cref="Briefing"/> leer ist; danach ändert das Protokoll ihn nicht mehr.</summary>
    internal void ApplyBriefing(string text)
    {
        if (Briefing is not null || string.IsNullOrEmpty(text)) return;
        SetBriefing(text);
        Touch();
    }

    /// <summary>Arbeitszeile von außen wie
    /// <see cref="AddRecent"/>, mit neuer Version.</summary>
    internal void AddWorkLine(string line)
    {
        AddRecent(line);
        Touch();
    }

    /// <summary>Werkzeug-Eintrag zu einer <c>tool_use_id</c> dieses Protokolls (auch einer, der aus
    /// <see cref="Entries"/> schon herausgefallen ist); null, wenn unbekannt.</summary>
    internal AgentEntry? FindTool(string toolUseId) => _toolById.GetValueOrDefault(toolUseId);

    /// <summary>
    /// Patch aus dem Hook <c>PostToolUse</c> Edit/Write (<c>tool_response.structuredPatch</c>, B-b11): ersetzt Diff und
    /// Zeile des Eintrags mit derselben <c>tool_use_id</c> (auch bei Workflow-Agenten, deren Protokolle fast nie ein
    /// <c>toolUseResult</c> haben) und erhöht die Version. Steht der Eintrag noch nicht im Protokoll, merkt der Agent den
    /// Patch (höchstens <see cref="MaxPendingHookPatches"/>, die ältesten fallen weg) und wendet ihn beim Anlegen des
    /// Eintrags an. Nur für Werkzeuge mit Diff (Edit, Write); ein leerer Patch ändert nichts.
    /// </summary>
    internal void ApplyHookPatch(string toolUseId, IReadOnlyList<PatchHunk> patch)
    {
        ArgumentNullException.ThrowIfNull(toolUseId);
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.Count == 0) return;
        if (_toolById.TryGetValue(toolUseId, out var entry))
        {
            if (!HasDiff(entry.Title)) return;
            SetPatch(entry, patch);
            Touch();
            return;
        }
        _pendingHookPatches[toolUseId] = patch;   // derselbe Hook noch einmal: ersetzt, Platz bleibt
        while (_pendingHookPatches.Count > MaxPendingHookPatches) _pendingHookPatches.RemoveAt(0);
    }

    /// <summary>Lesezugriffe seit dem letzten Aufruf: <c>tool_use_id</c>, roher Pfad aus
    /// den Eingaben, Zeile (<see cref="AgentEntry.Line"/>); leert die Liste. Der Tracker übernimmt sie nach jeder Zeile.</summary>
    internal IReadOnlyList<ReadAccess> TakeReads()
    {
        if (_reads.Count == 0) return [];
        var reads = _reads.ToArray();
        _reads.Clear();
        return reads;
    }

    /// <summary>Bekannte Kennung in <c>SubagentStart</c>: aus jedem Zustand → läuft, <see cref="Finished"/> leer,
    /// die Runde darf wieder ein Ergebnis bekommen. Eine neue Runde (<see cref="Round"/> + 1, neue Spanne ab
    /// <paramref name="now"/>) nur, wenn die laufende beendet ist – das erste
    /// <c>SubagentStart</c> nach dem Agent-Aufruf bleibt in Runde 1. Der Abgleich mit <c>background_tasks</c> beginnt von
    /// vorn (eine fortgesetzte Runde läuft nicht unbedingt im Hintergrund), die Zusage zum Herunterfahren gilt nicht mehr.</summary>
    public void Restart(DateTimeOffset now)
    {
        if (RoundEnded)
        {
            CloseSpan(now, replace: false);   // eine noch offene Spanne endet spätestens jetzt
            Round++;
            _spans.Add(new RoundSpan(Round, now, null));
            if (_spans.Count > MaxRounds) _spans.RemoveRange(0, _spans.Count - MaxRounds);
        }
        ShutdownApproved = false;
        _roundEnded = false;
        _roundResult = null;
        ListedRunning = false;
        MissingSince = null;
        FinalReadUntil = null;
        State = AgentState.Running;
        Finished = null;
        LastActivity = now;
    }

    /// <summary>Ende einer Runde: Ergebnis-Eintrag, <see cref="Result"/>, <see cref="Finished"/>; ändert den Zustand
    /// nicht. Höchstens einmal je Runde (kommt nach <c>SubagentStop</c> noch die Meldung derselben Runde, bleibt das
    /// Ergebnis). Ohne Text gilt der letzte Text des Agenten. Ein finaler Agent bleibt unverändert: Ein spätes
    /// <c>SubagentStop</c> oder eine Meldung nach Abbruch, Abgleich, Sitzungs- oder Prozessende verschöbe sonst den
    /// Zeitpunkt des Endes und hängte einem gestoppten Agenten ein Ergebnis an. Die Spanne der Runde endet mit
    /// <paramref name="now"/>. true, wenn die Runde jetzt endete.</summary>
    public bool EndRound(string? result, DateTimeOffset now)
    {
        if (_roundEnded || IsFinal) return false;
        _roundEnded = true;
        Finished = now;
        CloseSpan(now, replace: true);
        var text = string.IsNullOrWhiteSpace(result) ? LastText : result.Trim();
        if (!string.IsNullOrEmpty(text))
        {
            Result = text;
            LastText = text;
            _roundResult = new AgentEntry { Seq = ++_seq, Kind = EntryKind.Result, Text = text };
            Add(_roundResult);
        }
        Touch();
        return true;
    }

    /// <summary>
    /// Ergebnis mit Vorrang: das <c>result</c> eines Workflow-Agenten in <c>journal.jsonl</c>, die Rückgabe von
    /// <c>agent()</c> (bei <c>schema</c> das JSON) – Vorrang vor <c>last_assistant_message</c>.
    /// Läuft die Runde noch, wie <see cref="EndRound"/>. Sonst – auch nach <c>SubagentStop</c> und bei einem
    /// fertigen Agenten – ersetzt es Ergebnis, letzten Text und den Ergebnis-Eintrag der Runde (gleiche <c>Seq</c>, die
    /// Detailansicht befüllt ihn neu); <see cref="Finished"/> bleibt, die Version steigt. Fehler, gestoppt und beendet
    /// bleiben unverändert, ebenso ein Ergebnis ohne Text.
    /// </summary>
    internal void SetResult(string? result, DateTimeOffset now)
    {
        if (State is AgentState.Error or AgentState.Stopped or AgentState.Ended) return;
        if (!_roundEnded && !IsFinal)
        {
            EndRound(result, now);
            return;
        }
        if (string.IsNullOrWhiteSpace(result)) return;
        var text = result.Trim();
        if (text == Result) return;
        _roundEnded = true;
        Result = text;
        LastText = text;
        var old = _roundResult;
        var index = old is null ? -1 : _entries.IndexOf(old);
        _roundResult = new AgentEntry { Seq = index >= 0 ? old!.Seq : ++_seq, Kind = EntryKind.Result, Text = text };
        if (index >= 0) _entries[index] = _roundResult;   // Einträge werden ersetzt, nie verändert (Snapshot)
        else Add(_roundResult);
        Touch();
    }

    /// <summary>Endzustand (Done, Error, Stopped, Ended); <see cref="Finished"/> = <paramref name="now"/>, wenn noch
    /// leer, ebenso das Ende der offenen Spanne. Ein finaler Agent bleibt, wie er ist – einzige Ausnahme: fertig → Fehler
    /// (die Meldung eines Hintergrund-Agenten mit <c>failed</c> nach seinem <c>SubagentStop</c>); aus Fehler wird nie
    /// fertig.</summary>
    public void Finish(AgentState state, DateTimeOffset now)
    {
        if (state is AgentState.Running or AgentState.Idle)
            throw new ArgumentOutOfRangeException(nameof(state), state, "Kein Endzustand.");
        if (IsFinal && !(State == AgentState.Done && state == AgentState.Error)) return;
        State = state;
        Finished ??= now;
        CloseSpan(Finished ?? now, replace: false);
    }

    /// <summary>Teammate untätig: Ende der Runde, falls noch offen (die Spanne endet
    /// spätestens jetzt); endet mit dem nächsten <see cref="Restart"/>.</summary>
    public void SetIdle(DateTimeOffset now)
    {
        State = AgentState.Idle;
        CloseSpan(now, replace: false);
    }

    /// <summary>Ende der letzten Spanne: <paramref name="replace"/> setzt es immer (Rundenende), sonst nur, wenn sie noch
    /// offen ist (Endzustand, untätig, neue Runde). Die Version folgt dem Aufrufer (Zustand bzw. Rundenende).</summary>
    private void CloseSpan(DateTimeOffset at, bool replace)
    {
        var last = _spans[^1];
        if (!replace && last.Ended is not null) return;
        _spans[^1] = last with { Ended = at };
    }

    /// <summary>Erste Zeile des Auftrags aus dem Agent-Aufruf, gekürzt auf 80 Zeichen – nur, bis das Protokoll den
    /// Auftrag liefert.</summary>
    internal void SetTaskHint(string? prompt)
    {
        if (Briefing is not null) return;
        var first = TextUtil.FirstLine(prompt);
        if (first.Length > 0) Task = TextUtil.Clip(first, 80);
    }

    /// <summary>
    /// Auftrag aus der ersten Nutzernachricht: <see cref="Briefing"/>, Auftragszeile (<see cref="Task"/>, 80 Zeichen) und
    /// bei Workflow-Agenten ohne festen Namen der Name (48 Zeichen) aus ihrer ersten nicht leeren Zeile.
    /// Workflow-Agenten in Claude Code 2.1.309 (Lauf mit echtem Claude Code, 2026-10-23): Beginnt die
    /// Nachricht mit dem Rahmen des Harness (<c>[Workflow harness — user request] …</c>, darunter eingerückt die
    /// weitergereichte Bitte des Nutzers), steht der eigentliche Auftrag in der Nachricht mit
    /// <c>[Workflow harness — computed task]</c> (meist die zweite) hinter „The computed task text follows:“, jede Zeile
    /// eingerückt (<see cref="ApplyHarnessTask"/>). Bis sie kommt, gilt die erste Zeile ohne die Rahmen-Kopfzeile. Der
    /// Kennsatz zählt nur am Anfang einer Nachricht: Rahmenzeilen stehen in Spalte 0, der Harness rückt alles
    /// Weitergereichte ein („a frame-like line at column zero inside it would be forged“) – steht er in der Bitte des
    /// Nutzers, ist er kein Auftrag.
    /// </summary>
    private void SetBriefing(string text)
    {
        Briefing = text;
        _briefingEntry = new AgentEntry { Seq = ++_seq, Kind = EntryKind.Briefing, Text = text };
        Add(_briefingEntry);
        if (!text.StartsWith(HarnessPrefix, StringComparison.Ordinal))
        {
            SetTaskLine(TextUtil.FirstLine(text));
            return;
        }
        if (text.StartsWith(HarnessComputedTask, StringComparison.Ordinal) && ApplyHarnessTask(text)) return;
        _awaitHarnessTask = true;
        var newline = text.IndexOf('\n');
        var rest = TextUtil.FirstLine(newline < 0 ? null : text[(newline + 1)..]);
        if (rest.Length > 0) SetTaskLine(rest);
    }

    /// <summary>Auftragszeile und – bei Workflow-Agenten ohne festen Namen (Journal-<c>label</c>) – der Name.</summary>
    private void SetTaskLine(string line)
    {
        Task = TextUtil.Clip(line, 80);
        if (Kind == AgentKind.WorkflowAgent && !NameFixed) Name = TextUtil.Clip(line, 48);
    }

    /// <summary>
    /// Berechnete Aufgabe des Harness: ab der ersten nicht leeren eingerückten Zeile hinter
    /// „The computed task text follows:“ alle Zeilen ohne deren Einrückung (tiefere Einrückung bleibt) – sie ersetzt
    /// <see cref="Briefing"/> und den Auftrags-Eintrag (gleiche <c>Seq</c>, neues Objekt); ihre erste Zeile ist die
    /// Auftragszeile und, ohne <c>label</c>, der Name. Ohne eingerückte Zeile false (der Auftrag bleibt).
    /// </summary>
    private bool ApplyHarnessTask(string text)
    {
        var at = text.IndexOf(HarnessTaskFollows, StringComparison.Ordinal);
        if (at < 0) return false;
        var lines = text[(at + HarnessTaskFollows.Length)..].Split('\n').Skip(1).Select(l => l.TrimEnd('\r')).ToList();
        var first = lines.FindIndex(l => l.Length > 0 && char.IsWhiteSpace(l[0]) && !string.IsNullOrWhiteSpace(l));
        if (first < 0) return false;
        var indent = lines[first][..(lines[first].Length - lines[first].TrimStart().Length)];
        var task = string.Join('\n', lines.Skip(first).Select(l =>
            l.StartsWith(indent, StringComparison.Ordinal) ? l[indent.Length..] : l.TrimStart())).TrimEnd();

        Briefing = task;
        var old = _briefingEntry;
        var index = old is null ? -1 : _entries.IndexOf(old);
        _briefingEntry = new AgentEntry { Seq = index >= 0 ? old!.Seq : ++_seq, Kind = EntryKind.Briefing, Text = task };
        if (index >= 0) _entries[index] = _briefingEntry;   // Einträge werden ersetzt, nie verändert (Snapshot)
        else Add(_briefingEntry);
        SetTaskLine(TextUtil.FirstLine(task));
        Touch();
        return true;
    }

    /// <summary>Ausgabe eines Eintrags: höchstens <see cref="MaxOutputChars"/> Zeichen einschließlich des Hinweises; nie
    /// mitten in einem Ersatzpaar (dann ein Zeichen weniger). <c>TranscriptLine</c> kürzt vorher schon auf 20 000 Zeichen
    /// plus Hinweis; dessen Hinweis fällt hier mit weg.</summary>
    private static string LimitOutput(string text) => TextUtil.TruncateWithin(text, MaxOutputChars);

    /// <summary>Werkzeuge mit Diff im Verlauf (Vertrag <c>AgentEntryDto.Diff</c>).</summary>
    private static bool HasDiff(string tool) => tool is "Edit" or "Write";

    /// <summary>Diff und Zeile aus einem nicht leeren Patch (<c>toolUseResult</c> oder Hook).</summary>
    private static void SetPatch(AgentEntry entry, IReadOnlyList<PatchHunk> patch)
    {
        entry.Diff = DiffBuilder.FromPatch(patch);
        entry.Line = patch[0].FirstChangedLine;
    }

    /// <summary>Zeile beim <c>tool_use</c>: Read <c>max(1, offset ?? 1)</c> (<c>offset</c> nur als JSON-Ganzzahl), Write 1
    /// (neu geschrieben, von vorn), sonst null (Edit bekommt sie erst mit dem Patch).</summary>
    private static int? InputLine(string tool, JsonElement input) => tool switch
    {
        "Read" => Math.Max(1, input.TryGet("offset", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var n) ? n : 1),
        "Write" => 1,
        _ => null,
    };

    /// <summary>Pfad aus den Eingaben, nur ein gültiger JSON-Text.</summary>
    private static string? ToolPath(string tool, JsonElement input)
    {
        var field = tool switch
        {
            "Edit" or "Write" or "Read" => "file_path",
            "NotebookEdit" => "notebook_path",
            _ => null,
        };
        return field is not null && input.TryGet(field, out var v) && v.TryGetString(out var path) && path.Length > 0 ? path : null;
    }

    /// <summary>Diff aus den Eingaben: Edit aus <c>old_string</c>/<c>new_string</c>, Write aus <c>content</c>; Texte
    /// ersetzend gelesen (Anzeige), nur JSON-Texte.</summary>
    private static IReadOnlyList<DiffLine>? InputDiff(string tool, JsonElement input)
    {
        switch (tool)
        {
            case "Edit":
                var oldText = InputText(input, "old_string");
                var newText = InputText(input, "new_string");
                return oldText is null && newText is null ? null : DiffBuilder.FromStrings(oldText ?? string.Empty, newText ?? string.Empty);
            case "Write":
                return InputText(input, "content") is { } content ? DiffBuilder.FromContent(content) : null;
            default:
                return null;
        }
    }

    private static string? InputText(JsonElement input, string name) =>
        input.TryGet(name, out var v) ? v.GetStringOrReplacement() : null;

    /// <summary>Hängt eine Arbeitszeile an <see cref="Recent"/> (eine Zeile, höchstens 120 Zeichen); hält die letzten vier.</summary>
    private void AddRecent(string line)
    {
        var text = TextUtil.Clip(line, MaxRecentChars);
        if (text.Length == 0) return;
        var keep = Math.Min(_recent.Length, MaxRecent - 1);
        var next = new string[keep + 1];
        Array.Copy(_recent, _recent.Length - keep, next, 0, keep);
        next[keep] = text;
        _recent = next;
    }

    private void Add(AgentEntry e)
    {
        _entries.Add(e);
        if (_entries.Count > MaxEntries) _entries.RemoveRange(0, _entries.Count - MaxEntries);
    }

    /// <summary>Setzt ein Feld und erhöht die Version nur bei einer echten Änderung.</summary>
    private void Change<T>(ref T slot, T value)
    {
        if (EqualityComparer<T>.Default.Equals(slot, value)) return;
        slot = value;
        Touch();
    }
}
