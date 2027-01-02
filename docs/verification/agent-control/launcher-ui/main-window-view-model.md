### MainWindowViewModel

#### Verification Approach

`MainWindowViewModel` is verified with unit tests defined in `MainWindowViewModelTests.cs` (including adding one folder
or several and the Git-repository check), `RepoGroupingTests.cs` (sections, collapse, filter, rename and removal of
groups, group colors), `RepoGroupTreeTests.cs` (nested groups: the tree listing, creating, moving, dropping, renaming
and removing a group inside another), `RepoOrderingTests.cs` (the user's own order: stability, new repos, the legacy
seed, Move, drag and drop, filtering, persistence, and the order of the groups),
`MainWindowViewModelPersistenceTests.cs` (every change the user makes when the settings file cannot be written,
including the Retry/Discard question of a background add), `MainWindowViewModelRecheckTests.cs` (the periodic upgrade
re-check, on a fake clock), `MainWindowViewModelSkippedUpgradeCheckTests.cs` (a card the background upgrade check
skipped while busy is checked once its action ends, on a real clone with its start-up read held at a
`GatedBackgroundWorkRunner`) and `MainWindowViewModelCloneTests.cs` (the group choices of the clone dialog and the
clone: on a `GitStub` whose `clone` can create the destination and hang, plus a clone of a local bare repository with
the real git, never the network). The background add and the background card refresh after a settings save are verified
through the view model's two constructor seams rather than timing: `backgroundWork` takes a `GatedBackgroundWorkRunner`
(a test helper that counts every piece of work and holds it until the test releases it), so a test asserts what holds
while the folders are still being checked - the add has returned to its caller, nothing is added, the global progress
shows the count - and `saveSettings` takes a delegate that counts saves, can hold them at a gate (or one write at a
`TaskCompletionSource` of its own, released to succeed or to fail), records every write's start and end in order, and
can fail on demand, so "one save per batch", Cancel, Retry, Discard, a change made while a save is held and the order of
the close's write are deterministic. Every save runs through the view model's background settings writer on a worker
thread, so a test that reads the settings file after a change first awaits `FlushSettingsAsync` (which writes what is
waiting and completes when the writes have ended), or, after a close that did not wait, `CloseSettingsWrite`, and the
persistence tests create their view model with no synchronization context current, so a failed background write is
reported before that flush completes; two of them use a `FakeTimeProvider` so a change stays waiting until the test
flushes. Tests that apply settings or add in the background await `PendingRefresh`, the apply's task or the add's task
before asserting. Each test constructs a real `MainWindowViewModel` against a unique temporary configuration directory
(via `SettingsStore`) and unique temporary repo directories, so tests are hermetic and can run in parallel with each
other, subject to the `RealProcess` xUnit collection (which disables parallelization) since constructing a view model
with recent repos starts background git reads through the shared refresh queue, which spawn real git subprocesses via
`GitStub` or the system git executable. The temporary repo folders that tests add are made the top folder of a Git
repository as far as the add is concerned by a `.git` folder whose `HEAD` names a branch (`ref: refs/heads/main`), so
the real `GitClient.IsRepositoryRoot` accepts them and the branch is read without starting git; the tests of the Git
check create folders without `.git`, with a `.git` file, and subfolders. No Avalonia `Window` is constructed by the
tests of this unit; only the view-model class itself is under test (the headless `UiThread` application only supplies
the UI dispatcher the view model posts to). Behavior that needs the window - the held close, the operating-system
shutdown and a drop from the file manager - is verified at the `LauncherUI` subsystem level in
`MainWindowResponsivenessWindowTests.cs` (see the subsystem verification document), and the unit requirements it
supports are verified here directly. The group operations (Pull all, Refresh, Switch branch) run through the view
model's real `GroupOperationRunner`, a documented dependency, so these tests verify them end to end at this unit's
interface; the runner's own mechanics (the progress text, the cancellation, the shared source-read scope, the clean plan
and the wording of the summaries) are verified with its own unit tests. The section headers' status summaries are
verified in `MainWindowViewModelGroupStatusSummaryTests.cs`: most tests build the view model with no synchronization
context current, so a card change recomputes the summaries at once on the thread that made it and the headers are
current as soon as the cards' state has settled (missing repos are folders that do not exist, upgrades come from a
`FakePackageSourceProvider` that publishes a newer version of the pinned package, committed agent files from a real
repository made by `GitRepositoryFixture`); the coalescing test builds the view model on the headless Avalonia UI thread
(`HeadlessTestApp.Run`), changes three cards on a worker thread (`HeadlessTestApp.RunOffUiThread`) and then runs the UI
thread's jobs, so that the header is seen not to change off the UI thread and to change once, straight to its final
number.

#### Test Environment

N/A - standard test environment; `RealProcess` collection applies (see Verification Approach).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- Repo cards are created for every recent repo recorded in settings on construction.
- Add/remove operations correctly mutate both in-memory collections and persisted settings.
- Only the top folder of a Git repository (a `.git` folder or file directly in it) is added, by every add path; a
  subfolder, a plain folder and a file are refused as not a Git repository, a missing path as missing, and repos already
  in the list are kept whatever their folders hold.
- Adding several folders reports one outcome per distinct folder, in order, goes on past a folder that is refused,
  saves the whole batch once (all or nothing: when that save fails nothing is added and every folder that would have
  been added or moved is reported as not saved) and opens a collapsed target group in that save; the message for the
  user is nothing when everything was
  added, the single-add message for one folder, and one summary by kind of outcome (at most five names per line) for
  several.
- A background add returns to its caller while its folders are checked, adds nothing until all are checked, reports
  its progress (0 of the total first, then each checked folder) in the global progress and clears it when it ends,
  re-checks the list when it commits (a repo listed meanwhile is not added twice), does not check the working tree of a
  new repo, waits for an add already running, stops with nothing saved or added when canceled, and on a failed save asks
  Retry (which adds the batch) or Discard (which, like no one to ask, leaves memory, the cards, the list and the file -
  including repos the add would have moved - as saved).
- Applying settings returns before the cards' background refresh has read anything, shows "Refreshing
  repositories..." without Cancel while it runs and clears it when done.
- Search filtering and the user's own ordering (favorites first, then the stored order, never launch time) produce the
  documented result for every tested input.
- A launch, a refresh and applying settings never reorder the cards; a new repo goes to the end; settings without a
  stored order are arranged once as favorites first and then by recency, and a stored order is kept as it is.
- Move and drop reorder within a section (and between sections, setting group or favorite as the menu and the star do),
  refuse what does not apply, change nothing when saving fails, are off while the filter has text, and the order is
  saved and survives applying settings and removing a repo.
- Applying updated settings preserves the repo list and its order and invalidates the shared
  package-version cache.
- Applying settings drops cached package results only for sources that were edited or removed.
- Constructing the view model reads no package source; upgrade availability is checked in the
  background, and an unreachable source does not stop the other sources from offering their upgrades.
- While the application runs the cards' upgrade availability is checked again every five minutes (never asking for a
  sign-in, skipping cards that are busy, missing or without a pin, reading each source once per round - also a
  source that cannot be read, which is read again by the next round - never overlapping rounds) until the view
  model is disposed.
- The connection-test provider shares the application's session credentials with the cards, and for a Git source is a
  Git provider that is interactive and runs the configured git after its version check.
- With no repo in a group the list is flat and has no header; with groups it is sectioned
  (Favorites, the groups in the user's order - alphabetically until the user orders them - then Ungrouped), a favorite
  is listed once, collapsed sections hide their
  cards but keep their headers, a filter shows every match (even in a collapsed group) and leaves the
  remembered state alone, and group changes are stored in the settings file only.
- A group's color is stored in the settings only, shown on its header and on the tiles of its repos without a color of
  their own, refused for an unknown color, an unknown group or a built-in section, follows a rename, and is forgotten
  with the group's position when the group is removed or loses its last repo; applying settings keeps both.
- Groups move up and down and are dropped before or after another group, the full order of the groups is stored and
  read by the next start, and a move or drop that does not apply (an end, a built-in section, a group without a
  section, the group itself, while the filter has text) is refused with its reason, changing nothing.
- A group can be moved into another group, or to the top level, as the last subgroup, without dragging; only valid
  targets are offered, and a move that does not apply is refused with its reason, changing nothing.
- Several cards can be moved into a group, or out of their groups, in one saved change that changes only their
  groups, with the same name rules as one card.
- The group-name prompt validates as the user types and completes exactly once.
- Every change the user makes (favorite, group, card color, group color, group order, recorded launch, collapse, group
  rename and removal,
  adding and removing a repo) is applied and written when the settings can be saved; when they cannot, nothing changes
  (settings, cards, displayed list, file), a later unrelated save does not write the failed change, the user is told
  (changes from a card or a header button) or the operation fails to its caller (the others).
- A confirmed save (an add, the Settings window's settings) that is still being written when the window closes is
  decided once, by the close, and changes nothing of the closed view model when it ends afterwards: no card is built,
  the live settings are not replaced and the theme is not applied; the file holds its change exactly when its write
  succeeded.
- No change made in the window before it closes is lost to a confirmed write still running at the close, even when
  that write outlasts the close's wait: the close's write follows that write, never precedes it, and holds the change
  made meanwhile together with the confirmed change when its write succeeded, or without it when its write failed.
- Overlapping confirmed saves at the close (an add and the Settings window's settings) leave the file with the change
  of each one whose write succeeded and without the change of each one whose write failed.
- The clone dialog's group choices are Ungrouped first, then every group in the order the list shows them, each named by
  its path through the tree.
- A clone runs through the background work runner, so the calling thread is free while git works; the strip shows
  `Cloning {folder}...` with a Cancel button named for the clone and is idle again however the clone ended; Cancel (or
  disposing the view model) stops git, removes the partial folder, adds nothing and says nothing.
- After a successful clone the folder is added through the add path into the chosen group and saved; when that save
  fails and is discarded the folder stays on disk, no card is added and the notice says so.
- A clone that fails is reported as `Cloning failed:` with git's message (without the `Cloning into` progress line,
  credentials removed) or the exit code, adds nothing and throws nothing; a destination that is no longer usable fails
  without starting git or touching the folder; an invalid group name is refused before anything starts.
- A second clone into a destination that is being cloned into, in any letter case, is refused without starting git; the
  destination is free again once the clone has ended.

- Clean on a selection: a confirmation that states what the user must know, and a message that gives the reasons when
  nothing can be cleaned because repos were left out (the plan and the run are verified with the `GroupOperationRunner`
  unit).
- Pull all: the repos of the groups and their subgroups are pulled once each and no others; skip reasons and failures
  are on the cards and do not stop the others; Cancel and closing give up every pull that has not started git; a summary
  is raised.
- Refresh of a group: the repos of the groups and their subgroups are refreshed once each and no others; each package
  source is read once for the whole refresh, also when it fails or needs a sign-in, and no periodic round starts
  meanwhile; a busy repo is skipped with the reason and not read, a failure is on its card and does not stop the
  others; Cancel and closing give up every read that has not started and read no source for those repos; a summary is
  raised only when a repo was skipped, failed or canceled.
- Switch branch of a group: the dialog's view model reads every repo of the groups and their subgroups and no other;
  the repos of the groups and their subgroups are switched once each and no others; a repo on the branch already is
  left as it is, a repo without the branch, with uncommitted changes or busy is skipped with the reason and unchanged,
  the others end on the branch; the package source is read once for the whole switch and every switched card follows
  the pin of its new branch; Cancel and closing give up every switch that has not started git, leaving those repos on
  their branch; a summary is raised only when a repo was skipped, failed or canceled.
- Group status summary: every header summarizes exactly the repos its count counts (the filter's matches; a group with
  the groups inside it; a favorite only under Favorites), counting upgrades available, committed agent files and
  problems each on its own, also for a collapsed group; the summaries follow card changes on the UI thread in one batch
  and follow every change of the list (an added repo and the filter included), a removed repo is no longer counted, and
  neither a removed repo nor, once the view model was closed, any repo changes them any more.

#### Test Scenarios

**MainWindowViewModel_PopulateRecentRepos_ConstructorCreatesCardsAndSkipsEagerGitCheck**: The
constructor is called with settings containing recent repos; a card is created per repo, and
a git stub's invocation log confirms the working-tree dirty-check subprocess (`status
--porcelain`) is never invoked during construction (only the cheap facts are read, in the
background, at launch). This scenario is tested by
`MainWindowViewModel_Constructor_SettingsHaveRecentRepos_PopulatesRepoCards` and
`MainWindowViewModel_Constructor_DoesNotInvokeWorkingTreeDirtyCheckSubprocess`, covering
`AgentControl-MainWindowViewModel-PopulateRecentRepos`.

**MainWindowViewModel_AddRepo_ValidatesExistenceDuplicationAndGitRoot**: A folder is added through the background add
(the test helper `AddRepoAsync`, which starts the add on a thread the blocking-call guard guards and fails the test when
the start makes a blocking call; there is no synchronous add) with a
valid new existing path (inserted and persisted), a nonexistent path (rejected, returns
false), an already-tracked path (rejected, returns false), and a folder without a `.git` folder or file and a
subfolder of a repository (rejected as not a Git repository). A listed folder added again with a trailing directory
separator is reported as already listed, an entry saved in the old form with a trailing separator is kept as it was and
still recognized, and the repo-path identity trims only the trailing separator, keeps a root valid and ignores letter
case. This scenario is tested by
`MainWindowViewModel_AddRepo_ValidNewPath_InsertsCardAndPersistsSettings`,
`MainWindowViewModel_AddRepo_PathDoesNotExist_ReturnsFalse`,
`MainWindowViewModel_AddRepo_DuplicatePath_ReturnsFalse`,
`MainWindowViewModel_AddRepos_ListedFolderWithTrailingSeparator_IsAlreadyListed`,
`MainWindowViewModel_AddRepo_StoredWithTrailingSeparator_IsAlreadyListed`,
`MainWindowViewModel_NormalizeRepoPath_TrailingSeparatorAndRoot_TrimsOnlyTheSeparator`,
`MainWindowViewModel_AddRepo_FolderWithoutGit_IsRefusedAsNotAGitRepository` and
`MainWindowViewModel_AddRepo_SubfolderOfARepository_IsRefused`, covering
`AgentControl-MainWindowViewModel-AddRepo`.

**MainWindowViewModel_AddRepoToGroup_AddsOrMovesRepoIntoTheGroup**: An add with a group (tested in
`RepoGroupingTests.cs`) puts a new repo in the requested group - spelled as the existing group when only the letter case
differs - saves once and lists it in that group's section; moves the existing entry into the group when the repo is
already listed (still two cards, not three); returns `Missing` for a folder that does not exist; refuses a subfolder
of a repository as `NotAGitRepository` (`MainWindowViewModel_AddRepo_SubfolderOfARepository_IsRefused`); opens a
collapsed target group; and refuses a blank or built-in section name with `ArgumentException`, adding nothing. This
scenario is tested by `MainWindowViewModel_AddRepoToGroup_NewRepo_AddsCardInTheGroupAndPersistsIt`,
`MainWindowViewModel_AddRepoToGroup_RepoAlreadyListed_MovesItIntoTheGroup`,
`MainWindowViewModel_AddRepoToGroup_FolderMissing_AddsNothing`,
`MainWindowViewModel_AddRepoToGroup_CollapsedGroup_ExpandsIt`,
`MainWindowViewModel_AddRepoToGroup_InvalidGroupName_ThrowsAndAddsNothing` and
`MainWindowViewModel_AddRepo_SubfolderOfARepository_IsRefused`, covering
`AgentControl-MainWindowViewModel-AddRepoToGroup`.

**MainWindowViewModel_AddGitReposOnly_OnlyTopFoldersOfGitRepositoriesAreAdded**: A folder without a `.git` folder or
file is refused as `NotAGitRepository` and nothing is added or saved
(`MainWindowViewModel_AddRepo_FolderWithoutGit_IsRefusedAsNotAGitRepository`); a subfolder of a repository is refused
by the plain add and by the add into a group alike (`MainWindowViewModel_AddRepo_SubfolderOfARepository_IsRefused`);
a folder with a `.git` file, as a linked worktree or a submodule has, is added
(`MainWindowViewModel_AddRepo_FolderWithGitFile_IsAdded`); a file (as dropped from the file manager) is reported as
`NotAGitRepository` and a path that does not exist as `Missing`
(`MainWindowViewModel_AddRepos_ExistingFile_IsNotAGitRepository`); and a repo already in the list whose folder has no
`.git` is still listed after the view model is built from the settings - the check applies only to folders being
added (`MainWindowViewModel_Constructor_ListedFolderWithoutGit_IsKept`). These cover
`AgentControl-MainWindowViewModel-AddGitReposOnly`.

**MainWindowViewModel_AddRepos_SeveralFoldersEachHandledOnTheirOwn**: Several folders - repositories, a folder that is
not a repository, a missing one, one already listed and one given twice - give one outcome per distinct folder, in
order: the repositories are added and saved and the others are skipped with their reasons
(`MainWindowViewModel_AddRepos_MixedPaths_ReportsAnOutcomePerPath`); the same folder given with and without a trailing
directory separator is handled once and gives one card, saved without the separator
(`MainWindowViewModel_AddRepos_SameFolderWithAndWithoutTrailingSeparator_AddsOneCard`); several folders added into a
collapsed group all
join it, a listed repo is moved into it, and the group is opened once
(`MainWindowViewModel_AddRepos_IntoCollapsedGroup_OpensItOnce`); when the save fails nothing at all is added (cards,
settings and the displayed list are unchanged), both new folders are reported as not saved with the reason, and the
same folders are added once saving works
(`MainWindowViewModel_AddRepos_SaveFails_NothingAddedAndEveryFolderReportedNotSaved`, in
`MainWindowViewModelPersistenceTests.cs`); and four folders added in the background are saved with exactly one save
and the displayed list is rebuilt exactly once (`HasNoDisplayedRepos` notified once), the file holding all four
(`MainWindowViewModel_AddReposAsync_SeveralFolders_SavesOnceAndUpdatesTheListOnce`).
These cover `AgentControl-MainWindowViewModel-AddRepos`.

**MainWindowViewModel_AddReposInBackground_ReturnsAtOnceAndAddsWhenAllAreChecked**: With the folder checks held at the
gate, a background add of two repos has not completed, no card is added and the global progress is active with Cancel;
once released both are added in request order and the progress is cleared
(`MainWindowViewModel_AddReposAsync_WhileFoldersAreChecked_ReturnsAndAddsNothingYet`). A repo listed while
the background add checks it (an entry added to the settings meanwhile) is reported `AlreadyListed` and listed once
(`MainWindowViewModel_AddReposAsync_RepoListedMeanwhile_IsAlreadyListed`). A listed ungrouped repo (with a pin) and a
new folder are added to the group `Work`, and while their checks are held the listed repo and the group `Work` are
removed; once released both are `Added` into `Work`, which exists again and is expanded, with exactly one more save,
the repo that made `Work` exist stays ungrouped, the re-added card shows its pinned version once its background read
has run, and the saved file holds both in `Work`
(`MainWindowViewModel_AddReposAsync_ListedRepoAndTargetGroupRemovedMeanwhile_AddsBothToRecreatedGroupWithOneSave`). The
target group collapsed while the add is held hides its repo at once; once released the folder is `Added` with exactly
one more save, the group is open again, both its repos are displayed and the saved collapsed sections do not hold it
(`MainWindowViewModel_AddReposAsync_TargetGroupCollapsedMeanwhile_OpensItWithTheNewRepo`). A new repo's card has its
branch read but
its Git status not checked, is not shown as dirty, and the stub git's invocation log holds no `status` call
(`MainWindowViewModel_AddReposAsync_NewRepo_GitStatusNotCheckedAndNoStatusRun`). These cover
`AgentControl-MainWindowViewModel-AddReposInBackground`.

**MainWindowViewModel_AddReposProgress_CountsShownAndCleared**: A background add of three folders reports `(0, 3)`
first and then 1, 2 and 3 of 3 in whatever order the checks finish
(`MainWindowViewModel_AddReposAsync_ReportsProgressCounts`); through `EnqueueAddReposAsync` the global progress is idle
before, determinate with "Adding 0 of 2 repositories..." and a maximum of 2 while the checks are held, and idle with no
text after (`MainWindowViewModel_EnqueueAddRepos_ShowsAndClearsGlobalProgress`). These cover
`AgentControl-MainWindowViewModel-AddReposProgress`.

**MainWindowViewModel_AddReposCancel_NothingSavedOrAdded**: The global progress's Cancel is executed while the folder
checks are held; once released the result is canceled with no outcome, no card or entry is added, no save was made
and no settings file exists, and the progress is cleared
(`MainWindowViewModel_EnqueueAddRepos_Canceled_SavesNothingAndAddsNothing`). With one listed repo read and the reads
then held, an add is started and, while its folder check is held, new settings are applied, which starts the cards'
refresh wave: the global progress still shows the add ("Adding...") with Cancel; executing Cancel makes it show the
refresh ("Refreshing repositories..."), and once released the add's result is canceled
(`MainWindowViewModel_EnqueueAddRepos_SettingsRefreshStartsDuringAdd_StripKeepsAddCancel`). These cover
`AgentControl-MainWindowViewModel-AddReposCancel`.

**MainWindowViewModel_AddReposQueued_SecondAddRunsAfterTheFirst**: While the first add's two folder checks are held, a
second add sharing one folder is requested; it has not completed and has checked nothing (still two calls at the gate);
once released the first adds both folders, the second reports its shared folder `AlreadyListed` and adds the other,
four checks were made in all and the cards are in request order
(`MainWindowViewModel_EnqueueAddRepos_SecondBatchWhileFirstRuns_RunsAfterItWithoutDuplicates`). This covers
`AgentControl-MainWindowViewModel-AddReposQueued`.

**MainWindowViewModel_AddReposSaveFailure_RetryOrDiscard**: Tested by `MainWindowViewModelPersistenceTests.cs`. With
saving failing, a background add of two folders asks once, with a message that says the settings could not be saved
and gives the reason; after saving works again Retry adds both with one more save and clears the progress
(`MainWindowViewModel_EnqueueAddRepos_SaveFailsThenRetry_AddsTheBatch`). When the save made on Retry fails again the
question is asked again, and the next Retry that saves adds the folder once, with one successful save
(`MainWindowViewModel_EnqueueAddRepos_RetryFailsAgain_AsksAgainUntilSaved`). Adding a listed repo and a new folder to a
collapsed group and answering Discard reports both as not saved, and the listed repo keeps its group (none), the stored
order is unchanged, the group stays collapsed, the cards, the displayed list and the settings file's content are
exactly as before the add
(`MainWindowViewModel_EnqueueAddRepos_SaveFailsThenDiscard_LeavesEverythingAsBeforeTheAddIncludingMovedRepos`);
with no subscriber to the question the add is discarded and the folder reported as not saved with the reason
(`MainWindowViewModel_EnqueueAddRepos_SaveFailsWithNoOneToAsk_Discards`). These cover
`AgentControl-MainWindowViewModel-AddReposSaveFailure`.

**MainWindowViewModel_AddKeepsOtherChanges_WrittenWithOrWithoutTheAdd**: Tested by
`MainWindowViewModelPersistenceTests.cs`. With the add's save held at the gate, a favorite marked meanwhile is applied
at once; once the gate opens the add is saved and then one more write holds both the new repo and the favorite (two
saves in all, so no snapshot without the add was written after it)
(`MainWindowViewModel_EnqueueAddRepos_ChangeWhileSaving_WrittenWithTheAdd`). On a clock that never fires by itself, a
favorite marked before an add stays waiting; the add's save fails, a card color is chosen while the question is
shown, and Discard is answered: the flush writes the favorite and the color, without the discarded add
(`MainWindowViewModel_EnqueueAddRepos_SaveFailsThenDiscard_KeepsChangesMadeBeforeAndDuringTheAdd`). These cover
`AgentControl-MainWindowViewModel-AddKeepsOtherChanges`.

**MainWindowViewModel_AddReposSummary_NothingOneMessageOrOneSummary**: `DescribeAddOutcomes` returns nothing when every
folder was added (`MainWindowViewModel_DescribeAddOutcomes_AllAdded_ReturnsNull`); for one folder it gives the
single-add message naming the folder and the reason - already in the list, moved into the group, does not exist, not
the top folder of a Git repository, could not be saved with the problem - and nothing for an added folder
(`MainWindowViewModel_DescribeAddOutcomes_Single_KeepsTheSingleAddMessages`); for several it gives one summary
that starts with how many were added, has one line per kind of outcome naming the folders by their last segment, at
most five per line followed by how many more, and ends with the save problem
(`MainWindowViewModel_DescribeAddOutcomes_SeveralMixed_OneSummaryByOutcomeWithAtMostFiveNames`). These cover
`AgentControl-MainWindowViewModel-AddReposSummary`.

**MainWindowViewModel_AddReposBoundedListChanges_OneNotificationPerRun**: Adding two hundred repository folders through
the background add (on the headless UI thread, with a git that cannot be started so no process is spawned) adds all of
them in request order to `RepoCards`, `DisplayedRepoCards` and `DisplayedItems` with exactly one `Add` notification of
two hundred items for `RepoCards` and at most two notifications for each displayed list
(`MainWindowViewModel_EnqueueAddRepos_TwoHundredRepos_UpdatesTheListsWithAHandfulOfChanges`). Brought to a new state
with `SyncCollection`, two hundred new items appended to a list are one notification at the right index
(`MainWindowViewModel_SyncCollection_TwoHundredItemsAppended_RaisesOneNotification`), a list that is already right
raises nothing (`MainWindowViewModel_SyncCollection_AlreadyUpToDate_RaisesNothing`), runs removed, one move and runs
inserted cost one notification per run
(`MainWindowViewModel_SyncCollection_RunsRemovedMovedAndInserted_OneNotificationPerRun`), and, for three hundred random
starting lists and wanted orders (fixed seed), the list always ends exactly as wanted
(`MainWindowViewModel_SyncCollection_RandomListsAndOrders_EndsExactlyAsWanted`). The `RangeObservableCollection` raises
one `Add` or `Remove` notification, with the count changed, for a run of items, nothing for an empty run, and refuses a
run outside the collection (`RangeObservableCollection_InsertRange_RaisesOneAddNotificationForTheWholeRun`,
`RangeObservableCollection_RemoveRange_RaisesOneRemoveNotificationForTheWholeRun` and
`RangeObservableCollection_EmptyRunsAndBadPositions_DoNothingOrThrow`). These cover
`AgentControl-MainWindowViewModel-AddReposBoundedListChanges`.

**MainWindowViewModel_AddReposPathsInBackground_PathsFunctionRunsOffTheCaller**: `EnqueueAddReposFromAsync` is given a
function that produces the paths, held at a gate: the function is called on a worker thread the tests do not guard (not
the UI thread that called), the caller has its task back and it is not complete, and no card is added; once released the
folder is added (`MainWindowViewModel_EnqueueAddReposFrom_PathsFunctionHeld_CallerIsNotHeldAndNothingAddedYet`, which
covers `AgentControl-MainWindowViewModel-AddReposPathsInBackground`). The window-level proof for a drop of two hundred
folders is `MainWindow_DropTwoHundredFolders_ConversionHeldWhileTheUiKeepsPumping` (subsystem level, see
the subsystem verification). Reading a folder for an add is a guard point, which is test-only evidence that no add code
inspects a folder on the UI thread: `InspectFolder` on a guarded thread is refused and recorded
(`MainWindowViewModel_InspectFolder_OnGuardedThread_IsRefused`, covering
`AgentControl-MainWindowViewModel-AddReposInBackground`), and every add of the test suite starts on a guarded thread
(`MainWindowViewModelAddExtensions`).

**MainWindowViewModel_CloseAsync_ClosesOnceAndWritesWithoutBlocking**: `CloseAsync` is called twice and `Dispose` once,
one inside the other on the UI thread: both calls get the very same task, the settings are written exactly once by the
close's write and the task completes; a later `CloseAsync` returns that same task too
(`MainWindowViewModel_CloseAsync_ReentrantCallers_RunTheCloseOnceAndShareOneTask`). Closing on a guarded thread makes
no blocking call and the change is in the file once the close has ended
(`MainWindowViewModel_Dispose_OnGuardedThread_WritesPendingChangeWithoutBlockingCall`), and a clone that never ends does
not keep the close waiting beyond its bound
(`MainWindowViewModel_CloneRepositoryAsync_DisposeWhileCloneNeverEnds_ReturnsWithinTheBound`). These cover
`AgentControl-MainWindowViewModel-CloseAsync`; the held close of the window and the operating-system shutdown are
verified at the subsystem level (`AgentControl-LauncherUI-ResponsiveClose`).

**MainWindowViewModel_RemoveRepo_RemovesAndPersistsOnlyOnExplicitCall**: `RemoveRepo` is
called directly, removing the card from both collections and persisting the update; a card's
own `RemoveCommand` (raising `RemoveRequested`) is confirmed to not remove the card by itself.
This scenario is tested by
`MainWindowViewModel_RemoveRepo_RemovesFromCollectionsAndPersistsSettings` and
`MainWindowViewModel_CardRaisesRemoveRequested_DoesNotRemoveCardWithoutConfirmation`, covering
`AgentControl-MainWindowViewModel-RemoveRepo`.

**MainWindowViewModel_SearchFilter_MatchesNameOrPathCaseInsensitively**: `FilterText` is set
to a mixed-case substring of a repo's display name, and separately to a substring of a repo's
full path; in each case only the matching card remains in `DisplayedRepoCards`. This scenario
is tested by
`MainWindowViewModel_FilterText_MatchesRepoNameCaseInsensitive_FiltersDisplayedRepoCards` and
`MainWindowViewModel_FilterText_MatchesRepoPath_FiltersDisplayedRepoCards`, covering
`AgentControl-MainWindowViewModel-SearchFilter`.

**MainWindowViewModel_EmptyState_DistinguishesNoReposFromNoFilterMatches**:
`HasNoDisplayedRepos`/`EmptyStateMessage` are checked with no recent repos configured at all
(message prompts adding a repo), with a tracked repo excluded by a non-matching filter
(message references the filter text), and with at least one displayed card
(`HasNoDisplayedRepos` is false). This scenario is tested by
`MainWindowViewModel_NoRepoCardsAtAll_HasNoDisplayedReposTrueWithAddRepoMessage`,
`MainWindowViewModel_FilterMatchesNoRepos_HasNoDisplayedReposTrueWithFilterMessage`, and
`MainWindowViewModel_HasDisplayedRepos_HasNoDisplayedReposFalse`, covering
`AgentControl-MainWindowViewModel-EmptyState`. While a held add to an empty list runs, `ShowEmptyState` is false
(and true again when the add was canceled and ended with nothing added), and a filter that matches nothing keeps it
true during an add to a non-empty list; this is tested by
`MainWindowViewModel_EnqueueAddRepos_ToEmptyList_HidesEmptyStateWhileAdding` and
`MainWindowViewModel_EnqueueAddRepos_ToNonEmptyList_KeepsFilterEmptyState`.

**MainWindowViewModel_SortOrder_FavoritesFirstThenStoredOrder**: Settings that hold a stored user order (the marker is
set) whose launch times point the other way round than the order are shown with the favorite first and the others in
the stored order, not by launch time; launching a repo and then putting repos in groups leaves the flat list and the
sections in the stored order. This scenario is tested by
`MainWindowViewModel_DisplayedRepoCards_FavoritesFirstThenStoredOrder` and
`MainWindowViewModel_DisplayedRepoCards_LaunchTimesDoNotAffectStoredOrder`, covering
`AgentControl-MainWindowViewModel-SortOrder`. A stored order is kept exactly, whatever the launch times say
(`MainWindowViewModel_Constructor_StoredOrder_IsKeptWhateverTheLaunchTimes`, covering
`AgentControl-MainWindowViewModel-OrderKept`). Settings without a stored order - an older file, or a first run built in
memory - are arranged once as favorites first, then the most recently launched with never-launched repos last
(`MainWindowViewModel_Constructor_NoStoredOrder_SeedsFavoritesFirstThenMostRecentlyLaunched`), and the next save of any
kind writes that order and the marker, so it is not arranged again
(`MainWindowViewModel_Constructor_SeededOrder_IsWrittenByTheNextSave`), covering
`AgentControl-MainWindowViewModel-LegacyOrderSeeded`.

**MainWindowViewModel_StableOrder_LaunchRefreshAndApplySettingsNeverMoveCards**: Tested by `RepoOrderingTests.cs` (same
`RealProcess` collection and temporary-directory approach; a fake process starter and shell detector, so a launch
starts nothing; a failing save is made by turning `settings.json` into a directory). Launching a repo records the launch
but leaves the cards, the displayed list and the saved order as they were
(`MainWindowViewModel_Launch_DoesNotReorderCards`); refreshing the cards, applying settings and the background upgrade
check leave them as they were too (`MainWindowViewModel_RefreshAndApplySettings_DoNotReorderCards`), covering
`AgentControl-MainWindowViewModel-StableOrder`. A repo added with the top-bar add is last in the list and in the file
(and in the flat list below the other repos of its tier); a repo added to a group is at the bottom of that group; a
repo that is already listed and is added to a group goes to the bottom of the group wherever it was in the list
(`MainWindowViewModel_AddRepo_NewRepoGoesToTheEndOfTheList`,
`MainWindowViewModel_AddRepoToGroup_NewRepoGoesToTheBottomOfTheGroup` and
`MainWindowViewModel_AddRepoToGroup_RepoAlreadyListed_MovesToTheBottomOfTheGroup`), covering
`AgentControl-MainWindowViewModel-NewRepoAtEnd`.

**MainWindowViewModel_MoveCard_TopUpDownBottomWithinTheSection**: `MoveCard` puts a card first, one up, one down or last
in its section and saves the order (`MainWindowViewModel_MoveCard_TopUpDownBottom_ReordersWithinTheSection`); a move
that leads nowhere is refused without saving (`MainWindowViewModel_MoveCard_AtBoundary_IsRefusedAndChangesNothing`);
when the cards of two sections alternate in the stored list a move changes only the moved card's place and leaves the
other section's order alone (`MainWindowViewModel_MoveCard_SectionsInterleavedInTheList_KeepsOtherSectionsOrder`); and
when the order cannot be saved the move is kept (the cards, the list and the stored order), the user is told once, and
the next move, once saving works, writes both
(`MainWindowViewModel_MoveCard_SaveFails_KeptReportedOnceAndSavedWithNextChange`), covering
`AgentControl-MainWindowViewModel-MoveCard`. `CanMoveCard` reports each of the four moves for the first, a middle and
the last card (`MainWindowViewModel_CanMoveCard_FirstMiddleAndLast_ReportsEachItem`), and `GetMoveDisabledReason` names
the reason - first, last, or the filter - and is `null` when the move is allowed
(`MainWindowViewModel_GetMoveDisabledReason_NamesTheReason`), and `GetReorderDisabledReason` is `null` for repos with a
section neighbor and names the filter or "the only one in its section" otherwise
(`MainWindowViewModel_GetReorderDisabledReason_NamesTheReason`), covering
`AgentControl-MainWindowViewModel-MoveAvailability`.

**MainWindowViewModel_DropCard_PlacesTheCardAtTheDropPosition**: `DropCard` puts a card before or after a card of its
section and saves (`MainWindowViewModel_DropCard_BeforeAndAfterAnAnchor_ReordersWithinTheSection`); dropping a card on
itself, or where it already is, is accepted and saves nothing (`MainWindowViewModel_DropCard_OnItself_ChangesNothing`);
in a list without groups a drop in the other tier is refused, changing no favorite state, while a drop in its own tier
works (`MainWindowViewModel_DropCard_FlatListOtherTier_IsRefused`); and a target whose card was removed, or is not in
the target section, is refused (`MainWindowViewModel_DropCard_StaleAnchor_IsRefused`), covering
`AgentControl-MainWindowViewModel-DropReorder`. Dropping in another section sets the group between two cards of another
group, removes it in Ungrouped, marks a favorite and keeps the group in Favorites, and clears the favorite state on
leaving Favorites, into a group or into Ungrouped, each at the drop position and saved
(`MainWindowViewModel_DropCard_IntoAnotherGroup_SetsTheGroupAtTheDropPosition`,
`MainWindowViewModel_DropCard_IntoUngrouped_RemovesTheGroup`,
`MainWindowViewModel_DropCard_IntoFavorites_MarksFavoriteAndKeepsTheGroup`,
`MainWindowViewModel_DropCard_OutOfFavoritesIntoGroup_ClearsFavoriteAndSetsTheGroup` and
`MainWindowViewModel_DropCard_OutOfFavoritesIntoUngrouped_ClearsFavoriteAndGroup`); when the drop cannot be saved the
card is kept in the new section at the drop place and the user is told once for both changes
(`MainWindowViewModel_DropCard_SaveFails_KeptAtTheDropPlaceAndReportedOnce`), covering
`AgentControl-MainWindowViewModel-DropChangesSection`. A drop on a group's header puts the card at the bottom of the
group; on a collapsed group's header it does the same, leaves the group collapsed (the same header object, still
collapsed) and updates its count; on the Favorites and Ungrouped headers it favorites, or un-favorites and takes the
card out of its group, at the bottom of that section
(`MainWindowViewModel_DropCard_OnGroupHeader_GoesToTheBottomOfTheGroup`,
`MainWindowViewModel_DropCard_OnCollapsedGroupHeader_KeepsItCollapsedAndUpdatesTheCount` and
`MainWindowViewModel_DropCard_OnFavoritesAndUngroupedHeaders_MoveTheCardThere`), covering
`AgentControl-MainWindowViewModel-DropOnHeader`.

**MainWindowViewModel_ReorderOffWhileFiltering_FilterTextDisablesEveryWayToReorder**: While `FilterText` has text
`IsReorderEnabled` is `false`, and `MoveCard`, `CanMoveCard`, `CanDrop` and `DropCard` refuse, changing nothing and
saving nothing; blank text is no filter (`MainWindowViewModel_FilterText_DisablesReorderingAndRefusesMoveAndDrop`).
Typing and clearing a filter leaves the stored order alone and the filtered list shows its matches in that order
(`MainWindowViewModel_FilterText_DoesNotChangeTheStoredOrder`), and changing the filter raises the property-change
notification for `IsReorderEnabled` (`MainWindowViewModel_IsReorderEnabled_RaisesPropertyChangedWithTheFilter`),
covering `AgentControl-MainWindowViewModel-ReorderOffWhileFiltering`.

**MainWindowViewModel_RepoOrder_IsPersistedAndKept**: A move is in the settings file, with the marker, and a view model
built from the loaded settings shows the same order (`MainWindowViewModel_MoveCard_OrderIsPersistedAndReloaded`);
removing a repo leaves the others in the order the user gave them, in the list and in the file
(`MainWindowViewModel_RemoveRepo_LeavesTheRestOfTheOrderAndPersistsIt`), covering
`AgentControl-MainWindowViewModel-OrderPersisted`. Applying settings from a fresh `AppSettings` (as the Settings
window's Save builds it) keeps the order, the marker and the saved file's order
(`MainWindowViewModel_ApplySettings_KeepsTheRepoOrder`), covering
`AgentControl-MainWindowViewModel-OrderKeptOnApplySettings`.

**MainWindowViewModel_GroupOrder_StoredOrderThenAlphabetically**: Tested by `RepoOrderingTests.cs`. The groups are
listed in the user's stored order, the groups without a stored position after them alphabetically, between Favorites
first and Ungrouped last, and the stored order is repaired to the groups that exist, spelled like them
(`MainWindowViewModel_DisplayedItems_GroupsInStoredOrderThenAlphabetically`, covering
`AgentControl-MainWindowViewModel-GroupOrder`).

**MainWindowViewModel_MoveGroup_SwapsWithItsNeighborAndExplainsWhatIsUnavailable**: Moving a group up or down swaps it
with the group before or after it, and the whole order of the groups as shown is stored and saved
(`MainWindowViewModel_MoveGroup_UpAndDown_SwapsWithNeighborAndStoresTheFullOrder`); when the order cannot be saved
the move is kept and the failure is reported (`MainWindowViewModel_MoveGroup_SaveFails_KeptAndReported`).
These cover `AgentControl-MainWindowViewModel-MoveGroup`. The first group cannot move up and the last cannot move
down, *Favorites*, *Ungrouped*, unknown groups and groups without a section of their own never move, nothing moves
while the filter has text, each with its reason, and the headers offer the moves accordingly
(`MainWindowViewModel_GetGroupMoveDisabledReason_EndsBuiltInSectionsAndFilter`, covering
`AgentControl-MainWindowViewModel-MoveGroupAvailability`).

**MainWindowViewModel_MoveGroupInto_IntoAndOutOfGroupsAsLastChildAndSavesOnce**: Tested by `RepoGroupTreeTests.cs`.
The groups offered for moving a group into are every group except the group itself, its descendants, the group it is
inside already, *Favorites*, *Ungrouped* and names that are no group, in tree order
(`MainWindowViewModel_GetGroupMoveIntoTargets_ExcludesSelfDescendantsCurrentParentAndBuiltIns`, covering
`AgentControl-MainWindowViewModel-GroupMoveIntoTargets`). Moving Home into Alpha makes it Alpha's subgroup (listed
before Alpha's own repo), moving it to the top level makes it the last top-level group, moving it into Client makes it
the last of Client's subgroups, a subgroup with its own subgroup moves as a whole, and the stored hierarchy and order
read back from the file hold the result
(`MainWindowViewModel_MoveGroupInto_IntoAndOutOfGroupsAsLastChildAndSavesOnce`, covering
`AgentControl-MainWindowViewModel-GroupMoveInto`). A move into the group itself or one of its descendants, into the
group it is inside already, to the top level for a top-level group, of or into a group that does not exist or a
built-in section, and any move while the filter has text, are refused and change nothing, with the reasons for the
disabled item for *Favorites*, an unknown group and the filter
(`MainWindowViewModel_MoveGroupInto_RefusedWhileFilteringOrForLoop`, covering `-GroupMoveInto`); a lone group, and a
top-level group that has only descendants, have no reason to disable the item although no group is a target, because
"New group..." is always a place to go, while the filter, *Favorites* and an unknown group keep their reasons
(`MainWindowViewModel_GetGroupMoveIntoDisabledReason_OnlyGroupIsStillMovable`, covering `-GroupMoveInto`).

**MainWindowViewModel_MoveGroupIntoNewGroup**: Tested by `RepoGroupTreeTests.cs` and
`MainWindowViewModelPersistenceTests.cs`, covering `AgentControl-MainWindowViewModel-GroupMoveIntoNewGroup`. With the
top-level groups Alpha, Beta and Gamma (Gamma holds a subgroup and has been moved up, so the shown order Alpha, Gamma,
Beta is not alphabetical), wrapping Gamma in `  Wrap   per ` creates `Wrap per` at the top level between Alpha and
Beta, puts Gamma, with its subgroup and repos, inside it, cleans the name, and the new group's header counts the
repos of its whole subtree (`MainWindowViewModel_MoveGroupIntoNewGroup_TopLevelGroup_WrapsItInNewGroupAtItsPlace`).
With Client holding the subgroups Project and Alpha (Project moved up first), wrapping Alpha and then Project creates
the new groups inside Client in the places of the groups they wrap, and wrapping the grandchild Alpha creates its new
group inside Alpha's parent; the stored hierarchy and order read back from the file hold the result, each new group
stored before the group it wraps
(`MainWindowViewModel_MoveGroupIntoNewGroup_NestedGroup_WrapsItInsideTheSameParentAtItsPlace`). A blank name, the
built-in names, a name over the limit, the name of an existing group in another letter case (a nested group's included),
a group that does not exist, *Favorites* and any call while the filter has text are refused, and the list, the
hierarchy and the order are unchanged
(`MainWindowViewModel_MoveGroupIntoNewGroup_RefusesInvalidTakenUnknownAndFiltering`). A wrap with a settings
writer that counts its writes makes exactly one write, holding the hierarchy and the order, and a refused name makes
none (`MainWindowViewModel_MoveGroupIntoNewGroup_SavesHierarchyAndOrderInOneSave`).

**MainWindowViewModel_GroupSelection**: Tested by `RepoGroupSelectionTests.cs`, covering
`AgentControl-MainWindowViewModel-GroupSelection`. Toggling groups in any order keeps the selection in list order and
every selected header knows the count (`MainWindowViewModel_SelectGroup_Toggle_AddsAndRemovesInDisplayOrder`); a range
selects the shown headers between the anchor and the clicked one only, replacing the selection, and an added range adds
(`MainWindowViewModel_SelectGroup_Range_SelectsHeadersBetweenAnchorAndClickedOnly`); with no shown anchor the clicked
group alone is selected and becomes the anchor
(`MainWindowViewModel_SelectGroup_Range_WithoutShownAnchorSelectsClickedGroupAlone`); Favorites, Ungrouped and unknown
names are never selected and the list's report is ordered and de-duplicated
(`MainWindowViewModel_SetSelectedGroups_OnlyShownUserGroupsInDisplayOrder`); selecting groups clears the cards and the
other way round (`MainWindowViewModel_GroupAndCardSelection_AreMutuallyExclusive`); a group that stops being shown
(collapsed parent, filter, removal, rename) leaves the selection and the change is announced
(`MainWindowViewModel_SelectedGroups_AreKeptOnlyWhileTheirHeadersAreShown`,
`MainWindowViewModel_SelectedGroups_AnnouncedAlsoWhenUnchangedButNotEmpty`).

**MainWindowViewModel_GroupMultiMove**: Tested by `RepoGroupSelectionTests.cs`, `RepoGroupTreeTests.cs` and
`MainWindowViewModelPersistenceTests.cs`, covering `AgentControl-MainWindowViewModel-GroupMultiMove`. The groups an
action covers are all the selected groups when the header is one of several, otherwise the group alone, without a
selected group that is inside another selected one
(`MainWindowViewModel_GetActionGroups_AllSelectedWhenOneOfSeveralElseTheGroupAlone`). The targets are those valid for
every group (`MainWindowViewModel_GetGroupMoveIntoTargets_SeveralGroups_ValidForEveryOne`). Moving several groups into a
group makes them its last subgroups in display order whatever order they were named in, takes a group inside another of
the groups along with it, moves to the top level, and is refused whole, changing nothing, when any group cannot go there
(`MainWindowViewModel_MoveGroupInto_SeveralGroups_LastSubgroupsInDisplayOrderOrRefusedWhole`). "New group..." creates
the group in the place of the first group in display order with all inside it
(`MainWindowViewModel_MoveGroupIntoNewGroup_SeveralGroups_NewGroupTakesFirstGroupsPlace`). A drop places the groups
together in display order or is refused
(`MainWindowViewModel_DropGroups_SeveralGroups_PlacedTogetherInDisplayOrderOrRefused`). A settings writer that counts
its writes sees exactly one for each operation, and none for a refused one
(`MainWindowViewModel_MoveGroupsIntoNewGroup_SavesHierarchyAndOrderInOneSave`,
`MainWindowViewModel_MoveGroupsIntoAndDropGroups_SaveOncePerOperation`).

**MainWindowViewModel_SortGroupByName_SortsDirectReposOfOneGroupByName**: Tested by `RepoGroupSortTests.cs`. Sorting a
group puts its direct repos in name order ignoring letter case, in the places its repos had in the stored list, so repos
of other groups and ungrouped repos between them do not move, and the new order is the user's own
(`MainWindowViewModel_SortGroupByName_SortsDirectReposIntoTheirOwnSlots`); the repos of a subgroup and the group's
favorites keep their places and repos with the same name keep their order
(`MainWindowViewModel_SortGroupByName_LeavesSubgroupsFavoritesAndEqualNamesAlone`); a name that starts with an A with an
umlaut sorts between `alpha` and `Zeta` for the culture `en-US` and after `Zeta` for `sv-SE`
(`MainWindowViewModel_SortGroupByName_FollowsTheCurrentCulture`, run for both); and a view model started from the saved
settings has the sorted order (`MainWindowViewModel_SortGroupByName_SavesTheNewOrder`). These cover
`AgentControl-MainWindowViewModel-GroupSortByName`. A group with fewer than two repos of its own (a favorite and a
subgroup's repos do not count), a group in order already, *Favorites*, *Ungrouped* and an unknown group are refused,
each with its reason, and change nothing
(`MainWindowViewModel_SortGroupByName_NothingToSort_ExplainsAndChangesNothing`); an empty, blank or unknown name is
refused with the "does not exist" reason, does not sort the ungrouped repos and saves nothing
(`MainWindowViewModel_SortGroupByName_UnknownOrEmptyGroup_IsRefusedAndSavesNothing`); while the filter has text sorting
is refused with the filter explanation and is available again after it is cleared
(`MainWindowViewModel_SortGroupByName_WhileFiltering_IsRefusedUntilFilterCleared`); and the group header's command
follows that availability, sorts the group when executed and then is unavailable
(`MainWindowViewModel_GroupHeaderSortCommand_FollowsAvailabilityAndSorts`). These cover
`AgentControl-MainWindowViewModel-GroupSortAvailability`.

**MainWindowViewModel_RemoveGroupWithContents_DeletesTheSubtreeOnly**: Tested by `RepoGroupDeleteTests.cs`. Deleting a
group with its contents removes the group, every group inside it and every repo in them - a favorite too - from the list
and from the saved repo entries, forgets the color, collapsed state, order and hierarchy of every deleted group, and
leaves the group next to it with its repo, its color and its collapsed state
(`MainWindowViewModel_RemoveGroupWithContents_RemovesSubtreeReposAndForgetsItsSettings`); a view model started from the
saved settings lists only what is left and every repo folder, with a file in it, is still on disk
(`MainWindowViewModel_RemoveGroupWithContents_SavesAndLeavesFoldersOnDisk`); a removed card no longer raises its remove
request, so it is stopped like a card removed alone
(`MainWindowViewModel_RemoveGroupWithContents_RetiresTheRemovedCards`); and a group with nothing in it is deleted and
nothing else changes (`MainWindowViewModel_RemoveGroupWithContents_EmptyGroup_IsDeletedAndNothingElseChanges`). These
cover `AgentControl-MainWindowViewModel-GroupRemoveWithContents`. Favorites, Ungrouped and a group that does not exist
are refused, with or without contents, and nothing changes
(`MainWindowViewModel_RemoveGroupWithContents_BuiltInOrUnknown_IsRefused`, covering
`AgentControl-MainWindowViewModel-GroupRemoveWithContentsRefusals`). What is in a group is counted for the
confirmation - its repos directly and how many of those are favorites, its repos in all and how many of those are
favorites, its subgroups directly and in all, and its name as
stored whatever letter case was asked for (`MainWindowViewModel_GetGroupContents_CountsReposAndSubgroups`, covering
`AgentControl-MainWindowViewModel-GroupContentsCounted`). The header's delete commands follow whether the group has
contents and raise the requests of the view model with the group's name
(`MainWindowViewModel_GroupHeader_DeleteCommands_FollowContentsAndRaiseRequests`, covering
`AgentControl-MainWindowViewModel-GroupHeaderRequests`). Deleting a group but keeping its contents makes the repos of a
top-level group ungrouped at the end of Ungrouped, keeps its favorite where it was among the favorites and forgets the
group's settings (`MainWindowViewModel_RemoveGroup_TopLevel_MovesReposToTheEndOfUngroupedAndForgetsTheGroup`), and for a
nested group moves the repos into the parent and puts its subgroups, in their own order, into the group's place
(`MainWindowViewModel_RemoveGroup_Nested_KeepsReposInTheParentAndSubgroupsTakeTheGroupsPlace`, covering
`AgentControl-MainWindowViewModel-GroupRemove` and `-NestedGroupRemoveKeepsContents`); a group that was never dragged
hands its subgroups its displayed place, nested and at the top level
(`MainWindowViewModel_RemoveGroup_NeverDraggedGroup_SubgroupsTakeItsDisplayedPlace`, covering
`-NestedGroupRemoveKeepsContents`); the repos listed directly under the group move as one block behind the repos its
parent lists directly, whatever sits between them in the stored order
(`MainWindowViewModel_RemoveGroup_ReposGoAsOneBlockToTheEndOfTheParentsOwnRepos`), its favorite stays in its place in
Favorites and is not part of the block (`MainWindowViewModel_RemoveGroup_FavoritesOfTheGroupKeepTheirPlaceInFavorites`),
and a delete whose repos already sit at the end leaves the repo order and its "chosen by the user" marker as they were
(`MainWindowViewModel_RemoveGroup_OrderAlreadyAtEnd_DoesNotMarkUserOrder`) - covering
`AgentControl-MainWindowViewModel-GroupRemoveRepoBlock`.

**MainWindowViewModel_RepoSelection_OrderPruneAndDragCards**: Tested by `RepoMultiSelectTests.cs`, with a list that has
a favorite, the group Client with two subgroups (Alpha and Project) and a repo of its own, the group Home and two
ungrouped repos. Cards given in any order, one of them twice, are selected in the order the list shows them: the
favorite, the subgroup Alpha's repo, then Client's own repo, then the ungrouped one
(`MainWindowViewModel_SetSelectedCards_KeepsVisualOrderAcrossNestedGroups`, covering
`AgentControl-MainWindowViewModel-RepoSelection`). Collapsing Client takes the repo of its subgroup out of the selection
and leaves the others, a card that is not shown cannot be selected, and a filter that hides the last selected card
empties the selection (`MainWindowViewModel_SelectedCards_CollapseAndFilterPruneTheSelection`, covering
`AgentControl-MainWindowViewModel-RepoSelectionPruned`). The cards a drag moves are the whole selection when the grabbed
card is selected and the grabbed card alone when it is not
(`MainWindowViewModel_GetDragCards_SelectedCardMovesTheSelectionUnselectedCardMovesAlone`, covering
`AgentControl-MainWindowViewModel-DragCards`).

**MainWindowViewModel_DropCards_MovesTheSelectionInOneChange**: Tested by `RepoMultiSelectTests.cs`. Dropping a
favorite, a repo of Home and an ungrouped repo on the header of the nested group Project puts all three at the end of
Project in the order the list showed them, none is a favorite and all are in Project, they stay selected, and the
settings file read back holds the same order and groups - the saved order matches the list - from the one change
(`MainWindowViewModel_DropCards_OnNestedGroupHeader_MovesAllInVisualOrderAndSavesOnce`, covering
`AgentControl-MainWindowViewModel-DropCards`). Dropping two ungrouped repos before a third puts them together before it
in list order, and a drop next to one of the dragged repos is refused and changes nothing
(`MainWindowViewModel_DropCards_OnCard_InsertsTogetherAndRefusesAnchorInTheSet`, covering `-DropCards` and
`-DropCardsRefused`). Dropping a group repo and an ungrouped repo on the Favorites header makes both favorites (the
group repo keeps its group and shows its group chip), and dropping two favorites on the Ungrouped header makes them
non-favorites with no group, after the repos already there
(`MainWindowViewModel_DropCards_OnFavoritesAndUngrouped_ChangeEveryCard`, covering `-DropCards`). In a flat list a drop
into the other tier is refused as a whole, and with filter text nothing can be dropped and an empty set of cards is
refused (`MainWindowViewModel_DropCards_FilterOrFlatListOtherTier_IsRefused`, covering `-DropCardsRefused`).

**MainWindowViewModel_MoveCardsToGroup_MovesTheSelectionInOneChange**: Tested by `RepoMultiSelectTests.cs`. Moving an
ungrouped repo, a favorite of Home and a repo of Home to the group `project` (another letter case) puts all three in
Project under its own spelling, the favorite stays a favorite, the stored order of the repos is as before, the cards
stay selected, and the settings file read back holds the same groups, order and favorite flag from the one change;
taking them out of their groups clears the groups and leaves the favorite; a new name with extra white space makes a
group under the cleaned name, and the same name in another letter case changes nothing
(`MainWindowViewModel_MoveCardsToGroup_MovesAllSelectedKeepsFavoritesAndOrderAndSavesOnce`, covering
`AgentControl-MainWindowViewModel-MoveCardsToGroup`). The names *Favorites* and *ungrouped* (any letter case), a name of
41 characters, no card, and a card that is not in the list are refused and change nothing, and a null list of cards
throws (`MainWindowViewModel_MoveCardsToGroup_InvalidNameChangesNothing`, covering `-MoveCardsToGroup`).

**MainWindowViewModel_RemoveRepos_RemovesOnlyTheGivenCardsAndSaves**: Tested by `RepoMultiSelectTests.cs`. Removing a
repo of a group, a favorite and an ungrouped repo (one of them given twice) removes exactly those three cards, reports
3, leaves the others in their order, saves the same list, leaves the card that was selected and not removed as the only
selected card, stops the removed cards (their remove command raises no request), leaves every repo folder on disk, and
removing nothing returns 0 (`MainWindowViewModel_RemoveRepos_RemovesOnlyTheGivenCardsAndSaves`, covering
`AgentControl-MainWindowViewModel-RemoveRepos`).

**MainWindowViewModel_DropGroup_BeforeOrAfterAnotherGroup**: Dropping a group header before or after another group's
header puts the group there, a collapsed group stays collapsed and the order is saved
(`MainWindowViewModel_DropGroup_BeforeOrAfterAnotherGroup_Reorders`); a drop on the group's own header, on *Favorites*
or *Ungrouped*, on a group that is not listed, or while the filter has text is refused and changes nothing
(`MainWindowViewModel_CanDropGroup_SelfBuiltInUnknownOrFiltering_Refused`). These cover
`AgentControl-MainWindowViewModel-DropGroup`.

**MainWindowViewModel_GroupOrder_IsPersisted**: After a group is moved, a view model created from the saved settings
(the next start) shows the groups in the same order (`MainWindowViewModel_MoveGroup_PersistsOrderForANewViewModel`,
covering `AgentControl-MainWindowViewModel-GroupOrderPersisted`).

**MainWindowViewModel_ApplySettings_PreservesReposAndInvalidatesPackageCache**: `ApplySettingsAsync`
is called with an updated `AppSettings`; the existing recent-repos list survives, the new
field values are adopted and persisted, and the shared `PackageVersionCache` is invalidated so
a changed package-source path is reflected immediately rather than served from a stale cache.
A repo that reappeared since its last check gets an immediate fresh Git status (the background cheap refresh followed
by the background working-tree check), rather than being left showing a stale or indefinitely
"not yet checked" Pull-disabled state. A present repo also gets an immediate fresh Git status
when `GitExecutablePath` itself changed, so a clean/dirty result cached against the previously
configured executable is not kept showing once a different executable is in effect. A repo
that was already present, already checked, and whose executable path did not change only gets
the cheap refresh, so re-saving settings does not re-run `git status` for every
tracked repo. These tests await `PendingRefresh` (the background refresh) before asserting. This scenario is tested by
`MainWindowViewModel_ApplySettings_PreservesRecentReposAndPersistsUpdatedFields`,
`MainWindowViewModel_ApplySettings_InvalidatesSharedPackageVersionCache`,
`MainWindowViewModel_ApplySettings_RepoReappeared_RefreshesGitStatusImmediately`,
`MainWindowViewModel_ApplySettings_RepoAlreadyPresentAndChecked_DoesNotRecheckGitStatus`, and
`MainWindowViewModel_ApplySettings_GitExecutablePathChanged_RefreshesGitStatus`,
covering `AgentControl-MainWindowViewModel-ApplySettings`.

**MainWindowViewModel_InvalidateChangedSources_OnlyEditedOrRemovedSourcesAreInvalidated**:
`ApplySettingsAsync` replaces one package source's location; a card whose files that unchanged source supplies
keeps its cached upgrade answer even after that source's folder has disappeared (an invalidated
cache would fail to read it and report no upgrade), while a changed source is observed afresh. This
scenario is tested by `MainWindowViewModel_ApplySettings_OnlyEditedSourceIsInvalidated` and
`MainWindowViewModel_ApplySettings_InvalidatesSharedPackageVersionCache`, covering
`AgentControl-MainWindowViewModel-InvalidateChangedSources`.

**MainWindowViewModel_ApplySettings_CredentialBearingSource_IsRefused**: `ApplySettingsAsync` with a
package source location that embeds a sentinel password throws `InvalidOperationException` whose
message does not contain it, the live settings instance is unchanged, and no settings file is
written. This scenario is tested by
`MainWindowViewModel_ApplySettings_SourceLocationWithEmbeddedCredential_ThrowsAndKeepsCurrentSettings`,
covering `AgentControl-MainWindowViewModel-ApplySettings`.

**MainWindowViewModel_ApplySettings_SaveFails_KeepsPreviousSettingsLive**: `ApplySettingsAsync` against
a configuration location that cannot be written throws `InvalidOperationException`, and the live
settings instance is still the previous one with its previous values and recent repos. This
scenario is tested by `MainWindowViewModel_ApplySettings_SaveFails_KeepsPreviousSettingsLive`,
covering `AgentControl-MainWindowViewModel-ApplySettings`.

**MainWindowViewModel_ApplySettingsInBackground_ReturnsBeforeTheCardRefresh**: With one listed repo and the cards'
background reads held at the gate, `ApplySettingsAsync` returns while `PendingRefresh` has not completed, and the global
progress shows "Refreshing repositories 0 of 1..." without Cancel; once released the refresh completes, the progress
is cleared and the card reflects the refresh (present)
(`MainWindowViewModel_ApplySettings_CardRefreshHeld_ReturnsAndShowsRefreshingProgress`). This covers
`AgentControl-MainWindowViewModel-ApplySettingsInBackground`.

**MainWindowViewModel_SharedRepoReads_TwoAtATimeAcrossAddsAndRefresh**: A background add of six repo folders, with the
checks held at the gate, has handed exactly two checks to the runner; once released all six are added in request
order, six checks ran and never more than two at once
(`MainWindowViewModel_AddReposAsync_ManyFolders_AtMostTwoInspectedAtOnce`). With four listed repos, settings are
applied (four card reads) and two folders are added (two checks) while the reads are held: two reads in all have been
handed to the runner and the strip shows the refresh; once released every read ran, never more than two at once, all
six repos are listed and the strip is gone (`MainWindowViewModel_ApplySettings_RefreshUsesSharedQueueLimit`). These
cover `AgentControl-MainWindowViewModel-SharedRepoReads`.

**MainWindowViewModel_StartupReadsQueued_BuiltAtOnceAndFilledIn**: With three listed repos (stub git) and every read
held, the view model is built and usable (a filter applies), two reads have been handed to the runner, the start-up
refresh is pending, the strip says "Refreshing repositories 0 of 3..." without Cancel, and every card is refreshing
with status `Refreshing`, branch `...`, no "No agent package" chip, no committed-files warning and not missing; once
released the cards show their branch and committed files and the strip is gone
(`MainWindowViewModel_Constructor_GitHeld_ReturnsWithCardsRefreshingAndProgressShown`). Releasing the reads one at a
time, the first card (top of the list) is filled in first - its pin and branch, no longer refreshing - while the other
two are not, with the strip at "1 of 3"; once all are released every card is filled in, the missing folder shows as a
problem and the strip is gone (`MainWindowViewModel_Constructor_ReadsComplete_CardsFillInAndProgressClears`). When
the window closes (the view model is disposed) while the start-up reads are held and the held reads are then released,
the start-up refresh completes, only the two reads that were running were ever handed to the runner, no card shows a
read state or is still refreshing, and the strip is gone
(`MainWindowViewModel_Dispose_StartupReadsHeld_GivesThemUpAndAppliesNothing`). These cover
`AgentControl-MainWindowViewModel-StartupReadsQueued`.

**MainWindowViewModel_BackgroundUpgradeCheck_WaitsForCardStateAndSharesOneLimit**: The window's upgrade check started
while a pinned card's start-up read is held reads no source and does not show the card as checking; once released the
read lands and the check's result (an upgrade to 1.1.0) stands
(`MainWindowViewModel_Startup_UpgradeCheckWaitsForCardState`). A Refresh the user starts while the check waits for the
card's read makes the card busy; the check ends while the card is busy without reading the source for it, and the
source is read exactly once, by the Refresh (`MainWindowViewModel_Startup_BusyCardSkippedByUpgradeCheck`). While the
window's check holds four cards at their held source reads, two pinned repos are added: their checks do not start (no
card of them is checking) until slots free, and every card gets its upgrade once the source answers
(`MainWindowViewModel_UpgradeChecks_OverlappingChecks_ShareOneLimit`). These cover
`AgentControl-MainWindowViewModel-BackgroundUpgradeCheck` with the other scenarios of that requirement.

**MainWindowViewModel_BackgroundUpgradeCheck_ConstructionReadsNoSourceAndFailuresAreIsolated**:
Constructing the view model with a pinned repo reads no package source until the upgrade refresh
begins; when the refresh runs with one source unreachable, the other (readable) source still offers its upgrade
to the pinned cards; and adding a pinned repo checks its upgrade status in
the background. In `MainWindowViewModelRecheckTests.cs`, with five cards (more than are checked at once) and the
source's reads held open, the launch-time check starts four cards and the fifth waits for its turn; the user then
starts refreshing that card (its read held by a gate of its own), every later read is made to fail at once and the
four held reads are let go: the launch check finishes without checking the busy card, whose refresh then shows what it
read (the upgrade) rather than the failure a background check started beside it would have put on the card as its
newest result. This scenario is tested by
`MainWindowViewModel_Constructor_DoesNotReadSourcesUntilUpgradeRefreshBegins`,
`MainWindowViewModel_BeginUpgradeRefresh_OneSourceUnreachable_ReadableSourceStillOffersUpgrades`,
`MainWindowViewModel_AddRepo_PinnedRepo_UpgradeCheckRunsInBackground`, and
`MainWindowViewModel_LaunchCheck_WaitingCardBecomesBusy_IsNotChecked`, covering
`AgentControl-MainWindowViewModel-BackgroundUpgradeCheck`.

**MainWindowViewModel_SkippedUpgradeCheck_CheckedWhenActionEnds**: In `MainWindowViewModelSkippedUpgradeCheckTests.cs`,
one repo - a real clone, level with its remote, pinned to `contoso-agents` 1.0.0, in a group - has its start-up read
held at a gate, and its only source (in memory) offers 1.0.0 and 1.1.0. The window's upgrade check starts and waits for
the read; an action is started on the card (so it is busy), the held read is let run while the action's next piece of
background work is held, and the check ends while the card is busy - asserted as a precondition - before the action is
let run. The action ends without a check of its own, and the card then shows the upgrade to 1.1.0: a group Pull all that
finds the repo already up to date (summary up to date 1;
`MainWindowViewModel_Startup_CardBusyWithUpToDatePull_IsCheckedWhenPullEnds`), a launch with the four managed folders
present and a pin without a files identity, so no source is read and the tool is started once
(`MainWindowViewModel_Startup_CardBusyWithLaunch_IsCheckedWhenLaunchEnds`), and a group Switch branch to `main`, which
the repo is already on (summary already on 1;
`MainWindowViewModel_Startup_CardBusyWithGroupSwitchToCurrentBranch_IsCheckedWhenSwitchEnds`). Each fails without the
owed check. An action that checks the card itself owes nothing: the busy card's own Refresh, whose listing is held until
the window's check has ended, reads the source exactly once, and after the refresh ends and the window's pending work
has run (`PendingRefresh` awaited) exactly one upgrade check of the card has started - the refresh's own, counted by
`IsCheckingUpgrade` turning on - so no owed check followed it
(`MainWindowViewModel_Startup_BusyCardSkippedByUpgradeCheck`; it fails when the refresh leaves the check owed). The
resumed check never asks for a sign-in: over a NuGet server source that needs one, with a fake sign-in prompt that
records every request, a card busy with a pull that ends is checked when the pull ends, the prompt is never asked and
the card shows "Sign-in needed"
(`MainWindowViewModel_Startup_CardBusyWithUpToDatePull_ResumedCheckNeverAsksForSignIn`). These cover
`AgentControl-MainWindowViewModel-SkippedUpgradeCheckResumed`.

**MainWindowViewModel_ConnectionTestProvider_UsesTheSharedCredentialFacilities**: The view model hands out a
real `NuGetSourceProvider` for the settings window's connection test of a NuGet source,
built with the same credential context
(session store and prompt) as the cards, so a sign-in made during a test is remembered for the session. This
scenario is tested by `MainWindowViewModel_CreateConnectionTestProvider_ReturnsNuGetProviderWithCredentials`
(in `SettingsWindowServerSourceTests.cs`) and
`MainWindowViewModel_CreateConnectionTestProvider_NuGetSource_ReturnsNuGetProvider`,
covering `AgentControl-MainWindowViewModel-ConnectionTestProvider`.

**MainWindowViewModel_GitConnectionTestProvider_InteractiveGitWithTheConfiguredGit**: For a Git source the view model
hands out a real `GitSourceProvider` that runs the git named by the startup override (a recording stub stands in for git
here), asks for the git version before it lists the repository's tags (the version gate), and runs git as work the user
started - `GCM_INTERACTIVE` is not forced to `never` and `core.askPass` is not blanked, so Git's own sign-in may appear.
With a stub that reports an old git version (2.20.1) the provider's listing fails with a `GitRemoteException` of kind
`GitTooOld` (naming the minimum supported Git version, `GitRemoteClient.MinimumGitVersion`) and the stub saw only the
version query, never `ls-remote`.
This scenario is tested by `MainWindowViewModel_CreateConnectionTestProvider_GitSource_RunsTheConfiguredGitExecutable`,
`MainWindowViewModel_CreateConnectionTestProvider_GitSource_ReturnsInteractiveGitProvider` and
`MainWindowViewModel_CreateConnectionTestProvider_GitSource_OldGit_IsRefusedBeforeAnyTagIsListed`,
covering `AgentControl-MainWindowViewModel-GitConnectionTestProvider`, `-GitConnectionTestInteractive` and
`-GitConnectionTestRefusesOldGit`.

**MainWindowViewModel_ApplyTheme_SavedThemeIsHandedToTheApplierOnlyAfterTheSave**: With a recording theme
applier, `ApplySettingsAsync` with the dark theme persists it and calls the applier once with it, covering
`AgentControl-MainWindowViewModel-ApplyTheme`; when the write fails (the configuration "directory" is a file) the
exception reaches the caller, the applier is not called and the live settings keep the system default, covering
`AgentControl-MainWindowViewModel-RefusedThemeNotApplied`. This scenario is tested by
`MainWindowViewModel_ApplySettings_ThemeChanged_PersistsAndAppliesTheme` and
`MainWindowViewModel_ApplySettings_SaveFails_DoesNotApplyTheme`.

**MainWindowViewModel_ApplySettings_KeepShellOpenChanged_NextLaunchUsesIt**: Built with a recording process starter and
a deterministic shell detector, the view model hands both to the cards it creates: a launch asks for PowerShell with
`-NoExit`, and after `ApplySettingsAsync` with the keep-shell-open choice cleared the next launch of the same card asks
for PowerShell without `-NoExit`, with no process started. This scenario is tested by
`MainWindowViewModel_ApplySettings_KeepShellOpenChanged_NextLaunchUsesIt`, evidencing
`AgentControl-LauncherUI-KeepShellOpenApplied` at the subsystem level (see the `LauncherUI` verification design). The
persistence tests' launch case (`MainWindowViewModel_LaunchRecordSaveFails_StampKeptAndReported`) uses the same fake
starter.

**MainWindowViewModel_GroupSections_FlatListWithoutGroupsSectionedListWithThem**: Tested by `RepoGroupingTests.cs` (same
`RealProcess` collection and temporary-directory approach, with repos created under a unique parent so the card name is
the folder name). Settings with no group give a flat list without any header, favorites first
(`AgentControl-MainWindowViewModel-FlatListWithoutGroups`, tested by
`MainWindowViewModel_DisplayedItems_NoGroups_FlatListWithoutHeaders`). Settings with groups and no stored group order
give Favorites first, the
groups alphabetically ignoring letter case, then Ungrouped; with a stored group order the groups follow it and the
groups without a stored place come after them alphabetically
(`MainWindowViewModel_DisplayedItems_GroupsInStoredOrderThenAlphabetically`); names that differ only in letter case
form one section (`AgentControl-MainWindowViewModel-GroupSections`, tested by
`MainWindowViewModel_DisplayedItems_Groups_AreSectionedAndOrdered`,
`MainWindowViewModel_Constructor_NamesDifferingInCase_FormOneSection` and
`MainWindowViewModel_DisplayedItems_GroupsInStoredOrderThenAlphabetically`). Each section has a header with its
count and a
section without a repo has none (`AgentControl-MainWindowViewModel-GroupSectionHeaders`, tested by
`MainWindowViewModel_DisplayedItems_Groups_AreSectionedAndOrdered` and
`MainWindowViewModel_DisplayedItems_EmptySections_HaveNoHeader`); repos within a section are in the user's own order,
not by launch time (`AgentControl-MainWindowViewModel-GroupSectionRepoOrder`, tested by
`MainWindowViewModel_DisplayedItems_Groups_AreSectionedAndOrdered`). A favorite is listed only under Favorites, and back
in its group when it is no longer a favorite (`AgentControl-MainWindowViewModel-FavoriteListedOnce`, tested by
`MainWindowViewModel_Favorite_IsListedOnlyUnderFavoritesAndKeepsItsGroup`). Settings built in memory with a null
collapsed list, blank, reserved, overlong or look-alike group names load without failing
(`AgentControl-MainWindowViewModel-DamagedGroupSettings`, tested by
`MainWindowViewModel_Constructor_NullAndInvalidOrganizingSettings_FallBack` and
`MainWindowViewModel_Constructor_NamesDifferingInCase_FormOneSection`). The header rows themselves are verified by the
`RepoGroupHeaderViewModel` unit.

**MainWindowViewModel_GroupCollapse_HidesCardsAndIsRemembered**: Collapsing a group leaves its header (with
its count) and no cards, and expanding forgets it (letter case ignored); Favorites and Ungrouped collapse the same
way; a list of only collapsed sections still shows its headers; toggling a section keeps the header and the
unchanged cards as the same objects with only the hidden cards removed. This scenario is tested by
`MainWindowViewModel_ToggleGroupCollapsed_HidesCardsAndPersists`,
`MainWindowViewModel_ToggleGroupCollapsed_BuiltInSections_CollapseAndPersist`,
`MainWindowViewModel_AllGroupsCollapsed_HeadersRemainAndListIsNotEmpty` and
`MainWindowViewModel_ToggleGroupCollapsed_KeepsHeaderAndUnchangedCardsInPlace`, covering
`AgentControl-MainWindowViewModel-GroupCollapse`. The collapsed name is written to the settings file and a view
model built from those settings shows the section collapsed
(`MainWindowViewModel_ToggleGroupCollapsed_HidesCardsAndPersists` and
`MainWindowViewModel_ToggleGroupCollapsed_BuiltInSections_CollapseAndPersist`, covering
`AgentControl-MainWindowViewModel-GroupCollapseRemembered`), and applying other settings keeps the collapsed names
(`MainWindowViewModel_ApplySettings_KeepsCollapsedGroups`, covering
`AgentControl-MainWindowViewModel-GroupCollapseKeptOnApplySettings`). The header's toggle command is verified by the
`RepoGroupHeaderViewModel` unit.

**MainWindowViewModel_GroupFilter_ShowsEveryMatchEvenInCollapsedGroups**: With a group collapsed, a filter
shows its matching repos expanded (`AgentControl-MainWindowViewModel-GroupFilter`), counts only the matches in the
headers (`-GroupFilterCounts`), omits the sections without one (`-GroupFilterOmitsEmpty`), disables the toggles
(`-GroupFilterToggleDisabled`) and leaves the file's collapsed names unchanged, so clearing the filter brings the
collapsed state back (`-GroupFilterKeepsCollapsedState`); a filter that matches nothing shows no header at all. This
scenario is tested by `MainWindowViewModel_FilterText_ShowsMatchesInCollapsedGroupsAndHidesEmptyOnes` (covering all
five requirements) and `MainWindowViewModel_FilterText_NoMatch_ShowsNothing` (covering `-GroupFilter` and
`-GroupFilterOmitsEmpty`); each requirement id here is prefixed `AgentControl-MainWindowViewModel`.

**MainWindowViewModel_GroupStatusSummary_SummarizesTheCountedRepos**: With Work inside Clients, upgradable and missing
repos spread over Work, Clients and no group, and a missing favorite that belongs to Work, the launch-time upgrade check
leaves Favorites with one problem, Clients with two upgrades and one problem (its own repo and Work's, not the
favorite), Work with one of each and Ungrouped with one problem, each equal in scope to the header's count
(`MainWindowViewModel_GroupStatusSummary_CountsTheReposTheHeaderCounts`). A pinned repo in a collapsed group is checked
for upgrades although it is not listed, and its header counts the upgrade and says it in its accessible name
(`MainWindowViewModel_GroupStatusSummary_CollapsedGroup_CountsUpgradeFoundByBackgroundCheck`, the regression test that
the background check runs for every repo). A real repository with a committed agent file is counted by its group
(`MainWindowViewModel_GroupStatusSummary_CommittedAgentFiles_AreCounted`). A filter makes the header summarize only its
matches, and clearing it summarizes all its repos again
(`MainWindowViewModel_GroupStatusSummary_Filter_CountsMatchesOnly`). Each other kind of problem is counted too: a
repo pinned to a version no configured source offers has a package source problem
(`MainWindowViewModel_GroupStatusSummary_PackageSourceProblem_IsCountedAsProblem`), a repo whose source needs a sign-in
(`MainWindowViewModel_GroupStatusSummary_SourceNeedsSignIn_IsCountedAsProblem`), a repo whose group Refresh failed and
shows its error badge (`MainWindowViewModel_GroupStatusSummary_FailedAction_IsCountedAsProblem`), and a repo whose Git
did not answer within its one-second limit, which shows its error badge although its status is not a problem
(`MainWindowViewModel_GroupStatusSummary_GitNotAnswering_IsCountedAsProblem`). These cover
`AgentControl-MainWindowViewModel-GroupStatusSummary`.

**MainWindowViewModel_GroupStatusSummary_KeptCurrent**: On the headless UI thread, three repos of Work lose their
folders and are read again on a worker thread; the header does not change until the UI thread runs its jobs, then its
problem number changes once, from 0 straight to 3, and the other group is untouched
(`MainWindowViewModel_GroupStatusSummary_CardStatesChangeOffTheUiThread_HeaderUpdatedOnceOnTheUiThread`). The upgrade
number goes from 0 to 2 when the background upgrade check finds upgrades for the group's two pinned repos
(`MainWindowViewModel_GroupStatusSummary_UpgradeCheckCompletes_HeaderCountsIt`). A missing repo moved to another group,
favorited, unfavorited and its group renamed is counted wherever it is listed and nowhere else
(`MainWindowViewModel_GroupStatusSummary_ListChanges_SummaryFollows`). A real repository with a committed agent file
added to the group is counted by its header (`MainWindowViewModel_GroupStatusSummary_AddedRepo_IsCounted`), and a filter
and its clearing change the repos summarized (`MainWindowViewModel_GroupStatusSummary_Filter_CountsMatchesOnly`). A
removed missing repo is no longer counted (`MainWindowViewModel_GroupStatusSummary_RemovedRepo_IsNoLongerCounted`), and
a removed repo whose folder then goes away and that is read again leaves a marker summary given to its former header in
place and raises no change on it, while the same change of the repo still listed replaces the marker with the real
numbers (`MainWindowViewModel_GroupStatusSummary_RemovedRepoChanges_HeaderNotRecomputed`). Once the view model was
closed, a repo whose folder goes away and that is read again shows the problem on its card, but its header keeps its
numbers and raises no change (`MainWindowViewModel_GroupStatusSummary_Closed_CardChangesNotCounted`). A group nested
under another group makes the outer header count its missing repo, and moving it back to the top level undoes that
(`MainWindowViewModel_GroupStatusSummary_GroupNested_ParentCountsItsProblems`); a group deleted with its contents is
counted nowhere, and the missing repo of a removed group is counted by the parent group it moves to, then by Ungrouped
once that top-level group is removed too
(`MainWindowViewModel_GroupStatusSummary_GroupRemoved_ReposCountedWhereTheyGo`). These cover
`AgentControl-MainWindowViewModel-GroupStatusSummaryCurrent`.

**MainWindowViewModel_GroupManagement_RenameRemoveAndNothingWrittenToRepos**: Renaming moves every member
and the collapsed entry and is persisted (`AgentControl-MainWindowViewModel-GroupManagement`), accepts a change of
letter case only, and is refused for an unknown group, a blank, reserved or overlong name and another group's name
(`AgentControl-MainWindowViewModel-GroupRenameRules`); both are tested by
`MainWindowViewModel_RenameGroup_MovesMembersAndRefusesBadNames`. Removing a group moves its repos out of it (ungrouped
for a top-level group) and
forgets its collapsed entry (`MainWindowViewModel_RemoveGroup_LeavesMembersUngrouped`, covering
`AgentControl-MainWindowViewModel-GroupRemove`). A header's rename and remove commands raise the view model's requests
with the group's name and change nothing by themselves
(`MainWindowViewModel_HeaderCommands_RaiseGroupRequestsWithTheGroupName`, covering
`AgentControl-MainWindowViewModel-GroupHeaderRequests`); and after moving, coloring a card, coloring a group,
collapsing and renaming
the repository folder keeps exactly the entries it had (its `.git` folder and nothing else) while the settings file
holds the choices
(`RepoCardViewModel_GroupAndColor_NeverWriteToTheRepository`, covering
`AgentControl-MainWindowViewModel-GroupSettingsOnly`). The prompt that asks for a group's name is verified by the
`GroupNameViewModel` unit.

**MainWindowViewModel_GroupColor_StoredInSettingsShownAndRefusedWhenUnusable**: Tested by `RepoGroupingTests.cs`. A
group color given in another letter case is stored under the group's own spelling in the palette's spelling, saved in
the settings file only, and choosing no color clears it
(`MainWindowViewModel_SetGroupColor_StoresColorAndNoneClears`); a color the palette does not know, a group that does
not exist and the *Favorites* and *Ungrouped* sections are refused and nothing changes
(`MainWindowViewModel_SetGroupColor_UnknownColorGroupOrBuiltInSection_ChangesNothing`); and when the color cannot be
saved the color is kept - on the header, the tiles and in the settings in memory - and the failure is reported once
(`MainWindowViewModel_SetGroupColorSaveFails_KeptAndReported`, in `MainWindowViewModelPersistenceTests.cs`).
These cover `AgentControl-MainWindowViewModel-GroupColor`. The color shows on the group's header (not on *Favorites* or
*Ungrouped*) and on the tiles of the group's repos without a card color of their own, a favorite in the group
included, while a card's own color wins and other repos keep their colors
(`MainWindowViewModel_SetGroupColor_UpdatesHeaderAndCardsOfTheGroup`, covering
`AgentControl-MainWindowViewModel-GroupColorShown`).

**MainWindowViewModel_GroupSettings_FollowRenameAndRemoveAndAreKeptOnApplySettings**: Renaming a group keeps its color
and its place in the group order under the new name, in memory and in the saved settings
(`MainWindowViewModel_RenameGroup_KeepsColorAndPosition`); removing a group forgets both, so a new group of the same
name starts without them (`MainWindowViewModel_RemoveGroup_ForgetsColorAndPosition`); and a group whose last repo
leaves it forgets both like a removed group (`MainWindowViewModel_LastRepoLeavesGroup_ForgetsColorAndPosition`). These
cover `AgentControl-MainWindowViewModel-GroupSettingsFollowRenameAndRemove`. Applying new settings as the Settings
window builds them keeps the group colors and the group order
(`MainWindowViewModel_ApplySettings_KeepsGroupColorsAndOrder`, and the group hierarchy
(`MainWindowViewModel_ApplySettingsAsync_GroupParents_KeptInMemoryAndWritten`), covering
`AgentControl-MainWindowViewModel-GroupSettingsKeptOnApplySettings`).

**MainWindowViewModel_NestedGroups_ListedAsATree**: Tested by `RepoGroupTreeTests.cs` (real view models over temporary
repo folders, no window). A group with two subgroups, a repo of its own and a repo in each subgroup is listed depth
first - the subgroups in alphabetical order before the group's own repo - with the header of the top group counting the
three repos of its subtree and naming the one directly in it, each header and card knowing its depth and parent
(`MainWindowViewModel_DisplayedItems_NestedGroups_ListedDepthFirstSubgroupsBeforeOwnRepos`); collapsing the top group
hides its whole subtree, and a filter for a repo deep in the tree lists only that repo under the headers of the groups
that hold it, with the count of matches
(`MainWindowViewModel_DisplayedItems_CollapsedGroup_HidesSubtreeAndFilterShowsAncestors`) - covering
`AgentControl-MainWindowViewModel-NestedGroupTree`. With no hierarchy in the settings the groups are shown as
before: every header top level (depth 0, no parent), the same sections and counts, no hierarchy stored; moving a group
among top-level groups by Move or by a drop does not create a hierarchy
(`MainWindowViewModel_DisplayedItems_NoHierarchy_FlatGroupsShownAsBefore` and
`MainWindowViewModel_MoveGroup_FlatGroups_DoesNotCreateAHierarchy`, covering
`AgentControl-MainWindowViewModel-NestedGroupFlatListUnchanged`). A group created inside another is listed with a count
of 0, stays when a repo is moved into it and out again, is hidden while a filter has text and is gone once removed
(`MainWindowViewModel_RegisteredEmptyGroup_StaysUntilRemoved`), and a nested group whose only repo is a favorite is
listed with no repos while the favorite is under Favorites with its chip
(`MainWindowViewModel_DisplayedItems_NestedGroupWithOnlyFavorite_StaysListedWithNoRepos`) - covering
`AgentControl-MainWindowViewModel-NestedGroupEmptyListed`. The names the card menu offers include the empty and nested
groups, and a repo can be moved into an empty group by a name in another letter case
(`MainWindowViewModel_GroupNames_IncludeEmptyAndNestedGroups`, covering
`AgentControl-MainWindowViewModel-GroupNamesIncludeEmptyGroups`).

**MainWindowViewModel_CreateSubgroup_AddsRegisteredEmptyGroup**: Creating groups inside a nested group and inside an
ordinary group lists them with no repos, expands the collapsed groups they are inside, and, after a flush, the settings
file holds the new groups and every group they are inside as registered
(`MainWindowViewModel_CreateSubgroup_ListsEmptyGroupRegistersAncestorsAndSaves`); a name that any group already has (in
another letter case, or a nested group's), Favorites, Ungrouped, a blank name, a name over the limit and a parent that
does not exist or is a built-in section are refused and change nothing
(`MainWindowViewModel_CreateSubgroup_RefusesTakenInvalidAndUnknownParent`) - covering
`AgentControl-MainWindowViewModel-NestedGroupCreate`.

**MainWindowViewModel_NestedGroups_ReorderDropRenameAndRemove**: Move up and Move down swap a nested group only with
the other groups inside its parent, the reasons for a disabled move name the parent group for a nested group and keep
the top-level wording, and Move leaves the other levels alone
(`MainWindowViewModel_MoveGroup_NestedGroups_SwapWithinTheirParent`, covering
`AgentControl-MainWindowViewModel-NestedGroupReorder`). Dropping a header inside another group makes it that group's
last subgroup, before a nested group puts it first in that group, and after a group puts it next to that group in the
group's parent (taking it out of the group it was in); one save holds the hierarchy and the order
(`MainWindowViewModel_DropGroup_NestsReordersAndLeavesTheOldParent`); dropping a group on itself, inside or next to
one of its own subgroups, on Favorites or Ungrouped, on an unknown group or while the filter has text is refused and
changes nothing (`MainWindowViewModel_DropGroup_RefusesLoopsBuiltInSectionsAndFilter`) - covering
`AgentControl-MainWindowViewModel-NestedGroupDrop`. Renaming a group keeps it where it was in the hierarchy as a group
and as a parent, and its color (`MainWindowViewModel_RenameGroup_KeepsTheHierarchy`, covering
`AgentControl-MainWindowViewModel-NestedGroupRename`). Removing a nested group moves its repo to the group it was
inside (behind that group's own repos), and removing the top-level group makes its repos ungrouped (behind the
ungrouped repos there already were) and its subgroup a top-level group, with the
stored hierarchy and order forgetting the removed groups
(`MainWindowViewModel_RemoveGroup_NestedGroups_KeepsRepoAndSubgroupsInTheParent`, covering
`AgentControl-MainWindowViewModel-NestedGroupRemoveKeepsContents`).

**MainWindowViewModel_ChangesThatSave_AreAppliedAndWritten**: A favorite, a group and a card color chosen on a card
are applied and, after a flush, read back from the settings file in the stored (canonical) spelling, and no failure is
reported (`MainWindowViewModel_ChangesThatSave_AreAppliedAndWritten`). With the writes held at the gate, a favorite is
marked: the card, the settings and the list show it at once while nothing has been written yet and the flush is still
pending; once the gate opens the flush completes and the file holds the favorite
(`MainWindowViewModel_Favorite_SaveHeld_AppliedAtOnceAndWrittenAfterFlush`). These cover
`AgentControl-MainWindowViewModel-ChangeAppliedWhenSaved`.

**MainWindowViewModel_FailedSave_KeepsTheChange**: Tested by `MainWindowViewModelPersistenceTests.cs` (the `RealProcess`
collection, because every card's background repo-state read spawns git). A failing write is produced by the save seam
(it throws "The disk is full." without touching the file). With writing failing, each change is made and checked to be
in effect after the flush: a favorite (the card, the settings and the list), a move to a group (the group's section
appears), a card color, a recorded launch (the stamp is set and `LaunchRecorded` raised), a collapse (through the API
and through the header's button, neither throwing), a group rename (the members and the collapsed state follow; the file
still holds the old name) and a group removal, and removing a repo (removed from the list and the settings in memory
while the file still lists it). The favorite test then makes a second change, which fails too, and, once writing works,
a third: the file then holds all three. The removal test likewise writes the removal with the next change. This scenario
is tested by `MainWindowViewModel_FavoriteSaveFails_KeptReportedOnceAndSavedWithNextChange`,
`MainWindowViewModel_MoveToGroupSaveFails_KeptAndReported`, `MainWindowViewModel_CardColorSaveFails_KeptAndReported`,
`MainWindowViewModel_LaunchRecordSaveFails_StampKeptAndReported`,
`MainWindowViewModel_CollapseSaveFails_SectionCollapsedAndReported`,
`MainWindowViewModel_RenameGroupSaveFails_RenamedAndReported`,
`MainWindowViewModel_RemoveGroupSaveFails_RemovedAndReported` and
`MainWindowViewModel_RemoveRepoSaveFails_RemovedReportedAndSavedWithNextChange`, covering
`AgentControl-MainWindowViewModel-FailedSaveChangesNothing`.

**MainWindowViewModel_FailedSave_IsReportedOncePerStreak**: A failed favorite, group move, card color, recorded launch
and collapse each raise the save-failed notice exactly once; the favorite test checks that the message says the
change could not be saved, gives the reason and says the change stays in effect, and that a second failing change
raises no second notice, nor does the successful write after it. This scenario is tested by
`MainWindowViewModel_FavoriteSaveFails_KeptReportedOnceAndSavedWithNextChange`,
`MainWindowViewModel_MoveToGroupSaveFails_KeptAndReported`, `MainWindowViewModel_CardColorSaveFails_KeptAndReported`,
`MainWindowViewModel_LaunchRecordSaveFails_StampKeptAndReported` and
`MainWindowViewModel_CollapseSaveFails_SectionCollapsedAndReported`, covering
`AgentControl-MainWindowViewModel-SaveFailureReported`.

**MainWindowViewModel_FailedSave_RefusesAddsAndSettings**: With writing failing, a background add of a repo reports it
as not saved and adds nothing, and the same repo can be added once writing works
(`MainWindowViewModel_AddRepoSaveFails_NothingAdded`);
a multi-folder add reports every folder as not saved and adds nothing
(`MainWindowViewModel_AddRepos_SaveFails_NothingAddedAndEveryFolderReportedNotSaved`); and applying the Settings
window's values throws through its task with the reason, adopts nothing (the same settings instance stays live, the
theme is not applied) and raises no background notice
(`MainWindowViewModel_ApplySettingsAsync_SaveFails_NothingAdoptedAndThrows`). These cover
`AgentControl-MainWindowViewModel-SaveFailureRefusesOperation`. How the window shows that failure is verified at the
`LauncherUI` subsystem level.

**MainWindowViewModel_ApplySettingsAsync_SavesInTheBackground**: With the writes held at the gate, applying new
settings returns a task that is still pending once the write has started, and nothing is adopted (the same settings
instance is live); once the gate opens the task completes, the new value is adopted with the repo list kept, and the
file holds it (`MainWindowViewModel_ApplySettingsAsync_SaveHeld_ReturnsPendingAndAdoptsOnceSaved`). A favorite marked
while the write is held is applied at once, kept when the settings are adopted, and written together with them after a
flush (`MainWindowViewModel_ApplySettingsAsync_ChangeDuringSave_KeptAndWrittenAfterFlush`). These cover
`AgentControl-MainWindowViewModel-ApplySettingsSaveInBackground`.

**MainWindowViewModel_Dispose_WritesWhatIsNotWrittenYet**: On a clock that never fires by itself, a favorite is marked
and nothing has been written; the view model is closed (`CloseAsync`) inside a `BlockingCallGuard` scope: no blocking
call is recorded on the closing thread, and once the close has ended the settings file holds the favorite. This scenario
is tested by `MainWindowViewModel_Dispose_OnGuardedThread_WritesPendingChangeWithoutBlockingCall`, covering
`AgentControl-MainWindowViewModel-SettingsFlushedOnClose`.

**MainWindowViewModel_Dispose_WhileAddSaving_WritesAddAndChange**: On the headless UI thread (which the close does not
block, so the add's own completion can run while the close waits), writes are held at a gate; an add is started and its
save is held; a favorite is marked meanwhile (deferred while the add saves); the gate is opened and the view model
closed (`CloseAsync`) in the same UI-thread turn: once the close has ended the settings file holds both repos, the added
one included, and the favorite. This scenario is tested by
`MainWindowViewModel_Dispose_WhileAddSavingAfterAnotherChange_WritesAddAndChange`, covering
`AgentControl-MainWindowViewModel-SettingsFlushedOnClose`.

**MainWindowViewModel_Dispose_AddWriteRunningPastTheWait_ChangeWrittenAfterTheAdd**: On the headless UI thread, with
a close that does not wait and the add's write held at a `TaskCompletionSource` of its own, an add is started and its
write is held; a favorite is marked meanwhile (deferred while the add saves); the view model is disposed while the
write is still held (the close returns at once), then the write is let through and the close's write
(`CloseSettingsWrite`) is awaited: it reports everything written, exactly two writes ran (the add's and the close's)
and the settings file holds both repos, the added one included, and the favorite. This scenario is tested by
`MainWindowViewModel_Dispose_AddWriteRunningPastTheWait_ChangeWrittenAfterTheAdd`, covering
`AgentControl-MainWindowViewModel-SettingsFlushedOnClose`.

**MainWindowViewModel_Dispose_AddWriteFailsDuringTheClose_ChangeWrittenWithoutTheAdd**: As above, but the held add
write is made to fail after the view model was disposed, while the close's write waits for it: the close's write
reports everything written, it is the only write that succeeded, the settings file holds the one repo with the
favorite and not the added repo, and the closed view model shows no card for it - the add was discarded, the change
made meanwhile kept. This scenario is tested by
`MainWindowViewModel_Dispose_AddWriteFailsDuringTheClose_ChangeWrittenWithoutTheAdd`, covering
`AgentControl-MainWindowViewModel-SettingsFlushedOnClose`.

**MainWindowViewModel_Dispose_AddWriteHeld_CloseWriteIsTheLastWrite**: As above, with every write's start and end
recorded in order: while the add's write is held after the close, it is the only write that started; once it is let
through and the close's write has ended, the record is the add's write starting and ending, then the close's write
starting and ending - the add's write holds the added repo without the favorite, the close's holds both - so the older
add write never follows the close's snapshot. This scenario is tested by
`MainWindowViewModel_Dispose_AddWriteHeld_CloseWriteIsTheLastWrite`, covering
`AgentControl-MainWindowViewModel-SettingsFlushedOnClose`.

Each of these three tests fails against the earlier close, which left the change made meanwhile out when the add's
write was still running after the wait.

**MainWindowViewModel_Dispose_OverlappingConfirmedSaves_FileHoldsEachSucceededChange**: On the headless UI thread, with
a close that does not wait and each write held at a `TaskCompletionSource` of its own, an add is started and its write
held, the Settings window's settings (a Git executable) are saved behind it with no other change made, and the view
model is disposed; both writes are then released and the close's write is awaited. When both succeed, the settings
file holds the added repo and the Git executable (the Settings window's candidate was built without the add, so only
the close's write holds both); when only the add succeeds it holds the repo and no Git executable; when only the
Settings window's write succeeds it holds the Git executable and not the repo. This scenario is tested by
`MainWindowViewModel_Dispose_OverlappingAddAndSettingsSaves_FileHoldsEachChangeThatSucceeded` (one case per outcome),
covering `AgentControl-MainWindowViewModel-SettingsFlushedOnClose`; its both-succeed case fails against the close of
1b7b30f, which wrote its composed snapshot only when a change was deferred. Together with the tests above it shows
the close always writes the full intended state, once, as the last write.

**MainWindowViewModel_Dispose_ConfirmedSaveEndsAfterTheClose_ChangesNothing**: On the headless UI thread, writes are
held at a gate. An add is started and its save is held; a favorite is marked meanwhile; the gate is opened and the view
model disposed in the same UI-thread turn, and only then does the add's own completion run: the cards, the live repo
list and the displayed list are as the close left them (no card for the added repo), exactly two writes ran (the add's
and the close's) and the file holds both repos and the favorite - the add was decided once, by the close
(`MainWindowViewModel_Dispose_WhileAddSaving_AddCompletionChangesNothingAfterTheClose`). With a recording theme applier
and a close that does not wait, the Settings window's settings (a Git executable and the dark theme) are applied and
their write is held; the view model is disposed, then the gate is opened and the save's completion runs: the live
settings are the same instance without the Git executable, no theme was applied, and the file holds the new settings
(`MainWindowViewModel_Dispose_WhileSettingsSaving_SettingsCompletionAdoptsNothingAfterTheClose`). These cover
`AgentControl-MainWindowViewModel-SettingsFlushedOnClose`.

**MainWindowViewModel_RemoveRepo_RetiresTheCard**: A repo's card is asked to report an error (its select-package
action with no package source configured) and does; the repo is removed and the same action is tried again: nothing is
reported for the removed card. What a retired card does with work that is still running is verified by the
`RepoCardViewModel` unit, which owns `Retire`. This scenario is tested by
`MainWindowViewModel_RemoveRepo_RetiresTheCard`, covering
`AgentControl-MainWindowViewModel-RemoveRepoRetiresCard`.

**MainWindowViewModel_PeriodicRecheck_BadgesFollowNewVersions**: The tests in `MainWindowViewModelRecheckTests.cs`
run the view model on a `FakeTimeProvider` (so no test waits) over an in-memory source (`FakePackageSourceProvider`)
whose reads are counted and which can be given a version after construction. A card whose launch-time check found
nothing newer shows the upgrade after a version is published and the interval (five minutes by default, any positive
interval on request) has passed, and not just before it; the round repeats every interval; a round reads a source once
for five cards that pin the same package; a repo with no pin, a repo whose folder is missing and a card that is busy
refreshing itself are not checked (no source is read for them); a source that now needs a sign-in is reported on the
card (`SourceNeedsSignIn`, status unknown) with no dialog - the check is the one that never asks; a source that cannot
be reached (or that needs a sign-in) is read once per round for five cards that pin the same package - a failed read
is not cached, but the round remembers it - and every card shows the failed-check state, while the next round reads the
source again (once), also when it is still down; with two sources of which one is down, the failing source is read once
per round (not once per card) and every card still shows the upgrade the other offers; the launch-time check shares a
failure the same way; and with a
UI-thread runner supplied the tick is queued and the round runs only when the runner runs it. This scenario is
tested by `MainWindowViewModel_Constructor_RecheckInterval_DefaultsToFiveMinutesAndMustBePositive`,
`MainWindowViewModel_PeriodicRecheck_VersionPublishedAfterLaunchCheck_ShowsUpgradeAfterInterval`,
`MainWindowViewModel_PeriodicRecheck_CustomInterval_RepeatsEveryInterval`,
`MainWindowViewModel_PeriodicRecheck_SeveralCardsSamePackage_ReadsTheSourceOnce`,
`MainWindowViewModel_PeriodicRecheck_SourceUnreachable_ReadsOncePerRoundAndEveryCardShowsFailure`,
`MainWindowViewModel_PeriodicRecheck_SourceStaysUnreachable_ReadsOnceInEachRound`,
`MainWindowViewModel_PeriodicRecheck_SourceNeedsSignIn_ReadsOncePerRoundAndEveryCardReportsIt`,
`MainWindowViewModel_PeriodicRecheck_OneSourceFails_FailingSourceReadOncePerRound`,
`MainWindowViewModel_LaunchCheck_SourceUnreachable_CardsShareTheFailure`,
`MainWindowViewModel_PeriodicRecheck_CardsWithNoPinOrMissingFolder_AreSkipped`,
`MainWindowViewModel_PeriodicRecheck_CardIsBusy_IsSkipped`,
`MainWindowViewModel_PeriodicRecheck_SourceNeedsSignIn_IsReportedOnTheCard` and
`MainWindowViewModel_PeriodicRecheck_UiThreadRunnerSupplied_TickRunsThroughIt`, covering
`AgentControl-MainWindowViewModel-PeriodicUpgradeRecheck`.

**MainWindowViewModel_PeriodicRecheck_Lifecycle_NoOverlapOneTimerStopsOnDispose**: With a source whose read is held
open, a tick that arrives while the previous round is still running starts nothing (the source is read once and the
pending round is the same task), the next tick after the round ended starts a new one; starting the re-check twice
leaves one timer (one read per tick); a round that a launch-style check (a settings change) supersedes stays
registered until it has unwound, so a tick that comes after the new check completed - while the canceled round's
provider call is still in flight - starts no second round, and the first tick after it finished does; a launch-style
check that a newer one superseded while it was inside a provider call that ignores cancellation holds off the rounds
until it has unwound, although the newer check completed and `PendingRefresh` is done, and the first tick after it
unwound starts a round that reads the source once; disposing the
view model (twice is harmless) stops the timer so later ticks read
nothing and refuses a new start, disposing while a round waits for a source cancels the round without an error and
leaves the card as it was, and disposing while the launch-time check waits for a source cancels that check too (the
provider's token is canceled and a late answer changes no card). This scenario is tested by
`MainWindowViewModel_PeriodicRecheck_PreviousRoundStillRunning_SkipsTheTick`,
`MainWindowViewModel_PeriodicRecheck_RoundSuperseded_NoNewRoundUntilItHasUnwound`,
`MainWindowViewModel_PeriodicRecheck_SupersededLaunchCheckStillRunning_NoRoundUntilItHasUnwound`,
`MainWindowViewModel_StartPeriodicUpgradeRecheck_CalledTwice_RunsOneTimer`,
`MainWindowViewModel_Dispose_StopsThePeriodicRecheck`, `MainWindowViewModel_Dispose_RoundRunning_CancelsIt` and
`MainWindowViewModel_Dispose_LaunchCheckRunning_CancelsIt`,
covering `AgentControl-MainWindowViewModel-PeriodicRecheckLifecycle`.

**MainWindowViewModel_RecheckAfterSettingsClosed_ProblemCardsCheckedAgainWithoutPrompt**: In
`MainWindowViewModelRecheckTests.cs`, over the counted in-memory source: a card whose launch check found that the source
needs a sign-in, or could not reach it, is checked again when the view model is told that Settings closed without
saving, and once the source answers it shows no problem and offers the upgrade; when no card shows a problem or a failed
check, no source is read; after a save (`ApplySettingsAsync`, which checks every card) being told that Settings closed
after saving reads the source no further time; with two cards whose check failed, the one busy refreshing itself is not
checked while the other is (exactly one read); with five cards whose check failed (more than are checked at once), a
card that waits for its turn in the re-check and that the user starts refreshing meanwhile is not checked when its turn
comes, so it shows what the user's refresh read rather than the re-check's failure; and after the view model was
disposed nothing is started. With a periodic round that recorded a server's sign-in failure for the first of two cards
and is held at a second source, being told that Settings closed without saving (after the server started answering)
makes the round read the server again for the second card rather than replay the recorded failure, so neither card is
left showing "Sign-in needed" and both offer the upgrade. With a card that is up to date and a periodic round held while
reading the source for it, being told that Settings closed without saving checks that card again, and when the round's
old read then fails as needing a sign-in the card still shows the newer check's result (the upgrade) rather than
"Sign-in needed". End to end against an in-process mock NuGet server that requires a sign-in (with a real
`MainWindowViewModel`, its real providers and a `PackageCredentialContext` over a `SessionCredentialStore` and a
scripted prompt): the launch check reports "Sign-in needed" without asking, a listing through
`CreateConnectionTestProvider` - the Settings window's Test connection - asks once and signs in, and the re-check after
Settings closed without saving then clears the problem and offers the upgrade without asking again. This scenario is
tested by `MainWindowViewModel_RecheckAfterSettingsClosed_SourceNoLongerNeedsSignIn_ClearsTheProblem`,
`MainWindowViewModel_RecheckAfterSettingsClosed_SourceUnreachableBefore_ChecksAgain`,
`MainWindowViewModel_RecheckAfterSettingsClosed_NoCardHasAProblem_ReadsNoSource`,
`MainWindowViewModel_RecheckAfterSettingsClosed_SettingsSaved_StartsNoSecondCheck`,
`MainWindowViewModel_RecheckAfterSettingsClosed_CardIsBusy_IsSkipped`,
`MainWindowViewModel_RecheckAfterSettingsClosed_WaitingCardBecomesBusy_IsNotChecked`,
`MainWindowViewModel_RecheckAfterSettingsClosed_Disposed_ChecksNothing`,
`MainWindowViewModel_RecheckAfterSettingsClosed_RoundRecordedFailureBeforeSignIn_RoundReadsTheSourceAgain`,
`MainWindowViewModel_RecheckAfterSettingsClosed_CardCheckInFlight_OldFailureIsNotShown` and
`MainWindowViewModel_RecheckAfterSettingsClosed_SignedInDuringConnectionTest_UsesTheSignInWithoutAsking`, covering
`AgentControl-MainWindowViewModel-RecheckAfterSettingsClosed`.

**MainWindowViewModel_GroupChoices_UngroupedThenTreeOrderWithPaths**: With groups `Work` (holding `Backend`) and `Zeta`,
`GetGroupChoices` returns `Ungrouped` (no group), `Work`, `Work > Backend` and `Zeta`, with the stored names `null`,
`Work`, `Backend` and `Zeta`; a list without groups gives Ungrouped only. This scenario is tested by
`MainWindowViewModel_GetGroupChoices_ListsGroupsInTreeOrder` and
`MainWindowViewModel_GetGroupChoices_NoGroups_UngroupedOnly`, covering `AgentControl-MainWindowViewModel-GroupChoices`.

**MainWindowViewModel_CloneInBackground_GitRunsOffTheCallingThread**: A clone started from a thread guarded against
blocking calls, with the background work held at a gate, records no blocking call and has not completed while held; once
the gate opens the clone is made and the card added. This scenario is tested by
`MainWindowViewModel_CloneRepositoryAsync_RunsGitOffTheUiThread`, covering
`AgentControl-MainWindowViewModel-CloneInBackground`.

**MainWindowViewModel_CloneProgressAndCancel_StripShowsTheCloneAndCancelStopsIt**: While the clone is held the strip is
active, reads `Cloning repo...`, is indeterminate, can be canceled and names its Cancel `Cancel cloning repository`; it
is idle after the clone. With a git whose clone creates its working folder and then hangs, executing the strip's Cancel
makes the result `Canceled` with no notice, removes the working folder, leaves the parent folder empty (no destination),
adds no card and leaves the strip idle. This scenario is tested by
`MainWindowViewModel_CloneRepositoryAsync_ShowsProgressWithCancelAndRemovesItAtTheEnd` and
`MainWindowViewModel_CloneRepositoryAsync_Cancel_RemovesPartialFolderAndAddsNothing`, covering
`AgentControl-MainWindowViewModel-CloneProgressAndCancel`.

**MainWindowViewModel_CloneLeftoverFolderReported_CanceledCloneNamesWhatRemains**: With the background work ending in a
`GitCloneCanceledException` whose message names a folder and carries an address with a password, the result is
`Canceled`, its notice starts `Cloning was canceled.`, names the folder and says it could not be removed, and does not
contain the password; no card is added, the strip is idle and a new clone may start. With the work ending in a plain
`OperationCanceledException` (the clean cancel) the result is `Canceled` with no notice. This scenario is tested by
`MainWindowViewModel_CloneRepositoryAsync_CancelLeavesFolder_ReturnsCanceledWithNotice` and, for the clean cancel with a
real git, `MainWindowViewModel_CloneRepositoryAsync_Cancel_RemovesPartialFolderAndAddsNothing`, covering
`AgentControl-MainWindowViewModel-CloneLeftoverFolderReported`.

**MainWindowViewModel_CloneStopsWhenWindowCloses_WaitsBoundedForTheCleanup**: With a git whose clone creates its working
folder and then hangs, closing the view model (`CloseAsync`) completes only after git was stopped and the working folder
removed (the parent folder is empty and the stub did not run to its end the moment the close completed); the clone's
result is `Canceled`, no card was added, and a clone requested after the close does nothing. With the background work
held at a gate that never opens and a bound of 200 milliseconds, the close completes after about that bound (at least
150 milliseconds, well under the default five seconds) while the clone has not completed; once the gate opens the clone
ends `Canceled`. This scenario is tested by `MainWindowViewModel_CloneRepositoryAsync_Dispose_CancelsRunningClone` and
`MainWindowViewModel_CloneRepositoryAsync_DisposeWhileCloneNeverEnds_ReturnsWithinTheBound`, covering
`AgentControl-MainWindowViewModel-CloneStopsWhenWindowCloses`.

**MainWindowViewModel_CloneAddsCardThroughAddPath_CardInGroupSavedOrFolderKept**: A successful clone (the stub's, and a
real clone of a local bare repository with one commit) runs git with `clone -- <address> <working folder>`, where the
working folder is a hidden sibling of the destination, then adds one card
for the destination into the group `Work` (created by the add), saves it, says nothing and leaves the strip idle; the
real clone has its file, is a repository root and its card is named after the folder. When every save fails and the user
answers Discard, the result is `ClonedNotAdded`, its notice holds the reason and `still on disk`, the folder exists and
no card was added. This scenario is tested by
`MainWindowViewModel_CloneRepositoryAsync_Success_AddsCardThroughAddPathIntoGroup`,
`MainWindowViewModel_CloneRepositoryAsync_SaveFails_KeepsFolderAndSaysSo` and
`MainWindowViewModel_CloneRepositoryAsync_RealLocalBareRepository_ClonesAndAddsCard`, covering
`AgentControl-MainWindowViewModel-CloneAddsCardThroughAddPath`.

**MainWindowViewModel_CloneFailureReported_GitsReasonWithoutCredentials**: A git that says the repository was not found,
naming an address with a password, gives a `Failed` result whose notice starts `Cloning failed: fatal: repository` and
has no password; a failure without text names the exit code (`git exited with code 3.`); the real git cloning a folder
that is no repository gives a notice starting `Cloning failed: fatal:` and leaves no folder; a destination that now
exists (a folder holding a file) fails with `already exists`, git is not started and the file is untouched; a request
with a blank group name throws `ArgumentException` before the strip shows anything, and a null request throws
`ArgumentNullException`. This scenario is tested by
`MainWindowViewModel_CloneRepositoryAsync_Failure_ReturnsGitMessageAndAddsNothing`,
`MainWindowViewModel_CloneRepositoryAsync_FailureWithoutMessage_NamesTheExitCode`,
`MainWindowViewModel_CloneRepositoryAsync_DestinationAppeared_FailsWithReasonAndTouchesNothing`,
`MainWindowViewModel_CloneRepositoryAsync_RealGitNotARepository_FailsWithGitsMessage`,
`MainWindowViewModel_CloneRepositoryAsync_InvalidGroup_ThrowsBeforeStarting` and
`MainWindowViewModel_CloneRepositoryAsync_CloneFailsWithArgumentException_NoticeHasNoParameterSuffix`, covering
`AgentControl-MainWindowViewModel-CloneFailureReported`. The last one clones from an address that starts with a dash:
the notice is exactly `Cloning failed: The repository address must not start with a dash.`, without the framework's
parameter suffix.

**MainWindowViewModel_CloneOneAtATime_SecondRequestRefused**: With the first clone held at the gate, a second request
for the same folder spelled in upper case and one for another folder both return `Refused` (the notice says a clone
or another operation is still running) and git was started once; after the first clone ends its card is listed and
another clone is accepted. `CanCloneRepository` is `true` when idle (tooltip `Clone a repository`), `false` with the
tooltip that says to wait or cancel while an add that can be canceled is held and while a clone is held, and `true`
again after each; each change raises `PropertyChanged` for `CanCloneRepository` and `CloneRepositoryToolTip`. With the
clone finished and the add of its folder held at the gate, a further clone is refused too (the guard covers the gap
between the clone and its add). This scenario is tested by
`MainWindowViewModel_CloneRepositoryAsync_SecondCloneWhileOneRuns_RefusedWithoutStartingGit`,
`MainWindowViewModel_CanCloneRepository_FalseWhileCloneOrAddRuns_TrueAfter` and
`MainWindowViewModel_CloneRepositoryAsync_WhileTheClonedFolderIsBeingAdded_RefusedToo`, covering
`AgentControl-MainWindowViewModel-CloneOneAtATime`.

**MainWindowViewModelClean_Confirmation**: For one repo with seven entries the text names the repo and its folder, says
"permanently removes 7 files and folders", lists five paths and "... and 2 more", and says it cannot be undone, that
tracked files are not touched, and that the agent folders are restored from the pinned agent package at the next launch
(`MainWindowViewModelClean_Confirmation_OneRepo_StatesIrreversibleCountPathsAndAgentFolders`); for two repos it gives
the total and a count per repo and prefixes the paths with the repo (`..._SeveralRepos_ShowsTotalAndPerRepoCounts`);
with `.agentcontrol.json` among the entries it warns that the pin file cannot be restored
(`..._PinFileAmongEntries_WarnsItWillBeLost`); when one of three repos is busy and one could not be checked it lists
both with their reasons ("busy with another operation", "could not check: fatal: nope") and says that only the repos
listed above will be cleaned (`..._OmittedCards_ListsThemWithReasonsAndSaysOnlyListedAreCleaned`); when nothing can be
cleaned but a repo was left out, the message gives the reason instead of only "Nothing to clean."
(`MainWindowViewModelClean_NothingToCleanMessage_OmittedCards_GivesReasons`). This covers
`AgentControl-MainWindowViewModel-CleanConfirmation`.

**MainWindowViewModelPullAll_Scope**: With real clones in `Work`, in its subgroup `Sub` and in `Other`, Pull all of
`Work` and `Sub` together pulls the first two once each and leaves the third alone, raises one summary and leaves no
badge (`MainWindowViewModelPullAll_Group_PullsSubgroupsAndNothingElse`); the summary of a group with skipped repos
names each with its reason (`MainWindowViewModelPullAll_SkipReasons_ShowSkippedBadgeWithReasonAndChangeNothing`). The
wording limit of the summaries (at most ten problems) is verified with the `GroupOperationRunner` unit. This covers
`AgentControl-MainWindowViewModel-PullAll`.

**MainWindowViewModelPullAll_Outcomes**: In one group, a repo with an untracked file, one with no upstream, one with a
detached HEAD and one with a diverged history are skipped with the reasons "Uncommitted changes.", "No upstream
branch.", "Detached HEAD." and "Not a fast-forward...", each with a skipped badge and no error, none changed; a level
repo is up to date; a repo that is behind is pulled
(`MainWindowViewModelPullAll_SkipReasons_ShowSkippedBadgeWithReasonAndChangeNothing`); a repo whose remote is gone fails
with an error badge while the other repo is pulled (`MainWindowViewModelPullAll_OneRepoFails_OthersStillPull`); a card
busy with a held refresh is skipped with "Busy with another operation." and nothing is handed to the background
(`MainWindowViewModelPullAll_BusyCard_IsSkippedWithReason`). This covers
`AgentControl-MainWindowViewModel-PullAllOutcomes`.

**MainWindowViewModelPullAll_Cancel**: With four clones whose pulls are held at the gate, the strip shows "Pulling 4
repositories..." with Cancel; pressing it and releasing the gate gives up every pull (none had started git): no repo
changed, all four canceled with "Pull canceled." and no error, never more than two handed to the background
(`MainWindowViewModelPullAll_Cancel_GivesUpEveryPullThatHasNotStartedGit`); disposing the view model while the pulls are
held cancels them and raises no summary (`MainWindowViewModelPullAll_Dispose_CancelsPullAndRaisesNoSummary`). This
covers `AgentControl-MainWindowViewModel-PullAllCancel`.

The group Refresh tests (`MainWindowViewModelRecheckTests.cs`) run over pinned temporary folders in groups (the
repo-state reads start git on folders that are not repositories, as the other tests of that file do), in-memory
package sources whose listings are counted (`FakePackageSourceProvider`, and a test-local provider whose listing of
one package throws an exception no source read is expected to throw), the fake clock, and, where a test holds the repo
reads, a `GatedBackgroundWorkRunner`.

**MainWindowViewModelRefreshAll_Scope**: With pinned repos in `Work`, in its subgroup `Sub` and in `Other`, all checked
once, and a newer version published since, Refresh of `Work` and `Sub` together refreshes the first two once each (both
offer the upgrade) and leaves the third alone; the summary text is "Refreshed 2, skipped 0, failed 0."
(`MainWindowViewModel_RefreshAll_Group_RefreshesSubgroupsAndNothingElse`); with one repo in each of
`Alpha`, `Beta` and `Gamma`, all checked once, a newer version published since and `Alpha` and `Beta` selected, the
Refresh command of `Alpha`'s header starts "Refreshing 2 repositories..." in the strip, both selected groups' repos
offer the upgrade after one read of the source, and `Gamma`'s repo is left alone
(`MainWindowViewModel_RefreshAll_HeaderOfSeveralSelectedGroups_RefreshesEverySelectedGroup`); the summary of a refresh
that skipped a busy repo names it with its reason (`MainWindowViewModel_RefreshAll_BusyCard_IsSkippedWithReason`). The
wording limit of the summaries (at most ten problems) is verified with the `GroupOperationRunner` unit. This covers
`AgentControl-MainWindowViewModel-RefreshAll`.

**MainWindowViewModelRefreshAll_RelistsOnce**: Five repos pinned to the same package, checked once, then a newer version
is published: Refresh reads the source exactly once more and every card offers the new version
(`MainWindowViewModel_RefreshAll_SeveralCardsSamePackage_ReadsTheSourceOnceAndOffersNewVersion`); a source that answers
that it needs a sign-in is read once and every one of five cards shows "Sign-in needed" with the reason
(`MainWindowViewModel_RefreshAll_SourceNeedsSignIn_ReadsOnceAndEveryCardReportsIt`); with four repos pinning two
different packages of one source whose sign-in is canceled (each read of the in-memory source standing for one sign-in
prompt), the source is read - the user asked - once for both packages, and every one of the four cards shows "Sign-in
needed" (`MainWindowViewModel_RefreshAll_SignInCanceledTwoPackagesOneSource_AsksOnceAndEveryCardReportsIt`); with two
repos pinning two different packages of one source whose sign-in is canceled, the shared queue's repo reads released one
at a time so that the first repo meets the canceled sign-in (one read) while the second is still held at its repo reads,
the source then answering and Settings saved (`ApplySettingsAsync`) and closed (`RecheckAfterSettingsClosed` with
`true`) before the second repo's reads run, the second repo reads the source again and offers its upgrade, and does not
show "Sign-in needed", when its part of the refresh ends
(`MainWindowViewModel_RefreshAll_SettingsSavedAfterSignInCanceled_LaterCardReadsTheSourceAgain`; it fails when the save
does not clear the round's memo, and when the round's per-source replay records with the memo's current generation
rather than the one the failure was found in); a periodic tick that comes while the refresh's reads are held starts no
round, and the refresh still reads the source once
(`MainWindowViewModel_RefreshAll_PeriodicTickWhileRunning_StartsNoRound`); the same setup with the Settings window
closed without saving (`RecheckAfterSettingsClosed` with `false`) also makes the later repo read the source again,
because the user may have signed in with Test connection or pointed the source elsewhere meanwhile
(`MainWindowViewModel_RefreshAll_SettingsClosedWithoutSaveAfterSignInCanceled_LaterCardReadsTheSourceAgain`). This
covers `AgentControl-MainWindowViewModel-RefreshAllRelistsOnce`.

**MainWindowViewModelRefreshAll_Outcomes**: A card busy with its own Refresh, held at its source read, is skipped with
"Busy with another operation." on a skipped badge (no error badge) and its source is not read for the group, while
the other card is refreshed and offers the new version; one summary naming the skipped repo is raised
(`MainWindowViewModel_RefreshAll_BusyCard_IsSkippedWithReason`); a repo whose package listing throws shows an error
badge "Refresh failed: ..." while the other repo is still refreshed, and the summary names it
(`MainWindowViewModel_RefreshAll_OneCardFails_OthersStillRefreshed`); a refresh where every repo was refreshed raises
no summary, showed "Refreshing 2 repositories... (0 of 2)" in the strip and removes the strip's operation at the end
(`MainWindowViewModel_RefreshAll_EveryCardRefreshed_RaisesNoSummary`). This covers
`AgentControl-MainWindowViewModel-RefreshAllOutcomes`.

**MainWindowViewModelRefreshAll_Cancel**: With four repos whose reads are held at the gate, the strip shows "Refreshing
4 repositories..." with Cancel; pressing it and releasing the gate reports all four canceled with "The operation was
canceled." and no error or busy badge, reads no source, removes the strip's operation and raises the summary
"Refreshed 0, skipped 0, failed 0, canceled 4."
(`MainWindowViewModel_RefreshAll_Cancel_GivesUpReadsThatHaveNotStarted`); disposing the view model while the reads are
held cancels them and raises no summary (`MainWindowViewModel_RefreshAll_Dispose_CancelsAndRaisesNoSummary`); with one
repo whose package-source read is held open, Cancel in the strip ends the refresh without the source answering, and the
repo is reported canceled with "The operation was canceled." and no error badge
(`MainWindowViewModel_RefreshAll_CancelWhileSourceIsRead_StopsTheRead`). This
covers `AgentControl-MainWindowViewModel-RefreshAllCancel`.

The group Switch branch tests (`MainWindowViewModelSwitchBranchAllTests.cs`) run over real clones of a local bare
remote with `main` and `feature` (real git, skipped when git is not installed); a clone made before `feature` was pushed
does not know it. Where a test holds the switches, the cards' background work goes through a
`GatedBackgroundWorkRunner`; the relist test adds one in-memory package source whose listings are counted
(`FakePackageSourceProvider`).

**MainWindowViewModelSwitchBranchAll_Dialog**: With clones in `Work`, in its subgroup `Sub` and in `Other`, the dialog's
view model for `Work` is titled "Switch branch - Work", reads two repos and lists `feature` and `main` "in all 2", with
`main` "all on it"; for `Work` and `Other` together it is titled "Switch branch - 2 groups" and covers three repos
(`MainWindowViewModel_CreateGroupSwitchBranchViewModel_ReadsEveryRepoOfTheGroupsAndSubgroups`). This covers
`AgentControl-MainWindowViewModel-SwitchBranchAllDialog`.

**MainWindowViewModelSwitchBranchAll_Scope**: Switch branch of `Work` and `Sub` together to `feature` switches the first
two clones once each (git and the cards say `feature`) and leaves the third on `main`; the summary text is "Switched 2
to 'feature', already on 0, skipped 0, failed 0." and no summary is raised
(`MainWindowViewModel_SwitchBranchAll_Group_SwitchesSubgroupsAndNothingElse`); the summary of a switch that skipped
repos names each with its reason
(`MainWindowViewModel_SwitchBranchAll_MixedRepos_SwitchesSafeOnesAndSkipsOthersWithReasons`). The wording limit of the
summaries (at most ten problems) is verified with the `GroupOperationRunner` unit. This covers
`AgentControl-MainWindowViewModel-SwitchBranchAll`.

**MainWindowViewModelSwitchBranchAll_Outcomes**: In one group, a clone without `feature`, one that knows it only on
`origin`, one with a local `feature`, one on `feature` already and one with an untracked file: the switch reports
switched 2, already on 1, skipped 2, failed 0 and raises the summary once, naming "early: No branch 'feature' in this
repository." and "dirty: Uncommitted changes."; the two safe clones and the one already on it are on `feature`, the
others on `main` with the file intact; the skipped cards show the reason on a skipped badge, the card already on it says
"Already on 'feature'.", and no card shows an error
(`MainWindowViewModel_SwitchBranchAll_MixedRepos_SwitchesSafeOnesAndSkipsOthersWithReasons`); a card busy with its own
held Refresh is skipped with "Busy with another operation.", nothing is handed to the background and the clone stays on
`main` (`MainWindowViewModel_SwitchBranchAll_BusyCard_IsSkippedWithReason`); a switch where one repo is switched and the
other is on the branch already raises no summary
(`MainWindowViewModel_SwitchBranchAll_EveryRepoSwitched_RaisesNoSummary`). This covers
`AgentControl-MainWindowViewModel-SwitchBranchAllOutcomes`.

**MainWindowViewModelSwitchBranchAll_Cancel**: With four clones whose switches are held at the gate, the strip shows
"Switching 4 repositories..." with a Cancel button; Cancel, then releasing the gate, ends with no repo switched, all
four canceled with "Switch canceled." and no error, never more than two handed over at once, and the strip gone
(`MainWindowViewModel_SwitchBranchAll_Cancel_GivesUpSwitchesThatHaveNotStarted`); disposing the view model while the
switches are held cancels them and raises no summary
(`MainWindowViewModel_SwitchBranchAll_Dispose_CancelsAndRaisesNoSummary`). This covers
`AgentControl-MainWindowViewModel-SwitchBranchAllCancel`.

**MainWindowViewModelSwitchBranchAll_RelistsOnce**: Three clones on `main` (no pin) are switched to `feature`, whose pin
names `contoso-agents` 1.0.0, after 1.1.0 was published to the source: the source is listed exactly once more for the
whole switch and every card shows the pin of `feature` and offers 1.1.0
(`MainWindowViewModel_SwitchBranchAll_SeveralCardsSamePackage_ReadsTheSourceOnce`). This covers
`AgentControl-MainWindowViewModel-SwitchBranchAllRelistsOnce`.

**MainWindowViewModel_UpdateNotice_ChoiceSavedInBackground**: A view model of release 1.2.3 whose fake release look-up
finds 1.3.0, with no start-up delay, writing the real settings file: after the check the notice is shown; **Skip this
version** hides it at once and, after a flush, the file holds the skipped version and the time of the check
(`MainWindowViewModel_UpdateNotice_SkipVersion_IsWrittenToSettingsFile`). A view model given no release look-up checks
nothing: no notice and no check time (`MainWindowViewModel_UpdateNotice_NoReleaseLookup_NeverChecks`). This covers
`AgentControl-MainWindowViewModel-UpdateNotice`.

**MainWindowViewModel_ApplySettings_UpdateChoicesKept**: After a check recorded its time, the Settings window's settings
(which carry no check time) with checking turned off are applied: the time is kept in memory and in the file, checking
is off in both, and the notice is hidden (`MainWindowViewModel_ApplySettings_KeepsLastUpdateCheckRecordedMeanwhile`).
Over a release the user skipped, or paused with a reminder, applying settings whose skipped version or reminder was
cleared by Reset shows the notice for that release again and the live settings no longer hold the choice
(`MainWindowViewModel_ApplySettings_SkippedVersionReset_ShowsNoticeAgain` and
`MainWindowViewModel_ApplySettings_ReminderReset_ShowsNoticeAgain`). This covers
`AgentControl-MainWindowViewModel-UpdateChoicesKept`.

**MainWindowViewModelLaunchProfileTests**: The group and repo launch profile defaults are verified in
`MainWindowViewModelLaunchProfileTests.cs` with a view model that writes the real settings file in a temporary folder.

- **MainWindowViewModel_SetGroupLaunchProfile_SavedAndFollowedByCards** and
  **MainWindowViewModel_SetGroupLaunchProfile_UnknownGroupOrProfile_Refused**: a group's choice (in other letter case)
  is stored, written to the file, followed by the card's Launch label and tooltip (with a change notification), and
  Inherit takes it away; an unknown group or profile is refused (and the group's picker still lists Inherit and then
  only the profiles). Cover `AgentControl-MainWindowViewModel-GroupDefaultProfile`.
- **MainWindowViewModel_GetGroupLaunchProfileChoices_GroupInsideGroupWithDefault_InheritNamesTheOuterProfile**: for a
  group inside a group that chose Review, the choices are "Inherit (now: Review)", Review and Quick fix with Inherit
  current; after the inner group chooses Quick fix, Inherit still names Review and Quick fix is the current choice.
  Covers `AgentControl-MainWindowViewModel-GroupDefaultProfileChoices`.
- **MainWindowViewModel_SetGroupLaunchProfile_UnchangedChoice_NothingSaved**: choosing the profile a group already has
  (in other letter case) and Inherit for a group with no choice return `true`, write no settings and notify no card.
  Covers `AgentControl-MainWindowViewModel-GroupDefaultProfile`.
- **MainWindowViewModel_GetGroupLaunchProfileTooltip_SelectionSize_SaysOnlyThisGroupChanges**: a theory over a
  selection of none, one and three groups: only the last tooltip says that only this group changes and that the other
  two selected groups keep their own choice. Covers `AgentControl-MainWindowViewModel-GroupDefaultProfileChoices`.
- **MainWindowViewModel_ApplySettingsAsync_DefaultChanged_CardsAreToldAtOnce**: a Settings save that makes another
  profile the default notifies every card of the new Launch label and tooltip while the save is adopted, before the
  refresh it starts has been assigned. Covers `AgentControl-MainWindowViewModel-LaunchProfileDefaultsKept`.
- **MainWindowViewModel_RenameAndRemoveGroup_GroupWithDefault_DefaultFollowsTheGroup** and
  **MainWindowViewModel_ApplySettingsAsync_KeepsDefaultsAndForgetsRemovedProfile**: the default moves with a rename and
  goes with the group; a Settings save that keeps one profile and removes another keeps the group default and forgets
  the repo default of the removed profile, in memory and in the file. Cover
  `AgentControl-MainWindowViewModel-LaunchProfileDefaultsKept`.
- **MainWindowViewModel_MoveGroupInto_GroupWithDefault_CardsFollowTheInheritedProfile** and
  **MainWindowViewModel_MoveGroupIntoNewGroup_CardsAreToldTheLaunchProfileMayHaveChanged**: moving a group into a group
  that chose a profile changes its card's Launch label and tooltip at once (with change notifications), moving it back
  to the top level restores them, and wrapping a group in a new group notifies its cards. Cover
  `AgentControl-MainWindowViewModel-GroupDefaultProfile`.
- **MainWindowViewModel_ApplySettingsAsync_SaveFails_RepoDefaultsUntouched** and
  **MainWindowViewModel_WithOrganizingFrom_RemovedProfile_OrganizingLeftUntouched**: a failed Settings save that removed
  a repo's profile leaves the repo's default, in the card and the live settings, and the profiles as they were; building
  the settings a save writes repairs copies of the repos and leaves the settings they came from untouched. Cover
  `AgentControl-MainWindowViewModel-LaunchProfileDefaultsKept`.
