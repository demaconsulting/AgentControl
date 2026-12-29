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
`GatedBackgroundWorkRunner` to hold a card busy. The summaries' wording is tested on summary records built by hand.
That Pull all, Refresh and Switch branch run the right card parts over the cards of the right groups is verified end to
end in the `MainWindowViewModel` unit, whose tests run through its real runner.

#### Test Environment

The clean tests start the `GitStub` script, so the class is in the `RealProcess` collection; otherwise the standard
test environment.

#### Acceptance Criteria

- Every card's part starts at once; the strip shows "{verb} n repositories... (0 of n)" with a Cancel button named
  after the operation, counts each card as it finishes and is idle again at the end; the results are in card order.
- The strip's Cancel, the caller's token and `Stop` each cancel every card's part; after `Stop` no finished card is
  counted in the strip.
- A card whose part throws gets the described failure while the others run to their end.
- An operation that reads the package sources begins one source-read scope before its round runs, uses the scope's memo
  in its round, drops the cached listings once (not at all for no card) and ends the scope, also when it throws.
- The clean plan lists the repos with something to remove, the busy ones and the ones that could not be checked; the
  clean cleans every planned repo and isolates a failure.
- Each summary's text gives the counts (the canceled ones only when there are any; the branch for Switch branch), at
  most ten problems with their reasons and how many more.

#### Test Scenarios

**GroupOperationRunner_Progress**: Two cards held by task sources both start at once; the strip is active, cancelable,
shows "Testing 2 repositories... (0 of 2)" and the Cancel name "Cancel testing repositories"; when the second card
finishes it shows "(1 of 2)"; when both have finished the strip is idle and the results are "first", "second" in card
order (`GroupOperationRunner_RunWithProgress_ShowsCountWithCancelAndEndsWhenEveryCardFinished`). This covers
`AgentControl-GroupOperationRunner-Progress`.

**GroupOperationRunner_Cancel**: Three cards waiting for their token all end canceled when the strip's Cancel is
pressed, and the strip is idle (`GroupOperationRunner_RunWithProgress_CancelInStrip_CancelsEveryCardsToken`); two cards
end canceled when the caller's token is canceled
(`GroupOperationRunner_RunWithProgress_CallerCancels_CancelsEveryCardsToken`); two operations going at once both end
canceled when the runner is stopped, the strip never shows a finished count after the stop and is idle at the end
(`GroupOperationRunner_Stop_CancelsRunningOperationsAndReportsNoMoreProgress`). This covers
`AgentControl-GroupOperationRunner-Cancel`.

**GroupOperationRunner_FailureIsolation**: Of three cards, the middle one's part throws "boom": the results are "done",
"failed: boom", "done" and the strip is idle at the end
(`GroupOperationRunner_RunWithProgress_OneCardThrows_GetsDescribedFailureAndOthersComplete`). This covers
`AgentControl-GroupOperationRunner-FailureIsolation`.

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
(`GroupOperationRunner_SwitchBranchAllSummary_ToText_ListsCountsAndAtMostTenProblems`). This covers
`AgentControl-GroupOperationRunner-Summaries`.
