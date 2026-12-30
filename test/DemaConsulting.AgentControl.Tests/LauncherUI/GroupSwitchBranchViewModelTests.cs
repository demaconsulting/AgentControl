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

using DemaConsulting.AgentControl.GitIntegration;
using DemaConsulting.AgentControl.LauncherUI;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for <see cref="GroupSwitchBranchViewModel"/>: the live read of every repository with its
///     progress, the rows and notes it lists, the filter, the "Fetch first" option, the confirmation of a
///     branch only some repositories have, and how the dialog ends.
/// </summary>
/// <remarks>
///     The repositories are fakes (<see cref="FakeRepo"/>) whose reads the test answers or holds, so no git
///     runs and every state is observed at a point the test controls.
/// </remarks>
public sealed class GroupSwitchBranchViewModelTests
{
    /// <summary>
    ///     Test that every repository is read, at once and without a fetch by default, that the progress
    ///     counts each one as it finishes, and that the rows appear when all are read.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Load_ReadsEveryRepoAndReportsProgress()
    {
        // Arrange: two repositories whose reads are held
        var a = FakeRepo.Held("A");
        var b = FakeRepo.Held("B");
        var viewModel = new GroupSwitchBranchViewModel("Work", [a.ToRepo(), b.ToRepo()]);

        // Act: start the load; answer A, then B
        var load = viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var whileReading = (viewModel.IsLoading, viewModel.LoadedCount, viewModel.ProgressText, viewModel.CanSwitch);
        a.Answer(Snapshot("main", ["main", "feature"]));
        var countedOne = SpinWait.SpinUntil(() => viewModel.LoadedCount == 1, TimeSpan.FromSeconds(10));
        var afterOne = viewModel.ProgressText;
        b.Answer(Snapshot("main", ["main"]));
        await load;

        // Assert
        Assert.Equal((true, 0, "Reading branches... (0 of 2)", false), whileReading);
        Assert.True(countedOne);
        Assert.Equal("Reading branches... (1 of 2)", afterOne);
        Assert.Equal([false], a.FetchRequests);
        Assert.Equal([false], b.FetchRequests);
        Assert.False(viewModel.IsLoading);
        Assert.Equal(2, viewModel.LoadedCount);
        Assert.Equal(string.Empty, viewModel.ProgressText);
        Assert.Equal(["main", "feature"], viewModel.Items.Select(item => item.Name));
        Assert.Equal("Switch branch - Work", viewModel.Title);
        Assert.Equal("2 repositories in Work, subgroups included", viewModel.ScopeText);
    }

    /// <summary>
    ///     Test that a repository whose read fails does not fail the load: the others are listed and the
    ///     failure is named in the notes, with credentials removed.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Load_OneRepoFails_ListsTheOthersAndNamesIt()
    {
        // Arrange
        var good = FakeRepo.Answering("Good", Snapshot("main", ["main"]));
        var bad = FakeRepo.Failing("Bad", new InvalidOperationException("fatal: https://svc:sentinel@example.com/r.git is not a repository"));
        var viewModel = new GroupSwitchBranchViewModel("Work", [good.ToRepo(), bad.ToRepo()]);

        // Act
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        var main = Assert.Single(viewModel.Items);
        Assert.Equal("in all 1", main.CoverageText);
        Assert.True(viewModel.HasNotes);
        Assert.StartsWith("Could not read Bad: fatal:", viewModel.NotesText, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel", viewModel.NotesText, StringComparison.Ordinal);
        Assert.Equal(2, viewModel.LoadedCount);
    }

    /// <summary>
    ///     Test that the branches in every repository come first, each row with its coverage text, the
    ///     number of repositories on it and, for a partial branch, a tooltip naming the repositories that
    ///     lack it.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Load_ListsBranchesInAllFirstWithCoverageAndOnBranchTexts()
    {
        // Arrange
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("feature", ["feature", "main"])).ToRepo(),
                FakeRepo.Answering("C", Snapshot("main", ["main"], ["origin/hotfix"])).ToRepo()
            ]);

        // Act
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["main", "feature", "hotfix"], viewModel.Items.Select(item => item.Name));
        var main = viewModel.Items[0];
        Assert.Equal(("in all 3", "2 on it", true, "In every repository"), (main.CoverageText, main.OnBranchText, main.IsInAll, main.ToolTip));
        var feature = viewModel.Items[1];
        Assert.Equal(("in 2 of 3", "1 on it", "Not in: C"), (feature.CoverageText, feature.OnBranchText, feature.ToolTip));
        var hotfix = viewModel.Items[2];
        Assert.False(hotfix.HasOnBranchText);
        Assert.Equal("hotfix, in 1 of 3", hotfix.AccessibleText);
        Assert.Equal("main, in all 3, 2 on it", main.AccessibleText);
    }

    /// <summary>
    ///     Test that the repositories with uncommitted changes are named as skipped before the user
    ///     chooses, and that the hint says what choosing a branch would do.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Load_DirtyRepos_AreNamedAsSkipped()
    {
        // Arrange
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("Clean", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("Dirty1", Snapshot("main", ["main", "feature"], clean: false)).ToRepo(),
                FakeRepo.Answering("Dirty2", Snapshot("main", ["main", "feature"], clean: false)).ToRepo()
            ]);

        // Act
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var hintBefore = viewModel.HintText;
        viewModel.SelectedItem = viewModel.Items.Single(item => item.Name == "feature");

        // Assert
        Assert.Equal("2 repositories have uncommitted changes and are skipped unless already on the chosen branch: Dirty1, Dirty2.", viewModel.NotesText);
        Assert.Equal(GroupSwitchBranchViewModel.Hint, hintBefore);
        Assert.Equal("Switches 1 repository, skips 2.", viewModel.HintText);
        Assert.True(viewModel.CanSwitch);
    }

    /// <summary>
    ///     Test that the filter matches a part of the name ignoring letter case, says when nothing
    ///     matches, and selects the only branch left that would switch a repository.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Filter_MatchesCaseInsensitiveAndSelectsTheOnlyChoice()
    {
        // Arrange
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [FakeRepo.Answering("A", Snapshot("main", ["main", "feature/Login", "feature/logout", "release"])).ToRepo()]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Act / Assert: two matches select nothing
        viewModel.FilterText = "LOG";
        Assert.Equal(["feature/Login", "feature/logout"], viewModel.Items.Select(item => item.Name));
        Assert.Null(viewModel.SelectedItem);

        // Act / Assert: one match is selected
        viewModel.FilterText = "rel";
        Assert.Equal("release", viewModel.SelectedItem?.Name);

        // Act / Assert: the branch every repository is on is never auto-selected
        viewModel.FilterText = "mai";
        Assert.Null(viewModel.SelectedItem);

        // Act / Assert: nothing matches
        viewModel.FilterText = "zzz";
        Assert.Empty(viewModel.Items);
        Assert.Equal("No branch matches the filter.", viewModel.EmptyText);
    }

    /// <summary>
    ///     Test that "Fetch first" is off by default, and that checking it reads every repository again
    ///     with a fetch, keeping the selected branch.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_FetchFirst_OffByDefaultThenCheckedReadsAgainWithFetch()
    {
        // Arrange: the fetch reveals a branch pushed meanwhile
        var repo = new FakeRepo("A", fetchFirst => Task.FromResult(fetchFirst
            ? Snapshot("main", ["main", "feature"], ["origin/pushed-later"])
            : Snapshot("main", ["main", "feature"])));
        var viewModel = new GroupSwitchBranchViewModel("Work", [repo.ToRepo()]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedItem = viewModel.Items.Single(item => item.Name == "feature");
        var before = viewModel.Items.Select(item => item.Name).ToList();
        var fetchFirstBefore = viewModel.FetchFirst;

        // Act
        viewModel.FetchFirst = true;
        await viewModel.LoadTask;

        // Assert
        Assert.False(fetchFirstBefore);
        Assert.DoesNotContain("pushed-later", before);
        Assert.Equal([false, true], repo.FetchRequests);
        Assert.Contains(viewModel.Items, item => item.Name == "pushed-later");
        Assert.Equal("feature", viewModel.SelectedItem?.Name);
    }

    /// <summary>
    ///     Test that a fetch that failed is named in the notes, and the branches the repository already
    ///     knew are still listed.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_FetchFirst_FetchFails_ShowsProblemAndStillLists()
    {
        // Arrange
        var repo = new FakeRepo("A", fetchFirst => Task.FromResult(
            Snapshot("main", ["main", "feature"]) with { FetchProblem = fetchFirst ? "Fetch failed: could not resolve host." : null }));
        var viewModel = new GroupSwitchBranchViewModel("Work", [repo.ToRepo()]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Act
        viewModel.FetchFirst = true;
        await viewModel.LoadTask;

        // Assert
        Assert.Equal("A: Fetch failed: could not resolve host.", viewModel.NotesText);
        Assert.Equal(["feature", "main"], viewModel.Items.Select(item => item.Name));
    }

    /// <summary>
    ///     Test that choosing a branch only some repositories have asks first, and completes with the
    ///     branch only once the user agreed.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Switch_BranchInSomeRepos_AsksBeforeCompleting()
    {
        // Arrange
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("main", ["main"])).ToRepo()
            ]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var questions = new List<string>();
        var results = new List<string?>();
        viewModel.ConfirmationRequested += (_, question) => questions.Add(question);
        viewModel.Completed += (_, branch) => results.Add(branch);

        // Act: choose feature by Enter on the row; nothing completes until the user agrees
        viewModel.Confirm(viewModel.Items.Single(item => item.Name == "feature"));
        var completedBeforeAnswer = results.Count;
        viewModel.ConfirmSwitch();
        viewModel.ConfirmSwitch();

        // Assert
        Assert.Equal("Switch 1 repository to 'feature' and skip 1?\n1 does not have the branch: B.", Assert.Single(questions));
        Assert.Equal(0, completedBeforeAnswer);
        Assert.Equal(["feature"], results);
    }

    /// <summary>
    ///     Test that choosing a branch that the only repository lacking it would skip anyway for its
    ///     uncommitted changes still asks first: the question depends on who has the branch, not on why a
    ///     repository is skipped.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Switch_BranchMissingOnlyInDirtyRepo_AsksBeforeCompleting()
    {
        // Arrange: B lacks feature and has uncommitted changes
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("main", ["main"], clean: false)).ToRepo()
            ]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var questions = new List<string>();
        var results = new List<string?>();
        viewModel.ConfirmationRequested += (_, question) => questions.Add(question);
        viewModel.Completed += (_, branch) => results.Add(branch);

        // Act: choose feature; nothing completes until the user agrees
        viewModel.Confirm(viewModel.Items.Single(item => item.Name == "feature"));
        var completedBeforeAnswer = results.Count;
        viewModel.ConfirmSwitch();

        // Assert
        Assert.Equal("Switch 1 repository to 'feature' and skip 1?\n1 has uncommitted changes: B.", Assert.Single(questions));
        Assert.Equal(0, completedBeforeAnswer);
        Assert.Equal(["feature"], results);
    }

    /// <summary>
    ///     Test that choosing a branch every repository has completes at once, without a question.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Switch_BranchInEveryRepo_CompletesWithoutAsking()
    {
        // Arrange
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("main", ["main"], ["origin/feature"])).ToRepo()
            ]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var asked = false;
        var results = new List<string?>();
        viewModel.ConfirmationRequested += (_, _) => asked = true;
        viewModel.Completed += (_, branch) => results.Add(branch);

        // Act
        viewModel.FilterText = "feat";
        viewModel.SwitchCommand.Execute(null);

        // Assert
        Assert.False(asked);
        Assert.Equal(["feature"], results);
    }

    /// <summary>
    ///     Test that a branch every repository is on already cannot be chosen: there is nothing to switch,
    ///     and the hint says so.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Select_BranchEveryRepoIsOn_CannotSwitch()
    {
        // Arrange
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("main", ["main"])).ToRepo()
            ]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var completed = false;
        viewModel.Completed += (_, _) => completed = true;

        // Act
        viewModel.SelectedItem = viewModel.Items.Single(item => item.Name == "main");
        viewModel.SwitchCommand.Execute(null);

        // Assert
        Assert.False(viewModel.CanSwitch);
        Assert.False(viewModel.SwitchCommand.CanExecute(null));
        Assert.Equal("all on it", viewModel.SelectedItem.OnBranchText);
        Assert.StartsWith("Nothing to switch", viewModel.HintText, StringComparison.Ordinal);
        Assert.False(completed);
    }

    /// <summary>
    ///     Test that Cancel completes the dialog with no branch, once, and cancels the reads still
    ///     running; the load then ends without showing anything.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Cancel_CompletesWithNoneAndStopsTheReads()
    {
        // Arrange: a read that waits for its token
        var held = FakeRepo.Held("A");
        var viewModel = new GroupSwitchBranchViewModel("Work", [held.ToRepo()]);
        var results = new List<string?>();
        viewModel.Completed += (_, branch) => results.Add(branch);
        var load = viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Act
        viewModel.Cancel();
        viewModel.CancelCommand.Execute(null);
        await load;

        // Assert
        Assert.Equal([(string?)null], results);
        Assert.True(held.LastToken.IsCancellationRequested);
        Assert.Empty(viewModel.Items);
        Assert.False(viewModel.IsLoading);
    }

    /// <summary>
    ///     Test that every repository's read starts at once, before any of them has ended, not one after
    ///     the other.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Load_ManyRepos_EveryReadStartsBeforeAnyEnds()
    {
        // Arrange: three repositories whose reads are held
        var repos = new[] { FakeRepo.Held("A"), FakeRepo.Held("B"), FakeRepo.Held("C") };
        var viewModel = new GroupSwitchBranchViewModel("Work", [.. repos.Select(repo => repo.ToRepo())]);

        // Act: start the load, and look before any read is answered
        var load = viewModel.LoadAsync(TestContext.Current.CancellationToken);
        var startedWhileHeld = repos.Select(repo => repo.FetchRequests.Count).ToArray();
        var loadedWhileHeld = viewModel.LoadedCount;
        foreach (var repo in repos)
        {
            repo.Answer(Snapshot("main", ["main"]));
        }

        await load;

        // Assert: each read was begun once, and none had ended
        Assert.Equal([1, 1, 1], startedWhileHeld);
        Assert.Equal(0, loadedWhileHeld);
        Assert.Equal(3, viewModel.LoadedCount);
    }

    /// <summary>
    ///     Test that nothing can be switched while the repositories are being read again, even though a
    ///     branch is still selected, and that the selected branch can be switched to once the reads end.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_Switch_WhileReadsRunning_CannotSwitchUntilAllEnd()
    {
        // Arrange: a repository whose first read answers at once and whose fetching read is held
        var gate = new TaskCompletionSource<RepoBranchSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var repo = new FakeRepo("A", fetchFirst => fetchFirst
            ? gate.Task
            : Task.FromResult(Snapshot("main", ["main", "feature"])));
        var viewModel = new GroupSwitchBranchViewModel("Work", [repo.ToRepo()]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedItem = viewModel.Items.Single(item => item.Name == "feature");
        var canSwitchBefore = viewModel.CanSwitch;
        var results = new List<string?>();
        viewModel.Completed += (_, branch) => results.Add(branch);

        // Act: checking Fetch first reads again; try to switch while the read is held
        viewModel.FetchFirst = true;
        var loadingWhileHeld = viewModel.IsLoading;
        var canSwitchWhileHeld = viewModel.CanSwitch;
        var commandWhileHeld = viewModel.SwitchCommand.CanExecute(null);
        viewModel.SwitchCommand.Execute(null);
        var completedWhileHeld = results.Count;
        gate.SetResult(Snapshot("main", ["main", "feature"]));
        await viewModel.LoadTask;

        // Assert: nothing could be switched until the read ended
        Assert.True(canSwitchBefore);
        Assert.True(loadingWhileHeld);
        Assert.False(canSwitchWhileHeld);
        Assert.False(commandWhileHeld);
        Assert.Equal(0, completedWhileHeld);
        Assert.True(viewModel.CanSwitch);
        Assert.True(viewModel.SwitchCommand.CanExecute(null));
    }

    /// <summary>
    ///     Test that the hint says how many repositories are on the selected branch already, between the
    ///     number it switches and the number it skips.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_HintText_SomeReposAlreadyOnBranch_SaysAlreadyOnIt()
    {
        // Arrange: one repository on feature, two on main that have it, one on main that lacks it
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("feature", ["feature", "main"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("C", Snapshot("main", ["main", "feature"])).ToRepo(),
                FakeRepo.Answering("D", Snapshot("main", ["main"])).ToRepo()
            ]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Act
        viewModel.SelectedItem = viewModel.Items.Single(item => item.Name == "feature");

        // Assert
        Assert.Equal("Switches 2 repositories, 1 already on it, skips 1.", viewModel.HintText);
    }

    /// <summary>
    ///     Test that the hint says nothing of skips when none is skipped, though some repositories are on
    ///     the branch already.
    /// </summary>
    [Fact]
    public async Task GroupSwitchBranchViewModel_HintText_AlreadyOnBranchNothingSkipped_EndsAfterAlreadyOnIt()
    {
        // Arrange: one repository on feature, one on main that has it
        var viewModel = new GroupSwitchBranchViewModel(
            "Work",
            [
                FakeRepo.Answering("A", Snapshot("feature", ["feature", "main"])).ToRepo(),
                FakeRepo.Answering("B", Snapshot("main", ["main", "feature"])).ToRepo()
            ]);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Act
        viewModel.SelectedItem = viewModel.Items.Single(item => item.Name == "feature");

        // Assert
        Assert.Equal("Switches 1 repository, 1 already on it.", viewModel.HintText);
    }

    /// <summary>
    ///     Builds what a read found.
    /// </summary>
    /// <param name="current">The checked-out branch.</param>
    /// <param name="local">The local branches.</param>
    /// <param name="remote">The remote-tracking branches as <c>remote/name</c>.</param>
    /// <param name="clean">Whether the working tree is clean.</param>
    /// <returns>The snapshot.</returns>
    private static RepoBranchSnapshot Snapshot(string current, string[] local, string[]? remote = null, bool clean = true) =>
        new(
            new GitBranchList(
                current,
                null,
                local,
                [
                    .. (remote ?? []).Select(fullName =>
                    {
                        var slash = fullName.IndexOf('/');
                        return new GitRemoteBranch(fullName[..slash], fullName[(slash + 1)..], fullName);
                    })
                ]),
            clean,
            null);

    /// <summary>
    ///     A repository whose reads the test answers: at once, with a failure, or held until answered.
    /// </summary>
    private sealed class FakeRepo
    {
        /// <summary>
        ///     Answers each read.
        /// </summary>
        private readonly Func<bool, Task<RepoBranchSnapshot>> _read;

        /// <summary>
        ///     Completes a held read.
        /// </summary>
        private TaskCompletionSource<RepoBranchSnapshot>? _held;

        /// <summary>
        ///     Initializes a fake.
        /// </summary>
        /// <param name="name">The repository's name.</param>
        /// <param name="read">Answers a read; the argument is whether a fetch was asked for.</param>
        public FakeRepo(string name, Func<bool, Task<RepoBranchSnapshot>> read)
        {
            Name = name;
            _read = read;
        }

        /// <summary>
        ///     Gets the repository's name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        ///     Gets whether each read asked for a fetch, in order.
        /// </summary>
        public List<bool> FetchRequests { get; } = [];

        /// <summary>
        ///     Gets the token the last read was given.
        /// </summary>
        public CancellationToken LastToken { get; private set; }

        /// <summary>
        ///     Creates a fake that answers every read at once.
        /// </summary>
        /// <param name="name">The repository's name.</param>
        /// <param name="snapshot">The answer.</param>
        /// <returns>The fake.</returns>
        public static FakeRepo Answering(string name, RepoBranchSnapshot snapshot) =>
            new(name, _ => Task.FromResult(snapshot));

        /// <summary>
        ///     Creates a fake whose every read fails.
        /// </summary>
        /// <param name="name">The repository's name.</param>
        /// <param name="failure">The failure.</param>
        /// <returns>The fake.</returns>
        public static FakeRepo Failing(string name, Exception failure) =>
            new(name, _ => Task.FromException<RepoBranchSnapshot>(failure));

        /// <summary>
        ///     Creates a fake whose reads wait until <see cref="Answer"/>, or until their token is canceled.
        /// </summary>
        /// <param name="name">The repository's name.</param>
        /// <returns>The fake.</returns>
        public static FakeRepo Held(string name)
        {
            var fake = new FakeRepo(name, _ => Task.FromException<RepoBranchSnapshot>(new InvalidOperationException("unused")));
            fake._held = new TaskCompletionSource<RepoBranchSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
            return fake;
        }

        /// <summary>
        ///     Answers the held read.
        /// </summary>
        /// <param name="snapshot">The answer.</param>
        public void Answer(RepoBranchSnapshot snapshot)
        {
            _held!.SetResult(snapshot);
        }

        /// <summary>
        ///     Gets the repository as the dialog takes it.
        /// </summary>
        /// <returns>The repository.</returns>
        public GroupBranchRepo ToRepo() => new(Name, ReadAsync);

        /// <summary>
        ///     Reads the repository: records the request and answers it.
        /// </summary>
        /// <param name="fetchFirst">Whether a fetch was asked for.</param>
        /// <param name="cancellationToken">Cancels a held read.</param>
        /// <returns>The answer.</returns>
        private Task<RepoBranchSnapshot> ReadAsync(bool fetchFirst, CancellationToken cancellationToken)
        {
            FetchRequests.Add(fetchFirst);
            LastToken = cancellationToken;
            return _held is null ? _read(fetchFirst) : _held.Task.WaitAsync(cancellationToken);
        }
    }
}
