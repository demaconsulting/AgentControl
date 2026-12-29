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
///     Unit tests of how a card settles the upgrade check a background check owes it because it skipped
///     the card while the card was busy: the card raises <see cref="RepoCardViewModel.UpgradeCheckOwed"/>
///     once the operation ends, however it ended, unless the card shows the result of a check started
///     after the skip.
/// </summary>
/// <remarks>
///     Each test runs an operation through the card's operation runner and records the skip from inside
///     the operation (or its state check), while the card is busy, so the order of the skip, the checks
///     and the end is fixed by the test and nothing waits on a timer. The card is pinned to
///     <c>contoso-agents</c> 1.0.0 and its one source is an in-memory feed, so a check reads no network.
/// </remarks>
public sealed class RepoCardOwedUpgradeCheckTests : IDisposable
{
    /// <summary>
    ///     The folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that an operation that runs to its end after a skip raises the owed check once.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_OperationCompletes_RaisesOwedCheck()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act: the skip is recorded while the operation runs, and nothing checks the card
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            async _ =>
            {
                card.MarkUpgradeCheckOwed();
                await Task.Yield();
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, raised());
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that an operation that is canceled after a skip still raises the owed check.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_OperationCanceled_RaisesOwedCheck()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act
        await card.RunOperationAsync(
            "Working...",
            cancelable: true,
            _ =>
            {
                card.MarkUpgradeCheckOwed();
                throw new OperationCanceledException();
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, raised());
        Assert.Equal("The operation was canceled.", card.StatusMessage);
    }

    /// <summary>
    ///     Test that an operation the card's state check refuses after a skip still raises the owed check.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_OperationRefused_RaisesOwedCheck()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);
        var ran = false;

        // Act: the skip is recorded while the state check runs, which refuses the operation
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            _ =>
            {
                ran = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken,
            () =>
            {
                card.MarkUpgradeCheckOwed();
                return "Refused for the test.";
            });

        // Assert
        Assert.False(ran);
        Assert.Equal("Refused for the test.", card.StatusMessage);
        Assert.Equal(1, raised());
    }

    /// <summary>
    ///     Test that an operation that throws after a skip still raises the owed check, and its exception
    ///     still reaches the caller.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_OperationThrows_RaisesOwedCheckAndExceptionReachesCaller()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => card.RunOperationAsync(
            "Working...",
            cancelable: false,
            _ =>
            {
                card.MarkUpgradeCheckOwed();
                throw new InvalidOperationException("boom");
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal("boom", thrown.Message);
        Assert.Equal(1, raised());
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a check of the card started after the skip and finished before the operation ended
    ///     settles what is owed, so no owed check is raised.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_CheckFinishedSinceSkip_NotRaised()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act: the operation checks the card itself after the skip
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            async token =>
            {
                card.MarkUpgradeCheckOwed();
                await card.RefreshUpgradeStatusAsync(token);
            },
            TestContext.Current.CancellationToken);

        // Assert: the check found the upgrade, and nothing more is owed
        Assert.True(card.IsUpgradeAvailable);
        Assert.Equal(0, raised());
    }

    /// <summary>
    ///     Test that a check started before the skip, whose result lands on the card after it, does not
    ///     settle what is owed: it may have read the sources before the skipped check would have.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_CheckStartedBeforeSkip_StillRaised()
    {
        // Arrange: a check of the card waits for the source's listing
        var listing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (card, provider) = CreatePinnedCard();
        provider.ListVersionsGate = listing.Task;
        var raised = CountOwedChecks(card);
        var check = card.RefreshUpgradeStatusAsync(TestContext.Current.CancellationToken);

        // Act: the skip is recorded while the check still waits; the check then lands during the
        // operation
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            async _ =>
            {
                card.MarkUpgradeCheckOwed();
                listing.SetResult();
                await check;
            },
            TestContext.Current.CancellationToken);

        // Assert: the earlier check's result is shown, and the owed check is still raised
        Assert.True(card.IsUpgradeAvailable);
        Assert.Equal(1, raised());
    }

    /// <summary>
    ///     Test that a check finished after the skip whose result the card's new repo state then voided
    ///     does not settle what is owed.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_CheckVoidedAfterSkip_StillRaised()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act: a check after the skip, then a read of the repo state, which voids any check's result
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            async token =>
            {
                card.MarkUpgradeCheckOwed();
                await card.RefreshUpgradeStatusAsync(token);
                card.RefreshCheap();
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, raised());
    }

    /// <summary>
    ///     Test that a card removed from the list during the operation raises no owed check.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_CardRetired_NotRaised()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            async _ =>
            {
                card.MarkUpgradeCheckOwed();
                card.Retire();
                await Task.Yield();
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, raised());
    }

    /// <summary>
    ///     Test that a skip recorded while the card is not busy owes nothing: the next operation's end
    ///     raises no owed check.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_MarkedWhileNotBusy_NotRaised()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);

        // Act: the skip is recorded on an idle card, then an operation runs and ends
        card.MarkUpgradeCheckOwed();
        await card.RunOperationAsync("Working...", cancelable: false, _ => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, raised());
    }

    /// <summary>
    ///     Test that an operation that does not start, because another holds the card, settles nothing:
    ///     only the end of the operation that holds the card raises the owed check.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_OperationNotStarted_NotRaisedUntilHolderEnds()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        var raised = CountOwedChecks(card);
        var raisedAfterSecond = -1;

        // Act: while the first operation holds the card, the skip is recorded and a second operation
        // is refused at once
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            async token =>
            {
                card.MarkUpgradeCheckOwed();
                await card.RunOperationAsync("Second...", cancelable: false, _ => Task.CompletedTask, token);
                raisedAfterSecond = raised();
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, raisedAfterSecond);
        Assert.Equal(1, raised());
    }

    /// <summary>
    ///     Test that a handler of the owed check that throws does not change how the operation ended.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_OwedUpgradeCheck_HandlerThrows_OperationStillEndsNormally()
    {
        // Arrange
        var (card, _) = CreatePinnedCard();
        card.UpgradeCheckOwed += (_, _) => throw new InvalidOperationException("handler failed");
        var ran = false;

        // Act
        await card.RunOperationAsync(
            "Working...",
            cancelable: false,
            _ =>
            {
                card.MarkUpgradeCheckOwed();
                ran = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert: the operation ended normally and the card is free again
        Assert.True(ran);
        Assert.False(card.IsBusy);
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
            }
            catch (IOException)
            {
                // Something the operating system still holds; the temp folder is cleaned up eventually
            }
        }
    }

    /// <summary>
    ///     Counts the owed checks a card raises.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <returns>Reads how many were raised so far.</returns>
    private static Func<int> CountOwedChecks(RepoCardViewModel card)
    {
        var count = 0;
        card.UpgradeCheckOwed += (_, _) => count++;
        return () => count;
    }

    /// <summary>
    ///     Creates a card for a repo pinned to <c>contoso-agents</c> 1.0.0 whose one source,
    ///     <c>Default</c>, is an in-memory feed that also offers 1.1.0, and reads its pin.
    /// </summary>
    /// <returns>The card and the feed.</returns>
    private (RepoCardViewModel Card, FakePackageSourceProvider Provider) CreatePinnedCard()
    {
        var provider = new FakePackageSourceProvider("Default", ("contoso-agents", "1.0.0"), ("contoso-agents", "1.1.0"));
        var registry = new PackageSourceRegistry(
            [new PackageSourceDefinition { Alias = "Default", Type = PackageSourceType.Zip, Location = CreateTempDirectory() }],
            _ => provider);
        var repoRoot = CreateTempDirectory();
        RepoPinStore.Save(repoRoot, new RepoPin { PackageName = "contoso-agents", Version = "1.0.0" });
        var card = new RepoCardViewModel(
            new RecentRepo
            {
                Path = repoRoot,
                PinnedSource = "Default",
                PinnedPackageName = "contoso-agents",
                PinnedPackageVersion = "1.0.0"
            },
            () => new AppSettings(),
            new PackageVersionCache(),
            registryFactory: _ => registry);
        card.RefreshCheap();
        return (card, provider);
    }

    /// <summary>
    ///     Creates a unique temporary directory removed when the test ends.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_owed_check_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
