### GroupBranchCoverage

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`GroupBranchCoverage` holds the rules of a repo group's "Switch branch", so the group branch dialog and the cards apply
exactly the same rules and the rules are verified on their own. Its single responsibility is to turn what live reads of
the group's repositories found into answers: one row per branch name with how far it reaches across the group, the
decision of what the switch does with one repository, and the preview of a switch to one branch with the question the
user is asked when part of the group would be left behind. It is pure - no git, no I/O, no user interface - and
stateless. Its behavior is specified by the unit requirements `AgentControl-GroupBranchCoverage-MergesLocalAndRemote`,
`-CoverageTiers`, `-SwitchDecision`, `-Confirmation` and `-ArgumentValidation` (each prefixed
`AgentControl-GroupBranchCoverage`), and it
contributes to `AgentControl-LauncherUI-SwitchBranchGroup` and `AgentControl-LauncherUI-GroupSwitchBranchDialog`.

#### Data Model

All in `GroupBranchCoverage.cs`:

**RepoBranchSnapshot** (record): `Branches` (the `GitBranchList` git reported: current branch or detached commit, local
branches, remote-tracking branches that have no local twin), `IsWorkingTreeClean` (`git status --porcelain` printed
nothing; untracked files count as changes, the same rule as Pull all) and `FetchProblem` (why a fetch asked for before
the read failed, redacted, or `null`).

**GroupRepoBranches** (record): `RepoName` and either `Snapshot` (the read worked) or `ReadProblem` (why it failed).

**GroupBranchRow** (record): `Name`, `ReadCount` (the repositories that were read), `OnBranchCount` (those with the
branch checked out), `ReposWith` and `ReposWithout` (names, in group order). Derived: `IsInAll` (nobody lacks it),
`CoverageText` (`in all 12` or `in 7 of 12`), `OnBranchText` (empty, `2 on it` or `all on it`) and `MissingText`
(`Not in: A, B, C`, at most ten names then `and n more`, empty for a branch in every repository).

**GroupSwitchPlanKind** (enum): `AlreadyOn`, `SwitchLocal`, `SwitchRemote`, `SkipUncommittedChanges`, `SkipMissing`,
`SkipAmbiguous`. **GroupSwitchPlan** (record): `Kind`, `GitName` (the local name for `SwitchLocal`, the remote-tracking
`<remote>/<name>` for `SwitchRemote`, otherwise `null`), `Reason` (the user's sentence) and derived `Switches`.

**GroupSwitchPreview** (record): `BranchName`, `ToSwitch`, `AlreadyOn`, and the names of the repositories that are
`Missing` the branch, have `Uncommitted` changes, have it on several remotes (`Ambiguous`) or were `Unreadable`, and
`LackingBranch`, how many repositories that were read lack the branch whatever else is true of them (a repository with
uncommitted changes is listed under `Uncommitted` even when it also lacks the branch). Derived: `HasWork`
(`ToSwitch > 0`), `NeedsConfirmation` (`LackingBranch > 0`, so decided by the branch's coverage alone), `SkipCount`
(missing, uncommitted and ambiguous) and `ConfirmationText`.

#### Key Methods

**Aggregate(repos)**: For each repository that was read, the set of its local branch names and the names of its
remote-tracking branches (`origin/main` is `main`), compared exactly, letter case included, as git does; a repository
that could not be read is left out of every count, so "in all" means every repository that was read
(`AgentControl-GroupBranchCoverage-MergesLocalAndRemote`). One `GroupBranchRow` per name, ordered by the number of
repositories that have it, most first - so the branches in every repository come first - then by name ignoring letter
case, then exactly (`AgentControl-GroupBranchCoverage-CoverageTiers`).

**PlanSwitch(snapshot, branchName)**: In this order: the current branch is the name: `AlreadyOn` (`Already on 'x'.`),
even with uncommitted changes, since nothing would change; the working tree is not clean: `SkipUncommittedChanges`
(`Uncommitted changes.`), because a switch could carry the changes onto another branch or be refused part-way; a local
branch of the name: `SwitchLocal`; remote-tracking branches of the name (only listed when no local twin exists, see
`GitClient.GetBranches`): exactly one is `SwitchRemote` with its full name (the switch creates a local branch that
tracks it), more than one is `SkipAmbiguous` (`'x' is on several remotes (origin, upstream); switch this repository
from its card.`), none is `SkipMissing` (`No branch 'x' in this repository.`). A detached `HEAD` is on no branch, so it
is switched like any other repository (`AgentControl-GroupBranchCoverage-SwitchDecision`). Nothing it plans creates a
branch from scratch, forces, merges or stashes.

**Preview(repos, branchName)**: `PlanSwitch` for every repository that was read, counted and named per kind; the
unreadable repositories are listed apart (the switch tries them again, because each card reads again). The question,
`ConfirmationText`, is `Switch 7 repositories to 'x' and skip 5?` followed by one line per reason with the repositories
named (`4 do not have the branch: A, B, C, D.`, `1 has uncommitted changes: E.`, `... has the branch on several
remotes ...`, `... could not be read and will be tried again ...`) and how many are already on it; it is asked whenever
a repository that was read lacks the branch, even when every such repository is skipped for uncommitted changes first
(`AgentControl-GroupBranchCoverage-Confirmation`).

**ListNames(names)** and **CountRepositories(count)**: the shared wording - `A, B, C` (at most ten, then `and n more`)
and `1 repository` / `7 repositories`.

#### Error Handling

Only argument validation throws: `ArgumentNullException` for a null list or snapshot, `ArgumentException` for a blank
branch name. Everything else is an answer (`AgentControl-GroupBranchCoverage-ArgumentValidation`).

#### Dependencies

- **GitBranchList**, **GitRemoteBranch** (`GitIntegration` subsystem, the types `GitClient.GetBranches` returns) - the
  branch lists it works on.

#### Callers

- **GroupSwitchBranchViewModel** (`LauncherUI`) - `Aggregate` for its rows, `Preview` for each row's preview, hint and
  confirmation, `ListNames` and `CountRepositories` for its texts.
- **RepoCardViewModel** (`LauncherUI`) - `PlanSwitch` inside the queue job of its part of a group's switch;
  `RepoBranchSnapshot` is what its group read returns.
