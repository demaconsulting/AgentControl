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
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for "Pull all" of <see cref="MainWindowViewModel"/>: which repos a group pulls
///     (subgroups included), how each outcome shows on its card, that one repo's failure does not stop
///     the others, the progress and Cancel in the global strip, and the summary.
/// </summary>
/// <remarks>
///     The repos are real clones of a local bare remote (real git, skipped when git is not installed).
///     Where a test needs to catch the pulls while they wait or run, the cards' background work goes
///     through a <see cref="GatedBackgroundWorkRunner"/>, so the state is observed at a point the test
///     controls; nothing waits on a timer.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelPullAllTests : IDisposable
{
    /// <summary>
    ///     The view models the test created, disposed when the test ends.
    /// </summary>
    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     The folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a group pulls its own repos and those of the groups inside it, and leaves the repos
    ///     of other groups alone; a group given twice (also as the subgroup) pulls each repo once, and the
    ///     summary is raised once.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelPullAll_Group_PullsSubgroupsAndNothingElse()
    {
        // Arrange: three clones behind their remote: one in Work, one in Work's subgroup, one elsewhere
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var a = Clone(fixture, "a");
        var b = Clone(fixture, "b");
        var c = Clone(fixture, "c");
        PushNewCommit(fixture, "second.txt");
        var viewModel = await CreateViewModelAsync(
            new Dictionary<string, string>(RepoGroupName.Comparer) { ["Sub"] = "Work" },
            gate: null,
            (a, "Work"),
            (b, "Sub"),
            (c, "Other"));
        var summaries = new List<PullAllSummary>();
        viewModel.PullAllCompleted += (_, summary) => summaries.Add(summary);

        // Act: Work and its subgroup together
        var summary = await viewModel.PullAllAsync(["Work", "Sub"], TestContext.Current.CancellationToken);

        // Assert: both repos pulled once; the other group's repo is untouched
        Assert.Equal(2, summary.Pulled);
        Assert.Equal(2, summary.Total);
        Assert.True(File.Exists(Path.Combine(a, "second.txt")));
        Assert.True(File.Exists(Path.Combine(b, "second.txt")));
        Assert.False(File.Exists(Path.Combine(c, "second.txt")));
        Assert.Same(summary, Assert.Single(summaries));
        Assert.Equal("Pulled 2, up to date 0, skipped 0, failed 0.", summary.ToText());
        Assert.All(viewModel.RepoCards.Where(card => card.RepoName is "a" or "b"), card =>
        {
            Assert.False(card.ShowBusyBadge);
            Assert.False(card.ShowErrorBadge);
            Assert.False(card.ShowSkippedBadge);
        });
    }

    /// <summary>
    ///     Test that every reason a repo is left alone is shown as a skipped badge with that reason, not as
    ///     an error, that nothing is changed in those repos, and that an up-to-date repo is counted as such.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelPullAll_SkipReasons_ShowSkippedBadgeWithReasonAndChangeNothing()
    {
        // Arrange: a repo for each reason, and one that is level with its remote
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var dirty = Clone(fixture, "dirty");
        var noUpstream = Clone(fixture, "no-upstream");
        var detached = Clone(fixture, "detached");
        var diverged = Clone(fixture, "diverged");
        var level = Clone(fixture, "level");
        var behind = Clone(fixture, "behind");
        PushNewCommit(fixture, "second.txt");
        await File.WriteAllTextAsync(Path.Combine(dirty, "scratch.txt"), "scratch", TestContext.Current.CancellationToken);
        fixture.Git(noUpstream, "switch", "-q", "-c", "local-only");
        fixture.Git(detached, "switch", "-q", "--detach");
        fixture.Git(diverged, "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "-q", "--allow-empty", "-m", "Local");
        fixture.Git(level, "pull", "-q");
        var divergedHead = fixture.Git(diverged, "rev-parse", "HEAD").Trim();
        var viewModel = await CreateViewModelAsync(
            parents: null, gate: null, (dirty, "G"), (noUpstream, "G"), (detached, "G"), (diverged, "G"), (level, "G"), (behind, "G"));

        // Act
        var summary = await viewModel.PullAllAsync(["G"], TestContext.Current.CancellationToken);

        // Assert: the counts
        Assert.Equal(4, summary.Skipped);
        Assert.Equal(1, summary.UpToDate);
        Assert.Equal(0, summary.Failed);

        // Assert: each skipped card has its reason on a skipped badge and no error badge
        Assert.Equal("Uncommitted changes.", Card(viewModel, "dirty").SkipReason);
        Assert.Equal("No upstream branch.", Card(viewModel, "no-upstream").SkipReason);
        Assert.Equal("Detached HEAD.", Card(viewModel, "detached").SkipReason);
        Assert.StartsWith("Not a fast-forward", Card(viewModel, "diverged").SkipReason, StringComparison.Ordinal);
        Assert.All(
            viewModel.RepoCards.Where(card => card.SkipReason is not null),
            card =>
            {
                Assert.True(card.ShowSkippedBadge);
                Assert.False(card.ShowErrorBadge);
                Assert.False(card.LastActionFailed);
            });
        Assert.False(Card(viewModel, "level").ShowSkippedBadge);
        Assert.Equal("Already up to date.", Card(viewModel, "level").StatusMessage);

        // Assert: nothing was changed in the skipped repos, and the repo that could be pulled was
        Assert.True(File.Exists(Path.Combine(dirty, "scratch.txt")));
        Assert.False(File.Exists(Path.Combine(dirty, "second.txt")));
        Assert.Equal(divergedHead, fixture.Git(diverged, "rev-parse", "HEAD").Trim());
        Assert.Equal(1, summary.Pulled);
        Assert.True(File.Exists(Path.Combine(behind, "second.txt")));
        Assert.Contains("dirty: Uncommitted changes.", summary.ToText(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a repo whose remote cannot be reached fails with an error badge holding git's message,
    ///     and that the other repos of the group are still pulled.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelPullAll_OneRepoFails_OthersStillPull()
    {
        // Arrange: two clones behind their remote; the first one's remote is gone
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var broken = Clone(fixture, "broken");
        var healthy = Clone(fixture, "healthy");
        PushNewCommit(fixture, "second.txt");
        fixture.Git(broken, "remote", "set-url", "origin", Path.Combine(fixture.Root, "no-such-remote"));
        var viewModel = await CreateViewModelAsync(parents: null, gate: null, (broken, "G"), (healthy, "G"));

        // Act
        var summary = await viewModel.PullAllAsync(["G"], TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Pulled);
        var card = Card(viewModel, "broken");
        Assert.True(card.ShowErrorBadge);
        Assert.False(card.ShowSkippedBadge);
        Assert.StartsWith("Pull failed:", card.ErrorDetail, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(healthy, "second.txt")));
        Assert.Contains("broken: Pull failed:", summary.ToText(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a card that is busy with another operation is skipped with that as the reason, and
    ///     starts nothing.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelPullAll_BusyCard_IsSkippedWithReason()
    {
        // Arrange: the only card's refresh is held, so the card is busy
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var busy = Clone(fixture, "busy");
        PushNewCommit(fixture, "second.txt");
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(parents: null, gate, (busy, "G"));
        var card = Card(viewModel, "busy");
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        var calls = gate.Calls;

        // Act
        var summary = await viewModel.PullAllAsync(["G"], TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, summary.Skipped);
        Assert.Equal("Busy with another operation.", card.SkipReason);
        Assert.Equal(calls, gate.Calls);
        Assert.False(File.Exists(Path.Combine(busy, "second.txt")));

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that no more than two pulls run at once, that the strip shows the progress with a Cancel
    ///     button, and that Cancel gives up every pull whose git has not started (those that wait in the queue and
    ///     those handed over but not yet running), changing no repo.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelPullAll_Cancel_GivesUpEveryPullThatHasNotStartedGit()
    {
        // Arrange: four clones behind their remote; the pulls are held at the gate
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var paths = Enumerable.Range(1, 4).Select(i => Clone(fixture, $"r{i}")).ToList();
        PushNewCommit(fixture, "second.txt");
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(parents: null, gate, [.. paths.Select(path => (path, (string?)"G"))]);
        gate.Close();
        var callsBefore = gate.Calls;

        // Act: start, and wait until the first pull reaches the gate
        var pull = viewModel.PullAllAsync(["G"], TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Assert: the strip shows the progress and offers Cancel
        var strip = viewModel.GlobalProgress;
        Assert.True(strip.IsActive);
        Assert.True(strip.CanCancel);
        Assert.StartsWith("Pulling 4 repositories...", strip.Text, StringComparison.Ordinal);

        // Act: Cancel in the strip, then let the held pulls run
        strip.CancelCommand.Execute(null);
        var handedOver = gate.Calls - callsBefore;
        gate.Release();
        var summary = await pull;

        // Assert: no more than two were handed to the background; none of them had started git, so every
        // pull was given up and no repo changed
        Assert.InRange(handedOver, 1, 2);
        Assert.True(gate.MaxInFlight <= 2);
        Assert.Equal(0, summary.Pulled);
        Assert.Equal(4, summary.Canceled);
        Assert.DoesNotContain(paths, path => File.Exists(Path.Combine(path, "second.txt")));
        Assert.All(viewModel.RepoCards, card =>
        {
            Assert.Equal("Pull canceled.", card.StatusMessage);
            Assert.False(card.ShowBusyBadge);
            Assert.False(card.ShowErrorBadge);
        });        Assert.False(strip.IsActive);
    }

    /// <summary>
    ///     Test that closing the window while a "Pull all" runs gives up the pulls that have not started,
    ///     and that no summary is shown for a window that is gone.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelPullAll_Dispose_CancelsPullAndRaisesNoSummary()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var paths = Enumerable.Range(1, 3).Select(i => Clone(fixture, $"r{i}")).ToList();
        PushNewCommit(fixture, "second.txt");
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(parents: null, gate, [.. paths.Select(path => (path, (string?)"G"))]);
        var raised = false;
        viewModel.PullAllCompleted += (_, _) => raised = true;
        gate.Close();
        var pull = viewModel.PullAllAsync(["G"], TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Act
        viewModel.Dispose();
        gate.Release();
        var summary = await pull;

        // Assert
        Assert.Equal(3, summary.Total);
        Assert.Equal(0, summary.Pulled);
        Assert.False(raised);
    }

    /// <summary>
    ///     Test that the summary text lists at most ten skipped or failed repos with their reasons.
    /// </summary>
    [Fact]
    public void MainWindowViewModelPullAll_SummaryText_ListsAtMostTenProblems()
    {
        // Arrange
        var problems = Enumerable.Range(1, 12)
            .Select(i => new PullAllProblem($"repo{i}", PullAllCardKind.Skipped, "No upstream branch."))
            .ToList();
        var summary = new PullAllSummary(3, 5, 12, 0, 0, problems);

        // Act
        var text = summary.ToText();

        // Assert
        Assert.StartsWith("Pulled 3, up to date 5, skipped 12, failed 0.", text, StringComparison.Ordinal);
        Assert.Contains("- repo10: No upstream branch.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("repo11", text, StringComparison.Ordinal);
        Assert.EndsWith("... and 2 more.", text, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var viewModel in _viewModels)
        {
            viewModel.Dispose();
        }

        foreach (var path in _tempPaths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
            }
            catch (IOException)
            {
                // Something the operating system still holds; the temp folder is cleaned up eventually
            }
        }
    }

    /// <summary>
    ///     Finds a card by its repo's folder name.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="name">The folder name.</param>
    /// <returns>The card.</returns>
    private static RepoCardViewModel Card(MainWindowViewModel viewModel, string name) =>
        viewModel.RepoCards.Single(card => card.RepoName == name);

    /// <summary>
    ///     Clones the fixture's remote into a folder of the given name. The first call also commits and
    ///     pushes the first file, so the remote has a <c>main</c>.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="name">The clone's folder name.</param>
    /// <returns>The clone's path.</returns>
    private static string Clone(GitRepositoryFixture fixture, string name)
    {
        if (!Directory.Exists(fixture.RemotePath) || fixture.Git(fixture.RemotePath, "branch", "--list", "main").Trim().Length == 0)
        {
            fixture.Commit(new Dictionary<string, string> { ["first.txt"] = "first" }, "First");
            fixture.Push();
            fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");
        }

        var clone = Path.Combine(fixture.Root, name);
        fixture.Git(fixture.Root, "clone", "-q", fixture.RemotePath, clone);
        return clone;
    }

    /// <summary>
    ///     Commits a new file in the fixture's working repository and pushes it to the remote.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="fileName">The new file's name.</param>
    private static void PushNewCommit(GitRepositoryFixture fixture, string fileName)
    {
        fixture.Commit(new Dictionary<string, string> { [fileName] = fileName }, "Add " + fileName);
        fixture.Push();
    }

    /// <summary>
    ///     Creates a view model over the given repos and waits for the cards' repo state.
    /// </summary>
    /// <param name="parents">The stored group hierarchy (child to parent), or <see langword="null"/>.</param>
    /// <param name="gate">Runs the cards' background work, or <see langword="null"/> for the thread pool;
    ///     open while the view model is created.</param>
    /// <param name="repos">The repos' paths and groups.</param>
    /// <returns>The view model.</returns>
    private async Task<MainWindowViewModel> CreateViewModelAsync(
        Dictionary<string, string>? parents, GatedBackgroundWorkRunner? gate, params (string Path, string? Group)[] repos)
    {
        var configDirectory = Path.Combine(Path.GetTempPath(), "agentcontrol_pullall_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(configDirectory);
        _tempPaths.Add(configDirectory);
        var settings = new AppSettings
        {
            HasUserRepoOrder = true,
            RecentRepos = [.. repos.Select(repo => new RecentRepo { Path = repo.Path, GroupName = repo.Group })],
            GroupParents = new Dictionary<string, string>(parents ?? new Dictionary<string, string>(), RepoGroupName.Comparer)
        };
        settings.RepairGroupSettings();
        var viewModel = new MainWindowViewModel(settings, configDirectory: configDirectory, backgroundWork: gate);
        _viewModels.Add(viewModel);
        await Task.Run(viewModel.WhenRepoStateSettledAsync);
        return viewModel;
    }
}
