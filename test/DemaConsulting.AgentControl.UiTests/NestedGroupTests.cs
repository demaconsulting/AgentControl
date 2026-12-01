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

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;

namespace DemaConsulting.AgentControl.UiTests;

/// <summary>
///     End-to-end tests of nested groups in the real application: creating a group inside another from
///     the header's menu, moving a group into another and back to the top level from the menu or by
///     dragging its header, seeing it listed inside its parent, and keeping the tree after a restart. The
///     hierarchy is checked to be stored in AgentControl's settings only, never in the repository.
/// </summary>
public sealed class NestedGroupTests
{
    /// <summary>
    ///     Choosing "New subgroup..." in a group header's menu, typing a name and confirming lists the
    ///     new group, with no repos, inside its parent (its header says so), stores the hierarchy in the
    ///     settings file only, and shows the same tree after a restart.
    /// </summary>
    [Fact]
    public void GroupHeaderMenu_NewSubgroup_ListsGroupInsideParentStoresHierarchyInSettingsOnlyAndKeepsItAfterRestart()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: the repo is in "Work", another repo is in no group
        using var context = new AgentControlTestContext(customizeSettings: SeedWorkGroupAndUngroupedRepo);
        var mainWindow = context.Launch();
        mainWindow.SetForeground();

        // Act: ... on the Work header > New subgroup...
        Find(mainWindow, "GroupHeaderMenuButton").AsButton().Invoke();
        Find(mainWindow, "GroupNewSubgroupMenuItem").AsMenuItem().Invoke();

        // Act: type a name in the prompt and confirm
        var prompt = context.WaitForWindowWithDescendant("GroupNameTextBox", TimeSpan.FromSeconds(15));
        Assert.NotNull(prompt);
        Find(prompt, "GroupNameTextBox").AsTextBox().Text = "Phase 1";
        Find(prompt, "GroupNameAcceptButton").AsButton().Invoke();

        // Assert: the new group is listed inside Work, with no repos
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(
                ["Work, 1 repo, expanded", "Phase 1, 0 repos, expanded, inside Work", "Ungrouped, 1 repo, expanded"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Assert: the hierarchy is stored in the settings, and nothing was written into the repository
        Assert.True(Retry.WhileFalse(
            () => ReadSettings(context).Contains("\"Phase 1\": \"Work\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.Empty(Directory.EnumerateFileSystemEntries(context.RepoPath));

        // Act: restart the application against the same settings
        context.CloseApplication();
        var restarted = context.Launch();
        restarted.SetForeground();

        // Assert: the same tree
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(restarted).SequenceEqual(
                ["Work, 1 repo, expanded", "Phase 1, 0 repos, expanded, inside Work", "Ungrouped, 1 repo, expanded"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
    }

    /// <summary>
    ///     Choosing "Move into group" in a group header's menu and then another group puts the group inside
    ///     that group (its header says so), stores the hierarchy in the settings file only and shows the same
    ///     tree after a restart; choosing "Move to top level" in the nested group's menu takes it out again.
    ///     This is the menu way to nest groups, which needs no dragging.
    /// </summary>
    [Fact]
    public void GroupHeaderMenu_MoveIntoGroupAndMoveToTopLevel_NestsItThenMovesItBackAndKeepsTreeAfterRestart()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: the repo is in the group "Work", another repo is in the group "Play"
        using var context = new AgentControlTestContext(customizeSettings: SeedWorkAndPlayGroups);
        var mainWindow = context.Launch();
        mainWindow.SetForeground();
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(["Play, 1 repo, expanded", "Work, 1 repo, expanded"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Act: ... on the Work header > Move into group > Play
        ExpandMenuItem(OpenGroupMenuItem(mainWindow, "Work", "GroupMoveIntoMenuItem"));
        Find(mainWindow, "GroupMoveIntoItem", candidate => candidate.Name == "Play").AsMenuItem().Invoke();

        // Assert: Work is listed inside Play, with Play counting the repos of both groups
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(
                ["Play, 2 repos, expanded", "Work, 1 repo, expanded, inside Play"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Assert: the hierarchy is stored in the settings, and nothing was written into the repository
        Assert.True(Retry.WhileFalse(
            () => ReadSettings(context).Contains("\"Work\": \"Play\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.Empty(Directory.EnumerateFileSystemEntries(context.RepoPath));

        // Act: restart the application against the same settings
        context.CloseApplication();
        var restarted = context.Launch();
        restarted.SetForeground();

        // Assert: the same tree
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(restarted).SequenceEqual(
                ["Play, 2 repos, expanded", "Work, 1 repo, expanded, inside Play"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Act: ... on the nested Work header > Move into group > Move to top level
        ExpandMenuItem(OpenGroupMenuItem(restarted, "Work", "GroupMoveIntoMenuItem"));
        Find(restarted, "GroupMoveToTopLevelMenuItem").AsMenuItem().Invoke();

        // Assert: both groups are top-level again, and the settings no longer nest Work
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(restarted).SequenceEqual(["Play, 1 repo, expanded", "Work, 1 repo, expanded"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.True(Retry.WhileFalse(
            () => !ReadSettings(context).Contains("\"Work\": \"Play\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
    }

    /// <summary>
    ///     Choosing "New group..." in the "Move into group" menu of a group header and typing a name wraps
    ///     the group in a new group created in its place (the new header comes where the group was, the
    ///     group's header says it is inside the new one); another group is then moved into the new group
    ///     from its own menu, the hierarchy is stored in the settings file only and the same tree is shown
    ///     after a restart. This is the way to put several groups in a group of their own without dragging.
    /// </summary>
    [Fact]
    public void GroupHeaderMenu_MoveIntoNewGroup_WrapsGroupInNewGroupInItsPlaceThenOtherGroupJoinsItAndKeepsTreeAfterRestart()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: the repo is in the group "Work", another repo is in the group "Play"
        using var context = new AgentControlTestContext(customizeSettings: SeedWorkAndPlayGroups);
        var mainWindow = context.Launch();
        mainWindow.SetForeground();
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(["Play, 1 repo, expanded", "Work, 1 repo, expanded"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Act: ... on the Work header > Move into group > New group..., type a name and confirm
        ExpandMenuItem(OpenGroupMenuItem(mainWindow, "Work", "GroupMoveIntoMenuItem"));
        Find(mainWindow, "GroupMoveIntoNewGroupMenuItem").AsMenuItem().Invoke();
        var prompt = context.WaitForWindowWithDescendant("GroupNameTextBox", TimeSpan.FromSeconds(15));
        Assert.NotNull(prompt);
        Find(prompt, "GroupNameTextBox").AsTextBox().Text = "DEMA";
        Find(prompt, "GroupNameAcceptButton").AsButton().Invoke();

        // Assert: DEMA is where Work was, and Work is inside it
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(
                ["Play, 1 repo, expanded", "DEMA, 1 repo, expanded", "Work, 1 repo, expanded, inside DEMA"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Act: ... on the Play header > Move into group > DEMA
        ExpandMenuItem(OpenGroupMenuItem(mainWindow, "Play", "GroupMoveIntoMenuItem"));
        Find(mainWindow, "GroupMoveIntoItem", candidate => candidate.Name == "DEMA").AsMenuItem().Invoke();

        // Assert: both groups are inside DEMA, which counts the repos of both
        string[] wrapped =
        [
            "DEMA, 2 repos, expanded", "Work, 1 repo, expanded, inside DEMA", "Play, 1 repo, expanded, inside DEMA"
        ];
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(wrapped),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Assert: the hierarchy is stored in the settings, and nothing was written into the repository
        Assert.True(Retry.WhileFalse(
            () => ReadSettings(context) is var text &&
                  text.Contains("\"Work\": \"DEMA\"", StringComparison.Ordinal) &&
                  text.Contains("\"Play\": \"DEMA\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.Empty(Directory.EnumerateFileSystemEntries(context.RepoPath));

        // Act: restart the application against the same settings
        context.CloseApplication();
        var restarted = context.Launch();
        restarted.SetForeground();

        // Assert: the same tree
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(restarted).SequenceEqual(wrapped),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
    }

    /// <summary>
    ///     With the real mouse and keyboard: Ctrl+click on two group headers selects both (without collapsing
    ///     them); choosing "Move into group" in the menu of one of them says it moves 2 selected groups and
    ///     "New group..." with a name creates the group in the place of the first of them with both inside it,
    ///     in the settings file only, and the same tree is shown after a restart.
    /// </summary>
    [Fact]
    public void GroupHeaders_CtrlClickTwoThenMoveIntoNewGroup_PutsBothUnderTheNewGroupInDisplayOrderAndKeepsTreeAfterRestart()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: the repo is in the group "Work", another repo is in the group "Play"
        using var context = new AgentControlTestContext(customizeSettings: SeedWorkAndPlayGroups);
        var mainWindow = context.Launch();
        mainWindow.SetForeground();
        EnlargeWindow(mainWindow);
        var list = Find(mainWindow, "RepoListBox");
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(["Play, 1 repo, expanded", "Work, 1 repo, expanded"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Act: Ctrl+click the Work header, then the Play header
        ClickHeader(context, mainWindow, "Work", VirtualKeyShort.CONTROL);
        ClickHeader(context, mainWindow, "Play", VirtualKeyShort.CONTROL);

        // Assert: both are selected (in list order) and neither collapsed
        Assert.Equal(["Play, 1 repo, expanded", "Work, 1 repo, expanded"], SelectedHeaderNames(list));
        Assert.Equal(["Play, 1 repo, expanded", "Work, 1 repo, expanded"], HeaderNames(mainWindow));

        // Act: ... on the Work header > Move into group; its text says how many groups it moves
        var moveInto = OpenGroupMenuItem(mainWindow, "Work", "GroupMoveIntoMenuItem");
        var moveIntoText = moveInto.Name;
        ExpandMenuItem(moveInto);
        Find(mainWindow, "GroupMoveIntoNewGroupMenuItem").AsMenuItem().Invoke();
        var prompt = context.WaitForWindowWithDescendant("GroupNameTextBox", TimeSpan.FromSeconds(15));
        Assert.NotNull(prompt);
        Find(prompt, "GroupNameTextBox").AsTextBox().Text = "DEMA";
        Find(prompt, "GroupNameAcceptButton").AsButton().Invoke();

        // Assert: DEMA is where Play was, the first selected group, and both groups are inside it
        Assert.Equal("Move 2 selected groups into group", moveIntoText);
        string[] wrapped =
        [
            "DEMA, 2 repos, expanded", "Play, 1 repo, expanded, inside DEMA", "Work, 1 repo, expanded, inside DEMA"
        ];
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(wrapped),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Assert: the hierarchy is stored in the settings, and nothing was written into the repository
        Assert.True(Retry.WhileFalse(
            () => ReadSettings(context) is var text &&
                  text.Contains("\"Work\": \"DEMA\"", StringComparison.Ordinal) &&
                  text.Contains("\"Play\": \"DEMA\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.Empty(Directory.EnumerateFileSystemEntries(context.RepoPath));

        // Act: restart the application against the same settings
        context.CloseApplication();
        var restarted = context.Launch();
        restarted.SetForeground();

        // Assert: the same tree
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(restarted).SequenceEqual(wrapped),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
    }

    /// <summary>
    ///     With the real mouse and keyboard: Ctrl+click on one group header and Shift+click on another selects
    ///     the headers between them (the cards between them are not selected, and no group is collapsed), and a
    ///     plain click on a card clears the selected headers and selects the card alone.
    /// </summary>
    [Fact]
    public void GroupHeaders_ShiftClickRangeAndCardClick_SelectHeadersOnlyThenCardClickClearsThem()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: three groups of one repo each, so the list shows header, card, header, card, header, card
        using var context = new AgentControlTestContext(customizeSettings: SeedThreeGroupsOfOneRepo);
        var mainWindow = context.Launch();
        mainWindow.SetForeground();
        EnlargeWindow(mainWindow);
        var list = Find(mainWindow, "RepoListBox");
        string[] headers = ["GroupA, 1 repo, expanded", "GroupB, 1 repo, expanded", "GroupC, 1 repo, expanded"];
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(headers),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);

        // Act: Ctrl+click GroupA, then Shift+click GroupC
        ClickHeader(context, mainWindow, "GroupA", VirtualKeyShort.CONTROL);
        ClickHeader(context, mainWindow, "GroupC", VirtualKeyShort.SHIFT);

        // Assert: the three headers are selected, none of the cards between them, and nothing collapsed
        Assert.Equal(headers, SelectedHeaderNames(list));
        Assert.Empty(SelectedCardNames(list));
        Assert.Equal(headers, HeaderNames(mainWindow));

        // Act: click a card
        ClickCard(context, mainWindow, "RepoB");

        // Assert: only that card is selected
        Assert.Equal(["RepoB"], SelectedCardNames(list));
        Assert.Empty(SelectedHeaderNames(list));
    }

    /// <summary>
    ///     Dragging a group's header with the real mouse and dropping it on the middle of another group's
    ///     header puts the dragged group inside the other one (its header says so), and stores the hierarchy
    ///     in the settings.
    /// </summary>
    [Fact]
    public void RepoList_DragGroupHeaderOntoMiddleOfAnother_NestsItInside()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: wait until the cards have been read, so the progress strip no longer moves the list under
        // the drag; the repo is in the group "Work", another repo is in the group "Play"
        using var context = new AgentControlTestContext(customizeSettings: SeedWorkAndPlayGroups);
        var mainWindow = context.Launch();
        mainWindow.SetForeground();
        Assert.True(CardRefreshWait.WaitUntilCardsAreRead(mainWindow, TimeSpan.FromSeconds(60)));
        Assert.Equal(["Play, 1 repo, expanded", "Work, 1 repo, expanded"], HeaderNames(mainWindow));

        // Act: grab the Work header and drop it on the middle of the Play header
        var work = Find(mainWindow, "GroupHeaderToggleButton", candidate => candidate.Name.StartsWith("Work", StringComparison.Ordinal));
        var play = Find(mainWindow, "GroupHeaderToggleButton", candidate => candidate.Name.StartsWith("Play", StringComparison.Ordinal));
        DialogInputProbe.Drag(mainWindow, DialogInputProbe.CenterOf(work), DialogInputProbe.CenterOf(play));

        // Assert: Work is listed inside Play, and the hierarchy is stored
        Assert.True(Retry.WhileFalse(
            () => HeaderNames(mainWindow).SequenceEqual(
                ["Play, 2 repos, expanded", "Work, 1 repo, expanded, inside Play"]),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.True(Retry.WhileFalse(
            () => ReadSettings(context).Contains("\"Work\": \"Play\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
    }

    /// <summary>
    ///     Seeds the settings with the repo in the group "Work" and a second repo in the group "Play".
    /// </summary>
    /// <param name="settings">The settings dictionary to edit.</param>
    /// <param name="context">The test context, whose repo is the first one.</param>
    private static void SeedWorkAndPlayGroups(
        Dictionary<string, object?> settings, AgentControlTestContext context)
    {
        var other = Path.Combine(context.RootDirectory, "elsewhere");
        Directory.CreateDirectory(other);
        settings["RecentRepos"] = new object[]
        {
            new { Path = context.RepoPath, GroupName = "Work" },
            new { Path = other, GroupName = "Play" }
        };
    }

    /// <summary>
    ///     Opens the "..." menu of one group header and finds one of its items.
    /// </summary>
    /// <param name="mainWindow">The main window.</param>
    /// <param name="group">The group's name.</param>
    /// <param name="menuItemAutomationId">The AutomationId of the wanted item.</param>
    /// <returns>The menu item.</returns>
    private static AutomationElement OpenGroupMenuItem(Window mainWindow, string group, string menuItemAutomationId)
    {
        Find(mainWindow, "GroupHeaderMenuButton", candidate => candidate.Name == $"Actions for group {group}")
            .AsButton().Invoke();
        return Find(mainWindow, menuItemAutomationId);
    }

    /// <summary>
    ///     Opens a menu item that has a submenu (or clicks it when it does not expose the expand pattern).
    /// </summary>
    /// <param name="item">The menu item.</param>
    private static void ExpandMenuItem(AutomationElement item)
    {
        var expand = item.Patterns.ExpandCollapse.PatternOrDefault;
        if (expand is not null)
        {
            expand.Expand();
        }
        else
        {
            item.AsMenuItem().Invoke();
        }
    }

    /// <summary>
    ///     Seeds the settings with three repos, each in a group of its own (GroupA, GroupB and GroupC).
    /// </summary>
    /// <param name="settings">The settings dictionary to edit.</param>
    /// <param name="context">The test context.</param>
    private static void SeedThreeGroupsOfOneRepo(Dictionary<string, object?> settings, AgentControlTestContext context)
    {
        var repos = new[] { ("RepoA", "GroupA"), ("RepoB", "GroupB"), ("RepoC", "GroupC") }
            .Select(entry => (Path: Path.Combine(context.RootDirectory, entry.Item1), Group: entry.Item2))
            .ToList();
        foreach (var repo in repos)
        {
            Directory.CreateDirectory(repo.Path);
        }

        settings["HasUserRepoOrder"] = true;
        settings["RecentRepos"] = repos.Select(repo => (object)new { repo.Path, GroupName = repo.Group }).ToArray();
    }

    /// <summary>
    ///     Makes the main window tall enough for all the headers and cards of a test to be on screen.
    /// </summary>
    /// <param name="mainWindow">The main window.</param>
    private static void EnlargeWindow(Window mainWindow)
    {
        var transform = mainWindow.Patterns.Transform.PatternOrDefault;
        Assert.NotNull(transform);
        transform.Move(0, 0);
        transform.Resize(900, 800);
        Assert.True(Retry.WhileFalse(
            () => mainWindow.BoundingRectangle.Height >= 700,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result, $"The window is {mainWindow.BoundingRectangle}.");
    }

    /// <summary>
    ///     Clicks a group header's toggle with the real mouse, holding the given modifier keys (a click with
    ///     Ctrl or Shift selects the group instead of collapsing it).
    /// </summary>
    /// <param name="context">The running test context.</param>
    /// <param name="mainWindow">The main window.</param>
    /// <param name="group">The group's name.</param>
    /// <param name="modifiers">The keys to hold down during the click (Ctrl or Shift), if any.</param>
    private static void ClickHeader(
        AgentControlTestContext context, Window mainWindow, string group, params VirtualKeyShort[] modifiers)
    {
        Assert.True(DialogInputProbe.BringToForeground(mainWindow));
        var toggle = Find(
            mainWindow, "GroupHeaderToggleButton", candidate => candidate.Name.StartsWith(group + ",", StringComparison.Ordinal));
        var point = DialogInputProbe.CenterOf(toggle);

        // Wait out the double-click time so two clicks are never taken as a double click
        Thread.Sleep(700);
        using (Keyboard.Pressing(modifiers))
        {
            DialogInputProbe.ClickAt(context, point);
        }

        Thread.Sleep(200);
    }

    /// <summary>
    ///     Clicks a repo card's name with the real mouse (text, not a button, so the click selects the card).
    /// </summary>
    /// <param name="context">The running test context.</param>
    /// <param name="mainWindow">The main window.</param>
    /// <param name="name">The repo's folder name.</param>
    private static void ClickCard(AgentControlTestContext context, Window mainWindow, string name)
    {
        Assert.True(DialogInputProbe.BringToForeground(mainWindow));
        var text = Find(mainWindow, "RepoNameText", candidate => candidate.Name == name);
        var point = DialogInputProbe.CenterOf(text);
        Thread.Sleep(700);
        DialogInputProbe.ClickAt(context, point);
        Thread.Sleep(200);
    }

    /// <summary>
    ///     Lists the names of the section headers whose list rows are selected, from the top of the list down.
    /// </summary>
    /// <param name="list">The repo list.</param>
    /// <returns>The accessible name of the toggle of each selected header row.</returns>
    private static List<string> SelectedHeaderNames(AutomationElement list) =>
        [.. list.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .Where(item => item.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)
            .OrderBy(item => item.BoundingRectangle.Top)
            .Select(item => item.FindFirstDescendant(cf => cf.ByAutomationId("GroupHeaderToggleButton"))?.Name)
            .OfType<string>()];

    /// <summary>
    ///     Lists the names of the repo cards whose list rows are selected, from the top of the list down.
    /// </summary>
    /// <param name="list">The repo list.</param>
    /// <returns>The repo name of each selected card.</returns>
    private static List<string> SelectedCardNames(AutomationElement list) =>
        [.. list.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            .Where(item => item.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)
            .OrderBy(item => item.BoundingRectangle.Top)
            .Select(item => item.FindFirstDescendant(cf => cf.ByAutomationId("RepoNameText"))?.Name)
            .OfType<string>()];

    /// <summary>
    ///     Seeds the settings with the repo in the group "Work" and a second repo in no group.
    /// </summary>
    /// <param name="settings">The settings dictionary to edit.</param>
    /// <param name="context">The test context, whose repo is the first one.</param>
    private static void SeedWorkGroupAndUngroupedRepo(
        Dictionary<string, object?> settings, AgentControlTestContext context)
    {
        var other = Path.Combine(context.RootDirectory, "elsewhere");
        Directory.CreateDirectory(other);
        settings["RecentRepos"] = new object[]
        {
            new { Path = context.RepoPath, GroupName = "Work" },
            new { Path = other }
        };
    }

    /// <summary>
    ///     Lists the names of the section headers currently shown, in order; each names the section, its
    ///     repo count, whether it is expanded and, for a nested group, the group it is inside.
    /// </summary>
    /// <param name="mainWindow">The main window.</param>
    /// <returns>The name of each <c>GroupHeaderToggleButton</c>.</returns>
    private static List<string> HeaderNames(Window mainWindow) =>
        [.. mainWindow.FindAllDescendants(cf => cf.ByAutomationId("GroupHeaderToggleButton"))
            .OrderBy(element => element.BoundingRectangle.Top).Select(element => element.Name)];

    /// <summary>
    ///     Reads the persisted settings file, or an empty string when it does not exist yet.
    /// </summary>
    /// <param name="context">The running test context.</param>
    /// <returns>The file's text.</returns>
    private static string ReadSettings(AgentControlTestContext context)
    {
        var path = Path.Combine(context.ConfigDirectory, "settings.json");
        return File.Exists(path) ? SharedFile.ReadAllText(path) : string.Empty;
    }

    /// <summary>
    ///     Finds an element by AutomationId, waiting for it to appear.
    /// </summary>
    /// <param name="parent">The window or element to search under.</param>
    /// <param name="automationId">The AutomationId to find.</param>
    /// <param name="filter">An extra condition the element has to meet, or <see langword="null"/> for none.</param>
    /// <returns>The element.</returns>
    private static AutomationElement Find(
        AutomationElement parent, string automationId, Func<AutomationElement, bool>? filter = null)
    {
        var element = Retry.WhileNull(
            () => parent.FindAllDescendants(cf => cf.ByAutomationId(automationId))
                .FirstOrDefault(candidate => filter is null || filter(candidate)),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(element);
        return element;
    }
}
