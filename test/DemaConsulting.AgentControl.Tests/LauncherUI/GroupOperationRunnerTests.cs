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
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for <see cref="GroupOperationRunner"/>: running a card's part on every card with the
///     progress and Cancel in the global progress strip, isolating a card's failure, stopping, the shared
///     source-read scope, the clean plan and run, the three group operations, and the wording of the
///     summaries.
/// </summary>
/// <remarks>
///     The orchestration is tested with stand-in card parts (delegates held by task sources the test
///     completes), so nothing waits on a timer and no git runs; Pull all, Refresh and Switch branch are
///     run through their internal seams with such parts, one of them on a stand-in UI thread (a dedicated
///     thread with its own synchronization context) to show the strip is changed only there. The clean
///     plan and run use real cards over empty folders with a <c>.git</c> folder whose git is a stub
///     script (see <see cref="GitStub"/>) that answers <c>clean -n</c> and <c>clean -f</c> with canned
///     text. The shared source reads use a <see cref="FakePackageSourceProvider"/> to count reads of a
///     source.
/// </remarks>
[Collection("RealProcess")]
public sealed class GroupOperationRunnerTests : IDisposable
{
    /// <summary>
    ///     How the stand-in operation of these tests shows in the strip.
    /// </summary>
    private static readonly GroupOperationProgress TestProgress = new(
        "Testing", new GlobalProgressCancelDescription("Cancel testing repositories", "Stop testing"));

    /// <summary>
    ///     A failure message that carries a secret in a URL's user information, which a summary must never
    ///     show.
    /// </summary>
    private const string SecretFailureMessage = "Could not reach https://user:hunter2@example.com/repo.git";

    /// <summary>
    ///     The files and folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a "Pull all" shows "Pulling {n} repositories..." with the Cancel button named "Cancel
    ///     pulling repositories" while its cards run, then counts every outcome and lists the skipped,
    ///     failed and canceled repos in card order with their reasons, a card whose part threw being
    ///     failed with its reason redacted.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PullAll_StandInParts_ShowsPullingAndCountsEveryOutcome()
    {
        // Arrange: one card per outcome, all held until the test has looked at the strip
        var (runner, strip) = CreateRunner();
        var cards = new[]
        {
            CreateBareCard("pulled"), CreateBareCard("current"), CreateBareCard("no-upstream"),
            CreateBareCard("broken"), CreateBareCard("late"),
        };
        var outcomes = new Dictionary<string, PullAllCardResult>
        {
            ["pulled"] = new(PullAllCardKind.Pulled, string.Empty),
            ["current"] = new(PullAllCardKind.UpToDate, string.Empty),
            ["no-upstream"] = new(PullAllCardKind.Skipped, "No upstream branch."),
            ["late"] = new(PullAllCardKind.Canceled, "Canceled before it started."),
        };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act: start, look at the strip, then let every card end
        var running = runner.RunPullAllAsync(
            cards,
            async (card, _) =>
            {
                await release.Task;
                return card.RepoName == "broken" ? throw new InvalidOperationException(SecretFailureMessage) : outcomes[card.RepoName];
            },
            TestContext.Current.CancellationToken);
        var textAtStart = strip.Text;
        var cancelName = strip.CancelAccessibleName;
        release.SetResult();
        var summary = await running;

        // Assert: the strip's wording, the counts, and the problems in card order with redacted reasons
        Assert.Equal("Pulling 5 repositories... (0 of 5)", textAtStart);
        Assert.Equal("Cancel pulling repositories", cancelName);
        Assert.False(strip.IsActive);
        Assert.Equal((1, 1, 1, 1, 1), (summary.Pulled, summary.UpToDate, summary.Skipped, summary.Failed, summary.Canceled));
        Assert.Equal(["no-upstream", "broken", "late"], summary.Problems.Select(problem => problem.RepoName));
        Assert.Equal(
            [PullAllCardKind.Skipped, PullAllCardKind.Failed, PullAllCardKind.Canceled],
            summary.Problems.Select(problem => problem.Kind));
        Assert.Equal("No upstream branch.", summary.Problems[0].Reason);
        Assert.Contains("example.com", summary.Problems[1].Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", summary.Problems[1].Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", summary.ToText(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the summary of a "Pull all" with more than ten problems lists the first ten in card
    ///     order and says how many more there are.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PullAll_TwelveSkipped_SummaryListsFirstTen()
    {
        // Arrange
        var (runner, _) = CreateRunner();
        var cards = CreateNumberedCards(12);

        // Act
        var summary = await runner.RunPullAllAsync(
            cards,
            (_, _) => Task.FromResult(new PullAllCardResult(PullAllCardKind.Skipped, "No upstream branch.")),
            TestContext.Current.CancellationToken);
        var text = summary.ToText();

        // Assert
        Assert.Equal(12, summary.Problems.Count);
        AssertListsFirstTenOfTwelve(text, "No upstream branch.");
    }

    /// <summary>
    ///     Test that a group's "Refresh" shows "Refreshing {n} repositories..." with the Cancel button named
    ///     "Cancel refreshing repositories", gives every card the same shared source-read round inside one
    ///     scope at the owner, then counts every outcome and lists the repos not refreshed in card order with
    ///     their reasons, a card whose part threw being failed with its reason redacted.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RefreshAll_StandInParts_ShowsRefreshingAndCountsEveryOutcome()
    {
        // Arrange: one card per outcome, all held until the test has looked at the strip
        var strip = new GlobalProgressViewModel();
        var scopes = 0;
        var runner = new GroupOperationRunner(strip, new PackageVersionCache(), () =>
        {
            scopes++;
            return new SourceFailureMemo();
        }, _ => { });
        var cards = new[] { CreateBareCard("fresh"), CreateBareCard("busy"), CreateBareCard("broken"), CreateBareCard("late") };
        var outcomes = new Dictionary<string, RefreshAllCardResult>
        {
            ["fresh"] = new(RefreshAllCardKind.Refreshed, string.Empty),
            ["busy"] = new(RefreshAllCardKind.Skipped, "Busy with another operation."),
            ["late"] = new(RefreshAllCardKind.Canceled, "Canceled before it started."),
        };
        var rounds = new HashSet<PackageSourceReadRound>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act: start, look at the strip, then let every card end
        var running = runner.RunRefreshAllAsync(
            cards,
            async (card, round, _) =>
            {
                lock (rounds)
                {
                    rounds.Add(round);
                }

                await release.Task;
                return card.RepoName == "broken" ? throw new InvalidOperationException(SecretFailureMessage) : outcomes[card.RepoName];
            },
            TestContext.Current.CancellationToken);
        var textAtStart = strip.Text;
        var cancelName = strip.CancelAccessibleName;
        release.SetResult();
        var summary = await running;

        // Assert: the strip's wording, one shared round, the counts, and the problems in card order
        Assert.Equal("Refreshing 4 repositories... (0 of 4)", textAtStart);
        Assert.Equal("Cancel refreshing repositories", cancelName);
        Assert.False(strip.IsActive);
        Assert.Equal(1, scopes);
        Assert.Single(rounds);
        Assert.Equal((1, 1, 1, 1), (summary.Refreshed, summary.Skipped, summary.Failed, summary.Canceled));
        Assert.True(summary.HasProblems);
        Assert.Equal(["busy", "broken", "late"], summary.Problems.Select(problem => problem.RepoName));
        Assert.Equal(
            [RefreshAllCardKind.Skipped, RefreshAllCardKind.Failed, RefreshAllCardKind.Canceled],
            summary.Problems.Select(problem => problem.Kind));
        Assert.Equal("Busy with another operation.", summary.Problems[0].Reason);
        Assert.Contains("example.com", summary.Problems[1].Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", summary.ToText(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the summary of a group's "Refresh" with more than ten problems lists the first ten in
    ///     card order and says how many more there are.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RefreshAll_TwelveFailed_SummaryListsFirstTen()
    {
        // Arrange
        var (runner, _) = CreateRunner();
        var cards = CreateNumberedCards(12);

        // Act
        var summary = await runner.RunRefreshAllAsync(
            cards,
            (_, _, _) => Task.FromResult(new RefreshAllCardResult(RefreshAllCardKind.Failed, "Refresh failed.")),
            TestContext.Current.CancellationToken);
        var text = summary.ToText();

        // Assert
        Assert.Equal(12, summary.Problems.Count);
        AssertListsFirstTenOfTwelve(text, "Refresh failed.");
    }

    /// <summary>
    ///     Test that a group's "Switch branch" shows "Switching {n} repositories..." with the Cancel button
    ///     named "Cancel switching repositories", gives every card the same shared source-read round, then
    ///     counts every outcome under the branch's name and lists the skipped, failed and canceled repos in
    ///     card order with their reasons, a card whose part threw being failed with its reason redacted.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_SwitchBranchAll_StandInParts_ShowsSwitchingAndCountsEveryOutcome()
    {
        // Arrange: one card per outcome, all held until the test has looked at the strip
        var (runner, strip) = CreateRunner();
        var cards = new[]
        {
            CreateBareCard("switched"), CreateBareCard("there"), CreateBareCard("dirty"),
            CreateBareCard("broken"), CreateBareCard("late"),
        };
        var outcomes = new Dictionary<string, SwitchBranchAllCardResult>
        {
            ["switched"] = new(SwitchBranchAllCardKind.Switched, string.Empty),
            ["there"] = new(SwitchBranchAllCardKind.AlreadyOn, string.Empty),
            ["dirty"] = new(SwitchBranchAllCardKind.Skipped, "Uncommitted changes."),
            ["late"] = new(SwitchBranchAllCardKind.Canceled, "Canceled before it started."),
        };
        var rounds = new HashSet<PackageSourceReadRound>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act: start, look at the strip, then let every card end
        var running = runner.RunSwitchBranchAllAsync(
            cards,
            "main",
            async (card, round, _) =>
            {
                lock (rounds)
                {
                    rounds.Add(round);
                }

                await release.Task;
                return card.RepoName == "broken" ? throw new InvalidOperationException(SecretFailureMessage) : outcomes[card.RepoName];
            },
            TestContext.Current.CancellationToken);
        var textAtStart = strip.Text;
        var cancelName = strip.CancelAccessibleName;
        release.SetResult();
        var summary = await running;

        // Assert: the strip's wording, one shared round, the counts, and the problems in card order
        Assert.Equal("Switching 5 repositories... (0 of 5)", textAtStart);
        Assert.Equal("Cancel switching repositories", cancelName);
        Assert.False(strip.IsActive);
        Assert.Single(rounds);
        Assert.Equal("main", summary.BranchName);
        Assert.Equal(
            (1, 1, 1, 1, 1),
            (summary.Switched, summary.AlreadyOn, summary.Skipped, summary.Failed, summary.Canceled));
        Assert.True(summary.HasProblems);
        Assert.Equal(["dirty", "broken", "late"], summary.Problems.Select(problem => problem.RepoName));
        Assert.Equal(
            [SwitchBranchAllCardKind.Skipped, SwitchBranchAllCardKind.Failed, SwitchBranchAllCardKind.Canceled],
            summary.Problems.Select(problem => problem.Kind));
        Assert.Equal("Uncommitted changes.", summary.Problems[0].Reason);
        Assert.Contains("example.com", summary.Problems[1].Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", summary.ToText(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the summary of a group's "Switch branch" with more than ten problems lists the first ten
    ///     in card order and says how many more there are.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_SwitchBranchAll_TwelveSkipped_SummaryListsFirstTen()
    {
        // Arrange
        var (runner, _) = CreateRunner();
        var cards = CreateNumberedCards(12);

        // Act
        var summary = await runner.RunSwitchBranchAllAsync(
            cards,
            "main",
            (_, _, _) => Task.FromResult(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Skipped, "No such branch.")),
            TestContext.Current.CancellationToken);
        var text = summary.ToText();

        // Assert
        Assert.Equal(12, summary.Problems.Count);
        AssertListsFirstTenOfTwelve(text, "No such branch.");
    }

    /// <summary>
    ///     Test that the strip is only ever reported to on the thread of the caller's synchronization
    ///     context (the UI thread in the application), even when every card's part finishes on a
    ///     thread-pool thread.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PullAll_PartsFinishOffTheUiThread_ReportsToTheStripOnTheUiThread()
    {
        // Arrange: a stand-in UI thread with its own synchronization context, and a strip that records the
        // thread of every change
        using var uiThread = new SingleThreadSynchronizationContext();
        var (runner, strip) = CreateRunner();
        var cards = new[] { CreateBareCard("one"), CreateBareCard("two"), CreateBareCard("three") };
        var stripThreads = new List<int>();
        var partThreads = new List<int>();
        strip.PropertyChanged += (_, _) =>
        {
            lock (stripThreads)
            {
                stripThreads.Add(Environment.CurrentManagedThreadId);
            }
        };

        // Act: run the pull on the stand-in UI thread; each part ends on a thread-pool thread
        var summary = await uiThread.RunAsync(() => runner.RunPullAllAsync(
            cards,
            async (_, token) =>
            {
                await Task.Run(() => { }, token).ConfigureAwait(false);
                lock (partThreads)
                {
                    partThreads.Add(Environment.CurrentManagedThreadId);
                }

                return new PullAllCardResult(PullAllCardKind.Pulled, string.Empty);
            },
            TestContext.Current.CancellationToken));

        // Assert: the parts ended off the UI thread, yet every change of the strip was made on it
        Assert.Equal(3, summary.Pulled);
        Assert.Equal(3, partThreads.Count);
        Assert.DoesNotContain(uiThread.ThreadId, partThreads);
        Assert.NotEmpty(stripThreads);
        Assert.All(stripThreads, threadId => Assert.Equal(uiThread.ThreadId, threadId));
    }

    /// <summary>
    ///     Test that an operation runs on every card at once, shows "{verb} {n} repositories... ({k} of
    ///     {n})" with a named Cancel button in the strip, counting each card as it finishes, removes the
    ///     strip entry when every card has finished, and returns the results in card order.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithProgress_ShowsCountWithCancelAndEndsWhenEveryCardFinished()
    {
        // Arrange: two cards whose parts are held until the test releases them
        var (runner, strip) = CreateRunner();
        var cards = new[] { CreateBareCard("one"), CreateBareCard("two") };
        var parts = cards.ToDictionary(card => card, _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously));
        var started = 0;

        // Act: start, and observe the strip while both parts are held
        var running = runner.RunWithProgressAsync(
            cards,
            TestProgress,
            (card, _) =>
            {
                Interlocked.Increment(ref started);
                return parts[card].Task;
            },
            ex => ex.Message,
            () => "refused",
            TestContext.Current.CancellationToken);
        var startedTogether = Volatile.Read(ref started);
        var activeAtStart = strip.IsActive;
        var cancelableAtStart = strip.CanCancel;
        var textAtStart = strip.Text;
        var cancelName = strip.CancelAccessibleName;

        // Act: the second card finishes first, then the first
        parts[cards[1]].SetResult("second");
        await WaitUntilAsync(() => strip.Text.Contains("(1 of 2)", StringComparison.Ordinal));
        parts[cards[0]].SetResult("first");
        var results = await running;

        // Assert: both started at once; the strip counted and named its Cancel; it ended; card order kept
        Assert.Equal(2, startedTogether);
        Assert.True(activeAtStart);
        Assert.True(cancelableAtStart);
        Assert.Equal("Testing 2 repositories... (0 of 2)", textAtStart);
        Assert.Equal("Cancel testing repositories", cancelName);
        Assert.False(strip.IsActive);
        Assert.Equal(["first", "second"], results.Select(result => result.Result));
        Assert.Equal(cards, results.Select(result => result.Card));
    }

    /// <summary>
    ///     Test that the strip's Cancel button cancels the token every card's part was given.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithProgress_CancelInStrip_CancelsEveryCardsToken()
    {
        // Arrange: three cards whose parts wait until their token is canceled
        var (runner, strip) = CreateRunner();
        var cards = new[] { CreateBareCard("one"), CreateBareCard("two"), CreateBareCard("three") };
        var running = runner.RunWithProgressAsync(cards, TestProgress, WaitForCancelAsync, ex => ex.Message, () => "refused", TestContext.Current.CancellationToken);

        // Act
        strip.CancelCommand.Execute(null);
        var results = await running;

        // Assert
        Assert.All(results, result => Assert.Equal("canceled", result.Result));
        Assert.False(strip.IsActive);
    }

    /// <summary>
    ///     Test that the caller's token cancels the token every card's part was given.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithProgress_CallerCancels_CancelsEveryCardsToken()
    {
        // Arrange
        var (runner, _) = CreateRunner();
        var cards = new[] { CreateBareCard("one"), CreateBareCard("two") };
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var running = runner.RunWithProgressAsync(cards, TestProgress, WaitForCancelAsync, ex => ex.Message, () => "refused", caller.Token);

        // Act
        await caller.CancelAsync();
        var results = await running;

        // Assert
        Assert.All(results, result => Assert.Equal("canceled", result.Result));
    }

    /// <summary>
    ///     Test that stopping the runner (the window closing) cancels every operation that is going, and
    ///     that the strip reports no progress for it afterwards.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_Stop_CancelsRunningOperationsAndReportsNoMoreProgress()
    {
        // Arrange: two operations going at once on a stand-in UI thread, like the application's
        // dispatcher, so every continuation runs on that one thread in order
        using var uiThread = new SingleThreadSynchronizationContext();
        var (runner, strip) = CreateRunner();
        var textsAfterStop = new List<string>();

        // Act: the window closes while both operations wait; the strip is watched from the stop on
        var results = await uiThread.RunAsync(async () =>
        {
            var first = runner.RunWithProgressAsync(
                [CreateBareCard("one"), CreateBareCard("two")], TestProgress, WaitForCancelAsync, ex => ex.Message, () => "refused",
                TestContext.Current.CancellationToken);
            var second = runner.RunWithProgressAsync(
                [CreateBareCard("three")], TestProgress, WaitForCancelAsync, ex => ex.Message, () => "refused",
                TestContext.Current.CancellationToken);
            strip.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(GlobalProgressViewModel.Text))
                {
                    textsAfterStop.Add(strip.Text);
                }
            };
            runner.Stop();
            return (await first).Concat(await second).ToList();
        });

        // Assert: every card's part saw its token canceled, no finished card was counted after the stop,
        // and the strip is idle again
        Assert.Equal(3, results.Count);
        Assert.All(results, result => Assert.Equal("canceled", result.Result));
        Assert.DoesNotContain(textsAfterStop, text => text.Contains("(1 of", StringComparison.Ordinal) || text.Contains("(2 of", StringComparison.Ordinal));
        Assert.False(strip.IsActive);
    }

    /// <summary>
    ///     Test that an operation started after the runner was stopped (the window closed) is refused: the
    ///     strip shows nothing for it, no card's part runs, and every card ends with the canceled result.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_Stop_OperationStartedAfterwards_IsRefusedWithoutProgressOrCardParts()
    {
        // Arrange: a runner stopped on a stand-in UI thread, like the application's dispatcher, with the
        // strip watched from the stop on
        using var uiThread = new SingleThreadSynchronizationContext();
        var (runner, strip) = CreateRunner();
        var stripChanges = new List<string?>();
        var partsRun = 0;

        // Act: stop, then start an operation on the same thread
        var results = await uiThread.RunAsync(async () =>
        {
            strip.PropertyChanged += (_, e) => stripChanges.Add(e.PropertyName);
            runner.Stop();
            return await runner.RunWithProgressAsync(
                [CreateBareCard("one"), CreateBareCard("two")],
                TestProgress,
                (_, _) =>
                {
                    Interlocked.Increment(ref partsRun);
                    return Task.FromResult("ran");
                },
                ex => ex.Message,
                () => "refused",
                TestContext.Current.CancellationToken);
        });

        // Assert: refused - nothing in the strip, no part run, every card canceled in card order
        Assert.Empty(stripChanges);
        Assert.False(strip.IsActive);
        Assert.False(strip.HasCancelableOperation);
        Assert.Equal(0, Volatile.Read(ref partsRun));
        Assert.Equal(["one", "two"], results.Select(result => result.Card.RepoName));
        Assert.All(results, result => Assert.Equal("refused", result.Result));
    }

    /// <summary>
    ///     Test that "Pull all", a group's "Refresh" and a group's "Switch branch" started after the runner
    ///     was stopped run no card's part, count every card canceled, and leave the cached listings alone.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_Stop_GroupOperationsStartedAfterwards_CountEveryCardCanceled()
    {
        // Arrange: a stopped runner over a cached listing, and parts that count their calls
        var (provider, registry, cache) = await CreateCachedListingAsync();
        var strip = new GlobalProgressViewModel();
        var runner = new GroupOperationRunner(strip, cache, () => new SourceFailureMemo(), _ => { });
        var cards = new[] { CreateBareCard("one"), CreateBareCard("two") };
        var partsRun = 0;
        runner.Stop();

        // Act
        var pull = await runner.RunPullAllAsync(
            cards,
            (_, _) =>
            {
                Interlocked.Increment(ref partsRun);
                return Task.FromResult(new PullAllCardResult(PullAllCardKind.Pulled, string.Empty));
            },
            TestContext.Current.CancellationToken);
        var refresh = await runner.RunRefreshAllAsync(
            cards,
            (_, _, _) =>
            {
                Interlocked.Increment(ref partsRun);
                return Task.FromResult(new RefreshAllCardResult(RefreshAllCardKind.Refreshed, string.Empty));
            },
            TestContext.Current.CancellationToken);
        var switched = await runner.RunSwitchBranchAllAsync(
            cards,
            "main",
            (_, _, _) =>
            {
                Interlocked.Increment(ref partsRun);
                return Task.FromResult(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Switched, string.Empty));
            },
            TestContext.Current.CancellationToken);
        var callsBefore = provider.ListVersionsCalls;
        await cache.GetVersionsDescendingAsync(registry, "Feed", "pkg", TestContext.Current.CancellationToken);

        // Assert: no part ran, every card canceled, nothing shown, the listing still answered from the cache
        Assert.Equal(0, Volatile.Read(ref partsRun));
        Assert.Equal((0, 0, 0, 0, 2), (pull.Pulled, pull.UpToDate, pull.Skipped, pull.Failed, pull.Canceled));
        Assert.All(pull.Problems, problem => Assert.Equal((PullAllCardKind.Canceled, "Canceled."), (problem.Kind, problem.Reason)));
        Assert.Equal((0, 0, 0, 2), (refresh.Refreshed, refresh.Skipped, refresh.Failed, refresh.Canceled));
        Assert.All(refresh.Problems, problem => Assert.Equal((RefreshAllCardKind.Canceled, "Canceled."), (problem.Kind, problem.Reason)));
        Assert.Equal(
            (0, 0, 0, 0, 2),
            (switched.Switched, switched.AlreadyOn, switched.Skipped, switched.Failed, switched.Canceled));
        Assert.All(switched.Problems, problem => Assert.Equal((SwitchBranchAllCardKind.Canceled, "Canceled."), (problem.Kind, problem.Reason)));
        Assert.False(strip.IsActive);
        Assert.Equal(callsBefore, provider.ListVersionsCalls);
    }

    /// <summary>
    ///     Test that operations whose continuations end on different threads at once (a caller without a
    ///     single-threaded synchronization context) leave the strip and the runner consistent: every
    ///     operation ends with its cards' results and the strip goes idle, however the ends interleave.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithProgress_OperationsEndOnDifferentThreads_StripStaysConsistent()
    {
        // Arrange: many one-card operations whose parts all end together on thread-pool threads
        var (runner, strip) = CreateRunner();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var operations = Enumerable.Range(0, 64)
            .Select(index => Task.Run(
                () => runner.RunWithProgressAsync(
                    [CreateBareCard($"card{index}")],
                    TestProgress,
                    async (_, _) =>
                    {
                        Interlocked.Increment(ref started);
                        await release.Task.ConfigureAwait(false);
                        return "done";
                    },
                    ex => ex.Message,
                    () => "refused",
                    TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken))
            .ToList();

        // Act: once every operation has started (an operation started after the stop would be refused),
        // release every part at once, and stop the runner while the operations end
        await WaitUntilAsync(() => Volatile.Read(ref started) == operations.Count);
        release.SetResult();
        runner.Stop();
        var results = await Task.WhenAll(operations);

        // Assert
        Assert.All(results, result => Assert.Equal("done", Assert.Single(result).Result));
        Assert.False(strip.IsActive);
        Assert.False(strip.HasCancelableOperation);
    }

    /// <summary>
    ///     Test that a card whose part throws gets the described failure as its result while the other
    ///     cards' parts still run to their end, and the failing card still counts towards the strip.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithProgress_OneCardThrows_GetsDescribedFailureAndOthersComplete()
    {
        // Arrange
        var (runner, strip) = CreateRunner();
        var cards = new[] { CreateBareCard("one"), CreateBareCard("broken"), CreateBareCard("three") };
        var stripTexts = new List<string>();
        strip.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GlobalProgressViewModel.Text))
            {
                stripTexts.Add(strip.Text);
            }
        };

        // Act
        var results = await runner.RunWithProgressAsync(
            cards,
            TestProgress,
            (card, _) => card.RepoName == "broken"
                ? throw new InvalidOperationException("boom")
                : Task.FromResult("done"),
            ex => $"failed: {ex.Message}",
            () => "refused",
            TestContext.Current.CancellationToken);

        // Assert: the failing card counted too, so the strip reached "3 of 3"
        Assert.Equal(["done", "failed: boom", "done"], results.Select(result => result.Result));
        Assert.Contains("Testing 3 repositories... (3 of 3)", stripTexts);
        Assert.False(strip.IsActive);
    }

    /// <summary>
    ///     Test that an operation that reads the package sources begins one source-read scope at the owner
    ///     before anything else, gives the round the scope's memo, drops the cached listings once when
    ///     there is a card, and ends the scope with the same memo.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithSharedSourceReads_BeginsOneScopeDropsListingsOnceAndEndsIt()
    {
        // Arrange: a cached listing, and the owner's scope delegates recording their calls
        var (provider, registry, cache) = await CreateCachedListingAsync();
        var begun = new List<SourceFailureMemo>();
        var ended = new List<SourceFailureMemo>();
        var runner = new GroupOperationRunner(
            new GlobalProgressViewModel(),
            cache,
            () =>
            {
                var memo = new SourceFailureMemo();
                begun.Add(memo);
                return memo;
            },
            ended.Add);
        var callsBefore = provider.ListVersionsCalls;

        // Act: the operation reads the listing twice inside its round
        var memoSeen = await runner.RunWithSharedSourceReadsAsync([CreateBareCard("one")], async round =>
        {
            Assert.Single(begun);
            Assert.Empty(ended);
            await cache.GetVersionsDescendingAsync(registry, "Feed", "pkg", TestContext.Current.CancellationToken, round.Failures);
            await cache.GetVersionsDescendingAsync(registry, "Feed", "pkg", TestContext.Current.CancellationToken, round.Failures);
            return round.Failures;
        });

        // Assert: one scope, the round used its memo, the listing was dropped once and read again once
        Assert.Same(Assert.Single(begun), memoSeen);
        Assert.Same(memoSeen, Assert.Single(ended));
        Assert.Equal(callsBefore + 1, provider.ListVersionsCalls);
    }

    /// <summary>
    ///     Test that an operation over no card keeps the cached listings.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithSharedSourceReads_NoCards_KeepsTheCachedListings()
    {
        // Arrange
        var (provider, registry, cache) = await CreateCachedListingAsync();
        var runner = new GroupOperationRunner(new GlobalProgressViewModel(), cache, () => new SourceFailureMemo(), _ => { });
        var callsBefore = provider.ListVersionsCalls;

        // Act
        await runner.RunWithSharedSourceReadsAsync([], async round =>
            await cache.GetVersionsDescendingAsync(registry, "Feed", "pkg", TestContext.Current.CancellationToken, round.Failures));

        // Assert: answered from the cache
        Assert.Equal(callsBefore, provider.ListVersionsCalls);
    }

    /// <summary>
    ///     Test that the source-read scope is ended even when the operation throws.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunWithSharedSourceReads_OperationThrows_StillEndsTheScope()
    {
        // Arrange
        var ended = 0;
        var runner = new GroupOperationRunner(
            new GlobalProgressViewModel(), new PackageVersionCache(), () => new SourceFailureMemo(), _ => ended++);

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunWithSharedSourceReadsAsync<int>(
            [CreateBareCard("one")], _ => throw new InvalidOperationException("boom")));

        // Assert
        Assert.Equal(1, ended);
    }

    /// <summary>
    ///     Test that every card is asked, and that the plan holds the repos that have something to remove
    ///     with their entries and total.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PrepareClean_SelectedCards_PlansEveryRepoWithEntries()
    {
        // Arrange
        var cards = await CreateCleanCardsAsync(
            new GitStub.Command("clean", "-n", Output: "Would remove a.txt\nWould remove bin/\n"), null, "one", "two");

        // Act
        var plan = await GroupOperationRunner.PrepareCleanAsync(cards, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(plan.IsEmpty);
        Assert.Equal(2, plan.Items.Count);
        Assert.Equal(4, plan.EntryCount);
        Assert.Empty(plan.Busy);
        Assert.Empty(plan.Unchecked);
        Assert.Equal(2, plan.CheckedCount);
        Assert.All(cards, card => Assert.False(card.ShowBusyBadge));
    }

    /// <summary>
    ///     Test that when nothing would be removed the plan is empty and each card says so.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PrepareClean_NothingToClean_ReturnsEmptyPlanAndCardsSaySo()
    {
        // Arrange
        var cards = await CreateCleanCardsAsync(new GitStub.Command("clean", "-n"), null, "one", "two");

        // Act
        var plan = await GroupOperationRunner.PrepareCleanAsync(cards, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(plan.IsEmpty);
        Assert.All(cards, card => Assert.Equal("Nothing to clean.", card.StatusMessage));
    }

    /// <summary>
    ///     Test that repos whose dry run failed are listed as not checked, each with an error badge, and
    ///     are not planned.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PrepareClean_GitRefuses_ListsCardsAsUncheckedWithErrorBadge()
    {
        // Arrange
        var cards = await CreateCleanCardsAsync(
            new GitStub.Command("clean", "-n", Error: "fatal: nope", ExitCode: 128), null, "one", "two");

        // Act
        var plan = await GroupOperationRunner.PrepareCleanAsync(cards, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(plan.IsEmpty);
        Assert.Equal(2, plan.Unchecked.Count);
        Assert.All(cards, card => Assert.True(card.ShowErrorBadge));
    }

    /// <summary>
    ///     Test that a card that is busy with another operation is listed as busy and not checked.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_PrepareClean_BusyCard_IsListedAsBusy()
    {
        // Arrange: the only card's refresh is held, so it is busy
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = (await CreateCleanCardsAsync(new GitStub.Command("clean", "-n", Output: "Would remove a\n"), gate, "one"))[0];
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Act
        var plan = await GroupOperationRunner.PrepareCleanAsync([card], TestContext.Current.CancellationToken);

        // Assert
        Assert.True(plan.IsEmpty);
        Assert.Same(card, Assert.Single(plan.Busy));

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that cleaning a plan cleans every repo, each card refreshed and showing no badge.
    /// </summary>
    [Fact]
    public async Task GroupOperationRunner_RunClean_SelectionOfCards_CleansAll()
    {
        // Arrange
        var cards = await CreateCleanCardsAsync(new GitStub.Command("clean", "-f", Output: "Removing x\n"), null, "one", "two", "three");
        var plan = Plan([.. cards.Select(card => (card, (IReadOnlyList<string>)["x"]))]);

        // Act
        await GroupOperationRunner.RunCleanAsync(plan, TestContext.Current.CancellationToken);

        // Assert
        Assert.All(cards, card =>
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
    public async Task GroupOperationRunner_RunClean_OneRepoFails_OthersStillClean()
    {
        // Arrange: the middle repo has no .git folder, so Clean refuses it
        var cards = await CreateCleanCardsAsync(new GitStub.Command("clean", "-f", Output: "Removing x\n"), null, "one", "two", "three");
        Directory.Delete(Path.Combine(cards[1].RepoPath, ".git"));
        var plan = Plan([.. cards.Select(card => (card, (IReadOnlyList<string>)["x"]))]);

        // Act
        await GroupOperationRunner.RunCleanAsync(plan, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("Cleaned.", cards[0].StatusMessage);
        Assert.True(cards[1].ShowErrorBadge);
        Assert.Contains("not the root of a Git repository", cards[1].ErrorDetail, StringComparison.Ordinal);
        Assert.Equal("Cleaned.", cards[2].StatusMessage);
    }

    /// <summary>
    ///     Test that the Pull all summary text lists the counts, then at most ten skipped or failed repos with
    ///     their reasons, then how many more there are.
    /// </summary>
    [Fact]
    public void GroupOperationRunner_PullAllSummary_ToText_ListsAtMostTenProblems()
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

    /// <summary>
    ///     Test that the Refresh summary text lists the counts, then at most ten problems with their
    ///     reasons, and that a refresh with a problem says it has problems.
    /// </summary>
    [Fact]
    public void GroupOperationRunner_RefreshAllSummary_ToText_ListsAtMostTenProblems()
    {
        // Arrange
        var problems = Enumerable.Range(1, 11)
            .Select(i => new RefreshAllProblem($"repo{i}", RefreshAllCardKind.Failed, "Refresh failed: boom"))
            .ToList();
        var summary = new RefreshAllSummary(2, 0, 11, 0, problems);

        // Act
        var text = summary.ToText();

        // Assert
        Assert.True(summary.HasProblems);
        Assert.StartsWith("Refreshed 2, skipped 0, failed 11.", text, StringComparison.Ordinal);
        Assert.Contains("- repo10: Refresh failed: boom", text, StringComparison.Ordinal);
        Assert.DoesNotContain("repo11", text, StringComparison.Ordinal);
        Assert.EndsWith("... and 1 more.", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the Switch branch summary text names the branch and the counts (with the canceled ones
    ///     when there are any), then at most ten problems.
    /// </summary>
    [Fact]
    public void GroupOperationRunner_SwitchBranchAllSummary_ToText_ListsCountsAndAtMostTenProblems()
    {
        // Arrange
        var problems = Enumerable.Range(1, 12)
            .Select(i => new SwitchBranchAllProblem($"repo{i}", SwitchBranchAllCardKind.Skipped, "Uncommitted changes."))
            .ToList();
        var summary = new SwitchBranchAllSummary("main", 3, 1, 12, 0, 2, problems);

        // Act
        var text = summary.ToText();

        // Assert
        Assert.StartsWith("Switched 3 to 'main', already on 1, skipped 12, failed 0, canceled 2.", text, StringComparison.Ordinal);
        Assert.Contains("- repo10: Uncommitted changes.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("repo11", text, StringComparison.Ordinal);
        Assert.EndsWith("... and 2 more.", text, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public void Dispose()
    {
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
    ///     A stand-in card part that waits until its token is canceled.
    /// </summary>
    /// <param name="card">The card (unused).</param>
    /// <param name="token">The operation's token.</param>
    /// <returns><c>canceled</c> once the token was canceled.</returns>
    private static async Task<string> WaitForCancelAsync(RepoCardViewModel card, CancellationToken token)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, token);
            return "not canceled";
        }
        catch (OperationCanceledException)
        {
            return "canceled";
        }
    }

    /// <summary>
    ///     Creates a runner over a new strip and package-version cache, with source-read scope delegates that
    ///     do nothing.
    /// </summary>
    /// <returns>The runner and its strip.</returns>
    private static (GroupOperationRunner Runner, GlobalProgressViewModel Strip) CreateRunner()
    {
        var strip = new GlobalProgressViewModel();
        return (new GroupOperationRunner(strip, new PackageVersionCache(), () => new SourceFailureMemo(), _ => { }), strip);
    }

    /// <summary>
    ///     Creates a package-version cache that already holds the listing of package <c>pkg</c> from the
    ///     source <c>Feed</c>.
    /// </summary>
    /// <returns>The fake source, its registry and the cache.</returns>
    private static async Task<(FakePackageSourceProvider Provider, PackageSourceRegistry Registry, PackageVersionCache Cache)>
        CreateCachedListingAsync()
    {
        var provider = new FakePackageSourceProvider("Feed", ("pkg", "1.0.0"));
        var registry = new PackageSourceRegistry(
            [new PackageSourceDefinition { Alias = "Feed", Type = PackageSourceType.Zip, Location = "unused" }],
            _ => provider);
        var cache = new PackageVersionCache();
        await cache.GetVersionsDescendingAsync(registry, "Feed", "pkg", TestContext.Current.CancellationToken);
        return (provider, registry, cache);
    }

    /// <summary>
    ///     Creates a card over a folder that is never read (its part in these tests is a stand-in).
    /// </summary>
    /// <param name="name">The repo's folder name.</param>
    /// <returns>The card.</returns>
    private RepoCardViewModel CreateBareCard(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "agentcontrol_group_runner_" + Guid.NewGuid().ToString("N")[..12]);
        _tempPaths.Add(root);
        var settings = new AppSettings();
        return new RepoCardViewModel(new RecentRepo { Path = Path.Combine(root, name) }, () => settings, new PackageVersionCache());
    }

    /// <summary>
    ///     Creates cards named <c>card-01</c>, <c>card-02</c> and so on, over folders that are never read.
    /// </summary>
    /// <param name="count">How many cards.</param>
    /// <returns>The cards, in number order.</returns>
    private RepoCardViewModel[] CreateNumberedCards(int count) =>
        [.. Enumerable.Range(1, count).Select(i => CreateBareCard($"card-{i:00}"))];

    /// <summary>
    ///     Asserts that a summary's text over twelve numbered cards with the same reason lists the first ten
    ///     cards with that reason, not the last two, and says there are two more.
    /// </summary>
    /// <param name="text">The summary's text.</param>
    /// <param name="reason">The reason every card gave.</param>
    private static void AssertListsFirstTenOfTwelve(string text, string reason)
    {
        Assert.Contains($"- card-01: {reason}", text, StringComparison.Ordinal);
        Assert.Contains($"- card-10: {reason}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("card-11", text, StringComparison.Ordinal);
        Assert.DoesNotContain("card-12", text, StringComparison.Ordinal);
        Assert.EndsWith("... and 2 more.", text, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Creates cards over repo folders of the given names (each with a <c>.git</c> folder) whose git is
    ///     a stub that answers the given clean command, and reads their state.
    /// </summary>
    /// <param name="clean">The stub's answer to the clean command being tested.</param>
    /// <param name="gate">Runs the cards' background work, or <see langword="null"/> for the thread pool;
    ///     open while the cards' state is read.</param>
    /// <param name="names">The repos' folder names.</param>
    /// <returns>The cards, in the order of <paramref name="names"/>.</returns>
    private async Task<List<RepoCardViewModel>> CreateCleanCardsAsync(
        GitStub.Command clean, GatedBackgroundWorkRunner? gate, params string[] names)
    {
        var stub = GitStub.Create(extraCommands: [clean]);
        _tempPaths.Add(stub.Path);
        var root = Path.Combine(Path.GetTempPath(), "agentcontrol_group_clean_" + Guid.NewGuid().ToString("N")[..12]);
        _tempPaths.Add(root);
        var settings = new AppSettings { GitExecutablePath = stub.Path };
        var cards = new List<RepoCardViewModel>();
        foreach (var name in names)
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(Path.Combine(path, ".git"));
            var card = new RepoCardViewModel(
                new RecentRepo { Path = path }, () => settings, new PackageVersionCache(), backgroundWork: gate);
            await card.RefreshAsync(TestContext.Current.CancellationToken);
            cards.Add(card);
        }

        return cards;
    }

    /// <summary>
    ///     Builds a plan of the given repos and the entries Clean would remove from each.
    /// </summary>
    /// <param name="items">The repos and their entries.</param>
    /// <returns>The plan.</returns>
    private static CleanPlan Plan(params (RepoCardViewModel Card, IReadOnlyList<string> Entries)[] items) =>
        new([.. items.Select(item => new CleanPlanItem(item.Card, item.Entries, []))], [], [], items.Length);

    /// <summary>
    ///     Waits until a condition holds, failing the test when it does not within thirty seconds.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met in time.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    ///     A stand-in UI thread: one dedicated thread that runs everything posted to its synchronization
    ///     context, one item at a time, like the application's dispatcher.
    /// </summary>
    private sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
    {
        /// <summary>
        ///     The work posted to the thread, in order.
        /// </summary>
        private readonly System.Collections.Concurrent.BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();

        /// <summary>
        ///     The thread that runs the posted work.
        /// </summary>
        private readonly Thread _thread;

        /// <summary>
        ///     Initializes a new context and starts its thread.
        /// </summary>
        public SingleThreadSynchronizationContext()
        {
            _thread = new Thread(Pump) { IsBackground = true, Name = "Stand-in UI thread" };
            _thread.Start();
        }

        /// <summary>
        ///     Gets the managed thread id of the context's thread.
        /// </summary>
        public int ThreadId => _thread.ManagedThreadId;

        /// <inheritdoc />
        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

        /// <inheritdoc />
        public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

        /// <inheritdoc />
        public override SynchronizationContext CreateCopy() => this;

        /// <summary>
        ///     Starts work on the context's thread and completes with its result.
        /// </summary>
        /// <typeparam name="T">The work's result.</typeparam>
        /// <param name="work">The work.</param>
        /// <returns>A task that completes with the work's result or fault.</returns>
        public Task<T> RunAsync<T>(Func<Task<T>> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(state => _ = RunAndCompleteAsync(work, done), null);
            return done.Task;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join();
            _queue.Dispose();
        }

        /// <summary>
        ///     Runs work and hands its result or fault to a task source.
        /// </summary>
        /// <typeparam name="T">The work's result.</typeparam>
        /// <param name="work">The work.</param>
        /// <param name="done">Receives the result or fault.</param>
        /// <returns>A task that completes when the work has ended.</returns>
        private static async Task RunAndCompleteAsync<T>(Func<Task<T>> work, TaskCompletionSource<T> done)
        {
            try
            {
                done.SetResult(await work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        }

        /// <summary>
        ///     Runs the posted work, one item at a time, until the context is disposed.
        /// </summary>
        private void Pump()
        {
            SetSynchronizationContext(this);
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }
    }
}
