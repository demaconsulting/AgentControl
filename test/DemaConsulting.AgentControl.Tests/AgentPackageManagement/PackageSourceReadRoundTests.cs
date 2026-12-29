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

namespace DemaConsulting.AgentControl.Tests.AgentPackageManagement;

/// <summary>
///     Unit tests for <see cref="PackageSourceReadRound"/>: the reads of a round take turns, a read that
///     gives up its wait never runs, and a sign-in failure met on a source is given to the reads of the
///     other packages of that source, and only while the memo has not been cleared since.
/// </summary>
/// <remarks>
///     The reads are delegates that record a failure in the round's memo the way
///     <see cref="PackageVersionCache"/> does after a failed read, so the round is tested without any
///     package source. Nothing waits on a timer: the order of the reads is controlled with task sources.
/// </remarks>
public sealed class PackageSourceReadRoundTests
{
    /// <summary>
    ///     The alias of the source whose sign-in failures the tests record.
    /// </summary>
    private const string Source = "Feed";

    /// <summary>
    ///     The alias of a second configured source.
    /// </summary>
    private const string OtherSource = "Other";

    /// <summary>
    ///     Test that a second read does not start until the read whose turn it is has finished.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_TwoReads_SecondStartsOnlyAfterFirstEnds()
    {
        // Arrange: a first read held until released
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = false;
        var first = round.RunInSourceTurnAsync(
            "a",
            Aliases,
            async () =>
            {
                firstStarted.SetResult();
                await releaseFirst.Task;
            },
            TestContext.Current.CancellationToken);
        await firstStarted.Task;

        // Act: the second read asks for its turn while the first one runs
        var second = round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                secondStarted = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);
        await Task.Yield();
        var startedWhileFirstRan = secondStarted;
        releaseFirst.SetResult();
        await Task.WhenAll(first, second);

        // Assert: it waited, then ran
        Assert.False(startedWhileFirstRan);
        Assert.True(secondStarted);
    }

    /// <summary>
    ///     Test that a read whose wait for its turn is canceled throws and never runs, and that the turn
    ///     is still given to the reads that follow.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_CanceledWhileWaiting_ThrowsWithoutRunningTheRead()
    {
        // Arrange: a first read held until released, and a second read waiting for its turn
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = round.RunInSourceTurnAsync("a", Aliases, () => releaseFirst.Task, TestContext.Current.CancellationToken);
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var ran = false;
        var waiting = round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                ran = true;
                return Task.CompletedTask;
            },
            giveUp.Token);

        // Act: the waiting read gives up, then the first read ends
        await giveUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        releaseFirst.SetResult();
        await first;
        var third = false;
        await round.RunInSourceTurnAsync(
            "c",
            Aliases,
            () =>
            {
                third = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert: the canceled read never ran; a later read still got its turn
        Assert.False(ran);
        Assert.True(third);
    }

    /// <summary>
    ///     Test that a read that throws releases its turn and its exception reaches the caller.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_ReadThrows_PropagatesAndReleasesTheTurn()
    {
        // Arrange
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(() => round.RunInSourceTurnAsync(
            "a", Aliases, () => throw new InvalidOperationException("broken"), TestContext.Current.CancellationToken));
        var next = false;
        await round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                next = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(next);
    }

    /// <summary>
    ///     Test that a sign-in the user canceled on a source, met by the read of one package, is given to
    ///     the read of another package of the round before it runs - for that source only - so it ends the
    ///     same way without reading the source or asking again.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_SignInCanceledOnSource_IsGivenToOtherPackagesOfThatSource()
    {
        // Arrange: the read of package a meets a canceled sign-in on the source
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var canceled = new PackageSourceAccessException(PackageSourceFailureKind.SignInCanceled, "Sign-in canceled.");
        await round.RunInSourceTurnAsync("a", Aliases, () => RecordFailure(round, Source, "a", canceled), TestContext.Current.CancellationToken);

        // Act: the read of package b looks at the memo inside its turn
        Exception? givenForSource = null;
        Exception? givenForOther = null;
        await round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                round.Failures.TryGetFailure(Source, "b", out givenForSource);
                round.Failures.TryGetFailure(OtherSource, "b", out givenForOther);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert: the same failure for the same source, nothing for the other source
        Assert.Same(canceled, givenForSource);
        Assert.Null(givenForOther);
    }

    /// <summary>
    ///     Test that a sign-in the server rejected is given to the other packages of the source as well.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_SignInRejected_IsGivenToOtherPackages()
    {
        // Arrange
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var rejected = new PackageSourceAccessException(PackageSourceFailureKind.AuthenticationFailed, "Sign-in rejected.");
        await round.RunInSourceTurnAsync("a", Aliases, () => RecordFailure(round, Source, "a", rejected), TestContext.Current.CancellationToken);

        // Act
        Exception? given = null;
        await round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                round.Failures.TryGetFailure(Source, "b", out given);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Same(rejected, given);
    }

    /// <summary>
    ///     Test that a failure that is not about a sign-in - an unreachable source - stays with its own
    ///     package: the read of another package reads the source itself.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_UnreachableSource_IsNotGivenToOtherPackages()
    {
        // Arrange
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var unreachable = new PackageSourceAccessException(PackageSourceFailureKind.Unreachable, "Unreachable.");
        await round.RunInSourceTurnAsync("a", Aliases, () => RecordFailure(round, Source, "a", unreachable), TestContext.Current.CancellationToken);

        // Act
        var given = true;
        await round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                given = round.Failures.TryGetFailure(Source, "b", out _);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(given);
    }

    /// <summary>
    ///     Test that a sign-in failure met before the memo was cleared (the user signed in meanwhile) is
    ///     not given to the reads that follow.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_MemoClearedAfterSignInFailure_IsNotGivenAnyMore()
    {
        // Arrange: a canceled sign-in met by package a, then the memo is cleared
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var canceled = new PackageSourceAccessException(PackageSourceFailureKind.SignInCanceled, "Sign-in canceled.");
        await round.RunInSourceTurnAsync("a", Aliases, () => RecordFailure(round, Source, "a", canceled), TestContext.Current.CancellationToken);
        round.Failures.Clear();

        // Act
        var given = true;
        await round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                given = round.Failures.TryGetFailure(Source, "b", out _);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(given);
    }

    /// <summary>
    ///     Test that a new sign-in failure met after the memo was cleared is remembered again and given to
    ///     the reads of the other packages of the source that follow.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_NewSignInFailureAfterMemoCleared_IsGivenAgain()
    {
        // Arrange: a canceled sign-in met by package a, the memo cleared, then a new one met by package b
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var first = new PackageSourceAccessException(PackageSourceFailureKind.SignInCanceled, "First sign-in canceled.");
        await round.RunInSourceTurnAsync("a", Aliases, () => RecordFailure(round, Source, "a", first), TestContext.Current.CancellationToken);
        round.Failures.Clear();
        var second = new PackageSourceAccessException(PackageSourceFailureKind.SignInCanceled, "Second sign-in canceled.");
        await round.RunInSourceTurnAsync("b", Aliases, () => RecordFailure(round, Source, "b", second), TestContext.Current.CancellationToken);

        // Act: the read of package c looks at the memo inside its turn
        Exception? given = null;
        await round.RunInSourceTurnAsync(
            "c",
            Aliases,
            () =>
            {
                round.Failures.TryGetFailure(Source, "c", out given);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert: the failure met after the clear is the one given
        Assert.Same(second, given);
    }

    /// <summary>
    ///     Test that nothing is remembered from a read that throws: a sign-in failure it recorded before
    ///     throwing is not given to the reads of the other packages of the source.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_ReadThrowsAfterSignInFailure_RemembersNothing()
    {
        // Arrange: the read of package a records a canceled sign-in, then throws
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var canceled = new PackageSourceAccessException(PackageSourceFailureKind.SignInCanceled, "Sign-in canceled.");
        await Assert.ThrowsAsync<InvalidOperationException>(() => round.RunInSourceTurnAsync(
            "a",
            Aliases,
            async () =>
            {
                await RecordFailure(round, Source, "a", canceled);
                throw new InvalidOperationException("broken");
            },
            TestContext.Current.CancellationToken));

        // Act
        var given = true;
        await round.RunInSourceTurnAsync(
            "b",
            Aliases,
            () =>
            {
                given = round.Failures.TryGetFailure(Source, "b", out _);
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(given);
    }

    /// <summary>
    ///     Test that a read with no package still runs in its turn, and is neither given a sign-in failure
    ///     nor asked for the sources afterwards.
    /// </summary>
    [Fact]
    public async Task PackageSourceReadRound_RunInSourceTurn_NoPackage_RunsTheReadOnly()
    {
        // Arrange
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var ran = false;
        var aliasesAsked = false;

        // Act
        await round.RunInSourceTurnAsync(
            null,
            () =>
            {
                aliasesAsked = true;
                return Aliases();
            },
            () =>
            {
                ran = true;
                return Task.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(ran);
        Assert.False(aliasesAsked);
    }

    /// <summary>
    ///     Gets the aliases of the configured sources of these tests.
    /// </summary>
    /// <returns>The aliases.</returns>
    private static IEnumerable<string> Aliases() => [Source, OtherSource];

    /// <summary>
    ///     Records a failed read in the round's memo, the way the package-version cache does when a read
    ///     fails.
    /// </summary>
    /// <param name="round">The round.</param>
    /// <param name="alias">The source.</param>
    /// <param name="packageId">The package.</param>
    /// <param name="failure">The failure.</param>
    /// <returns>A completed task.</returns>
    private static Task RecordFailure(PackageSourceReadRound round, string alias, string packageId, Exception failure)
    {
        round.Failures.Record(alias, packageId, failure, round.Failures.Generation);
        return Task.CompletedTask;
    }
}
