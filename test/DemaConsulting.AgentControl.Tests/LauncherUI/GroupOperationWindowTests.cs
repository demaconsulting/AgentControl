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

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.RepoConfig;
using DemaConsulting.AgentControl.RepoSync;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using Microsoft.Extensions.Time.Testing;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Headless flow tests of a group header's Refresh and Switch branch in the main window, as the user
///     meets them: the menu item, the skipped and error badges on the cards, the progress strip with its
///     Cancel button, and the summary message box at the end.
/// </summary>
/// <remarks>
///     The view model's own rules (which repos, how each outcome is counted) are verified by the view model
///     and runner tests; these tests check that the window turns a header's menu item into the operation and
///     shows what it reports. Refresh runs over an in-memory package source and plain pinned folders; Switch
///     branch runs the real git against local clones (skipped when git is not installed). Runs in the
///     <c>RealProcess</c> collection because showing cards starts git.
/// </remarks>
[Collection("RealProcess")]
public sealed class GroupOperationWindowTests : IDisposable
{
    /// <summary>
    ///     The folders the tests created, deleted when a test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a group's Refresh, started from the header's menu, skips a repo that is busy with
    ///     another operation and shows a skipped badge with the reason, shows an error badge on a repo whose
    ///     refresh failed, still refreshes the others, and ends with a summary that names both.
    /// </summary>
    [Fact]
    public void MainWindow_GroupRefreshMenuItem_BusyAndFailingRepos_ShowSkippedAndErrorBadgesAndSummary() =>
        HeadlessTestApp.RunAsync(async () =>
        {
            // Arrange: three repos in the group "G": one busy with its own refresh (held at its source read),
            // one whose package cannot be listed at all, and one that is fine
            var feed = new FakePackageSourceProvider("Feed", ("broken-agents", "1.0.0"), ("contoso-agents", "1.0.0"));
            var source = new FailingPackageProvider(feed, "broken-agents");
            var (viewModel, window) = CreateWindow(
                [source], null, ("busy", "contoso-agents"), ("broken", "broken-agents"), ("fine", "contoso-agents"));

            try
            {
                await viewModel.WhenRepoStateSettledAsync();
                Dispatcher.UIThread.RunJobs();
                var busy = viewModel.RepoCards.Single(card => card.RepoName == "busy");
                var held = new TaskCompletionSource();
                feed.ListVersionsGate = held.Task;
                var readsBefore = feed.ListVersionsCalls;
                var ownRefresh = busy.RefreshAsync(TestContext.Current.CancellationToken);
                await feed.WaitForListVersionsCallsAsync(readsBefore + 1).WaitAsync(TestContext.Current.CancellationToken);
                feed.ListVersionsGate = null;
                feed.Publish("contoso-agents", "1.1.0");

                // Act: Refresh in the group header's menu
                ClickGroupMenuItem(window, "GroupRefreshMenuItem");
                await WaitUntilAsync(() => window.OwnedWindows.OfType<MessageBoxWindow>().Any());

                // Assert: the summary names the repo that was skipped and the one that failed
                var message = window.OwnedWindows.OfType<MessageBoxWindow>().Single();
                var text = message.FindControl<TextBlock>("MessageText")!.Text!;
                Assert.StartsWith("Refreshed 1, skipped 1, failed 1.", text, StringComparison.Ordinal);
                Assert.Contains("busy: Busy with another operation.", text, StringComparison.Ordinal);
                Assert.Contains("broken: Refresh failed:", text, StringComparison.Ordinal);

                // Assert: each card shows its own outcome, and the fine repo was refreshed
                Assert.Equal("Busy with another operation.", busy.SkipReason);
                Assert.True(viewModel.RepoCards.Single(card => card.RepoName == "fine").IsUpgradeAvailable);
                Assert.Equal(1, window.GetVisualDescendantsOf<Border>("SkippedBadge").Count(badge => badge.IsEffectivelyVisible));
                Assert.Equal(1, window.GetVisualDescendantsOf<Border>("ErrorBadge").Count(badge => badge.IsEffectivelyVisible));
                Assert.False(window.FindControl<Border>("GlobalProgressStrip")!.IsVisible);

                // Cleanup: let the held refresh of the busy card end
                message.Close();
                held.SetResult();
                await ownRefresh;
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    ///     Test that while a group's Refresh runs the progress strip shows it with a Cancel button, that
    ///     pressing Cancel gives up every repo whose read has not started, and that the summary then says
    ///     every repo was canceled, with no error badge and no source read.
    /// </summary>
    [Fact]
    public void MainWindow_GlobalProgressCancel_WhileGroupRefreshRuns_CancelsEveryRepoAndShowsSummary() =>
        HeadlessTestApp.RunAsync(async () =>
        {
            // Arrange: three repos in the group "G"; once the cards were read, the repo reads are held
            var feed = new FakePackageSourceProvider("Feed", ("contoso-agents", "1.0.0"));
            var gate = new GatedBackgroundWorkRunner();
            gate.Release();
            var (viewModel, window) = CreateWindow(
                [feed], gate, ("one", "contoso-agents"), ("two", "contoso-agents"), ("three", "contoso-agents"));

            try
            {
                await WaitUntilAsync(() => viewModel.WhenRepoStateSettledAsync().IsCompleted);
                gate.Close();
                var readsBefore = feed.ListVersionsCalls;

                // Act: Refresh in the group header's menu; the strip shows it with a Cancel button
                ClickGroupMenuItem(window, "GroupRefreshMenuItem");
                await WaitUntilAsync(() => viewModel.GlobalProgress.IsActive && viewModel.GlobalProgress.CanCancel);

                // Assert: the strip shows the operation and offers Cancel
                Assert.True(window.FindControl<Border>("GlobalProgressStrip")!.IsVisible);
                Assert.True(window.FindControl<Button>("GlobalProgressCancelButton")!.IsEffectivelyVisible);
                Assert.StartsWith("Refreshing 3 repositories...", viewModel.GlobalProgress.Text, StringComparison.Ordinal);

                // Act: Cancel in the strip, then let the held reads go
                DialogWindowTests.Click(window, "GlobalProgressCancelButton");
                gate.Release();
                await WaitUntilAsync(() => window.OwnedWindows.OfType<MessageBoxWindow>().Any());

                // Assert: every repo is reported canceled, nothing failed or was read, and the strip is gone
                var message = window.OwnedWindows.OfType<MessageBoxWindow>().Single();
                Assert.StartsWith(
                    "Refreshed 0, skipped 0, failed 0, canceled 3.",
                    message.FindControl<TextBlock>("MessageText")!.Text,
                    StringComparison.Ordinal);
                Assert.Equal(readsBefore, feed.ListVersionsCalls);
                Assert.Equal(0, window.GetVisualDescendantsOf<Border>("ErrorBadge").Count(badge => badge.IsEffectivelyVisible));
                Assert.False(window.FindControl<Border>("GlobalProgressStrip")!.IsVisible);
                message.Close();
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    ///     Test that a group's Switch branch, chosen from the header's menu, opens the group branch dialog,
    ///     asks before switching to a branch only some repos have, then switches those repos and marks the
    ///     ones it left alone with a skipped badge and its reason, and ends with a summary naming them.
    /// </summary>
    [Fact]
    public void MainWindow_GroupSwitchBranchMenuItem_BranchOnlySomeReposHave_SwitchesThemShowsSkipBadgesAndSummary() =>
        HeadlessTestApp.RunAsync(async () =>
        {
            // Arrange: real clones of a remote with main and feature: one made before feature existed, one that
            // knows it, and one that knows it but has an untracked file
            using var fixture = GitRepositoryFixture.CreateOrSkip();
            fixture.Commit(new Dictionary<string, string> { ["first.txt"] = "first" }, "First");
            fixture.Git(fixture.WorkPath, "push", "-q", fixture.RemotePath, "main");
            fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");
            var early = Clone(fixture, "early");
            fixture.Git(fixture.WorkPath, "switch", "-q", "-c", "feature");
            fixture.Commit(new Dictionary<string, string> { ["feature.txt"] = "feature" }, "Feature");
            fixture.Git(fixture.WorkPath, "push", "-q", fixture.RemotePath, "feature");
            fixture.Git(fixture.WorkPath, "switch", "-q", "main");
            var knows = Clone(fixture, "knows");
            var dirty = Clone(fixture, "dirty");
            await File.WriteAllTextAsync(Path.Combine(dirty, "scratch.txt"), "scratch", TestContext.Current.CancellationToken);
            var viewModel = new MainWindowViewModel(
                new AppSettings
                {
                    CheckForUpdates = false,
                    RecentRepos =
                    [
                        new RecentRepo { Path = early, GroupName = "G" },
                        new RecentRepo { Path = knows, GroupName = "G" },
                        new RecentRepo { Path = dirty, GroupName = "G" }
                    ]
                },
                configDirectory: CreateTempDirectory());
            var window = new MainWindow { DataContext = viewModel, Width = 900, Height = 700 };
            window.Show();

            try
            {
                await viewModel.WhenRepoStateSettledAsync();
                Dispatcher.UIThread.RunJobs();

                // Act: Switch branch... in the group header's menu opens the dialog; choose feature and Switch
                ClickGroupMenuItem(window, "GroupSwitchBranchMenuItem");
                await WaitUntilAsync(() => window.OwnedWindows.OfType<GroupSwitchBranchWindow>().Any());
                var dialog = window.OwnedWindows.OfType<GroupSwitchBranchWindow>().Single();
                var dialogViewModel = Assert.IsType<GroupSwitchBranchViewModel>(dialog.DataContext);
                await WaitUntilAsync(() => !dialogViewModel.IsLoading);
                dialog.FindControl<ListBox>("GroupSwitchBranchList")!.SelectedItem =
                    dialogViewModel.Items.Single(item => item.Name == "feature");
                Dispatcher.UIThread.RunJobs();
                DialogWindowTests.Click(dialog, "GroupSwitchBranchAcceptButton");

                // Assert: a branch only some repos have is asked about, naming who is left out
                await WaitUntilAsync(() => dialog.OwnedWindows.OfType<ConfirmationWindow>().Any());
                var question = dialog.OwnedWindows.OfType<ConfirmationWindow>().Single();
                Assert.StartsWith(
                    "Switch 1 repository to 'feature' and skip 2?",
                    question.FindControl<TextBlock>("ConfirmationMessageText")!.Text,
                    StringComparison.Ordinal);

                // Act: confirm; the dialog closes and the switch runs on the cards
                DialogWindowTests.Click(question, "ConfirmationYesButton");
                await WaitUntilAsync(() => window.OwnedWindows.OfType<MessageBoxWindow>().Any());

                // Assert: the summary names the repos left where they were and why
                var message = window.OwnedWindows.OfType<MessageBoxWindow>().Single();
                var text = message.FindControl<TextBlock>("MessageText")!.Text!;
                Assert.Contains("Switched 1 to 'feature'", text, StringComparison.Ordinal);
                Assert.Contains("early: No branch 'feature' in this repository.", text, StringComparison.Ordinal);
                Assert.Contains("dirty: Uncommitted changes.", text, StringComparison.Ordinal);

                // Assert: git has the one repo on the branch and the others where they were, and the cards show a
                // skipped badge (not an error) for each repo left alone
                Assert.Equal("feature", Head(fixture, knows));
                Assert.Equal("main", Head(fixture, early));
                Assert.Equal("main", Head(fixture, dirty));
                Assert.Equal(2, window.GetVisualDescendantsOf<Border>("SkippedBadge").Count(badge => badge.IsEffectivelyVisible));
                Assert.Equal(0, window.GetVisualDescendantsOf<Border>("ErrorBadge").Count(badge => badge.IsEffectivelyVisible));
                Assert.False(window.FindControl<Border>("GlobalProgressStrip")!.IsVisible);
                message.Close();
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    ///     Deletes the folders the tests created.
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
                // A git started by a card's background read may still hold the folder; harmless
            }
        }
    }

    /// <summary>
    ///     Clones the fixture's remote into a folder of the given name, on <c>main</c>.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="name">The clone's folder name.</param>
    /// <returns>The clone's path.</returns>
    private static string Clone(GitRepositoryFixture fixture, string name)
    {
        var clone = Path.Combine(fixture.Root, name);
        fixture.Git(fixture.Root, "clone", "-q", "-b", "main", fixture.RemotePath, clone);
        return clone;
    }

    /// <summary>
    ///     Gets the branch a clone is on.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="path">The clone's path.</param>
    /// <returns>The branch name.</returns>
    private static string Head(GitRepositoryFixture fixture, string path) =>
        fixture.Git(path, "rev-parse", "--abbrev-ref", "HEAD").Trim();

    /// <summary>
    ///     Creates a main window over pinned repos in the group "G" whose package source is served by the
    ///     given providers, shown, so the cards are read as in the application.
    /// </summary>
    /// <param name="providers">The providers that serve the sources, one source per provider.</param>
    /// <param name="backgroundWork">Runs the cards' background work, or <see langword="null"/> for the
    ///     thread pool.</param>
    /// <param name="repos">Each repo's folder name and pinned package.</param>
    /// <returns>The view model and its window.</returns>
    private (MainWindowViewModel ViewModel, MainWindow Window) CreateWindow(
        IPackageSourceProvider[] providers,
        IBackgroundWorkRunner? backgroundWork,
        params (string Name, string Package)[] repos)
    {
        var paths = repos.Select(repo => CreatePinnedRepo(repo.Name, repo.Package)).ToList();
        var settings = new AppSettings
        {
            CheckForUpdates = false,
            HasUserRepoOrder = true,
            Sources =
            [
                .. providers.Select(provider => new PackageSourceDefinition
                {
                    Alias = provider.Alias, Type = PackageSourceType.Zip, Location = "unused"
                })
            ],
            RecentRepos = [.. paths.Select(path => new RecentRepo { Path = path, GroupName = "G" })]
        };
        var viewModel = new MainWindowViewModel(
            settings,
            configDirectory: CreateTempDirectory(),
            timeProvider: new FakeTimeProvider(),
            registryFactory: _ => new PackageSourceRegistry(
                settings.Sources, definition => providers.Single(provider => provider.Alias == definition.Alias)),
            backgroundWork: backgroundWork);
        var window = new MainWindow { DataContext = viewModel, Width = 900, Height = 700 };
        window.Show();
        return (viewModel, window);
    }

    /// <summary>
    ///     Creates a folder with the given name under a unique parent, pinned to version 1.0.0 of a package.
    /// </summary>
    /// <param name="name">The folder name (also the card's name).</param>
    /// <param name="package">The pinned package.</param>
    /// <returns>The folder's path.</returns>
    private string CreatePinnedRepo(string name, string package)
    {
        var path = Path.Combine(CreateTempDirectory(), name);
        Directory.CreateDirectory(path);
        HeadlessTestApp.RunOffUiThread(() => RepoPinStore.Save(path, new RepoPin { PackageName = package, Version = "1.0.0" }));
        return path;
    }

    /// <summary>
    ///     Creates a unique temporary folder deleted when the test ends.
    /// </summary>
    /// <returns>The folder's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlGroupOperation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <summary>
    ///     Chooses an item of the group header's menu the way a user does: opens the menu from its button,
    ///     raises <see cref="MenuItem.ClickEvent"/> on the item and closes the menu.
    /// </summary>
    /// <param name="window">The main window, showing one group header.</param>
    /// <param name="name">The menu item's XAML name.</param>
    private static void ClickGroupMenuItem(MainWindow window, string name)
    {
        var button = window.GetVisualDescendantsOf<Button>("GroupHeaderMenuButton").Single(candidate => candidate.IsVisible);
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        menu.ShowAt(button);
        Dispatcher.UIThread.RunJobs();
        try
        {
            menu.Items.OfType<MenuItem>().Single(item => item.Name == name)
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally
        {
            menu.Hide();
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    ///     Runs the UI thread's jobs until the condition holds (or about thirty seconds passed), then asserts it.
    /// </summary>
    /// <param name="condition">The condition to wait for.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 1200 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }

    /// <summary>
    ///     A source that serves what another provider serves, except that listing one package fails with
    ///     an exception no source read is expected to throw, so a card's refresh fails as a whole.
    /// </summary>
    /// <param name="inner">The provider that serves everything else.</param>
    /// <param name="brokenPackageId">The package whose listing fails.</param>
    private sealed class FailingPackageProvider(FakePackageSourceProvider inner, string brokenPackageId) : IPackageSourceProvider
    {
        /// <inheritdoc />
        public string Alias => inner.Alias;

        /// <inheritdoc />
        public Task<IReadOnlyList<string>> ListPackageIdsAsync(CancellationToken cancellationToken) =>
            inner.ListPackageIdsAsync(cancellationToken);

        /// <inheritdoc />
        public Task<IReadOnlyList<DiscoveredPackage>> ListVersionsAsync(string packageId, CancellationToken cancellationToken) =>
            string.Equals(packageId, brokenPackageId, StringComparison.Ordinal)
                ? throw new NotSupportedException($"Listing '{packageId}' is not supported.")
                : inner.ListVersionsAsync(packageId, cancellationToken);

        /// <inheritdoc />
        public Task<IPackageContentReader> AcquireAsync(DiscoveredPackage package, CancellationToken cancellationToken) =>
            inner.AcquireAsync(package, cancellationToken);
    }
}
