// ArchiveTexts.En.cs – englische Texte des Archivs im Kern
// Stand: 2026-12-07
using ClaudeCockpit.Core.Archive;

namespace ClaudeCockpit.Core.Texts;

internal sealed class ArchiveTextsEn : ArchiveTexts
{
    public override string NotRunningText => "The archive service is not running.";

    public override string BusyText => "Another Cockpit is using the storage location right now.";

    public override string UnreachableText => "The storage location is not reachable.";

    public override string InvalidPathText => "Invalid path.";

    public override string PackedLaterText =>
        "Another Cockpit is building the index of this packed archive right now; please open it again later.";

    public override string OtherVersionText => "This archive has a different version than this Cockpit.";

    public override string FutureRefusal => "The period must end before today.";

    public override string EmptyRefusal => "There are no sessions in the period.";

    public override string SpaceError => "Not enough space to pack.";

    public override string IndexSpaceRefusal(long neededBytes) =>
        $"Not enough space: cleaning up the index needs {ArchivePacker.Gigabytes(neededBytes)} GB.";

    public override string NestedError => "The target must not be the storage location, inside it, or contain it.";

    public override string MissingError => "The storage location does not exist.";

    public override string TargetArchiveError => "There is already an archive at the target.";

    public override string TargetBusyError => "The target is in use.";

    public override string OpenDatabaseError => "A database at the storage location is still open.";

    public override string UnderClaudeFolder => "The target is in Claude's folder; the Cockpit creates nothing there.";

    public override string UnderClaudeZip =>
        "This packed archive is in Claude's folder. The Cockpit creates nothing there – please copy the file to another location first.";

    public override string TargetNeedsRoom(long neededBytes) =>
        $"Not enough space at the target: {ArchivePacker.Gigabytes(neededBytes)} GB are needed.";

    public override string TargetNoRoom => "Not enough space at the target.";

    public override string TargetNameTaken => "A file with the same name already exists at the target.";

    public override string CopyMismatch => "The copy at the target does not match the original.";

    public override string MoveFailedDetail(string detail) => "Moving failed: " + detail;

    public override string MoveLeftovers(int failed) => failed == 1
        ? "Moved; 1 file at the old location could not be deleted."
        : $"Moved; {N(failed)} files at the old location could not be deleted.";

    public override string NotLocalText => "Only folders on a local drive can be used as a storage location.";

    public override string NetworkFolderText =>
        "Network drives cannot be used as a storage location: the archive database needs a local drive.";

    public override string NetworkZipText =>
        "The Cockpit does not open packed archives on a network drive – please copy the file to a local drive first.";

    public override string ZipNotLocalText => "The Cockpit only opens packed archives from a local drive.";

    public override string ChangedText => "The archive has just changed – please search again.";

    public override string FailedText => "The request to the archive failed; details are in the log.";

    public override string UnknownAgentText => "This agent is not (or no longer) in the archive.";

    public override string TermTooShort => "Each search term needs at least 3 characters.";

    public override string SetUpText(string folder) =>
        $"Archive set up: conversations are saved in {folder} and can be searched in the Hub – change under \"Archive\" › \"Storage locations…\".";

    public override string SpaceText(long? freeBytes, string drive) => freeBytes is { } free
        ? $"Low space for the archive: {ArchiveSchedule.Size(free)} free on {drive} – pack a period or change the storage location"
        : $"Low space for the archive on {drive} – pack a period or change the storage location";

    public override string RoomText(ArchiveRoom room)
    {
        var (free, needed) = RoomFigures(room);
        return $"Not enough space for the archive on {room.Drive} ({free} GB free, about {needed} GB needed) – choose another folder";
    }

    public override string ArchiveFileGone(string name) => $"The file no longer exists: {name}";

    public override string ArchivePackFailed => "Packing failed; details are in the log.";

    public override string ArchiveOpenPackedFailed => "The packed archive could not be opened; details are in the log.";

    public override string ArchiveMoveFailed => "Moving failed; details are in the log.";

    public override string ArchiveMoved(int files) => files == 1 ? "Archive moved (1 file)." : $"Archive moved ({N(files)} files).";

    public override string ArchiveMovedNotSaved(string target, string reason) =>
        $"The archive is now in {target}, but the storage locations were not saved ({reason}). Please choose {target} as a location under \"Storage locations…\".";

    public override string ArchiveMoveNoRoom => "Not enough space at the target to take everything along – nothing moved.";

    public override string EventCommand => "Command";

    public override string EventThinking => "Thinking";

    public override string EventText => "Text";

    public override string EventApiError => "API error";

    public override string EventSummary => "Summary";

    public override string EventNote => "Note";

    public override string EventYou => "You";

    public override string EventPrompt => "Prompt";

    public override string EventLogMessage => "Log message";

    public override string EventBackgroundTask => "Background task";

    public override string EventAgent => "Agent";

    public override string EventResult => "Result";

    public override string EventMessage => "Message";

    public override string EventInterrupted => "interrupted";

    public override string EventRejected => "rejected";

    public override string EventOther => "Other";

    public override string EventUnknown => "unknown";

    public override string EventBlock => "Block";

    public override string OpenPackedTitle => "Open packed archive";

    public override string PackedFilter => "Packed archives (*.zip)|*.zip";

    public override string ChooseProjectFolderTitle => "Choose project folder";

    public override string ChooseProjectLocationTitle => "Choose storage location for this project";
}
