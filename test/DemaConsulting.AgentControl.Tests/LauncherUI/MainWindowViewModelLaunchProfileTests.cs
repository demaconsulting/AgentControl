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
    ///     Test that a group default cannot be set for a group that does not exist or to a profile that
    ///     does not exist, and that the group's picker lists Inherit, the implicit default and the profiles.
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
                ["Inherit (now: Default (GitHub Copilot CLI))", "Default (GitHub Copilot CLI)", "Review", "Quick fix"],
                viewModel.GetGroupLaunchProfileChoices("Work").Select(choice => choice.Label)));
    }

    /// <summary>
    ///     Test that a group's default moves with the group when it is renamed and is forgotten when the
    ///     group is removed.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupRenamedOrRemoved_DefaultFollowsTheGroup()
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

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var viewModel in _viewModels)
        {
            viewModel.Dispose();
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
    ///     Creates a view model over repos in groups, with the Review and Quick fix profiles.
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
                saveSettings: snapshot => SettingsStore.Save(snapshot, configDirectory));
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
