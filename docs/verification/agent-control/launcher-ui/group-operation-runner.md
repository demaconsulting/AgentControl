### GroupOperationRunner

#### Verification Approach

`GroupOperationRunner` is verified with unit tests in `GroupOperationRunnerTests.cs`. The orchestration (the progress
in the strip, the cancellation, a card's failure, stopping, the shared source-read scope) is tested through
`RunWithProgressAsync` and `RunWithSharedSourceReadsAsync` with stand-in card parts: delegates held by task sources the
test completes, or waiting for their token, over real `RepoCardViewModel` instances that never read their folder, and a
real `GlobalProgressViewModel` whose text, Cancel button and activity are observed. The owner's source-read scope is
two recording delegates, and the cache drop is observed on a real `PackageVersionCache` over an in-memory
`FakePackageSourceProvider` that counts its listings. The clean plan and run use real cards over empty folders with a
`.git` folder whose git is a `GitStub` answering `clean -n` and `clean -f` with canned text, and a
`GatedBackgroundWorkRunner` to hold a card busy. The three operations are tested through their internal seams
(`RunPullAllAsync`, `RunRefreshAllAsync`, `RunSwitchBranchAllAsync`, which the public methods call with the real card
method) with stand-in card parts that return each outcome or throw: the strip's wording and Cancel name, the counts,
the problem lists in card order (with the first-ten limit) and the redacted failure reason. That the strip is changed
only on the UI thread is tested by running a Pull all on a stand-in UI thread (a dedicated thread with its own
`SynchronizationContext`, like the application's dispatcher) whose card parts finish on thread-pool threads, recording
the thread of every change of the strip. The summaries' wording is also tested on summary records built by hand. That
Pull all, Refresh and Switch branch run the right card parts over the cards of the right groups is verified end to end
in the `MainWindowViewModel` unit, whose tests run through its real runner.

#### Test Environment

The clean tests start the `GitStub` script, so the class is in the `RealProcess` collection; otherwise the standard
test environment.

#### Acceptance Criteria

- Every card's part starts at once; the strip shows "{verb} n repositories... (0 of n)" with a Cancel button named
  after the operation, counts each card as it finishes and is idle again at the end; the results are in card order.
- Pull all, Refresh and Switch branch show "Pulling", "Refreshing" and "Switching" with the Cancel buttons "Cancel
  pulling repositories", "Cancel refreshing repositories" and "Cancel switching repositories".
- The strip is changed only on the thread of the caller's synchronization context, even when every card's part
  finishes on another thread.
- The strip's Cancel, the caller's token and `Stop` each cancel every card's part; after `Stop` no finished card is
  counted in the strip, and an operation started after `Stop` shows nothing in the strip, runs no card's part, counts
  every card canceled and keeps the cached listings.
- A card whose part throws gets the described failure while the others run to their end; in Pull all, Refresh and
  Switch branch it is counted as failed with its reason, any secret removed.
- An operation that reads the package sources begins one source-read scope before its round runs, uses the scope's memo
  in its round, drops the cached listings once (not at all for no card) and ends the scope, also when it throws.
- The clean plan lists the repos with something to remove, the busy ones and the ones that could not be checked; the
  clean cleans every planned repo and isolates a failure.
- Each operation counts every outcome and lists the repos that were not simply done, in card order with their reasons.
- Each summary's text gives the counts (the canceled ones only when there are any; the branch for Switch branch), at
  most ten problems with their reasons and how many more.

#### Test Scenarios

**GroupOperationRunner_Progress**: Two cards held by task sources both start at once; the strip is active, cancelable,
shows "Testing 2 repositories... (0 of 2)" and the Cancel name "Cancel testing repositories"; when the second card
finishes it shows "(1 of 2)"; when both have finished the strip is idle and the results are "first", "second" in card
order (`GroupOperationRunner_RunWithProgress_ShowsCountWithCancelAndEndsWhenEveryCardFinished`). While their held
stand-in parts run, a Pull all of five cards shows "Pulling 5 repositories... (0 of 5)" with "Cancel pulling
repositories" (`GroupOperationRunner_PullAll_StandInParts_ShowsPullingAndCountsEveryOutcome`), a Refresh of four cards
"Refreshing 4 repositories... (0 of 4)" with "Cancel refreshing repositories"
(`GroupOperationRunner_RefreshAll_StandInParts_ShowsRefreshingAndCountsEveryOutcome`) and a Switch branch of five cards
"Switching 5 repositories... (0 of 5)" with "Cancel switching repositories"
(`GroupOperationRunner_SwitchBranchAll_StandInParts_ShowsSwitchingAndCountsEveryOutcome`), each strip idle at the end. A
Pull all of three cards started on a stand-in UI thread, whose parts each end on a thread-pool thread, changes the strip
only on the stand-in UI thread (`GroupOperationRunner_PullAll_PartsFinishOffTheUiThread_ReportsToTheStripOnTheUiThread`;
it fails when the runner's await of a card's part is given `ConfigureAwait(false)`). Sixty-four one-card operations
begun on thread-pool threads, with no single-threaded context, whose parts have all started and are then released at
once while the runner is stopped, each end with their card's result and leave the strip idle with no cancelable
operation (`GroupOperationRunner_RunWithProgress_OperationsEndOnDifferentThreads_StripStaysConsistent`; it fails
intermittently with an `ArgumentOutOfRangeException` when the strip's list of operations is not guarded). This covers
`AgentControl-GroupOperationRunner-Progress`.

**GroupOperationRunner_Cancel**: Three cards waiting for their token all end canceled when the strip's Cancel is
pressed, and the strip is idle (`GroupOperationRunner_RunWithProgress_CancelInStrip_CancelsEveryCardsToken`); two cards
end canceled when the caller's token is canceled
(`GroupOperationRunner_RunWithProgress_CallerCancels_CancelsEveryCardsToken`); two operations going at once on a
stand-in UI thread both end canceled when the runner is stopped, the strip never shows a finished count after the stop
and is idle at the end (`GroupOperationRunner_Stop_CancelsRunningOperationsAndReportsNoMoreProgress`); an operation of
two cards started on a stand-in UI thread after the runner was stopped changes nothing in the strip, runs neither
card's part and gives both cards the canceled result in card order
(`GroupOperationRunner_Stop_OperationStartedAfterwards_IsRefusedWithoutProgressOrCardParts`); and a Pull all, a Refresh
and a Switch branch of two cards started after the stop run no part, each count canceled 2 (and nothing else) with
"Canceled." as each problem's reason, leave the strip idle and the cached listing answered from the cache
(`GroupOperationRunner_Stop_GroupOperationsStartedAfterwards_CountEveryCardCanceled`). This covers
`AgentControl-GroupOperationRunner-Cancel`.

**GroupOperationRunner_FailureIsolation**: Of three cards, the middle one's part throws "boom": the results are "done",
"failed: boom", "done" and the strip is idle at the end
(`GroupOperationRunner_RunWithProgress_OneCardThrows_GetsDescribedFailureAndOthersComplete`). In each of Pull all,
Refresh and Switch branch, a card whose stand-in part throws with a URL carrying a password is counted as failed with
a reason that names the host but not the password, while every other card ends with its own outcome (the three
`..._StandInParts_...` tests). This covers `AgentControl-GroupOperationRunner-FailureIsolation`.

**GroupOperationRunner_SharedSourceReads**: With a cached listing, an operation over one card has begun exactly one
scope (and ended none) when its round runs, its round's memo is the scope's, it ends the same scope once, and its two
reads of the listing read the source once
(`GroupOperationRunner_RunWithSharedSourceReads_BeginsOneScopeDropsListingsOnceAndEndsIt`); an operation over no card is
answered from the cache (`GroupOperationRunner_RunWithSharedSourceReads_NoCards_KeepsTheCachedListings`); an operation
that throws still ends its scope once and the exception reaches the caller
(`GroupOperationRunner_RunWithSharedSourceReads_OperationThrows_StillEndsTheScope`). This covers
`AgentControl-GroupOperationRunner-SharedSourceReads`.

**GroupOperationRunner_CleanPlan**: Two cards over a stub git that lists two entries each give a plan of two items with
four entries and no busy or unchecked card
(`GroupOperationRunner_PrepareClean_SelectedCards_PlansEveryRepoWithEntries`); a stub that lists nothing gives an empty
plan and "Nothing to clean." on each card (`..._NothingToClean_ReturnsEmptyPlanAndCardsSaySo`); a refusing git lists
both cards as unchecked, each with an error badge (`..._GitRefuses_ListsCardsAsUncheckedWithErrorBadge`); a card busy
with a held refresh is listed as busy (`..._BusyCard_IsListedAsBusy`); each name is prefixed
`GroupOperationRunner_PrepareClean`. This covers `AgentControl-GroupOperationRunner-CleanPlan`.

**GroupOperationRunner_CleanRun**: Three planned cards over a stub git are all cleaned ("Cleaned.", no badge)
(`GroupOperationRunner_RunClean_SelectionOfCards_CleansAll`); when the middle one is not a repository root it shows an
error badge naming that and the other two are still cleaned
(`GroupOperationRunner_RunClean_OneRepoFails_OthersStillClean`). This covers
`AgentControl-GroupOperationRunner-CleanRun`.

**GroupOperationRunner_Summaries**: A Pull all summary with twelve skipped repos starts "Pulled 3, up to date 5, skipped
12, failed 0.", lists `repo10` but not `repo11` and ends "... and 2 more."
(`GroupOperationRunner_PullAllSummary_ToText_ListsAtMostTenProblems`); a Refresh summary with eleven failed repos has
problems, starts "Refreshed 2, skipped 0, failed 11." and ends "... and 1 more."
(`GroupOperationRunner_RefreshAllSummary_ToText_ListsAtMostTenProblems`); a Switch branch summary to `main` with two
canceled repos starts "Switched 3 to 'main', already on 1, skipped 12, failed 0, canceled 2." and ends "... and 2 more."
(`GroupOperationRunner_SwitchBranchAllSummary_ToText_ListsCountsAndAtMostTenProblems`). Run with one stand-in card per
outcome, Pull all counts pulled 1, up to date 1, skipped 1, failed 1, canceled 1 and lists the skipped, failed and
canceled repos in card order with their kinds and reasons; Refresh counts refreshed 1, skipped 1, failed 1, canceled 1,
has problems and lists the three repos not refreshed; Switch branch to `main` names the branch, counts switched 1,
already on 1, skipped 1, failed 1, canceled 1, has problems and lists the three repos left alone; no summary text shows
the password (the three `..._StandInParts_...` tests). Run over twelve cards that all end skipped or failed, each
operation lists all twelve as problems and its text names `card-01` to `card-10` with the reason, not `card-11` or
`card-12`, and ends "... and 2 more." (`GroupOperationRunner_PullAll_TwelveSkipped_SummaryListsFirstTen`,
`GroupOperationRunner_RefreshAll_TwelveFailed_SummaryListsFirstTen`,
`GroupOperationRunner_SwitchBranchAll_TwelveSkipped_SummaryListsFirstTen`). This covers
`AgentControl-GroupOperationRunner-Summaries`.
