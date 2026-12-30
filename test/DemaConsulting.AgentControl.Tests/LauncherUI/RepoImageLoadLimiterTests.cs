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

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests of the <see cref="RepoImageLoadLimiter"/> that bounds how many repo pictures are looked up
///     and decoded at once.
/// </summary>
public class RepoImageLoadLimiterTests
{
    /// <summary>
    ///     Test that the default bound is the refresh queue's small number of concurrent reads.
    /// </summary>
    [Fact]
    public void RepoImageLoadLimiter_DefaultBound_MatchesTheRefreshQueue() =>
        Assert.Equal(RepoRefreshQueue.DefaultMaxConcurrentReads, RepoImageLoadLimiter.DefaultMaxConcurrentLoads);

    /// <summary>
    ///     Test that a bound below one is refused.
    /// </summary>
    /// <param name="bound">The refused bound.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RepoImageLoadLimiter_Constructor_BoundBelowOne_Throws(int bound) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new RepoImageLoadLimiter(bound));

    /// <summary>
    ///     Test that no more loads run at once than the bound allows, however many are asked for, and
    ///     that the waiting ones start as running ones end.
    /// </summary>
    [Fact]
    public async Task RepoImageLoadLimiter_RunAsync_ManyLoads_AtMostTheBoundRunAtOnce()
    {
        // Arrange: six loads held at a gate, a bound of two
        var limiter = new RepoImageLoadLimiter(2);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = 0;
        var maxRunning = 0;
        var started = 0;

        Task<int> Load(int number) => limiter.RunAsync(
            async () =>
            {
                Interlocked.Increment(ref started);
                var now = Interlocked.Increment(ref running);
                InterlockedMax(ref maxRunning, now);
                await gate.Task;
                Interlocked.Decrement(ref running);
                return number;
            },
            () => true,
            -1);

        // Act: ask for six; only two get to start
        var loads = Enumerable.Range(0, 6).Select(Load).ToList();
        Assert.Equal(2, Volatile.Read(ref started));
        gate.SetResult();
        var results = await Task.WhenAll(loads);

        // Assert: all six ran, never more than two together
        Assert.Equal([0, 1, 2, 3, 4, 5], results.Order());
        Assert.Equal(2, maxRunning);
    }

    /// <summary>
    ///     Test that a load whose turn comes after it was superseded is not started at all and completes
    ///     with the skipped value, so a card that was refreshed again, or removed, while it waited costs
    ///     no work.
    /// </summary>
    [Fact]
    public async Task RepoImageLoadLimiter_RunAsync_NoLongerWanted_SkipsTheLoad()
    {
        // Arrange: a one-slot limiter held by a first load; a second load that is no longer wanted
        var limiter = new RepoImageLoadLimiter(1);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = limiter.RunAsync(
            async () =>
            {
                await gate.Task;
                return "first";
            },
            () => true,
            "skipped");
        var wanted = true;
        var secondRan = false;
        var second = limiter.RunAsync(
            () =>
            {
                secondRan = true;
                return Task.FromResult("second");
            },
            () => wanted,
            "skipped");

        // Act: it stops being wanted while it waits, then the slot frees
        wanted = false;
        gate.SetResult();

        // Assert
        Assert.Equal("first", await first);
        Assert.Equal("skipped", await second);
        Assert.False(secondRan);
    }

    /// <summary>
    ///     Test that a load that fails frees its slot, so the loads behind it still run.
    /// </summary>
    [Fact]
    public async Task RepoImageLoadLimiter_RunAsync_LoadFails_FreesTheSlot()
    {
        // Arrange
        var limiter = new RepoImageLoadLimiter(1);

        // Act: a failing load, then one behind it
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => limiter.RunAsync<int>(() => throw new InvalidOperationException("boom"), () => true, 0));
        var after = await limiter.RunAsync(() => Task.FromResult(7), () => true, 0);

        // Assert
        Assert.Equal(7, after);
    }

    /// <summary>
    ///     Raises a shared maximum to a value when that is higher.
    /// </summary>
    /// <param name="location">The maximum.</param>
    /// <param name="value">The value.</param>
    private static void InterlockedMax(ref int location, int value)
    {
        var seen = Volatile.Read(ref location);
        while (value > seen)
        {
            var previous = Interlocked.CompareExchange(ref location, value, seen);
            if (previous == seen)
            {
                return;
            }

            seen = previous;
        }
    }
}
