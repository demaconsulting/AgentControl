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

using Avalonia.Threading;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.GitIntegration;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.RepoConfig;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests of the section headers' status summaries kept by <see cref="MainWindowViewModel"/>: which
///     repos each header summarizes (the ones its count counts), what counts as an upgrade available,
///     committed agent files or a problem, and how the summaries follow the repos' state and the list.
/// </summary>
/// <remarks>
///     Most tests build the view model without a UI synchronization context (xUnit sets none), so a
///     recompute runs at once on the thread that changed a card, and the headers are current as soon as
///     the cards' state has settled. The coalescing test builds the view model on the headless Avalonia UI
///     thread instead, to show that changes made off the UI thread are applied there in one batch. Runs in
///     the <c>RealProcess</c> collection because each card's background repo-state read may start git.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelGroupStatusSummaryTests : IDisposable
{
    /// <summary>
    ///     The package every pinned repo of these tests is pinned to (at <c>1.0.0</c> unless the repo
    ///     says otherwise).
    /// </summary>
    private const string PackageName = "contoso-agents";

    /// <summary>
    ///     The view model's only package source, <c>Feed</c>, which offers versions <c>1.0.0</c> and
    ///     <c>1.1.0</c> of <see cref="PackageName"/>; a test can make its listing fail.
    /// </summary>
    private readonly FakePackageSourceProvider _feed =
        new("Feed", (PackageName, "1.0.0"), (PackageName, "1.1.0"));

    /// <summary>
    ///     The git stubs a test created, deleted when the test ends.
    /// </summary>
    private readonly List<GitStub> _gitStubs = [];

    /// <summary>
    ///     The folders to delete after a test.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     The view models a test created through <see cref="CreateViewModel"/>, closed when the test ends.
    /// </summary>
    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     The real git repositories a test created, deleted when the test ends.
    /// </summary>
    private readonly List<GitRepositoryFixture> _fixtures = [];

    /// <summary>
    ///     Test that each header summarizes exactly the repos its count counts: a group its own repos and
    ///     those of the groups inside it, favorites only under Favorites, and repos in no group under
    ///     Ungrouped; each condition is counted on its own.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_CountsTheReposTheHeaderCounts()
    {
        // Arrange: Work inside Clients; upgradable and missing repos spread over the sections, and a
        // missing favorite that belongs to Work
        var viewModel = CreateViewModel(
            [
                new Repo("work-upgradable", "Work", Pinned: true),
                new Repo("work-missing", "Work", Missing: true),
                new Repo("clients-upgradable", "Clients", Pinned: true),
                new Repo("favorite-missing", "Work", Favorite: true, Missing: true),
                new Repo("loose-missing", null, Missing: true)
            ],
            parents: new Dictionary<string, string> { ["Work"] = "Clients" });

        // Act: the background upgrade check the window starts at launch
        await viewModel.BeginUpgradeRefresh();

        // Assert: the summaries agree with the counts next to them
        var favorites = Header(viewModel, RepoGroupName.FavoritesName);
        var clients = Header(viewModel, "Clients");
        var work = Header(viewModel, "Work");
        var ungrouped = Header(viewModel, RepoGroupName.UngroupedName);
        Assert.Multiple(
            () => Assert.Equal((1, 0, 0, 1), Summary(favorites)),
            () => Assert.Equal((3, 2, 0, 1), Summary(clients)),
            () => Assert.Equal((2, 1, 0, 1), Summary(work)),
            () => Assert.Equal((1, 0, 0, 1), Summary(ungrouped)));
    }

    /// <summary>
    ///     Test that a repo in a collapsed group is checked for upgrades like any other, and that the
    ///     group's header counts the upgrade the background check found although the repo is not listed.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_CollapsedGroup_CountsUpgradeFoundByBackgroundCheck()
    {
        // Arrange: a pinned repo with a newer version published, in the collapsed group Work
        var viewModel = CreateViewModel([new Repo("pinned", "Work", Pinned: true)], collapsed: ["Work"]);
        var card = Assert.Single(viewModel.RepoCards);

        // Act: the background upgrade check the window starts at launch
        await viewModel.BeginUpgradeRefresh();

        // Assert: the card is hidden, but it was checked and its header counts the upgrade
        var work = Header(viewModel, "Work");
        Assert.Multiple(
            () => Assert.True(work.IsCollapsed),
            () => Assert.DoesNotContain(card, viewModel.DisplayedRepoCards),
            () => Assert.True(card.IsUpgradeAvailable),
            () => Assert.Equal(1, work.UpgradeAvailableCount),
            () => Assert.Equal("1 repo has an upgrade available", work.UpgradeSummaryText),
            () => Assert.Equal("Work, 1 repo, collapsed, 1 repo has an upgrade available", work.AccessibleName));
    }

    /// <summary>
    ///     Test that a repo with agent files committed to source control is counted by its group's header.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_CommittedAgentFiles_AreCounted()
    {
        // Arrange: a real repository with a committed agent file, and a plain folder, both in Work
        var fixture = GitRepositoryFixture.CreateOrSkip();
        _fixtures.Add(fixture);
        fixture.Commit(new Dictionary<string, string> { [".github/agents/a.md"] = "# A\n" }, "Initial commit");

        // Act: the cards' state is read at construction
        var viewModel = CreateViewModel([new Repo("repo", "Work", Path: fixture.WorkPath), new Repo("plain", "Work")]);

        // Assert
        var work = Header(viewModel, "Work");
        Assert.Multiple(
            () => Assert.Equal(1, work.CommittedAgentFilesCount),
            () => Assert.True(work.HasCommittedAgentFiles),
            () => Assert.Equal("1 repo has committed agent files", work.CommittedAgentFilesSummaryText));
    }

    /// <summary>
    ///     Test that while a filter is active a header summarizes only the matches it counts, and all its
    ///     repos again once the filter is cleared.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_Filter_CountsMatchesOnly()
    {
        // Arrange: two missing repos and a present one in Work
        var viewModel = CreateViewModel(
            [
                new Repo("alpha-missing", "Work", Missing: true),
                new Repo("beta-missing", "Work", Missing: true),
                new Repo("alpha-present", "Work")
            ]);

        // Act: filter by "alpha"
        viewModel.FilterText = "alpha";

        // Assert: two matches, one of them missing
        var work = Header(viewModel, "Work");
        Assert.Equal((2, 0, 0, 1), Summary(work));

        // Act: clear the filter
        viewModel.FilterText = string.Empty;

        // Assert
        Assert.Equal((3, 0, 0, 2), Summary(work));
    }

    /// <summary>
    ///     Test that card changes made off the UI thread are applied to the header on the UI thread, in one
    ///     batch: nothing changes until the UI thread runs its work, and then the problem count goes
    ///     straight to its final value.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_CardStatesChangeOffTheUiThread_HeaderUpdatedOnceOnTheUiThread() =>
        HeadlessTestApp.Run(() =>
        {
            // Arrange: three present repos in Work and one in Other, built on the UI thread
            var viewModel = CreateViewModel(
                [new Repo("a", "Work"), new Repo("b", "Work"), new Repo("c", "Work"), new Repo("d", "Other")],
                waitOnUiThread: true);
            try
            {
                var work = Header(viewModel, "Work");
                Assert.Equal(0, work.ProblemCount);
                var seen = new List<int>();
                work.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(RepoGroupHeaderViewModel.ProblemCount))
                    {
                        seen.Add(work.ProblemCount);
                    }
                };
                var cards = viewModel.RepoCards.Where(card => card.GroupName == "Work").ToList();

                // Act: on a worker thread, the three folders go away and each card reads its state again
                HeadlessTestApp.RunOffUiThread(() =>
                {
                    foreach (var card in cards)
                    {
                        Directory.Delete(card.RepoPath, recursive: true);
                        card.RefreshCheap();
                    }
                });

                // Assert: the cards changed, but the header was not touched off the UI thread
                Assert.All(cards, card => Assert.True(card.IsMissing));
                Assert.Equal(0, work.ProblemCount);
                Assert.Empty(seen);

                // Act: the UI thread runs its work
                Dispatcher.UIThread.RunJobs();

                // Assert: one update, straight to three
                Assert.Equal(3, work.ProblemCount);
                Assert.Equal([3], seen);
                Assert.Equal(0, Header(viewModel, "Other").ProblemCount);
            }
            finally
            {
                var close = viewModel.CloseAsync();
                HeadlessTestApp.RunJobsUntil(() => close.IsCompleted, "The view model did not close.");
                _viewModels.Remove(viewModel);
            }
        });

    /// <summary>
    ///     Test that a header counts an upgrade as soon as the background upgrade check found it.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_UpgradeCheckCompletes_HeaderCountsIt()
    {
        // Arrange: two pinned repos with a newer version published, in the expanded group Work, not yet
        // checked
        var viewModel = CreateViewModel([new Repo("one", "Work", Pinned: true), new Repo("two", "Work", Pinned: true)]);
        var work = Header(viewModel, "Work");
        var before = work.UpgradeAvailableCount;

        // Act
        await viewModel.BeginUpgradeRefresh();

        // Assert
        Assert.Equal(0, before);
        Assert.Equal(2, work.UpgradeAvailableCount);
        Assert.Equal("2 repos have upgrades available", work.UpgradeSummaryText);
    }

    /// <summary>
    ///     Test that the summaries follow the list: a repo moved to another group, favorited, unfavorited
    ///     and its group renamed is counted wherever it is listed and nowhere else.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_ListChanges_SummaryFollows()
    {
        // Arrange: a missing repo in Work and a present one in Other
        var viewModel = CreateViewModel([new Repo("missing", "Work", Missing: true), new Repo("present", "Other")]);
        var card = viewModel.RepoCards.Single(candidate => candidate.RepoName == "missing");
        Assert.Equal(1, Header(viewModel, "Work").ProblemCount);

        // Act: move it to Other
        Assert.True(card.MoveToGroup("Other"));

        // Assert
        Assert.Equal(1, Header(viewModel, "Other").ProblemCount);
        Assert.All(Headers(viewModel).Where(header => header.Name == "Work"), header => Assert.Equal(0, header.ProblemCount));

        // Act: favorite it
        card.IsFavorite = true;

        // Assert: counted under Favorites only
        Assert.Equal(1, Header(viewModel, RepoGroupName.FavoritesName).ProblemCount);
        Assert.Equal(0, Header(viewModel, "Other").ProblemCount);

        // Act: unfavorite it and rename its group
        card.IsFavorite = false;
        Assert.True(viewModel.RenameGroup("Other", "Renamed"));

        // Assert
        Assert.Equal(1, Header(viewModel, "Renamed").ProblemCount);
        Assert.DoesNotContain(Headers(viewModel), header => header.IsFavoritesSection);
    }

    /// <summary>
    ///     Test that a removed repo is no longer counted by its group's header.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_RemovedRepo_IsNoLongerCounted()
    {
        // Arrange: a missing and a present repo in Work
        var viewModel = CreateViewModel([new Repo("missing", "Work", Missing: true), new Repo("present", "Work")]);
        var work = Header(viewModel, "Work");
        Assert.Equal(1, work.ProblemCount);

        // Act
        viewModel.RemoveRepo(viewModel.RepoCards.Single(card => card.RepoName == "missing"));

        // Assert
        Assert.Equal(1, work.Count);
        Assert.Equal(0, work.ProblemCount);
        Assert.False(work.HasProblems);
    }

    /// <summary>
    ///     Test that a repo added to a group is counted by the group's header.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_AddedRepo_IsCounted()
    {
        // Arrange: a plain repo in Work, and a real repository with a committed agent file, not listed yet
        var fixture = GitRepositoryFixture.CreateOrSkip();
        _fixtures.Add(fixture);
        fixture.Commit(new Dictionary<string, string> { [".github/agents/a.md"] = "# A\n" }, "Initial commit");
        var viewModel = CreateViewModel([new Repo("plain", "Work")]);
        Assert.Equal((1, 0, 0, 0), Summary(Header(viewModel, "Work")));

        // Act: add the repository to Work, and let its state be read
        var result = await viewModel.AddRepoToGroupAsync(fixture.WorkPath, "Work");
        await viewModel.WhenRepoStateSettledAsync();

        // Assert: Work counts the new repo and its committed agent files
        Assert.Equal(AddRepoResult.Added, result);
        Assert.Equal((2, 0, 1, 0), Summary(Header(viewModel, "Work")));
    }

    /// <summary>
    ///     Test that a repo removed from the list no longer makes its former header recompute its
    ///     summary when its state changes, while a change of a repo still listed does.
    /// </summary>
    /// <remarks>
    ///     A recompute of a header whose numbers did not change announces nothing, so the header is
    ///     first given a marker summary that every recompute replaces with the real numbers: a marker
    ///     still in place shows that no recompute ran.
    /// </remarks>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_RemovedRepoChanges_HeaderNotRecomputed()
    {
        // Arrange: two present repos in Work, one of them removed, and the header given the marker
        var viewModel = CreateViewModel([new Repo("kept", "Work"), new Repo("removed", "Work")]);
        var kept = viewModel.RepoCards.Single(card => card.RepoName == "kept");
        var removed = viewModel.RepoCards.Single(card => card.RepoName == "removed");
        viewModel.RemoveRepo(removed);
        var work = Header(viewModel, "Work");
        work.UpdateSummary(new RepoGroupStatusSummary(UpgradesAvailable: 7, CommittedAgentFiles: 7, Problems: 7));
        var changes = new List<string?>();
        work.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        // Act: the removed repo's folder goes away and the repo is read again
        Directory.Delete(removed.RepoPath, recursive: true);
        removed.RefreshCheap();

        // Assert: the header was not recomputed
        Assert.Equal((1, 7, 7, 7), Summary(work));
        Assert.Empty(changes);

        // Act: the same happens to the repo still listed
        Directory.Delete(kept.RepoPath, recursive: true);
        kept.RefreshCheap();

        // Assert: that change recomputes the header, which shows the real numbers
        Assert.True(kept.IsMissing);
        Assert.Equal((1, 0, 0, 1), Summary(work));
    }

    /// <summary>
    ///     Test that once the view model was closed a change of a repo's state leaves its header as it
    ///     was.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_Closed_CardChangesNotCounted()
    {
        // Arrange: a present repo in Work, and the view model closed
        var viewModel = CreateViewModel([new Repo("repo", "Work")]);
        var card = Assert.Single(viewModel.RepoCards);
        var work = Header(viewModel, "Work");
        Assert.Equal((1, 0, 0, 0), Summary(work));
        await viewModel.CloseAsync();
        var changes = new List<string?>();
        work.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        // Act: the repo's folder goes away and the repo is read again
        Directory.Delete(card.RepoPath, recursive: true);
        card.RefreshCheap();

        // Assert: the card shows the problem, but the header does not count it
        Assert.Multiple(
            () => Assert.True(card.IsMissing),
            () => Assert.Equal(RepoCardStatus.Problem, card.Status),
            () => Assert.Equal((1, 0, 0, 0), Summary(work)),
            () => Assert.Empty(changes));
    }

    /// <summary>
    ///     Test that the summaries follow a group nested under another group and moved back to the top
    ///     level: the outer group counts the inner group's repos only while it holds it, and the inner
    ///     group keeps counting its own.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_GroupNested_ParentCountsItsProblems()
    {
        // Arrange: a missing repo in Work and a present one in Clients, both top-level groups
        var viewModel = CreateViewModel(
            [new Repo("work-missing", "Work", Missing: true), new Repo("clients-present", "Clients")]);
        Assert.Equal((1, 0, 0, 0), Summary(Header(viewModel, "Clients")));
        Assert.Equal((1, 0, 0, 1), Summary(Header(viewModel, "Work")));

        // Act: nest Work inside Clients
        Assert.True(viewModel.MoveGroupInto("Work", "Clients"));

        // Assert: Clients now counts Work's missing repo too
        Assert.Multiple(
            () => Assert.Equal((2, 0, 0, 1), Summary(Header(viewModel, "Clients"))),
            () => Assert.Equal((1, 0, 0, 1), Summary(Header(viewModel, "Work"))));

        // Act: move Work back to the top level
        Assert.True(viewModel.MoveGroupInto("Work", null));

        // Assert: Clients counts its own repo only again
        Assert.Multiple(
            () => Assert.Equal((1, 0, 0, 0), Summary(Header(viewModel, "Clients"))),
            () => Assert.Equal((1, 0, 0, 1), Summary(Header(viewModel, "Work"))));
    }

    /// <summary>
    ///     Test that the summaries follow a removed group: a group deleted with its contents is no longer
    ///     summarized anywhere, and the repos of a group removed with its contents kept are counted by the
    ///     group they move to - the parent group, or Ungrouped for a top-level group.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_GroupRemoved_ReposCountedWhereTheyGo()
    {
        // Arrange: Work inside Clients, each with one repo (Work's missing), a missing repo in Other, and
        // a present repo in Keep, which keeps a group (and so the section headers) in the list throughout
        var viewModel = CreateViewModel(
            [
                new Repo("work-missing", "Work", Missing: true),
                new Repo("clients-present", "Clients"),
                new Repo("other-missing", "Other", Missing: true),
                new Repo("keep-present", "Keep")
            ],
            parents: new Dictionary<string, string> { ["Work"] = "Clients" });
        Assert.Equal((1, 0, 0, 1), Summary(Header(viewModel, "Other")));

        // Act: delete Other with its repo
        Assert.True(viewModel.RemoveGroupWithContents("Other"));

        // Assert: Other and its missing repo are counted nowhere
        Assert.Multiple(
            () => Assert.DoesNotContain(Headers(viewModel), header => header.Name == "Other"),
            () => Assert.Equal((2, 0, 0, 1), Summary(Header(viewModel, "Clients"))),
            () => Assert.Equal((1, 0, 0, 0), Summary(Header(viewModel, "Keep"))));

        // Act: remove Work but keep its repo, which moves to Clients
        Assert.True(viewModel.RemoveGroup("Work"));

        // Assert: Clients still counts the missing repo, now as its own
        Assert.Multiple(
            () => Assert.DoesNotContain(Headers(viewModel), header => header.Name == "Work"),
            () => Assert.Equal((2, 0, 0, 1), Summary(Header(viewModel, "Clients"))));

        // Act: remove the top-level group Clients, whose repos become ungrouped
        Assert.True(viewModel.RemoveGroup("Clients"));

        // Assert: Ungrouped counts them, the missing one as a problem
        Assert.Multiple(
            () => Assert.DoesNotContain(Headers(viewModel), header => header.Name == "Clients"),
            () => Assert.Equal((2, 0, 0, 1), Summary(Header(viewModel, RepoGroupName.UngroupedName))),
            () => Assert.Equal((1, 0, 0, 0), Summary(Header(viewModel, "Keep"))));
    }

    /// <summary>
    ///     Test that a repo with a package source problem (no configured source offers its pinned version)
    ///     is counted as a problem by its group's header.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_PackageSourceProblem_IsCountedAsProblem()
    {
        // Arrange: a repo pinned to a version no source offers, and a plain repo, both in Work
        var viewModel = CreateViewModel(
            [new Repo("pinned", "Work", Pinned: true, PinnedVersion: "9.9.9"), new Repo("plain", "Work")]);
        var card = viewModel.RepoCards.Single(candidate => candidate.RepoName == "pinned");

        // Act: the background upgrade check the window starts at launch
        await viewModel.BeginUpgradeRefresh();

        // Assert: the card has a source problem, and its header counts it
        Assert.Multiple(
            () => Assert.True(card.HasSourceProblem),
            () => Assert.Equal(RepoCardStatus.Problem, card.Status),
            () => Assert.Equal((2, 0, 0, 1), Summary(Header(viewModel, "Work"))));
    }

    /// <summary>
    ///     Test that a repo whose package source needs a sign-in is counted as a problem by its group's
    ///     header.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_SourceNeedsSignIn_IsCountedAsProblem()
    {
        // Arrange: a pinned repo and a plain repo in Work, and a source that needs a sign-in
        var viewModel = CreateViewModel([new Repo("pinned", "Work", Pinned: true), new Repo("plain", "Work")]);
        var card = viewModel.RepoCards.Single(candidate => candidate.RepoName == "pinned");
        _feed.ListVersionsException = new PackageSourceAccessException(
            PackageSourceFailureKind.AuthenticationFailed, "Source 'Feed' needs a sign-in.");

        // Act: the background upgrade check the window starts at launch
        await viewModel.BeginUpgradeRefresh();

        // Assert: the card needs a sign-in, and its header counts it as a problem
        Assert.Multiple(
            () => Assert.True(card.SourceNeedsSignIn),
            () => Assert.Equal((2, 0, 0, 1), Summary(Header(viewModel, "Work"))));
    }

    /// <summary>
    ///     Test that a repo whose last action failed (its error badge shows) is counted as a problem by
    ///     its group's header.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_GroupStatusSummary_FailedAction_IsCountedAsProblem()
    {
        // Arrange: a pinned repo and a plain repo in Work, checked without a problem, then a source whose
        // listing fails with an exception no source read is expected to throw
        var viewModel = CreateViewModel([new Repo("pinned", "Work", Pinned: true), new Repo("plain", "Work")]);
        var card = viewModel.RepoCards.Single(candidate => candidate.RepoName == "pinned");
        await viewModel.BeginUpgradeRefresh();
        Assert.Equal(0, Header(viewModel, "Work").ProblemCount);
        _feed.ListVersionsException = new NotSupportedException($"Listing '{PackageName}' is not supported.");

        // Act: refresh the group, which fails for the pinned repo
        await viewModel.RefreshAllAsync(["Work"], TestContext.Current.CancellationToken);

        // Assert: the card shows its error badge, and its header counts it as a problem
        var work = Header(viewModel, "Work");
        Assert.Multiple(
            () => Assert.True(card.LastActionFailed),
            () => Assert.True(card.ShowErrorBadge),
            () => Assert.Equal(1, work.ProblemCount),
            () => Assert.True(work.HasProblems));
    }

    /// <summary>
    ///     Test that a repo whose Git did not answer in time (its error badge shows, though the card's
    ///     status is not a problem) is counted as a problem by its group's header.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_GroupStatusSummary_GitNotAnswering_IsCountedAsProblem()
    {
        // Arrange: a plain folder (no .git folder, so its branch is asked of git) and a git that hangs on
        // HEAD past a one-second limit
        var stub = GitStub.Create(revParseHeadSleepSeconds: GitStub.HangSeconds);
        _gitStubs.Add(stub);

        // Act: the card's state is read at construction, and git does not answer
        var viewModel = CreateViewModel(
            [new Repo("repo", "Work")],
            gitExecutablePath: stub.Path,
            gitTimeouts: new GitClientTimeouts(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(10)));

        // Assert: the card shows the Git problem on its error badge, and its header counts it
        var card = Assert.Single(viewModel.RepoCards);
        Assert.Multiple(
            () => Assert.True(card.ShowErrorBadge),
            () => Assert.NotEqual(RepoCardStatus.Problem, card.Status),
            () => Assert.Equal((1, 0, 0, 1), Summary(Header(viewModel, "Work"))));
    }

    /// <summary>
    ///     One repo of a test's list.
    /// </summary>
    /// <param name="Name">The repo's folder name.</param>
    /// <param name="Group">The repo's group, or <see langword="null"/> for none.</param>
    /// <param name="Favorite">Whether the repo is a favorite.</param>
    /// <param name="Missing">Whether the repo's folder does not exist.</param>
    /// <param name="Pinned">Whether the repo is pinned to version <paramref name="PinnedVersion"/> of
    ///     <see cref="PackageName"/>, of which <c>1.0.0</c> and <c>1.1.0</c> are published.</param>
    /// <param name="Path">The repo's existing folder, or <see langword="null"/> to create (or leave
    ///     missing) a folder named <paramref name="Name"/>.</param>
    /// <param name="PinnedVersion">The version a pinned repo is pinned to.</param>
    private sealed record Repo(
        string Name,
        string? Group,
        bool Favorite = false,
        bool Missing = false,
        bool Pinned = false,
        string? Path = null,
        string PinnedVersion = "1.0.0");

    /// <summary>
    ///     Creates a view model over the given repos, whose only source is <see cref="_feed"/>, and waits
    ///     until the cards' repo state was read.
    /// </summary>
    /// <param name="repos">The repos, in list order.</param>
    /// <param name="parents">The stored group hierarchy (child to parent), or <see langword="null"/> for
    ///     top-level groups only.</param>
    /// <param name="collapsed">The collapsed sections, or <see langword="null"/> for none.</param>
    /// <param name="waitOnUiThread">Whether the caller runs on the headless UI thread, which must run its
    ///     jobs while the cards' state is read rather than block.</param>
    /// <param name="gitExecutablePath">The git executable to run, or <see langword="null"/> for the
    ///     default.</param>
    /// <param name="gitTimeouts">The git time limits, or <see langword="null"/> for the defaults.</param>
    /// <returns>The view model.</returns>
    private MainWindowViewModel CreateViewModel(
        Repo[] repos,
        Dictionary<string, string>? parents = null,
        List<string>? collapsed = null,
        bool waitOnUiThread = false,
        string? gitExecutablePath = null,
        GitClientTimeouts? gitTimeouts = null)
    {
        // One folder per repo (none for a missing one), pinned when asked
        var recent = new List<RecentRepo>();
        foreach (var repo in repos)
        {
            var path = repo.Path ?? System.IO.Path.Combine(CreateTempDirectory(), repo.Name);
            if (repo.Path is null && !repo.Missing)
            {
                Directory.CreateDirectory(path);
            }

            if (repo.Pinned)
            {
                RepoPinStore.Save(path, new RepoPin { PackageName = PackageName, Version = repo.PinnedVersion });
            }

            recent.Add(new RecentRepo { Path = path, GroupName = repo.Group, IsFavorite = repo.Favorite });
        }

        var settings = new AppSettings
        {
            HasUserRepoOrder = true,
            Sources = [new PackageSourceDefinition { Alias = "Feed", Type = PackageSourceType.Zip, Location = "unused" }],
            RecentRepos = recent,
            GroupParents = new Dictionary<string, string>(parents ?? [], RepoGroupName.Comparer),
            CollapsedGroups = collapsed ?? []
        };
        if (gitExecutablePath is not null)
        {
            settings.GitExecutablePath = gitExecutablePath;
        }

        settings.RepairGroupSettings();

        // The cards' repo state is read in the background at construction; the tests start once it settled
        var viewModel = new MainWindowViewModel(
            settings,
            configDirectory: CreateTempDirectory(),
            registryFactory: _ => new PackageSourceRegistry(settings.Sources, _ => _feed),
            gitTimeouts: gitTimeouts);
        _viewModels.Add(viewModel);
        if (waitOnUiThread)
        {
            HeadlessTestApp.RunJobsUntilRepoStateSettled(viewModel);
        }
        else
        {
            Task.Run(viewModel.WhenRepoStateSettledAsync).GetAwaiter().GetResult();
        }

        return viewModel;
    }

    /// <summary>
    ///     Lists the section headers of the view model's list.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <returns>The headers, in list order.</returns>
    private static IEnumerable<RepoGroupHeaderViewModel> Headers(MainWindowViewModel viewModel) =>
        viewModel.DisplayedItems.OfType<RepoGroupHeaderViewModel>();

    /// <summary>
    ///     Finds the listed header of a section.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="name">The section's name.</param>
    /// <returns>The header.</returns>
    private static RepoGroupHeaderViewModel Header(MainWindowViewModel viewModel, string name) =>
        Headers(viewModel).Single(header => header.Name == name);

    /// <summary>
    ///     Reads a header's count and its status summary together, so one assertion shows them all.
    /// </summary>
    /// <param name="header">The header.</param>
    /// <returns>The count, the upgrades available, the committed agent files and the problems.</returns>
    private static (int Count, int Upgrades, int Committed, int Problems) Summary(RepoGroupHeaderViewModel header) =>
        (header.Count, header.UpgradeAvailableCount, header.CommittedAgentFilesCount, header.ProblemCount);

    /// <summary>
    ///     Creates a unique temporary directory removed by <see cref="Dispose"/>.
    /// </summary>
    /// <returns>The folder.</returns>
    private string CreateTempDirectory()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "agentcontrol_summary_test_" + Guid.NewGuid());
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var viewModel in _viewModels)
        {
            viewModel.CloseAsync().GetAwaiter().GetResult();
        }

        foreach (var fixture in _fixtures)
        {
            fixture.Dispose();
        }

        foreach (var stub in _gitStubs)
        {
            try
            {
                stub.Delete();
            }
            catch (IOException)
            {
                // Best-effort cleanup; a leftover stub file does not fail the test.
            }
        }

        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup; leftover temp directories do not fail the test.
            }
        }
    }
}
