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

using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;
using DemaConsulting.AgentControl.UpdateCheck;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Time.Testing;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests how the main window's view model keeps the user's settings: a change made in the window is
///     applied at once and written in the background, a failed write is reported once and the change is
///     kept and written later, and the changes that must be on disk before they are applied (an add, the
///     Settings window's Save) are confirmed saves that change nothing when they fail.
/// </summary>
/// <remarks>
///     The save seam (<see cref="SaveControl"/>) writes the real settings file, counts the writes, can
///     hold them at a gate and can make them fail, so no test depends on timing: a test that reads the
///     file first waits for <see cref="MainWindowViewModel.FlushSettingsAsync"/>. Every view model is
///     created with no synchronization context current, so a failed background write is reported on
///     the writing thread, before the flush that made it completes. Runs in the <c>RealProcess</c>
///     collection because every card's background repo-state read spawns real git subprocesses.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelPersistenceTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     Test that marking a favorite while the settings file is busy changes the card, the settings and
    ///     the list at once, without waiting for the write, and that the favorite reaches the file once
    ///     the write can complete.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Favorite_SaveHeld_AppliedAtOnceAndWrittenAfterFlush()
    {
        // Arrange: two repos, and writes held at a gate
        var fixture = CreateFixture("alpha", "beta");
        var alpha = fixture.Card("alpha");
        fixture.Saving.Gate.Reset();

        // Act: mark the favorite and make the write start (it waits at the gate)
        alpha.IsFavorite = true;
        var flush = fixture.ViewModel.FlushSettingsAsync();
        await fixture.Saving.WaitForStartAsync();

        // Assert: applied everywhere at once, nothing written yet
        Assert.True(alpha.IsFavorite);
        Assert.True(fixture.Settings.RecentRepos.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Equal(["alpha", "beta"], Describe(fixture.ViewModel));
        Assert.False(flush.IsCompleted);
        Assert.Equal(0, fixture.Saving.Saves);

        // Act: the write can complete
        fixture.Saving.Gate.Set();
        var written = await flush;

        // Assert: the file holds the favorite
        Assert.True(written);
        Assert.True(SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Empty(fixture.Failures);
    }

    /// <summary>
    ///     Test that a favorite whose background write fails is kept (on the card, in the settings and in
    ///     the list), that the user is told once however many changes fail in a row, and that the next
    ///     change, once writing works again, writes the favorite with it.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_FavoriteSaveFails_KeptReportedOnceAndSavedWithNextChange()
    {
        // Arrange: two repos, and writes that fail
        var fixture = CreateFixture("alpha", "beta");
        var alpha = fixture.Card("alpha");
        var beta = fixture.Card("beta");
        fixture.Saving.Fail = true;

        // Act: mark a favorite and let the write fail
        alpha.IsFavorite = true;
        var written = await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the favorite is kept, the user was told once (why, and that it is kept), nothing written
        Assert.False(written);
        Assert.True(alpha.IsFavorite);
        Assert.True(fixture.Settings.RecentRepos.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Equal(["alpha", "beta"], Describe(fixture.ViewModel));
        var message = Assert.Single(fixture.Failures);
        Assert.Contains("could not be saved", message, StringComparison.Ordinal);
        Assert.Contains("The disk is full.", message, StringComparison.Ordinal);
        Assert.Contains("stay in effect", message, StringComparison.Ordinal);
        Assert.False(File.Exists(fixture.SettingsPath));

        // Act: another change fails as well
        Assert.True(beta.SetCardColor("Teal"));
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: still told only once
        Assert.Single(fixture.Failures);

        // Act: writing works again and the next change is made
        fixture.Saving.Fail = false;
        Assert.True(beta.MoveToGroup("Work"));
        written = await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the file holds the favorite, the color and the group; no new message
        Assert.True(written);
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos;
        Assert.True(saved.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Equal("Teal", saved.Single(repo => repo.Path == beta.RepoPath).CardColor);
        Assert.Equal("Work", saved.Single(repo => repo.Path == beta.RepoPath).GroupName);
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that moving a repo into a group whose background write fails is applied (the card, the
    ///     settings and the sectioned list) and reported.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_MoveToGroupSaveFails_KeptAndReported()
    {
        // Arrange
        var fixture = CreateFixture("alpha", "beta");
        var alpha = fixture.Card("alpha");
        fixture.Saving.Fail = true;

        // Act
        var moved = alpha.MoveToGroup("Work");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        Assert.True(moved);
        Assert.Equal("Work", alpha.GroupName);
        Assert.Equal("Work", fixture.Settings.RecentRepos.Single(repo => repo.Path == alpha.RepoPath).GroupName);
        Assert.Equal(["[Work]", "alpha", "[Ungrouped]", "beta"], Describe(fixture.ViewModel));
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that a card color whose background write fails is applied and reported.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_CardColorSaveFails_KeptAndReported()
    {
        // Arrange
        var fixture = CreateFixture("alpha");
        var alpha = fixture.Card("alpha");
        fixture.Saving.Fail = true;

        // Act
        var chosen = alpha.SetCardColor("Teal");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        Assert.True(chosen);
        Assert.Equal("Teal", alpha.CardColorName);
        Assert.Equal("Teal", fixture.Settings.RecentRepos.Single().CardColor);
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that a launch whose stamp cannot be written is still recorded (the stamp is kept in
    ///     memory, the list is not re-sorted) and that the failure is reported as a settings problem.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_LaunchRecordSaveFails_StampKeptAndReported()
    {
        // Arrange: a repo with no pin (the launch does not need a package source) and a custom tool
        var fixture = CreateFixture(
            new AppSettings
            {
                LaunchProfiles = LaunchProfileTestData.CustomCommand("my-agent")
            },
            "alpha");
        var alpha = fixture.Card("alpha");
        var recorded = false;
        alpha.LaunchRecorded += (_, _) => recorded = true;
        fixture.Saving.Fail = true;

        // Act
        await alpha.LaunchCommand.ExecuteAsync();
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the tool was requested through the fake starter and the stamp was recorded in memory
        Assert.Single(fixture.Starter.Started);
        Assert.NotNull(alpha.LastLaunchedUtc);
        Assert.NotNull(fixture.Settings.RecentRepos.Single().LastLaunchedUtc);
        Assert.True(recorded);
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that collapsing a section whose background write fails collapses it - from the view model
    ///     API and from the header's own button alike, neither of which throws - and reports the failure
    ///     once.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_CollapseSaveFails_SectionCollapsedAndReported()
    {
        // Arrange: two groups
        var fixture = CreateFixture(("alpha", "Work"), ("beta", "Home"));
        var home = fixture.ViewModel.DisplayedItems.OfType<RepoGroupHeaderViewModel>().Single(h => h.Name == "Home");
        fixture.Saving.Fail = true;

        // Act: collapse one section through the API and the other through its header's button
        fixture.ViewModel.ToggleGroupCollapsed("Work");
        home.ToggleCommand.Execute(null);
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        Assert.True(fixture.ViewModel.IsGroupCollapsed("Work"));
        Assert.True(fixture.ViewModel.IsGroupCollapsed("Home"));
        Assert.Equal(["Work", "Home"], fixture.Settings.CollapsedGroups);
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that renaming a group whose background write fails renames it - its repos and its
    ///     collapsed state follow - and reports the failure.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_RenameGroupSaveFails_RenamedAndReported()
    {
        // Arrange: a collapsed group
        var fixture = CreateFixture(("alpha", "Work"), ("beta", "Work"));
        fixture.ViewModel.ToggleGroupCollapsed("Work");
        await fixture.ViewModel.FlushSettingsAsync();
        fixture.Saving.Fail = true;

        // Act
        var renamed = fixture.ViewModel.RenameGroup("Work", "Office");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        Assert.True(renamed);
        Assert.Equal(["Office"], fixture.ViewModel.GroupNames);
        Assert.All(fixture.Settings.RecentRepos, repo => Assert.Equal("Office", repo.GroupName));
        Assert.True(fixture.ViewModel.IsGroupCollapsed("Office"));
        Assert.Single(fixture.Failures);
        Assert.All(SettingsStore.Load(fixture.ConfigDirectory).RecentRepos, repo => Assert.Equal("Work", repo.GroupName));
    }

    /// <summary>
    ///     Test that removing a group whose background write fails removes it (its repos become
    ///     ungrouped, its collapsed state is forgotten) and reports the failure.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_RemoveGroupSaveFails_RemovedAndReported()
    {
        // Arrange
        var fixture = CreateFixture(("alpha", "Work"), ("beta", null));
        fixture.ViewModel.ToggleGroupCollapsed("Work");
        fixture.Saving.Fail = true;

        // Act
        var removed = fixture.ViewModel.RemoveGroup("Work");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        Assert.True(removed);
        Assert.Empty(fixture.ViewModel.GroupNames);
        Assert.Null(fixture.Card("alpha").GroupName);
        Assert.Empty(fixture.Settings.CollapsedGroups);
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that wrapping a group in a new group stores the hierarchy and the order in exactly one
    ///     save, and that a refused name saves nothing.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_MoveGroupIntoNewGroup_SavesHierarchyAndOrderInOneSave()
    {
        // Arrange: two top-level groups, with the settled saves counted
        var fixture = CreateFixture(("alpha", "Work"), ("beta", "Play"));
        await fixture.ViewModel.FlushSettingsAsync();
        var before = fixture.Saving.Saves;

        // Act: a taken name (other letter case) is refused and saves nothing
        var refused = fixture.ViewModel.MoveGroupIntoNewGroup("Work", "play");
        await fixture.ViewModel.FlushSettingsAsync();
        var afterRefused = fixture.Saving.Saves;

        // Act: wrap Work in DEMA
        var wrapped = fixture.ViewModel.MoveGroupIntoNewGroup("Work", "DEMA");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: one save for the wrap, holding both the hierarchy and the order
        Assert.False(refused);
        Assert.Equal(before, afterRefused);
        Assert.True(wrapped);
        Assert.Equal(before + 1, fixture.Saving.Saves);
        var saved = SettingsStore.Load(fixture.ConfigDirectory);
        Assert.Equal(
            new Dictionary<string, string> { ["Work"] = "DEMA", ["DEMA"] = string.Empty },
            saved.GroupParents);
        Assert.Equal(["Play", "DEMA", "Work"], saved.GroupOrder);
    }

    /// <summary>
    ///     Test that wrapping several groups in a new group stores the hierarchy and the order in exactly
    ///     one save, the new group taking the place of the first of them in display order whatever order they
    ///     were asked for in.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_MoveGroupsIntoNewGroup_SavesHierarchyAndOrderInOneSave()
    {
        // Arrange: three top-level groups shown Home, Play, Work, with the settled saves counted
        var fixture = CreateFixture(("alpha", "Work"), ("beta", "Play"), ("gamma", "Home"));
        await fixture.ViewModel.FlushSettingsAsync();
        var before = fixture.Saving.Saves;

        // Act: wrap Work and Home (asked for in the opposite order)
        var wrapped = fixture.ViewModel.MoveGroupIntoNewGroup(["Work", "Home"], "DEMA");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: one save, holding the hierarchy and the order: DEMA, then Home and Work, then Play
        Assert.True(wrapped);
        Assert.Equal(before + 1, fixture.Saving.Saves);
        var saved = SettingsStore.Load(fixture.ConfigDirectory);
        Assert.Equal(
            new Dictionary<string, string> { ["Work"] = "DEMA", ["Home"] = "DEMA", ["DEMA"] = string.Empty },
            saved.GroupParents);
        Assert.Equal(["DEMA", "Home", "Work", "Play"], saved.GroupOrder);
    }

    /// <summary>
    ///     Test that moving several groups into a group and dropping several groups next to a group each
    ///     store the new hierarchy and order in exactly one save, and that a drop that changes nothing saves
    ///     nothing.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_MoveGroupsIntoAndDropGroups_SaveOncePerOperation()
    {
        // Arrange: four top-level groups shown Home, Play, Work, Zed
        var fixture = CreateFixture(("alpha", "Work"), ("beta", "Play"), ("gamma", "Home"), ("delta", "Zed"));
        await fixture.ViewModel.FlushSettingsAsync();
        var start = fixture.Saving.Saves;

        // Act: Work and Home go into Play
        var moved = fixture.ViewModel.MoveGroupInto(["Work", "Home"], "Play");
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: one save
        Assert.True(moved);
        Assert.Equal(start + 1, fixture.Saving.Saves);
        Assert.Equal("Play", fixture.ViewModel.GetGroupParent("Work"));
        Assert.Equal("Play", fixture.ViewModel.GetGroupParent("Home"));

        // Act: both are dropped before Zed, which takes them out of Play
        var dropped = fixture.ViewModel.DropGroups(["Work", "Home"], new GroupDropTarget("Zed", InsertBefore: true));
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: one more save
        Assert.True(dropped);
        Assert.Equal(start + 2, fixture.Saving.Saves);
        Assert.Null(fixture.ViewModel.GetGroupParent("Work"));
        Assert.Null(fixture.ViewModel.GetGroupParent("Home"));

        // Act: the same drop again changes nothing
        var again = fixture.ViewModel.DropGroups(["Work", "Home"], new GroupDropTarget("Zed", InsertBefore: true));
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: accepted, but nothing saved
        Assert.True(again);
        Assert.Equal(start + 2, fixture.Saving.Saves);
    }

    /// <summary>
    ///     Test that adding a repo whose save fails adds nothing: not to the cards, the displayed list
    ///     or the settings - an add is applied only once it was saved.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_AddRepoSaveFails_NothingAdded()
    {
        // Arrange
        var fixture = CreateFixture("alpha");
        var newRepo = CreateDirectory("gamma");
        fixture.Saving.Fail = true;

        // Act / Assert: the add reports that it was not saved (no one is asked: nothing subscribes)
        var failed = await fixture.ViewModel.AddFoldersAsync([newRepo], null);
        Assert.Equal(AddRepoResult.SaveFailed, Assert.Single(failed).Result);
        Assert.Single(fixture.ViewModel.RepoCards);
        Assert.Single(fixture.Settings.RecentRepos);
        Assert.Single(fixture.ViewModel.DisplayedRepoCards);

        // Act: saving works again, so the same repo can be added
        fixture.Saving.Fail = false;

        // Assert
        Assert.True(await fixture.ViewModel.AddRepoAsync(newRepo));
        Assert.Equal(2, fixture.ViewModel.RepoCards.Count);
        await fixture.ViewModel.FlushSettingsAsync();
        Assert.Equal(2, SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Count);
    }

    /// <summary>
    ///     Test that coloring a group whose background write fails colors the header and the tiles of its
    ///     uncolored repos, and reports the failure.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SetGroupColorSaveFails_KeptAndReported()
    {
        // Arrange: a group color that differs from the tile's automatic (path-hashed) color, so the
        // change is visible whatever the temporary path hashes to
        var fixture = CreateFixture(("alpha", "Work"), ("beta", null));
        var alpha = fixture.Card("alpha");
        var tileBefore = alpha.AvatarStyleClass;
        var groupColor = CardColorPalette.All.First(color => color.Index != alpha.AvatarColorIndex).Name;
        fixture.Saving.Fail = true;

        // Act
        var colored = fixture.ViewModel.SetGroupColor("Work", groupColor);
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        Assert.True(colored);
        Assert.Equal(groupColor, fixture.ViewModel.Settings.FindGroupColor("Work"));
        Assert.NotEqual(tileBefore, alpha.AvatarStyleClass);
        Assert.True(fixture.ViewModel.DisplayedItems.OfType<RepoGroupHeaderViewModel>().Single(header => header.Name == "Work").HasColor);
        Assert.Single(fixture.Failures);
    }

    /// <summary>
    ///     Test that when the save of a multi-folder add fails, nothing at all is added (the whole batch
    ///     is saved once, all or nothing) and every folder that would have been added is reported as not
    ///     saved, with the reason.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_AddRepos_SaveFails_NothingAddedAndEveryFolderReportedNotSaved()
    {
        // Arrange: two new folders and writes that fail
        var fixture = CreateFixture("alpha");
        var first = CreateDirectory("gamma");
        var second = CreateDirectory("delta");
        var shownBefore = Describe(fixture.ViewModel);
        fixture.Saving.Fail = true;

        // Act
        var outcomes = await fixture.ViewModel.AddFoldersAsync([first, second], null);

        // Assert: both reported as not saved (and why), nothing added anywhere
        Assert.Equal([AddRepoResult.SaveFailed, AddRepoResult.SaveFailed], outcomes.Select(outcome => outcome.Result));
        Assert.All(outcomes, outcome => Assert.False(string.IsNullOrWhiteSpace(outcome.Problem)));
        Assert.Equal(["alpha"], fixture.ViewModel.RepoCards.Select(card => card.RepoName));
        Assert.Single(fixture.Settings.RecentRepos);
        Assert.Equal(shownBefore, Describe(fixture.ViewModel));

        // Act: saving works again, so the same folders can be added
        fixture.Saving.Fail = false;
        outcomes = await fixture.ViewModel.AddFoldersAsync([first, second], null);

        // Assert
        Assert.Equal([AddRepoResult.Added, AddRepoResult.Added], outcomes.Select(outcome => outcome.Result));
        await fixture.ViewModel.FlushSettingsAsync();
        Assert.Equal(3, SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Count);
    }

    /// <summary>
    ///     Test that when the save at the end of a background add fails, the user is asked, and Retry
    ///     (once saving works again) adds the whole batch with one more save.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_EnqueueAddRepos_SaveFailsThenRetry_AddsTheBatch()
    {
        // Arrange: saving fails until the user answers Retry
        var fixture = CreateFixture("alpha");
        var first = CreateDirectory("gamma");
        var second = CreateDirectory("delta");
        var questions = new List<string>();
        fixture.ViewModel.AddSaveFailed += (_, request) =>
        {
            questions.Add(request.Message);
            fixture.Saving.Fail = false;
            request.Respond(true);
        };
        fixture.Saving.Fail = true;

        // Act
        var result = await fixture.ViewModel.EnqueueAddReposAsync([first, second], null);

        // Assert: asked once (saying why), then both added and saved
        Assert.False(result.Canceled);
        var question = Assert.Single(questions);
        Assert.Contains("could not be saved", question, StringComparison.Ordinal);
        Assert.Contains("The disk is full.", question, StringComparison.Ordinal);
        Assert.Equal([AddRepoResult.Added, AddRepoResult.Added], result.Outcomes.Select(outcome => outcome.Result));
        Assert.Equal(["alpha", "gamma", "delta"], fixture.ViewModel.RepoCards.Select(card => card.RepoName));
        Assert.Equal(3, SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Count);
        Assert.Equal(1, fixture.Saving.Saves);
        Assert.False(fixture.ViewModel.GlobalProgress.IsActive);
    }

    /// <summary>
    ///     Test that a Retry whose save fails again asks again, and keeps asking until a save succeeds:
    ///     the batch is then added once, with one successful save.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_EnqueueAddRepos_RetryFailsAgain_AsksAgainUntilSaved()
    {
        // Arrange: the save fails for the first two attempts; the user answers Retry each time
        var fixture = CreateFixture("alpha");
        var newRepo = CreateDirectory("gamma");
        var asked = 0;
        fixture.ViewModel.AddSaveFailed += (_, request) =>
        {
            asked++;
            fixture.Saving.Fail = asked < 2;
            request.Respond(true);
        };
        fixture.Saving.Fail = true;

        // Act
        var result = await fixture.ViewModel.EnqueueAddReposAsync([newRepo], null);

        // Assert: asked twice (the first Retry failed too), then added once and saved once
        Assert.Equal(2, asked);
        Assert.Equal(AddRepoResult.Added, Assert.Single(result.Outcomes).Result);
        Assert.Equal(["alpha", "gamma"], fixture.ViewModel.RepoCards.Select(card => card.RepoName));
        Assert.Equal(2, SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Count);
        Assert.Equal(1, fixture.Saving.Saves);
        Assert.Empty(fixture.Failures);
    }

    /// <summary>
    ///     Test that Discard after a failed save leaves memory, the cards, the displayed list and the
    ///     file as they were before the add - including a listed repo the add would have moved into a
    ///     collapsed group (its group, its place and the collapsed state are unchanged).
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_EnqueueAddRepos_SaveFailsThenDiscard_LeavesEverythingAsBeforeTheAddIncludingMovedRepos()
    {
        // Arrange: a collapsed "Work" group, a listed repo outside it, and a new folder; the collapse is
        // written so the file can be compared afterwards
        var fixture = CreateFixture(("alpha", "Work"), ("beta", null), ("omega", null));
        await fixture.ViewModel.WhenRepoStateSettledAsync();
        fixture.ViewModel.ToggleGroupCollapsed("Work");
        await fixture.ViewModel.FlushSettingsAsync();
        var beta = fixture.Card("beta");
        var newRepo = CreateDirectory("gamma");
        var fileBefore = await File.ReadAllTextAsync(fixture.SettingsPath, TestContext.Current.CancellationToken);
        var orderBefore = fixture.Settings.RecentRepos.Select(repo => repo.Path).ToList();
        var shownBefore = Describe(fixture.ViewModel);
        var asked = 0;
        fixture.ViewModel.AddSaveFailed += (_, request) =>
        {
            asked++;
            request.Respond(false);
        };
        fixture.Saving.Fail = true;

        // Act: add the listed repo and the new folder to the collapsed group, then Discard
        var result = await fixture.ViewModel.EnqueueAddReposAsync([beta.RepoPath, newRepo], "Work");
        fixture.Saving.Fail = false;
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: reported as not saved, and nothing changed anywhere
        Assert.Equal(1, asked);
        Assert.Equal([AddRepoResult.SaveFailed, AddRepoResult.SaveFailed], result.Outcomes.Select(outcome => outcome.Result));
        Assert.Null(beta.GroupName);
        Assert.Null(fixture.Settings.RecentRepos.Single(repo => repo.Path == beta.RepoPath).GroupName);
        Assert.Equal(orderBefore, fixture.Settings.RecentRepos.Select(repo => repo.Path));
        Assert.True(fixture.ViewModel.IsGroupCollapsed("Work"));
        Assert.Equal(["alpha", "beta", "omega"], fixture.ViewModel.RepoCards.Select(card => card.RepoName));
        Assert.Equal(shownBefore, Describe(fixture.ViewModel));
        Assert.Equal(fileBefore, await File.ReadAllTextAsync(fixture.SettingsPath, TestContext.Current.CancellationToken));
        Assert.False(fixture.ViewModel.GlobalProgress.IsActive);
    }

    /// <summary>
    ///     Test that Discard after a failed add save keeps the changes the user made in the window
    ///     before the add (still waiting to be written when the add saved) and while being asked: both
    ///     are written, without the discarded add.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_EnqueueAddRepos_SaveFailsThenDiscard_KeepsChangesMadeBeforeAndDuringTheAdd()
    {
        // Arrange: a clock that never fires on its own, so a change waits to be written until a flush
        var fixture = CreateFixture(new AppSettings(), [("alpha", null), ("beta", null)], new FakeTimeProvider());
        var alpha = fixture.Card("alpha");
        var beta = fixture.Card("beta");
        var newRepo = CreateDirectory("gamma");
        fixture.ViewModel.AddSaveFailed += (_, request) =>
        {
            // A change made while the question is shown, then Discard
            Assert.True(beta.SetCardColor("Teal"));
            fixture.Saving.Fail = false;
            request.Respond(false);
        };

        // Act: a change that waits to be written, then an add whose save fails and is discarded
        alpha.IsFavorite = true;
        fixture.Saving.Fail = true;
        var result = await fixture.ViewModel.EnqueueAddReposAsync([newRepo], null);
        var written = await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the add was discarded, both changes are kept and written
        Assert.Equal(AddRepoResult.SaveFailed, Assert.Single(result.Outcomes).Result);
        Assert.True(written);
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos;
        Assert.Equal([alpha.RepoPath, beta.RepoPath], saved.Select(repo => repo.Path));
        Assert.True(saved.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Equal("Teal", saved.Single(repo => repo.Path == beta.RepoPath).CardColor);
        Assert.True(alpha.IsFavorite);
        Assert.Equal("Teal", beta.CardColorName);
    }

    /// <summary>
    ///     Test that a change made in the window while an add is being saved is applied at once and then
    ///     written together with the add, so the file never loses the add to a snapshot taken before it.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_EnqueueAddRepos_ChangeWhileSaving_WrittenWithTheAdd()
    {
        // Arrange: writes held at a gate
        var fixture = CreateFixture("alpha");
        var alpha = fixture.Card("alpha");
        var newRepo = CreateDirectory("gamma");
        fixture.Saving.Gate.Reset();

        // Act: start the add, wait until its save is held, make a change, then let the save complete
        var add = fixture.ViewModel.EnqueueAddReposAsync([newRepo], null);
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        Assert.True(alpha.IsFavorite);
        fixture.Saving.Gate.Set();
        var result = await add;
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the add's save, then one write holding both the add and the change
        Assert.Equal(AddRepoResult.Added, Assert.Single(result.Outcomes).Result);
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos;
        Assert.Equal(2, saved.Count);
        Assert.True(saved.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Equal(2, fixture.Saving.Saves);
    }

    /// <summary>
    ///     Test that closing the window while an add is being saved, after another change was made, writes
    ///     both: the change made meanwhile is written together with the add once the add's write
    ///     succeeded, rather than over it without the add. Runs on the headless UI thread, which the close
    ///     no longer blocks: the add's own completion runs on it while the close waits.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_Dispose_WhileAddSavingAfterAnotherChange_WritesAddAndChange() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: writes held at a gate
        var fixture = CreateFixture("alpha");
        var alpha = fixture.Card("alpha");
        var gamma = CreateDirectory("gamma");
        fixture.Saving.Gate.Reset();

        // Act: start the add and wait until its save is held, make a change (deferred while the add
        // saves), then let the save go and close in the same UI-thread turn
        var add = fixture.ViewModel.EnqueueAddReposAsync([gamma], null);
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        fixture.Saving.Gate.Set();
        await fixture.ViewModel.CloseAsync();

        // Assert: the file holds both the add and the change
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos;
        Assert.Equal(2, saved.Count);
        Assert.Contains(saved, repo => repo.Path == gamma);
        Assert.True(saved.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);

        // The add's completion was queued on the UI thread and is dropped with the test's application
        _ = add;
    });

    /// <summary>
    ///     Test that a change made while an add's write is held, followed by a close whose wait runs out
    ///     before that write ends, is still written: the close returns at once, and its write follows the
    ///     add's once that succeeded, so the file holds both the add and the change. The add's write is
    ///     held at its own <see cref="TaskCompletionSource{TResult}"/> and the close waits for nothing, so
    ///     no timing is involved.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_Dispose_AddWriteRunningPastTheWait_ChangeWrittenAfterTheAdd() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: the add's write held, and a close that does not wait
        var fixture = CreateFixture(new AppSettings(), [("alpha", null)], settingsFlushTimeout: TimeSpan.Zero);
        var alpha = fixture.Card("alpha");
        var gamma = CreateDirectory("gamma");
        var addWrite = fixture.Saving.HoldNextWrite();

        // Act: start the add and wait until its write is held, make a change (deferred while the add
        // saves), close while the write is still held, then let the write succeed and wait for the
        // close's write
        var add = fixture.ViewModel.EnqueueAddReposAsync([gamma], null);
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        fixture.ViewModel.Dispose();
        addWrite.SetResult(true);
        var written = await fixture.ViewModel.CloseSettingsWrite!;

        // Assert: the add's write, then the close's, and the file holds the add and the change
        Assert.True(written);
        Assert.Equal(2, fixture.Saving.Saves);
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos;
        Assert.Equal([alpha.RepoPath, gamma], saved.Select(repo => repo.Path));
        Assert.True(saved.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);

        // The add's completion was queued on the UI thread and is dropped with the test's application
        _ = add;
    });

    /// <summary>
    ///     Test that when an add's write fails after the window closed, while the close's write waits for
    ///     it, the change made meanwhile is still written and the add is not: with nobody left to offer
    ///     Retry, the add is discarded and everything else is kept.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_Dispose_AddWriteFailsDuringTheClose_ChangeWrittenWithoutTheAdd() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: the add's write held, and a close that does not wait
        var fixture = CreateFixture(new AppSettings(), [("alpha", null)], settingsFlushTimeout: TimeSpan.Zero);
        var alpha = fixture.Card("alpha");
        var gamma = CreateDirectory("gamma");
        var addWrite = fixture.Saving.HoldNextWrite();

        // Act: start the add and wait until its write is held, make a change, close, then make the
        // held write fail and wait for the close's write and the add
        var add = fixture.ViewModel.EnqueueAddReposAsync([gamma], null);
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        fixture.ViewModel.Dispose();
        addWrite.SetResult(false);
        var written = await fixture.ViewModel.CloseSettingsWrite!;
        await add;

        // Assert: only the close's write succeeded; the file holds the change and not the add
        Assert.True(written);
        Assert.Equal(1, fixture.Saving.Saves);
        var saved = Assert.Single(SettingsStore.Load(fixture.ConfigDirectory).RecentRepos);
        Assert.Equal(alpha.RepoPath, saved.Path);
        Assert.True(saved.IsFavorite);

        // Assert: the closed view model adopted nothing
        Assert.Equal(["alpha"], fixture.ViewModel.RepoCards.Select(card => card.RepoName));
    });

    /// <summary>
    ///     Test the order of the writes when the window closes while an add's write is held: the close's
    ///     write does not start while the add's runs, it starts only after the add's write has ended, and
    ///     nothing is written after it, so the older add write can never follow the close's snapshot.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_Dispose_AddWriteHeld_CloseWriteIsTheLastWrite() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: the add's write held, and a close that does not wait
        var fixture = CreateFixture(new AppSettings(), [("alpha", null)], settingsFlushTimeout: TimeSpan.Zero);
        var alpha = fixture.Card("alpha");
        var gamma = CreateDirectory("gamma");
        var addWrite = fixture.Saving.HoldNextWrite();

        // Act: start the add and wait until its write is held, make a change and close
        var add = fixture.ViewModel.EnqueueAddReposAsync([gamma], null);
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        fixture.ViewModel.Dispose();

        // Assert: while the add's write is held, it is the only write that started
        Assert.Equal([WriteStage.Started], fixture.Saving.Log.Select(entry => entry.Stage));

        // Act: let the add's write end and wait for the close's write
        addWrite.SetResult(true);
        await fixture.ViewModel.CloseSettingsWrite!;

        // Assert: the add's write ended before the close's started, and the close's write - holding the
        // add and the change - is the last one
        var log = fixture.Saving.Log;
        Assert.Equal(
            [WriteStage.Started, WriteStage.Written, WriteStage.Started, WriteStage.Written],
            log.Select(entry => entry.Stage));
        Assert.Contains(log[1].Settings.RecentRepos, repo => repo.Path == gamma);
        Assert.False(log[1].Settings.RecentRepos.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
        Assert.Contains(log[3].Settings.RecentRepos, repo => repo.Path == gamma);
        Assert.True(log[3].Settings.RecentRepos.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);

        // The add's completion was queued on the UI thread and is dropped with the test's application
        _ = add;
    });

    /// <summary>
    ///     Test that two confirmed saves that overlap at the close - an add, and the Settings window's
    ///     settings saved while the add's write is held - leave the file with the change of each one
    ///     whose write succeeded and without the change of each one whose write failed, with no other
    ///     change made. The Settings window's candidate was built without the add (not adopted yet), so
    ///     when both succeed only the close's own write puts both on disk. Each write is held at its own
    ///     <see cref="TaskCompletionSource{TResult}"/> and the close waits for nothing, so no timing is
    ///     involved.
    /// </summary>
    /// <param name="addSucceeds">Whether the add's write succeeds.</param>
    /// <param name="settingsSucceed">Whether the Settings window's write succeeds.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void MainWindowViewModel_Dispose_OverlappingAddAndSettingsSaves_FileHoldsEachChangeThatSucceeded(
        bool addSucceeds, bool settingsSucceed) => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: both writes held, and a close that does not wait
        var fixture = CreateFixture(new AppSettings(), [("alpha", null)], settingsFlushTimeout: TimeSpan.Zero);
        var alpha = fixture.Card("alpha");
        var gamma = CreateDirectory("gamma");
        var addWrite = fixture.Saving.HoldNextWrite();
        var settingsWrite = fixture.Saving.HoldNextWrite();

        // Act: start the add and wait until its write is held, save the Settings window's settings
        // (their write waits behind the add's), close, then release both writes and wait for the close's
        var add = fixture.ViewModel.EnqueueAddReposAsync([gamma], null);
        await fixture.Saving.WaitForStartAsync();
        var apply = fixture.ViewModel.ApplySettingsAsync(new AppSettings { GitExecutablePath = "new-git" });
        fixture.ViewModel.Dispose();
        addWrite.SetResult(addSucceeds);
        settingsWrite.SetResult(settingsSucceed);
        var written = await fixture.ViewModel.CloseSettingsWrite!;
        await add;
        if (settingsSucceed)
        {
            await apply;
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => apply);
        }

        // Assert: the close's write succeeded, and the file holds exactly the changes that succeeded
        Assert.True(written);
        string[] expectedRepos = addSucceeds ? [alpha.RepoPath, gamma] : [alpha.RepoPath];
        var saved = SettingsStore.Load(fixture.ConfigDirectory);
        Assert.Equal(expectedRepos, saved.RecentRepos.Select(repo => repo.Path));
        Assert.Equal(settingsSucceed ? "new-git" : null, saved.GitExecutablePath);
    });
    /// <summary>
    ///     Test that an add whose save is still running when the window closes is decided once, by the
    ///     close: the close writes it with the change made meanwhile, and when the add's own completion
    ///     runs afterwards it adopts nothing - no card is built, the live settings and the displayed
    ///     list stay as the close left them, and nothing more is written.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_Dispose_WhileAddSaving_AddCompletionChangesNothingAfterTheClose() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: writes held at a gate
        var fixture = CreateFixture("alpha");
        var alpha = fixture.Card("alpha");
        var gamma = CreateDirectory("gamma");
        fixture.Saving.Gate.Reset();

        // Act: start the add and wait until its save is held, make a change (deferred while the add
        // saves), let the save go and close in the same UI-thread turn, then let the add's own
        // completion run on the UI thread
        var add = fixture.ViewModel.EnqueueAddReposAsync([gamma], null);
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        fixture.Saving.Gate.Set();
        var closing = fixture.ViewModel.CloseAsync();
        var shownAtClose = Describe(fixture.ViewModel);
        await add;
        await closing;

        // Assert: the closed view model was not changed by the add's completion
        Assert.Equal(["alpha"], fixture.ViewModel.RepoCards.Select(card => card.RepoName));
        Assert.Equal([alpha.RepoPath], fixture.Settings.RecentRepos.Select(repo => repo.Path));
        Assert.Equal(shownAtClose, Describe(fixture.ViewModel));

        // Assert: the add was written once, by the close, with the change made meanwhile
        Assert.Equal(2, fixture.Saving.Saves);
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos;
        Assert.Equal([alpha.RepoPath, gamma], saved.Select(repo => repo.Path));
        Assert.True(saved.Single(repo => repo.Path == alpha.RepoPath).IsFavorite);
    });

    /// <summary>
    ///     Test that close requests made one inside the other on the UI thread (the window's closing
    ///     handler and a shutdown, or a dispose) run the close once: all get the same task, the settings
    ///     are written once (by the close's write), and all complete.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_CloseAsync_ReentrantCallers_RunTheCloseOnceAndShareOneTask()
    {
        // Arrange: a view model
        var fixture = CreateFixture("alpha");
        var savesBefore = fixture.Saving.Saves;

        // Act: close, close again (as the closing handler and a shutdown may, one inside the other), and
        // dispose, all on the calling (UI) thread
        var first = fixture.ViewModel.CloseAsync();
        var second = fixture.ViewModel.CloseAsync();
        fixture.ViewModel.Dispose();
        await Task.WhenAll(first, second);

        // Assert: one shared task, and the close's write happened once
        Assert.Same(first, second);
        Assert.Same(first, fixture.ViewModel.CloseAsync());
        Assert.True(await fixture.ViewModel.CloseSettingsWrite!);
        Assert.Equal(savesBefore + 1, fixture.Saving.Saves);
    }

    /// <summary>
    ///     Test that a view model made on the UI thread refuses to start its close on another thread -
    ///     it would change UI-owned state there - and is left open: the close then runs as usual on the
    ///     UI thread, and a request made from another thread after that just gets the shared task.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_CloseAsync_OffTheUiThread_ThrowsAndLeavesTheViewModelOpen() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: a view model made on the UI thread
        var configDirectory = CreateDirectory("config");
        var viewModel = new MainWindowViewModel(new AppSettings(), configDirectory: configDirectory);

        // Act: a background thread tries to close it
        Exception? refused = null;
        try
        {
            await Task.Factory.StartNew(
                () => viewModel.CloseAsync(),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }
        catch (InvalidOperationException ex)
        {
            refused = ex;
        }

        // Assert: refused, and the close did not start
        Assert.IsType<InvalidOperationException>(refused);
        Assert.Null(viewModel.CloseSettingsWrite);

        // Act: the close on the UI thread, then a background request after it
        var closing = viewModel.CloseAsync();
        var later = await Task.Factory.StartNew(
            () => viewModel.CloseAsync(),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
        await closing;

        // Assert: it got the shared task
        Assert.Same(closing, later);
        Assert.NotNull(viewModel.CloseSettingsWrite);
    });

    /// <summary>
    ///     Test that a Settings save whose write is still running when the window closes adopts nothing
    ///     when it ends afterwards: the live settings are not replaced and the theme is not applied,
    ///     while the write itself still puts the new settings on disk.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_Dispose_WhileSettingsSaving_SettingsCompletionAdoptsNothingAfterTheClose() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: writes held at a gate, a recording theme applier, and a close that does not wait
        var applied = new List<ThemePreference>();
        var fixture = CreateFixture(
            new AppSettings(), [("alpha", null)], applyTheme: applied.Add, settingsFlushTimeout: TimeSpan.Zero);
        fixture.Saving.Gate.Reset();

        // Act: apply new settings and wait until their write is held, close, then let the write
        // complete and the save's own completion run on the UI thread
        var apply = fixture.ViewModel.ApplySettingsAsync(new AppSettings { GitExecutablePath = "new-git", Theme = ThemePreference.Dark });
        await fixture.Saving.WaitForStartAsync();
        fixture.ViewModel.Dispose();
        fixture.Saving.Gate.Set();
        await apply;
        await fixture.ViewModel.CloseSettingsWrite!;

        // Assert: nothing adopted into the closed view model, and the write put the settings on disk
        Assert.Same(fixture.Settings, fixture.ViewModel.Settings);
        Assert.Null(fixture.ViewModel.Settings.GitExecutablePath);
        Assert.Empty(applied);
        Assert.Equal("new-git", SettingsStore.Load(fixture.ConfigDirectory).GitExecutablePath);
    });

    /// <summary>
    ///     Test that a failed save with nobody to ask (no subscriber to the question) discards the add.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_EnqueueAddRepos_SaveFailsWithNoOneToAsk_Discards()
    {
        // Arrange
        var fixture = CreateFixture("alpha");
        var newRepo = CreateDirectory("gamma");
        fixture.Saving.Fail = true;

        // Act
        var result = await fixture.ViewModel.EnqueueAddReposAsync([newRepo], null);

        // Assert
        var outcome = Assert.Single(result.Outcomes);
        Assert.Equal(AddRepoResult.SaveFailed, outcome.Result);
        Assert.Contains("The disk is full.", outcome.Problem, StringComparison.Ordinal);
        Assert.Single(fixture.ViewModel.RepoCards);
        Assert.Single(fixture.Settings.RecentRepos);
    }

    /// <summary>
    ///     Test that removing a repo whose background write fails removes it from the list at once (and
    ///     retires its card), reports the failure, and that the next change writes the removal.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_RemoveRepoSaveFails_RemovedReportedAndSavedWithNextChange()
    {
        // Arrange: both repos written, then writes that fail
        var fixture = CreateFixture("alpha", "beta");
        var alpha = fixture.Card("alpha");
        var beta = fixture.Card("beta");
        beta.IsFavorite = true;
        await fixture.ViewModel.FlushSettingsAsync();
        fixture.Saving.Fail = true;

        // Act
        fixture.ViewModel.RemoveRepo(alpha);
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: removed in memory, still in the file, reported
        Assert.DoesNotContain(alpha, fixture.ViewModel.RepoCards);
        Assert.Single(fixture.Settings.RecentRepos);
        Assert.Equal(2, SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Count);
        Assert.Single(fixture.Failures);

        // Act: writing works again and the next change is made
        fixture.Saving.Fail = false;
        beta.IsFavorite = false;
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the file no longer lists the removed repo
        var saved = Assert.Single(SettingsStore.Load(fixture.ConfigDirectory).RecentRepos);
        Assert.Equal(beta.RepoPath, saved.Path);
        Assert.False(saved.IsFavorite);
    }

    /// <summary>
    ///     Test that a removed repo's card is retired: after the removal it can no longer report
    ///     anything to the user (here: an error that the same action raised before the removal).
    /// </summary>
    [Fact]
    public void MainWindowViewModel_RemoveRepo_RetiresTheCard()
    {
        // Arrange: a card whose select-package action reports an error (no package source configured)
        var fixture = CreateFixture("alpha", "beta");
        var alpha = fixture.Card("alpha");
        var errors = new List<string>();
        alpha.ErrorOccurred += (_, message) => errors.Add(message);
        alpha.SelectPackageCommand.Execute(null);
        Assert.Single(errors);

        // Act: the repo is removed, then the same action is tried again
        fixture.ViewModel.RemoveRepo(alpha);
        alpha.SelectPackageCommand.Execute(null);

        // Assert: nothing was reported for the removed card
        Assert.Single(errors);
        Assert.DoesNotContain(alpha, fixture.ViewModel.RepoCards);
    }

    /// <summary>
    ///     Test that every change is written to the file as well as applied (the success side of the
    ///     failure tests above).
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ChangesThatSave_AreAppliedAndWritten()
    {
        // Arrange
        var fixture = CreateFixture("alpha", "beta");
        var alpha = fixture.Card("alpha");

        // Act
        alpha.IsFavorite = true;
        Assert.True(alpha.MoveToGroup("Work"));
        Assert.True(alpha.SetCardColor("teal"));
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        var saved = SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Single(repo => repo.Path == alpha.RepoPath);
        Assert.True(saved.IsFavorite);
        Assert.Equal("Work", saved.GroupName);
        Assert.Equal("Teal", saved.CardColor);
        Assert.Empty(fixture.Failures);
    }

    /// <summary>
    ///     Test that applying the Settings window's settings does not wait for the settings file: the
    ///     returned task is pending while the write is held, nothing is adopted yet, and the settings are
    ///     adopted once the write completed.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_SaveHeld_ReturnsPendingAndAdoptsOnceSaved()
    {
        // Arrange: writes held at a gate
        var fixture = CreateFixture("alpha");
        fixture.Saving.Gate.Reset();

        // Act: apply new settings; the write starts and waits at the gate
        var apply = fixture.ViewModel.ApplySettingsAsync(new AppSettings { GitExecutablePath = "new-git" });
        await fixture.Saving.WaitForStartAsync();

        // Assert: pending, nothing adopted
        Assert.False(apply.IsCompleted);
        Assert.Same(fixture.Settings, fixture.ViewModel.Settings);
        Assert.Null(fixture.ViewModel.Settings.GitExecutablePath);

        // Act: the write can complete
        fixture.Saving.Gate.Set();
        await apply;

        // Assert: adopted (the repos kept) and written
        Assert.Equal("new-git", fixture.ViewModel.Settings.GitExecutablePath);
        Assert.Single(fixture.ViewModel.Settings.RecentRepos);
        Assert.Equal("new-git", SettingsStore.Load(fixture.ConfigDirectory).GitExecutablePath);
    }

    /// <summary>
    ///     Test that saving the Settings window's settings keeps the hierarchy of the user's groups: the
    ///     new settings carry no hierarchy of their own, so the live one is written with them and stays in
    ///     memory once they are adopted.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_GroupParents_KeptInMemoryAndWritten()
    {
        // Arrange: Client is a registered group with no repo, and Project is inside it
        var fixture = CreateFixture(
            new AppSettings { GroupParents = new() { ["Client"] = string.Empty, ["Project"] = "Client" } },
            [("alpha", "Project")]);

        // Act
        await fixture.ViewModel.ApplySettingsAsync(new AppSettings { GitExecutablePath = "new-git" });
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert
        var saved = SettingsStore.Load(fixture.ConfigDirectory);
        Assert.Multiple(
            () => Assert.Equal("Client", fixture.ViewModel.Settings.GroupParents["Project"]),
            () => Assert.Equal(string.Empty, fixture.ViewModel.Settings.GroupParents["Client"]),
            () => Assert.Equal("new-git", saved.GitExecutablePath),
            () => Assert.Equal("Client", saved.GroupParents["Project"]),
            () => Assert.Equal(string.Empty, saved.GroupParents["Client"]));
    }

    /// <summary>
    ///     Test that a change made in the window while the Settings window's settings are being saved is
    ///     applied at once, kept when the new settings are adopted, and written together with them.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_ChangeDuringSave_KeptAndWrittenAfterFlush()
    {
        // Arrange: writes held at a gate
        var fixture = CreateFixture("alpha");
        var alpha = fixture.Card("alpha");
        fixture.Saving.Gate.Reset();

        // Act: apply new settings, make a change while their write is held, then let it complete
        var apply = fixture.ViewModel.ApplySettingsAsync(new AppSettings { GitExecutablePath = "new-git" });
        await fixture.Saving.WaitForStartAsync();
        alpha.IsFavorite = true;
        fixture.Saving.Gate.Set();
        await apply;
        await fixture.ViewModel.FlushSettingsAsync();

        // Assert: the change is kept in memory and the file holds both
        Assert.True(alpha.IsFavorite);
        Assert.True(fixture.ViewModel.Settings.RecentRepos.Single().IsFavorite);
        var saved = SettingsStore.Load(fixture.ConfigDirectory);
        Assert.Equal("new-git", saved.GitExecutablePath);
        Assert.True(saved.RecentRepos.Single().IsFavorite);
    }

    /// <summary>
    ///     Test that when the Settings window's settings cannot be saved nothing is adopted - not the
    ///     values, not the theme - and the failure reaches the caller.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_SaveFails_NothingAdoptedAndThrows()
    {
        // Arrange: writes that fail, and a recording theme applier
        var applied = new List<ThemePreference>();
        var fixture = CreateFixture(new AppSettings(), [("alpha", null)], applyTheme: applied.Add);
        fixture.Saving.Fail = true;

        // Act
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.ViewModel.ApplySettingsAsync(new AppSettings { GitExecutablePath = "new-git", Theme = ThemePreference.Dark }));

        // Assert
        Assert.Contains("The disk is full.", ex.Message, StringComparison.Ordinal);
        Assert.Same(fixture.Settings, fixture.ViewModel.Settings);
        Assert.Null(fixture.ViewModel.Settings.GitExecutablePath);
        Assert.Empty(applied);
        Assert.Empty(fixture.Failures);
    }

    /// <summary>
    ///     Test that closing the window writes a change that was still waiting to be written, and that
    ///     the close does it without a blocking call on the closing thread (the write runs on a worker).
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Dispose_OnGuardedThread_WritesPendingChangeWithoutBlockingCall()
    {
        // Arrange: a clock that never fires on its own, so the change waits to be written
        var fixture = CreateFixture(new AppSettings(), [("alpha", null)], new FakeTimeProvider());
        var alpha = fixture.Card("alpha");
        alpha.IsFavorite = true;
        Assert.False(File.Exists(fixture.SettingsPath));

        // Act: close on a thread that refuses blocking calls
        Task closing;
        using (BlockingCallGuard.GuardCurrentThread())
        {
            closing = fixture.ViewModel.CloseAsync();
        }

        // Assert: no blocking call was made here, and the change is in the file once the close ended
        Assert.Empty(BlockingCallGuard.TakeViolations());
        await closing;
        Assert.True(SettingsStore.Load(fixture.ConfigDirectory).RecentRepos.Single().IsFavorite);
    }

    /// <summary>
    ///     Test that a choice made on the release notice (Skip this version) is applied at once and
    ///     written in the background with the time of the check, like every other change made in the
    ///     window.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_UpdateNotice_SkipVersion_IsWrittenToSettingsFile()
    {
        // Arrange: a release build 1.2.3 whose check finds 1.3.0 at once
        var configDirectory = CreateDirectory("config");
        var viewModel = CreateUpdateCheckViewModel(configDirectory);
        viewModel.StartUpdateCheck();
        await viewModel.UpdateNotice.BackgroundCheck;
        Assert.True(viewModel.UpdateNotice.IsVisible);

        // Act: skip the version and let the background write finish
        viewModel.UpdateNotice.SkipVersionCommand.Execute(null);
        var written = await viewModel.FlushSettingsAsync();

        // Assert: applied at once, and in the file with the check's time
        Assert.True(written);
        Assert.False(viewModel.UpdateNotice.IsVisible);
        Assert.Equal("1.3.0", viewModel.Settings.SkippedUpdateVersion);
        var saved = SettingsStore.Load(configDirectory);
        Assert.Equal("1.3.0", saved.SkippedUpdateVersion);
        Assert.Equal(viewModel.Settings.LastUpdateCheck, saved.LastUpdateCheck);
        Assert.NotNull(saved.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that a view model given no release look-up never checks, so nothing is shown or recorded.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_UpdateNotice_NoReleaseLookup_NeverChecks()
    {
        // Arrange: a release build without a look-up
        var viewModel = new MainWindowViewModel(
            new AppSettings(), configDirectory: CreateDirectory("config"), runningVersion: "1.2.3",
            updateCheckDelay: TimeSpan.Zero);
        _viewModels.Add(viewModel);

        // Act: start the check
        viewModel.StartUpdateCheck();
        await viewModel.UpdateNotice.BackgroundCheck;

        // Assert: nothing shown or recorded
        Assert.False(viewModel.UpdateNotice.IsVisible);
        Assert.Null(viewModel.Settings.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that saving the Settings window's settings - which carry no check time of their own -
    ///     keeps the time of a check that ended while the window was open, and applies the switch to the
    ///     notice at once.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettings_KeepsLastUpdateCheckRecordedMeanwhile()
    {
        // Arrange: a check found 1.3.0 and recorded its time
        var configDirectory = CreateDirectory("config");
        var viewModel = CreateUpdateCheckViewModel(configDirectory);
        viewModel.StartUpdateCheck();
        await viewModel.UpdateNotice.BackgroundCheck;
        var lastCheck = viewModel.Settings.LastUpdateCheck;
        Assert.NotNull(lastCheck);

        // Act: the Settings window saves settings with checking turned off
        await viewModel.ApplySettingsAsync(new AppSettings { CheckForUpdates = false });
        await viewModel.FlushSettingsAsync();

        // Assert: the check time is kept in memory and in the file, and the notice is hidden
        Assert.Equal(lastCheck, viewModel.Settings.LastUpdateCheck);
        Assert.False(viewModel.Settings.CheckForUpdates);
        Assert.False(viewModel.UpdateNotice.IsVisible);
        var saved = SettingsStore.Load(configDirectory);
        Assert.Equal(lastCheck, saved.LastUpdateCheck);
        Assert.False(saved.CheckForUpdates);
    }

    /// <summary>
    ///     Test that saving the Settings window's settings after Reset (no skipped version) shows the
    ///     release found earlier in the session again.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettings_SkippedVersionReset_ShowsNoticeAgain()
    {
        // Arrange: a check found 1.3.0, and the user skipped that version
        var viewModel = CreateUpdateCheckViewModel(CreateDirectory("config"));
        viewModel.StartUpdateCheck();
        await viewModel.UpdateNotice.BackgroundCheck;
        viewModel.UpdateNotice.SkipVersionCommand.Execute(null);
        Assert.False(viewModel.UpdateNotice.IsVisible);
        Assert.Equal("1.3.0", viewModel.Settings.SkippedUpdateVersion);

        // Act: the Settings window saves its settings with the choices reset
        await viewModel.ApplySettingsAsync(new AppSettings { SkippedUpdateVersion = null, UpdateRemindAfter = null });
        await viewModel.FlushSettingsAsync();

        // Assert: the notice is shown again, and the skipped version is gone
        Assert.True(viewModel.UpdateNotice.IsVisible);
        Assert.Equal("AgentControl 1.3.0 is available", viewModel.UpdateNotice.Message);
        Assert.Null(viewModel.Settings.SkippedUpdateVersion);
    }

    /// <summary>
    ///     Test that saving the Settings window's settings after Reset (no reminder) shows the release found
    ///     earlier in the session again.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettings_ReminderReset_ShowsNoticeAgain()
    {
        // Arrange: a check found 1.3.0, and the user asked to be reminded in a week
        var viewModel = CreateUpdateCheckViewModel(CreateDirectory("config"));
        viewModel.StartUpdateCheck();
        await viewModel.UpdateNotice.BackgroundCheck;
        viewModel.UpdateNotice.RemindInWeekCommand.Execute(null);
        Assert.False(viewModel.UpdateNotice.IsVisible);
        Assert.NotNull(viewModel.Settings.UpdateRemindAfter);

        // Act: the Settings window saves its settings with the choices reset
        await viewModel.ApplySettingsAsync(new AppSettings { SkippedUpdateVersion = null, UpdateRemindAfter = null });
        await viewModel.FlushSettingsAsync();

        // Assert: the notice is shown again, and the reminder is gone
        Assert.True(viewModel.UpdateNotice.IsVisible);
        Assert.Null(viewModel.Settings.UpdateRemindAfter);
    }

    /// <summary>
    ///     Creates a view model of a release build 1.2.3 whose release check finds 1.3.0 without waiting,
    ///     saving its settings into <paramref name="configDirectory"/>.
    /// </summary>
    /// <param name="configDirectory">The configuration directory.</param>
    /// <returns>The view model, closed when the test class is disposed.</returns>
    private MainWindowViewModel CreateUpdateCheckViewModel(string configDirectory)
    {
        Assert.True(PackageVersion.TryParse("1.3.0", out var version));
        var release = new LatestRelease(version!, new Uri("https://github.com/demaconsulting/AgentControl/releases/tag/1.3.0"));
        var viewModel = new MainWindowViewModel(
            new AppSettings(),
            configDirectory: configDirectory,
            releaseLookup: _ => Task.FromResult(ReleaseLookupResult.FoundRelease(release)),
            runningVersion: "1.2.3",
            updateCheckDelay: TimeSpan.Zero,
            openReleasePage: _ => Task.CompletedTask);
        _viewModels.Add(viewModel);
        return viewModel;
    }

    /// <summary>
    ///     Describes the displayed items as text, to compare the list before and after a change.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <returns>One entry per displayed item: a header's name, or a card's repo name.</returns>
    private static List<string> Describe(MainWindowViewModel viewModel) =>
        [.. viewModel.DisplayedItems.Select(item => item switch
        {
            RepoGroupHeaderViewModel header => $"[{header.Name}]",
            RepoCardViewModel card => card.RepoName,
            _ => throw new InvalidOperationException("Unexpected list item.")
        })];

    /// <summary>
    ///     Creates a fixture over repos with the given names and no group.
    /// </summary>
    /// <param name="names">The repo folder names.</param>
    /// <returns>The fixture.</returns>
    private Fixture CreateFixture(params string[] names) =>
        CreateFixture(new AppSettings(), [.. names.Select(name => (name, default(string)))]);

    /// <summary>
    ///     Creates a fixture over repos in the given groups.
    /// </summary>
    /// <param name="repos">The repo folder names and their groups.</param>
    /// <returns>The fixture.</returns>
    private Fixture CreateFixture(params (string Name, string? Group)[] repos) =>
        CreateFixture(new AppSettings(), repos);

    /// <summary>
    ///     Creates a fixture over repos with the given names and no group, and the given settings.
    /// </summary>
    /// <param name="settings">The settings to start from (without repos).</param>
    /// <param name="names">The repo folder names.</param>
    /// <returns>The fixture.</returns>
    private Fixture CreateFixture(AppSettings settings, params string[] names) =>
        CreateFixture(settings, [.. names.Select(name => (name, default(string)))]);

    /// <summary>
    ///     Creates a fixture.
    /// </summary>
    /// <remarks>
    ///     The view model is created with no synchronization context current, so a failed background
    ///     write is reported on the writing thread before the flush that made it completes.
    /// </remarks>
    /// <param name="settings">The settings to start from; its repo list is replaced.</param>
    /// <param name="repos">The repo folder names and their groups.</param>
    /// <param name="timeProvider">The clock of the view model (and so of its settings writer), or
    ///     <see langword="null"/> for the system clock.</param>
    /// <param name="applyTheme">The theme applier, or <see langword="null"/> for none.</param>
    /// <param name="settingsFlushTimeout">The longest the close waits for the settings, or
    ///     <see langword="null"/> for the application's wait.</param>
    /// <returns>The fixture.</returns>
    private Fixture CreateFixture(
        AppSettings settings,
        (string Name, string? Group)[] repos,
        TimeProvider? timeProvider = null,
        Action<ThemePreference>? applyTheme = null,
        TimeSpan? settingsFlushTimeout = null)
    {
        var configDirectory = CreateDirectory("config");
        settings.RecentRepos =
        [
            .. repos.Select(repo => new RecentRepo { Path = CreateDirectory(repo.Name), GroupName = repo.Group })
        ];
        var starter = new FakeAgentToolProcessStarter();
        var saving = new SaveControl(TestContext.Current.CancellationToken);
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        MainWindowViewModel viewModel;
        try
        {
            viewModel = new MainWindowViewModel(
                settings, configDirectory: configDirectory,
                applyTheme: applyTheme,
                timeProvider: timeProvider,
                // Launch-safe by construction: a fixture never starts a real process
                processStarter: starter, shellDetector: FakeAgentToolProcessStarter.CreateShellDetector(),
                saveSettings: snapshot => saving.Save(snapshot, configDirectory),
                settingsFlushTimeout: settingsFlushTimeout);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        _viewModels.Add(viewModel);
        var failures = new List<string>();
        viewModel.SettingsSaveFailed += (_, message) =>
        {
            lock (failures)
            {
                failures.Add(message);
            }
        };
        return new Fixture(viewModel, settings, configDirectory, failures, starter, saving);
    }

    /// <summary>
    ///     Creates a folder named <paramref name="name"/> under a unique temporary parent that is
    ///     removed when the test class is disposed.
    /// </summary>
    /// <param name="name">The folder name (also the display name of a repo).</param>
    /// <returns>The folder's path.</returns>
    private string CreateDirectory(string name)
    {
        var parent = Path.Combine(Path.GetTempPath(), "agentcontrol_persistence_" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(parent, name);
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main\n");
        _tempPaths.Add(parent);
        return path;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Closed first, so no settings write is still running when the folders go (the close is awaited
        // here: disposing alone no longer waits); a write that fails now has nobody to tell
        foreach (var viewModel in _viewModels)
        {
            viewModel.CloseAsync().GetAwaiter().GetResult();
        }

        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A terminal started by a launch test may still have the folder as its working
                // directory; leaving a temporary folder behind is harmless
            }
        }
    }

    /// <summary>
    ///     The view model under test with what the tests need to observe and to control saving.
    /// </summary>
    /// <param name="ViewModel">The view model.</param>
    /// <param name="Settings">The live settings it was created over.</param>
    /// <param name="ConfigDirectory">The directory its settings are saved to.</param>
    /// <param name="Failures">The messages of <see cref="MainWindowViewModel.SettingsSaveFailed"/>.</param>
    /// <param name="Starter">The process starter every card launches through; it records launches
    ///     and starts nothing.</param>
    /// <param name="Saving">Counts the view model's writes and can hold them or make them fail without
    ///     touching the file.</param>
    private sealed record Fixture(
        MainWindowViewModel ViewModel, AppSettings Settings, string ConfigDirectory, List<string> Failures,
        FakeAgentToolProcessStarter Starter, SaveControl Saving)
    {
        /// <summary>
        ///     Gets the path of the settings file.
        /// </summary>
        public string SettingsPath => Path.Combine(ConfigDirectory, "settings.json");

        /// <summary>
        ///     Finds a repo's card by the repo's folder name.
        /// </summary>
        /// <param name="name">The folder name.</param>
        /// <returns>The card.</returns>
        public RepoCardViewModel Card(string name) => ViewModel.RepoCards.Single(card => card.RepoName == name);
    }

    /// <summary>
    ///     The save seam of a fixture's view model: writes the settings file like the application does,
    ///     counts the writes that succeeded, records every write in order, can hold every write at a
    ///     gate or one write at a <see cref="TaskCompletionSource{TResult}"/> of its own, and can be made
    ///     to fail (leaving the file as it is). Called by the settings writer on a worker thread.
    /// </summary>
    /// <param name="cancellationToken">Ends a held write when the test is canceled, so a broken test
    ///     cannot hang the run.</param>
    private sealed class SaveControl(CancellationToken cancellationToken)
    {
        /// <summary>
        ///     Released once at the start of every write.
        /// </summary>
        private readonly SemaphoreSlim _started = new(0);

        /// <summary>
        ///     The holds of the next writes, in order (see <see cref="HoldNextWrite"/>).
        /// </summary>
        private readonly Queue<TaskCompletionSource<bool>> _holds = new();

        /// <summary>
        ///     Every write's start and end, in order (see <see cref="Log"/>).
        /// </summary>
        private readonly List<WriteEvent> _log = [];

        /// <summary>
        ///     Backing field for <see cref="Fail"/>.
        /// </summary>
        private volatile bool _fail;

        /// <summary>
        ///     Backing field for <see cref="Saves"/>.
        /// </summary>
        private int _saves;

        /// <summary>
        ///     Gets the gate every write waits at; open unless a test closes it.
        /// </summary>
        public ManualResetEventSlim Gate { get; } = new(initialState: true);

        /// <summary>
        ///     Gets or sets whether every write fails.
        /// </summary>
        public bool Fail
        {
            get => _fail;
            set => _fail = value;
        }

        /// <summary>
        ///     Gets how many writes succeeded.
        /// </summary>
        public int Saves => Volatile.Read(ref _saves);

        /// <summary>
        ///     Gets every write's start and end so far, in the order they happened.
        /// </summary>
        public IReadOnlyList<WriteEvent> Log
        {
            get
            {
                lock (_log)
                {
                    return [.. _log];
                }
            }
        }

        /// <summary>
        ///     Waits until one more write has started (counting from the previous wait).
        /// </summary>
        /// <returns>A task that completes when a write started.</returns>
        public Task WaitForStartAsync() => _started.WaitAsync(cancellationToken);

        /// <summary>
        ///     Holds the next write that starts (after those already held) until the test completes the
        ///     returned source: with <see langword="true"/> the write goes ahead, with
        ///     <see langword="false"/> it fails like a full disk would.
        /// </summary>
        /// <returns>The source that releases the write.</returns>
        public TaskCompletionSource<bool> HoldNextWrite()
        {
            var hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_holds)
            {
                _holds.Enqueue(hold);
            }

            return hold;
        }

        /// <summary>
        ///     Writes the settings, or fails like a full disk would.
        /// </summary>
        /// <param name="settings">The settings to write.</param>
        /// <param name="configDirectory">The directory to write them to.</param>
        /// <exception cref="InvalidOperationException">Thrown when <see cref="Fail"/> is set, or when the
        ///     write's hold was released with <see langword="false"/>.</exception>
        public void Save(AppSettings settings, string configDirectory)
        {
            TaskCompletionSource<bool>? hold;
            lock (_holds)
            {
                _holds.TryDequeue(out hold);
            }

            Record(WriteStage.Started, settings);
            _started.Release();
            Gate.Wait(cancellationToken);
            var proceed = hold is null || hold.Task.WaitAsync(cancellationToken).GetAwaiter().GetResult();
            if (Fail || !proceed)
            {
                Record(WriteStage.Failed, settings);
                throw new InvalidOperationException("The disk is full.");
            }

            SettingsStore.Save(settings, configDirectory);
            Interlocked.Increment(ref _saves);
            Record(WriteStage.Written, settings);
        }

        /// <summary>
        ///     Records a write's start or end.
        /// </summary>
        /// <param name="stage">What happened.</param>
        /// <param name="settings">The settings of the write.</param>
        private void Record(WriteStage stage, AppSettings settings)
        {
            lock (_log)
            {
                _log.Add(new WriteEvent(stage, settings));
            }
        }
    }

    /// <summary>
    ///     What happened to a write of the save seam.
    /// </summary>
    private enum WriteStage
    {
        /// <summary>
        ///     The write started.
        /// </summary>
        Started,

        /// <summary>
        ///     The write ended with the settings on disk.
        /// </summary>
        Written,

        /// <summary>
        ///     The write ended without writing anything.
        /// </summary>
        Failed
    }

    /// <summary>
    ///     A write's start or end, as the save seam recorded it.
    /// </summary>
    /// <param name="Stage">What happened.</param>
    /// <param name="Settings">The settings of the write.</param>
    private sealed record WriteEvent(WriteStage Stage, AppSettings Settings);
}
