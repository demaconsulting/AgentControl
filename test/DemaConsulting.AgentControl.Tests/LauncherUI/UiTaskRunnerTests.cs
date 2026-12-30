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
using DemaConsulting.AgentControl.Tests.PackageCredentials;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests of the <see cref="UiTaskRunner"/> exception boundary of the windows' asynchronous event
///     handlers.
/// </summary>
public class UiTaskRunnerTests
{
    /// <summary>
    ///     Test that a null work or logger is refused synchronously by <c>Run</c>, as documented, instead
    ///     of becoming a faulted task nobody observes.
    /// </summary>
    [Fact]
    public void UiTaskRunner_Run_NullArguments_ThrowsToTheCaller()
    {
        // Act and assert
        Assert.Throws<ArgumentNullException>(() => UiTaskRunner.Run(null!, new ListLogger(), "Doing the work"));
        Assert.Throws<ArgumentNullException>(() => UiTaskRunner.Run(() => Task.CompletedTask, null!, "Doing the work"));
        Assert.Throws<ArgumentNullException>(() => UiTaskRunner.Run(null!, "Doing the work"));
    }

    /// <summary>
    ///     Test that work that ends normally is awaited and leaves nothing in the log or on screen.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_WorkSucceeds_LogsAndShowsNothing()
    {
        // Arrange
        var logger = new ListLogger();
        var shown = new List<string>();
        var ran = false;

        // Act
        await UiTaskRunner.RunAsync(
            async () =>
            {
                await Task.Yield();
                ran = true;
            },
            logger,
            "Doing the work",
            shown.Add);

        // Assert
        Assert.True(ran);
        Assert.Empty(logger.Snapshot());
        Assert.Empty(shown);
    }

    /// <summary>
    ///     Test that a cancellation is a normal end: it is not logged and nothing is shown.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_WorkCanceled_IsIgnored()
    {
        // Arrange
        var logger = new ListLogger();
        var shown = new List<string>();

        // Act
        await UiTaskRunner.RunAsync(
            async () =>
            {
                await Task.Yield();
                throw new TaskCanceledException();
            },
            logger,
            "Doing the work",
            shown.Add);

        // Assert
        Assert.Empty(logger.Snapshot());
        Assert.Empty(shown);
    }

    /// <summary>
    ///     Test that a failure after the work's first await is logged with the operation's name and
    ///     shown to the user, and that the boundary itself does not fault.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_WorkFails_LogsAndShowsTheFailure()
    {
        // Arrange
        var logger = new ListLogger();
        var shown = new List<string>();

        // Act
        await UiTaskRunner.RunAsync(
            async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("The disk is full.");
            },
            logger,
            "Saving the thing",
            shown.Add);

        // Assert
        var logged = Assert.Single(logger.Snapshot());
        Assert.Contains("Saving the thing failed", logged, StringComparison.Ordinal);
        Assert.Contains("The disk is full.", logged, StringComparison.Ordinal);
        Assert.Equal("Saving the thing failed: The disk is full.", Assert.Single(shown));
    }

    /// <summary>
    ///     Test that a failure thrown before the work's first await (a handler that is not asynchronous
    ///     at all) is handled the same way.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_WorkThrowsSynchronously_IsHandled()
    {
        // Arrange
        var logger = new ListLogger();
        var shown = new List<string>();

        // Act
        await UiTaskRunner.RunAsync(
            () => throw new ArgumentException("Not a valid name."),
            logger,
            "Naming the group",
            shown.Add);

        // Assert
        Assert.Single(logger.Snapshot());
        Assert.Equal("Naming the group failed: Not a valid name.", Assert.Single(shown));
    }

    /// <summary>
    ///     Test that a secret in the failure's message reaches neither the log nor the screen.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_FailureMessageHoldsASecret_IsRedacted()
    {
        // Arrange: a URL with a password
        var logger = new ListLogger();
        var shown = new List<string>();

        // Act
        await UiTaskRunner.RunAsync(
            () => throw new InvalidOperationException("Could not reach https://user:hunter2@example.com/repo.git"),
            logger,
            "Cloning",
            shown.Add);

        // Assert
        Assert.DoesNotContain("hunter2", Assert.Single(shown), StringComparison.Ordinal);
        Assert.All(logger.Snapshot(), line => Assert.DoesNotContain("hunter2", line, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a failure of the message callback itself is logged and swallowed: the boundary
    ///     never faults, even when the window that should show the message is gone.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_ShowingTheFailureFails_IsLoggedAndSwallowed()
    {
        // Arrange
        var logger = new ListLogger();

        // Act
        await UiTaskRunner.RunAsync(
            () => throw new InvalidOperationException("first"),
            logger,
            "Doing the work",
            _ => throw new InvalidOperationException("the window is closed"));

        // Assert: both failures are in the log
        Assert.Equal(2, logger.Snapshot().Count);
        Assert.Contains("Could not tell the user", logger.Snapshot()[1], StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that without a message callback a failure is only logged.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_NoMessageCallback_OnlyLogs()
    {
        // Arrange
        var logger = new ListLogger();

        // Act
        await UiTaskRunner.RunAsync(() => throw new InvalidOperationException("boom"), logger, "Doing the work");

        // Assert
        Assert.Single(logger.Snapshot());
    }

    /// <summary>
    ///     Test that <c>Run</c> starts the work on the calling thread before it returns, as an
    ///     <see langword="async void"/> handler would run up to its first await (a handler that must
    ///     record something before the work suspends relies on it), and never throws.
    /// </summary>
    [Fact]
    public void UiTaskRunner_Run_StartsTheWorkBeforeReturningAndNeverThrows()
    {
        // Arrange
        var logger = new ListLogger();
        var gate = new TaskCompletionSource();
        var startedOn = -1;

        // Act: the work starts, suspends at the gate; Run returns at once
        UiTaskRunner.Run(
            async () =>
            {
                startedOn = Environment.CurrentManagedThreadId;
                await gate.Task;
                throw new InvalidOperationException("after the gate");
            },
            logger,
            "Doing the work");
        var returnedOn = Environment.CurrentManagedThreadId;
        gate.SetResult();

        // Assert
        Assert.Equal(returnedOn, startedOn);
    }

    /// <summary>
    ///     Test that a null work or logger is refused.
    /// </summary>
    [Fact]
    public async Task UiTaskRunner_RunAsync_NullArguments_Throw()
    {
        // Act / Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => UiTaskRunner.RunAsync(null!, new ListLogger(), "x"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => UiTaskRunner.RunAsync(() => Task.CompletedTask, null!, "x"));
    }
}
