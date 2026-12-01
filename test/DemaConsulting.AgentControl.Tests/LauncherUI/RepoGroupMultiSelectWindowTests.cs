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

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Headless tests of selecting several groups in the main window as the user does: Ctrl+click and
///     Shift+click on group headers, how that excludes selecting cards, how selected headers are shown and
///     exposed to assistive technology, and how the header menu and a drag act on all the selected groups.
/// </summary>
/// <remarks>
///     The window shows Favorites with <c>f1</c>; the group Client with its subgroups Alpha (<c>a1</c>) and
///     Project (<c>p1</c>) and then its own <c>c1</c>; the group Home with <c>h1</c> (and the favorite
///     <c>f1</c>); and Ungrouped with <c>u1</c>. Presses, moves and keys are real input events on the headless
///     window; a header is grabbed for a drag with a real press and move on its toggle (which calls the window's
///     <c>DragStarter</c> seam, here a fake that records the dragged data) and the drag is finished with the
///     platform's drag events raised on the window. Runs in the <c>RealProcess</c> collection because showing
///     cards spawns real git subprocesses as part of each card's background repo-state read.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoGroupMultiSelectWindowTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that Ctrl+click on a group header selects the group and Ctrl+click again deselects it, without
    ///     collapsing or expanding it (the header's toggle never sees the press), that Shift+click selects the
    ///     group headers between the anchor and the clicked one with the cards between them not selected, that
    ///     a plain click still collapses the group and leaves the selection as it is, and that a click with a
    ///     modifier on Favorites or Ungrouped selects nothing and collapses nothing.
    /// </summary>
    [Fact]
    public void MainWindow_RepoList_CtrlAndShiftClickHeaders_SelectGroupsWithoutCollapsingThem() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, viewModel) = CreateWindow();

        try
        {
            // Act: Ctrl+click Home, then Ctrl+click Alpha
            ClickHeader(window, "Home", RawInputModifiers.Control);
            ClickHeader(window, "Alpha", RawInputModifiers.Control);

            // Assert: both selected, in list order, as view-model state and as the list's selected rows; the
            // groups are still expanded (the press did not reach the toggle)
            Assert.Equal(["Alpha", "Home"], viewModel.SelectedGroups);
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));
            Assert.False(viewModel.IsGroupCollapsed("Home"));
            Assert.False(viewModel.IsGroupCollapsed("Alpha"));
            Assert.Empty(viewModel.SelectedCards);

            // Act: Ctrl+click Home again
            ClickHeader(window, "Home", RawInputModifiers.Control);

            // Assert
            Assert.Equal(["Alpha"], SelectedHeaderRows(window));
            Assert.False(viewModel.IsGroupCollapsed("Home"));

            // Act: Ctrl+click Client (the anchor), then Shift+click Home: the headers between, not the cards
            ClickHeader(window, "Client", RawInputModifiers.Control);
            ClickHeader(window, "Home", RawInputModifiers.Shift);

            // Assert
            Assert.Equal(["Client", "Alpha", "Project", "Home"], SelectedHeaderRows(window));
            Assert.Empty(SelectedCardRows(window));
            Assert.Empty(viewModel.SelectedCards);

            // Act: a plain click on Project's toggle collapses it and leaves the selection alone
            ClickHeader(window, "Project", RawInputModifiers.None);

            // Assert
            Assert.True(viewModel.IsGroupCollapsed("Project"));
            Assert.Equal(["Client", "Alpha", "Project", "Home"], SelectedHeaderRows(window));

            // Act: a click with Ctrl on Favorites and with Shift on Ungrouped
            ClickHeader(window, "Favorites", RawInputModifiers.Control);
            ClickHeader(window, "Ungrouped", RawInputModifiers.Shift);

            // Assert: nothing selected or collapsed by them
            Assert.Equal(["Client", "Alpha", "Project", "Home"], SelectedHeaderRows(window));
            Assert.False(viewModel.IsGroupCollapsed("Favorites"));
            Assert.False(viewModel.IsGroupCollapsed("Ungrouped"));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that selecting a card clears the selected headers and selecting a header clears the selected
    ///     cards (in the view model and in the list), that Ctrl+A selects the cards and no header, and that
    ///     Favorites and Ungrouped cannot be selected even through assistive technology.
    /// </summary>
    [Fact]
    public void MainWindow_RepoList_GroupAndCardSelection_ExcludeEachOther() => HeadlessTestApp.Run(() =>
    {
        // Arrange: two headers selected
        var (window, viewModel) = CreateWindow();

        try
        {
            ClickHeader(window, "Alpha", RawInputModifiers.Control);
            ClickHeader(window, "Home", RawInputModifiers.Control);
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));

            // Act: a plain click on a card
            ClickCard(window, "u1", RawInputModifiers.None);

            // Assert: only the card is selected
            Assert.Empty(viewModel.SelectedGroups);
            Assert.Empty(SelectedHeaderRows(window));
            Assert.Equal(["u1"], SelectedCardRows(window));
            Assert.False(HeaderModel(window, "Home").IsSelected);

            // Act: Ctrl+click a header with a card selected
            ClickHeader(window, "Project", RawInputModifiers.Control);

            // Assert: the card is no longer selected
            Assert.Equal(["Project"], SelectedHeaderRows(window));
            Assert.Empty(SelectedCardRows(window));
            Assert.Empty(viewModel.SelectedCards);

            // Act: Ctrl+click a card, then Ctrl+A
            ClickCard(window, "p1", RawInputModifiers.Control);

            // Assert: Ctrl+click on a card selects it and ends the header selection too
            Assert.Equal(["p1"], SelectedCardRows(window));
            Assert.Empty(SelectedHeaderRows(window));
            ClickHeader(window, "Client", RawInputModifiers.Control);
            List(window).Focus();
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);

            // Assert: Ctrl+A selects every card and no header
            Assert.Empty(SelectedHeaderRows(window));
            Assert.Empty(viewModel.SelectedGroups);
            Assert.Equal(["f1", "a1", "p1", "c1", "h1", "u1"], SelectedCardRows(window));

            // Act: assistive technology selects a header, the Ungrouped header and then Favorites
            Peer(FindHeaderRow(window, "Home")).GetProvider<ISelectionItemProvider>()!.Select();
            Dispatcher.UIThread.RunJobs();

            // Assert: the header replaced the cards
            Assert.Equal(["Home"], SelectedHeaderRows(window));
            Assert.Empty(SelectedCardRows(window));
            Assert.Equal(["Home"], viewModel.SelectedGroups);

            // Act: the built-in sections cannot be selected, alone or added
            Peer(FindHeaderRow(window, "Ungrouped")).GetProvider<ISelectionItemProvider>()!.AddToSelection();
            Peer(FindHeaderRow(window, "Favorites")).GetProvider<ISelectionItemProvider>()!.Select();
            Dispatcher.UIThread.RunJobs();

            // Assert
            Assert.Empty(SelectedHeaderRows(window));
            Assert.Empty(viewModel.SelectedGroups);
            Assert.False(FindHeaderRow(window, "Favorites").IsSelected);
            Assert.False(FindHeaderRow(window, "Ungrouped").IsSelected);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that a selected group header is exposed to assistive technology: its list row reports it is
    ///     selected, the automation peer of the row says so through the selection-item pattern, and the peer of
    ///     an unselected header says it is not.
    /// </summary>
    [Fact]
    public void MainWindow_RepoList_SelectedGroupHeaders_AreExposedThroughTheRowAndTheAutomationPeers() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, _) = CreateWindow();

        try
        {
            ClickHeader(window, "Alpha", RawInputModifiers.Control);
            ClickHeader(window, "Home", RawInputModifiers.Control);

            // Act
            var selectedPeer = Peer(FindHeaderRow(window, "Alpha"));
            var otherPeer = Peer(FindHeaderRow(window, "Project"));
            var listPeer = Peer(List(window));

            // Assert
            Assert.True(FindHeaderRow(window, "Home").IsSelected);
            Assert.False(FindHeaderRow(window, "Project").IsSelected);
            Assert.True(selectedPeer.GetProvider<ISelectionItemProvider>()!.IsSelected);
            Assert.False(otherPeer.GetProvider<ISelectionItemProvider>()!.IsSelected);
            Assert.True(listPeer.GetProvider<ISelectionProvider>()!.CanSelectMultiple);

            // Act: assistive technology adds a third header to the selection
            otherPeer.GetProvider<ISelectionItemProvider>()!.AddToSelection();
            Dispatcher.UIThread.RunJobs();

            // Assert
            Assert.Equal(["Alpha", "Project", "Home"], SelectedHeaderRows(window));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that a selected group header is drawn with the selected-header highlight (a visible tinted,
    ///     outlined box on the theme's selected-header surface, and a check mark) and an unselected one with
    ///     none, in the light and in the dark theme.
    /// </summary>
    /// <param name="variantName">The theme variant to check.</param>
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void MainWindow_RepoList_SelectedGroupHeaders_UseSelectedSurfaceInLightAndDark(string variantName) => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, _) = CreateWindow();
        var application = Application.Current!;
        var original = application.RequestedThemeVariant;
        application.RequestedThemeVariant = variantName == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;

        try
        {
            Dispatcher.UIThread.RunJobs();

            // Act: Alpha is selected, Project is not
            ClickHeader(window, "Alpha", RawInputModifiers.Control);
            var selected = Highlight(window, "Alpha");
            var other = Highlight(window, "Project");

            // Assert: only the selected header shows the highlight and the check mark
            Assert.True(selected.IsVisible);
            Assert.False(other.IsVisible);
            Assert.True(CheckMark(window, "Alpha").IsVisible);
            Assert.False(CheckMark(window, "Project").IsVisible);
            Assert.False(selected.IsHitTestVisible);

            // Assert: the highlight is the theme's surface and outline, which differ from the page
            Assert.True(selected.TryFindResource("GroupHeaderBackgroundSelected", application.ActualThemeVariant, out var tint));
            Assert.True(selected.TryFindResource("GroupHeaderBorderSelected", application.ActualThemeVariant, out var outline));
            Assert.True(selected.TryFindResource("PageBackground", application.ActualThemeVariant, out var page));
            Assert.Equal(((ISolidColorBrush)tint!).Color, ((ISolidColorBrush)selected.Background!).Color);
            Assert.Equal(((ISolidColorBrush)outline!).Color, ((ISolidColorBrush)selected.BorderBrush!).Color);
            Assert.NotEqual(((ISolidColorBrush)page!).Color, ((ISolidColorBrush)tint).Color);
            Assert.True(selected.BorderThickness.Left >= 2);

            // Act: deselected again
            ClickHeader(window, "Alpha", RawInputModifiers.Control);

            // Assert
            Assert.False(Highlight(window, "Alpha").IsVisible);
            Assert.False(CheckMark(window, "Alpha").IsVisible);
        }
        finally
        {
            application.RequestedThemeVariant = original;
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the "Move into group" item of a header that is one of several selected says how many
    ///     groups it moves and offers only the groups every selected group can go into, that choosing one moves
    ///     all of them into it, that the menu of a header that is not selected acts on that group alone, and
    ///     that a selected group inside another selected group moves with it and is not moved separately.
    /// </summary>
    [Fact]
    public void MainWindow_HeaderMenu_MoveInto_OnSelectedHeader_MovesAllSelectedGroups() => HeadlessTestApp.Run(() =>
    {
        // Arrange: Alpha and Home selected
        var (window, viewModel) = CreateWindow();

        try
        {
            ClickHeader(window, "Alpha", RawInputModifiers.Control);
            ClickHeader(window, "Home", RawInputModifiers.Control);

            // Act: the menu of Home, one of the selected groups
            var menu = OpenHeaderMenu(window, "Home");
            var submenu = menu.Items.OfType<MenuItem>().Single(item => item.Name == "GroupMoveIntoMenuItem");
            var text = submenu.Header?.ToString();
            var tip = ToolTip.GetTip(submenu)?.ToString();
            var items = submenu.Items.OfType<MenuItem>().ToList();
            var targets = items.Where(item => AutomationProperties.GetAutomationId(item) == "GroupMoveIntoItem").ToList();
            var topLevel = items.Any(item => AutomationProperties.GetAutomationId(item) == "GroupMoveToTopLevelMenuItem");
            var newGroup = items.Single(item => AutomationProperties.GetAutomationId(item) == "GroupMoveIntoNewGroupMenuItem");
            var newGroupTip = ToolTip.GetTip(newGroup)?.ToString();
            var targetTip = ToolTip.GetTip(targets.Single())?.ToString();

            // Assert: valid for both - Alpha cannot go into Client again and Home cannot go into itself
            Assert.Equal("Move 2 selected groups into group", text);
            Assert.Equal(
                "Put the 2 selected groups inside another group, a new group or back at the top level, without dragging",
                tip);
            Assert.Equal(["Project"], targets.Select(item => AutomationProperties.GetName(item)));
            Assert.False(topLevel);
            Assert.Equal("Put the 2 selected groups inside the group Client > Project", targetTip);
            Assert.Equal(
                "Create a new group in the place of Alpha, the first of the groups, and put the 2 selected groups inside it",
                newGroupTip);

            // Act: choose Project
            targets.Single().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
            Dispatcher.UIThread.RunJobs();

            // Assert: both are Project's subgroups, in list order, and still selected
            Assert.Equal("Project", viewModel.GetGroupParent("Alpha"));
            Assert.Equal("Project", viewModel.GetGroupParent("Home"));
            Assert.Equal(["Favorites", "Client", "Project", "Alpha", "Home", "Ungrouped"], HeaderNames(window));
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));

            // Act: the menu of Client, which is not selected, acts on Client alone
            menu = OpenHeaderMenu(window, "Client");
            submenu = menu.Items.OfType<MenuItem>().Single(item => item.Name == "GroupMoveIntoMenuItem");
            var plain = submenu.Header?.ToString();
            var plainTargets = submenu.Items.OfType<MenuItem>()
                .Where(item => AutomationProperties.GetAutomationId(item) == "GroupMoveIntoItem")
                .Select(item => AutomationProperties.GetName(item))
                .ToList();
            menu.Hide();
            Dispatcher.UIThread.RunJobs();

            // Assert: no Project, Alpha or Home under Client's own subtree is offered; the selection stays
            Assert.Equal("Move into group", plain);
            Assert.Empty(plainTargets);
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));

            // Act: the menu of Project, which is not selected, acts on Project alone
            menu = OpenHeaderMenu(window, "Project");
            submenu = menu.Items.OfType<MenuItem>().Single(item => item.Name == "GroupMoveIntoMenuItem");
            var projectTip = ToolTip.GetTip(submenu)?.ToString();
            var projectTargets = submenu.Items.OfType<MenuItem>()
                .Where(item => AutomationProperties.GetAutomationId(item) == "GroupMoveIntoItem")
                .Select(item => AutomationProperties.GetName(item))
                .ToList();
            var projectTop = submenu.Items.OfType<MenuItem>()
                .Any(item => AutomationProperties.GetAutomationId(item) == "GroupMoveToTopLevelMenuItem");
            menu.Hide();
            Dispatcher.UIThread.RunJobs();

            // Assert: Project may go to the top level (it is inside Client) or into Home... which is its
            // own descendant now, so it is not offered
            Assert.Equal("Put Project inside another group, a new group or back at the top level, without dragging", projectTip);
            Assert.True(projectTop);
            Assert.Empty(projectTargets);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that "Move to top level" is offered, and moves them all, only when every selected group is
    ///     inside another group, and that a selected group inside another selected group is not moved
    ///     separately.
    /// </summary>
    [Fact]
    public void MainWindow_HeaderMenu_MoveToTopLevel_OnSelectedHeaders_NeedsEveryGroupNested() => HeadlessTestApp.Run(() =>
    {
        // Arrange: Alpha and Project (both inside Client) selected
        var (window, viewModel) = CreateWindow();

        try
        {
            ClickHeader(window, "Alpha", RawInputModifiers.Control);
            ClickHeader(window, "Project", RawInputModifiers.Control);

            // Act
            var menu = OpenHeaderMenu(window, "Project");
            var items = menu.Items.OfType<MenuItem>().Single(item => item.Name == "GroupMoveIntoMenuItem")
                .Items.OfType<MenuItem>().ToList();
            var top = items.Single(item => AutomationProperties.GetAutomationId(item) == "GroupMoveToTopLevelMenuItem");
            var tip = ToolTip.GetTip(top)?.ToString();
            top.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.Hide();
            Dispatcher.UIThread.RunJobs();

            // Assert: both are top-level groups now (the last, in list order)
            Assert.Equal("Take the 2 selected groups out of their parent groups and make them top-level groups", tip);
            Assert.Null(viewModel.GetGroupParent("Alpha"));
            Assert.Null(viewModel.GetGroupParent("Project"));
            Assert.Equal(["Favorites", "Client", "Home", "Alpha", "Project", "Ungrouped"], HeaderNames(window));
            Assert.Equal(["Alpha", "Project"], SelectedHeaderRows(window));

            // Act: Alpha (top level now) and Home (top level) selected: no top-level item
            ClickHeader(window, "Home", RawInputModifiers.Control);
            menu = OpenHeaderMenu(window, "Home");
            var again = menu.Items.OfType<MenuItem>().Single(item => item.Name == "GroupMoveIntoMenuItem")
                .Items.OfType<MenuItem>()
                .Any(item => AutomationProperties.GetAutomationId(item) == "GroupMoveToTopLevelMenuItem");
            menu.Hide();
            Dispatcher.UIThread.RunJobs();

            // Assert
            Assert.False(again);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that "New group..." in the menu of a selected header names the count in its prompt and creates
    ///     the group in the place of the first selected group, with all selected groups inside it in list
    ///     order, keeping them selected and not selecting the new group.
    /// </summary>
    [Fact]
    public void MainWindow_HeaderMenu_MoveInto_NewGroupOnSelectedHeader_WrapsAllSelectedGroups() => HeadlessTestApp.Run(() =>
    {
        // Arrange: Home and Alpha selected, in that order
        var (window, viewModel) = CreateWindow();

        try
        {
            ClickHeader(window, "Home", RawInputModifiers.Control);
            ClickHeader(window, "Alpha", RawInputModifiers.Control);

            // Act: New group... from Home's menu, then cancel
            ChooseMoveIntoNewGroup(window, "Home");
            var prompt = Assert.Single(window.OwnedWindows.OfType<GroupNameWindow>());
            var promptModel = (GroupNameViewModel)prompt.DataContext!;
            var promptText = promptModel.Prompt;
            DialogWindowTests.Click(prompt, "GroupNameCancelButton");
            Dispatcher.UIThread.RunJobs();

            // Assert: nothing changed
            Assert.Equal("Name of the new group to put the 2 selected groups inside:", promptText);
            Assert.DoesNotContain("Pair", viewModel.GroupNames);
            Assert.Equal("Client", viewModel.GetGroupParent("Alpha"));
            Assert.Null(viewModel.GetGroupParent("Home"));

            // Act: again, with a name
            ChooseMoveIntoNewGroup(window, "Home");
            prompt = Assert.Single(window.OwnedWindows.OfType<GroupNameWindow>());
            ((GroupNameViewModel)prompt.DataContext!).Text = "Pair";
            DialogWindowTests.Click(prompt, "GroupNameAcceptButton");
            Dispatcher.UIThread.RunJobs();

            // Assert: Pair is in Alpha's place inside Client, with Alpha and Home inside it; both stay selected
            Assert.Equal("Client", viewModel.GetGroupParent("Pair"));
            Assert.Equal("Pair", viewModel.GetGroupParent("Alpha"));
            Assert.Equal("Pair", viewModel.GetGroupParent("Home"));
            Assert.Equal(["Favorites", "Client", "Pair", "Alpha", "Home", "Project", "Ungrouped"], HeaderNames(window));
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));
            Assert.Equal(["Alpha", "Home"], viewModel.SelectedGroups);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that dragging one of several selected group headers carries every selected group (the grabbed
    ///     one first), keeps the selection when the button is released, dims all the dragged headers while
    ///     the drag lasts, shows no feedback and accepts nothing over one of the dragged groups, and that
    ///     dropping inside another group moves all of them there in list order, leaving them selected; and
    ///     that a group header that is not selected drags alone.
    /// </summary>
    [Fact]
    public void MainWindow_RepoList_DragSelectedHeader_CarriesAllSelectedGroupsAndDropsThemInTheGroup() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: Alpha and Home selected
        var (window, viewModel) = CreateWindow();

        try
        {
            ClickHeader(window, "Alpha", RawInputModifiers.Control);
            ClickHeader(window, "Home", RawInputModifiers.Control);

            // Act: grab Home
            var drag = BeginGroupDrag(window, "Home");

            // Assert: both are carried, the grabbed one first; the selection is intact; both rows are dimmed
            Assert.Equal(["Home", "Alpha"], drag.Transfer!.TryGetValues(MainWindow.RepoGroupDataFormat)!.ToList());
            Assert.Equal(["Alpha", "Home"], viewModel.SelectedGroups);
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));
            Assert.Contains("dragging", FindHeaderRow(window, "Alpha").Classes);
            Assert.Contains("dragging", FindHeaderRow(window, "Home").Classes);
            Assert.DoesNotContain("dragging", FindHeaderRow(window, "Project").Classes);

            // Act: over one of the dragged headers
            var own = PointIn(window, FindHeaderRow(window, "Alpha"), 0.5);
            Raise(window, drag, RawDragEventType.DragEnter, own);
            Raise(window, drag, RawDragEventType.DragOver, own);

            // Assert: no feedback
            Assert.DoesNotContain("dropHeader", FindHeaderRow(window, "Alpha").Classes);

            // Act: over the middle of Project's header, then drop
            var middle = PointIn(window, FindHeaderRow(window, "Project"), 0.5);
            Raise(window, drag, RawDragEventType.DragEnter, middle);
            Raise(window, drag, RawDragEventType.DragOver, middle);
            Assert.Contains("dropHeader", FindHeaderRow(window, "Project").Classes);
            Raise(window, drag, RawDragEventType.Drop, middle);
            await drag.CompleteAsync();

            // Assert: both are inside Project in list order; still selected, and the rows show it
            Assert.Equal("Project", viewModel.GetGroupParent("Alpha"));
            Assert.Equal("Project", viewModel.GetGroupParent("Home"));
            Assert.Equal(["Favorites", "Client", "Project", "Alpha", "Home", "Ungrouped"], HeaderNames(window));
            Assert.Equal(["Alpha", "Home"], viewModel.SelectedGroups);
            Assert.Equal(["Alpha", "Home"], SelectedHeaderRows(window));
            Assert.All(List(window).GetVisualDescendants().OfType<ListBoxItem>(), row => Assert.DoesNotContain("dragging", row.Classes));

            // Act: a header that is not selected drags alone
            var alone = BeginGroupDrag(window, "Client");

            // Assert
            Assert.Equal(["Client"], alone.Transfer!.TryGetValues(MainWindow.RepoGroupDataFormat)!.ToList());
            await alone.CompleteAsync();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that a drag of several groups dropped next to one of its own groups, or inside a group that
    ///     is inside one of them, is refused: nothing changes.
    /// </summary>
    [Fact]
    public void MainWindow_RepoList_DragSelectedHeaders_DropOnOwnGroupOrInsideIt_IsRefused() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: Client and Home selected; Alpha and Project are inside Client
        var (window, viewModel) = CreateWindow();

        try
        {
            ClickHeader(window, "Client", RawInputModifiers.Control);
            ClickHeader(window, "Home", RawInputModifiers.Control);
            var before = HeaderNames(window);
            var drag = BeginGroupDrag(window, "Home");

            // Act: over and dropped on Alpha (inside the dragged Client), and on Home itself
            var inside = PointIn(window, FindHeaderRow(window, "Alpha"), 0.5);
            Drop(window, drag, inside);
            var own = PointIn(window, FindHeaderRow(window, "Home"), 0.5);
            Drop(window, drag, own);
            await drag.CompleteAsync();

            // Assert
            Assert.Equal(before, HeaderNames(window));
            Assert.Equal("Client", viewModel.GetGroupParent("Alpha"));
            Assert.Null(viewModel.GetGroupParent("Home"));
            Assert.Equal(["Client", "Home"], viewModel.SelectedGroups);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Deletes the temporary folders the tests created.
    /// </summary>
    public void Dispose()
    {
        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A card's background git check may still have the folder as its working directory
                // when the window closes; leaving a temporary folder behind is harmless
            }
        }
    }

    /// <summary>
    ///     One drag in progress: the data the window handed to the drag starter and the completion that
    ///     ends the drag.
    /// </summary>
    private sealed class DragSession
    {
        /// <summary>Gets or sets the data being dragged, or <see langword="null"/> before a drag started.</summary>
        public IDataTransfer? Transfer { get; set; }

        /// <summary>Gets the completion that ends the drag, as the operating system does when the button is released.</summary>
        public TaskCompletionSource<DragDropEffects> Completion { get; } = new();

        /// <summary>
        ///     Ends the drag (if it has not ended) and lets the window finish its clean-up.
        /// </summary>
        /// <returns>A task that completes when the window has handled the end of the drag.</returns>
        public async Task CompleteAsync()
        {
            Completion.TrySetResult(DragDropEffects.Move);
            await Completion.Task;
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    ///     Creates a shown main window: Favorites with f1; Client with Alpha (a1), Project (p1) and its own
    ///     c1; Home with h1 (and the favorite f1); and u1 in no group.
    /// </summary>
    /// <returns>The window and its view model.</returns>
    private (MainWindow Window, MainWindowViewModel ViewModel) CreateWindow()
    {
        var settings = new AppSettings
        {
            HasUserRepoOrder = true,
            RecentRepos =
            [
                new RecentRepo { Path = CreateRepoDirectory("c1"), GroupName = "Client" },
                new RecentRepo { Path = CreateRepoDirectory("p1"), GroupName = "Project" },
                new RecentRepo { Path = CreateRepoDirectory("a1"), GroupName = "Alpha" },
                new RecentRepo { Path = CreateRepoDirectory("h1"), GroupName = "Home" },
                new RecentRepo { Path = CreateRepoDirectory("f1"), GroupName = "Home", IsFavorite = true },
                new RecentRepo { Path = CreateRepoDirectory("u1") }
            ],
            GroupParents = new Dictionary<string, string>(RepoGroupName.Comparer)
            {
                ["Client"] = string.Empty,
                ["Alpha"] = "Client",
                ["Project"] = "Client"
            }
        };
        var viewModel = new MainWindowViewModel(settings, configDirectory: CreateTempDirectory());
        var window = new MainWindow { DataContext = viewModel, Height = 1600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // The cards' repo state is read in the background; the tests act on settled cards
        HeadlessTestApp.RunJobsUntilRepoStateSettled(viewModel);
        return (window, viewModel);
    }

    /// <summary>
    ///     Gets the repo list.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <returns>The list.</returns>
    private static ListBox List(MainWindow window) => window.FindControl<ListBox>("RepoListBox")!;

    /// <summary>
    ///     Creates the automation peer of an element.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <returns>The peer.</returns>
    private static AutomationPeer Peer(Control element) => ControlAutomationPeer.CreatePeerForElement(element);

    /// <summary>
    ///     Finds the list row of a section's header.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section's name.</param>
    /// <returns>The row.</returns>
    private static ListBoxItem FindHeaderRow(MainWindow window, string sectionName) =>
        List(window).GetVisualDescendants().OfType<ListBoxItem>()
            .Single(row => row.DataContext is RepoGroupHeaderViewModel header && header.Name == sectionName);

    /// <summary>
    ///     Gets a section header's view model.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section's name.</param>
    /// <returns>The header.</returns>
    private static RepoGroupHeaderViewModel HeaderModel(MainWindow window, string sectionName) =>
        (RepoGroupHeaderViewModel)FindHeaderRow(window, sectionName).DataContext!;

    /// <summary>
    ///     Finds the list row of a repo.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="repoName">The repo's folder name.</param>
    /// <returns>The row.</returns>
    private static ListBoxItem FindRow(MainWindow window, string repoName) =>
        List(window).GetVisualDescendants().OfType<ListBoxItem>()
            .Single(row => row.DataContext is RepoCardViewModel card && card.RepoName == repoName);

    /// <summary>
    ///     Finds the highlight box of a group header.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section's name.</param>
    /// <returns>The border that draws the selection.</returns>
    private static Border Highlight(MainWindow window, string sectionName) =>
        FindHeaderRow(window, sectionName).GetVisualDescendants().OfType<Border>()
            .Single(border => border.Name == "GroupSelectionHighlight");

    /// <summary>
    ///     Finds the check mark of a group header.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section's name.</param>
    /// <returns>The check mark.</returns>
    private static Control CheckMark(MainWindow window, string sectionName) =>
        FindHeaderRow(window, sectionName).GetVisualDescendants().OfType<Control>()
            .Single(control => control.Name == "GroupSelectedCheck");

    /// <summary>
    ///     Lists the names of the sections whose header rows are selected, top to bottom.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <returns>The sections' names.</returns>
    private static List<string> SelectedHeaderRows(MainWindow window) =>
        [.. List(window).GetVisualDescendants().OfType<ListBoxItem>()
            .Where(row => row.IsSelected && row.DataContext is RepoGroupHeaderViewModel)
            .OrderBy(row => row.TranslatePoint(new Point(0, 0), window)!.Value.Y)
            .Select(row => ((RepoGroupHeaderViewModel)row.DataContext!).Name)];

    /// <summary>
    ///     Lists the names of the repos whose rows are selected, top to bottom.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <returns>The repo names.</returns>
    private static List<string> SelectedCardRows(MainWindow window) =>
        [.. List(window).GetVisualDescendants().OfType<ListBoxItem>()
            .Where(row => row.IsSelected && row.DataContext is RepoCardViewModel)
            .OrderBy(row => row.TranslatePoint(new Point(0, 0), window)!.Value.Y)
            .Select(row => ((RepoCardViewModel)row.DataContext!).RepoName)];

    /// <summary>
    ///     Lists the names of the section headers, top to bottom.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <returns>The names.</returns>
    private static List<string> HeaderNames(MainWindow window) =>
        [.. window.GetVisualDescendantsOf<TextBlock>("GroupHeaderNameText")
            .OrderBy(text => text.TranslatePoint(new Point(0, 0), window)!.Value.Y)
            .Select(text => text.Text!)];

    /// <summary>
    ///     Gets the middle of a section header's toggle, in window coordinates.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section's name.</param>
    /// <returns>The point.</returns>
    private static Point HeaderPoint(MainWindow window, string sectionName)
    {
        var toggle = FindHeaderRow(window, sectionName).GetVisualDescendants().OfType<Button>()
            .Single(button => button.Name == "GroupHeaderToggleButton");
        return toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), window)
               ?? throw new InvalidOperationException("The header is not in the window.");
    }

    /// <summary>
    ///     Clicks a section header's toggle with the left button, holding the given keys.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section's name.</param>
    /// <param name="keys">The modifier keys held, if any.</param>
    private static void ClickHeader(MainWindow window, string sectionName, RawInputModifiers keys)
    {
        var point = HeaderPoint(window, sectionName);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton | keys);
        window.MouseUp(point, MouseButton.Left, keys);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    ///     Clicks a card with the left button, holding the given keys.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="repoName">The repo's folder name.</param>
    /// <param name="keys">The modifier keys held, if any.</param>
    private static void ClickCard(MainWindow window, string repoName, RawInputModifiers keys)
    {
        var row = FindRow(window, repoName);
        var point = row.TranslatePoint(new Point(3, row.Bounds.Height / 2), window)
                    ?? throw new InvalidOperationException("The row is not in the window.");
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton | keys);
        window.MouseUp(point, MouseButton.Left, keys);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    ///     Gets a point at a fraction of a row's height, in window coordinates.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="row">The row.</param>
    /// <param name="fraction">The fraction of the row's height, from its top.</param>
    /// <returns>The point.</returns>
    private static Point PointIn(MainWindow window, ListBoxItem row, double fraction) =>
        row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height * fraction), window)
        ?? throw new InvalidOperationException("The row is not in the window.");

    /// <summary>
    ///     Presses the left button on a section header's toggle (as a user grabs a header) and moves the
    ///     pointer far enough to start a drag, with the window's drag starter replaced by one that
    ///     records the dragged data and leaves the drag open.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="sectionName">The section whose header is dragged.</param>
    /// <returns>The drag, whose data has been handed to the drag starter.</returns>
    private static DragSession BeginGroupDrag(MainWindow window, string sectionName)
    {
        var session = new DragSession();
        window.DragStarter = (_, transfer, _) =>
        {
            session.Transfer = transfer;
            return session.Completion.Task;
        };

        var start = HeaderPoint(window, sectionName);
        window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        window.MouseMove(new Point(start.X + 2, start.Y + 20), RawInputModifiers.LeftMouseButton);
        window.MouseUp(new Point(start.X + 2, start.Y + 20), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(session.Transfer);
        return session;
    }

    /// <summary>
    ///     Raises one platform drag event on the window at a point, carrying the dragged data.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="drag">The drag.</param>
    /// <param name="type">The drag event.</param>
    /// <param name="point">The pointer position, in window coordinates.</param>
    private static void Raise(MainWindow window, DragSession drag, RawDragEventType type, Point point)
    {
        window.DragDrop(point, type, drag.Transfer!, DragDropEffects.Move);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    ///     Raises the events of a drop at a point: the pointer enters, moves over the list, and releases.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="drag">The drag.</param>
    /// <param name="point">The pointer position, in window coordinates.</param>
    private static void Drop(MainWindow window, DragSession drag, Point point)
    {
        Raise(window, drag, RawDragEventType.DragEnter, point);
        Raise(window, drag, RawDragEventType.DragOver, point);
        Raise(window, drag, RawDragEventType.Drop, point);
    }

    /// <summary>
    ///     Opens the "..." menu of a group's header and chooses "New group..." in its "Move into group"
    ///     submenu.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="groupName">The group's name.</param>
    private static void ChooseMoveIntoNewGroup(MainWindow window, string groupName)
    {
        var menu = OpenHeaderMenu(window, groupName);
        menu.Items.OfType<MenuItem>().Single(item => item.Name == "GroupMoveIntoMenuItem")
            .Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == "GroupMoveIntoNewGroupMenuItem")
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Hide();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    ///     Opens the "..." menu of a group's header.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="groupName">The group's name.</param>
    /// <returns>The open menu.</returns>
    private static MenuFlyout OpenHeaderMenu(MainWindow window, string groupName)
    {
        var button = window.GetVisualDescendantsOf<Button>("GroupHeaderMenuButton")
            .Single(candidate => candidate.DataContext is RepoGroupHeaderViewModel header && header.Name == groupName);
        var flyout = Assert.IsType<MenuFlyout>(button.Flyout);
        flyout.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        return flyout;
    }

    /// <summary>
    ///     Creates an empty repo folder with the given name under a unique parent.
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
    ///     Creates a unique temporary directory that is removed on disposal.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlGroupSelectWindow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
