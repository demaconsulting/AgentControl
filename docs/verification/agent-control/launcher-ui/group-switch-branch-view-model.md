### GroupSwitchBranchViewModel

#### Verification Approach

`GroupSwitchBranchViewModel` is verified with unit tests in `GroupSwitchBranchViewModelTests.cs`. Each test constructs
a real view model over fake repositories whose reads the test answers at once, fails, or holds until it answers them
(a `TaskCompletionSource`) or until their token is canceled, so no git runs and every state is observed at a point the
test controls; each fake records whether every read asked for a fetch and the token it was given. The tests load the
view model, type a filter, select rows, toggle Fetch first and execute the commands, and read the rows, the texts,
`CanSwitch` and the events. That the main window builds the view model over the cards of a group, which read real git,
is verified in the `MainWindowViewModel` unit (`MainWindowViewModelSwitchBranchAllTests.cs`); the dialog as the user
meets it by the headless window tests in `GroupSwitchBranchWindowTests.cs` (`LauncherUI` subsystem).

#### Test Environment

N/A - standard test environment (no window, no files and no processes are involved).

#### Acceptance Criteria

- Every repository is read once per load, all started at once, without a fetch by default; the progress counts each
  read as it ends (`-LoadsEveryRepo`) and no switch is possible until all have ended (`-NoSwitchWhileLoading`).
- A repository whose read fails is named with its reason (credentials removed) and the others are listed.
- The rows list the branches in every repository first, each with its coverage and the number on it, and a partial row's
  tooltip names the repositories that lack it.
- The repositories with uncommitted changes are named as skipped, and the hint says what the selected branch would do.
- The filter lists the matching branches ignoring letter case, says when none matches and selects the only branch left
  that would switch a repository.
- Fetch first is off by default; checking it reads every repository again with a fetch, keeping the selection; a
  failed fetch is named and the branches already known are listed.
- A branch some repositories that were read lack is asked about before the dialog completes, and completes only once
  agreed; a branch every repository has completes at once; a branch with nothing to switch cannot be chosen.
- Cancel completes once with no branch and stops the reads still running.

#### Test Scenarios

**GroupSwitchBranchViewModel_LoadsEveryRepo**: With two repositories held, the load shows "Reading branches... (0 of 2)"
and cannot switch; answering the first shows "(1 of 2)"; answering the second ends the load with two read, no progress
text, the rows `main` and `feature`, the title "Switch branch - Work" and the scope "2 repositories in Work, subgroups
included", and neither read asked for a fetch (`GroupSwitchBranchViewModel_Load_ReadsEveryRepoAndReportsProgress`); with
many repositories whose reads are held, every read has started before any has ended
(`GroupSwitchBranchViewModel_Load_ManyRepos_EveryReadStartsBeforeAnyEnds`). This covers
`AgentControl-GroupSwitchBranchViewModel-LoadsEveryRepo`.

**GroupSwitchBranchViewModel_NoSwitchWhileLoading**: While the reads of a load that is started again (Fetch first) are
still running, `CanSwitch` is `false` and `SwitchCommand` cannot run although a branch is still selected; once the reads
end, the selected branch can be switched to
(`GroupSwitchBranchViewModel_Switch_WhileReadsRunning_CannotSwitchUntilAllEnd`). This covers
`AgentControl-GroupSwitchBranchViewModel-NoSwitchWhileLoading`.

**GroupSwitchBranchViewModel_ReadFailureShown**: One repository answers and one fails with a message holding a URL with
a password: the answered repository's `main` is listed "in all 1", both count as read, and the notes start with "Could
not read Bad: fatal:" without the password (`GroupSwitchBranchViewModel_Load_OneRepoFails_ListsTheOthersAndNamesIt`).
This covers `AgentControl-GroupSwitchBranchViewModel-ReadFailureShown`.

**GroupSwitchBranchViewModel_ListsCoverage**: Three repositories give the rows `main` ("in all 3", "2 on it", tooltip
"In every repository"), `feature` ("in 2 of 3", "1 on it", tooltip "Not in: C") and `hotfix` ("in 1 of 3", nobody on
it), with the accessible texts "main, in all 3, 2 on it" and "hotfix, in 1 of 3"
(`GroupSwitchBranchViewModel_Load_ListsBranchesInAllFirstWithCoverageAndOnBranchTexts`). This covers
`AgentControl-GroupSwitchBranchViewModel-ListsCoverage`.

**GroupSwitchBranchViewModel_UncommittedListed**: With one clean and two dirty repositories that all have `feature`, the
notes say "2 repositories have uncommitted changes and are skipped unless already on the chosen branch: Dirty1,
Dirty2.", the hint is the constant hint until `feature` is selected and then "Switches 1 repository, skips 2."
(`GroupSwitchBranchViewModel_Load_DirtyRepos_AreNamedAsSkipped`); the hint also says how many repositories are on the
selected branch already, between the switched and the skipped count, and ends after "already on it" when nothing is
skipped (`GroupSwitchBranchViewModel_HintText_SomeReposAlreadyOnBranch_SaysAlreadyOnIt` and
`GroupSwitchBranchViewModel_HintText_AlreadyOnBranchNothingSkipped_EndsAfterAlreadyOnIt`). This covers
`AgentControl-GroupSwitchBranchViewModel-UncommittedListed`.

**GroupSwitchBranchViewModel_Filter**: "LOG" lists `feature/Login` and `feature/logout` and selects neither; "rel"
selects `release`; "mai" lists `main`, which every repository is on, and selects nothing; "zzz" lists nothing and says
"No branch matches the filter." (`GroupSwitchBranchViewModel_Filter_MatchesCaseInsensitiveAndSelectsTheOnlyChoice`).
This covers `AgentControl-GroupSwitchBranchViewModel-Filter`.

**GroupSwitchBranchViewModel_FetchFirst**: Fetch first is off after the first load, which lists no `pushed-later`;
checking it reads again with a fetch (the repository saw `false`, then `true`), lists `pushed-later` and keeps `feature`
selected (`GroupSwitchBranchViewModel_FetchFirst_OffByDefaultThenCheckedReadsAgainWithFetch`); a read with a fetch that
failed lists the known branches and the note "A: Fetch failed: could not resolve host."
(`GroupSwitchBranchViewModel_FetchFirst_FetchFails_ShowsProblemAndStillLists`). This covers
`AgentControl-GroupSwitchBranchViewModel-FetchFirst`.

**GroupSwitchBranchViewModel_ConfirmPartial**: Confirming `feature`, which B lacks, asks "Switch 1 repository to
'feature' and skip 1?\n1 does not have the branch: B." and completes nothing until `ConfirmSwitch`, which completes once
with `feature` (a second call adds nothing)
(`GroupSwitchBranchViewModel_Switch_BranchInSomeRepos_AsksBeforeCompleting`); confirming `feature` when the only
repository lacking it, B, also has uncommitted changes still asks "Switch 1 repository to 'feature' and skip 1?\n1 has
uncommitted changes: B." and completes only after `ConfirmSwitch`
(`GroupSwitchBranchViewModel_Switch_BranchMissingOnlyInDirtyRepo_AsksBeforeCompleting`); filtering to `feature`, which
both repositories have, and executing Switch completes with `feature` without a question
(`GroupSwitchBranchViewModel_Switch_BranchInEveryRepo_CompletesWithoutAsking`). This covers
`AgentControl-GroupSwitchBranchViewModel-ConfirmPartial`.

**GroupSwitchBranchViewModel_NothingToSwitch**: Selecting `main`, which both repositories are on ("all on it"), leaves
Switch and its command unavailable, the hint starting with "Nothing to switch", and executing Switch completes nothing
(`GroupSwitchBranchViewModel_Select_BranchEveryRepoIsOn_CannotSwitch`). This covers
`AgentControl-GroupSwitchBranchViewModel-NothingToSwitch`.

**GroupSwitchBranchViewModel_CancelCompletesWithNone**: With a read held, `Cancel` and then the cancel command complete
once with no branch, the read's token is canceled, the load ends without rows and without the loading state
(`GroupSwitchBranchViewModel_Cancel_CompletesWithNoneAndStopsTheReads`). This covers
`AgentControl-GroupSwitchBranchViewModel-CancelCompletesWithNone`.
