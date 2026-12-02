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
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for Clean on a selection of cards in <see cref="MainWindowViewModel"/>: the plan found
///     by dry runs, the confirmation text, and cleaning the plan with one repo's failure isolated.
/// </summary>
/// <remarks>
///     Git is a stub script (see <see cref="GitStub"/>) that answers <c>clean -n</c> and
///     <c>clean -f</c> with canned text; the repos are empty folders with a <c>.git</c> folder.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelCleanTests : IDisposable
{
    /// <summary>
    ///     The view models the test created, disposed when the test ends.
    /// </summary>
    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     The files and folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that every selected card is asked, and that the plan holds the repos that have something to
    ///     remove with their entries and total.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Prepare_SelectedCards_PlansEveryRepoWithEntries()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(
            new GitStub.Command("clean", "-n", Output: "Would remove a.txt\nWould remove bin/\n"), "one", "two");

        // Act
        var plan = await MainWindowViewModel.PrepareCleanAsync([.. viewModel.RepoCards], TestContext.Current.CancellationToken);

        // Assert
        Assert.False(plan.IsEmpty);
        Assert.Equal(2, plan.Items.Count);
        Assert.Equal(4, plan.EntryCount);
        Assert.Empty(plan.Busy);
        Assert.Empty(plan.Unchecked);
        Assert.Equal(2, plan.CheckedCount);
        Assert.All(viewModel.RepoCards, card => Assert.False(card.ShowBusyBadge));
    }

    /// <summary>
    ///     Test that when nothing would be removed the plan is empty and each card says so.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Prepare_NothingToClean_ReturnsEmptyPlanAndCardsSaySo()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n"), "one", "two");

        // Act
        var plan = await MainWindowViewModel.PrepareCleanAsync([.. viewModel.RepoCards], TestContext.Current.CancellationToken);

        // Assert
        Assert.True(plan.IsEmpty);
        Assert.All(viewModel.RepoCards, card => Assert.Equal("Nothing to clean.", card.StatusMessage));
    }

    /// <summary>
    ///     Test that repos whose dry run failed are listed as not checked, each with an error badge, and
    ///     are not planned.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Prepare_GitRefuses_ListsCardsAsUncheckedWithErrorBadge()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n", Error: "fatal: nope", ExitCode: 128), "one", "two");

        // Act
        var plan = await MainWindowViewModel.PrepareCleanAsync([.. viewModel.RepoCards], TestContext.Current.CancellationToken);

        // Assert
        Assert.True(plan.IsEmpty);
        Assert.Equal(2, plan.Unchecked.Count);
        Assert.All(viewModel.RepoCards, card => Assert.True(card.ShowErrorBadge));
    }

    /// <summary>
    ///     Test that a card that is busy with another operation is listed as busy and not checked.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Prepare_BusyCard_IsListedAsBusy()
    {
        // Arrange: the only card's refresh is held, so it is busy
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n", Output: "Would remove a\n"), gate, "one");
        var card = viewModel.RepoCards[0];
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Act
        var plan = await MainWindowViewModel.PrepareCleanAsync([card], TestContext.Current.CancellationToken);

        // Assert
        Assert.True(plan.IsEmpty);
        Assert.Same(card, Assert.Single(plan.Busy));

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that the confirmation for one repo says that it cannot be undone, the count, the folder
    ///     it is in, the first five paths and how many more there are, that tracked files are untouched,
    ///     and that the git-ignored agent folders are removed and restored from the pinned package at the
    ///     next launch.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Confirmation_OneRepo_StatesIrreversibleCountPathsAndAgentFolders()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n"), "solo");
        var card = viewModel.RepoCards[0];
        var plan = Plan((card, ["a.txt", "b.txt", "c.txt", "d.txt", "e.txt", "f/", "g/"]));

        // Act
        var text = MainWindowViewModel.BuildCleanConfirmation(plan);

        // Assert
        Assert.Contains("Clean solo?", text, StringComparison.Ordinal);
        Assert.Contains("permanently removes 7 files and folders from " + card.RepoPath, text, StringComparison.Ordinal);
        Assert.Contains("  a.txt\n  b.txt\n  c.txt\n  d.txt\n  e.txt\n  ... and 2 more", text, StringComparison.Ordinal);
        Assert.DoesNotContain("f/\n", text, StringComparison.Ordinal);
        Assert.Contains("cannot be undone", text, StringComparison.Ordinal);
        Assert.Contains("Tracked files and your changes to them are not touched", text, StringComparison.Ordinal);
        Assert.Contains(".github/agents", text, StringComparison.Ordinal);
        Assert.Contains("restored from the pinned agent package the next time you launch", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Warning", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the confirmation for several repos gives the total and the count of each, and prefixes
    ///     each listed path with its repo.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Confirmation_SeveralRepos_ShowsTotalAndPerRepoCounts()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n"), "one", "two");
        var plan = Plan((viewModel.RepoCards[0], ["a.txt", "b.txt"]), (viewModel.RepoCards[1], ["c/"]));

        // Act
        var text = MainWindowViewModel.BuildCleanConfirmation(plan);

        // Assert
        Assert.Contains("Clean 2 repos? This permanently removes 3 files and folders:", text, StringComparison.Ordinal);
        Assert.Contains("  one: 2\n  two: 1\n", text, StringComparison.Ordinal);
        Assert.Contains("  one: a.txt\n  one: b.txt\n  two: c/\n", text, StringComparison.Ordinal);
        Assert.Contains("cannot be undone", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that when some selected repos were busy or could not be checked, the confirmation lists
    ///     them with their reasons and says that only the listed repos will be cleaned.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Confirmation_OmittedCards_ListsThemWithReasonsAndSaysOnlyListedAreCleaned()
    {
        // Arrange: one card whose dry run fails, one that is only claimed to be busy, one to clean
        var viewModel = await CreateViewModelAsync(
            new GitStub.Command("clean", "-n", Error: "fatal: nope", ExitCode: 128), "bad", "busy", "good");
        var bad = viewModel.RepoCards[0];
        var failed = await MainWindowViewModel.PrepareCleanAsync([bad], TestContext.Current.CancellationToken);
        Assert.Same(bad, Assert.Single(failed.Unchecked));
        var plan = new CleanPlan(
            [new CleanPlanItem(viewModel.RepoCards[2], ["x.txt"], [])], [viewModel.RepoCards[1]], [bad], 3);

        // Act
        var text = MainWindowViewModel.BuildCleanConfirmation(plan);

        // Assert
        Assert.Contains("Clean good?", text, StringComparison.Ordinal);
        Assert.Contains("only the repos listed above will be cleaned", text, StringComparison.Ordinal);
        Assert.Contains("  busy: busy with another operation\n", text, StringComparison.Ordinal);
        Assert.Contains("  bad: could not check: ", text, StringComparison.Ordinal);
        Assert.Contains("fatal: nope", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that when nothing can be cleaned but some repos were omitted, the message gives their
    ///     reasons instead of only saying there is nothing to clean, and that without omissions it keeps
    ///     the plain wording.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_NothingToCleanMessage_OmittedCards_GivesReasons()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n"), "one", "two");
        var plain = new CleanPlan([], [], [], 2);
        var omitted = new CleanPlan([], [viewModel.RepoCards[0]], [], 2);

        // Act
        var plainText = MainWindowViewModel.BuildNothingToCleanMessage(plain);
        var omittedText = MainWindowViewModel.BuildNothingToCleanMessage(omitted);

        // Assert
        Assert.Equal("Nothing to clean.", plainText);
        Assert.StartsWith("Nothing was cleaned: the 1 other repo has nothing to clean", omittedText, StringComparison.Ordinal);
        Assert.Contains("  one: busy with another operation\n", omittedText, StringComparison.Ordinal);
        Assert.DoesNotContain("Nothing to clean.", omittedText, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the confirmation warns when the pin file or AGENTS.md is among what would be removed,
    ///     because it is not tracked and so cannot be restored.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Confirmation_PinFileAmongEntries_WarnsItWillBeLost()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-n"), "pinned");
        var plan = Plan((viewModel.RepoCards[0], [".agentcontrol.json", "x.txt"]));

        // Act
        var text = MainWindowViewModel.BuildCleanConfirmation(plan);

        // Assert
        Assert.Contains("Warning: in pinned the pin file (.agentcontrol.json) or AGENTS.md is not tracked by Git", text, StringComparison.Ordinal);
        Assert.Contains("cannot be restored", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that cleaning a plan cleans every repo, each card refreshed and showing no badge.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Run_SelectionOfCards_CleansAll()
    {
        // Arrange
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-f", Output: "Removing x\n"), "one", "two", "three");
        var plan = Plan([.. viewModel.RepoCards.Select(card => (card, (IReadOnlyList<string>)["x"]))]);

        // Act
        await MainWindowViewModel.RunCleanAsync(plan, TestContext.Current.CancellationToken);

        // Assert
        Assert.All(viewModel.RepoCards, card =>
        {
            Assert.Equal("Cleaned.", card.StatusMessage);
            Assert.False(card.ShowErrorBadge);
            Assert.False(card.ShowBusyBadge);
        });
    }

    /// <summary>
    ///     Test that one repo that cannot be cleaned (not a repository root) shows its error badge while the
    ///     others are still cleaned.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModelClean_Run_OneRepoFails_OthersStillClean()
    {
        // Arrange: the middle repo has no .git folder, so Clean refuses it
        var viewModel = await CreateViewModelAsync(new GitStub.Command("clean", "-f", Output: "Removing x\n"), "one", "two", "three");
        Directory.Delete(Path.Combine(viewModel.RepoCards[1].RepoPath, ".git"));
        var plan = Plan([.. viewModel.RepoCards.Select(card => (card, (IReadOnlyList<string>)["x"]))]);

        // Act
        await MainWindowViewModel.RunCleanAsync(plan, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("Cleaned.", viewModel.RepoCards[0].StatusMessage);
        Assert.True(viewModel.RepoCards[1].ShowErrorBadge);
        Assert.Contains("not the root of a Git repository", viewModel.RepoCards[1].ErrorDetail, StringComparison.Ordinal);
        Assert.Equal("Cleaned.", viewModel.RepoCards[2].StatusMessage);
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
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // A stub the operating system still holds; the temp folder is cleaned up eventually
            }
        }
    }

    /// <summary>
    ///     Builds a plan of the given repos and the entries Clean would remove from each.
    /// </summary>
    /// <param name="items">The repos and their entries.</param>
    /// <returns>The plan.</returns>
    private static CleanPlan Plan(params (RepoCardViewModel Card, IReadOnlyList<string> Entries)[] items) =>
        new([.. items.Select(item => new CleanPlanItem(item.Card, item.Entries, []))], [], [], items.Length);

    /// <summary>
    ///     Creates a view model over repo folders of the given names (each with a <c>.git</c> folder) whose
    ///     git is a stub that answers the given command.
    /// </summary>
    /// <param name="clean">The stub's answer to the clean command being tested.</param>
    /// <param name="names">The repos' folder names.</param>
    /// <returns>The view model, its cards' state read.</returns>
    private Task<MainWindowViewModel> CreateViewModelAsync(GitStub.Command clean, params string[] names) =>
        CreateViewModelAsync(clean, gate: null, names);

    /// <summary>
    ///     Creates a view model over repo folders of the given names (each with a <c>.git</c> folder) whose
    ///     git is a stub that answers the given command.
    /// </summary>
    /// <param name="clean">The stub's answer to the clean command being tested.</param>
    /// <param name="gate">Runs the cards' background work, or <see langword="null"/> for the thread pool;
    ///     open while the view model is created.</param>
    /// <param name="names">The repos' folder names.</param>
    /// <returns>The view model, its cards' state read.</returns>
    private async Task<MainWindowViewModel> CreateViewModelAsync(
        GitStub.Command clean, GatedBackgroundWorkRunner? gate, params string[] names)
    {
        var stub = GitStub.Create(extraCommands: [clean]);
        _tempPaths.Add(stub.Path);
        var root = Path.Combine(Path.GetTempPath(), "agentcontrol_main_clean_" + Guid.NewGuid().ToString("N")[..12]);
        _tempPaths.Add(root);
        var settings = new AppSettings
        {
            GitExecutablePath = stub.Path,
            HasUserRepoOrder = true,
            RecentRepos =
            [
                .. names.Select(name =>
                {
                    var path = Path.Combine(root, name);
                    Directory.CreateDirectory(Path.Combine(path, ".git"));
                    return new RecentRepo { Path = path };
                })
            ]
        };
        var configDirectory = Path.Combine(root, "config");
        Directory.CreateDirectory(configDirectory);
        var viewModel = new MainWindowViewModel(settings, configDirectory: configDirectory, backgroundWork: gate);
        _viewModels.Add(viewModel);
        await Task.Run(viewModel.WhenRepoStateSettledAsync);
        return viewModel;
    }
}
