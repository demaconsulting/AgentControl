### RepoGroupHeaderViewModel

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`RepoGroupHeaderViewModel` is the collapsible header row that starts a section of the main window's repo list: the
section's name, how many repos match in it, how many of those need attention (the status summary: upgrades available,
committed agent files, problems), and - for the user's own groups - the group's color and the actions that add
a repository to, move, sort, color, rename or delete the group, and that pull (Pull all), refresh (Refresh) or switch
the branch of (Switch branch) all its repos. Its single responsibility is to describe one section to the user and to
assistive technology and to report what the user asked for (collapse or expand, add a repository, move up or down, sort
by name, rename, delete, delete with contents, Pull all, Refresh, Switch branch); it never changes any state itself. The
`RepoGroupKind` enumeration that accompanies it (`Favorites`, `Group`, `Ungrouped`) and the `RepoGroupStatusSummary`
value (the three numbers of the status summary) are part of this unit. Its behavior
is specified by the unit requirements `AgentControl-RepoGroupHeaderViewModel-SectionKind`, `-DescribesSection`,
`-AccessibleNameIsText`, `-UpdatesInPlace`, `-Toggle`, `-ToggleUnavailable`, `-ToggleExplained`, `-GroupActions`,
`-RemoveGroupRequest`, `-AddRepoRequest`, `-NewSubgroupRequest`, `-NestedPlace`, `-RequiresName`, `-ShowsGroupColor`,
`-MoveRequests`, `-SortByNameRequest`, `-RemoveGroupWithContentsRequest`, `-GroupSelection`, `-PullAllRequest`,
`-RefreshAllRequest`, `-SwitchBranchAllRequest`, `-StatusSummary`, `-StatusSummaryDescribed` and
`-StatusSummaryUpdatesInPlace` (each prefixed `AgentControl-RepoGroupHeaderViewModel`), and together
with `MainWindowViewModel` (which decides which headers the list has) it provides `AgentControl-LauncherUI-RepoGroups`,
`AgentControl-LauncherUI-GroupColor`, `AgentControl-LauncherUI-GroupMoveMenu`,
`AgentControl-LauncherUI-GroupSortByName`, `AgentControl-LauncherUI-GroupDeleteKeepContents`,
`AgentControl-LauncherUI-GroupDeleteWithContents`, `AgentControl-LauncherUI-PullAllGroup`,
`AgentControl-LauncherUI-RefreshAllGroup`, `AgentControl-LauncherUI-SwitchBranchGroup`,
`AgentControl-LauncherUI-RepoGroupStatusSummary` and `AgentControl-LauncherUI-RepoGroupStatusSummaryCurrent`.

#### Data Model

**Kind** (`RepoGroupKind`) and **Name**: which kind of section the header introduces and the section's display name -
the user's group name, or the built-in *Favorites* / *Ungrouped*. The name is also the key under which the owner
stores the section's collapsed state. **IsFavoritesSection**, **IsUserGroup**, **IsUngroupedSection** are derived
flags for the view, exactly one of which is true for any kind; the rename and remove actions are offered for
`IsUserGroup` only (`AgentControl-RepoGroupHeaderViewModel-SectionKind`).

**Count**: the number of repos in the section that match the current filter (all of them without a filter), whether
or not the section is collapsed; for a group it includes the repos of the groups inside it. **DirectCount**: how many
of them are listed directly under the section (equal to `Count` when no group is inside it). **IsCollapsed** /
**IsExpanded**: whether the section's cards are hidden (never true
while a filter is active - a filter shows every match). **IsToggleEnabled**: whether the user can collapse or expand
now - false while a filter is active.

**Depth**, **ParentName**, **HasParent**, **IndentWidth**: where the group is in the tree - how many groups it is
inside, the group it is directly inside (`null` at the top level and always for *Favorites* and *Ungrouped*, which are
never inside a group) and the indent that depth gives: `IndentPerLevel` (20 device-independent pixels) for each level
up to `MaxIndentedDepth` (8) levels, so a group nested deeper is drawn no further in (it looks as deep as level 8, and
its accessible name still says which group it is inside) while its depth in the data is not
limited. The static `GetIndentWidth(depth)` is shared with `RepoCardViewModel` so a group and its repos line up
(`AgentControl-RepoGroupHeaderViewModel-NestedPlace`).

**AccessibleName**: the section, its count and its state in one sentence, for example `Work, 2 repos, collapsed`
(singular for one repo), with `, inside {parent}` appended for a nested group so nested groups can be told apart (a
top-level group's name is unchanged), and then `, {StatusSummaryText}` when some of the counted repos need attention
(for example `Work, 5 repos, collapsed, inside Clients, 3 repos have upgrades available, 1 repo has a problem`;
unchanged when none does), also the result of `ToString()`, which names the hosting list item for assistive technology
(otherwise the item would be named after the type) (`AgentControl-RepoGroupHeaderViewModel-AccessibleNameIsText`,
`-NestedPlace`, `-StatusSummaryDescribed`). **ToggleTooltip** says `Collapse {Name}` or `Expand {Name}`, or - while
toggling is disabled - that groups stay expanded while a filter is active so no match is hidden; **CountTooltip** says
`1 repo` or `{n} repos`, followed by `({m} directly in this group)` when `DirectCount` differs from `Count`
(`AgentControl-RepoGroupHeaderViewModel-DescribesSection`, `-ToggleExplained`, `-NestedPlace`).

**UpgradeAvailableCount**, **CommittedAgentFilesCount**, **ProblemCount** (`int`, never negative): the status summary -
how many of the repos the header counts have an upgrade available, committed agent files, or a problem; all 0 until
the owner calls `UpdateSummary`. What counts as each, and which repos are counted, is the owner's
(`MainWindowViewModel`) decision; one repo may be counted under more than one. **HasUpgradesAvailable**,
**HasCommittedAgentFiles**, **HasProblems**: whether each number is above zero, which shows the matching chip.
**UpgradeSummaryText**, **CommittedAgentFilesSummaryText**, **ProblemSummaryText** (`string?`): each chip's tooltip
and accessible name - `1 repo has an upgrade available` / `{n} repos have upgrades available`, `1 repo has committed
agent files` / `{n} repos have committed agent files`, `1 repo has a problem` / `{n} repos have problems` - or `null`
when the number is 0. **StatusSummaryText**: the non-null sentences in the fixed order upgrades, committed agent files,
problems, joined by `, `, or an empty string (`AgentControl-RepoGroupHeaderViewModel-StatusSummary`). The
`RepoGroupStatusSummary` record struct (`UpgradesAvailable`, `CommittedAgentFiles`, `Problems`; `Empty` = all 0) is the
immutable value the owner passes to `UpdateSummary`.

**ToggleCommand**, **RenameCommand**, **RemoveGroupCommand**, **AddRepoCommand**, **NewSubgroupCommand**
(`RelayCommand`) and the events
**ToggleRequested**, **RenameRequested**, **RemoveGroupRequested**, **AddRepoRequested**, **NewSubgroupRequested**:
each command only raises its
event; `ToggleCommand` can execute only while `IsToggleEnabled` (`AgentControl-RepoGroupHeaderViewModel-Toggle`,
`-ToggleUnavailable`, `-GroupActions`, `-RemoveGroupRequest`, `-AddRepoRequest`, `-NewSubgroupRequest`).

**RemoveGroupWithContentsCommand** (`RelayCommand`) and the event **RemoveGroupWithContentsRequested**: the command
only raises the event and can execute only while `HasContents` is true. **HasContents** says whether the group has a
repo (a favorite too) or a group inside it; it is set by the owner through `UpdateContents` and is always false for
*Favorites* and *Ungrouped*. With contents the plain delete item reads `RemoveGroupText` = `Delete group, keep contents`
and the second item is shown; with none, the plain item reads `Delete group` and the second is hidden.
**RemoveGroupTooltip** is the plain item's tooltip: it explains where the group's repos and subgroups go, or says the
group has none (`AgentControl-RepoGroupHeaderViewModel-RemoveGroupWithContentsRequest`).

**ColorName** (`string?`): the palette color the user chose for the group, in its canonical spelling, or `null` for
none - always `null` for *Favorites* and *Ungrouped*, which cannot be colored. **HasColor** shows the accent bar on the
header. **ColorStyleClass** is `groupAccent{index}` (the palette index of the color, for example `groupAccent5` for
Teal) or an empty string, so the bar's theme-aware brush is chosen by a style class and no color value lives in the view
model or the template. **ColorHeading** is the group palette's heading (`Group color: Teal`, or `Group color: None`)
and **ColorDescription** the bar's tooltip and accessible name (`Group color: Teal`), so the color is never conveyed by
color alone. The header's `AccessibleName` is unchanged by the color
(`AgentControl-RepoGroupHeaderViewModel-ShowsGroupColor`).

**MoveUpCommand**, **MoveDownCommand** (`RelayCommand`) and the event **MoveRequested** (`EventHandler<RepoGroupMove>`,
with `RepoGroupMove.Up` or `.Down`; the enumeration is declared beside `MainWindowViewModel`): each command only raises
the event, and can execute only while its move is available. **MoveUpTooltip** / **MoveDownTooltip** say what the item
does (`Move this group one place up among its sibling groups`, `... down ...`) or, while it is unavailable, why. A move
is unavailable until the owner has called `UpdateOrder`, and always for *Favorites* and *Ungrouped*
(`AgentControl-RepoGroupHeaderViewModel-MoveRequests`).

**SortByNameCommand** (`RelayCommand`) and the event **SortByNameRequested**: the command only raises the event and can
execute only while sorting is available. **SortByNameTooltip** says what the item does (it sorts the group's repos
alphabetically by name and leaves the repos of its subgroups as they are) or, while it is unavailable, why. Sorting is
unavailable until the owner has called `UpdateSort`, and always for *Favorites* and *Ungrouped*
(`AgentControl-RepoGroupHeaderViewModel-SortByNameRequest`).

#### Key Methods

**Constructor(kind, name)**: Stores the kind and name and creates the commands. *Preconditions*: `name` is not
blank. *Postconditions*: `Count` is 0, the section is expanded, toggling is enabled, there is no color and neither
move is available. Throws `ArgumentException`
(`ArgumentNullException` for `null`) for a blank name (`AgentControl-RepoGroupHeaderViewModel-RequiresName`).

**Update(count, isCollapsed, isToggleEnabled, directCount = null)**: Brings the header up to date with the current list,
in place, raising change notifications only for what changed (and for the derived accessible name and tooltips). It
installs all four values before raising anything, then raises each changed value's own notification and each derived
value (`AccessibleName`, `CountTooltip`, `ToggleTooltip`) once however many of its inputs changed, so a handler never
reads a half-updated header. The
owner keeps one header instance per section and updates it rather than replacing it, so a header keeps the keyboard
focus when it is toggled (`AgentControl-RepoGroupHeaderViewModel-UpdatesInPlace`).

**UpdatePlace(depth, parentName)**: Sets where the group is in the tree - `Depth` and `ParentName` - and raises the
notifications for `IndentWidth`, `HasParent`, the accessible name and `RemoveGroupTooltip` when they change; a blank or
`null` parent name means the group is not inside any group (no `HasParent`, no `, inside ` in its accessible name);
ignored (top level) for
*Favorites* and *Ungrouped* (`AgentControl-RepoGroupHeaderViewModel-NestedPlace`).

**UpdateColor(colorName)**: Sets `ColorName` to the palette color named by `colorName` (letter case ignored, through
`CardColorPalette.Find`), or to `null` for `null`, a name the palette does not know, or a *Favorites* or *Ungrouped*
header; raises change notifications for `ColorName`, `HasColor`, `ColorStyleClass`, `ColorHeading` and
`ColorDescription` only when the color changed (`AgentControl-RepoGroupHeaderViewModel-ShowsGroupColor`).

**UpdateOrder(moveUpDisabledReason, moveDownDisabledReason)**: Records why each move is unavailable now (`null` means
available); for *Favorites* and *Ungrouped* both are always unavailable whatever is passed. When a reason changes it
raises the change notification of the matching tooltip and the command's `CanExecuteChanged`
(`AgentControl-RepoGroupHeaderViewModel-MoveRequests`).

**UpdateSort(sortDisabledReason)**: Records why sorting the group's repos by name is unavailable now (`null` means
available); for *Favorites* and *Ungrouped* it is always unavailable whatever is passed. When the reason changes it
raises the change notification of `SortByNameTooltip` and the command's `CanExecuteChanged`
(`AgentControl-RepoGroupHeaderViewModel-SortByNameRequest`).

**UpdateSelection(size)**: Records how many groups are selected together with this one (0 when it is not selected;
always 0 for *Favorites* and *Ungrouped*); raises the change notifications of `SelectionSize`, `IsSelected`,
`MoveIntoMenuText`, `MoveIntoMenuTooltip`, `PullAllMenuText`, `RefreshAllMenuText` and `SwitchBranchAllMenuText` when
it changes. `IsSelected`
shows the header's check mark, and `MoveIntoMenuText` / `MoveIntoMenuTooltip` say "Move {n} selected groups into group"
and what it does when `size` is greater than 1 (`AgentControl-RepoGroupHeaderViewModel-GroupSelection`).

**UpdateContents(hasContents)**: Records whether the group has contents; raises the change notifications of
`HasContents`, `RemoveGroupText` and `RemoveGroupTooltip` and the command's `CanExecuteChanged` when it changes; ignored
(no contents) for *Favorites* and *Ungrouped* (`AgentControl-RepoGroupHeaderViewModel-RemoveGroupWithContentsRequest`).

**UpdateSummary(summary)**: Sets the three status summary numbers from a `RepoGroupStatusSummary`, in place, for every
kind of section; a negative number (which the owner never produces) is treated as 0. It installs all three numbers
before raising anything; then, for each number that changed, it raises the change notifications of the number, its
`Has*` flag and its sentence, and, when any number changed, `StatusSummaryText` and `AccessibleName` once each, so a
bound screen reader hears only the complete new summary, never an intermediate one;
an unchanged summary raises nothing, so the owner may call it after every batch of changes
(`AgentControl-RepoGroupHeaderViewModel-StatusSummaryUpdatesInPlace`). Not thread-safe: the owner calls it on the UI
thread (or, without a UI thread, under its own lock).

**PullAllCommand** (a `RelayCommand`, available while `Count > 0`; `CanExecuteChanged` is raised when `Count` changes):
raises `PullAllRequested` for the `MainWindowViewModel` to pull the group's repos and does nothing else.
`PullAllMenuText` says "Pull all" or, when `UpdateSelection` recorded more than one selected group, "Pull all in {n}
selected groups" (notified with the selection); the static `PullAllTooltip` says it pulls the current branch of every
repo of the group and the groups inside it, fast-forward only, and that repos with uncommitted changes, no upstream, a
detached HEAD or a branch that is not a fast-forward are skipped with the reason on their card
(`AgentControl-RepoGroupHeaderViewModel-PullAllRequest`).

**RefreshAllCommand** (a `RelayCommand`, available while `Count > 0`, the same rule as `PullAllCommand`;
`CanExecuteChanged` is raised when `Count` changes): raises `RefreshAllRequested` for the `MainWindowViewModel` to
refresh the group's repos and does nothing else. `RefreshAllMenuText` says "Refresh" or, when `UpdateSelection`
recorded more than one selected group, "Refresh {n} selected groups" (notified with the selection); the static
`RefreshAllTooltip` says it reads the branch, pin and working tree of every repo of the group and the groups inside it
again and checks the package sources again for newer versions, reading each source once for the whole group, and that
a repo busy with another operation is skipped with the reason on its card
(`AgentControl-RepoGroupHeaderViewModel-RefreshAllRequest`).

**SwitchBranchAllCommand** (a `RelayCommand`, available while `Count > 0`, the same rule as `PullAllCommand`;
`CanExecuteChanged` is raised when `Count` changes): raises `SwitchBranchAllRequested` for the `MainWindowViewModel` to
have the group branch dialog shown, and does nothing else. `SwitchBranchAllMenuText` says "Switch branch..." or, when
`UpdateSelection` recorded more than one selected group, "Switch branch in {n} selected groups..." (notified with the
selection); the static `SwitchBranchAllTooltip` says it switches every repo of the group and the groups inside it to a
branch they share, that the dialog reads each repo's branches now and shows how many repos have each, that a repo with
uncommitted changes, without the branch, with the branch on several remotes but no local branch, or busy is skipped with
the reason on its card, and that branches are never
created from scratch, forced or stashed (`AgentControl-RepoGroupHeaderViewModel-SwitchBranchAllRequest`).

**ToString()**: Returns `AccessibleName`.

#### Error Handling

Only the constructor's argument validation throws. The commands never throw: a request raised with no listener is
simply ignored.

#### Dependencies

- **ViewModelBase**, **RelayCommand** (`LauncherUI`) - change notification and commands.
- **CardColorPalette** (`LauncherUI` supporting type) - finds a palette color by name and gives its index for the
  accent's style class.
- **RepoGroupMove** (declared with `MainWindowViewModel`) - the direction of a move request.
- **RepoGroupName** (`Settings` subsystem unit) - the built-in section names the owner passes as `Name`.

#### Callers

- **MainWindowViewModel** (`LauncherUI`) - creates one header per section, calls `Update`, `UpdateColor`, `UpdateOrder`,
  `UpdateSort`, `UpdateContents` and `UpdateSummary` whenever the list is recomputed (and `UpdateSummary` again when a
  repo's state changes) and handles the request events (a move request moves
  the group, a sort request sorts its repos, `PullAllRequested` and `RefreshAllRequested` start a group's Pull all and
  Refresh over `GetActionGroups`, and `SwitchBranchAllRequested` raises `GroupSwitchBranchRequested` for the dialog),
  and passes the number of selected groups to `UpdateSelection`.
- **MainWindow** (view) - binds each header row to it (the accent bar, the status summary chips with their numbers,
  tooltips and accessible names, the Move up / Move down / Sort by name items and
  the Pull all / Refresh / Switch branch items with their texts and tooltips, the group palette's heading and chosen
  color) and shows the group-name prompt, the removal confirmation and the folder picker for the requests the view model
  forwards.
