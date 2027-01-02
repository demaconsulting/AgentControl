### RepoCardViewModel

#### Verification Approach

`RepoCardViewModel` is verified with unit tests defined in `RepoCardViewModelTests.cs`, for NuGet server sources,
`RepoCardServerSourceTests.cs`, for the signature indicator, `RepoCardSignatureTests.cs`, for the card color and group
chip, `RepoCardColorTests.cs` (and, for moving into groups, `RepoGroupingTests.cs`), for the Git source (the Git icon
and tooltip, the refresh that lists tags again, Change package and the git version problem)
`RepoCardGitAwarenessTests.cs`, for the Git source's registry options `RepoCardGitSourceTests.cs`, for applying a
package to a repo whose agent folders are tracked by git `RepoCardCommittedFilesTests.cs`, for the verification of a
repo's agent files before a launch (the keep-or-update and launch-anyway-or-cancel questions, the silent install, the
check without package access and the launch command's answer to each) `RepoCardLaunchVerificationTests.cs` and, for the
repo picture, `RepoCardImageTests.cs`, and for switching branches `RepoCardSwitchBranchTests.cs` (a stub git for the
commands, the refusal and the guard against blocking calls; a real clone, built by `GitRepositoryFixture`, for what only
git can show - the pin file following the branch, a switch that git refuses because an edit would be overwritten, a
detached HEAD), for the badges `RepoCardBadgeTests.cs` (a stub git, with the background reads held at a
`GatedBackgroundWorkRunner` the test opens), for Clean `RepoCardCleanTests.cs` (a stub git answering `clean -n` and
`clean -f` with canned text, with the background work held at a gate), for the upgrade check a skipped card is owed
`RepoCardOwedUpgradeCheckTests.cs` (operations run through the card's runner with the skip recorded from inside them,
and an in-memory feed), and for the fast-forward-only pull of a group's Pull all `RepoCardPullFastForwardTests.cs` (real
clones of a local bare remote). Every other test substitutes a stub
script for the git executable (via `GitStub`, mirroring `GitClientTests`) and uses real temporary directories/zip
fixtures for package-source and pin-file checks, so these tests never depend on a real git installation, a real
repository, or a real package source. The exceptions are `RepoCardPullFastForwardTests.cs`, which runs against real
clones of a local bare remote built by `GitRepositoryFixture.CreateOrSkip` (skipped where git is not installed and
failed when the environment variable `CI` is set), so that what a fast-forward, a diverged history or a missing upstream
does to the repo is observed rather than assumed, the real clones of `RepoCardSwitchBranchTests.cs` named above, and
`RepoCardCommittedFilesTests.cs`, which builds a real temporary git repository (`GitRepositoryFixture`; skipped where
git is not installed and failed when the environment variable `CI` is set), so that what git tracks before and after is
observed rather than assumed, and serves its packages from an in-memory source that counts how often a package is
acquired, so "before anything is downloaded" is checked directly; the question to the user is answered by a handler
subscribed to the card's event. `RepoCardLaunchVerificationTests.cs` works the same way: it builds real repo trees from
real zip, NuGet-folder and (where git is available, via `GitRepositoryFixture.CreateOrSkip`) Git packages, applies the
package through the card so the pin records its real identity, then damages the tree (deletes half the files, changes a
byte, adds a file, makes a managed folder a junction or symbolic link) and calls the launch check with a handler that
answers the `AgentFilesChoiceRequest` and a source-registry factory that counts, or throws on, any package access. The
tests that must control exactly when a package source answers (stale and retired upgrade checks, the busy guard) give
the card an in-memory source whose answer a test releases, or that signals when it is read and then never answers, so no
timing assumption is needed. The background cheap refresh and the background working-tree check are verified the same
way: the card is given a `GatedBackgroundWorkRunner` (a test helper of the `LauncherUI` tests) through its
`backgroundWork` constructor parameter, which holds the read until the test releases it, so a test asserts the state
while the read is outstanding and after it ran, and whether a superseded or retired read applies anything. One test
gives the card an owner callback that accepts the first change and refuses the rest; the other tests build cards without
an owner. The server-source tests start the in-process `MockNuGetFeed` (Kestrel, plain HTTP on a fresh loopback port,
optionally requiring a Basic sign-in) and a `FakeCredentialPrompt`, with the NuGet HTTP cache isolated per test process
(`HttpCacheIsolation`). Apart from the picture tests (`RepoCardImageTests.cs`), which show a card in a headless Avalonia
window (using the `RepoImageLocator` unit with small generated PNG files or an injected decoder, and checking that
replaced, cleared and overtaken bitmaps are disposed), no Avalonia `Window` is constructed; only the view-model class
itself is under test. The `RepoImageLocator` unit has its own verification document.

#### Test Environment

N/A - standard test environment; `RealProcess` collection applies (git-stub subprocess
invocations are not parallelized with other tests using real process launches). No test
starts an agent-tool process: every card the launch tests build is given a recording
`FakeAgentToolProcessStarter` and a deterministic `ShellDetector` (shared helpers of the test
classes do this by construction), so launching never opens a shell on the machine the tests run
on, and the tests that reach no launch assert that the starter was not called.

#### Acceptance Criteria

- All unit tests pass with zero failures.
- A switch of the repo to another branch is made on a worker thread, tells the user it was made and then shows the new
  branch and the pin of the new branch on the card; a switch that git refuses shows git's reason (with the sentence that
  nothing was changed) on the card and in a message, marks the card as failed and leaves the branch and the user's
  changes as they were; nothing is ever forced.
- Display fields, badges, and gating conditions reflect the correct underlying pin/git/source
  state for every tested input.
- Launch is never blocked by the outcome of the pre-launch check of the agent files, except that the user can cancel
  the launch when agent files that were needed could not be installed; with nobody to ask, the launch always proceeds.
- Before a launch the files in the managed folders are compared with the pin's recorded identity and nothing is read
  from a package source when they match; a repo with no agent files is repaired silently; files that differ (a missing,
  changed or extra file, or an unreadable one) raise a keep-or-update question that defaults to keeping them and is
  asked again on every launch; a pin that records no identity keeps the folder-presence check.
- The committed-agent-files result is read from git once for an unchanged HEAD hash (proved by the stub's invocation
  log), and a second operation requested while one is really running is refused by the busy guard and accepted again
  after the first ended.
- Upgrade and select-package flows never mutate the pin when their preconditions are not met.
- Remove requests never mutate state on their own.
- The AGENTS.md template offer fires only when the repo genuinely has no AGENTS.md and the
  package genuinely has a template to offer, never re-fires after a decline is persisted, and
  never fires when the pre-launch check found nothing to install or update (the files matched the pin, or a pin
  without an identity found all four managed folders present).
- A repo's pin names no package source, so every package-source operation resolves against the sources the user has
  configured: the pin records only the package, the version and the files identity (never a source) and keeps its
  other fields; the source that supplies the package is remembered on the card (in the user's own settings) and never
  in the pin; no source is used whose files are not verified; a pin from a newer schema stops an apply before the
  repo is touched.
- The first configured source, in Settings order, that offers the pinned package and version and delivers files with
  the identical files identity supplies the package, for the card and for the restore at launch (the source that last
  supplied it is tried first), without the pin being written; the chip then names that source and its tooltip names it
  (with no "pinned source" wording), and no source problem is shown; a source with other files is never accepted and
  is refused as republished ("now contains different files"), never replaced; a pin with no files identity (also one
  migrated from schema 3) uses the source that last supplied it, then the source an older pin file named, then the
  first source that offers it, and is never refused; when no configured source offers the pinned version (or none is
  configured) the problem says so. This works across kinds of source (a pin made from NuGet served by a zip source, a
  pin made from a zip served by a Git source). The upgrade check considers every configured source that offers the
  package, the newest version wins and a tie keeps Settings order, a newer version stays offered next to a source
  problem, and an Upgrade or Change package records no source in the pin and remembers the source it used on the card.
- The pin records the files identity of the package that was applied; an Upgrade, or the restore or update of agent
  files before launch, that finds the pinned version delivering files that differ from the recorded identity applies
  nothing and leaves the pin unchanged (and says that Change package... accepts the change), Change package... or
  Select Package of that version asks first and applies it, recording the new
  identity, only after the user confirmed, a pin or a source without an identity is never treated as changed, and the
  launch-time restore or update never writes the pin.
- A package applied to a repo whose managed agent folders are tracked by git (checked with git at that moment, not
  from the badge) is preceded by a question that names the repo, the tracked folders and the package and is asked
  before any package is acquired; declining changes nothing (git, files, `.gitignore`, pin) and says so; agreeing
  stops git tracking exactly the tracked folders (the files stay until the package replaces them), applies the
  package, clears the committed-files badge and tells the user to commit; a failure to untrack stops before any file
  is replaced; with nobody to ask nothing changes; a repo with no tracked agent files, or one git cannot be asked
  about, is applied as always without a question.
- A card whose package a Git source supplies shows the Git icon and the alias and names the tag in its chip tooltip
  (never a commit), a refresh the user starts reads every source again (NuGet, zip folder and Git) so a newly published
  version or pushed tag is offered, and the
  card says when the installed git is too old without suggesting a sign-in; a pinned repo can execute Select Package as
  Change package.
- A NuGet folder source can be selected from, upgraded from, and applied to a repo.
- A background upgrade check never opens the sign-in dialog and explains on the card what to do; a check the
  user starts may ask once, and the credential is then remembered for the session.
- The signature shield and its tooltip appear only for a NuGet source that supplies the package and requires signed
  packages, and follow a change of that requirement.
- A repo moves into, between and out of groups under the group-name rules, an unknown stored color reads as
  the automatic color, and a chosen color never changes the card's status.
- A card without a color of its own takes its group's color (also as a favorite), its own color wins, and the palette
  heading names the color in effect.
- A change to the favorite status, group, card color or launch time is applied only after the owner saved it, and a
  refusal leaves the card as it was.
- An upgrade check that was overtaken by a changed pin or a missing repo publishes nothing and leaves no "checking"
  or "check failed" behind; an invalid source configuration is a problem, never "up to date".
- A retired card cancels what it runs, reports nothing and checks nothing; every picture a card replaces, clears,
  never shows or drops when retired is disposed, and the picture it shows is intact.
- The background cheap refresh and the background working-tree check return while their read is held, keep the
  previous state (a card never checked stays "not checked yet", never dirty) until the read has run, then apply it,
  and apply nothing when a newer refresh started or the card was retired meanwhile.
- The disk, hashing and process work of a launch, an upgrade and the AGENTS.md answer runs on the card's
  background-work runner: while that work is held at a gate nothing is applied (no process started, the pin on disk
  unchanged, no release notes, no `AGENTS.md`, no recorded decline) and the calling thread made no blocking call;
  once released the action completes.

- The card's badge state: none for a new card, busy while a read or an operation is held, an error with the full
  redacted text after a failure, a skip with its reason that is not an error, both cleared by the next operation.
- Clean on a card: a command that is available only when the state was read and the card is idle, a dry run through the
  queue that lists, says nothing to clean or fails to an error badge without a dialog, and a clean that shows the busy
  badge, refreshes the card and shows git's reason on failure.
- The card's fast-forward pull: a pulled repo shows no badge, a dirty repo a skipped badge, a failed fetch an error
  badge, a busy card is skipped without git, a pull that has not started is canceled without an error.
- The card's part of a group's Refresh: the repo read goes through the queue at user-action priority with the busy
  badge "Refreshing...", cards of one round read a source once between them, a busy card is skipped without reading,
  git that does not answer in time is a failure with an error badge, and a refresh canceled before its read ran is
  canceled without an error and reads no source.
- The card's read for a group's Switch branch dialog: the branches, the current branch and a dirty working tree are
  reported through the queue; a fetch first lists a branch pushed meanwhile, a failed fetch is reported with the
  branches still read, and a read given up while it waits starts no git.
- The card's part of a group's Switch branch: a remote-only branch is switched to with tracking and the card follows the
  new pin, a local branch is switched to, a repo on the branch is left as it is, uncommitted changes, a missing branch
  and a branch on several remotes are skipped with the reason and nothing created, a refusal by git is an error badge
  without a message and with any credential in git's words removed (on the badge and in the log), a busy card is
  skipped without git, and a switch canceled before git was asked to switch - while it waited or while its live read
  ran - is canceled without an error and switches nothing.

#### Test Scenarios

**RepoCardViewModel_CheapRefreshInBackground_AppliesWhenReadAndOnlyIfStillNewest**: With the read held at the gate,
the background cheap refresh of a pinned repo has not completed and the card still shows no pin; once released the
pin's package and version and the branch are applied
(`RepoCardViewModel_RefreshCheapInBackgroundAsync_ReadHeld_ReturnsAndAppliesWhenReleased`). A background refresh held
while a newer synchronous refresh reads version 2 and the pin then changes to version 3 leaves version 2 shown when
the older read finally runs (`RepoCardViewModel_RefreshCheapInBackgroundAsync_NewerRefreshStarted_OlderResultDropped`).
A card retired while its background read is held applies nothing
(`RepoCardViewModel_RefreshCheapInBackgroundAsync_Retired_AppliesNothing`). A card never read, whose earlier background
reads are held in a one-slot queue (the cheap read running, the working-tree read waiting), gets a Refresh that queues
its cheap read behind the running one and joins the waiting working-tree read; the Refresh is canceled before anything
ran, then the earlier reads are released: they are still applied, so the card has its repo state, is no longer
`Refreshing`, shows the branch `main`, has its Git status checked, and is neither refreshing nor busy
(`RepoCardViewModel_RefreshAsync_CanceledWhileEarlierReadPending_EarlierReadStillApplied`; without apply-time
numbering the canceled request voided the earlier reads and the card stayed `Refreshing`). These cover
`AgentControl-RepoCardViewModel-CheapRefreshInBackground`.

**RepoCardViewModel_GitStatusInBackground_NotCheckedUntilGitAnswers**: With `git status` held at the gate on a clean
working tree, the background check has not completed and the card is not checked, not dirty and cannot pull; once
released it is checked, can pull and is not dirty
(`RepoCardViewModel_RefreshDirtyStatusInBackgroundAsync_StatusHeld_StaysNotYetCheckedUntilDone`). A card retired while
its check is held applies nothing - still not checked and cannot pull
(`RepoCardViewModel_RefreshDirtyStatusInBackgroundAsync_Retired_AppliesNothing`). These cover
`AgentControl-RepoCardViewModel-GitStatusInBackground`.

**RepoCardViewModel_RefreshingState_WhileReadsWaitOrRun**: A card's cheap facts and working tree are refreshed at
user-action priority with the reads held at the gate; the card says it is refreshing and has applied nothing (no
branch, not checked); once released both answers are applied, the card no longer says it is refreshing, and the change
was announced exactly twice - on, then off
(`RepoCardViewModel_RefreshRepoStateAsync_WhileQueued_ShowsRefreshingAndClearsAfter`). A new card over a repo with no
pin and committed agent files (stub git), not read yet, reports `Refreshing` (text "Refreshing", a tooltip starting
"Refreshing:"), a dimmed branch chip reading `...` with the tooltip "Reading the current Git branch...", no "No agent
package" chip, no committed-files warning, not dirty and not missing; after its state is read it reports `NoPackage`,
the branch `main` and its tooltip, the "No agent package" chip and the committed-files warning
(`RepoCardViewModel_Status_BeforeFirstRead_IsRefreshing`). A card whose canceled Refresh overlapped its earlier
pending reads still leaves `Refreshing` once those reads land
(`RepoCardViewModel_RefreshAsync_CanceledWhileEarlierReadPending_EarlierReadStillApplied`). These cover
`AgentControl-RepoCardViewModel-RefreshingState`.

**RepoCardViewModel_PromoteAndAwait_ActionsActOnFreshState**: Three cards share a one-slot queue (released one read
at a time); the launched card's start-up read waits behind two others; Launch makes it busy with nothing launched, and
once the running read is released the next one the queue starts is the launched card's: the launch completes before
the read that waited earlier, sees the committed agent files (no restore, no error) and launches
(`RepoCardViewModel_Launch_WhileStateQueued_PromotesAndUsesFreshCommittedFilesState`). A card over a missing folder,
never read, reads its state on Launch and launches nothing, saying the folder could not be found
(`RepoCardViewModel_Launch_FreshStateShowsMissing_DoesNotLaunchAndSays`). A card that saw a clean tree has a new
working-tree check held when the tree turned dirty; Pull waits busy, and once released the dirty answer stops it with
"Pull is not available: ..." (`RepoCardViewModel_Pull_WhileStatusQueued_WaitsAndRechecksCanPull`). A card offering an
upgrade from 1.0.0 has a re-read held after the pin changed to 2.0.0; Upgrade waits busy, and once released nothing is
extracted and the card says the pinned package changed
(`RepoCardViewModel_Upgrade_WhileStateQueued_WaitsForState`). Applying a selected package to a card never read waits
busy for the card's own read with nothing applied, then applies it
(`RepoCardViewModel_ApplySelectedPackage_WhileStateQueued_WaitsForState`). These cover
`AgentControl-RepoCardViewModel-PromoteAndAwait`.

**RepoCardViewModel_RefreshQueuedAtUserAction_AheadJoinedAndOffTheCallersThread**: With a one-slot queue held by one
card's read and another card's background read waiting, Refresh on a third card makes it busy and refreshing, and the
next read the queue starts is the refreshed card's (it completes while the earlier background read is still held);
once all run the card has its branch and working tree and is no longer refreshing
(`RepoCardViewModel_Refresh_EnqueuedAtUserActionAndShowsRefreshing`). Refresh started on a thread guarded by
`BlockingCallGuard` records no blocking call, and the state is read in the background
(`RepoCardViewModel_Refresh_SynchronousPart_MakesNoGitCallOnGuardedThread`). A Refresh while the card's background read
waits joins it: three reads ran in all (the other card's, the card's state once, its working tree)
(`RepoCardViewModel_Refresh_WhileAlreadyQueued_CoalescesIntoOneRead`). These cover
`AgentControl-RepoCardViewModel-RefreshQueuedAtUserAction`.

**RepoCardViewModel_PostPullRefreshQueued_AheadOfBackgroundReads**: With a one-slot queue held by one card's read and
another card's background read waiting, a clean card pulls; releasing the queue's next reads one at a time, the pull
and its refresh finish while the earlier background read is still held ("Pull succeeded.", working tree checked, no
longer refreshing) (`RepoCardViewModel_Pull_AfterPull_RefreshEnqueuedAtUserAction`). After a package apply took the
tracked agent folders out of git's index, the card's re-read of git is held in the queue while the card is still busy
and refreshing, with the committed-files warning still shown; once released the warning is gone and the working tree
is checked (`RepoCardViewModel_ApplyPackage_UntrackedFolders_RefreshesThroughQueue`). These cover
`AgentControl-RepoCardViewModel-PostPullRefreshQueued`.

**RepoCardViewModel_GitTimeoutShown_MessageUntilGitAnswers**: A card with a one-second git limit refreshes a repo whose
stub git hangs on `rev-parse HEAD`; its status message says that git did not answer within 1 seconds and was stopped and
to use Refresh to try again, and no branch is shown; after the git executable is changed to one that answers and the
card is refreshed again, the message is gone and the branch is shown
(`RepoCardViewModel_RefreshRepoStateAsync_GitTimesOut_ShowsGitProblemOnCard`). A card whose stub git hangs on its
working-tree check shows the message; a later read of its branch that git answers shows the branch and leaves the
message, the error badge and the unknown Git state in place; once the working tree is checked again with a git that
answers, the message and the badge are gone
(`RepoCardViewModel_RefreshRepoStateAsync_WorkingTreeTimesOutThenBranchAnswers_KeepsGitProblemUntilWorkingTreeAnswers`).
When the working-tree check and then the cheap facts both time out, the badge shows the cheap facts' timeout; once the
cheap facts answer, the badge and the message show the working tree's timeout, and a repeated answer raises no badge
change
(`RepoCardViewModel_ShowGitProblem_WorkingTreeThenCheapFactsTimeOutThenCheapFactsAnswer_ShowsWorkingTreeProblem`). In
the reverse order, once the working tree answers, the badge and the message show the cheap facts' timeout
(`RepoCardViewModel_ShowGitProblem_CheapFactsThenWorkingTreeTimeOutThenWorkingTreeAnswers_ShowsCheapFactsProblem`).
These cover `AgentControl-RepoCardViewModel-GitTimeoutShown`.

**RepoCardViewModel_DisplayInfo_ExposesFolderNameAndPackageChip**: The card's display name
resolves to the repo's leaf folder name, a `Refresh` after a pin file is written populates the
pinned package name/version fields, and the package chip text and tooltip name the package, its
version and the source - with the source kind's icon for a zip folder, a NuGet folder and a NuGet server
(the server's icon differs from the other two, and the source's alias is shown as text beside it), the source being the
configured source known to supply the package (the card's remembered supplier); when none is known, the chip names no
source and shows no icon or alias. A repo with no pin
shows only the "no agent package" chip, and a missing repo shows neither package chip. This
scenario is tested by
`RepoCardViewModel_RepoName_ReturnsLeafFolderName`,
`RepoCardViewModel_Refresh_PinFileExists_PopulatesPinnedFields`,
`RepoCardViewModel_PackageChip_SuppliedByZipSource_ShowsNameVersionAndSourceInTooltip`,
`RepoCardViewModel_PackageChip_SuppliedByNuGetFolderSource_ShowsNuGetFolderIconAndKind`,
`RepoCardViewModel_PinnedToServerSource_ChipShowsAliasAndServerIcon`,
`RepoCardViewModel_PackageChip_NoSupplyingSource_HidesSourceAndNamesNone`,
`RepoCardViewModel_NoPackageChip_NeverPinnedRepo_ShowsNoPackageChipOnly`, and
`RepoCardViewModel_Chips_MissingRepo_ShowNeitherPackageChip`, covering
`AgentControl-RepoCardViewModel-DisplayInfo`.

**RepoCardViewModel_UpgradeBadge_ReflectsSourceComparisonOnly**: The upgrade chip is shown
only when a newer version exists at a configured source, and not when the repo is already on the
latest version or when no source is configured; when shown it states the target version and its
tooltip both versions. This scenario is
tested by `RepoCardViewModel_Refresh_NewerVersionAtSource_SetsUpgradeAvailableTrue`,
`RepoCardViewModel_Refresh_AlreadyOnLatestVersion_SetsUpgradeAvailableFalse`,
`RepoCardViewModel_Refresh_NoPackageSourceConfigured_SetsUpgradeAvailableFalse`, and
`RepoCardViewModel_UpgradeChip_NewerVersionAtSource_ShowsTargetVersionAndTooltipWithBothVersions`,
covering `AgentControl-RepoCardViewModel-UpgradeBadge`.

**RepoCardViewModel_LaunchLabel_NamesToolOrFallsBack**: The Launch label names the agent tool
of the launch profile when it has a short display name, falls back to "Launch" for an unknown or long
name, and follows a change of the profile's tool after a cheap refresh. This scenario is tested
by `RepoCardViewModel_LaunchButtonText_ConfiguredTool_NamesToolOrFallsBack` and
`RepoCardViewModel_LaunchButtonText_AgentToolChanged_UpdatesAfterRefreshCheap`, covering
`AgentControl-RepoCardViewModel-LaunchLabel`.

**RepoCardViewModel_ResponsiveOperations_ReadAndApplyDoNotBlockTheCaller**: Applying a package against a
source that never answers returns control to the caller while the source is still being read, and an upgrade
check against a slow source does not block the caller either and shows a "checking" state. This scenario is
tested by `RepoCardViewModel_RefreshUpgradeStatusAsync_SourceSlow_DoesNotBlockAndShowsChecking` and
`RepoCardViewModel_ApplySelectedPackageAsync_SourceSlow_ReturnsToCallerBeforeSourceAnswers`, covering
`AgentControl-RepoCardViewModel-ResponsiveOperations`. Pull is routed through the same busy-operation wrapper
but is not exercised against a slow git process, so it is not claimed by this requirement.

**RepoCardViewModel_OperationBusyState_ReportsBusyAndDisablesOtherActions**: While a package apply is waiting
on a slow source the card is busy, shows the "Applying agent package..." message, and the Launch, Refresh and
Select Package commands cannot execute; when the operation ends the card is idle and the actions are available
again. This scenario is tested by
`RepoCardViewModel_ApplySelectedPackageAsync_Running_ReportsBusyAndDisablesOtherActions`, covering
`AgentControl-RepoCardViewModel-OperationBusyState`.

**RepoCardViewModel_OneOperationAtATime_SecondRequestIsIgnored**: A package source signals when it is being read
and then never answers. A second apply requested while the first is really reading the source returns at once,
does not read the source again (the source's call count stays at one) and leaves the first operation running and
the card busy; once the first has been canceled and has ended, a new apply is accepted (the source is read a
second time), which proves it was the busy guard, not some other cause, that refused the second request. This
scenario is tested by `RepoCardViewModel_ApplySelectedPackageAsync_SecondCallWhileRunning_IsIgnored`, covering
`AgentControl-RepoCardViewModel-OneOperationAtATime`.

**RepoCardViewModel_CancelOperation_NoErrorAndPinUnchanged**: Canceling a running package apply ends it with
the "canceled" status, raises no `ErrorOccurred` and leaves the repo unpinned, and canceling an upgrade check
throws the cancellation and keeps the previous upgrade state. This scenario is tested by
`RepoCardViewModel_ApplySelectedPackageAsync_CancelledWhileRunning_ReportsNoErrorAndKeepsPinUnchanged` and
`RepoCardViewModel_RefreshUpgradeStatusAsync_Cancelled_ThrowsAndKeepsPreviousState`, covering
`AgentControl-RepoCardViewModel-CancelOperation`. The combined
`RepoCardViewModel_ApplySelectedPackageAsync_Running_IsBusyIgnoresSecondCallAndCancelLeavesPinUnchanged`
test asserts the busy, repeat and cancel outcomes together and remains as supporting evidence for the three
requirements above.

**RepoCardViewModel_SupersededUpgradeCheck_OlderResultIsDiscarded**: When a newer upgrade check starts while an
older one is still waiting, the older check's late answer does not overwrite the newer result. This scenario is
tested by `RepoCardViewModel_RefreshUpgradeStatusAsync_NewerCheckStarted_OlderResultIsDiscarded`, covering
`AgentControl-RepoCardViewModel-SupersededUpgradeCheck`.

**RepoCardViewModel_PullGating_CleanTreeEnablesDirtyOrFailureDisables**: A clean working tree
sets `CanPull` true, a dirty working tree sets it false, and a git status failure also sets it
false without throwing. This scenario is tested by
`RepoCardViewModel_Refresh_CleanWorkingTree_SetsCanPullTrue`,
`RepoCardViewModel_Refresh_DirtyWorkingTree_SetsCanPullFalse`, and
`RepoCardViewModel_Refresh_GitStatusFails_SetsCanPullFalseWithoutThrowing`, covering
`AgentControl-RepoCardViewModel-PullGating`.

**RepoCardViewModel_PullDisabledExplanation_DirtyAndMissingExposeReasonNotJustHiding**:
`IsWorkingTreeDirty` is false for a clean tree, a missing repo, a git-status failure, and a
card whose git status has not yet been checked, and true only for a confirmed dirty tree;
`PullTooltip` explains the specific reason (missing-folder, not-yet-checked,
status-undeterminable, or uncommitted-changes text) rather than Pull simply disappearing with
no explanation, and neither a status-check failure nor a not-yet-checked card is misreported
as a confirmed dirty working tree. A repo that temporarily disappears and then reappears gets
its cached Git status invalidated while missing, correctly reporting "not yet checked" rather
than the stale pre-disappearance result until an explicit fresh check (`RefreshDirtyStatus`)
actually runs. This scenario is tested by
`RepoCardViewModel_BeforeFirstGitStatusCheck_DoesNotReportDirty`,
`RepoCardViewModel_Refresh_CleanWorkingTree_SetsCanPullTrue`,
`RepoCardViewModel_Refresh_DirtyWorkingTree_SetsCanPullFalse`,
`RepoCardViewModel_Refresh_GitStatusFails_SetsCanPullFalseWithoutThrowing`,
`RepoCardViewModel_RefreshCheap_RepoPathDoesNotExist_SetsIsMissingAndSuppressesOtherState`, and
`RepoCardViewModel_RepoReappearsAfterBeingMissing_InvalidatesStaleGitStatusInsteadOfReportingIt`,
covering `AgentControl-RepoCardViewModel-PullDisabledExplanation`.

**RepoCardViewModel_Pull_ReportsSuccessOrFailureViaStatusMessage**: `PullCommand` is executed
against a stub reporting success (status message updated) and a stub reporting failure (a
failure status message is set instead). Against a real git clone, a pull that brings in a changed pin file and newly
committed agent files leaves the card showing the new pinned version and the committed-files badge, a clean working
tree and the branch, with the "Pull succeeded." message and an unset failure flag intact; a pull that brings in an
unreadable pin file clears the stale pin and reports both the pull's success and the pin problem; a pull that is
refused after a merge stopped on a conflict still refreshes the card (the conflicted pin file is no longer read and
the working tree is dirty) and reports "Pull failed"; a pull that moves the pin to a version that a newer one at the
source supersedes makes the card offer the upgrade; and a pull that has completed keeps its "Pull succeeded." message
when the refresh that follows is canceled while the source is read - by the caller's token (the working-tree status
is still read) or by the card being retired (nothing more is checked). This scenario is
tested by `RepoCardViewModel_PullCommand_SuccessfulPull_UpdatesStatusMessage`,
`RepoCardViewModel_PullCommand_FailedPull_SetsFailureStatusMessage`,
`RepoCardViewModel_PullCommand_PullChangesPinFile_RefreshesCardAndKeepsSuccessMessage`,
`RepoCardViewModel_PullCommand_PullBringsUnreadablePinFile_KeepsPullOutcomeAndReportsPin`,
`RepoCardViewModel_PullCommand_FailedPullThatChangedTheRepo_RefreshesCardAndReportsFailure`,
`RepoCardViewModel_PullCommand_PullChangesPin_RefreshesUpgradeAvailability`,
`RepoCardViewModel_PullCommand_CancelledDuringUpgradeCheck_KeepsPullOutcomeAndChecksWorkingTree`, and
`RepoCardViewModel_PullCommand_CardRetiredDuringUpgradeCheck_KeepsPullOutcomeAndChecksNothingMore`, covering
`AgentControl-RepoCardViewModel-Pull`. The real-git tests are skipped on a machine without git (and fail when the
`CI` environment variable is set), as for the other real-git tests.

**RepoCardViewModel_SwitchBranch_RequestsDialogThenSwitchesAndRefreshes**: `SwitchBranchCommand` is not executable
before the card's state has been read, for a missing folder or while the card runs another operation, and is executable
otherwise; executing it only raises `SwitchBranchRequested`. `SwitchBranchAsync` against a stub git runs
`git switch --track -- origin/feature/x` for a remote branch, sets the status `Switched to branch 'feature/x'.`, leaves
the card idle and not failed, and, started from a guarded thread, makes no blocking call there while the card is busy
(git runs on a worker). Against a real clone whose `main` pins 1.0.0 and whose remote `feature` branch pins 2.0.0,
switching to `origin/feature` makes the card show the branch `feature` and the pin 2.0.0 with the switch's status
message and an unset failure flag, switching back shows `main` and 1.0.0, and a switch from a detached HEAD onto `main`
works. In a real clone with an edited `notes.md` that both branches share, the card shows the working tree as dirty
before and after a switch to the other branch, the edit is intact and the pull stays unavailable. This scenario is
tested by `RepoCardViewModel_SwitchBranchCommand_RepoMissingOrBusy_CannotExecute`,
`RepoCardViewModel_SwitchBranchCommand_Executes_RaisesRequestForTheDialog`,
`RepoCardViewModel_SwitchBranchAsync_Success_RunsSwitchAndSetsStatusMessage`,
`RepoCardViewModel_SwitchBranchAsync_RealRepoWithOtherPin_PinChipFollowsTheNewBranch`,
`RepoCardViewModel_SwitchBranchAsync_DetachedHead_ShowsDetachedAndSwitchesToBranch`,
`RepoCardViewModel_SwitchBranchAsync_RealRepo_UnrelatedDirtyFile_StaysDirtyAfterSwitch`,
`RepoCardViewModel_SwitchBranchAsync_RunsGitOffTheUiThread` and
`RepoCardViewModel_CreateSwitchBranchViewModel_ListsTheBranchesGitReports`, covering
`AgentControl-RepoCardViewModel-SwitchBranchRequest`, `AgentControl-RepoCardViewModel-SwitchBranchFollowsPin` and
`AgentControl-RepoCardViewModel-SwitchBranchInBackground` (and the basic path of
`AgentControl-RepoCardViewModel-SwitchBranch`).

**RepoCardViewModel_SwitchBranch_OutcomesThatSurviveTheRefresh**: With a stub git whose `switch` takes two seconds: when
the caller's token is canceled while git switches (the switch itself is not interrupted), the status stays `Switched to
branch 'other'.` (never "The operation was canceled."), the card is not marked failed, and git was asked for the branch
(`rev-parse --abbrev-ref`) and the working tree (`status`) after the switch; when the card is retired while git
switches, the same status is reported and git is asked nothing after the switch; a second switch asked for while the
first runs is not started (git saw one `switch`) and the card's status says *Another operation is running on this card;
switching to 'third' was not started.* until the first ends. Against a real clone whose card reads are held at a gate
after the first read, the switch to `origin/feature` is made first (its git job alone passes the gate), its own refresh
and a background read queued beside it are then held, and once the gate opens the card shows the branch `feature`, the
pin 2.0.0 and the switch's status, idle and not failed. A background read that read `main` before the switch was made,
with its answer held until the switch's own refresh was applied, is dropped when it lands: the card shows `feature`
before and after it. This scenario is tested by
`RepoCardViewModel_SwitchBranchAsync_RefreshCanceledAfterSwitch_KeepsSwitchedMessageAndReadsBranch`,
`RepoCardViewModel_SwitchBranchAsync_CardRetiredDuringSwitch_ReadsNothingAndReportsOutcome`,
`RepoCardViewModel_SwitchBranchAsync_CardBusy_DropsTheSwitchWithAMessage`,
`RepoCardViewModel_SwitchBranchAsync_OverlappingQueuedReads_EndsWithTheNewBranch` and
`RepoCardViewModel_SwitchBranchAsync_ReadOfTheOldBranchLandsLate_IsDropped`, covering
`AgentControl-RepoCardViewModel-SwitchBranch`.

**RepoCardViewModel_SwitchBranchGitCannotBeStarted_ReportsErrorWithoutThrowing**: A git executable that does not exist
makes `SwitchBranchAsync` raise one `ErrorOccurred` that starts `Failed to switch branch:`, mark the card's last action
as failed, leave the card idle and throw nothing. This scenario is tested by
`RepoCardViewModel_SwitchBranchAsync_GitCannotBeStarted_ReportsErrorWithoutThrowing`, covering
`AgentControl-RepoCardViewModel-SwitchBranchGitCannotBeStarted`.

**RepoCardViewModel_SwitchBranchTimeoutRefreshes_ResultIsUnknown**: With a stub git whose `switch` hangs and a
one-second switch limit, the switch is stopped, git is then asked for the branch (`rev-parse --abbrev-ref`) and the
working tree (`status`), and the card's status message and the single `ErrorOccurred` text both read *Switching to
'other' did not finish within 1 second and was stopped; the result is unknown. The card shows what is on disk now.*; the
card is marked as failed and idle. This scenario is tested by
`RepoCardViewModel_SwitchBranchAsync_TimesOut_RefreshesAndSaysResultIsUnknown`, covering
`AgentControl-RepoCardViewModel-SwitchBranchTimeoutRefreshes`.

**RepoCardViewModel_SwitchBranchRefused_ShowsGitReasonAndChangesNothing**: A stub git that refuses the switch with
"Your local changes ... would be overwritten" makes the card's status message `Could not switch to 'other': ...
Nothing was changed.`, carrying git's text including the file name, raises the same text through `ErrorOccurred` once,
marks the card's last action as failed and leaves the card idle. Against a real clone with an edited pin file that the
other branch also changes, the refusal names the file, the card stays on `main` and the edit is intact - for a local
branch and for a remote branch (`origin/feature`, which would have created a tracking branch: no local `feature`
branch exists afterwards). This scenario is
tested by `RepoCardViewModel_SwitchBranchAsync_Refused_ShowsGitsReasonAndMarksTheCardFailed`,
`RepoCardViewModel_SwitchBranchAsync_Blocked_ShowsGitReasonAndKeepsBranch` and
`RepoCardViewModel_SwitchBranchAsync_RemoteBranchBlocked_ShowsGitsReasonAndNothingChanges`, covering
`AgentControl-RepoCardViewModel-SwitchBranchRefused`.

**RepoCardViewModel_Launch_RecordsTimestampOrRaisesErrorWhenUnconfigured**: `LaunchCommand`
succeeds and records the launch timestamp (raising `LaunchRecorded`) when a command is
configured, raises `ErrorOccurred` instead when no agent-tool command is configured, and still
launches when the user cancels the wait for the pre-launch sync. This
scenario is tested by
`RepoCardViewModel_LaunchCommand_Succeeds_RecordsLaunchTimestampAndRaisesLaunchRecorded`,
`RepoCardViewModel_LaunchCommand_NoCommandConfigured_RaisesErrorOccurred`, and
`RepoCardViewModel_LaunchCommand_PreLaunchSyncCancelledByUser_StillLaunches`, covering
`AgentControl-RepoCardViewModel-Launch`. The launches are captured by the fake starter (exactly one request, with the
repo as working directory); the no-command test asserts the starter was not called.

**RepoCardViewModel_Launch_KeepShellOpenSettingGovernsTheShellArguments**: The keep-shell-open setting in force at the
moment of the launch decides the arguments the process starter receives: with PowerShell the `-NoExit` form when on
and the form without `-NoExit` when off, with the Command shell `/K` when on and `/C` when off; a change of the
setting between two launches of the same card is used by the second launch; and a process that cannot be started
(the fake starter throws `InvalidOperationException`) raises `ErrorOccurred` with the reason, starting "Failed to
launch the agent tool", and records no launch. This scenario is tested by
`RepoCardViewModel_LaunchCommand_KeepShellOpenSetting_PassesMatchingArgumentsToStarter`,
`RepoCardViewModel_LaunchCommand_SettingChangedBetweenLaunches_UsesCurrentValue` and
`RepoCardViewModel_LaunchCommand_ProcessStartFails_ReportsErrorAndDoesNotRecordLaunch`, covering
`AgentControl-RepoCardViewModel-KeepShellOpen`.

**RepoCardViewModel_EnsureSyncedBeforeLaunch_SkipsWhenCommittedOrUnpinnedAndNeverBlocksLaunch**: The pre-launch
check stays out of the way: it returns an informational status message (no `ErrorOccurred`) when no pin exists,
skips touching the managed folders entirely when the repo has committed agent files (even when a pin exists and
folders are missing), re-extracts only the pinned version (never a newer one) when it has to install files, and - with
nobody subscribed to ask - reports a pinned version that is no longer available at the source passively and still
returns an outcome that lets the launch proceed. A separate `Launch()`-level scenario confirms the agent-tool
process is still spawned regardless of whether the check found no pin or failed outright. The older-pin
cases (all four folders present with files: launch without re-extracting; a folder missing: silent re-extraction) are
also covered here and in *PinWithoutIdentityKeepsFolderCheck* below. This scenario is tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_NoPin_ReturnsTrueWithInformationalStatusMessage`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_HasCommittedAgentFiles_SkipsSyncEntirelyAndReturnsTrue`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinnedAndFoldersPresent_ReturnsTrueWithoutReExtracting`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinnedButFoldersMissing_ReExtractsPinnedVersionOnly`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinnedVersionMissingFromSource_ReturnsFalse`,
and `RepoCardViewModel_LaunchCommand_SyncFailsOrNoPin_StillLaunches`, covering
`AgentControl-RepoCardViewModel-EnsureSyncedBeforeLaunch`.

**RepoCardViewModel_RestoreWhenNoAgentFiles_InstallsPinnedPackageSilently**: Arrange: a pinned repo (with a recorded
files identity) whose managed folders are (a) all absent, or (b) present but empty. Act: run the launch check with a
handler subscribed to the question. Assert: the pinned package's files are installed, the repo tree equals the
package, no question was raised, no error was reported and the outcome is "restored". This scenario is tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_NoManagedFolders_RestoresSilentlyWithoutPrompt` and
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_EmptyManagedFolders_RestoresSilentlyWithoutPrompt`, covering
`AgentControl-RepoCardViewModel-RestoreWhenNoAgentFiles`.

**RepoCardViewModel_VerifyFilesAgainstPinIdentity_MatchesOnlyTheExactPackageFiles**: Arrange: a repo to which the
card applied a package, so that the pin records its real identity - once for a NuGet folder source, a zip source and
a Git source. Act: run the launch check on the untouched tree, then on trees from which a file was removed (half of
all files, in one case), in which one byte was changed, to which a file was added, and in which a managed folder is a
junction (Windows) or a symbolic link (Ubuntu). Assert: the untouched tree is in sync from every kind of source, with
no question; every damaged tree raises the keep-or-update question, the junction or symbolic link being treated as a
difference rather than followed; and choosing Update restores every file and removes the extra one, so the tree equals
the package again, with the pin file unchanged. This scenario is tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_FilesMatchPin_ReturnsInSyncWithoutPromptOrPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AppliedFromNuGetFolderSource_IsInSyncWithoutPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AppliedFromZipSource_IsInSyncWithoutPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AppliedFromGitSource_IsInSyncWithoutPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_MissingFile_AsksAndKeepLeavesFilesUntouched`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_HalfOfTheFilesMissing_AsksAndUpdateRestoresAllFiles` (the
regression test of the reported defect: all four folders remain but about half the files are gone),
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ChangedFile_UpdateReplacesFileAndKeepsPinUnchanged`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ExtraFile_UpdateDeletesExtraFile`,
`windows@RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ManagedFolderIsJunction_TreatedAsMismatchAndAsks` and
`ubuntu@RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ManagedFolderIsSymlink_TreatedAsMismatchAndAsks`, covering
`AgentControl-RepoCardViewModel-VerifyFilesAgainstPinIdentity`.

**RepoCardViewModel_AskKeepOrUpdateOnMismatch_KeepIsTheDefaultAndNothingIsRemembered**: Arrange: a repo whose files
differ from the pin. Act: run the launch check and answer the question with Keep (the safe answer); with Update; run
it again without changing the tree; and run it with no subscriber at all. Assert: the question names the repo, the
package and its version; Keep leaves every file exactly as it was, reads no package source and reports "kept"; Update
replaces the four folders with the package's files and reports "updated"; the same difference is asked about again on
the next launch (two requests for two launches); with nobody to ask the files are kept and no package source is
touched; and the `LaunchCommand` launches after Keep and after a successful Update. The `AgentFilesChoiceRequest`
itself keeps the first answer only, rejects null arguments and completes its answer asynchronously (the answering call
returns while a continuation waiting on the answer is still blocked). This scenario is
tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_MissingFile_AsksAndKeepLeavesFilesUntouched`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_HalfOfTheFilesMissing_AsksAndUpdateRestoresAllFiles`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ChangedFile_UpdateReplacesFileAndKeepsPinUnchanged`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ExtraFile_UpdateDeletesExtraFile`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_MismatchWithoutSubscriber_KeepsFilesAndNeverTouchesPackageSource`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_MismatchPersists_AsksOnEveryLaunch`,
`RepoCardViewModel_LaunchCommand_MismatchKeep_Launches`,
`RepoCardViewModel_LaunchCommand_MismatchUpdate_RestoresThenLaunches`,
`AgentFilesChoiceRequest_Respond_FirstAnswerWins`,
`AgentFilesChoiceRequest_Constructor_NullArguments_Throw` and
`AgentFilesChoiceRequest_Answer_CompletesAsynchronously`, covering
`AgentControl-RepoCardViewModel-AskKeepOrUpdateOnMismatch`.

**RepoCardViewModel_NoPackageAccessWhenInSync_ReadsOnlyTheRepo**: Arrange: a pinned repo whose files are the
package's, with a source-registry factory that fails the test if it is ever called and no source configured (and, in
the mismatch-with-no-subscriber case, a registry that must not be reached). Act: run the launch check. Assert: the
outcome is "in sync", no question is raised, no error is reported and the registry factory was never called - nothing
was listed, downloaded or signed in to - for each kind of source the package was applied from. This scenario is tested
by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_FilesMatchPin_ReturnsInSyncWithoutPromptOrPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AppliedFromNuGetFolderSource_IsInSyncWithoutPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AppliedFromZipSource_IsInSyncWithoutPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AppliedFromGitSource_IsInSyncWithoutPackageAccess` and
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_MismatchWithoutSubscriber_KeepsFilesAndNeverTouchesPackageSource`,
covering `AgentControl-RepoCardViewModel-NoPackageAccessWhenInSync`.

**RepoCardViewModel_PinWithoutIdentityKeepsFolderCheck_LaunchesOrInstallsByFolderPresence**: Arrange: a pinned repo
whose pin records no files identity. Act: run the launch check (a) with all four managed folders present and holding
files, and no source configured; (b) with one managed folder missing. Assert: (a) launches with no question and no
package access; (b) installs the pinned version silently. This scenario is tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinWithoutIdentity_AllFoldersWithFiles_SkipsWithoutPackageAccess`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinWithoutIdentity_SomeFolderMissing_RestoresSilently`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinnedAndFoldersPresent_ReturnsTrueWithoutReExtracting` and
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinnedButFoldersMissing_ReExtractsPinnedVersionOnly`, covering
`AgentControl-RepoCardViewModel-PinWithoutIdentityKeepsFolderCheck`.

**RepoCardViewModel_VerifyOffUiThread_IsCancelable**: Arrange: a pinned repo whose pin records an identity. Act: cancel
the operation's token while the launch check is verifying the files, and (separately) cancel the pre-launch wait while
the launch command runs. Assert: the check stops with `OperationCanceledException`, and the launch
command still launches after the wait is canceled by the user. This scenario is tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_CanceledWhileVerifying_ThrowsOperationCanceledException` and
`RepoCardViewModel_LaunchCommand_PreLaunchSyncCancelledByUser_StillLaunches`, covering
`AgentControl-RepoCardViewModel-VerifyOffUiThread`. That the hashing and the copy run on a worker thread is a property
of the design (`Task.Run` around each) reviewed in the code review, not observable by a unit test.

**RepoCardViewModel_OfferLaunchAnywayOnRestoreFailure_CancelStopsTheLaunch**: Arrange: a pinned repo that needs its
agent files (none installed, or the user chose Update) while the package cannot be installed - the configured source
is unreachable, the only package offered is a republished one with other files, or every configured source throws
`IOException`. Act: run the launch check with a handler that answers "Cancel", then one that answers "Launch anyway",
then with no handler; also run the launch command with each answer. Assert: the question carries the reason and the
labels "Launch anyway" and "Cancel"; Cancel gives the "launch canceled" outcome, the launch command starts nothing and
records no launch; "Launch anyway" launches and records the launch; with no handler the failure is reported through
`ErrorOccurred` and the launch proceeds; a republished package extracts nothing and leaves the files and the pin
untouched; a plain I/O failure is reported rather than escaping as an unhandled error; and when an update the user chose
fails, the question says the files may be partially updated or incomplete and that launching anyway uses them as they
are now (it does not call them "current files"). This scenario is tested by
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_NoFilesAndSourceUnreachable_AsksLaunchAnywayWithReason_DeclineCancelsLaunch`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_UpdateFails_QuestionWarnsFilesMayBePartiallyUpdated`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_NoFilesAndSourceUnreachable_LaunchAnywayChosen_OutcomeFailedLaunchAnyway`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_NoFilesAndOnlyRepublishedPackage_AsksLaunchAnywayAndNothingExtracted`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_MismatchAndUpdate_RepublishedPackageOnlySource_RefusesFilesUntouchedAndOffersLaunchAnyway`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_EveryConfiguredSourceThrowsIOException_IsReportedNotUnhandled`,
`RepoCardViewModel_LaunchCommand_RestoreFailsAndUserCancels_DoesNotLaunchOrRecordLaunch`,
`RepoCardViewModel_LaunchCommand_RestoreFailsAndUserChoosesLaunchAnyway_Launches` and
`RepoCardViewModel_LaunchCommand_SyncFailsOrNoPin_StillLaunches`, covering
`AgentControl-RepoCardViewModel-OfferLaunchAnywayOnRestoreFailure`.

**RepoCardViewModel_Upgrade_UpdatesPinOnlyWhenNewerVersionExists**: `UpgradeCommand` updates
the pin and raises `ReleaseNotesReady` when a newer version is available, and raises
`ErrorOccurred` instead when no package source is configured. This scenario is tested by
`RepoCardViewModel_UpgradeCommand_NewerVersionAvailable_UpdatesPinAndRaisesReleaseNotesReady`
and `RepoCardViewModel_UpgradeCommand_NoPackageSourceConfigured_RaisesErrorOccurred`, covering
`AgentControl-RepoCardViewModel-Upgrade`.

**RepoCardViewModel_SelectPackage_OfferedForUnpinnedPresentRepoWithSource**:
`IsPackageSelectionNeeded` reflects pin state; `SelectPackageCommand` cannot execute when
the repo is missing, raises only an error when no source is configured,
and raises `SelectPackageRequested` with the source path when a source is configured. This
scenario is tested by `RepoCardViewModel_IsPackageSelectionNeeded_ReflectsPinState`,
`RepoCardViewModel_SelectPackageCommand_RepoIsMissing_CannotExecute`,
`RepoCardViewModel_SelectPackageCommand_NoPackageSourceConfigured_RaisesErrorOccurredOnly`, and
`RepoCardViewModel_SelectPackageCommand_SourceConfigured_RaisesSelectPackageRequestedWithSourceAlias`,
covering `AgentControl-RepoCardViewModel-SelectPackage`.

**RepoCardViewModel_ChangePackage_OfferedForPinnedRepo**: The same command is "Change package..." for a repo that has
a pin: it can execute although a pin exists (renamed from `..._PinAlreadyExists_CannotExecute`, which asserted the
opposite before the card offered Change package), the card reports a pinned package and counts the action among those
of the menu's agent files group (`HasAgentFileActions`), and executing it raises `SelectPackageRequested` once while the
repo stays pinned. This scenario is tested by
`RepoCardViewModel_SelectPackageCommand_PinAlreadyExists_CanExecuteAsChangePackage` and
`RepoCardViewModel_SelectPackageCommand_PinnedRepo_RaisesSelectPackageRequested`, covering
`AgentControl-RepoCardViewModel-ChangePackage` (offered, counted among the agent files actions) and
`AgentControl-RepoCardViewModel-ChangePackageRequest` (the request, the repo still pinned).

**RepoCardViewModel_ApplySelectedPackage_RejectsStaleVersionWithoutMutatingPin**: Applying a
valid chosen name/version updates the pin, extracts files, and raises `ReleaseNotesReady`; a
version no longer available at the source raises `ErrorOccurred` without mutating the existing
pin; and a corrupt/unreadable existing pin file does not abort the apply - the extraction and
new pin write still complete, defaulting the carried-over `AgentsMdTemplateDeclined` value to
`false`. This scenario is tested by
`RepoCardViewModel_ApplySelectedPackage_ValidNameAndVersion_UpdatesPinAndExtractsAndRaisesReleaseNotesReady`,
`RepoCardViewModel_ApplySelectedPackage_VersionNoLongerAtSource_RaisesErrorOccurredWithoutMutatingPin`,
and
`RepoCardViewModel_ApplySelectedPackage_CorruptExistingPinFile_StillAppliesAndWritesNewPin`,
covering `AgentControl-RepoCardViewModel-ApplySelectedPackage`.

**RepoCardViewModel_AgentsMdTemplateOffer_FiresOnlyWhenAbsentAndTemplateAvailableAndNotDeclined**:
After a successful extraction during package selection, upgrade, or the
pre-launch restore or update, the offer fires with the template's content when
the repo has no `AGENTS.md` and the package has a template; it does not fire when the repo
already has an `AGENTS.md` (which is left untouched), when the package has no template, when
a prior decline is on record for the repo, or when the pre-launch check found nothing to install (a pin that
records no identity and all four managed folders already present, so no re-extraction, and no package read, occurred at
all). This scenario is tested by
`RepoCardViewModel_ApplySelectedPackage_NoAgentsMdAndPackageHasTemplate_RaisesAgentsMdTemplateOfferRequestedWithContent`,
`RepoCardViewModel_ApplySelectedPackage_AgentsMdAlreadyExists_DoesNotRaiseAgentsMdTemplateOfferRequested`,
`RepoCardViewModel_ApplySelectedPackage_PackageHasNoAgentsMdTemplate_DoesNotRaiseAgentsMdTemplateOfferRequested`,
`RepoCardViewModel_ApplySelectedPackage_PreviouslyDeclined_DoesNotRaiseAgentsMdTemplateOfferRequestedAgain`,
`RepoCardViewModel_UpgradeCommand_NoAgentsMdAndPackageHasTemplate_RaisesAgentsMdTemplateOfferRequestedWithContent`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ReExtractsAndPackageHasTemplate_RaisesAgentsMdTemplateOfferRequested`,
and
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_FoldersAlreadyPresent_NeverReadsZipOrRaisesOffer`,
covering `AgentControl-RepoCardViewModel-AgentsMdTemplateOffer`.

**RepoCardViewModel_AgentsMdOfferBeforeReleaseNotes_OfferIsRaisedFirst**: When both the offer and the release
notes apply to an apply of a package, the offer is raised first and the release notes after it. This scenario is
tested by
`RepoCardViewModel_ApplySelectedPackage_TemplateOfferAndReleaseNotes_RaisesOfferBeforeReleaseNotes`, covering
`AgentControl-RepoCardViewModel-AgentsMdOfferBeforeReleaseNotes`.

**RepoCardViewModel_AcceptAgentsMdTemplate_WritesTemplateVerbatimToRepoRoot**: Accepting the
offer writes the given template content verbatim to `AGENTS.md` at the repo root (never into
a managed folder), using a create-new (never-overwrite) write; if `AGENTS.md` was created by
another user/process in the gap between the offer being raised and being accepted, the
pre-existing file's content is preserved and the outcome is reported via `StatusMessage` as a
non-destructive, informational result rather than a generic error. This scenario is tested by
`RepoCardViewModel_AcceptAgentsMdTemplate_WritesFileToRepoRootWithGivenContent`,
`RepoCardViewModel_AcceptAgentsMdTemplate_WriteFails_RaisesErrorOccurred`, and
`RepoCardViewModel_AcceptAgentsMdTemplate_FileCreatedConcurrently_PreservesExistingContentAndReportsNonDestructiveOutcome`,
covering `AgentControl-RepoCardViewModel-AcceptAgentsMdTemplate`.

**RepoCardViewModel_DeclineAgentsMdTemplate_PersistsDeclineWithoutWritingFileAndDegradesOnFailure**:
Declining the offer persists the decline in the repo's pin file without writing an
`AGENTS.md` file, a subsequent sync for the same repo does not re-raise the offer, and a
pin-write failure raises `ErrorOccurred` rather than throwing. This scenario is tested by
`RepoCardViewModel_DeclineAgentsMdTemplate_PersistsDeclinedFlagInPinFile`,
`RepoCardViewModel_DeclineAgentsMdTemplate_SubsequentApplySelectedPackage_DoesNotReprompt`, and
`RepoCardViewModel_DeclineAgentsMdTemplate_PinWriteFails_RaisesErrorOccurred`, covering
`AgentControl-RepoCardViewModel-DeclineAgentsMdTemplate`.

**RepoCardViewModel_MissingRepo_SuppressesOtherStatusWhenFolderAbsent**: A lightweight refresh
against a repo path that no longer exists sets `IsMissing` and suppresses other status
computation. This scenario is tested by
`RepoCardViewModel_RefreshCheap_RepoPathDoesNotExist_SetsIsMissingAndSuppressesOtherState`, covering
`AgentControl-RepoCardViewModel-MissingRepo`.

**RepoCardViewModel_MissingRepoRecheck_RefreshStaysAvailableAsCheckAgain**: For a missing repo `RefreshCommand`
stays executable (Launch does not) and is offered as "Check again" with the tooltip "Check whether the folder is
available again". This scenario is tested by
`RepoCardViewModel_RefreshCheap_RepoPathDoesNotExist_SetsIsMissingAndSuppressesOtherState` and
`RepoCardViewModel_RefreshCommand_MissingFolderReturns_ClearsMissingAndRestoresActions`, covering
`AgentControl-RepoCardViewModel-MissingRepoRecheck`.

**RepoCardViewModel_MissingRepoCleared_FolderComesBack**: Creating the folder and executing the refresh command
clears `IsMissing`, restores the label "Refresh" and its tooltip and re-enables Launch. This scenario is tested by
`RepoCardViewModel_RefreshCommand_MissingFolderReturns_ClearsMissingAndRestoresActions`, covering
`AgentControl-RepoCardViewModel-MissingRepoCleared`.

**RepoCardViewModel_CommittedFilesBadge_CachedByHeadHashAndResolvesBranchCheaply**: Against a git stub that logs
every invocation and answers a constant HEAD hash, two lightweight refreshes both show the committed-files badge,
and the stub's invocation log proves the cache: the file listing (`ls-files`) ran exactly once, while the HEAD hash
was asked for on each refresh (the cache is keyed by it); a refresh also resolves the current branch and does not
invoke the working-tree dirty-check subprocess. This
scenario is tested by
`RepoCardViewModel_RefreshCheap_UnchangedHeadHash_CommittedFilesBadgeIsCached`,
`RepoCardViewModel_RefreshCheap_ResolvesCurrentBranch`, and
`RepoCardViewModel_RefreshCheap_DoesNotRunWorkingTreeDirtyCheck`, covering
`AgentControl-RepoCardViewModel-CommittedFilesBadge`.

**RepoCardViewModel_Favorite_SettingTheStateRaisesTheEventOncePerChange**: Setting `IsFavorite` on, repeating
that, and setting it off updates the repo's settings entry each time it changes and raises `FavoriteChanged`
exactly once per change (nothing for a set to the value it already has). This scenario is tested by
`RepoCardViewModel_IsFavorite_Set_UpdatesRecentRepoAndRaisesFavoriteChangedOncePerChange`, covering
`AgentControl-RepoCardViewModel-Favorite`. That the card has a single owner of the state (no favorite command that
could toggle a second time) is a design property.

**RepoCardViewModel_ChangeSavedBeforeApplied_OwnerDecidesAndRefusalChangesNothing**: A card created with an owner
callback that accepts the first change and refuses the rest changes through it: the first change (a favorite) is
applied, and the following ones - a move to a group (returns `false`), a card color (returns `false`) and clearing
the favorite - leave the settings entry as it was; the owner was asked for every one of the four changes. How
the owning `MainWindowViewModel` saves, and what the user is told, is verified by that unit. This scenario is tested
by `RepoCardViewModel_Changes_GoThroughTheOwnerAndAreNotAppliedWhenItRefuses`, covering
`AgentControl-RepoCardViewModel-ChangeSavedBeforeApplied`.

**RepoCardViewModel_UpToDateCue_OnlyForPinnedAndUpToDate**: `ShowUpToDateCue` is true for a pinned
package that is the newest one, and false for an older pin with an upgrade available, a repo with no
package, a missing folder, and a pin that no configured source offers. This scenario is tested by
`RepoCardViewModel_ShowUpToDateCue_OnlyForPinnedAndUpToDate`, covering
`AgentControl-RepoCardViewModel-UpToDateCue`.

**RepoCardViewModel_RepoPathKeepsFolderName_PathIsSplitAtTheLastSeparator**: `RepoPathParent` and
`RepoPathLeaf` split the path at its last separator (a trailing separator ignored; a path with no
separator is all leaf), so the card can shorten the parent and keep the repo's folder name. This scenario is tested
by `RepoCardViewModel_RepoPathParts_SplitAtLastSeparator`, covering
`AgentControl-RepoCardViewModel-RepoPathKeepsFolderName`.

**RepoCardViewModel_RemoveRequest_RaisesEventWithoutMutatingState**: `RemoveCommand` raises
`RemoveRequested` without changing any of the card's own state, deferring the removal decision
to its owner. This scenario is tested by
`RepoCardViewModel_RemoveCommand_RaisesRemoveRequestedWithoutMutatingState`, covering
`AgentControl-RepoCardViewModel-RemoveRequest`.

**RepoCardViewModel_SourceAwareness_AppliesFromTheChosenSourceAndKeepsSourcesOutOfThePin**: Applying a package from a
legacy single path writes a current-schema pin with no source and the card remembers `Default` as its supplying source;
selecting from the second of two sources offering the same package and version extracts that source's
content and remembers that source; selecting the same version from another source that delivers identical files writes
no source and keeps the identity; applying a package for an unconfigured alias raises an error naming it and leaves the
repo and pin unchanged; applying over a pin with an unknown field and a recorded decline keeps both (and writes no
source);
applying over a pin from a newer schema raises an error and leaves the pin and repo untouched.
This scenario is tested by
`RepoCardViewModel_ApplySelectedPackage_LegacySinglePath_PinRecordsNoSourceAndCardRemembersDefault`,
`RepoCardViewModel_ApplySelectedPackage_SecondSourceSelected_ExtractsThatSourcesContentAndRemembersIt`,
`RepoCardViewModel_ApplySelectedPackage_FromOtherSourceWithSameFiles_KeepsIdentityAndRecordsNoSource`,
`RepoCardViewModel_ApplySelectedPackage_UnconfiguredSourceAlias_RaisesErrorAndChangesNothing`,
`RepoCardViewModel_ApplySelectedPackage_PinWithUnknownFieldAndDecline_PreservesBoth`, and
`RepoCardViewModel_ApplySelectedPackage_NewerSchemaPinFile_RaisesErrorAndChangesNothing`; and, for
a NuGet folder source (a real folder feed, with the NuGet cache isolated through the startup
configuration-directory override), by
`RepoCardViewModel_ApplySelectedPackage_NuGetFolderSource_ExtractsRemembersSourceAndRaisesReleaseNotes`
and `RepoCardViewModel_UpgradeCommand_NuGetFolderSource_UpgradesToHighestVersion`, covering
`AgentControl-RepoCardViewModel-SourceAwareness`.

**RepoCardViewModel_BackgroundChecksNeverPrompt_UserStartedChecksMay**: Against an in-process mock NuGet
server (see the `NuGetSourceProvider` verification; plain HTTP with the source's explicit opt-in), an
anonymous server answers the upgrade check with the newer version; a background check (the default,
`allowPrompt` false) against a server that requires a sign-in never calls the scripted prompt and sets the
card's source problem to say a sign-in is needed and to click "Sign-in needed" or use the card's menu > Refresh; a
check the user
requested (`allowPrompt` true) asks once, finds the upgrade, and a later background check - even by another
card - reuses the remembered credential without asking. This scenario is tested by
`RepoCardViewModel_RefreshUpgradeStatusAsync_AnonymousServer_OffersNewerVersion`,
`RepoCardViewModel_RefreshUpgradeStatusAsync_BackgroundCheckNeedsSignIn_DoesNotPromptAndExplains` and
`RepoCardViewModel_RefreshUpgradeStatusAsync_UserRequestedCheck_PromptsOnceThenBackgroundChecksReuseCredential`,
in `RepoCardServerSourceTests.cs`, covering `AgentControl-RepoCardViewModel-BackgroundChecksNeverPrompt`.

**RepoCardViewModel_SignInNeededChip_RefreshSignsInAndOnlyOneChipShows**: Against the same mock server requiring a
sign-in, a background check sets `SourceNeedsSignIn` (the clickable chip), not `ShowSourceProblemChip`, and its problem
says to click "Sign-in needed"; running `RefreshCommand` - the chip's command - then asks the scripted prompt once,
clears `SourceNeedsSignIn` and `HasSourceProblem` and offers the upgrade. A card with no configured source has a
problem that shows only the plain chip (`ShowSourceProblemChip` true, `SourceNeedsSignIn` false), and when a card's
problem changes from an access refusal (plain chip) to a missing sign-in, `PropertyChanged` is raised for
`ShowSourceProblemChip`, `SourceNeedsSignIn` and `SourceProblemChipText`, so the view swaps the chips. This scenario
is tested by `RepoCardViewModel_RefreshAsync_AfterBackgroundCheckNeedsSignIn_AsksOnceAndClearsSignInNeeded`,
`RepoCardViewModel_RefreshUpgradeStatusAsync_BackgroundCheckNeedsSignIn_DoesNotPromptAndExplains` (in
`RepoCardServerSourceTests.cs`), `RepoCardViewModel_ShowSourceProblemChip_ProblemOtherThanSignIn_ShowsThePlainChipOnly`
and `RepoCardViewModel_ShowSourceProblemChip_PropertyChanged_RaisedWithSourceProblem` (in `RepoCardViewModelTests.cs`),
covering `AgentControl-RepoCardViewModel-SignInNeededChip`.

**RepoCardViewModel_SignInNotGiven_KeepsSignInNeeded**: Against a mock server requiring a sign-in, a background check
shows the sign-in-needed chip; running `RefreshCommand` (the chip's command) while the scripted prompt answers as if the
dialog were canceled asks once and leaves `SourceNeedsSignIn` true, `ShowSourceProblemChip` false, the chip text
"Sign-in needed", `SourceProblem` exactly equal to the background check's text (no "canceled" in it), `StatusText`
"Needs attention" and `RefreshCommand` available. Running it again with a valid answer asks a second time, clears the
problem and offers the upgrade. A wrong password typed into the prompt likewise asks once and leaves the same chip and
text. With a second, anonymous source that offers the pinned version and a newer one, a canceled sign-in on the first
source is asked for only once in the check (two cancel answers are queued, and only one is used), and the upgrade from
the second source is offered with no problem. Over a fake source, a user-started check whose read fails with
`SignInCanceled` or `AuthenticationFailed` shows the failure's sign-in-needed words (or, when it gives none, its own
message) followed by the "Click "Sign-in needed"" instruction, with status "Needs attention", while a failure of kind
`Unreachable`, `TimedOut` or `NotFound` still shows "Update check failed" with no source problem and no sign-in chip.
This scenario is tested by `RepoCardViewModel_RefreshAsync_SignInCanceled_KeepsSignInNeeded`,
`RepoCardViewModel_RefreshAsync_SignInCanceledThenRetried_AsksAgainAndSignsIn`,
`RepoCardViewModel_RefreshAsync_CredentialsRejected_KeepsSignInNeeded`,
`RepoCardViewModel_RefreshAsync_SignInCanceledWhileAnotherSourceOffersThePin_AsksOnce` (in
`RepoCardServerSourceTests.cs`),
`RepoCardViewModel_RefreshUpgradeStatusAsync_UserCheckSignInNotGiven_ShowsSignInNeededChip` and
`RepoCardViewModel_RefreshUpgradeStatusAsync_UserCheckSourceFailsOtherwise_ShowsCheckFailedWithoutSignInChip` (in
`RepoCardViewModelTests.cs`), covering `AgentControl-RepoCardViewModel-SignInNotGivenStillNeeded`.

**RepoCardViewModel_AccessDenied_ShownOnTheCardWithoutSignInOffer**: A pinned card whose source throws a
`PackageSourceAccessException` of kind `AccessDenied` shows the message (with the server's reason) as its source
problem, sets `SourceNeedsSignIn` false and offers no sign-in, for a background check and for a check the user
asked for alike. When the refusal happens while a source is listed, or while the files of a candidate source are read
to verify the pinned package
(`FindVerifiedSourceAsync`), another source that verifies is still used and nothing is reported; when none verifies,
the first refusal is the outcome, so the card shows the access-denied message instead of "no configured source
delivers ...", also when another source delivered different files, and the launch re-sync warning ("Failed to sync
agent files: ... Launching anyway.") carries the reason. A refusal is also what is reported when nothing offers the
pinned version because other sources failed first (an unreachable source before it) or when every source failed: the
failure to report is the refusal, not the earlier one (`PackageVersionCache.GetVersionsAcrossSourcesAsync` and
`FindOfferingSourcesAsync` prefer it), while a source that works still offers its newer version. This scenario is
tested by
`RepoCardViewModel_RefreshUpgradeStatusAsync_ServerRefusesAccess_ShowsReasonWithoutSignInOffer`, and, with a source
that lists the package but answers 403 when it is read, or one that answers 403 when it is listed (in-test providers
next to real zip folders), by
`RepoCardViewModel_Refresh_OnlySourceRefusesAccessWhileVerifying_ShowsAccessDeniedReason`,
`RepoCardViewModel_Refresh_OneSourceRefusesAccessAnotherVerifies_UsesTheWorkingSourceWithoutProblem`,
`RepoCardViewModel_Refresh_OneSourceRefusesAccessAnotherHasDifferentFiles_ShowsAccessDeniedReason`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_SourceRefusesAccess_WarnsWithTheServersReason`,
`RepoCardViewModel_Refresh_ListingRefusedAndAnotherHasDifferentFiles_ShowsAccessDeniedReason`,
`RepoCardViewModel_Refresh_ListingRefusedAndAnotherVerifies_UsesTheWorkingSourceWithoutProblem` and
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_ListingRefused_ReportsReasonOnlyWhenNoSourceVerifies`,
`RepoCardViewModel_Refresh_UnreachableThenListingRefused_ShowsAccessDeniedReason`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_UnreachableThenListingRefused_WarnsWithTheReason` and
`RepoCardViewModel_Refresh_ListingRefusedAndAnotherOffersNewer_OffersTheUpgrade` (in
`RepoCardPortablePinTests.cs`), covering
`AgentControl-RepoCardViewModel-AccessDeniedShown`.

**RepoCardViewModel_SignatureIndicator_ShieldOnlyForNuGetSourcesThatRequireSignatures**: A card whose package is
supplied by a NuGet
source that requires signed packages reports `RequiresSignature` and a tooltip that says signatures are required and
either that any trusted signer is accepted or - for a source that pins a publisher - the start and end of the
fingerprint only; a source without the requirement, a zip source and a supplying source that is not configured report
no shield; when the source's requirement changes and the card refreshes, the card raises change notifications for
the shield and its tooltip. This scenario is tested by
`RepoCardViewModel_SupplyingSourceRequiresSignatures_ShowsShieldWithTooltip`,
`RepoCardViewModel_NoSignatureRequirement_ShowsNoShield` and
`RepoCardViewModel_SourceRequirementChanges_RaisesChangeNotificationsForTheShield`, in
`RepoCardSignatureTests.cs`, covering `AgentControl-RepoCardViewModel-SignatureIndicator`.

**RepoCardViewModel_StatusAccent_StatusFollowsState**: Cards that are pinned and current, pinned with a newer
version available, and not pinned report `UpToDate`, `UpgradeAvailable` and `NoPackage`; a missing folder and a pin no
configured source offers report `Problem`; a git pull that git refuses, or an error the card reports to the
user, makes the status a problem. A pinned card whose package source cannot be read reports `Unknown` (with no
up-to-date cue) and returns to `UpToDate` once a later check succeeds. This scenario is tested by
`RepoCardViewModel_Status_ReflectsPackageAndUpgradeState`,
`RepoCardViewModel_Status_UpgradeCheckFailed_IsUnknownNotUpToDate`,
`RepoCardViewModel_Status_MissingFolderOrSourceProblem_IsProblemWithReason`,
`RepoCardViewModel_Status_FailedPull_IsProblemUntilNextOperation` and
`RepoCardViewModel_Status_ErrorReported_IsProblem`, covering `AgentControl-RepoCardViewModel-StatusAccent`.

**RepoCardViewModel_StatusWords_TextAndReason**: The status texts are "Up to date", "Upgrade available" (the tooltip
naming both versions) and "No agent package"; a missing folder or a pin no configured source offers says
"Needs attention" with the reason in the tooltip; an unreadable source says "Update check failed" with a tooltip that
says it is not known whether a newer version exists. This scenario is tested by
`RepoCardViewModel_Status_ReflectsPackageAndUpgradeState` and
`RepoCardViewModel_Status_MissingFolderOrSourceProblem_IsProblemWithReason`, covering
`AgentControl-RepoCardViewModel-StatusWords`.

**RepoCardViewModel_StatusProblemCleared_NextOperationClearsFailure**: After a refused pull the status is a
problem, and the next operation (a refresh) clears it again. This scenario is tested by
`RepoCardViewModel_Status_FailedPull_IsProblemUntilNextOperation`, covering
`AgentControl-RepoCardViewModel-StatusProblemCleared`.

**RepoCardViewModel_InvalidSourceConfiguration_IsAProblemNotUpToDate**: A card pinned to a package whose
configured sources are invalid (two sources with the same alias) is refreshed and its upgrade is checked: the card
shows a source problem (status `Problem`) with a reason that says the sources are not configured correctly, offers
no upgrade and is not reported as up to date. This scenario is tested by
`RepoCardViewModel_RefreshUpgradeStatusAsync_InvalidSourceConfiguration_IsAProblemNotUpToDate`, covering
`AgentControl-RepoCardViewModel-InvalidSourceConfigurationIsProblem`.

**RepoCardViewModel_StaleUpgradeCheck_ResultIsNotPublishedAfterPinOrRepoChanged**: An upgrade check is held at its
source (the source would answer 9.0.0 for the old pin). In one case the pin file changes to another version and the
card re-reads it before the source answers: afterwards the card shows the new pin, no upgrade, no latest version, and
neither "checking" nor "check failed". In the other the folder is deleted and the card re-checks before the source
fails: afterwards the card is still missing (status `Problem`), shows no "checking", no late "check failed" and no
upgrade. This scenario is tested by
`RepoCardViewModel_RefreshCheap_PinChangesDuringUpgradeCheck_StaleResultIsNotPublished` and
`RepoCardViewModel_RefreshCheap_RepoBecomesMissingDuringUpgradeCheck_StateIsResetAndResultIgnored`, covering
`AgentControl-RepoCardViewModel-StaleUpgradeCheckDiscarded` and
`AgentControl-RepoCardViewModel-UpgradeStateResetOnRefresh`.

**RepoCardViewModel_UpgradeFromChip_ChipAndMenuBehaveAlike**: The upgrade chip shows the target version with a
tooltip that says it upgrades the agent files to it (`AgentControl-RepoCardViewModel-UpgradeChipTooltip`, tested by
`RepoCardViewModel_UpgradeChip_NewerVersionAtSource_ShowsTargetVersionAndTooltipWithBothVersions`); the chip and the
menu's Upgrade item are one command, which can run while an upgrade is available and no other operation holds the
card busy (`AgentControl-RepoCardViewModel-UpgradeChipAvailability`, tested by
`RepoCardViewModel_UpgradeCommand_ChipAndMenuShareOneGuardedCommand`); and the command performs the upgrade (pin,
release notes) when run (`AgentControl-RepoCardViewModel-UpgradeFromChip`, tested by that same test and by
`RepoCardViewModel_UpgradeCommand_NewerVersionAvailable_UpdatesPinAndRaisesReleaseNotesReady`). The click on the
real chip is also exercised end to end by `windows@UpgradeChip_Click_SyncsManagedFoldersAndShowsReleaseNotes`.

**RepoCardViewModel_AvatarTile_InitialsStableColorAndFolderFallback**: Repo names give the capital letters of
their first two words, or one letter (`AgentControl-RepoCardViewModel-AvatarTile`, tested by
`RepoCardViewModel_AvatarInitials_RepoName_UsesFirstLettersOfFirstTwoWords`); a name without letters or digits
gives none, so the folder glyph is shown (`AgentControl-RepoCardViewModel-AvatarFolderGlyph`, tested by
`RepoCardViewModel_Avatar_EmptyName_FallsBackToFolderGlyph`); the color index is a fixed value for a fixed path, is
the same whatever the case of the path or a trailing separator, always lies in the palette and uses several colors
across many paths (`AgentControl-RepoCardViewModel-AvatarColorStable`, tested by
`RepoCardViewModel_AvatarColorIndex_SamePath_IsStableAndInPalette`).

**RepoCardViewModel_RepoPicture_ShownInPlaceOfTileAndNeverInterruptsTheCard**: Tested by `RepoCardImageTests.cs`
with small PNGs generated by `TestPng` (no binary assets), on a headless Avalonia session. The view model loads a
found picture in the background, does not decode an unchanged file again on a second refresh but does after the
file changes (`AgentControl-RepoCardViewModel-RepoPicture` and `-RepoPictureNotDecodedAgain`, tested by
`RepoCardViewModel_RepoImage_IconPresent_LoadsOnceUntilFileChanges`); falls back to the initials when the file is
removed and never looks for a picture for a missing folder (`AgentControl-RepoCardViewModel-RepoPictureFallback`,
tested by `RepoCardViewModel_RepoImage_FileRemoved_FallsBackToInitials` and
`RepoCardViewModel_RepoImage_MissingFolder_NeverLooksForAnImage`); and keeps the tile - without retrying - when the
decoder fails or throws (a decoder that throws several kinds of exception, resource exhaustion included, never
faults the background refresh task), while an older refresh that fails after a newer one has published leaves the
newer picture in place (`AgentControl-RepoCardViewModel-RepoPictureFailureIsolated`, tested by
`RepoCardViewModel_RepoImage_DecodeFailsOrThrows_KeepsTileAndDoesNotRetry` and
`RepoCardViewModel_RepoImage_OlderRefreshFailsAfterNewerPublished_KeepsNewerImage`). A headless main window shows the
picture (image visible, initials hidden, light backing) for the repo that has one and the initials for the one that
does not (`MainWindow_RepoCard_AvatarShowsRepoPictureWhenPresent`, supporting evidence at the window level). Which
files are acceptable, and the security checks on them (genuine PNG, size and dimension limits, links, the repo
root), are verified by the `RepoImageLocator` unit with the `RepoImageLocatorTests.cs` tests.

**RepoCardViewModel_RepoPictureReleased_ReplacedClearedOvertakenAndRetiredBitmapsAreDisposed**: A card shows a
picture; the repo replaces its icon, and the first bitmap is disposed (touching it throws
`ObjectDisposedException`) while the new one is usable; the icon is removed, the property is cleared and the second
bitmap is disposed; a picture appears again, the card is retired, the property is cleared and the third bitmap is
disposed. In the second test a decode is held in the decoder while a newer refresh publishes: when the older decode
is released, the bitmap it decoded is disposed and never published, and the published bitmap stays intact and shown.
This scenario is tested by `RepoCardViewModel_RepoImage_SupersededClearedOrRetired_BitmapIsDisposed` and
`RepoCardViewModel_RepoImage_DecodedByOvertakenRefresh_IsDisposedAndNotPublished`, covering
`AgentControl-RepoCardViewModel-RepoPictureReleased`.

**RepoCardViewModel_RepoImage_LoadsAreBoundedAndWorkGoesThroughTheRunner**: Ten cards refresh at once over a gated
background runner and a limiter of two slots: the most picture loads running at the same time never exceeds two, and
every card shows its picture once the gate is released
(`RepoCardViewModel_RepoImage_ManyCards_AtMostTheLimiterBoundLoadAtOnce`, covering
`AgentControl-RepoCardViewModel-ImageLoadingBounded`, child `AgentControl-RepoImageLocator-ImageLoadBound`, whose
limiter unit tests check the bound, the skip of superseded work and cancellation). A pull over a recording runner hands
every blocking step - the git steps and the refresh after them - to the runner, and the runner's action overload runs
the work and propagates its failure, so no card work bypasses the seam
(`RepoCardViewModel_Pull_RunsGitThroughTheBackgroundRunner`,
`BackgroundWorkRunner_RunAsyncAction_RunsTheWorkAndPropagatesItsFailure`, covering
`AgentControl-RepoCardViewModel-BlockingWorkOffUiThread`; `RepoCardBackgroundWorkTests.cs` holds both).

**RepoCardViewModel_MoveToGroup_RulesEventsAndGroupChip**: Tested by `RepoCardColorTests.cs` and
`RepoGroupingTests.cs` (cards are built over a settings entry, without a refresh, so no git is started for
`RepoCardColorTests`). A blank stored group reads as no group and the existing groups of the settings are listed
(`AgentControl-RepoCardViewModel-GroupList`); moving into a group raises the change event once, the remove command
is available only while the repo is in a group and takes it out, and a valid name is cleaned up and recorded on the
settings entry (`AgentControl-RepoCardViewModel-MoveToGroup`, tested by
`RepoCardViewModel_MoveToGroup_UpdatesGroupAndRaisesChange` and
`RepoCardViewModel_MoveToGroup_NewExistingInvalidAndRemove`); a name that matches an existing one in another letter
case adopts the existing spelling, and names that are too long or are *Favorites* or *Ungrouped* are refused without
any change (`AgentControl-RepoCardViewModel-GroupNameRules`, tested by the same two tests); the new-group command
only raises its request (`AgentControl-RepoCardViewModel-NewGroupPrompt`) and the group chip shows only for a
favorite that has a group (`AgentControl-RepoCardViewModel-GroupChipForFavorites`), both tested by
`RepoCardViewModel_NewGroupCommand_RaisesRequest_AndChipShowsForGroupedFavorites`.

**RepoCardViewModel_Depth_SetsIndentAndNotifies**: A card starts at depth 0 with no indent; given depth 2 its indent is
twice the indent of one level and `IndentWidth` is announced as changed; given depth 100 its indent stops at the deepest
indented level, the same as a header's. A negative depth is not indented at all, and giving the depth it has already
announces nothing. This scenario is tested by `RepoCardViewModel_Depth_SetsIndentAndNotifies` and
`RepoCardViewModel_Depth_NegativeIsNotIndentedAndSameValueIsSilent`,
covering `AgentControl-RepoCardViewModel-GroupDepthIndent`.

**RepoCardViewModel_RemoveMenuText_FollowsTheSelectionSize**: Tested by `RepoMultiSelectTests.cs` (the owner sets the
selection size). While three cards are selected, the menu text of each of the three is
`Remove 3 selected repos from list` (and the tooltip says `3 selected repos`), the text of a card that is not selected
is `Remove from list`, and the change is announced; with one card selected the text of every card is `Remove from list`.
This scenario is tested by `RepoCardViewModel_RemoveMenuText_FollowsTheSelectionSize`, covering
`AgentControl-RepoCardViewModel-RemoveMenuText`. At the card alone (`RepoCardViewModelTests.cs`), giving a card the
selection size 3, then 1, then 0 changes its "Remove from list" and "Move to group" texts and tooltips accordingly and
announces each change (`RepoCardViewModel_SelectionSize_ChangesRemoveAndMoveMenuTextAndNotifies`, covering
`AgentControl-RepoCardViewModel-RemoveMenuText` and `-MoveToGroupMenuText`).

**RepoCardViewModel_MoveToGroupMenuText_FollowsTheSelectionSize**: Tested by `RepoMultiSelectTests.cs` (the owner sets
the selection size). While three cards are selected, the "Move to group" text of each of the three is
`Move 3 selected repos to group` (and the tooltip says `3 selected repos`), the text and tooltip of a card that is not
selected are the plain ones (`Move to group`, no mention of a selection), and both changes are announced; with one card
selected the text of every card is `Move to group`. This scenario is tested by
`RepoCardViewModel_MoveToGroupMenuText_FollowsTheSelectionSize`, covering
`AgentControl-RepoCardViewModel-MoveToGroupMenuText`.

**RepoCardViewModel_CardColor_ChooseResetRefuseAndFallBack**: The palette has one entry per avatar palette
index with distinct names; a card with no choice uses the path-hash color; choosing "tEaL" stores `Teal` and moves
the palette index and style class, and choosing Automatic returns to the hash color and clears the value
(`AgentControl-RepoCardViewModel-CardColor`, tested by `CardColorPalette_All_MatchesTheAvatarPalette`,
`RepoCardViewModel_CardColor_Default_IsAutomatic` and `RepoCardViewModel_SetCardColor_ChoosesAndClearsColor`); the
choice is recorded on the settings entry, the change event is raised once and choosing the same color again raises
nothing (`AgentControl-RepoCardViewModel-CardColorRecorded`, tested by
`RepoCardViewModel_SetCardColor_ChoosesAndClearsColor`); an unknown name is refused and changes nothing
(`AgentControl-RepoCardViewModel-CardColorUnknownRefused`, tested by
`RepoCardViewModel_SetCardColor_UnknownName_IsRefused`); a stored name is found ignoring case and white space and a
blank, null or unknown stored name reads as the automatic color
(`AgentControl-RepoCardViewModel-CardColorStoredFallback`, tested by `CardColorPalette_Find_ToleratesAnyStoredValue`
and `RepoCardViewModel_CardColor_UnknownStoredValue_FallsBackToAutomatic`); and the card's status, status text and
status tooltip are the same before and after a color is chosen
(`AgentControl-RepoCardViewModel-CardColorKeepsStatus`, tested by
`RepoCardViewModel_SetCardColor_DoesNotChangeStatus`).

**RepoCardViewModel_GroupColorFallback_TileFollowsTheGroupUnlessItHasItsOwnColor**: Tested by `RepoCardColorTests.cs`
with settings built in memory that hold a group color. A card without a color of its own, in a group whose color is
stored under another letter case, names the group's color, takes its palette index and style class, still counts as
Automatic (no color of its own) and counts its tile color as chosen
(`RepoCardViewModel_AvatarColorIndex_NoOwnColor_UsesGroupColor`); a card's own color wins over the group's, and going
back to Automatic shows the group's color again (`RepoCardViewModel_AvatarColorIndex_OwnColor_WinsOverGroupColor`); a
repo starred as a favorite keeps its group's color
(`RepoCardViewModel_AvatarColorIndex_FavoriteInColoredGroup_KeepsGroupColor`);
and the palette heading reads `Card color: Automatic (group color Teal)` for a card that follows its group, `Card
color: Automatic` for one without a group and `Card color: Violet` once a color of its own is chosen
(`RepoCardViewModel_CardColorHeading_NoOwnColorInColoredGroup_NamesTheGroupColor`). These cover
`AgentControl-RepoCardViewModel-GroupColorFallback`.

**RepoCardViewModel_Retire_RemovedCardStopsAndReportsNothing**: An upgrade check held at its source is overtaken by
retiring the card; when the source then answers, the card shows no upgrade and no "checking", and neither an error
nor release notes were raised (`AgentControl-RepoCardViewModel-RetiredCardReportsNothing`, tested by
`RepoCardViewModel_Retire_UpgradeCheckStillRunning_PublishesNothingAndRaisesNothing`). A package apply waiting for its
source is canceled by retiring: it ends, the card is idle, nothing was reported and nothing was pinned
(`AgentControl-RepoCardViewModel-RetiredCardReportsNothing` and `-RetireCancelsRunningWork`, tested by
`RepoCardViewModel_Retire_OperationRunning_IsCancelledAndNothingIsReported`). A refresh and an upgrade check on a
retired card read no source and offer no upgrade (`AgentControl-RepoCardViewModel-RetiredCardChecksNothing`, tested by
`RepoCardViewModel_Retire_LaterRefresh_DoesNothing`).

**RepoCardViewModel_PortablePin_FindsTheSupplyingSourceAmongTheUsersSources** (in `RepoCardPortablePinTests.cs`, with
real zip sources, a real NuGet folder feed and, for one test, a real local Git repository, and repos that were really
applied from a zip source so that the pin is what the application writes - it names no source): A source whose alias
differs from the one the pin's author used, delivering the identical files repacked with other release notes, shows no
source problem and names itself on the chip, with a tooltip that names it and has no "pinned source" wording; the pin
stays as it was; when several sources deliver the identical files the first in Settings order supplies them and a
source with that name and version but other files, before it, is passed over; the source that last supplied the package
is accepted by the background check without reading its files (a source that lists the version but cannot deliver it is
still named, while without that cache the same source is not trusted) and is dropped when it is no longer configured.
Sources that offer the version with other files only give a source problem saying that the version now contains
different files; no source offering the version (or no source configured) gives a source problem saying so, with an
older-than-pinned version making no upgrade; a newer version a source offers stays available as an upgrade next to the
problem (the upgrade chip data, the shared command and the agent-file actions) and Upgrade applies it and clears the
problem; and when nothing offers the version and a source could not be read the check is "unknown", not a problem.
The restore before launch of a fresh clone extracts the pinned files from a source with another alias and does not
write the pin, skips a source whose files differ however early it is configured, tries the last supplier first, refuses

- extracting nothing and leaving the pin - when sources offer the version only with other files, says so when no
source offers the version, and remembers the supplier on the card; a pin made from a NuGet folder source is supplied by
a zip source of the same files, and a pin made from a zip is restored at launch from a Git source of the same files
(real repository). A pin with no files identity (an older pin, also a schema 3 pin with the identity of a container,
whose old identity is never a reason to refuse the restore) is served by the source that last supplied it, else the
source the older pin file named when that is configured, else the first source that offers it, on the card and at
launch, and is never refused. This scenario is tested by
`RepoCardViewModel_Refresh_SourceNamedDifferentlyHasIdenticalFiles_NamesSupplierWithoutProblem`,
`RepoCardViewModel_Refresh_SeveralSources_UsesFirstSourceWithIdenticalFilesInSettingsOrder`,
`RepoCardViewModel_Refresh_OnlySourceHasDifferentFiles_ShowsNoMatchingFilesProblem`,
`RepoCardViewModel_Refresh_NoSourceOffersPinnedVersion_ShowsNoSourceOffersProblem`,
`RepoCardViewModel_Refresh_NoSourcesConfigured_ShowsNoSourceOffersProblem`,
`RepoCardViewModel_Refresh_NoSourceOffersPinnedVersionButNewerOffered_ShowsProblemAndStillOffersUpgrade`,
`RepoCardViewModel_Refresh_OnlyDifferentFilesButNewerOffered_ShowsProblemAndStillOffersUpgrade`,
`RepoCardViewModel_Refresh_NothingOffersAndASourceCannotBeRead_IsUnknownNotAProblem`,
`RepoCardViewModel_Refresh_CachedSupplierStillOffersVersion_IsAcceptedWithoutAcquiring`,
`RepoCardViewModel_Refresh_CachedSupplierNoLongerConfigured_IsReplacedByAnotherSource`,
`RepoCardViewModel_Refresh_PinWithoutFilesIdentity_UsesLegacySourceHintWhenConfigured`,
`RepoCardViewModel_Refresh_PinWithoutFilesIdentityAndLegacyHintNotConfigured_UsesFirstOfferingSource`,
`RepoCardViewModel_Refresh_PinWithoutFilesIdentity_LastSupplierWinsOverLegacyHint`,
`RepoCardViewModel_Refresh_PinMadeFromNuGetAndTeammateHasZipSource_IsSuppliedByZip`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_SourceNamedDifferently_RestoresFromIdenticalSourceWithoutWritingPin`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_RepublishedSourceFirst_SkipsItAndRestoresFromMatchingSource`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_SeveralIdenticalSources_PrefersLastSupplierThenSettingsOrder`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinMadeFromZipAndTeammateHasGitSource_RestoresFromGit`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_OnlyOtherFilesAvailable_RefusesWithExplanation`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_NoSourceOffersVersion_ReportsNoSourceOffers`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinWithoutFilesIdentity_UsesLegacyHintThenFirstOfferingSource`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_Schema3PinWithContainerIdentity_SyncsWithoutRefusing` and
`RepoCardViewModel_UpgradeCommand_FromSourceProblem_AppliesNewerVersionAndClearsProblem`, together with
`RepoCardViewModel_RefreshCheap_NoSourceConfigured_ShowsNoSourceOffersProblemAndOffersNoUpgrade`,
`RepoCardViewModel_EnsureAgentFilesSynced_NoSourceDeliversThePinnedFiles_ReturnsFalseWithoutExtracting`,
`RepoCardViewModel_Refresh_LegacyV1PinFile_IsSuppliedByDefaultSource` and
`RepoCardViewModel_Refresh_LegacyV1PinFileAndNoDefaultSource_UsesFirstOfferingSource` in `RepoCardViewModelTests.cs`,
covering `AgentControl-RepoCardViewModel-ResolveByFilesIdentity`, `-PreferLastSupplier`,
`-ResolveRejectsDifferentFiles`, `-ResolveWithoutIdentityByHints`, `-ChipNamesSupplyingSource`,
`-NoSourceOffersProblem`, `-UnresolvedPinExplained`, `-ProblemKeepsUpgradeOffered` and
`-UnreadableSourceIsNotAProblem` (each prefixed `AgentControl-RepoCardViewModel`).

**RepoCardViewModel_PortablePin_UpgradeChecksAcrossSourcesAndRemembersTheSourceUsed**: The upgrade check considers every
configured source that offers the package and the newest version wins (a higher version in another source than the one
that supplies the pinned version is the upgrade); Upgrade applies it from the source that offers it, records the
package, version and the identity of its files (no source) in the pin and remembers the source on the card; when two
sources offer the same newest version the first in Settings order is used; and Change package from another configured
source writes no source and keeps the identity of its files, which are the same files as before. This scenario is
tested by
`RepoCardViewModel_UpgradeCommand_SeveralSources_UsesNewestVersionAcrossSourcesAndRecordsNoSource`,
`RepoCardViewModel_UpgradeCommand_SameNewestVersionInSeveralSources_KeepsSettingsOrder`,
`RepoCardViewModel_Refresh_SamePackageNameInTwoSources_OffersNewestAcrossAllSources` and
`RepoCardViewModel_ApplySelectedPackage_FromOtherSourceWithSameFiles_KeepsIdentityAndRecordsNoSource`, covering
`AgentControl-RepoCardViewModel-UpgradeAcrossSources`. The credentials rules are unchanged and not re-tested here: the
background check never prompts, so a source that needs a sign-in simply cannot be verified there.

**RepoCardViewModel_ContentIdentity_RecordedRefusedConfirmedAndAdopted**: Applying a package (Select Package, or
Upgrade to a newer version) writes the files identity of the package's agent files, computed independently by the test,
into the pin (never a source). Using
real zip sources, after the 1.0.0 zip is republished with other file content: an Upgrade that finds it as the latest
version raises an error saying the files "now contain different files" and that nothing was changed, extracts nothing
and leaves the pin file byte for byte unchanged; the restore of missing managed folders before launch reports a failed
restore (with nobody subscribed to the "Launch anyway or Cancel" question it is raised as an error saying the agent
files were not synced, and the launch outcome is "launch anyway"), creates no folder and leaves the pin file byte for
byte unchanged; selecting the same version raises `ContentChangeConfirmationRequested` (carrying the selection and a
question naming the package), raises no error and changes nothing, and selecting it with the user's confirmation
applies the changed content and records its new identity; selecting it with nobody subscribed to the confirmation is
refused with the same error; selecting the same version from another source that delivers different files asks the same
question and changes nothing, while selecting it from a source that delivers identical files applies without asking and
records that source with the same identity. A pin written without an identity applies silently and has an identity
recorded; a schema 3
pin that recorded the identity of a container (read as having none) is restored at launch without any refusal; an
Upgrade to a newer version records the new version's identity without a warning; the restore at launch of such a pin,
and of an unchanged package, extracts and leaves the pin file untouched; a source whose reader reports no identity
is applied without any warning and the pin then records none. This scenario is tested by
`RepoCardViewModel_ApplySelectedPackage_FirstApply_RecordsFilesIdentityInPin`,
`RepoCardViewModel_UpgradeCommand_NewerVersion_RecordsNewIdentityWithoutWarning`,
`RepoCardViewModel_UpgradeCommand_SameVersionRepublished_RefusesWithoutChangingRepoOrPin`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_SameVersionRepublished_RefusesWithoutExtractingOrWritingPin`,
`RepoCardViewModel_ApplySelectedPackage_SameVersionRepublished_RequestsConfirmationAndChangesNothing`,
`RepoCardViewModel_ApplySelectedPackage_SameVersionFromOtherSource_AsksOnlyWhenFilesDiffer`,
`RepoCardViewModel_ApplySelectedPackage_SameVersionRepublishedAndAccepted_AppliesAndRecordsNewIdentity`,
`RepoCardViewModel_ApplySelectedPackage_SameVersionRepublishedWithoutSubscriber_IsRefused`,
`RepoCardViewModel_ApplySelectedPackage_PinWithoutIdentity_AdoptsIdentityWithoutWarning`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_Schema3PinWithContainerIdentity_SyncsWithoutRefusing`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_PinWithoutIdentity_SyncsSilentlyAndNeverWritesPin`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_UnchangedContent_SyncsAndNeverWritesPin`,
`RepoCardViewModel_EnsureAgentFilesSyncedBeforeLaunch_AgentsMdOfferDeclined_NeverWritesPin` (a package carrying an
`AGENTS.md` template whose offer, raised by the restore, is declined leaves the pin file byte for byte unchanged and
not marked declined, while declining the offer raised by an explicit apply is still recorded, per
`RepoCardViewModel_ApplySelectedPackage_AgentsMdOfferDeclined_RecordsDeclineInPin`) and
`RepoCardViewModel_ApplySelectedPackage_SourceReportsNoIdentity_IsNeverTreatedAsChanged` (in
`RepoCardContentIdentityTests.cs`), covering `AgentControl-RepoCardViewModel-RecordContentIdentity`,
`AgentControl-RepoCardViewModel-RefuseChangedContent`, `AgentControl-RepoCardViewModel-RefuseChangedContentMessage`,
`AgentControl-RepoCardViewModel-ConfirmChangedContent`, `AgentControl-RepoCardViewModel-ApplyConfirmedContent`,
`AgentControl-RepoCardViewModel-RefuseChangeWithoutAsking`, `AgentControl-RepoCardViewModel-AdoptMissingIdentity`,
`AgentControl-RepoCardViewModel-IgnoreMissingSourceIdentity` and
`AgentControl-RepoCardViewModel-LaunchSyncNeverWritesPin`.
The refusal messages (the Upgrade of a republished version and the restore before launch) say that "Change package..."
is how to accept the change and no longer tell the user to delete the pin file; the two refusal tests assert that
(`RepoCardContentIdentityTests.cs`: the message contains `Change package...` and does not contain `.agentcontrol.json`;
the Upgrade refusal also asserts that neither `sha256` nor the recorded hash appears in the message).
Refusing an Upgrade of a republished version is, in the application, reachable only by a race (an Upgrade is offered
only for a version newer than the pin), so this refusal is verified at this unit level only; the confirmation, by
contrast, is reachable through Change package... and is shown end to end in the system verification.

**RepoCardViewModel_ConvertCommittedAgentFiles_AsksStopsTrackingOnlyTrackedFoldersAndAsksToCommit**: Against a real
temporary git repository that tracks the agents and standards folders (and unrelated files, with the templates folder
present only as an untracked folder on disk): applying a package (Select Package) raises
`CommittedFilesConversionRequested` while the card is busy and before the package source was asked to acquire anything,
with a message naming the repo, `in .github/agents, .github/standards.` (not the untracked templates folder) and the
package and version; declining acquires nothing, leaves git's index, the old file, the pin and `.gitignore` untouched,
raises no error and sets a status message saying it was canceled and nothing was changed; agreeing leaves in git's index
only the paths outside the managed folders, replaces the old files with the package's, writes the pin and `.gitignore`,
clears `HasCommittedAgentFiles` (which was `true` before) and sets a status message that contains the success message
and says to commit the change; Upgrade of a pinned repo does the same and names the newer version in its question; with
an index lock present (git cannot remove the folders) the agreed apply raises one error that says nothing was changed
and carries git's `rm --cached` message, leaving the old files, the index, the pin and `.gitignore` unchanged; a package
the extractor refuses after git stopped tracking the folders puts them back into git's index, raises one error and
writes no pin; a repo that tracks nothing under the managed folders is applied with no question, no change to the index
and the plain success message; a file staged after the badge was computed for the same commit is still found, so the
question is asked although the badge was clear; with no subscriber to the question the apply stops with an error saying
confirmation is needed and changes nothing; and in a folder that is not a git repository the package is applied without
a question. This scenario is tested by
`RepoCardViewModel_ApplySelectedPackage_TrackedAgentFolders_AsksBeforeAcquiringAnything`,
`RepoCardViewModel_ApplySelectedPackage_TrackedAgentFoldersDeclined_ChangesNothing`,
`RepoCardViewModel_ApplySelectedPackage_TrackedAgentFoldersAccepted_StopsTrackingThenAppliesPackageAndAsksToCommit`,
`RepoCardViewModel_UpgradeCommand_TrackedAgentFoldersAccepted_StopsTrackingThenUpgrades`,
`RepoCardViewModel_ApplySelectedPackage_UntrackFails_StopsBeforeExtractingAndChangesNothingElse`,
`RepoCardViewModel_ApplySelectedPackage_ExtractFailsAfterUntrack_RestoresGitTracking`,
`RepoCardViewModel_ApplySelectedPackage_NoTrackedAgentFiles_AppliesWithoutAskingOrTouchingGit`,
`RepoCardViewModel_ApplySelectedPackage_BadgeStaleBecauseFilesStagedLater_ChecksGitFreshAndAsks`,
`RepoCardViewModel_ApplySelectedPackage_TrackedAgentFoldersWithoutSubscriber_StopsAndChangesNothing` and
`RepoCardViewModel_ApplySelectedPackage_GitCannotAnswer_AppliesAsBefore` (in `RepoCardCommittedFilesTests.cs`), covering
`AgentControl-RepoCardViewModel-CheckTrackedFoldersFresh`, `-ConfirmBeforeConverting`, `-DeclineConvertChangesNothing`,
`-NeverConvertWithoutAsking`, `-ConvertTrackedFolders`, `-ConvertedRepoStatus`, `-StopWhenUntrackFails`,
`-RestoreTrackingWhenApplyFails` and `-NoConvertWhenNotTracked`. The modal question itself, and that the card stays busy
while it is open, are shown with the real window in the `LauncherUI` subsystem verification.

**RepoCardViewModel_GitSourceAwareness_IconAliasAndTag**: A card whose package a Git source supplies shows the Git
icon and the source's alias beside the package and version; its chip tooltip reads "Agent files: {package} {version}
from source '{alias}' (git repository), tag {tag}." where the tag is the source's tag pattern applied to the pinned
version (never a commit, as a pin records none); a package supplied by a zip source names no tag; and editing the
source's tag pattern changes the tag named. This scenario is tested by
`RepoCardViewModel_SuppliedByGitSource_ShowsGitIconAndAlias`,
`RepoCardViewModel_PackageChipTooltip_GitSource_NamesTagOnly`,
`RepoCardViewModel_PackageChipTooltip_ZipSource_HasNoTag` and
`RepoCardViewModel_PinnedTagName_TagPatternEdited_FollowsTheSourcesPattern`, covering
`AgentControl-RepoCardViewModel-GitSourceAwareness` (icon and alias)
and `AgentControl-RepoCardViewModel-GitSourceTooltip` (the tag). The tag is derived from the source's tag pattern as
configured now, not stored in the pin. The tests use a `FakePackageSourceProvider` standing in for the Git
source and a pin file written for the test, so no Git repository or network is involved.

**RepoCardViewModel_RefreshRelistsSources_NewVersionIsOfferedByEveryKindOfSource**: Against a real local Git
repository (`GitRepositoryFixture`) whose listing is cached by the card's first check, a tag for a newer version is
pushed; a background check still answers from the cache, while the card's Refresh reads the Git source again and
offers the new version as the upgrade; with two Git sources every one of them is read again by a Refresh. A card whose
source is a zip folder or a NuGet source (an in-memory provider that is given a new version after the first listing)
is read again by a Refresh as well, and with a real zip folder that receives a new zip after the first listing a
background check keeps answering from the cache while the card's Refresh offers the new version. A source that is
only a candidate (not the one that supplies the files) is read again too, because a newer version can be in any of
them. This scenario is
tested by `RepoCardViewModel_RefreshAsync_GitSourceNewTagPushedAfterCachedListing_ListsAgainAndOffersNewVersion`,
`RepoCardViewModel_RefreshAsync_SeveralGitSources_ListsEachOfThemAgain`,
`RepoCardViewModel_RefreshAsync_NonGitSource_ListsAgain` and
`RepoCardViewModel_RefreshAsync_ZipFolderGainedVersionAfterListing_OffersUpgradeAfterRefresh`, covering
`AgentControl-RepoCardViewModel-RefreshRelistsSources`.

**RepoCardViewModel_ChangePackage_GitVersionWithOtherFiles_AsksAndAcceptsDeliberately**: When the tag of the pinned
version now delivers other files, choosing the pinned version again (Change package...) asks for confirmation and
changes nothing (no error, no extraction, the pin as it was); with the confirmation it extracts the new content and
records the new identity; and with nobody to ask the refusal advises Change package... and does not tell the user to
edit or delete the pin file. This scenario is tested by
`RepoCardViewModel_ApplySelectedPackage_GitVersionWithOtherFiles_AsksAndChangesNothing`,
`RepoCardViewModel_ApplySelectedPackage_GitVersionWithOtherFilesAccepted_AppliesAndRecordsIdentity` and
`RepoCardViewModel_ApplySelectedPackage_GitVersionWithOtherFilesWithoutSubscriber_AdvisesChangePackage`, covering
`AgentControl-RepoCardViewModel-ConfirmChangedContent`, `-ApplyConfirmedContent` and `-RefuseChangeWithoutAsking`. That
a click on the chip opens Change package... is the chip's binding to the same command and is exercised only end to end.

**RepoCardViewModel_GitTooOld_BackgroundCheckExplainsWithoutSignIn**: When the background check's listing fails because
the installed git is older than the supported version, the card has a package source problem with the explanation as
the message, does not say a sign-in is needed, is a problem status and offers no upgrade. This scenario is tested by
`RepoCardViewModel_RefreshUpgradeStatus_GitTooOld_ShowsSourceProblemWithoutSignIn`, covering
`AgentControl-RepoCardViewModel-GitTooOldProblem` and `AgentControl-RepoCardViewModel-GitTooOldNoUpgrade`. The version
gate itself (git older than the supported minimum, `GitRemoteClient.MinimumGitVersion`, is refused before any
remote command, and a git at the minimum is accepted) is verified in the `GitIntegration` and `AgentPackageManagement`
tests, and the existing `RepoCardGitSourceTests.cs` shows the gate asked first, then `ls-remote`.

**RepoCardViewModel_GitSourceOptions_PromptOnlyForUserStartedWork**: With a Git source configured and a stub as the git
executable (from the settings, or from the startup override when the settings name none), the registry runs git through
that executable; the registry built for work the user started runs git without
`core.askPass=` and with `GCM_INTERACTIVE` left alone, and the registry built for background work runs it with
`GCM_INTERACTIVE=never` and `core.askPass=`, both with `GIT_TERMINAL_PROMPT=0`; the Git cache root is a `git-cache`
folder inside the isolated configuration directory when one is given, and the default (none) otherwise. This scenario is
tested by `RepoCardViewModel_CreateSourceRegistry_GitSource_RunsTheConfiguredOrOverriddenGit`,
`RepoCardViewModel_CreateSourceRegistry_GitSource_PromptsOnlyForUserStartedWork` and
`RepoCardViewModel_GetGitCacheRoot_UsesConfigDirectoryWhenGiven`, covering
`AgentControl-RepoCardViewModel-GitSourceOptions`, `-GitSourcePrompts` and `-GitSourceCacheRoot`.

**RepoCardViewModel_ActionIo_RunsInBackground**: Each card is built with a `GatedBackgroundWorkRunner` (released for
the card's first state read, then closed), and the action is started inside a guard scope of `BlockingCallGuard`,
the record of refused calls read before any `await`. A launch: nothing is started while the work is held and the card
is busy; once released the tool is started once, "Launched." is shown and the launch recorded. An upgrade from 1.0.0 to
2.0.0 from a zip folder: while held, the pin on disk still names 1.0.0 and no release notes were raised; once released
the pin names 2.0.0, the card shows it, the release notes were raised and the `.gitignore` exists. Accepting the
AGENTS.md template: while held the file does not exist; once released it holds the template and the status says so.
Declining it: while held the pin does not record the decline; once released it does, keeping the package name. This
scenario is tested by `RepoCardViewModel_Launch_ShellAndStartRunInBackground`,
`RepoCardViewModel_Upgrade_ApplyIoRunsInBackground`, `RepoCardViewModel_AgentsMdAccept_WritesInBackground` and
`RepoCardViewModel_AgentsMdDecline_SavesPinInBackground`, covering
`AgentControl-RepoCardViewModel-ActionIoInBackground`.

**RepoCardBadge**: A new card shows no badge; while its read is held at the gate the busy badge shows with
"Refreshing..." and goes when the read ends (`RepoCardBadge_NewCard_ShowsNoBadge`,
`RepoCardBadge_RefreshHeld_ShowsBusyBadgeWithRefreshingTextUntilItEnds`); a pull the stub git refuses shows the error
badge whose detail is the whole message and whose accessible name starts with "Failed: ", and the next operation clears
it (`RepoCardBadge_FailedPull_ShowsErrorBadgeWithFullDetailUntilNextOperation`); a message with an address that holds a
password is redacted in the detail and the accessible name (`RepoCardBadge_FailedPull_ErrorDetailIsRedacted`);
`MarkSkipped` shows the skipped badge with the reason as tooltip and accessible name, leaves `LastActionFailed` and
`Status` alone and is cleared by the next operation
(`RepoCardBadge_Skipped_ShowsSkippedBadgeNotErrorUntilNextOperation`), and a blank reason is refused
(`RepoCardBadge_MarkSkipped_BlankReason_ThrowsArgumentException`). This covers
`AgentControl-RepoCardViewModel-StatusBadges`.

**RepoCardClean_Request**: The clean command is not available before the card's state is read, then raises one request
(`RepoCardClean_Command_RaisesRequestOnlyOnceStateIsRead`); the menu text and tooltip count the selection and announce
the change (`RepoCardClean_MenuText_CountsTheSelection`); a card whose refresh is held is busy, so neither a dry run
(`Busy`) nor a clean starts and nothing is handed to the background (`RepoCardClean_BusyCard_DoesNotStart`). This covers
`AgentControl-RepoCardViewModel-CleanRequest`.

**RepoCardClean_Preview**: Against a stub git the dry run returns the entries and the skipped repository without a badge
(`RepoCardClean_Preview_ListsEntriesAndSkippedRepositoriesWithoutBadge`), says "Nothing to clean."
(`RepoCardClean_Preview_NothingToRemove_SaysSo`), turns git's refusal into an error badge with the message, credentials
removed and no `ErrorOccurred` (`RepoCardClean_Preview_GitRefuses_ShowsErrorBadgeWithGitMessage`), refuses a folder with
no `.git` (`RepoCardClean_Preview_NotARepositoryRoot_IsRefusedWithErrorBadge`), and shows the busy badge "Checking what
Clean would remove..." while the job is held at the gate (`RepoCardClean_Preview_ShowsBusyBadgeWhileHeld`). This covers
`AgentControl-RepoCardViewModel-CleanPreview`.

**RepoCardClean_Clean**: A clean held at the gate shows the busy badge "Cleaning..."; when it ends the status is
"Cleaned.", there is no badge and the card is not refreshing
(`RepoCardClean_Clean_Succeeds_ShowsBusyBadgeWhileRunningThenNothing`); a clean git cannot finish shows the error badge
with git's text, raises no dialog, is refreshed, and the next operation clears the badge
(`RepoCardClean_Clean_GitFails_ShowsErrorBadgeAndRefreshes`). This covers `AgentControl-RepoCardViewModel-Clean`.

**RepoCardPullFastForward**: Against real clones: a repo that is behind is pulled, shows no badge and the status "Pulled
1 commit." (`RepoCardPullFastForward_BehindRepo_PullsAndShowsNoBadge`); a repo with an untracked file is skipped with
the badge "Skipped: Uncommitted changes.", no error, nothing changed, and the next operation clears it
(`RepoCardPullFastForward_DirtyRepo_ShowsSkippedBadgeNotErrorUntilNextOperation`); a pull that did not move the branch
re-reads the working tree, so a repo that was cleaned (or dirtied) on disk since the card last read it, and is skipped
for another reason, shows its real working tree rather than a stale "Uncommitted changes" badge
(`RepoCardPullFastForward_RepoCleanedSinceLastRead_SkipShowsCurrentWorkingTree`,
`RepoCardPullFastForward_RepoDirtiedSinceLastRead_SkipShowsCurrentWorkingTree`); a repo whose remote is gone shows the
error badge "Pull failed: ..." (`RepoCardPullFastForward_FetchFails_ShowsErrorBadgeWithGitMessage`); a busy card is
skipped with "Busy with another operation." and nothing is handed to the background
(`RepoCardPullFastForward_BusyCard_IsSkippedWithoutStartingGit`); a busy card that was showing a failure drops the
failure when it is skipped, so only the skipped badge shows
(`RepoCardPullFastForward_BusyCardWithPriorFailure_ShowsOnlySkippedBadge`); the busy badge "Pulling..." shows while the
job is held (`RepoCardPullFastForward_Held_ShowsBusyBadgeWhileQueuedAndRunning`); a pull canceled while held does not
start git, changes nothing and shows no error
(`RepoCardPullFastForward_CanceledBeforeGitStarts_ChangesNothingAndShowsNoError`); a pull canceled while the card still
waits for its held background read, before the pull is queued, is `Canceled` from the operation's outcome with "The
operation was canceled.", pulls nothing and shows no error, skipped or busy badge
(`RepoCardPullFastForward_CanceledWhileStateReadWaits_ReportsCanceledAndPullsNothing`); a pull the card refuses because
its folder is missing is `Skipped` with "This repo's folder could not be found; nothing was done." on the skipped badge
and no error (`RepoCardPullFastForward_FolderMissing_IsSkippedWithTheReason`), and one refused because the card was
removed from the list is `Skipped` with "This repo was removed from the list; nothing was done." and pulls nothing
(`RepoCardPullFastForward_CardRemoved_IsSkippedWithTheReasonAndPullsNothing`). This covers
`AgentControl-RepoCardViewModel-PullFastForwardOnly`.

**RepoCardViewModel_RefreshAsPartOfGroup**: With three cards on a one-slot queue whose first card's background read
holds the slot and whose second card's background read waits, the third card's part of a group's Refresh shows the busy
badge "Refreshing..." and its read goes ahead of the waiting background read; at the end the card is refreshed, not busy
and without an error (`RepoCardViewModel_RefreshAsPartOfGroup_EnqueuedAtUserActionAndShowsBusyBadge`). Two cards that
pin the same package and share one cache, whose listing was dropped once, refreshed in one round read the source once
between them and both offer the version published since
(`RepoCardViewModel_RefreshAsPartOfGroup_TwoCardsShareRound_SourceListedOnce`, `RepoCardGitAwarenessTests.cs`). A card
busy with its own held Refresh is skipped with "Busy with another operation." on a skipped badge, no error badge and
nothing handed to the background (`RepoCardViewModel_RefreshAsPartOfGroup_BusyCard_IsSkippedWithoutReading`). With a git
stub that hangs on `HEAD` and a one-second limit, the result is a failure whose reason ("did not answer within 1
seconds") is the error badge's text
(`RepoCardViewModel_RefreshAsPartOfGroup_GitDoesNotAnswer_ReportsFailedWithErrorBadge`). A refresh canceled while its
read is held at the gate is reported canceled with "The operation was canceled.", no error or busy badge, and the pinned
package's source is never read
(`RepoCardViewModel_RefreshAsPartOfGroup_CanceledBeforeReadStarts_ReportsCanceledWithoutError`). This covers
`AgentControl-RepoCardViewModel-RefreshAsPartOfGroup`.

The group Switch branch tests of the card (`RepoCardSwitchBranchTests.cs`) use a real clone of a local bare remote with
`main` (pin 1.0.0) and `feature` (pin 2.0.0) where git's behavior matters, a `GitStub` with an argument log where the
test must see which git commands ran, and a `GatedBackgroundWorkRunner` where a job must be held in the queue.

**RepoCardViewModel_ReadBranchesForGroup**: On a clone with an untracked file and its background work held at the
gate, the read does not complete while held and, once released, reports `main` as current, `main` as the only local
branch, `origin/feature` as remote and the working tree as not clean, without holding the card busy
(`RepoCardViewModel_ReadBranchesForGroup_ReadsBranchesAndWorkingTreeThroughTheQueue`); after a branch is pushed to the
remote, a read without a fetch does not list it and a read with a fetch does, still on `main` and clean
(`RepoCardViewModel_ReadBranchesForGroup_FetchFirst_SeesBranchPushedMeanwhile`); with the remote's address gone, a read
with a fetch reports "Fetch failed: ..." and still the branches the clone knows
(`RepoCardViewModel_ReadBranchesForGroup_FetchFails_ReportsProblemAndStillReads`); a read given up while its fetch is
held at the gate throws a cancellation and the stub logged no further git call
(`RepoCardViewModel_ReadBranchesForGroup_CanceledWhileWaiting_StartsNoGit`). This covers
`AgentControl-RepoCardViewModel-ReadBranchesForGroup`.

**RepoCardViewModel_SwitchBranchAsPartOfGroup**: A switch to `feature`, known only as `origin/feature`, is `Switched`,
creates a local branch tracking `origin`, and the card shows `feature` and pin 2.0.0 with no badge and no error message
(`RepoCardViewModel_SwitchBranchAsPartOfGroup_RemoteOnlyBranch_SwitchesWithTrackingAndFollowsPin`); with a local
`feature`, the switch is made to it (`..._LocalBranch_SwitchesAndShowsNewBranch`); a switch to `main` is `AlreadyOn`
with the status "Already on 'main'." and no badge (`..._AlreadyOnBranch_ChangesNothingAndCountsAlreadyOn`); with an
untracked file it is skipped with "Uncommitted changes." on the skipped badge, the clone stays on `main`, no `feature`
branch exists and the file is intact (`..._UncommittedChanges_SkipsWithReasonAndChangesNothing`); a branch the clone
does not know is skipped with "No branch 'nope' in this repository." and nothing is created
(`..._BranchMissing_SkipsWithReason`); with a second remote that has the same branches, `feature` is skipped as on
"several remotes (fork, origin)" and nothing is created (`..._SeveralRemotes_SkipsAsAmbiguous`); a stub git that lists
`other` and refuses the switch gives `Failed` with "Could not switch to 'other': ... Nothing was changed." as the error
badge's text and no `ErrorOccurred` (`..._GitRefuses_ShowsErrorBadgeWithoutMessageBox`); a stub git whose refusal
carries a remote URL with a user, a password and a query string and an `Authorization` header gives `Failed` with a
reason that keeps git's words but shows `[redacted]` for the secrets, and neither the reason, the status, the error
badge's text nor any line the card logged (the refusal is logged) holds a secret
(`..._GitRefusesWithCredentials_ShowsAndLogsOnlyRedactedText`); a card busy with its own switch is skipped with "Busy
with another operation." and the stub logged one switch and no branch listing (`..._BusyCard_IsSkippedWithoutGit`); a
switch given up while its job is held at the gate is `Canceled` with "Switch canceled.", no error badge, and the stub
logged neither a branch listing nor a switch (`..._CanceledBeforeGitStarts_ReportsCanceledWithoutError`); a switch
canceled while the card still waits for its held background read, before the job is queued, is `Canceled` from the
operation's outcome with "The operation was canceled.", no error or skipped badge, and the stub logged neither a branch
listing nor a switch (`..._CanceledWhileStateReadWaits_ReportsCanceledWithoutError`); a switch canceled while its job's
live read hangs in the stub's branch listing (the branch exists locally, so the job would switch once the read ended) is
`Canceled` with "Switch canceled.", no error badge, and the stub logged no switch
(`..._CanceledDuringLiveRead_SwitchesNothingAndReportsCanceled`); each name is prefixed
`RepoCardViewModel_SwitchBranchAsPartOfGroup`. The decisions (switched with or without tracking, already on it, and the
three skips) cover `AgentControl-RepoCardViewModel-SwitchBranchAsPartOfGroup`, the refusal with and without credentials
and the busy card cover `AgentControl-RepoCardViewModel-SwitchBranchAsPartOfGroupFailures`, and the three cancellations
cover `AgentControl-RepoCardViewModel-SwitchBranchAsPartOfGroupCancel`.

**RepoCardViewModel_SwitchBranchAsPartOfGroup_OtherEndings**: The remaining ways a card's part of a group's switch can
end, each mapped from the shared switch execution or the operation's outcome (corner cases with no requirement of their
own): a card whose folder is missing is `Skipped` with "This repo's folder could not be found; nothing was done." on the
skipped badge, and the stub logged neither a branch listing nor a switch
(`..._FolderMissing_SkipsWithReasonWithoutGit`); a card removed from the list is `Skipped` with "This repo was removed
from the list; nothing was done." and the stub logged neither (`..._CardRemoved_SkipsWithReasonWithoutGit`); a switch
the stub does not finish within a one-second switch limit is `Failed` with "Switching to 'other' did not finish within 1
second and was stopped; the result is unknown. The card shows what is on disk now." as the error badge's text, no
`ErrorOccurred`, and the stub was asked for the branch and the working tree after the switch
(`..._TimesOut_FailsSayingResultIsUnknown`); with a git executable that does not exist the job's live read cannot run,
so the switch is `Failed` with "Reading the branches failed: ..." on the error badge and no `ErrorOccurred`
(`..._GitCannotBeStarted_FailsWithErrorBadge`); a stub whose branch listing fails is `Failed` with "Reading the branches
failed: ..." naming git's message, and no switch is logged (`..._BranchesCannotBeRead_FailsWithoutSwitching`); a branch
named `-bad`, which git's client refuses to pass, is `Failed` with "Could not switch to '-bad': the branch name is not
valid. Nothing was changed." and no switch is logged (`..._InvalidBranchName_FailsWithoutSwitching`); each name is
prefixed `RepoCardViewModel_SwitchBranchAsPartOfGroup`.

**RepoCardViewModel_OwedUpgradeCheck**: A card pinned to `contoso-agents` 1.0.0, whose one source is an in-memory feed
that also offers 1.1.0, runs an operation through its runner and records the background check's skip from inside it,
while the card is busy. The card raises `UpgradeCheckOwed` once when the operation runs to its end
(`RepoCardViewModel_OwedUpgradeCheck_OperationCompletes_RaisesOwedCheck`), is canceled and shows "The operation was
canceled." (`..._OperationCanceled_RaisesOwedCheck`), is refused by its state check, which recorded the skip, without
running (`..._OperationRefused_RaisesOwedCheck`), or throws, whose exception still reaches the caller with the card free
again (`..._OperationThrows_RaisesOwedCheckAndExceptionReachesCaller`); and when a check started before the skip, held
at the feed's listing, lands during the operation (`..._CheckStartedBeforeSkip_StillRaised`) or a check after the skip
is voided by a read of the repo state (`..._CheckVoidedAfterSkip_StillRaised`). It raises nothing when the operation
checked the card itself after the skip, which then shows the upgrade (`..._CheckFinishedSinceSkip_NotRaised`), when the
card is removed from the list during the operation (`..._CardRetired_NotRaised`), or when the skip was recorded while
the card was idle (`..._MarkedWhileNotBusy_NotRaised`); an operation that does not start because another holds the card
raises nothing, and the holder's end raises it once (`..._OperationNotStarted_NotRaisedUntilHolderEnds`); and a handler
of the event that throws leaves the operation ended normally and the card free
(`..._HandlerThrows_OperationStillEndsNormally`). Each name is prefixed `RepoCardViewModel_OwedUpgradeCheck`. These
cover `AgentControl-RepoCardViewModel-OwedUpgradeCheck`.

**RepoCardLaunchProfileTests**: The launch with arguments and launch profiles is verified in
`RepoCardLaunchProfileTests.cs` with a `FakeAgentToolProcessStarter` and the deterministic shell detector (the Command
shell that ends with the tool), over repos with no pin, so no package is read and no shell is opened.

- **RepoCardViewModel_LaunchCommand_DefaultProfile_AppendsItsArguments** and
  **RepoCardViewModel_LaunchCommand_CustomCommandWithArguments_AppendsArguments**: the default launch profile's
  arguments follow its tool's command, and another profile's after the default changes; a custom-command profile's
  arguments follow its command. Cover
  `AgentControl-RepoCardViewModel-LaunchArguments`.
- **RepoCardViewModel_LaunchCommand_EnvironmentVariableInArguments_LoggedUnexpanded**: with an environment variable set
  in the test process, arguments referencing it as `$env:NAME` reach PowerShell and the log as the reference, and its
  value appears in no log line. Covers `AgentControl-RepoCardViewModel-LaunchArguments`.
- **RepoCardViewModel_LaunchCommand_ResolvedProfile_LaunchesItsToolAndArguments**: a repo with its own custom-command
  profile, a repo in a nested group whose outer group chose a profile, and a repo in no group with a Settings default
  each launch their resolved profile. Covers `AgentControl-RepoCardViewModel-LaunchProfile`.
- **RepoCardViewModel_LaunchWithProfileAsync_OtherProfile_UsedOnceDefaultUnchanged**: launching once with another
  profile and once with a profile that was removed meanwhile (which launches the resolved profile), then plainly,
  launches each once and then the stored default, which never changed. Covers
  `AgentControl-RepoCardViewModel-LaunchOnceWithProfile`.
- **RepoCardViewModel_LaunchWithProfileAsync_CardBusy_NextPlainLaunchUsesResolvedProfile**: a card busy with its own
  refresh (held at the background runner) refuses a launch once with Review and starts nothing; after the refresh ends,
  the next plain launch runs the profile the repo resolves to, not Review. Covers
  `AgentControl-RepoCardViewModel-LaunchOnceWithProfile`.
- **RepoCardViewModel_LaunchWithProfileAsync_RestoreFailsAndUserCancels_NextPlainLaunchUsesResolvedProfile**: for a repo
  whose agent files are missing and cannot be restored, a launch once with another profile that the user cancels starts
  nothing; the next plain launch (answered "Launch anyway") runs the resolved profile's command, not the other one's.
  Covers `AgentControl-RepoCardViewModel-LaunchOnceWithProfile`.
- **RepoCardViewModel_LaunchWithProfileAsync_NullReference_ThrowsArgumentNullException**: a null profile reference is
  refused with `ArgumentNullException` and starts nothing, rather than becoming a plain launch. Covers
  `AgentControl-RepoCardViewModel-LaunchOnceWithProfile`.
- **RepoCardViewModel_SetLaunchProfile_ProfileChosen_ChoiceStoredAndLabelFollows**: a profile chosen is stored,
  the label and the exact tooltip follow and change notifications are raised; an unknown profile is refused; Inherit
  clears it. Covers `AgentControl-RepoCardViewModel-RepoDefaultProfile` and `-LaunchProfile`.
- **RepoCardViewModel_LaunchProfile_RemovedProfile_FallsBackAndMenusMarkCurrent**: a repo whose chosen profile is gone
  launches the Settings default, the drop-down marks it and the default picker marks "Inherit (now: Quick fix)". Covers
  `AgentControl-RepoCardViewModel-LaunchProfile`, `-LaunchOnceWithProfile` and `-RepoDefaultProfile`.
