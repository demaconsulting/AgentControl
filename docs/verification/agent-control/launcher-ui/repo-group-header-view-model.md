### RepoGroupHeaderViewModel

#### Verification Approach

`RepoGroupHeaderViewModel` is verified with unit tests in `RepoGroupHeaderViewModelTests.cs`. Each test constructs a
real header, drives it through its constructor, `Update`, `UpdateColor`, `UpdateOrder`, `UpdateSort`, `UpdateContents`,
`UpdateSummary` and its commands, and reads its properties and the events it raises; nothing is mocked and no Avalonia
`Window` is constructed. How the owning `MainWindowViewModel` creates, updates and reacts to headers is verified by that
unit, and how the window shows them by the headless window tests of the `LauncherUI` subsystem
(`RepoGroupWindowTests.cs`).

#### Test Environment

N/A - standard test environment (no window, no files and no processes are involved).

#### Acceptance Criteria

- Each kind of header sets exactly its own section flag and leaves the other two off (a full truth table over the
  three kinds); only a user group is a user group.
- The accessible name says the section, its repo count (singular for one) and whether it is collapsed or expanded,
  is also the header's text form, and the tooltips and change notifications follow `Update`, on the same header
  instance.
- The toggle command can execute only while toggling is enabled and raises its request when executed; while it
  cannot, no request is raised and its tooltip explains the filter.
- The rename and remove commands raise exactly one request per execution and change nothing themselves.
- The add-repository command raises exactly one request per execution and changes nothing itself; so does the
  new-subgroup command.
- A nested group exposes its depth, its parent and the indent that depth gives (capped), names its parent in its
  accessible name and, when its count includes groups inside it, says how many repos are directly in it; the built-in
  sections stay top level.
- A user group's color is exposed by name (canonical spelling), as the accent's style class, as the palette heading
  and as the accent's description, with change notifications; an unknown color or none leaves no color, and
  *Favorites* and *Ungrouped* never show one.
- The Move up and Move down commands are unavailable until the owner says where the group stands, raise their request
  only while available, explain an unavailable move in their tooltips, and are never available for *Favorites* and
  *Ungrouped*.
- The Sort by name command is unavailable until the owner says the group can be sorted, raises its request only while
  available, explains an unavailable sort in its tooltip, and is never available for *Favorites* and *Ungrouped*.
- The delete-with-contents command is available only for a group that has contents (a repo or a group inside it), is
  hidden otherwise with the plain delete reading `Delete group`, raises exactly one request per execution, and is
  never available for *Favorites* and *Ungrouped*.
- A header without a name (blank or `null`) is refused.

- Pull all is available only for a group that has a repo, raises its request, and says how many groups it pulls.
- Refresh is available only for a group that has a repo, raises only its own request, says how many groups it
  refreshes, and its tooltip says what it reads and that a busy repo is skipped.
- Switch branch is available only for a group that has a repo, raises only its own request, says how many groups it
  switches, and its tooltip says what it skips and that nothing is forced.
- The status summary exposes each number, whether it is above zero and its sentence (singular for one repo, none for
  zero), joins the sentences in the fixed order upgrades, committed agent files, problems, appends them to the
  accessible name and to what `ToString()` returns (unchanged when every number is zero), announces only the values that
  changed (nothing for an unchanged summary), announces the joined summary and the accessible name once with the
  complete new summary when several numbers change at once, and treats a negative number as zero.
- An update that changes the count and the collapsed state at once announces the accessible name once, with the
  complete new description.

#### Test Scenarios

**RepoGroupHeaderViewModel_SectionKind**: A header of each of the three kinds is created and all three section flags
are read, so exactly the matching flag is set for each kind. This scenario is tested by the theory
`RepoGroupHeaderViewModel_Kind_SelectsExactlyTheMatchingSectionFlag`, covering
`AgentControl-RepoGroupHeaderViewModel-SectionKind`.

**RepoGroupHeaderViewModel_DescribesSection**: A header is updated to one repo expanded and then to three repos
collapsed; the accessible name, the toggle and count tooltips and the expanded flag are checked. This scenario is
tested by `RepoGroupHeaderViewModel_Update_DescribesCountAndState`, covering
`AgentControl-RepoGroupHeaderViewModel-DescribesSection`.

**RepoGroupHeaderViewModel_AccessibleNameIsText**: The text form of a favorites header that was updated to two repos
collapsed is its accessible name. This scenario is tested by `RepoGroupHeaderViewModel_ToString_IsTheAccessibleName`,
covering `AgentControl-RepoGroupHeaderViewModel-AccessibleNameIsText`.

**RepoGroupHeaderViewModel_UpdatesInPlace**: The same header instance is updated twice, to one repo expanded and to
three repos collapsed, and raises the change notification of its accessible name. This scenario is tested by
`RepoGroupHeaderViewModel_Update_DescribesCountAndState`. When the count and the collapsed state change in one update,
the accessible name is announced exactly once and already reads `Work, 3 repos, collapsed` inside the handler
(`RepoGroupHeaderViewModel_Update_CountAndStateChanged_AnnouncesCompleteNameOnce`). Both cover
`AgentControl-RepoGroupHeaderViewModel-UpdatesInPlace`.

**RepoGroupHeaderViewModel_Toggle**: With toggling enabled the toggle command can execute and raises one request.
This scenario is tested by `RepoGroupHeaderViewModel_ToggleCommand_FollowsToggleEnabled`, covering
`AgentControl-RepoGroupHeaderViewModel-Toggle`.

**RepoGroupHeaderViewModel_ToggleUnavailable**: With toggling disabled (a filter is active) the toggle command
cannot execute. This scenario is tested by `RepoGroupHeaderViewModel_ToggleCommand_FollowsToggleEnabled`, covering
`AgentControl-RepoGroupHeaderViewModel-ToggleUnavailable`.

**RepoGroupHeaderViewModel_ToggleExplained**: With toggling disabled the toggle tooltip names the filter. This
scenario is tested by `RepoGroupHeaderViewModel_ToggleCommand_FollowsToggleEnabled`, covering
`AgentControl-RepoGroupHeaderViewModel-ToggleExplained`.

**RepoGroupHeaderViewModel_GroupActions**: The rename command is executed once and the remove command twice; one
rename request and two removal requests are raised, so each command raises its own request exactly once per
execution. This scenario is tested by `RepoGroupHeaderViewModel_RenameAndRemoveCommands_RaiseRequests`, covering
`AgentControl-RepoGroupHeaderViewModel-GroupActions` (the rename request) and
`AgentControl-RepoGroupHeaderViewModel-RemoveGroupRequest` (the removal requests).

**RepoGroupHeaderViewModel_AddRepoRequest**: The add-repository command is executed twice and two requests are raised.
This scenario is tested by `RepoGroupHeaderViewModel_AddRepoCommand_RaisesRequest`, covering
`AgentControl-RepoGroupHeaderViewModel-AddRepoRequest`.

**RepoGroupHeaderViewModel_NewSubgroupRequest**: The new-subgroup command is executed once and one request is raised.
This scenario is tested by `RepoGroupHeaderViewModel_NewSubgroupCommand_RaisesRequest`, covering
`AgentControl-RepoGroupHeaderViewModel-NewSubgroupRequest`.

**RepoGroupHeaderViewModel_NestedPlace**: A group updated to three repos with one directly in it is a top-level group
(depth 0, no parent, no indent, a count tooltip that names the one directly in the group); given depth 2 and the parent
`Client` it exposes both, an indent of twice the indent of a level and an accessible name that ends `, inside Client`;
given depth 40 its indent stops at the deepest indented level while its depth stays 40. A blank, empty or missing parent
name (also after a real one) leaves the group not inside any group, with an accessible name that does not end in
`inside`. *Favorites* and *Ungrouped*
headers given a depth and a parent stay top level. A nested group given depth 0 and no parent is a top-level group
again (no depth, parent or indent, and an accessible name without `inside`), and a negative depth reads as 0, with no
indent. This scenario is tested by
`RepoGroupHeaderViewModel_UpdatePlace_DescribesDepthParentIndentAndDirectCount`, the theory
`RepoGroupHeaderViewModel_BlankParentName_IsNotNested`, the theory
`RepoGroupHeaderViewModel_UpdatePlace_BuiltInSection_StaysTopLevel` and
`RepoGroupHeaderViewModel_UpdatePlace_BackToTopLevelAndNegativeDepth_AreNotIndented`, covering
`AgentControl-RepoGroupHeaderViewModel-NestedPlace`.

**RepoGroupHeaderViewModel_ShowsGroupColor**: A user group's header starts without a color (`Group color: None`); given
`teal` it exposes `Teal`, `HasColor`, the style class `groupAccent5`, the heading and description `Group color: Teal`
and change notifications of the style class and `HasColor`; given an unknown name (`Plaid`) it has no color, and given
a color and then `null` it has none again with an empty style class. *Favorites* and *Ungrouped* headers given `Teal`
stay uncolored. This scenario is tested by `RepoGroupHeaderViewModel_UpdateColor_ExposesNameClassHeadingAndDescription`
and the theory `RepoGroupHeaderViewModel_UpdateColor_BuiltInSection_StaysUncolored`, covering
`AgentControl-RepoGroupHeaderViewModel-ShowsGroupColor`.

**RepoGroupHeaderViewModel_MoveRequests**: A new user group's Move up and Move down commands cannot execute; after the
owner makes both available, executing them raises an up and then a down request and `CanExecuteChanged` was raised;
after the owner gives a reason for up only, up cannot execute and down can. A move made unavailable with a reason shows
that reason as its tooltip (with the tooltip's change notification) while the available one says what it does (it moves
the group one place among its sibling groups), and a
*Favorites* header told that both moves are available still offers neither and still has a non-empty tooltip, as an
*Ungrouped* header does. This
scenario is tested by `RepoGroupHeaderViewModel_MoveCommands_RaiseRequestsAndFollowAvailability`,
`RepoGroupHeaderViewModel_UpdateOrder_DisabledMoveExplainsWhy` and
`RepoGroupHeaderViewModel_UpdateOrderAndSort_BuiltInSection_NeverOffersMoveOrSort`, covering
`AgentControl-RepoGroupHeaderViewModel-MoveRequests`.

**RepoGroupHeaderViewModel_SortByNameRequest**: A new user group's Sort by name command cannot execute; after the owner
makes sorting available, executing it raises a sort request and the tooltip says what the item does; after the owner
gives a reason the command cannot execute and the reason is the tooltip (with its change notification). An *Ungrouped*
header told that sorting is available still offers none and still has a non-empty tooltip, as does a *Favorites* header.
This scenario is tested by
`RepoGroupHeaderViewModel_UpdateSort_AvailabilityTooltipAndRequest` and
`RepoGroupHeaderViewModel_UpdateOrderAndSort_BuiltInSection_NeverOffersMoveOrSort`, covering
`AgentControl-RepoGroupHeaderViewModel-SortByNameRequest`.

**RepoGroupHeaderViewModel_RemoveGroupWithContentsRequest**: A new user group has no contents, so its
delete-with-contents command cannot execute and its plain delete item is named "Delete group"; after the owner says it
has contents the command can execute, executing it raises a delete-with-contents request (and not the plain delete's),
executing the plain delete raises its own request, and the plain item is named "Delete group, keep contents" with a
tooltip that says the repos and subgroups are kept, and, for a top-level group, that the repos become ungrouped and the
subgroups top-level groups; once the group is inside another group the tooltip says they stay in the group it is inside,
and says so through a change notification. A *Favorites* header told that it has contents has none, and a group told
again that it has none goes back to the plain delete item and loses the delete-with-contents command, announcing the
change (`RepoGroupHeaderViewModel_UpdateContents_FalseAfterTrue_RevertsTextAndCommand`). This scenario is tested by
`RepoGroupHeaderViewModel_UpdateContents_OffersDeleteWithContentsOnlyForGroupsWithContents` and
`RepoGroupHeaderViewModel_UpdateContents_FalseAfterTrue_RevertsTextAndCommand`, covering
`AgentControl-RepoGroupHeaderViewModel-RemoveGroupWithContentsRequest` and the tooltip of
`AgentControl-RepoGroupHeaderViewModel-RemoveGroupRequest`.

**RepoGroupHeaderViewModel_GroupSelection**: A new user group is not selected (`SelectionSize` and `IsSelected` say
so) and its "Move into group" text and tooltip are the single-group ones; told that it is selected alone it is
selected and the text is unchanged; told that 3 groups are selected with it, its text reads "Move 3 selected groups
into group", its tooltip says it moves them, and the change notifications are raised (none when told the same size
again); told 0, it is not selected and the single-group text returns. A *Favorites* or *Ungrouped* header told that
groups are selected stays unselected. This scenario is tested by
`RepoGroupHeaderViewModel_UpdateSelection_MoveIntoMenuTextAndTooltipSayHowManyGroups` and
`RepoGroupHeaderViewModel_UpdateSelection_BuiltInSection_IsNeverSelected`, covering
`AgentControl-RepoGroupHeaderViewModel-GroupSelection`.

**RepoGroupHeaderViewModel_RequiresName**: A blank name and a `null` name are refused. This scenario is tested by
`RepoGroupHeaderViewModel_Constructor_BlankName_Throws`, covering `AgentControl-RepoGroupHeaderViewModel-RequiresName`.

**RepoGroupHeaderViewModel_PullAll**: An empty group cannot pull all; with repos it can, the command raises one request
per execution, the tooltip says "fast-forward only" and "uncommitted changes", the menu text is "Pull all in 3 selected
groups" with three groups selected and "Pull all" again with none
(`RepoGroupHeaderViewModel_PullAll_RaisesRequestAndSaysCountForSelection`). This covers
`AgentControl-RepoGroupHeaderViewModel-PullAllRequest`.

**RepoGroupHeaderViewModel_RefreshAll**: An empty group cannot refresh; with repos it can, the command raises one
refresh request per execution and no pull request, the tooltip says it covers "groups inside it", reads each source
"once for the whole group" and that a repo "busy with another operation is skipped", the menu text is "Refresh 3
selected groups" with three groups selected and "Refresh" again with none, and the command is unavailable again once
the group has no repo (`RepoGroupHeaderViewModel_RefreshAll_RaisesRequestAndSaysCountForSelection`). This covers
`AgentControl-RepoGroupHeaderViewModel-RefreshAllRequest`.

**RepoGroupHeaderViewModel_SwitchBranchAll**: An empty group cannot switch; with repos it can, the command raises one
switch request per execution and no pull or refresh request, the tooltip says it covers "groups inside it", that repos
with "uncommitted changes" are skipped and that branches are "never created from scratch, forced or stashed", the menu
text is "Switch branch in 3 selected groups..." with three groups selected and "Switch branch..." again with none, and
the command is unavailable again once the group has no repo
(`RepoGroupHeaderViewModel_SwitchBranchAll_RaisesRequestAndSaysCountForSelection`). This covers
`AgentControl-RepoGroupHeaderViewModel-SwitchBranchAllRequest`.

**RepoGroupHeaderViewModel_StatusSummary**: A group header is given three upgrades, two repos with committed agent files
and four problems; each number, its `Has*` flag, its plural sentence and the joined summary are checked
(`RepoGroupHeaderViewModel_UpdateSummary_ExposesCountsAndSentences`). Numbers of one give the singular sentences, and a
number of zero has no sentence and hides its chip (`RepoGroupHeaderViewModel_UpdateSummary_OneRepo_UsesTheSingular`).
These cover `AgentControl-RepoGroupHeaderViewModel-StatusSummary`.

**RepoGroupHeaderViewModel_StatusSummaryDescribed**: A collapsed nested group of five repos is given three upgrades and
one problem; its accessible name and `ToString()` are `Work, 5 repos, collapsed, inside Clients, 3 repos have upgrades
available, 1 repo has a problem`, and the plain name returns once the summary is empty
(`RepoGroupHeaderViewModel_UpdateSummary_AccessibleNameIncludesSummary`). This covers
`AgentControl-RepoGroupHeaderViewModel-StatusSummaryDescribed`.

**RepoGroupHeaderViewModel_StatusSummaryUpdatesInPlace**: The same summary given again raises nothing; a changed number
of problems raises the problem number, its flag and sentence, the joined summary and the accessible name and nothing
about the other two numbers (`RepoGroupHeaderViewModel_UpdateSummary_AnnouncesOnlyChanges`). When all three numbers
change in one update, the joined summary and the accessible name are each announced exactly once and already hold the
complete new summary inside the handler, and the same summary given again announces neither
(`RepoGroupHeaderViewModel_UpdateSummary_SeveralCountsChanged_AnnouncesCompleteSummaryOnce`). These cover
`AgentControl-RepoGroupHeaderViewModel-StatusSummaryUpdatesInPlace`.

**RepoGroupHeaderViewModel_StatusSummaryNegative** (defensive, no requirement): negative numbers are shown as zero with
no chip and an empty summary (`RepoGroupHeaderViewModel_UpdateSummary_NegativeCounts_AreZero`).
