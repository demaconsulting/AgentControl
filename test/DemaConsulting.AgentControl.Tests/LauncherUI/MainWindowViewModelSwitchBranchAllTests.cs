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
using DemaConsulting.AgentControl.RepoConfig;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for a group's "Switch branch" of <see cref="MainWindowViewModel"/>: the dialog's view
///     model over the group's repos, which repos a group switches (subgroups included), how each outcome
///     shows on its card, the progress and Cancel in the global strip, the summary, and the one reading of
///     the package sources after the switch.
/// </summary>
/// <remarks>
///     The repos are real clones of a local bare remote (real git, skipped when git is not installed).
///     The remote has <c>main</c> and <c>feature</c>; a clone made before <c>feature</c> was pushed does not
///     know it. Where a test needs to catch the switches while they wait, the cards' background work goes
///     through a <see cref="GatedBackgroundWorkRunner"/>; nothing waits on a timer.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelSwitchBranchAllTests : IDisposable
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
    ///     Test that the dialog's view model reads every repo of the group and of its subgroups - and of
    ///     every group given - and none of another group, through the cards.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_CreateGroupSwitchBranchViewModel_ReadsEveryRepoOfTheGroupsAndSubgroups()
    {
        // Arrange: a in Work, b in Work's subgroup, c elsewhere
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMainAndFeature(fixture);
        var a = Clone(fixture, "a");
        var b = Clone(fixture, "b");
        var c = Clone(fixture, "c");
        var viewModel = await CreateViewModelAsync(
            new Dictionary<string, string>(RepoGroupName.Comparer) { ["Sub"] = "Work" },
            gate: null,
            feed: null,
            (a, "Work"),
            (b, "Sub"),
            (c, "Other"));

        // Act
        var work = viewModel.CreateGroupSwitchBranchViewModel(["Work"]);
        await work.LoadAsync(TestContext.Current.CancellationToken);
        var both = viewModel.CreateGroupSwitchBranchViewModel(["Work", "Other"]);

        // Assert
        Assert.Equal("Switch branch - Work", work.Title);
        Assert.Equal(2, work.TotalCount);
        Assert.Equal(2, work.LoadedCount);
        Assert.Equal(["feature", "main"], work.Items.Select(item => item.Name));
        Assert.Equal(["in all 2", "in all 2"], work.Items.Select(item => item.CoverageText));
        Assert.Equal("all on it", work.Items[1].OnBranchText);
        Assert.Equal("Switch branch - 2 groups", both.Title);
        Assert.Equal(3, both.TotalCount);
    }

    /// <summary>
    ///     Test that a group switches its own repos and those of the groups inside it, and leaves the repos
    ///     of other groups alone; a switch where every repo ends on the branch raises no summary.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_Group_SwitchesSubgroupsAndNothingElse()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMainAndFeature(fixture);
        var a = Clone(fixture, "a");
        var b = Clone(fixture, "b");
        var c = Clone(fixture, "c");
        var viewModel = await CreateViewModelAsync(
            new Dictionary<string, string>(RepoGroupName.Comparer) { ["Sub"] = "Work" },
            gate: null,
            feed: null,
            (a, "Work"),
            (b, "Sub"),
            (c, "Other"));
        var summaries = new List<SwitchBranchAllSummary>();
        viewModel.SwitchBranchAllCompleted += (_, summary) => summaries.Add(summary);

        // Act: Work and its subgroup given together
        var summary = await viewModel.SwitchBranchAllAsync(["Work", "Sub"], "feature", TestContext.Current.CancellationToken);

        // Assert: both repos switched once; the other group's repo is untouched
        Assert.Equal(2, summary.Switched);
        Assert.Equal(2, summary.Total);
        Assert.Equal("feature", Head(fixture, a));
        Assert.Equal("feature", Head(fixture, b));
        Assert.Equal("main", Head(fixture, c));
        Assert.Equal("feature", Card(viewModel, "a").CurrentBranch);
        Assert.Equal("Switched 2 to 'feature', already on 0, skipped 0, failed 0.", summary.ToText());
        Assert.Empty(summaries);
    }

    /// <summary>
    ///     Test that the summary text gives the branch and every count, lists at most ten repos that were
    ///     not switched with their reasons, and names the canceled ones only when there are some.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_SwitchBranchAll_SummaryText_ListsCountsAndAtMostTenProblems()
    {
        // Arrange
        var problems = Enumerable.Range(1, 12)
            .Select(i => new SwitchBranchAllProblem($"repo{i}", SwitchBranchAllCardKind.Skipped, "Uncommitted changes."))
            .ToList();
        var summary = new SwitchBranchAllSummary("feature", 3, 5, 12, 0, 0, problems);
        var canceled = new SwitchBranchAllSummary("feature", 0, 0, 0, 0, 2, []);

        // Act
        var text = summary.ToText();

        // Assert
        Assert.StartsWith("Switched 3 to 'feature', already on 5, skipped 12, failed 0.", text, StringComparison.Ordinal);
        Assert.Contains("- repo10: Uncommitted changes.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("repo11", text, StringComparison.Ordinal);
        Assert.EndsWith("... and 2 more.", text, StringComparison.Ordinal);
        Assert.Equal(20, summary.Total);
        Assert.True(summary.HasProblems);
        Assert.Equal("Switched 0 to 'feature', already on 0, skipped 0, failed 0, canceled 2.", canceled.ToText());
    }

    /// <summary>
    ///     Test that in a group of mixed repos the safe ones are switched - to a local branch or with
    ///     tracking from the remote - a repo on the branch is left as it is, and a repo without the branch
    ///     or with uncommitted changes is skipped with the reason on its skipped badge, changing nothing;
    ///     the summary is raised once and names them.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_MixedRepos_SwitchesSafeOnesAndSkipsOthersWithReasons()
    {
        // Arrange: a clone made before feature existed, then clones that know it
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMain(fixture);
        var early = Clone(fixture, "early");
        PublishFeature(fixture);
        var remote = Clone(fixture, "remote");
        var local = Clone(fixture, "local");
        var onIt = Clone(fixture, "on-it");
        var dirty = Clone(fixture, "dirty");
        fixture.Git(local, "branch", "feature", "origin/feature");
        fixture.Git(onIt, "switch", "-q", "feature");
        await File.WriteAllTextAsync(Path.Combine(dirty, "scratch.txt"), "scratch", TestContext.Current.CancellationToken);
        var viewModel = await CreateViewModelAsync(
            parents: null, gate: null, feed: null, (early, "G"), (remote, "G"), (local, "G"), (onIt, "G"), (dirty, "G"));
        var summaries = new List<SwitchBranchAllSummary>();
        viewModel.SwitchBranchAllCompleted += (_, summary) => summaries.Add(summary);

        // Act
        var summary = await viewModel.SwitchBranchAllAsync(["G"], "feature", TestContext.Current.CancellationToken);

        // Assert: the counts and the summary
        Assert.Equal((2, 1, 2, 0, 0), (summary.Switched, summary.AlreadyOn, summary.Skipped, summary.Failed, summary.Canceled));
        Assert.Same(summary, Assert.Single(summaries));
        Assert.Contains("early: No branch 'feature' in this repository.", summary.ToText(), StringComparison.Ordinal);
        Assert.Contains("dirty: Uncommitted changes.", summary.ToText(), StringComparison.Ordinal);

        // Assert: the repos that were safe to switch are on the branch, the others are where they were
        Assert.Equal("feature", Head(fixture, remote));
        Assert.Equal("feature", Head(fixture, local));
        Assert.Equal("feature", Head(fixture, onIt));
        Assert.Equal("main", Head(fixture, early));
        Assert.Equal("main", Head(fixture, dirty));
        Assert.True(File.Exists(Path.Combine(dirty, "scratch.txt")));

        // Assert: each card shows its own outcome, a skip never as an error
        Assert.Equal("No branch 'feature' in this repository.", Card(viewModel, "early").SkipReason);
        Assert.Equal("Uncommitted changes.", Card(viewModel, "dirty").SkipReason);
        Assert.Equal("Already on 'feature'.", Card(viewModel, "on-it").StatusMessage);
        Assert.All(viewModel.RepoCards, card =>
        {
            Assert.False(card.ShowErrorBadge);
            Assert.False(card.ShowBusyBadge);
            Assert.Equal(card.RepoName is "early" or "dirty", card.ShowSkippedBadge);
        });
    }

    /// <summary>
    ///     Test that a card that is busy with another operation is skipped with that as the reason, and
    ///     starts no git.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_BusyCard_IsSkippedWithReason()
    {
        // Arrange: the only card's refresh is held, so the card is busy
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMainAndFeature(fixture);
        var busy = Clone(fixture, "busy");
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(parents: null, gate, feed: null, (busy, "G"));
        var card = Card(viewModel, "busy");
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        var calls = gate.Calls;

        // Act
        var summary = await viewModel.SwitchBranchAllAsync(["G"], "feature", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, summary.Skipped);
        Assert.Equal("Busy with another operation.", card.SkipReason);
        Assert.Equal(calls, gate.Calls);
        Assert.Equal("main", Head(fixture, busy));

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that a switch where every repo ends on the branch - switched, or on it already - raises no
    ///     summary: its result shows on the cards alone.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_EveryRepoSwitched_RaisesNoSummary()
    {
        // Arrange: one repo to switch, one on the branch already
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMainAndFeature(fixture);
        var a = Clone(fixture, "a");
        var b = Clone(fixture, "b");
        fixture.Git(b, "switch", "-q", "feature");
        var viewModel = await CreateViewModelAsync(parents: null, gate: null, feed: null, (a, "G"), (b, "G"));
        var raised = false;
        viewModel.SwitchBranchAllCompleted += (_, _) => raised = true;

        // Act
        var summary = await viewModel.SwitchBranchAllAsync(["G"], "feature", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal((1, 1), (summary.Switched, summary.AlreadyOn));
        Assert.False(summary.HasProblems);
        Assert.False(raised);
        Assert.All(viewModel.RepoCards, card => Assert.Equal("feature", card.CurrentBranch));
    }

    /// <summary>
    ///     Test that the strip shows the switch's progress with a Cancel button, that no more than two
    ///     switches are handed over at once, and that Cancel gives up every switch whose git has not
    ///     started, changing no repo and showing no error.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_Cancel_GivesUpSwitchesThatHaveNotStarted()
    {
        // Arrange: four clones; the switches are held at the gate
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMainAndFeature(fixture);
        var paths = Enumerable.Range(1, 4).Select(i => Clone(fixture, $"r{i}")).ToList();
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(parents: null, gate, feed: null, [.. paths.Select(path => (path, (string?)"G"))]);
        gate.Close();
        var callsBefore = gate.Calls;

        // Act: start, and wait until the first switch reaches the gate
        var switching = viewModel.SwitchBranchAllAsync(["G"], "feature", TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Assert: the strip shows the progress and offers Cancel
        var strip = viewModel.GlobalProgress;
        Assert.True(strip.IsActive);
        Assert.True(strip.CanCancel);
        Assert.StartsWith("Switching 4 repositories...", strip.Text, StringComparison.Ordinal);

        // Act: Cancel in the strip, then let the held switches run
        strip.CancelCommand.Execute(null);
        var handedOver = gate.Calls - callsBefore;
        gate.Release();
        var summary = await switching;

        // Assert: nothing was switched and nothing failed
        Assert.InRange(handedOver, 1, 2);
        Assert.True(gate.MaxInFlight <= 2);
        Assert.Equal(0, summary.Switched);
        Assert.Equal(4, summary.Canceled);
        Assert.All(paths, path => Assert.Equal("main", Head(fixture, path)));
        Assert.All(viewModel.RepoCards, card =>
        {
            Assert.Equal("Switch canceled.", card.StatusMessage);
            Assert.False(card.ShowBusyBadge);
            Assert.False(card.ShowErrorBadge);
        });
        Assert.False(strip.IsActive);
    }

    /// <summary>
    ///     Test that closing the window while a group's switch runs gives up the switches that have not
    ///     started, and that no summary is shown for a window that is gone.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_Dispose_CancelsAndRaisesNoSummary()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMainAndFeature(fixture);
        var paths = Enumerable.Range(1, 3).Select(i => Clone(fixture, $"r{i}")).ToList();
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(parents: null, gate, feed: null, [.. paths.Select(path => (path, (string?)"G"))]);
        var raised = false;
        viewModel.SwitchBranchAllCompleted += (_, _) => raised = true;
        gate.Close();
        var switching = viewModel.SwitchBranchAllAsync(["G"], "feature", TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Act
        viewModel.Dispose();
        gate.Release();
        var summary = await switching;

        // Assert
        Assert.Equal(3, summary.Total);
        Assert.Equal(0, summary.Switched);
        Assert.False(raised);
    }

    /// <summary>
    ///     Test that after a group's switch to a branch whose pin names a package, every card shows the new
    ///     pin and the version published since the last check, while the package source is read once for
    ///     the whole switch rather than once per repo.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SwitchBranchAll_SeveralCardsSamePackage_ReadsTheSourceOnce()
    {
        // Arrange: feature pins contoso-agents 1.0.0; the source has 1.1.0 by now
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        PublishMain(fixture);
        PublishFeature(fixture, pinScratch: CreateTempDirectory());
        var paths = Enumerable.Range(1, 3).Select(i => Clone(fixture, $"r{i}")).ToList();
        var feed = new FakePackageSourceProvider("Feed", ("contoso-agents", "1.0.0"));
        var viewModel = await CreateViewModelAsync(parents: null, gate: null, feed, [.. paths.Select(path => (path, (string?)"G"))]);
        feed.Publish("contoso-agents", "1.1.0");
        var readsBefore = feed.ListVersionsCalls;

        // Act
        var summary = await viewModel.SwitchBranchAllAsync(["G"], "feature", TestContext.Current.CancellationToken);

        // Assert: one read for the whole switch, and every card follows the pin and offers the upgrade
        Assert.Equal(3, summary.Switched);
        Assert.Equal(1, feed.ListVersionsCalls - readsBefore);
        Assert.All(viewModel.RepoCards, card =>
        {
            Assert.Equal("contoso-agents", card.PinnedPackageName);
            Assert.Equal("1.0.0", card.PinnedPackageVersion);
            Assert.True(card.IsUpgradeAvailable);
            Assert.Equal("1.1.0", card.LatestAvailableVersion);
        });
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
    ///     Reads the branch a clone is on, from git.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="path">The clone.</param>
    /// <returns>The branch name.</returns>
    private static string Head(GitRepositoryFixture fixture, string path) =>
        fixture.Git(path, "rev-parse", "--abbrev-ref", "HEAD").Trim();

    /// <summary>
    ///     Commits the first file on <c>main</c> in the fixture's working repository and pushes it, making
    ///     <c>main</c> the remote's default branch.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    private static void PublishMain(GitRepositoryFixture fixture)
    {
        fixture.Commit(new Dictionary<string, string> { ["first.txt"] = "first" }, "First");
        fixture.Push();
        fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");
    }

    /// <summary>
    ///     Creates the <c>feature</c> branch in the fixture's working repository with one more file (and,
    ///     when asked, a pin of <c>contoso-agents</c> 1.0.0), pushes it, and goes back to <c>main</c>.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="pinScratch">A scratch folder to write the pin file in, or <see langword="null"/> for a
    ///     branch without a pin.</param>
    private static void PublishFeature(GitRepositoryFixture fixture, string? pinScratch = null)
    {
        var files = new Dictionary<string, string> { ["feature.txt"] = "feature" };
        if (pinScratch is not null)
        {
            RepoPinStore.Save(pinScratch, new RepoPin { PackageName = "contoso-agents", Version = "1.0.0" });
            files[".agentcontrol.json"] = File.ReadAllText(Path.Combine(pinScratch, ".agentcontrol.json"));
        }

        fixture.Git(fixture.WorkPath, "switch", "-q", "-c", "feature");
        fixture.Commit(files, "Feature");
        fixture.Git(fixture.WorkPath, "push", "-q", fixture.RemotePath, "feature");
        fixture.Git(fixture.WorkPath, "switch", "-q", "main");
    }

    /// <summary>
    ///     Publishes <c>main</c> and <c>feature</c> (see <see cref="PublishMain"/> and
    ///     <see cref="PublishFeature"/>).
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    private static void PublishMainAndFeature(GitRepositoryFixture fixture)
    {
        PublishMain(fixture);
        PublishFeature(fixture);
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
    ///     Creates a unique temporary directory removed when the test ends.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_switch_all_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <summary>
    ///     Creates a view model over the given repos and waits for the cards' repo state.
    /// </summary>
    /// <param name="parents">The stored group hierarchy (child to parent), or <see langword="null"/>.</param>
    /// <param name="gate">Runs the cards' background work, or <see langword="null"/> for the thread pool;
    ///     open while the view model is created.</param>
    /// <param name="feed">The one package source, or <see langword="null"/> for none.</param>
    /// <param name="repos">The repos' paths and groups.</param>
    /// <returns>The view model.</returns>
    private async Task<MainWindowViewModel> CreateViewModelAsync(
        Dictionary<string, string>? parents,
        GatedBackgroundWorkRunner? gate,
        FakePackageSourceProvider? feed,
        params (string Path, string? Group)[] repos)
    {
        var settings = new AppSettings
        {
            HasUserRepoOrder = true,
            Sources = feed is null
                ? []
                : [new PackageSourceDefinition { Alias = feed.Alias, Type = PackageSourceType.Zip, Location = "unused" }],
            RecentRepos = [.. repos.Select(repo => new RecentRepo { Path = repo.Path, GroupName = repo.Group })],
            GroupParents = new Dictionary<string, string>(parents ?? new Dictionary<string, string>(), RepoGroupName.Comparer)
        };
        settings.RepairGroupSettings();
        var viewModel = new MainWindowViewModel(
            settings,
            configDirectory: CreateTempDirectory(),
            registryFactory: feed is null ? null : _ => new PackageSourceRegistry(settings.Sources, _ => feed),
            backgroundWork: gate);
        _viewModels.Add(viewModel);
        await Task.Run(viewModel.WhenRepoStateSettledAsync);
        return viewModel;
    }
}
