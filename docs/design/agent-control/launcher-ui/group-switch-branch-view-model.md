### GroupSwitchBranchViewModel

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`GroupSwitchBranchViewModel` backs the "Switch branch" dialog that a repo group header's menu opens. Its single
responsibility is to read every repository of the group live, show the branch names they share with how far each
reaches, let the user choose one (with a question when part of the group would be left behind), and report the choice -
or none - exactly once; the window itself stays free of logic, the rules are `GroupBranchCoverage`'s, and making the
switch is the main window's and the cards' job (`MainWindowViewModel.SwitchBranchAllAsync`), so the dialog closes first
and the global progress strip shows the switch. Its behavior is specified by the unit requirements
`AgentControl-GroupSwitchBranchViewModel-LoadsEveryRepo`, `-ReadFailureShown`, `-ListsCoverage`, `-UncommittedListed`,
`-Filter`, `-FetchFirst`, `-ConfirmPartial`, `-NothingToSwitch` and `-CancelCompletesWithNone` (each prefixed
`AgentControl-GroupSwitchBranchViewModel`), and together with `GroupBranchCoverage` it provides
`AgentControl-LauncherUI-GroupSwitchBranchDialog`. The window `GroupSwitchBranchWindow`, the row
`GroupBranchItemViewModel` and the repository `GroupBranchRepo` are supporting types.

#### Data Model

**GroupBranchRepo** (record, `GroupSwitchBranchViewModel.cs`): `RepoName` and `ReadAsync(fetchFirst, token)`, which
reads the repository's `RepoBranchSnapshot`. `MainWindowViewModel` supplies the card's `ReadBranchesForGroupAsync`, so
the dialog never builds a git client.

**GroupBranchItemViewModel** (class, same file): one row over a `GroupBranchRow` and the `GroupSwitchPreview` of
switching to it - `Name`, `CoverageText`, `IsInAll`, `OnBranchText` / `HasOnBranchText`, `CanSwitch` (the preview has
work), `ToolTip` (`In every repository`, or the row's `Not in: ...`) and `AccessibleText`
(`feature, in 7 of 12, 2 on it`).

**Title**: `Switch branch - {subject}` (the group's name or `{n} groups`). **ScopeText**:
`12 repositories in Work, subgroups included`. **TotalCount** / **LoadedCount** / **IsLoading** / **ProgressText**: the
repositories to read, how many of the current load have ended, whether a load runs (initially `true`), and
`Reading branches... (5 of 12)` or `Fetching and reading branches... (5 of 12)`.

**FetchFirst** (default `false`): whether each read fetches every remote first; changing it after the first load reads
again (`LoadTask` exposes that load to the tests). **FilterText** / **Items** / **SelectedItem**: the filter, the rows
that match it (case-insensitive substring of the name) and the selection. **EmptyText** / **HasEmptyText**:
`No repository could be read.`, `The repositories have no branches yet.` or `No branch matches the filter.` in place of
an empty list, `null` while loading. **NotesText** / **HasNotes**: one line per thing the user should know - the
repositories with uncommitted changes, which are skipped unless already on the chosen branch, then each repository that
could not be read (`Could not read C: reason`) or whose fetch failed (`C: Fetch failed: ...`), at most ten problem
lines. **HintText**: the constant `Hint` while nothing is selected, otherwise what the selected branch would do
(`Switches 7 repositories, 2 already on it, skips 3.`, or `Nothing to switch: ...`). **CanSwitch**: not loading and the
selected row would switch a repository. **SwitchCommand** (available while `CanSwitch`), **CancelCommand**, the
**ConfirmationRequested** event (`EventHandler<string>`, the question) and the **Completed** event
(`EventHandler<string?>`, raised once with the branch name or `null`).

#### Key Methods

**Constructor(subject, repos)**: stores the repositories and the texts; `ArgumentNullException` for a null argument.

**LoadAsync(dialogLifetime)**: remembers the lifetime token (for the loads that follow a change of `FetchFirst`),
cancels a load in progress, and starts a new generation: resets the count, shows the loading state, and starts every
repository's `ReadAsync(FetchFirst, token)` at once - the cards queue them, two git processes at a time - with a token
linked to the lifetime. Each read is counted when it ends, however it ended; a read that throws (anything but the load's
own cancellation) becomes a `GroupRepoBranches` with the redacted `ReadProblem`, so one repository never fails the load
(`AgentControl-GroupSwitchBranchViewModel-LoadsEveryRepo`, `-ReadFailureShown`). When every read has ended and the load
is still current, the rows are `GroupBranchCoverage.Aggregate` of the results, each with its `Preview`
(`-ListsCoverage`), the notes are worded (`-UncommittedListed`), the filter is applied and the selection is kept when
its branch is still listed (`-FetchFirst`). A load that was superseded or canceled shows nothing and never throws; the
loading state ends with the current load.

**ApplyFilter** (private): lists the rows whose name contains the trimmed filter, ignoring letter case; drops a
selection that is no longer listed; and, when a filter is typed and exactly one listed row would switch a repository,
selects it, so typing a name and pressing Enter is enough (`-Filter`). The rule mirrors the card's branch dialog over a
different row type.

**Switch** (via `SwitchCommand`) and **Confirm(item)** (a double-click or Enter on a row): nothing unless `CanSwitch`
(`-NothingToSwitch`); a branch some repositories that were read lack (`Preview.NeedsConfirmation`, decided by coverage
alone, so also when each repository lacking it is skipped for uncommitted changes first) raises `ConfirmationRequested`
with the preview's `ConfirmationText` and waits, otherwise the dialog completes with the branch (`-ConfirmPartial`).
**ConfirmSwitch**: completes with the branch the user was asked about; does nothing when no question was asked.

**Cancel** (via `CancelCommand`, also called by the window when it closes by any other route): cancels the load in
progress and completes with `null` (`-CancelCompletesWithNone`). **Complete** (private) raises `Completed` the first
time only.

#### Error Handling

The constructor throws `ArgumentNullException` for a null argument, and so do `Confirm(item)` (a null row) and the row's
constructor (`GroupBranchItemViewModel`, a null row or preview); nothing else throws. A failed read is a note, a failed
fetch is a note with the branches still listed, and a canceled or superseded load shows nothing. Choosing nothing, or a
branch with nothing to switch, does nothing.

#### Dependencies

- **GroupBranchCoverage**, **RepoBranchSnapshot**, **GroupRepoBranches**, **GroupBranchRow**, **GroupSwitchPreview**
  (`LauncherUI`) - the aggregation, the previews and the wording.
- **GitBranchList**, **GitRemoteBranch** (`GitIntegration`) - the branches of a read's `RepoBranchSnapshot`, which the
  aggregation and the tests work on.
- **SecretRedactor** (`PackageCredentials` subsystem) - removes credentials from a read failure's text.
- **ViewModelBase**, **RelayCommand** (`LauncherUI`) - change notification and commands.

#### Callers

- **MainWindowViewModel** (`LauncherUI`) - `CreateGroupSwitchBranchViewModel` builds it over the cards of the groups.
- **MainWindow** (view) - shows it in `GroupSwitchBranchWindow` when the view model raises `GroupSwitchBranchRequested`,
  and passes a chosen branch to `MainWindowViewModel.StartSwitchBranchAllAsync`.
- **GroupSwitchBranchWindow** (view) - binds to it, starts `LoadAsync` when the window opens and cancels the lifetime
  token when it closes, asks the confirmation question in a `ConfirmationWindow` (Switch / Cancel) and calls
  `ConfirmSwitch` on Switch, closes when it completes, turns a double-click on a row into `Confirm` and applies
  `DialogBehavior` (focus in the filter box, Tab staying in the dialog, Escape canceling).
