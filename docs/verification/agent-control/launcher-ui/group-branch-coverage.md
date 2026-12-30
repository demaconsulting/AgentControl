### GroupBranchCoverage

#### Verification Approach

`GroupBranchCoverage` is verified with unit tests in `GroupBranchCoverageTests.cs`. The unit is pure, so each test
builds the `GitBranchList` values git would report by hand (local branches, remote-tracking branches as
`<remote>/<name>`, the current branch or a detached commit, a clean or dirty working tree), calls `Aggregate`,
`PlanSwitch` or `Preview`, and checks the rows, the decisions and the texts. That the cards and the dialog apply these
rules to what real git reports is verified in the `RepoCardViewModel`, `GroupSwitchBranchViewModel` and
`MainWindowViewModel` units.

#### Test Environment

N/A - standard test environment (no window, no files and no processes are involved).

#### Acceptance Criteria

- A local branch and a remote-tracking branch of the same name are one branch that both repositories have.
- The rows list the branches in every repository that was read first, then by coverage and by name ignoring letter
  case, each with "in all n" or "in k of n", how many repositories are on it ("k on it", "all on it") and the
  repositories that lack it (at most ten, then "and n more"); a repository that could not be read is in no count.
- A repository on the branch is left as it is; uncommitted changes are skipped; a local branch is switched to; a branch
  on exactly one remote is switched to with tracking; on several remotes is skipped as ambiguous naming the remotes; a
  missing branch is skipped; a detached HEAD is switched; letter case matters in a branch name.
- The preview counts what is switched, already on it and skipped (naming the repositories per reason and the
  unreadable ones apart), asks only when a repository that was read lacks the branch, and words the question as
  "Switch k repositories to 'x' and skip s?" with one line per reason; a branch every repository is on has nothing to
  switch.

#### Test Scenarios

**GroupBranchCoverage_MergesLocalAndRemote**: Repository A has a local `main`, repository B knows `main` only as
`origin/main`: the `main` row is "in all 2" with both repositories
(`GroupBranchCoverage_Aggregate_LocalAndRemoteSameName_CountsAsOneBranch`). This covers
`AgentControl-GroupBranchCoverage-MergesLocalAndRemote`.

**GroupBranchCoverage_CoverageTiers**: Three repositories give the rows `main`, `zeta` (both in all three; `zeta` once
only as a remote branch), `Beta` (in two), then `alpha` and `solo` (in one), with the coverage texts "in all 3", "in 2
of 3" and "in 1 of 3" (`GroupBranchCoverage_Aggregate_OrdersBranchesInAllReposFirstThenByCoverageAndName`); `Beta` and
`alpha`, both in all repositories, come as `alpha`, `Beta` (an ordinal order would put `Beta` first)
(`GroupBranchCoverage_Aggregate_SameCoverageMixedLetterCase_OrdersIgnoringCase`); in twelve repositories, eleven on
`main` and one on `feature`, which two have, the `main` row says "11 on it", the `feature` row "1 on it", "in 2 of 12"
and "Not in: r3, ..., r12" (`GroupBranchCoverage_Aggregate_CountsReposOnTheBranchAndNamesReposWithout`); a single
repository on its branch says "all on it" (`GroupBranchCoverage_Aggregate_OnlyRepoOnTheBranch_SaysAllOnIt`); twelve
missing names list ten and "and 2 more" (`GroupBranchRow_MissingText_MoreThanTenReposWithout_NamesTenAndCountsTheRest`),
and a list of names has no "and n more" for 0, 1 and 10 names and one for 11
(`GroupBranchCoverage_ListNames_AroundTheTenNameLimit_AddsAndMoreOnlyBeyondTen`); a repository that could not be read
between two that have `main` leaves `main` "in all 2" and "all on it"
(`GroupBranchCoverage_Aggregate_UnreadableRepo_IsLeftOutOfTheCount`). This covers
`AgentControl-GroupBranchCoverage-CoverageTiers`.

**GroupBranchCoverage_SwitchDecision**: On `main` with uncommitted changes, `main` is "Already on 'main'." with no git
name (`GroupBranchCoverage_PlanSwitch_AlreadyOnBranch_IsNoOp`); with uncommitted changes, a local `feature` is skipped
with "Uncommitted changes." (`GroupBranchCoverage_PlanSwitch_UncommittedChanges_Skips`); a clean repository with a local
`feature` switches to `feature` (`GroupBranchCoverage_PlanSwitch_LocalBranch_SwitchesLocal`); one that knows
`upstream/feature/x` only switches to it with tracking
(`GroupBranchCoverage_PlanSwitch_RemoteOnOneRemote_SwitchesWithTracking`); one that knows `origin/feature` and
`upstream/feature` is skipped naming "(origin, upstream)"
(`GroupBranchCoverage_PlanSwitch_RemoteOnSeveralRemotes_SkipsAsAmbiguous`); one with `Feature` but not `feature` is
skipped with "No branch 'feature' in this repository." (`GroupBranchCoverage_PlanSwitch_BranchMissing_Skips`); a
detached HEAD switches to the local `main` (`GroupBranchCoverage_PlanSwitch_DetachedHead_Switches`). This covers
`AgentControl-GroupBranchCoverage-SwitchDecision`.

**GroupBranchCoverage_Confirmation**: Seven repositories - a local `feature`, a remote-only `feature`, one on `feature`,
one dirty, one without it, one with it on two remotes and one unreadable - give 2 to switch, 1 already on it, the
missing, dirty, ambiguous and unreadable repositories named, 3 skipped, a question, and exactly the text "Switch 2
repositories to 'feature' and skip 3?" followed by one line per reason and "1 is already on it."
(`GroupBranchCoverage_Preview_BranchInSomeRepos_CountsAndAsksToSkipTheRest`); a branch both repositories have needs no
question, and `main`, which both are on, has nothing to switch
(`GroupBranchCoverage_Preview_BranchInEveryRepo_AsksNothing`); a branch whose only repository without it also has
uncommitted changes, so it is listed under them and not as missing, still asks "Switch 1 repository to 'feature' and
skip 1?" (`GroupBranchCoverage_Preview_EveryRepoLackingBranchIsDirty_StillAsks`). This covers
`AgentControl-GroupBranchCoverage-Confirmation`.

**GroupBranchCoverage_ArgumentValidation**: Every public method refuses a missing list, snapshot or row with an
`ArgumentNullException` (`GroupBranchCoverage_PublicMethods_NullArgument_ThrowArgumentNullException`), and planning or
previewing a switch to a blank branch name throws an `ArgumentException`
(`GroupBranchCoverage_PlanSwitchAndPreview_BlankBranchName_ThrowArgumentException`). This covers
`AgentControl-GroupBranchCoverage-ArgumentValidation`.
