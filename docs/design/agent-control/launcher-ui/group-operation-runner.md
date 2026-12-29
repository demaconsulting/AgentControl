### GroupOperationRunner

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`GroupOperationRunner` runs the operations that act on many repo cards at once - the clean of the selected cards and a
group's Pull all, Refresh and Switch branch - so that the orchestration they share is written once and kept out of the
main window's view model. Its single responsibility is the run of an operation over a set of cards that its caller has
already chosen: starting every card's part at once, isolating one card's failure, showing the progress with a Cancel
button in the global progress strip, canceling every card's part when asked, reading each package source once for an
operation whose cards read them, and counting what the cards report into the operation's summary. Which cards an
operation acts on (the groups, their subtrees, the list order) and how the summary is presented stay with
`MainWindowViewModel`; what each card does is `RepoCardViewModel`'s. Its behavior is specified by the unit requirements
`AgentControl-GroupOperationRunner-CleanPlan`, `-CleanRun`, `-Progress`, `-Cancel`, `-FailureIsolation`,
`-SharedSourceReads` and `-Summaries` (each prefixed `AgentControl-GroupOperationRunner`), and it contributes to
`AgentControl-LauncherUI-CleanRepo`, `-PullAllGroup`, `-RefreshAllGroup` and `-SwitchBranchGroup`.

#### Data Model

All in `GroupOperationRunner.cs`:

**Fields** (set by the constructor; the first four never change): `_progress` (`GlobalProgressViewModel`, the strip),
`_packageVersionCache` (`PackageVersionCache`, shared by every card), `_beginSourceReads`
(`Func<SourceFailureMemo>`) and `_endSourceReads` (`Action<SourceFailureMemo>`), the owner's source-read scope;
`_running` (`List<CancellationTokenSource>`, the cancellations of the operations shown in the strip that are going;
guarded by the lock `_runningGate`) and `_stopped` (`bool`, set by `Stop` under `_runningGate`, where an operation
checks it before registering; volatile, so a read outside the lock is never cached).
**Threading**: every member is called on the UI thread. A card's part may do its work on another thread, but
`RunOnEveryCardAsync` awaits each part without `ConfigureAwait(false)`, so the rest of that card's continuation - and
with it `cardFinished` and its report to the strip - resumes on the caller's synchronization context, the UI thread
(`GlobalProgressViewModel` may only be changed there). Should a caller have no single-threaded context (a test runner
whose context posts each continuation to the thread pool), two operations can end on different threads at once; the
strip and `_running` are therefore guarded by locks, so their lists are never corrupted.
Invariant: an operation's cancellation is in `_running` exactly while its strip entry exists.

**GroupOperationProgress** (record): `Verb` and `CancelDescription` - how an operation shows in the strip. Three
private static instances: "Pulling" / "Cancel pulling repositories", "Refreshing" / "Cancel refreshing repositories",
"Switching" / "Cancel switching repositories", each with the tooltip that says what stopping does.

**CleanPlanItem** (record): `Card`, `Entries` (what Clean would remove, never empty), `SkippedRepositories`.
**CleanPlan** (record): `Items`, `Busy`, `Unchecked`, `CheckedCount`; derived `IsEmpty` and `EntryCount`.

**PullAllSummary** / **RefreshAllSummary** / **SwitchBranchAllSummary** (records): the count of each outcome
(`Pulled`, `UpToDate`, `Skipped`, `Failed`, `Canceled`; `Refreshed`, `Skipped`, `Failed`, `Canceled`; and, with the
`BranchName`, `Switched`, `AlreadyOn`, `Skipped`, `Failed`, `Canceled`), the problems in card order
(`PullAllProblem`, `RefreshAllProblem`, `SwitchBranchAllProblem`: `RepoName`, `Kind`, `Reason`), derived `Total` and,
for Refresh and Switch branch, `HasProblems`. `ToText` words the counts - ", canceled c" only when there are any - then
the problems. **GroupActionSummaryText** (static class): `AppendProblems` appends at most ten problems
(`MaximumListedProblems`), one per line as "- repo: reason", then "... and n more." when there are more.

#### Key Methods

**Constructor** (`progress`, `packageVersionCache`, `beginSourceReads`, `endSourceReads`): stores the four explicit
dependencies; a null one is an `ArgumentNullException`.

**RunWithProgressAsync** (internal, generic over the card result; `cards`, `display`, `runOnCard`, `describeFailure`,
`describeCanceled`, `CancellationToken`): The core of Pull all, Refresh and Switch branch. It links the caller's token
into its own `CancellationTokenSource` and, holding `_runningGate`, checks `_stopped`: once the runner was stopped the
operation is refused - no strip operation, no card's part, every card getting `describeCanceled()` in card order -
otherwise it adds the source to `_running` under the same lock, so an operation is either canceled by `Stop` or refused,
never started after it. It then begins a strip operation "{verb} n repositories..." whose Cancel
cancels that source (named by `display.CancelDescription`), reports "(0 of n)" unless the runner was stopped, and runs
`RunOnEveryCardAsync` with a
`cardFinished` callback that counts the finished cards with `Interlocked.Increment` (harmless on the UI thread, and safe
for a caller without a synchronization context) and reports "(k of n)" unless the runner was stopped
(`AgentControl-GroupOperationRunner-Progress`, `-Cancel`). In `finally` it disposes the strip
operation and removes the source from `_running`. Returns each card with its result in card order.

**RunOnEveryCardAsync** (private static): Starts `runOnCard(card, token)` for every card together (the shared refresh
queue, not this method, limits the git processes) and awaits all of them; an exception that escapes a card's part
(other than `OutOfMemoryException`) becomes that card's `describeFailure(exception)` result, so one card's failure never
stops another, and `cardFinished` is called for each card however its part ended
(`AgentControl-GroupOperationRunner-FailureIsolation`).

**RunWithSharedSourceReadsAsync** (internal, generic over the result; `cards`, `run`): The source-read setup of Refresh
and Switch branch. Before its first await it calls `_beginSourceReads()` (the owner counts the scope as a background
check in flight and registers the returned memo), creates one `PackageSourceReadRound` over that memo, invalidates the
`PackageVersionCache` once when there is at least one card and the runner was not stopped (a stopped runner's operation
is refused and reads nothing) - never once per card - and awaits `run(round)`; in `finally`
it disposes the round and calls `_endSourceReads(memo)` (`AgentControl-GroupOperationRunner-SharedSourceReads`).

**PullAllAsync** (`cards`, `CancellationToken`): `RunPullAllAsync` with each card's `PullFastForwardOnlyAsync`.
**RunPullAllAsync** (internal; `cards`, `pullCard`, `CancellationToken`): `RunWithProgressAsync` with the Pull all
wording and the given card part, an escaped exception becoming `Failed` with `SecretRedactor.SafeMessage` and a card of
an operation refused after `Stop` becoming `Canceled` with "Canceled." (likewise for Refresh and Switch branch); then a
`PullAllSummary` counted per kind (`CountByKind`) with the skipped, failed and canceled cards as problems.

**RefreshAllAsync** (`cards`, `CancellationToken`): `RunRefreshAllAsync` with each card's
`RefreshAsPartOfGroupAsync(round)`. **RunRefreshAllAsync** (internal; `cards`, `refreshCard`, `CancellationToken`):
`RunWithProgressAsync` with the Refresh wording inside `RunWithSharedSourceReadsAsync`, the given card part getting the
round; then a `RefreshAllSummary` with every card that was not refreshed as a problem.

**SwitchBranchAllAsync** (`cards`, `branchName`, `CancellationToken`): `RunSwitchBranchAllAsync` with each card's
`SwitchBranchAsPartOfGroupAsync(branchName, round)`. **RunSwitchBranchAllAsync** (internal; `cards`, `branchName`,
`switchCard`, `CancellationToken`): As `RunRefreshAllAsync`, with the Switch branch wording; then a
`SwitchBranchAllSummary` with the skipped, failed and canceled cards as problems
(`AgentControl-GroupOperationRunner-Summaries` for the wording of the three summaries).

The three internal `Run...Async` methods take the card part as a delegate so that the strip wording, the counting, the
problem lists and the failure mapping can be unit tested with stand-in card parts; the public methods only supply the
real card method.

**PrepareCleanAsync** (static; `cards`, `CancellationToken`): `RunOnEveryCardAsync` without the strip (the user waits
for the confirmation), each card's `PreviewCleanAsync` (an unexpected exception counts as a failed dry run), sorted into
a `CleanPlan`: the cards with entries, the busy ones, and the ones whose dry run failed or did not run; a card with
nothing to remove drops out and says so itself (`AgentControl-GroupOperationRunner-CleanPlan`). Static because it needs
no runner state.

**RunCleanAsync** (static; `plan`, `CancellationToken`): Runs every item's `CleanAsync` and waits for all; a card never
throws for a failure of its own, so one repo's failure does not stop another
(`AgentControl-GroupOperationRunner-CleanRun`).

**Stop**: Holding `_runningGate`, sets `_stopped` and cancels every source in a copy of `_running` (an operation checks
`_stopped` and registers its source under the same lock, so none starts after the stop; an operation
removes its source under the lock before disposing it, so no disposed source is canceled; a part that ends inline
removes its source from the list meanwhile, which is why a copy is walked), so the window's closing gives up every card
part that waits, while a pull or a switch git has started, or a read that has started, finishes.

**CountByKind** (private static): Groups the results by their kind into a dictionary; a kind no card ended with is
absent and reads as zero.

The point where a card's part has ended (`cardFinished`) is the one place every group operation passes through per card;
an "operation on this card finished" notification for a later need would be raised there.

#### Error Handling

Argument validation throws `ArgumentNullException` (null cards, plan, display, delegates or dependencies) and
`ArgumentException` (a blank branch name). A card's part that throws is that card's result, not an exception of the
operation. An exception thrown by `run` in `RunWithSharedSourceReadsAsync` propagates after the round was disposed and
the scope ended. The strip operation is always ended, however the operation ends.

#### Dependencies

- **RepoCardViewModel** (`LauncherUI`) - each card's part: `PreviewCleanAsync`, `CleanAsync`,
  `PullFastForwardOnlyAsync`, `RefreshAsPartOfGroupAsync`, `SwitchBranchAsPartOfGroupAsync`, and `RepoName` for the
  problems; its result types (`CleanPreviewResult`, `PullAllCardResult`, `RefreshAllCardResult`,
  `SwitchBranchAllCardResult`).
- **GlobalProgressViewModel** (`LauncherUI`) - `Begin` an operation with a Cancel action and its description, `Report`
  the count, `Dispose` it.
- **PackageSourceReadRound** (`AgentPackageManagement` subsystem) - the round a Refresh's or Switch branch's cards
  share.
- **PackageVersionCache**, **SourceFailureMemo** (`AgentPackageManagement` subsystem) - `Invalidate` once per Refresh or
  Switch branch; the memo type of the owner's scope.
- **SecretRedactor** (`PackageCredentials` subsystem) - makes the message of a card's unexpected failure safe to show.

#### Callers

- **MainWindowViewModel** (`LauncherUI`) - creates the runner over `GlobalProgress`, its package-version cache and its
  `BeginSharedSourceReads` / `EndSharedSourceReads`; calls `PullAllAsync`, `RefreshAllAsync` and `SwitchBranchAllAsync`
  with the cards it resolved and presents the summaries; calls `Stop` when it is disposed.
- **MainWindow** (code-behind) - calls `PrepareCleanAsync` and `RunCleanAsync` for the cards of a card's "Clean..."
  request, around the confirmation `MainWindowViewModel` words.
