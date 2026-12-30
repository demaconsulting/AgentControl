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
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests of how the main window's view model keeps the launch profile defaults of groups and repos:
///     a group's choice is saved and followed by its cards, it moves with a rename and goes with the
///     group, and a Settings save keeps the defaults while forgetting a profile it removed.
/// </summary>
/// <remarks>
///     The view model writes the real settings file in a temporary folder; a test that reads the file
///     first waits for <see cref="MainWindowViewModel.FlushSettingsAsync"/>. Created with no
///     synchronization context current (like the other view model tests), and in the <c>RealProcess</c>
///     collection because every card's background repo-state read spawns real git subprocesses.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelLaunchProfileTests : IDisposable
{
    /// <summary>
    ///     The temporary folders created by the test.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     The view models created by the test, closed when it ends.
    /// </summary>
    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     Whether the settings writes of the view models fail (as a full or read-only disk would).
    /// </summary>
    private volatile bool _failSaves;

    /// <summary>
    ///     How many settings writes the view models have made.
    /// </summary>
    private int _saveCount;

    /// <summary>
    ///     Test that choosing a group's default launch profile is saved, makes the group's cards name the
    ///     profile in their Launch tooltip, and that choosing Inherit takes it away again.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SetGroupLaunchProfile_SavedAndFollowedByCards()
    {
        // Arrange: a repo in Work and a Review profile
        var (viewModel, configDirectory) = CreateViewModel(("alpha", "Work"));
        var card = viewModel.RepoCards.Single();
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        var set = viewModel.SetGroupLaunchProfile("work", "review");
        await viewModel.FlushSettingsAsync();

        // Assert
        Assert.True(set);
        Assert.Multiple(
            () => Assert.Equal("review", viewModel.Settings.FindGroupLaunchProfile("Work")),
            () => Assert.Equal("review", SettingsStore.Load(configDirectory).FindGroupLaunchProfile("Work")),
            () => Assert.Contains("Review", card.LaunchTooltip, StringComparison.Ordinal),
            () => Assert.Contains("from the group Work", card.LaunchTooltip, StringComparison.Ordinal),
            () => Assert.Equal("Launch Claude", card.LaunchButtonText),
            () => Assert.Contains(nameof(RepoCardViewModel.LaunchTooltip), changed));

        // Act: Inherit again
        Assert.True(viewModel.SetGroupLaunchProfile("Work", null));

        // Assert
        Assert.Null(viewModel.Settings.FindGroupLaunchProfile("Work"));
        Assert.Equal("Launch Copilot", card.LaunchButtonText);
    }

    /// <summary>
    ///     Test that choosing the choice a group already has changes nothing: no settings write is scheduled
    ///     and no card is told anything changed, whether the choice is a profile or Inherit.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SetGroupLaunchProfile_UnchangedChoice_NothingSaved()
    {
        // Arrange: Work chose Review and the choice is saved; a second group has no choice
        var (viewModel, _) = CreateViewModel(("alpha", "Work"), ("beta", "Other"));
        Assert.True(viewModel.SetGroupLaunchProfile("Work", "review"));
        await viewModel.FlushSettingsAsync();
        var savesBefore = Volatile.Read(ref _saveCount);
        var changed = new List<string?>();
        foreach (var card in viewModel.RepoCards)
        {
            card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        }

        // Act: the same profile in another letter case, and Inherit for the group that has no choice
        var again = viewModel.SetGroupLaunchProfile("work", "REVIEW");
        var inheritAgain = viewModel.SetGroupLaunchProfile("Other", null);
        await viewModel.FlushSettingsAsync();

        // Assert
        Assert.Multiple(
            () => Assert.True(again),
            () => Assert.True(inheritAgain),
            () => Assert.Equal(savesBefore, Volatile.Read(ref _saveCount)),
            () => Assert.Empty(changed),
            () => Assert.Equal("review", viewModel.Settings.FindGroupLaunchProfile("Work")));
    }

    /// <summary>
    ///     Test that the group header's Default launch profile tooltip says that only the group whose menu
    ///     was opened changes when it is one of several selected groups, and says nothing of the kind
    ///     otherwise.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(3, true)]
    public void MainWindowViewModel_GetGroupLaunchProfileTooltip_SelectionSize_SaysOnlyThisGroupChanges(
        int selectionSize, bool expectedNote)
    {
        // Act
        var tooltip = MainWindowViewModel.GetGroupLaunchProfileTooltip(selectionSize);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(expectedNote, tooltip.Contains("Only this group changes", StringComparison.Ordinal)),
            () => Assert.Equal(expectedNote, tooltip.Contains("the other 2 selected groups", StringComparison.Ordinal)),
            () => Assert.Contains("launch profile this group", tooltip, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group default cannot be set for a group that does not exist or to a profile that
    ///     does not exist, and that the group's picker lists Inherit and then only the real profiles (no
    ///     implicit default).
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SetGroupLaunchProfile_UnknownGroupOrProfile_Refused()
    {
        // Arrange
        var (viewModel, _) = CreateViewModel(("alpha", "Work"));

        // Act / Assert
        Assert.Multiple(
            () => Assert.False(viewModel.SetGroupLaunchProfile("Nowhere", "review")),
            () => Assert.False(viewModel.SetGroupLaunchProfile("Work", "removed")),
            () => Assert.Empty(viewModel.Settings.GroupLaunchProfiles),
            () => Assert.Equal(
                ["Inherit (now: Quick fix)", "Review", "Quick fix"],
                viewModel.GetGroupLaunchProfileChoices("Work").Select(choice => choice.Label)));
    }

    /// <summary>
    ///     Test that the group's Default launch profile choices list Inherit first, naming the profile the
    ///     group gets from the group it is inside (or from Settings), and then only the real profiles, the
    ///     group's own choice marked current.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GetGroupLaunchProfileChoices_GroupInsideGroupWithDefault_InheritNamesTheOuterProfile()
    {
        // Arrange: Inner inside Outer, and Outer chose Review
        var (viewModel, _) = CreateViewModel(("alpha", "Inner"), ("beta", "Outer"));
        Assert.True(viewModel.SetGroupLaunchProfile("Outer", "review"));
        Assert.True(viewModel.MoveGroupInto("Inner", "Outer"));

        // Act
        var inherited = viewModel.GetGroupLaunchProfileChoices("Inner");
        Assert.True(viewModel.SetGroupLaunchProfile("Inner", "quick"));
        var chosen = viewModel.GetGroupLaunchProfileChoices("Inner");

        // Assert: Inherit names what Inner gets from Outer; the profiles follow; the current one is marked
        Assert.Multiple(
            () => Assert.Equal(["Inherit (now: Review)", "Review", "Quick fix"], inherited.Select(choice => choice.Label)),
            () => Assert.True(inherited[0].IsCurrent),
            () => Assert.Equal(["Inherit (now: Review)", "Review", "Quick fix"], chosen.Select(choice => choice.Label)),
            () => Assert.False(chosen[0].IsCurrent),
            () => Assert.Equal("quick", chosen.Single(choice => choice.IsCurrent).ProfileId));
    }

    /// <summary>
    ///     Test that a group's default moves with the group when it is renamed and is forgotten when the
    ///     group is removed.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_RenameAndRemoveGroup_GroupWithDefault_DefaultFollowsTheGroup()
    {
        // Arrange
        var (viewModel, _) = CreateViewModel(("alpha", "Work"));
        Assert.True(viewModel.SetGroupLaunchProfile("Work", "review"));

        // Act: rename
        Assert.True(viewModel.RenameGroup("Work", "Office"));

        // Assert
        Assert.Equal("review", viewModel.Settings.FindGroupLaunchProfile("Office"));
        Assert.Null(viewModel.Settings.FindGroupLaunchProfile("Work"));

        // Act: remove (the repo stays, ungrouped)
        Assert.True(viewModel.RemoveGroup("Office"));

        // Assert
        Assert.Empty(viewModel.Settings.GroupLaunchProfiles);
    }

    /// <summary>
    ///     Test that saving the Settings window's settings keeps the group and repo defaults (the window
    ///     does not carry them) and forgets every default of a profile the save removed.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_KeepsDefaultsAndForgetsRemovedProfile()
    {
        // Arrange: Work chose Review, alpha chose Quick fix
        var (viewModel, configDirectory) = CreateViewModel(("alpha", "Work"), ("beta", "Work"));
        Assert.True(viewModel.SetGroupLaunchProfile("Work", "review"));
        var alpha = viewModel.RepoCards.Single(card => card.RepoName == "alpha");
        Assert.True(alpha.SetLaunchProfile("quick"));

        // Act: a save that keeps Review and removes Quick fix
        await viewModel.ApplySettingsAsync(new AppSettings
        {
            CheckForUpdates = false,
            LaunchProfiles = [Review()]
        });
        await viewModel.FlushSettingsAsync();

        // Assert
        var saved = SettingsStore.Load(configDirectory);
        Assert.Multiple(
            () => Assert.Equal("review", viewModel.Settings.FindGroupLaunchProfile("Work")),
            () => Assert.Null(alpha.LaunchProfileId),
            () => Assert.Contains("Review", alpha.LaunchTooltip, StringComparison.Ordinal),
            () => Assert.Equal("review", saved.FindGroupLaunchProfile("Work")),
            () => Assert.All(saved.RecentRepos, repo => Assert.Null(repo.LaunchProfileId)));
    }

    /// <summary>
    ///     Test that adopting saved Settings tells every card its Launch label and tooltip may have changed
    ///     when the save changed the profiles or the default, at once and not only when the card's own
    ///     refresh ends.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_DefaultChanged_CardsAreToldAtOnce()
    {
        // Arrange: two repos launching with the Settings default Quick fix
        var (viewModel, _) = CreateViewModel(("alpha", "Work"), ("beta", null));
        await viewModel.PendingRefresh;
        var refreshBefore = viewModel.PendingRefresh;
        var adoptedNotices = new List<(string Card, string? Property)>();
        foreach (var card in viewModel.RepoCards)
        {
            card.PropertyChanged += (_, e) =>
            {
                // Told while the save is adopted: the refresh it starts has not been assigned yet
                if (ReferenceEquals(viewModel.PendingRefresh, refreshBefore))
                {
                    lock (adoptedNotices)
                    {
                        adoptedNotices.Add((card.RepoName, e.PropertyName));
                    }
                }
            };
        }

        // Act: a save that makes Review the default
        await viewModel.ApplySettingsAsync(new AppSettings
        {
            CheckForUpdates = false,
            LaunchProfiles = [Review(), new LaunchProfile { Id = "quick", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli }],
            DefaultLaunchProfileId = "review"
        });

        // Assert
        (string Card, string? Property)[] notices;
        lock (adoptedNotices)
        {
            notices = [.. adoptedNotices];
        }

        Assert.Multiple(
            () => Assert.Contains(("alpha", nameof(RepoCardViewModel.LaunchTooltip)), notices),
            () => Assert.Contains(("alpha", nameof(RepoCardViewModel.LaunchButtonText)), notices),
            () => Assert.Contains(("beta", nameof(RepoCardViewModel.LaunchTooltip)), notices),
            () => Assert.Contains(("beta", nameof(RepoCardViewModel.LaunchButtonText)), notices),
            () => Assert.All(viewModel.RepoCards, card => Assert.Equal("Launch Claude", card.LaunchButtonText)));
    }

    /// <summary>
    ///     Test that moving a group into a group that chose a default launch profile makes the moved group's
    ///     cards name that profile at once (label, tooltip and change notification), and moving it back to
    ///     the top level takes it away again.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_MoveGroupInto_GroupWithDefault_CardsFollowTheInheritedProfile()
    {
        // Arrange: alpha in Inner, beta in Outer, and Outer chose Review
        var (viewModel, _) = CreateViewModel(("alpha", "Inner"), ("beta", "Outer"));
        Assert.True(viewModel.SetGroupLaunchProfile("Outer", "review"));
        var alpha = viewModel.RepoCards.Single(card => card.RepoName == "alpha");
        Assert.Equal("Launch Copilot", alpha.LaunchButtonText);
        var changed = new List<string?>();
        alpha.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act: Inner into Outer
        Assert.True(viewModel.MoveGroupInto("Inner", "Outer"));

        // Assert
        Assert.Multiple(
            () => Assert.Equal("Launch Claude", alpha.LaunchButtonText),
            () => Assert.Contains("from the group Outer", alpha.LaunchTooltip, StringComparison.Ordinal),
            () => Assert.Contains(nameof(RepoCardViewModel.LaunchButtonText), changed),
            () => Assert.Contains(nameof(RepoCardViewModel.LaunchTooltip), changed));

        // Act: back to the top level
        changed.Clear();
        Assert.True(viewModel.MoveGroupInto("Inner", null));

        // Assert
        Assert.Equal("Launch Copilot", alpha.LaunchButtonText);
        Assert.Contains(nameof(RepoCardViewModel.LaunchButtonText), changed);
    }

    /// <summary>
    ///     Test that wrapping a group in a new group refreshes its cards' Launch label, which the new group
    ///     (with no default of its own) passes on from the group around it.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_MoveGroupIntoNewGroup_CardsAreToldTheLaunchProfileMayHaveChanged()
    {
        // Arrange
        var (viewModel, _) = CreateViewModel(("alpha", "Inner"));
        var alpha = viewModel.RepoCards.Single();
        var changed = new List<string?>();
        alpha.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        Assert.True(viewModel.MoveGroupIntoNewGroup("Inner", "Wrapper"));

        // Assert
        Assert.Contains(nameof(RepoCardViewModel.LaunchButtonText), changed);
        Assert.Contains(nameof(RepoCardViewModel.LaunchTooltip), changed);
    }

    /// <summary>
    ///     Test that a Settings save that fails leaves every repo's default launch profile as it was, even
    ///     when the save removed the profile the repo chose.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_ApplySettingsAsync_SaveFails_RepoDefaultsUntouched()
    {
        // Arrange: alpha chose Quick fix; the next writes fail
        var (viewModel, _) = CreateViewModel(("alpha", "Work"));
        var alpha = viewModel.RepoCards.Single();
        Assert.True(alpha.SetLaunchProfile("quick"));
        await viewModel.FlushSettingsAsync();
        _failSaves = true;

        // Act: a save that removes Quick fix
        await Assert.ThrowsAnyAsync<Exception>(() => viewModel.ApplySettingsAsync(new AppSettings
        {
            CheckForUpdates = false,
            LaunchProfiles = [Review()]
        }));

        // Assert
        Assert.Multiple(
            () => Assert.Equal("quick", alpha.LaunchProfileId),
            () => Assert.Equal("quick", viewModel.Settings.RecentRepos.Single().LaunchProfileId),
            () => Assert.Equal(2, viewModel.Settings.LaunchProfiles.Count));
        _failSaves = false;
    }

    /// <summary>
    ///     Test that building what a Settings save writes repairs the candidate's repo defaults without
    ///     touching the settings the repos were taken from.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_WithOrganizingFrom_RemovedProfile_OrganizingLeftUntouched()
    {
        // Arrange: the repo chose Quick fix, which the new settings no longer have
        var organizing = new AppSettings
        {
            RecentRepos = [new RecentRepo { Path = "C:\\repos\\alpha", LaunchProfileId = "quick" }]
        };
        var updated = new AppSettings { LaunchProfiles = [Review()] };

        // Act
        var candidate = MainWindowViewModel.WithOrganizingFrom(updated, organizing);

        // Assert
        Assert.Multiple(
            () => Assert.Null(candidate.RecentRepos.Single().LaunchProfileId),
            () => Assert.Equal("quick", organizing.RecentRepos.Single().LaunchProfileId),
            () => Assert.NotSame(organizing.RecentRepos.Single(), candidate.RecentRepos.Single()));
    }

    /// <inheritdoc />
    public void Dispose()
    {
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
                // A git started by the background check may still hold the folder; harmless
            }
        }
    }

    /// <summary>
    ///     Creates the Review profile of the tests (Claude Code with an agent).
    /// </summary>
    /// <returns>A new instance.</returns>
    private static LaunchProfile Review() =>
        new() { Id = "review", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" };

    /// <summary>
    ///     Creates a view model over repos in groups, with the Review and Quick fix profiles, Quick fix (GitHub
    ///     Copilot CLI) the global default.
    /// </summary>
    /// <param name="repos">The repo folder names and their groups.</param>
    /// <returns>The view model and the folder its settings are written to.</returns>
    private (MainWindowViewModel ViewModel, string ConfigDirectory) CreateViewModel(params (string Name, string? Group)[] repos)
    {
        var configDirectory = CreateDirectory("config");
        var settings = new AppSettings
        {
            CheckForUpdates = false,
            LaunchProfiles =
            [
                Review(),
                new LaunchProfile { Id = "quick", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli, Arguments = "--model m" }
            ],
            DefaultLaunchProfileId = "quick",
            RecentRepos = [.. repos.Select(repo => new RecentRepo { Path = CreateDirectory(repo.Name), GroupName = repo.Group })]
        };

        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var viewModel = new MainWindowViewModel(
                settings, configDirectory: configDirectory,
                processStarter: new FakeAgentToolProcessStarter(),
                shellDetector: FakeAgentToolProcessStarter.CreateShellDetector(),
                saveSettings: snapshot =>
                {
                    if (_failSaves)
                    {
                        throw new IOException("The disk is full.");
                    }

                    SettingsStore.Save(snapshot, configDirectory);
                    Interlocked.Increment(ref _saveCount);
                });
            _viewModels.Add(viewModel);
            return (viewModel, configDirectory);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    ///     Creates a folder with a minimal <c>.git</c> under a unique temporary parent.
    /// </summary>
    /// <param name="name">The folder name (also a repo's display name).</param>
    /// <returns>The folder's path.</returns>
    private string CreateDirectory(string name)
    {
        var parent = Path.Combine(Path.GetTempPath(), "agentcontrol_launch_profiles_" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(parent, name);
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main\n");
        _tempPaths.Add(parent);
        return path;
    }
}
