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
using DemaConsulting.AgentControl.PackageCredentials;
using DemaConsulting.AgentControl.RepoConfig;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;
using DemaConsulting.AgentControl.Tests.PackageCredentials;
using DemaConsulting.NuGet.Caching;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests that a repo card the window's background upgrade check skipped, because the card was busy with
///     an action when its turn came, is checked once that action ends when the action did not check it
///     itself - so the card shows its upgrade chip without waiting for a periodic round.
/// </summary>
/// <remarks>
///     Each test holds the card's start-up repo-state read at a <see cref="GatedBackgroundWorkRunner"/>, so
///     the window's upgrade check waits for it, starts an action that ends without a check of its own (a
///     pull with nothing to pull, a launch, a switch to the branch the repo is on), and then lets the held
///     read run while the action's own work waits at the gate: the check's turn comes while the card is
///     busy, with no timing assumption. The repo is a real clone of a local bare remote (real git, skipped
///     when git is not installed); the package source is in memory and offers a newer version.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowViewModelSkippedUpgradeCheckTests : IDisposable
{
    /// <summary>
    ///     The group the repo is in.
    /// </summary>
    private const string GroupName = "G";

    /// <summary>
    ///     The view models the test created, disposed when the test ends.
    /// </summary>
    private readonly List<MainWindowViewModel> _viewModels = [];

    /// <summary>
    ///     The folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a card busy with a group's Pull all when the start-up upgrade check reaches it, whose
    ///     pull then finds the repo already up to date, is checked once the pull ends and shows the upgrade
    ///     the source offers.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Startup_CardBusyWithUpToDatePull_IsCheckedWhenPullEnds()
    {
        // Arrange: one pinned clone, level with its remote; its start-up read is held, so the window's
        // upgrade check waits for it
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreatePinnedClone(fixture);
        var (viewModel, card, gate) = CreateViewModelWithHeldReads(repo, new FakeAgentToolProcessStarter());
        var check = viewModel.BeginUpgradeRefresh();
        await gate.FirstCall;

        // Act: Pull all starts (the card is busy waiting for its read); the read runs while the pull's
        // git is held, so the check's turn comes while the card is busy; then the pull runs and ends
        var pull = viewModel.PullAllAsync([GroupName], TestContext.Current.CancellationToken);
        var busyWhenCheckEnded = await LetCheckReachBusyCardAsync(card, gate, check);
        var summary = await pull;
        await viewModel.PendingRefresh;

        // Assert: the check skipped the busy card; the pull changed nothing, and the card was checked
        // once the pull ended
        Assert.True(busyWhenCheckEnded);
        Assert.Equal(1, summary.UpToDate);
        Assert.True(card.IsUpgradeAvailable);
        Assert.Equal("1.1.0", card.LatestAvailableVersion);
    }

    /// <summary>
    ///     Test that a card busy with a launch when the start-up upgrade check reaches it is checked once
    ///     the launch ends and shows the upgrade the source offers.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Startup_CardBusyWithLaunch_IsCheckedWhenLaunchEnds()
    {
        // Arrange: one pinned clone with its agent files installed (all four managed folders, not
        // committed), so the launch reads no package source; its start-up read is held
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreatePinnedClone(fixture);
        foreach (var folder in new[] { "agents", "standards", "templates", "skills" })
        {
            var path = Path.Combine(repo, ".github", folder);
            Directory.CreateDirectory(path);
            await File.WriteAllTextAsync(Path.Combine(path, "README.md"), folder, TestContext.Current.CancellationToken);
        }

        var starter = new FakeAgentToolProcessStarter();
        var (viewModel, card, gate) = CreateViewModelWithHeldReads(repo, starter);
        var check = viewModel.BeginUpgradeRefresh();
        await gate.FirstCall;

        // Act: the user launches (the card is busy waiting for its read); the read runs while the
        // launch's own look at the disk is held, so the check's turn comes while the card is busy
        var launch = card.LaunchCommand.ExecuteAsync();
        var busyWhenCheckEnded = await LetCheckReachBusyCardAsync(card, gate, check);
        await launch;
        await viewModel.PendingRefresh;

        // Assert: the check skipped the busy card; the tool was started, and the card was checked once
        // the launch ended
        Assert.True(busyWhenCheckEnded);
        Assert.Single(starter.Started);
        Assert.True(card.IsUpgradeAvailable);
        Assert.Equal("1.1.0", card.LatestAvailableVersion);
    }

    /// <summary>
    ///     Test that a card busy with a group's Switch branch when the start-up upgrade check reaches it,
    ///     whose repo is on that branch already, is checked once the switch ends and shows the upgrade the
    ///     source offers.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Startup_CardBusyWithGroupSwitchToCurrentBranch_IsCheckedWhenSwitchEnds()
    {
        // Arrange: one pinned clone on main; its start-up read is held
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreatePinnedClone(fixture);
        var (viewModel, card, gate) = CreateViewModelWithHeldReads(repo, new FakeAgentToolProcessStarter());
        var check = viewModel.BeginUpgradeRefresh();
        await gate.FirstCall;

        // Act: the group is switched to main (the card is busy waiting for its read); the read runs while
        // the switch's git is held, so the check's turn comes while the card is busy
        var switching = viewModel.SwitchBranchAllAsync([GroupName], "main", TestContext.Current.CancellationToken);
        var busyWhenCheckEnded = await LetCheckReachBusyCardAsync(card, gate, check);
        var summary = await switching;
        await viewModel.PendingRefresh;

        // Assert: the check skipped the busy card; the repo was on main already, and the card was checked
        // once the switch ended
        Assert.True(busyWhenCheckEnded);
        Assert.Equal(1, summary.AlreadyOn);
        Assert.True(card.IsUpgradeAvailable);
        Assert.Equal("1.1.0", card.LatestAvailableVersion);
    }

    /// <summary>
    ///     Test that the check a card owes once its action has ended never opens the sign-in dialog: against
    ///     a NuGet server that needs a sign-in, the resumed check ends with the card's "Sign-in needed" and
    ///     the user is not asked.
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Startup_CardBusyWithUpToDatePull_ResumedCheckNeverAsksForSignIn()
    {
        // Arrange: a feed that needs a sign-in, a prompt that would answer it, and one pinned clone whose
        // start-up read is held, so the window's upgrade check waits for it
        await using var feed = await MockNuGetFeed.StartAsync();
        feed.AddPackage("contoso-agents", "1.0.0");
        feed.AddPackage("contoso-agents", "1.1.0");
        feed.RequiredUser = "svc-agents";
        feed.RequiredPassword = "resumed-check-pw-3319";
        var prompt = new FakeCredentialPrompt();
        prompt.EnqueueAnswer(new NuGetCredential("svc-agents", "resumed-check-pw-3319"));
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreatePinnedClone(fixture);
        var source = new PackageSourceDefinition
        {
            Alias = "Feed",
            Type = PackageSourceType.NuGet,
            Location = feed.IndexUrl,
            PackageIds = ["contoso-agents"],
            AllowInsecureHttp = true
        };
        var (viewModel, card, gate) = CreateViewModelWithHeldReads(
            repo,
            new FakeAgentToolProcessStarter(),
            source,
            new PackageCredentialContext(new SessionCredentialStore(), prompt));
        var check = viewModel.BeginUpgradeRefresh();
        await gate.FirstCall;

        // Act: Pull all starts, the check skips the busy card, then the pull ends and the card is checked
        var pull = viewModel.PullAllAsync([GroupName], TestContext.Current.CancellationToken);
        var busyWhenCheckEnded = await LetCheckReachBusyCardAsync(card, gate, check);
        var unauthorizedBeforeResume = feed.UnauthorizedCount;
        await pull;
        await viewModel.PendingRefresh;

        // Assert: the resumed check reached the server and was refused, the card says a sign-in is needed,
        // and the user was never asked
        Assert.True(busyWhenCheckEnded);
        Assert.Equal(0, unauthorizedBeforeResume);
        Assert.True(feed.UnauthorizedCount > 0);
        Assert.True(card.SourceNeedsSignIn);
        Assert.False(card.IsUpgradeAvailable);
        Assert.Equal(0, prompt.AskCount);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var viewModel in _viewModels)
        {
            viewModel.CloseAsync().GetAwaiter().GetResult();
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
    ///     Waits until the action has made the card busy, lets the held start-up read run while holding the
    ///     action's next piece of work, waits for the window's upgrade check to end, then lets the action run.
    /// </summary>
    /// <param name="card">The card the action runs on.</param>
    /// <param name="gate">The gate holding the card's start-up read.</param>
    /// <param name="check">The window's upgrade check.</param>
    /// <returns>Whether the card was busy when the check ended.</returns>
    /// <exception cref="TimeoutException">Thrown when the card does not become busy, or the check does not
    ///     end, within 30 seconds.</exception>
    private static async Task<bool> LetCheckReachBusyCardAsync(
        RepoCardViewModel card, GatedBackgroundWorkRunner gate, Task check)
    {
        await WaitUntilAsync(() => card.IsBusy);
        gate.ReleaseHeldAndClose();
        await check.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var busy = card.IsBusy;
        gate.Release();
        return busy;
    }

    /// <summary>
    ///     Waits until a condition holds.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes once the condition holds.</returns>
    /// <exception cref="TimeoutException">Thrown when the condition does not hold within 30 seconds.</exception>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition did not hold within 30 seconds.");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    ///     Publishes <c>main</c> on the fixture's remote with a pin of <c>contoso-agents</c> 1.0.0 (a pin
    ///     without a files identity) and clones it, so the clone is clean and level with its remote.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The clone's path.</returns>
    private string CreatePinnedClone(GitRepositoryFixture fixture)
    {
        var scratch = CreateTempDirectory();
        RepoPinStore.Save(scratch, new RepoPin { PackageName = "contoso-agents", Version = "1.0.0" });
        fixture.Commit(
            new Dictionary<string, string>
            {
                ["first.txt"] = "first",
                [".agentcontrol.json"] = File.ReadAllText(Path.Combine(scratch, ".agentcontrol.json"))
            },
            "First");
        fixture.Push();
        fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");

        var clone = Path.Combine(fixture.Root, "repo");
        fixture.Git(fixture.Root, "clone", "-q", "-b", "main", fixture.RemotePath, clone);
        return clone;
    }

    /// <summary>
    ///     Creates a view model over the repo, in group <see cref="GroupName"/>, whose only source is an
    ///     in-memory feed offering <c>contoso-agents</c> 1.0.0 and 1.1.0, whose agent tool is a custom
    ///     command started by <paramref name="starter"/>, and whose background work is held at a closed gate
    ///     (so the card's start-up read waits).
    /// </summary>
    /// <param name="repo">The repo's folder.</param>
    /// <param name="starter">Records the launches instead of starting a process.</param>
    /// <param name="source">The only package source, or <see langword="null"/> for the in-memory feed.</param>
    /// <param name="credentials">The credential facilities, or <see langword="null"/> for the default.</param>
    /// <returns>The view model, the repo's card and the gate.</returns>
    private (MainWindowViewModel ViewModel, RepoCardViewModel Card, GatedBackgroundWorkRunner Gate) CreateViewModelWithHeldReads(
        string repo,
        FakeAgentToolProcessStarter starter,
        PackageSourceDefinition? source = null,
        PackageCredentialContext? credentials = null)
    {
        var feed = new FakePackageSourceProvider("Feed", ("contoso-agents", "1.0.0"), ("contoso-agents", "1.1.0"));
        var gate = new GatedBackgroundWorkRunner();
        var settings = new AppSettings
        {
            HasUserRepoOrder = true,
            LaunchProfiles = LaunchProfileTestData.CustomCommand("my-agent"),
            Sources = [source ?? new PackageSourceDefinition { Alias = feed.Alias, Type = PackageSourceType.Zip, Location = "unused" }],
            RecentRepos = [new RecentRepo { Path = repo, GroupName = GroupName }]
        };
        settings.RepairGroupSettings();
        var viewModel = new MainWindowViewModel(
            settings,
            configDirectory: CreateTempDirectory(),
            registryFactory: source is null ? _ => new PackageSourceRegistry(settings.Sources, _ => feed) : null,
            credentials: credentials,
            processStarter: starter,
            shellDetector: FakeAgentToolProcessStarter.CreateShellDetector(),
            backgroundWork: gate);
        _viewModels.Add(viewModel);
        return (viewModel, viewModel.RepoCards[0], gate);
    }

    /// <summary>
    ///     Creates a unique temporary directory removed when the test ends.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_skipped_check_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
