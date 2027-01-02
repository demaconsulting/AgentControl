// Copyright (c) DEMA Consulting
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using DemaConsulting.AgentControl.LauncherUI;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for <see cref="RepoGroupHeaderViewModel"/>: what a section header says about its
///     section and how its commands raise their requests.
/// </summary>
public class RepoGroupHeaderViewModelTests
{
    /// <summary>
    ///     Test that the kind decides the section's classification: for every kind exactly its own
    ///     flag is set and the other two are not (a full truth table).
    /// </summary>
    /// <param name="kindName">The name of the kind of section (a member of
    ///     <see cref="RepoGroupKind"/>; the enum is internal, so the test takes its name).</param>
    /// <param name="favorites">Whether the favorites flag is expected.</param>
    /// <param name="userGroup">Whether the user-group flag is expected.</param>
    /// <param name="ungrouped">Whether the ungrouped flag is expected.</param>
    [Theory]
    [InlineData(nameof(RepoGroupKind.Favorites), true, false, false)]
    [InlineData(nameof(RepoGroupKind.Group), false, true, false)]
    [InlineData(nameof(RepoGroupKind.Ungrouped), false, false, true)]
    public void RepoGroupHeaderViewModel_Kind_SelectsExactlyTheMatchingSectionFlag(
        string kindName, bool favorites, bool userGroup, bool ungrouped)
    {
        // Arrange
        var kind = Enum.Parse<RepoGroupKind>(kindName);

        // Act
        var header = new RepoGroupHeaderViewModel(kind, "Name");

        // Assert: all three flags, so exactly the matching one is set
        Assert.Multiple(
            () => Assert.Equal(kind, header.Kind),
            () => Assert.Equal(favorites, header.IsFavoritesSection),
            () => Assert.Equal(userGroup, header.IsUserGroup),
            () => Assert.Equal(ungrouped, header.IsUngroupedSection));
    }

    /// <summary>
    ///     Test that the accessible name and the tooltips describe the section, the count and the state.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_Update_DescribesCountAndState()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act: one repo, expanded
        header.Update(count: 1, isCollapsed: false, isToggleEnabled: true);

        // Assert
        Assert.Equal("Work, 1 repo, expanded", header.AccessibleName);
        Assert.Equal("Collapse Work", header.ToggleTooltip);
        Assert.Equal("1 repo", header.CountTooltip);
        Assert.True(header.IsExpanded);

        // Act: collapsed with several repos
        header.Update(count: 3, isCollapsed: true, isToggleEnabled: true);

        // Assert
        Assert.Equal("Work, 3 repos, collapsed", header.AccessibleName);
        Assert.Equal("Expand Work", header.ToggleTooltip);
        Assert.False(header.IsExpanded);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.AccessibleName), changed);
    }

    /// <summary>
    ///     Test that while toggling is disabled (a filter is active) the toggle command is unavailable
    ///     and the tooltip says why, and that the command raises its request otherwise.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_ToggleCommand_FollowsToggleEnabled()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = 0;
        header.ToggleRequested += (_, _) => requests++;
        header.Update(2, isCollapsed: false, isToggleEnabled: true);

        // Act / Assert: enabled
        Assert.True(header.ToggleCommand.CanExecute(null));
        header.ToggleCommand.Execute(null);
        Assert.Equal(1, requests);

        // Act / Assert: disabled while filtering
        header.Update(2, isCollapsed: false, isToggleEnabled: false);
        Assert.False(header.ToggleCommand.CanExecute(null));
        Assert.Contains("filter", header.ToggleTooltip, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the rename and remove commands only raise their requests.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_RenameAndRemoveCommands_RaiseRequests()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var renames = 0;
        var removals = 0;
        header.RenameRequested += (_, _) => renames++;
        header.RemoveGroupRequested += (_, _) => removals++;

        // Act
        header.RenameCommand.Execute(null);
        header.RemoveGroupCommand.Execute(null);
        header.RemoveGroupCommand.Execute(null);

        // Assert
        Assert.Equal(1, renames);
        Assert.Equal(2, removals);
    }

    /// <summary>
    ///     Test that the add-repository command only raises its request.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_AddRepoCommand_RaisesRequest()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = 0;
        header.AddRepoRequested += (_, _) => requests++;

        // Act
        header.AddRepoCommand.Execute(null);
        header.AddRepoCommand.Execute(null);

        // Assert
        Assert.Equal(2, requests);
    }

    /// <summary>
    ///     Test that the new-subgroup command only raises its request.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_NewSubgroupCommand_RaisesRequest()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = 0;
        header.NewSubgroupRequested += (_, _) => requests++;

        // Act
        header.NewSubgroupCommand.Execute(null);

        // Assert
        Assert.Equal(1, requests);
    }

    /// <summary>
    ///     Test that the pull-all command is available only for a group that has a repo, only raises its
    ///     request, says in its menu text how many groups it pulls when the group is one of several
    ///     selected, and has a tooltip that says what it leaves alone.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_PullAll_RaisesRequestAndSaysCountForSelection()
    {
        // Arrange: an empty group
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = 0;
        header.PullAllRequested += (_, _) => requests++;
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var availabilityChanges = 0;
        header.PullAllCommand.CanExecuteChanged += (_, _) => availabilityChanges++;

        // Assert: nothing to pull yet
        Assert.False(header.PullAllCommand.CanExecute(null));
        Assert.Equal("Pull all", header.PullAllMenuText);

        // Act: the group gets repos
        header.Update(count: 3, isCollapsed: false, isToggleEnabled: true);
        header.PullAllCommand.Execute(null);

        // Assert
        Assert.True(header.PullAllCommand.CanExecute(null));
        Assert.True(availabilityChanges > 0);
        Assert.Equal(1, requests);
        Assert.Contains("fast-forward only", RepoGroupHeaderViewModel.PullAllTooltip, StringComparison.Ordinal);
        Assert.Contains("uncommitted changes", RepoGroupHeaderViewModel.PullAllTooltip, StringComparison.Ordinal);

        // Act: the group is one of three selected
        header.UpdateSelection(3);

        // Assert
        Assert.Equal("Pull all in 3 selected groups", header.PullAllMenuText);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.PullAllMenuText), changed);

        // Act
        header.UpdateSelection(0);

        // Assert
        Assert.Equal("Pull all", header.PullAllMenuText);
    }

    /// <summary>
    ///     Test that the refresh command is available only for a group that has a repo, only raises its
    ///     request, says in its menu text how many groups it refreshes when the group is one of several
    ///     selected, and has a tooltip that says what it reads and what it leaves alone.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_RefreshAll_RaisesRequestAndSaysCountForSelection()
    {
        // Arrange: an empty group
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = 0;
        var pullRequests = 0;
        header.RefreshAllRequested += (_, _) => requests++;
        header.PullAllRequested += (_, _) => pullRequests++;
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var availabilityChanges = 0;
        header.RefreshAllCommand.CanExecuteChanged += (_, _) => availabilityChanges++;

        // Assert: nothing to refresh yet
        Assert.False(header.RefreshAllCommand.CanExecute(null));
        Assert.Equal("Refresh", header.RefreshAllMenuText);

        // Act: the group gets repos, and the user chooses Refresh
        header.Update(count: 3, isCollapsed: false, isToggleEnabled: true);
        header.RefreshAllCommand.Execute(null);

        // Assert: available, one request and no other; the tooltip says what is read and what is skipped
        Assert.True(header.RefreshAllCommand.CanExecute(null));
        Assert.True(availabilityChanges > 0);
        Assert.Equal(1, requests);
        Assert.Equal(0, pullRequests);
        Assert.Contains("groups inside it", RepoGroupHeaderViewModel.RefreshAllTooltip, StringComparison.Ordinal);
        Assert.Contains("once for the whole group", RepoGroupHeaderViewModel.RefreshAllTooltip, StringComparison.Ordinal);
        Assert.Contains("busy with another operation is skipped", RepoGroupHeaderViewModel.RefreshAllTooltip, StringComparison.Ordinal);

        // Act: the group is one of three selected
        header.UpdateSelection(3);

        // Assert
        Assert.Equal("Refresh 3 selected groups", header.RefreshAllMenuText);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.RefreshAllMenuText), changed);

        // Act: the group is no longer selected, then loses its repos
        header.UpdateSelection(0);
        header.Update(count: 0, isCollapsed: false, isToggleEnabled: true);

        // Assert
        Assert.Equal("Refresh", header.RefreshAllMenuText);
        Assert.False(header.RefreshAllCommand.CanExecute(null));
    }

    /// <summary>
    ///     Test that "Switch branch..." is offered only while the group has a repo, raises its own
    ///     request, says in its menu text how many groups it switches when the group is one of several
    ///     selected, and has a tooltip that says what it offers and what it leaves alone.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_SwitchBranchAll_RaisesRequestAndSaysCountForSelection()
    {
        // Arrange: an empty group
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = 0;
        var otherRequests = 0;
        header.SwitchBranchAllRequested += (_, _) => requests++;
        header.PullAllRequested += (_, _) => otherRequests++;
        header.RefreshAllRequested += (_, _) => otherRequests++;
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var availabilityChanges = 0;
        header.SwitchBranchAllCommand.CanExecuteChanged += (_, _) => availabilityChanges++;

        // Assert: nothing to switch yet
        Assert.False(header.SwitchBranchAllCommand.CanExecute(null));
        Assert.Equal("Switch branch...", header.SwitchBranchAllMenuText);

        // Act: the group gets repos, and the user chooses Switch branch
        header.Update(count: 3, isCollapsed: false, isToggleEnabled: true);
        header.SwitchBranchAllCommand.Execute(null);

        // Assert: available, one request and no other; the tooltip says what is offered and what is skipped
        Assert.True(header.SwitchBranchAllCommand.CanExecute(null));
        Assert.True(availabilityChanges > 0);
        Assert.Equal(1, requests);
        Assert.Equal(0, otherRequests);
        Assert.Contains("groups inside it", RepoGroupHeaderViewModel.SwitchBranchAllTooltip, StringComparison.Ordinal);
        Assert.Contains("uncommitted changes", RepoGroupHeaderViewModel.SwitchBranchAllTooltip, StringComparison.Ordinal);
        Assert.Contains("never created from scratch, forced or stashed", RepoGroupHeaderViewModel.SwitchBranchAllTooltip, StringComparison.Ordinal);

        // Act: the group is one of three selected
        header.UpdateSelection(3);

        // Assert
        Assert.Equal("Switch branch in 3 selected groups...", header.SwitchBranchAllMenuText);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.SwitchBranchAllMenuText), changed);

        // Act: the group is no longer selected, then loses its repos
        header.UpdateSelection(0);
        header.Update(count: 0, isCollapsed: false, isToggleEnabled: true);

        // Assert
        Assert.Equal("Switch branch...", header.SwitchBranchAllMenuText);
        Assert.False(header.SwitchBranchAllCommand.CanExecute(null));
    }

    /// <summary>
    ///     Test that a nested group knows its depth, parent and indent (capped so a deep group stays in
    ///     view), says which group it is inside in its accessible name, and that a count that includes
    ///     subgroups says how many repos are directly in the group.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdatePlace_DescribesDepthParentIndentAndDirectCount()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Project");
        header.Update(count: 3, isCollapsed: false, isToggleEnabled: true, directCount: 1);

        // Assert: a top-level group
        Assert.Multiple(
            () => Assert.Equal(0, header.Depth),
            () => Assert.False(header.HasParent),
            () => Assert.Equal(0, header.IndentWidth),
            () => Assert.Equal("Project, 3 repos, expanded", header.AccessibleName),
            () => Assert.Equal("3 repos (1 directly in this group)", header.CountTooltip));

        // Act
        header.UpdatePlace(depth: 2, parentName: "Client");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(2, header.Depth),
            () => Assert.Equal("Client", header.ParentName),
            () => Assert.True(header.HasParent),
            () => Assert.Equal(2 * RepoGroupHeaderViewModel.IndentPerLevel, header.IndentWidth),
            () => Assert.Equal("Project, 3 repos, expanded, inside Client", header.AccessibleName));

        // Act: deeper than the indent goes
        header.UpdatePlace(depth: 40, parentName: "Deep");

        // Assert
        Assert.Equal(
            RepoGroupHeaderViewModel.MaxIndentedDepth * RepoGroupHeaderViewModel.IndentPerLevel, header.IndentWidth);
        Assert.Equal(40, header.Depth);
    }

    /// <summary>
    ///     Test that a blank or missing parent name means a top-level group - it is not "inside" anything
    ///     and its accessible name does not end in "inside" - and that going back to the top level clears a
    ///     parent that was set.
    /// </summary>
    /// <param name="parentName">The blank parent name.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void RepoGroupHeaderViewModel_BlankParentName_IsNotNested(string? parentName)
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Project");
        header.Update(count: 1, isCollapsed: false, isToggleEnabled: true);
        header.UpdatePlace(depth: 1, parentName: "Client");

        // Act
        header.UpdatePlace(depth: 0, parentName: parentName);

        // Assert
        Assert.Multiple(
            () => Assert.False(header.HasParent),
            () => Assert.Null(header.ParentName),
            () => Assert.Equal("Project, 1 repo, expanded", header.AccessibleName));

        // Act: a blank parent given directly is read the same way
        var other = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Other");
        other.UpdatePlace(depth: 2, parentName: parentName);

        // Assert
        Assert.Multiple(
            () => Assert.False(other.HasParent),
            () => Assert.DoesNotContain("inside", other.AccessibleName));
    }

    /// <summary>
    ///     Test that the built-in sections are never inside a group and so ignore the place they are given.
    /// </summary>
    /// <param name="kindName">The name of the kind of built-in section.</param>
    [Theory]
    [InlineData(nameof(RepoGroupKind.Favorites))]
    [InlineData(nameof(RepoGroupKind.Ungrouped))]
    public void RepoGroupHeaderViewModel_UpdatePlace_BuiltInSection_StaysTopLevel(string kindName)
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(Enum.Parse<RepoGroupKind>(kindName), "Section");

        // Act
        header.UpdatePlace(depth: 3, parentName: "Client");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(0, header.Depth),
            () => Assert.Null(header.ParentName),
            () => Assert.Equal(0, header.IndentWidth));
    }

    /// <summary>
    ///     Test that the header's text form is its accessible name, which names the hosting list item
    ///     for assistive technology instead of the type name.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_ToString_IsTheAccessibleName()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Favorites, "Favorites");
        header.Update(2, isCollapsed: true, isToggleEnabled: true);

        // Act / Assert
        Assert.Equal("Favorites, 2 repos, collapsed", header.ToString());
    }

    /// <summary>
    ///     Test that a header needs a name.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_Constructor_BlankName_Throws()
    {
        // Act / Assert
        Assert.Throws<ArgumentException>(() => new RepoGroupHeaderViewModel(RepoGroupKind.Group, "  "));
        Assert.Throws<ArgumentNullException>(() => new RepoGroupHeaderViewModel(RepoGroupKind.Group, null!));
    }

    /// <summary>
    ///     Test that a user group's color is exposed by name, as the accent's style class, as the
    ///     palette heading and as the accent's description (so it is never conveyed by color alone),
    ///     with change notifications, and that clearing it leaves no color.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateColor_ExposesNameClassHeadingAndDescription()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Assert: no color at first
        Assert.False(header.HasColor);
        Assert.Equal("Group color: None", header.ColorHeading);

        // Act: a color, in any letter case
        header.UpdateColor("teal");

        // Assert
        Assert.Multiple(
            () => Assert.Equal("Teal", header.ColorName),
            () => Assert.True(header.HasColor),
            () => Assert.Equal("groupAccent5", header.ColorStyleClass),
            () => Assert.Equal("Group color: Teal", header.ColorHeading),
            () => Assert.Equal("Group color: Teal", header.ColorDescription),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.ColorStyleClass), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.HasColor), changed));

        // Act: an unknown color, then none
        header.UpdateColor("Plaid");
        Assert.Null(header.ColorName);
        header.UpdateColor("Red");
        header.UpdateColor(null);

        // Assert
        Assert.False(header.HasColor);
        Assert.Equal(string.Empty, header.ColorStyleClass);
    }

    /// <summary>
    ///     Test that Favorites and Ungrouped never show a color, whatever they are given.
    /// </summary>
    /// <param name="kindName">The name of the built-in kind of section.</param>
    [Theory]
    [InlineData(nameof(RepoGroupKind.Favorites))]
    [InlineData(nameof(RepoGroupKind.Ungrouped))]
    public void RepoGroupHeaderViewModel_UpdateColor_BuiltInSection_StaysUncolored(string kindName)
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(Enum.Parse<RepoGroupKind>(kindName), kindName);

        // Act
        header.UpdateColor("Teal");

        // Assert
        Assert.False(header.HasColor);
        Assert.Null(header.ColorName);
    }

    /// <summary>
    ///     Test that the Move up and Move down commands raise move requests only while they are
    ///     available, and follow what the owner says about availability.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_MoveCommands_RaiseRequestsAndFollowAvailability()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var requests = new List<RepoGroupMove>();
        header.MoveRequested += (_, move) => requests.Add(move);
        var notified = 0;
        header.MoveUpCommand.CanExecuteChanged += (_, _) => notified++;

        // Assert: unavailable until the owner says where the group stands
        Assert.False(header.MoveUpCommand.CanExecute(null));
        Assert.False(header.MoveDownCommand.CanExecute(null));

        // Act: both available
        header.UpdateOrder(null, null);
        header.MoveUpCommand.Execute(null);
        header.MoveDownCommand.Execute(null);

        // Assert
        Assert.Equal([RepoGroupMove.Up, RepoGroupMove.Down], requests);
        Assert.True(notified > 0);

        // Act: only down
        header.UpdateOrder("first", null);

        // Assert
        Assert.False(header.MoveUpCommand.CanExecute(null));
        Assert.True(header.MoveDownCommand.CanExecute(null));
    }

    /// <summary>
    ///     Test that a move that is unavailable explains why in its tooltip, an available one says
    ///     what it does, and that Favorites and Ungrouped never offer a move.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateOrder_DisabledMoveExplainsWhy()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var favorites = new RepoGroupHeaderViewModel(RepoGroupKind.Favorites, "Favorites");
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        header.UpdateOrder("This group is already the first group.", null);
        favorites.UpdateOrder(null, null);

        // Assert
        Assert.Equal("This group is already the first group.", header.MoveUpTooltip);
        Assert.Equal("Move this group one place down among its sibling groups", header.MoveDownTooltip);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.MoveUpTooltip), changed);
        Assert.False(favorites.MoveUpCommand.CanExecute(null));
        Assert.False(favorites.MoveDownCommand.CanExecute(null));
        Assert.False(string.IsNullOrWhiteSpace(favorites.MoveUpTooltip));
    }

    /// <summary>
    ///     Test that "Sort by name" is unavailable until the owner says the group can be sorted, raises its
    ///     request when executed, explains why it is unavailable in its tooltip, and is never offered for
    ///     Favorites or Ungrouped.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSort_AvailabilityTooltipAndRequest()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var ungrouped = new RepoGroupHeaderViewModel(RepoGroupKind.Ungrouped, "Ungrouped");
        var requests = 0;
        header.SortByNameRequested += (_, _) => requests++;
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Assert: unavailable until the owner says where the group stands
        Assert.False(header.SortByNameCommand.CanExecute(null));

        // Act: available
        header.UpdateSort(null);
        header.SortByNameCommand.Execute(null);

        // Assert
        Assert.Equal(1, requests);
        Assert.True(header.SortByNameCommand.CanExecute(null));
        Assert.Contains("alphabetically", header.SortByNameTooltip);

        // Act: unavailable with a reason; the built-in section ignores an "available" answer
        header.UpdateSort("Already sorted.");
        ungrouped.UpdateSort(null);

        // Assert
        Assert.False(header.SortByNameCommand.CanExecute(null));
        Assert.Equal("Already sorted.", header.SortByNameTooltip);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.SortByNameTooltip), changed);
        Assert.False(ungrouped.SortByNameCommand.CanExecute(null));
        Assert.False(string.IsNullOrWhiteSpace(ungrouped.SortByNameTooltip));
    }

    /// <summary>
    ///     Test that "Delete group and its contents" can be chosen only while the owner says the group has
    ///     contents, that choosing it raises its own request (not the plain delete's), that the plain delete
    ///     is named "Delete group" for a group with nothing in it and "Delete group, keep contents"
    ///     otherwise, and that Favorites never has contents.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateContents_OffersDeleteWithContentsOnlyForGroupsWithContents()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var favorites = new RepoGroupHeaderViewModel(RepoGroupKind.Favorites, "Favorites");
        var plain = 0;
        var withContents = 0;
        header.RemoveGroupRequested += (_, _) => plain++;
        header.RemoveGroupWithContentsRequested += (_, _) => withContents++;
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Assert: nothing is known yet, so the group is treated as empty
        Assert.False(header.HasContents);
        Assert.False(header.RemoveGroupWithContentsCommand.CanExecute(null));
        Assert.Equal("Delete group", header.RemoveGroupText);

        // Act: the owner says the group has contents
        header.UpdateContents(true);
        favorites.UpdateContents(true);
        header.RemoveGroupWithContentsCommand.Execute(null);
        header.RemoveGroupCommand.Execute(null);

        // Assert
        Assert.True(header.HasContents);
        Assert.True(header.RemoveGroupWithContentsCommand.CanExecute(null));
        Assert.Equal("Delete group, keep contents", header.RemoveGroupText);
        Assert.Contains("keep its repos and subgroups", header.RemoveGroupTooltip);
        Assert.Contains("ungrouped", header.RemoveGroupTooltip);
        Assert.Contains("top-level groups", header.RemoveGroupTooltip);
        Assert.Equal((1, 1), (plain, withContents));
        Assert.Contains(nameof(RepoGroupHeaderViewModel.RemoveGroupText), changed);
        Assert.False(favorites.HasContents);

        // Act: the group is inside another one
        changed.Clear();
        header.UpdatePlace(1, "Client");

        // Assert: the tooltip says they stay in the group this one is inside, and says so when it changes
        Assert.Contains("in the group this one is inside", header.RemoveGroupTooltip);
        Assert.DoesNotContain("ungrouped", header.RemoveGroupTooltip);
        Assert.Contains(nameof(RepoGroupHeaderViewModel.RemoveGroupTooltip), changed);
    }

    /// <summary>
    ///     Test that the owner saying a group has no contents any more takes the delete-with-contents item
    ///     away again, brings back the plain wording and announces the change.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateContents_FalseAfterTrue_RevertsTextAndCommand()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        header.UpdateContents(true);
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        header.UpdateContents(false);

        // Assert
        Assert.Multiple(
            () => Assert.False(header.HasContents),
            () => Assert.False(header.RemoveGroupWithContentsCommand.CanExecute(null)),
            () => Assert.Equal("Delete group", header.RemoveGroupText),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.HasContents), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.RemoveGroupText), changed));
    }

    /// <summary>
    ///     Test that a nested group is returned to the top level by giving it no parent: its depth, parent and
    ///     indent are cleared and its accessible name no longer says it is inside a group; and that a negative
    ///     depth reads as 0, so it is not indented.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdatePlace_BackToTopLevelAndNegativeDepth_AreNotIndented()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Project");
        header.Update(count: 2, isCollapsed: false, isToggleEnabled: true);
        header.UpdatePlace(depth: 2, parentName: "Client");

        // Act
        header.UpdatePlace(depth: 0, parentName: null);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(0, header.Depth),
            () => Assert.Null(header.ParentName),
            () => Assert.False(header.HasParent),
            () => Assert.Equal(0, header.IndentWidth),
            () => Assert.Equal("Project, 2 repos, expanded", header.AccessibleName));

        // Act: a negative depth
        header.UpdatePlace(depth: -4, parentName: "Client");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(0, header.Depth),
            () => Assert.Equal(0, header.IndentWidth));
    }

    /// <summary>
    ///     Test that Favorites and Ungrouped, whichever of them it is, never offer Move up, Move down or Sort by
    ///     name, whatever the owner says, each with an explanation as its tooltip.
    /// </summary>
    /// <param name="kindName">The name of the kind of built-in section.</param>
    [Theory]
    [InlineData(nameof(RepoGroupKind.Favorites))]
    [InlineData(nameof(RepoGroupKind.Ungrouped))]
    public void RepoGroupHeaderViewModel_UpdateOrderAndSort_BuiltInSection_NeverOffersMoveOrSort(string kindName)
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(Enum.Parse<RepoGroupKind>(kindName), "Section");

        // Act
        header.UpdateOrder(null, null);
        header.UpdateSort(null);

        // Assert
        Assert.Multiple(
            () => Assert.False(header.MoveUpCommand.CanExecute(null)),
            () => Assert.False(header.MoveDownCommand.CanExecute(null)),
            () => Assert.False(header.SortByNameCommand.CanExecute(null)),
            () => Assert.False(string.IsNullOrWhiteSpace(header.MoveUpTooltip)),
            () => Assert.False(string.IsNullOrWhiteSpace(header.MoveDownTooltip)),
            () => Assert.False(string.IsNullOrWhiteSpace(header.SortByNameTooltip)));
    }

    /// <summary>
    ///     Test that the "Move into group" item says how many groups it moves when its group is one of several
    ///     selected (like a card's "Remove N selected repos"), that the header reports being selected, and that
    ///     each change is announced.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSelection_MoveIntoMenuTextAndTooltipSayHowManyGroups()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        var changed = new List<string>();
        header.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        // Assert: not selected
        Assert.Multiple(
            () => Assert.Equal(0, header.SelectionSize),
            () => Assert.False(header.IsSelected),
            () => Assert.Equal("Move into group", header.MoveIntoMenuText),
            () => Assert.DoesNotContain("selected", header.MoveIntoMenuTooltip));

        // Act: selected alone
        header.UpdateSelection(1);

        // Assert: selected, the text unchanged
        Assert.Multiple(
            () => Assert.True(header.IsSelected),
            () => Assert.Equal("Move into group", header.MoveIntoMenuText),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.IsSelected), changed));

        // Act: one of three
        changed.Clear();
        header.UpdateSelection(3);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(3, header.SelectionSize),
            () => Assert.Equal("Move 3 selected groups into group", header.MoveIntoMenuText),
            () => Assert.Contains("3 selected groups", header.MoveIntoMenuTooltip),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.MoveIntoMenuText), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.MoveIntoMenuTooltip), changed));

        // Act: the same size again, then none
        changed.Clear();
        header.UpdateSelection(3);
        Assert.Empty(changed);
        header.UpdateSelection(0);

        // Assert
        Assert.Multiple(
            () => Assert.False(header.IsSelected),
            () => Assert.Equal("Move into group", header.MoveIntoMenuText));
    }

    /// <summary>
    ///     Test that Favorites and Ungrouped cannot be selected: whatever the owner says, they are never selected
    ///     and keep the plain menu text.
    /// </summary>
    /// <param name="kindName">The name of the kind of built-in section.</param>
    [Theory]
    [InlineData(nameof(RepoGroupKind.Favorites))]
    [InlineData(nameof(RepoGroupKind.Ungrouped))]
    public void RepoGroupHeaderViewModel_UpdateSelection_BuiltInSection_IsNeverSelected(string kindName)
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(Enum.Parse<RepoGroupKind>(kindName), "Section");

        // Act
        header.UpdateSelection(2);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(0, header.SelectionSize),
            () => Assert.False(header.IsSelected),
            () => Assert.Equal("Move into group", header.MoveIntoMenuText));
    }

    /// <summary>
    ///     Test that the status summary exposes each count, whether it is above zero, and a plural sentence
    ///     per count, joined in the fixed order upgrades, committed agent files, problems.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSummary_ExposesCountsAndSentences()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");

        // Act
        header.UpdateSummary(new RepoGroupStatusSummary(UpgradesAvailable: 3, CommittedAgentFiles: 2, Problems: 4));

        // Assert
        Assert.Multiple(
            () => Assert.Equal(3, header.UpgradeAvailableCount),
            () => Assert.Equal(2, header.CommittedAgentFilesCount),
            () => Assert.Equal(4, header.ProblemCount),
            () => Assert.True(header.HasUpgradesAvailable),
            () => Assert.True(header.HasCommittedAgentFiles),
            () => Assert.True(header.HasProblems),
            () => Assert.Equal("3 repos have upgrades available", header.UpgradeSummaryText),
            () => Assert.Equal("2 repos have committed agent files", header.CommittedAgentFilesSummaryText),
            () => Assert.Equal("4 repos have problems", header.ProblemSummaryText),
            () => Assert.Equal(
                "3 repos have upgrades available, 2 repos have committed agent files, 4 repos have problems",
                header.StatusSummaryText));
    }

    /// <summary>
    ///     Test that a count of one uses the singular sentence, and that a count of zero hides its chip and
    ///     has no sentence.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSummary_OneRepo_UsesTheSingular()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");

        // Act
        header.UpdateSummary(new RepoGroupStatusSummary(UpgradesAvailable: 1, CommittedAgentFiles: 1, Problems: 0));

        // Assert
        Assert.Multiple(
            () => Assert.Equal("1 repo has an upgrade available", header.UpgradeSummaryText),
            () => Assert.Equal("1 repo has committed agent files", header.CommittedAgentFilesSummaryText),
            () => Assert.False(header.HasProblems),
            () => Assert.Null(header.ProblemSummaryText),
            () => Assert.Equal(
                "1 repo has an upgrade available, 1 repo has committed agent files", header.StatusSummaryText));

        // Act: one problem
        header.UpdateSummary(new RepoGroupStatusSummary(0, 0, 1));

        // Assert
        Assert.Multiple(
            () => Assert.Equal("1 repo has a problem", header.ProblemSummaryText),
            () => Assert.Null(header.UpgradeSummaryText),
            () => Assert.Null(header.CommittedAgentFilesSummaryText),
            () => Assert.Equal("1 repo has a problem", header.StatusSummaryText));
    }

    /// <summary>
    ///     Test that the accessible name (and the text form of the row) appends the sentences of the counts
    ///     above zero, after the place in the tree, and is unchanged when no count is above zero.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSummary_AccessibleNameIncludesSummary()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        header.Update(count: 5, isCollapsed: true, isToggleEnabled: true);
        header.UpdatePlace(depth: 1, parentName: "Clients");

        // Act
        header.UpdateSummary(new RepoGroupStatusSummary(UpgradesAvailable: 3, CommittedAgentFiles: 0, Problems: 1));

        // Assert
        const string Expected =
            "Work, 5 repos, collapsed, inside Clients, 3 repos have upgrades available, 1 repo has a problem";
        Assert.Multiple(
            () => Assert.Equal(Expected, header.AccessibleName),
            () => Assert.Equal(Expected, header.ToString()));

        // Act: nothing needs attention any more
        header.UpdateSummary(RepoGroupStatusSummary.Empty);

        // Assert: the plain name again
        Assert.Equal("Work, 5 repos, collapsed, inside Clients", header.AccessibleName);
    }

    /// <summary>
    ///     Test that the summary is updated in place and announces only what changed: a changed count
    ///     announces its count, chip visibility, sentence, the whole summary and the accessible name, and an
    ///     unchanged summary announces nothing.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSummary_AnnouncesOnlyChanges()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Favorites, "Favorites");
        header.UpdateSummary(new RepoGroupStatusSummary(1, 0, 0));
        var changed = new List<string?>();
        header.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act: the same summary again
        header.UpdateSummary(new RepoGroupStatusSummary(1, 0, 0));

        // Assert: nothing announced
        Assert.Empty(changed);

        // Act: only the problems change
        header.UpdateSummary(new RepoGroupStatusSummary(1, 0, 2));

        // Assert: the problem values and the combined texts, nothing about the upgrades or committed files
        Assert.Multiple(
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.ProblemCount), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.HasProblems), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.ProblemSummaryText), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.StatusSummaryText), changed),
            () => Assert.Contains(nameof(RepoGroupHeaderViewModel.AccessibleName), changed),
            () => Assert.DoesNotContain(nameof(RepoGroupHeaderViewModel.UpgradeAvailableCount), changed),
            () => Assert.DoesNotContain(nameof(RepoGroupHeaderViewModel.HasUpgradesAvailable), changed),
            () => Assert.DoesNotContain(nameof(RepoGroupHeaderViewModel.CommittedAgentFilesCount), changed),
            () => Assert.DoesNotContain(nameof(RepoGroupHeaderViewModel.CommittedAgentFilesSummaryText), changed),
            () => Assert.Equal(2, header.ProblemCount));
    }

    /// <summary>
    ///     Test that a summary in which several counts change at once announces the whole summary and the
    ///     accessible name exactly once each, already holding the complete new summary when announced, and
    ///     that giving the same summary again announces nothing.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSummary_SeveralCountsChanged_AnnouncesCompleteSummaryOnce()
    {
        // Arrange: a header whose handler records every accessible name and summary it is told about
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        header.Update(count: 4, isCollapsed: false, isToggleEnabled: true);
        var announcedNames = new List<string>();
        var announcedSummaries = new List<string>();
        header.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RepoGroupHeaderViewModel.AccessibleName))
            {
                announcedNames.Add(header.AccessibleName);
            }
            else if (e.PropertyName == nameof(RepoGroupHeaderViewModel.StatusSummaryText))
            {
                announcedSummaries.Add(header.StatusSummaryText);
            }
        };

        // Act: all three counts change together
        header.UpdateSummary(new RepoGroupStatusSummary(UpgradesAvailable: 2, CommittedAgentFiles: 1, Problems: 3));

        // Assert: one announcement of each, carrying the complete summary
        const string ExpectedSummary =
            "2 repos have upgrades available, 1 repo has committed agent files, 3 repos have problems";
        Assert.Multiple(
            () => Assert.Equal([ExpectedSummary], announcedSummaries),
            () => Assert.Equal([$"Work, 4 repos, expanded, {ExpectedSummary}"], announcedNames));

        // Act: the same summary again
        announcedNames.Clear();
        announcedSummaries.Clear();
        header.UpdateSummary(new RepoGroupStatusSummary(UpgradesAvailable: 2, CommittedAgentFiles: 1, Problems: 3));

        // Assert: nothing announced
        Assert.Multiple(
            () => Assert.Empty(announcedSummaries),
            () => Assert.Empty(announcedNames));
    }

    /// <summary>
    ///     Test that an update in which the count and the collapsed state change at once announces the
    ///     accessible name exactly once, already holding the complete new description when announced.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_Update_CountAndStateChanged_AnnouncesCompleteNameOnce()
    {
        // Arrange: a header whose handler records every accessible name it is told about
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Group, "Work");
        header.Update(count: 1, isCollapsed: false, isToggleEnabled: true);
        var announcedNames = new List<string>();
        header.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RepoGroupHeaderViewModel.AccessibleName))
            {
                announcedNames.Add(header.AccessibleName);
            }
        };

        // Act: the count and the collapsed state change together
        header.Update(count: 3, isCollapsed: true, isToggleEnabled: true);

        // Assert: one announcement, carrying the complete description
        Assert.Equal(["Work, 3 repos, collapsed"], announcedNames);
    }

    /// <summary>
    ///     Test that a negative count, which the owner never gives, is treated as zero.
    /// </summary>
    [Fact]
    public void RepoGroupHeaderViewModel_UpdateSummary_NegativeCounts_AreZero()
    {
        // Arrange
        var header = new RepoGroupHeaderViewModel(RepoGroupKind.Ungrouped, "Ungrouped");

        // Act
        header.UpdateSummary(new RepoGroupStatusSummary(-1, -2, -3));

        // Assert
        Assert.Multiple(
            () => Assert.Equal(0, header.UpgradeAvailableCount),
            () => Assert.Equal(0, header.CommittedAgentFilesCount),
            () => Assert.Equal(0, header.ProblemCount),
            () => Assert.False(header.HasUpgradesAvailable),
            () => Assert.False(header.HasCommittedAgentFiles),
            () => Assert.False(header.HasProblems),
            () => Assert.Equal(string.Empty, header.StatusSummaryText));
    }
}
