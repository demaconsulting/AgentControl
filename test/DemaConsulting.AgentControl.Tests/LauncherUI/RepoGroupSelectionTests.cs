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
using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests of selecting several groups in <see cref="MainWindowViewModel"/>: which headers can be
///     selected, how Ctrl+click and Shift+click change the selection, that cards and groups are never selected
///     together, what happens to the selection when headers disappear, and which groups a header's menu or a
///     drag from it acts on.
/// </summary>
/// <remarks>
///     The list used by every test shows, top to bottom: Favorites with <c>f1</c>; the group Client with its
///     subgroups Alpha (<c>a1</c>) and Project (<c>p1</c>, <c>p2</c>) and then its own <c>c1</c>; the group
///     Home with <c>h1</c>; and Ungrouped with <c>l1</c> and <c>l2</c>. Each test uses unique temporary repo and
///     configuration directories. Runs in the <c>RealProcess</c> collection because every card's repo state is
///     read in the background (real git subprocesses) from the moment the view model is built; every view
///     model a test builds is tracked, and its reads have finished (and it is disposed) before the folders are
///     removed.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoGroupSelectionTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     The view models built by the running test, settled and disposed before the folders go.
    /// </summary>
    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     Test that Ctrl+click toggles a group in and out of the selection, that the selection is kept in the
    ///     order the list shows the groups (a group followed by its subgroups) whatever order they were clicked
    ///     in, that every selected header knows how many groups are selected, and that an unknown name changes
    ///     nothing.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SelectGroup_Toggle_AddsAndRemovesInDisplayOrder()
    {
        // Arrange
        var viewModel = CreateTree();

        // Act: Home first, then Client
        viewModel.SelectGroup("Home", GroupSelectionMode.Toggle);
        viewModel.SelectGroup("client", GroupSelectionMode.Toggle);

        // Assert: shown order, case of the stored name, and each header's size
        Assert.Equal(["Client", "Home"], viewModel.SelectedGroups);
        Assert.Equal(2, viewModel.SelectedGroupCount);
        Assert.Multiple(
            () => Assert.Equal(2, Header(viewModel, "Client").SelectionSize),
            () => Assert.Equal(2, Header(viewModel, "Home").SelectionSize),
            () => Assert.Equal(0, Header(viewModel, "Alpha").SelectionSize),
            () => Assert.True(Header(viewModel, "Home").IsSelected),
            () => Assert.False(Header(viewModel, "Alpha").IsSelected));

        // Act: toggle Client off, and an unknown name
        viewModel.SelectGroup("Client", GroupSelectionMode.Toggle);
        viewModel.SelectGroup("Missing", GroupSelectionMode.Toggle);

        // Assert
        Assert.Equal(["Home"], viewModel.SelectedGroups);
        Assert.Equal(1, Header(viewModel, "Home").SelectionSize);
        Assert.Equal(0, Header(viewModel, "Client").SelectionSize);
    }

    /// <summary>
    ///     Test that Shift+click selects the group headers between the anchor (the group last clicked with
    ///     Ctrl) and the clicked one in the order the list shows them, the cards between them not counting,
    ///     replacing the selection, and that Ctrl+Shift+click adds the range to the selection.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SelectGroup_Range_SelectsHeadersBetweenAnchorAndClickedOnly()
    {
        // Arrange: the anchor is Client
        var viewModel = CreateTree();
        viewModel.SelectGroup("Client", GroupSelectionMode.Toggle);

        // Act: Shift+click Home, with Alpha, Project and the cards of Client between
        viewModel.SelectGroup("Home", GroupSelectionMode.Range);

        // Assert: headers only
        Assert.Equal(["Client", "Alpha", "Project", "Home"], viewModel.SelectedGroups);
        Assert.Empty(viewModel.SelectedCards);

        // Act: Shift+click Alpha replaces the range, the anchor stays Client
        viewModel.SelectGroup("Alpha", GroupSelectionMode.Range);

        // Assert
        Assert.Equal(["Client", "Alpha"], viewModel.SelectedGroups);

        // Act: a range upwards from the anchor Home to Alpha
        viewModel.SelectGroup("Home", GroupSelectionMode.Toggle);
        viewModel.SelectGroup("Alpha", GroupSelectionMode.Range);

        // Assert: the anchor is Home now; Client leaves the selection
        Assert.Equal(["Alpha", "Project", "Home"], viewModel.SelectedGroups);

        // Act: Ctrl+Shift+click Client adds the range from the anchor Home up to Client
        viewModel.SelectGroup("Client", GroupSelectionMode.AddRange);

        // Assert
        Assert.Equal(["Client", "Alpha", "Project", "Home"], viewModel.SelectedGroups);
    }

    /// <summary>
    ///     Test that a range with no anchor, or with an anchor that is not shown any more, selects just the
    ///     clicked group and makes it the anchor, and that Ctrl+Shift+click then adds to what is selected.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SelectGroup_Range_WithoutShownAnchorSelectsClickedGroupAlone()
    {
        // Arrange / Act: no anchor yet
        var viewModel = CreateTree();
        viewModel.SelectGroup("Project", GroupSelectionMode.Range);

        // Assert: it becomes the anchor
        Assert.Equal(["Project"], viewModel.SelectedGroups);
        viewModel.SelectGroup("Home", GroupSelectionMode.Range);
        Assert.Equal(["Project", "Home"], viewModel.SelectedGroups);

        // Act: the anchor (Alpha) is hidden by collapsing Client, so the selection is pruned too
        viewModel.SelectGroup("Alpha", GroupSelectionMode.Toggle);
        viewModel.ToggleGroupCollapsed("Client");
        viewModel.SelectGroup("Home", GroupSelectionMode.Range);

        // Assert: just Home, as the anchor is gone
        Assert.Equal(["Home"], viewModel.SelectedGroups);

        // Act: the next range starts at Home
        viewModel.SelectGroup("Client", GroupSelectionMode.AddRange);

        // Assert
        Assert.Equal(["Client", "Home"], viewModel.SelectedGroups);
    }

    /// <summary>
    ///     Test that only the headers of the user's own groups can be selected: not Favorites, not Ungrouped,
    ///     not a name that is no group; and that the list's own report is ordered, de-duplicated and cleaned.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SetSelectedGroups_OnlyShownUserGroupsInDisplayOrder()
    {
        // Arrange
        var viewModel = CreateTree();

        // Act / Assert: the reserved sections cannot be selected, however they are asked for
        viewModel.SelectGroup("Favorites", GroupSelectionMode.Toggle);
        viewModel.SelectGroup("Ungrouped", GroupSelectionMode.Range);
        Assert.Empty(viewModel.SelectedGroups);
        Assert.Equal(0, Header(viewModel, "Favorites").SelectionSize);
        Header(viewModel, "Favorites").UpdateSelection(3);
        Assert.Equal(0, Header(viewModel, "Favorites").SelectionSize);

        // Act: the list reports an unordered, partly invalid selection
        viewModel.SetSelectedGroups(["Home", "Favorites", "project", "Missing", "Home", "Ungrouped"]);

        // Assert
        Assert.Equal(["Project", "Home"], viewModel.SelectedGroups);

        // Act: null clears
        viewModel.SetSelectedGroups(null);
        Assert.Empty(viewModel.SelectedGroups);
        Assert.All(viewModel.DisplayedItems.OfType<RepoGroupHeaderViewModel>(), header => Assert.False(header.IsSelected));
    }

    /// <summary>
    ///     Test that selecting groups ends the selection of cards and the other way round, that clearing one
    ///     kind leaves the other as it is, and that the changes are announced for both properties.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupAndCardSelection_AreMutuallyExclusive()
    {
        // Arrange
        var viewModel = CreateTree();
        var changed = new List<string>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);
        viewModel.SetSelectedCards([Card(viewModel, "a1"), Card(viewModel, "h1")]);
        Assert.Equal(2, viewModel.SelectedCount);

        // Act: a group is selected
        changed.Clear();
        viewModel.SelectGroup("Home", GroupSelectionMode.Toggle);

        // Assert: the cards are gone, and both were announced
        Assert.Equal(["Home"], viewModel.SelectedGroups);
        Assert.Empty(viewModel.SelectedCards);
        Assert.Equal(0, Card(viewModel, "a1").SelectionSize);
        Assert.Contains(nameof(MainWindowViewModel.SelectedCards), changed);
        Assert.Contains(nameof(MainWindowViewModel.SelectedGroups), changed);

        // Act: clearing the (empty) card selection leaves the group alone
        viewModel.SetSelectedCards([]);
        Assert.Equal(["Home"], viewModel.SelectedGroups);

        // Act: a card is selected
        changed.Clear();
        viewModel.SetSelectedCards([Card(viewModel, "l1")]);

        // Assert: the group is gone, and its header is not selected any more
        Assert.Empty(viewModel.SelectedGroups);
        Assert.False(Header(viewModel, "Home").IsSelected);
        Assert.Equal(["l1"], viewModel.SelectedCards.Select(card => card.RepoName));
        Assert.Contains(nameof(MainWindowViewModel.SelectedGroups), changed);

        // Act: clearing the (empty) group selection leaves the card alone
        viewModel.SetSelectedGroups([]);
        Assert.Single(viewModel.SelectedCards);

        // Act: a group again; the anchor of the earlier selection is forgotten when a card was selected
        viewModel.SelectGroup("Client", GroupSelectionMode.Toggle);
        viewModel.SetSelectedCards([Card(viewModel, "l1")]);
        viewModel.SelectGroup("Home", GroupSelectionMode.Range);

        // Assert: a range with no anchor selects the clicked group alone
        Assert.Equal(["Home"], viewModel.SelectedGroups);
    }

    /// <summary>
    ///     Test that a selected group that is no longer shown - hidden by a collapsed parent or by the
    ///     filter, removed or renamed - leaves the selection, the others staying selected, and that the
    ///     change is announced so the view can bring itself up to date.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SelectedGroups_AreKeptOnlyWhileTheirHeadersAreShown()
    {
        // Arrange
        var viewModel = CreateTree();
        viewModel.SetSelectedGroups(["Alpha", "Project", "Home"]);
        var changed = new List<string>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        // Act: collapsing Client hides its subgroups
        viewModel.ToggleGroupCollapsed("Client");

        // Assert
        Assert.Equal(["Home"], viewModel.SelectedGroups);
        Assert.Contains(nameof(MainWindowViewModel.SelectedGroups), changed);
        Assert.Equal(1, Header(viewModel, "Home").SelectionSize);
        viewModel.ToggleGroupCollapsed("Client");

        // Act: the filter shows only the matches and their groups
        viewModel.SetSelectedGroups(["Alpha", "Home"]);
        // (the card's full path, because the filter also matches paths and the temp root may contain "h1")
        viewModel.FilterText = Card(viewModel, "h1").RepoPath;

        // Assert: Home is still shown
        Assert.Equal(["Home"], viewModel.SelectedGroups);

        // Act: no match for the selected group
        // (the card's full path, because the filter also matches paths and the temp root may contain "l1")
        viewModel.FilterText = Card(viewModel, "l1").RepoPath;

        // Assert
        Assert.Empty(viewModel.SelectedGroups);
        viewModel.FilterText = string.Empty;

        // Act: a renamed group is not the selected name any more; a removed one is gone
        viewModel.SetSelectedGroups(["Alpha", "Home"]);
        Assert.True(viewModel.RenameGroup("Alpha", "Omega"));
        Assert.Equal(["Home"], viewModel.SelectedGroups);
        Assert.True(viewModel.RemoveGroup("Home"));
        Assert.Empty(viewModel.SelectedGroups);
    }

    /// <summary>
    ///     Test that the groups a header's menu or drag acts on are all the selected groups when the header
    ///     is one of several selected, otherwise just the header's group; and that a group selected inside
    ///     another selected group is not listed, as it moves with the other.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GetActionGroups_AllSelectedWhenOneOfSeveralElseTheGroupAlone()
    {
        // Arrange
        var viewModel = CreateTree();

        // Act / Assert: nothing selected, or the only selected group
        Assert.Equal(["Home"], viewModel.GetActionGroups("home"));
        viewModel.SelectGroup("Home", GroupSelectionMode.Toggle);
        Assert.Equal(["Home"], viewModel.GetActionGroups("Home"));

        // Act / Assert: several selected - every one of them acts on all, an unselected header on itself
        viewModel.SelectGroup("Client", GroupSelectionMode.Toggle);
        Assert.Equal(["Client", "Home"], viewModel.GetActionGroups("Home"));
        Assert.Equal(["Client", "Home"], viewModel.GetActionGroups("client"));
        Assert.Equal(["Alpha"], viewModel.GetActionGroups("Alpha"));
        Assert.Equal(["Missing"], viewModel.GetActionGroups("Missing"));

        // Act / Assert: Alpha is selected inside the selected Client, so it moves with it
        viewModel.SelectGroup("Alpha", GroupSelectionMode.Toggle);
        Assert.Equal(["Client", "Home"], viewModel.GetActionGroups("Alpha"));
        viewModel.SetSelectedGroups(["Client", "Alpha"]);
        Assert.Equal(["Client"], viewModel.GetActionGroups("Alpha"));
    }

    /// <summary>
    ///     Test that the list is asked to bring itself up to date every time the groups may have changed, also
    ///     when the selected groups are the same (the list deselects the rows it moves).
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SelectedGroups_AnnouncedAlsoWhenUnchangedButNotEmpty()
    {
        // Arrange
        var viewModel = CreateTree();
        viewModel.SetSelectedGroups(["Home"]);
        var changed = new List<string>();
        viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName ?? string.Empty);

        // Act: the same groups again, and then the list is rebuilt by a change of a card's group
        viewModel.SetSelectedGroups(["Home"]);
        var announcedForSame = changed.Count(name => name == nameof(MainWindowViewModel.SelectedGroups));
        changed.Clear();
        Assert.True(Card(viewModel, "l1").MoveToGroup("Client"));

        // Assert
        Assert.Equal(1, announcedForSame);
        Assert.Contains(nameof(MainWindowViewModel.SelectedGroups), changed);
        Assert.Equal(["Home"], viewModel.SelectedGroups);

        // Act: nothing selected, nothing announced
        viewModel.SetSelectedGroups([]);
        changed.Clear();
        viewModel.ToggleGroupCollapsed("Client");

        // Assert
        Assert.DoesNotContain(nameof(MainWindowViewModel.SelectedGroups), changed);
    }

    /// <summary>
    ///     Gets a card by repo name.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="name">The repo's folder name.</param>
    /// <returns>The card.</returns>
    private static RepoCardViewModel Card(MainWindowViewModel viewModel, string name) =>
        viewModel.RepoCards.Single(card => card.RepoName == name);

    /// <summary>
    ///     Gets a section header by name.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="name">The section's name.</param>
    /// <returns>The header.</returns>
    private static RepoGroupHeaderViewModel Header(MainWindowViewModel viewModel, string name) =>
        viewModel.DisplayedItems.OfType<RepoGroupHeaderViewModel>().Single(header => header.Name == name);

    /// <summary>
    ///     Creates the list described in the class remarks: stored order l1, h1, c1, p1, a1, f1, p2, l2.
    /// </summary>
    /// <returns>The view model.</returns>
    private MainWindowViewModel CreateTree() =>
        CreateViewModel(
            new Dictionary<string, string> { ["Client"] = string.Empty, ["Alpha"] = "Client", ["Project"] = "Client" },
            new Spec("l1"),
            new Spec("h1", "Home"),
            new Spec("c1", "Client"),
            new Spec("p1", "Project"),
            new Spec("a1", "Alpha"),
            new Spec("f1", "Home", IsFavorite: true),
            new Spec("p2", "Project"),
            new Spec("l2"));

    /// <summary>
    ///     Describes one repo to create for a test.
    /// </summary>
    /// <param name="Name">The repo's folder name (also its display name).</param>
    /// <param name="Group">The repo's group, or <see langword="null"/>.</param>
    /// <param name="IsFavorite">Whether the repo is a favorite.</param>
    private sealed record Spec(string Name, string? Group = null, bool IsFavorite = false);

    /// <summary>
    ///     Creates a view model over repos described by <paramref name="specs"/>.
    /// </summary>
    /// <param name="parents">The stored hierarchy, or <see langword="null"/> for none.</param>
    /// <param name="specs">The repos, in the user's stored order.</param>
    /// <returns>The view model.</returns>
    private MainWindowViewModel CreateViewModel(Dictionary<string, string>? parents, params Spec[] specs)
    {
        var settings = new AppSettings
        {
            // The list is the user's own order, so it is not re-arranged by launch time
            HasUserRepoOrder = true,
            RecentRepos =
            [
                .. specs.Select(spec => new RecentRepo
                {
                    Path = CreateRepoDirectory(spec.Name),
                    GroupName = spec.Group,
                    IsFavorite = spec.IsFavorite
                })
            ],
            GroupParents = new Dictionary<string, string>(parents ?? new Dictionary<string, string>(), RepoGroupName.Comparer)
        };
        settings.RepairGroupSettings();
        var viewModel = new MainWindowViewModel(settings, configDirectory: CreateTempDirectory());
        _viewModels.Add(viewModel);

        // The cards' repo state is read in the background at construction; these tests are about the
        // list, so they start once it has settled. Waited for on a pool thread, so no synchronization
        // context is needed.
        Task.Run(viewModel.WhenRepoStateSettledAsync).GetAwaiter().GetResult();
        return viewModel;
    }

    /// <summary>
    ///     Creates an empty repo folder with the given name under a unique parent, so the card's
    ///     display name is the name.
    /// </summary>
    /// <param name="name">The folder name.</param>
    /// <returns>The folder's path.</returns>
    private string CreateRepoDirectory(string name)
    {
        var path = Path.Combine(CreateTempDirectory(), name);
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main\n");
        return path;
    }

    /// <summary>
    ///     Creates a unique temporary directory that is removed when the test class is disposed.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlGroupSelect-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // No read may still hold a file in a repo folder when the folders are removed. Waited for on a
        // pool thread, so no synchronization context is needed.
        foreach (var viewModel in _viewModels)
        {
            Task.Run(viewModel.WhenRepoStateSettledAsync).GetAwaiter().GetResult();
            viewModel.CloseAsync().GetAwaiter().GetResult();
        }

        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
