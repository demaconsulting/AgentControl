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
using DemaConsulting.AgentControl.Tests.PackageCredentials;
using DemaConsulting.AgentControl.UpdateCheck;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for <see cref="UpdateNoticeViewModel"/>, with a fake release look-up, a fake clock, a
///     settings object in memory and a fake browser opener.
/// </summary>
public class UpdateNoticeViewModelTests
{
    /// <summary>
    ///     The release page of the fake releases.
    /// </summary>
    private static readonly Uri ReleasePage = new("https://github.com/demaconsulting/AgentControl/releases/tag/1.3.0");

    /// <summary>
    ///     Test that the background check waits for the start-up delay, then asks once and records the
    ///     time of the check.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_CheckDue_ChecksAfterStartupDelayAndRecordsTime()
    {
        // Arrange: a release build that never checked
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));

        // Act: start, and let the start-up delay pass
        harness.ViewModel.Start();
        var callsBeforeDelay = harness.Calls;
        harness.Time.Advance(UpdateNoticeViewModel.DefaultStartupDelay);
        await harness.ViewModel.BackgroundCheck;

        // Assert: nothing before the delay, one look-up after it, its time recorded
        Assert.Equal(0, callsBeforeDelay);
        Assert.Equal(1, harness.Calls);
        Assert.Equal(harness.Time.GetUtcNow(), harness.Settings.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that no check is made less than a day after the last one.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_CheckedWithinADay_DoesNotCheck()
    {
        // Arrange: the last check was an hour ago
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        var lastCheck = harness.Time.GetUtcNow().AddHours(-1);
        harness.Settings.LastUpdateCheck = lastCheck;

        // Act: start and let the delay pass
        await harness.RunBackgroundCheckAsync();

        // Assert: nothing asked, nothing recorded, nothing shown
        Assert.Equal(0, harness.Calls);
        Assert.Equal(lastCheck, harness.Settings.LastUpdateCheck);
        Assert.False(harness.ViewModel.IsVisible);
    }

    /// <summary>
    ///     Test that no check is made while checking is turned off.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_ChecksOff_DoesNotCheck()
    {
        // Arrange: checking is off
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        harness.Settings.CheckForUpdates = false;

        // Act: start and let the delay pass
        await harness.RunBackgroundCheckAsync();

        // Assert: nothing asked or recorded
        Assert.Equal(0, harness.Calls);
        Assert.Null(harness.Settings.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that a development build never checks.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_DevelopmentBuild_DoesNotCheck()
    {
        // Arrange: a development build
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")), runningVersion: "0.0.0+abc");

        // Act: start and let the delay pass
        await harness.RunBackgroundCheckAsync();

        // Assert: nothing asked or recorded
        Assert.Equal(0, harness.Calls);
        Assert.Null(harness.Settings.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that the calling (UI) thread never waits for the look-up and never runs it: the start and
    ///     the delay return at once on a thread that refuses blocking calls, and the look-up - which
    ///     refuses to run on such a thread, like the real client - runs elsewhere.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_LookupHeld_ReturnsWithoutWaiting()
    {
        // Arrange: a look-up that refuses a guarded thread and is held until released
        var gate = new TaskCompletionSource<ReleaseLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(_ =>
        {
            BlockingCallGuard.ThrowIfGuarded("check for AgentControl updates");
            return gate.Task;
        });

        // Act: start and let the delay pass on a guarded thread, then release the look-up
        using (BlockingCallGuard.GuardCurrentThread())
        {
            harness.ViewModel.Start();
            harness.Time.Advance(UpdateNoticeViewModel.DefaultStartupDelay);
        }

        await WaitUntilAsync(() => harness.Calls == 1);
        var completedWhileHeld = harness.ViewModel.BackgroundCheck.IsCompleted;
        gate.SetResult(Found("1.3.0"));
        await harness.ViewModel.BackgroundCheck;

        // Assert: the check waited for the look-up without holding the caller, and the look-up ran
        // off the guarded thread (it would otherwise have failed and shown nothing)
        Assert.False(completedWhileHeld);
        Assert.True(harness.ViewModel.IsVisible);
        Assert.Empty(BlockingCallGuard.TakeViolations());
    }

    /// <summary>
    ///     Test that a newer release shows the notice with its version.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_NewerRelease_ShowsNoticeWithVersion()
    {
        // Arrange: GitHub's latest release is 1.3.0, the running build 1.2.3
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));

        // Act: run the background check
        await harness.RunBackgroundCheckAsync();

        // Assert: the notice is shown
        Assert.True(harness.ViewModel.IsVisible);
        Assert.Equal("AgentControl 1.3.0 is available", harness.ViewModel.Message);
    }

    /// <summary>
    ///     Test that a skipped release, or any release while a reminder runs, shows nothing.
    /// </summary>
    /// <param name="choice">The stored choice: <c>skipped</c> or <c>reminded</c>.</param>
    [Theory]
    [InlineData("skipped")]
    [InlineData("reminded")]
    public async Task UpdateNoticeViewModel_Start_SkippedOrReminded_ShowsNothing(string choice)
    {
        // Arrange: the release was skipped, or a reminder runs for another day
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        if (choice == "skipped")
        {
            harness.Settings.SkippedUpdateVersion = "1.3.0";
        }
        else
        {
            harness.Settings.UpdateRemindAfter = harness.Time.GetUtcNow().AddDays(1);
        }

        // Act: run the background check
        await harness.RunBackgroundCheckAsync();

        // Assert: checked, but nothing shown
        Assert.Equal(1, harness.Calls);
        Assert.False(harness.ViewModel.IsVisible);
        Assert.Null(harness.ViewModel.Message);
    }

    /// <summary>
    ///     Test that a failed check shows nothing, is logged, and still counts as the day's check.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_LookupFails_ShowsNothingAndLogs()
    {
        // Arrange: GitHub limits the rate of requests
        var harness = new Harness(_ => Task.FromResult(
            ReleaseLookupResult.Failure("GitHub refused the request or limited the rate of requests (HTTP 429)")));

        // Act: run the background check
        await harness.RunBackgroundCheckAsync();

        // Assert: nothing shown, the failure logged, the attempt recorded
        Assert.False(harness.ViewModel.IsVisible);
        Assert.Contains(harness.Logger.Snapshot(), line => line.Contains("HTTP 429"));
        Assert.NotNull(harness.Settings.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that View release opens the release page and changes nothing else.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_ViewRelease_NoticeShown_OpensReleasePageOnly()
    {
        // Arrange: the notice is shown
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        await harness.RunBackgroundCheckAsync();

        // Act: View release
        await harness.ViewModel.ViewReleaseCommand.ExecuteAsync();

        // Assert: the page was opened; no choice was stored and the notice stays
        Assert.Equal([ReleasePage], harness.Opened);
        Assert.True(harness.ViewModel.IsVisible);
        Assert.True(harness.Settings.CheckForUpdates);
        Assert.Null(harness.Settings.SkippedUpdateVersion);
        Assert.Null(harness.Settings.UpdateRemindAfter);
    }

    /// <summary>
    ///     Test that each "Remind me in" choice hides the notice and stores when the reminder ends.
    /// </summary>
    /// <param name="delay">The delay chosen: <c>day</c>, <c>week</c> or <c>month</c>.</param>
    [Theory]
    [InlineData("day")]
    [InlineData("week")]
    [InlineData("month")]
    public async Task UpdateNoticeViewModel_RemindLater_EachDelay_HidesNoticeAndStoresDate(string delay)
    {
        // Arrange: the notice is shown
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        await harness.RunBackgroundCheckAsync();
        var now = harness.Time.GetUtcNow();

        // Act: choose the delay
        var (command, expected) = delay switch
        {
            "day" => (harness.ViewModel.RemindInDayCommand, now.AddDays(1)),
            "week" => (harness.ViewModel.RemindInWeekCommand, now.AddDays(7)),
            _ => (harness.ViewModel.RemindInMonthCommand, now.AddMonths(1))
        };
        command.Execute(null);

        // Assert: hidden, and the end of the reminder stored
        Assert.False(harness.ViewModel.IsVisible);
        Assert.Equal(expected, harness.Settings.UpdateRemindAfter);
        Assert.True(harness.Commits > 1);
    }

    /// <summary>
    ///     Test that Skip this version hides the notice and stores the version.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_SkipVersion_NoticeShown_HidesNoticeAndStoresVersion()
    {
        // Arrange: the notice is shown
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        await harness.RunBackgroundCheckAsync();

        // Act: skip the version
        harness.ViewModel.SkipVersionCommand.Execute(null);

        // Assert: hidden, and the version stored
        Assert.False(harness.ViewModel.IsVisible);
        Assert.Equal("1.3.0", harness.Settings.SkippedUpdateVersion);
    }

    /// <summary>
    ///     Test that Don't check for updates hides the notice and turns the setting off.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_DontCheck_NoticeShown_HidesNoticeAndTurnsSettingOff()
    {
        // Arrange: the notice is shown
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        await harness.RunBackgroundCheckAsync();

        // Act: turn checking off
        harness.ViewModel.DontCheckCommand.Execute(null);

        // Assert: hidden, and the setting off
        Assert.False(harness.ViewModel.IsVisible);
        Assert.False(harness.Settings.CheckForUpdates);
    }

    /// <summary>
    ///     Test that a manual check that finds a newer release says so and offers its page.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_NewerRelease_ReportsAvailableWithViewRelease()
    {
        // Arrange: GitHub's latest release is 1.3.0
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));

        // Act: check now, then view the release
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();
        await harness.ViewModel.ViewManualReleaseCommand.ExecuteAsync();

        // Assert: reported as available, the page opened, the notice untouched
        Assert.Equal("AgentControl 1.3.0 is available.", harness.ViewModel.ManualCheckMessage);
        Assert.True(harness.ViewModel.ManualReleaseAvailable);
        Assert.Equal([ReleasePage], harness.Opened);
        Assert.False(harness.ViewModel.IsVisible);
        Assert.False(harness.ViewModel.IsCheckingNow);
    }

    /// <summary>
    ///     Test that a manual check shows a busy state while it runs - the button reads "Checking..." and
    ///     cannot be run again - and goes back to "Check for updates" when it ends.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_WhileRunning_ShowsBusyStateAndDisablesCommand()
    {
        // Arrange: a look-up that is held until released
        var gate = new TaskCompletionSource<ReleaseLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(_ => gate.Task);
        var viewModel = harness.ViewModel;
        var changed = new List<string?>();
        viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Check for updates", viewModel.CheckNowButtonText);
        Assert.True(viewModel.CheckNowCommand.CanExecute(null));

        // Act: start the check and wait until the look-up is asked
        var running = viewModel.CheckNowCommand.ExecuteAsync();
        await WaitUntilAsync(() => harness.Calls == 1);

        // Assert: busy
        Assert.Multiple(
            () => Assert.True(viewModel.IsCheckingNow),
            () => Assert.Equal("Checking...", viewModel.CheckNowButtonText),
            () => Assert.False(viewModel.CheckNowCommand.CanExecute(null)),
            () => Assert.Contains(nameof(UpdateNoticeViewModel.CheckNowButtonText), changed));

        // Act: the answer arrives
        gate.SetResult(Found("1.2.3"));
        await running;

        // Assert: idle again
        Assert.Multiple(
            () => Assert.False(viewModel.IsCheckingNow),
            () => Assert.Equal("Check for updates", viewModel.CheckNowButtonText),
            () => Assert.True(viewModel.CheckNowCommand.CanExecute(null)),
            () => Assert.Equal("AgentControl is up to date (1.2.3).", viewModel.ManualCheckMessage));
    }

    /// <summary>
    ///     Test that a manual check that finds the running version reports it is up to date.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_SameVersion_ReportsUpToDate()
    {
        // Arrange: GitHub's latest release is the running one
        var harness = new Harness(_ => Task.FromResult(Found("1.2.3")));

        // Act: check now
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();

        // Assert: up to date
        Assert.Equal("AgentControl is up to date (1.2.3).", harness.ViewModel.ManualCheckMessage);
        Assert.False(harness.ViewModel.ManualReleaseAvailable);
    }

    /// <summary>
    ///     Test that a manual check that fails reports that it could not check, with the reason.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_LookupFails_ReportsCouldNotCheck()
    {
        // Arrange: GitHub cannot be reached
        var harness = new Harness(_ => Task.FromResult(ReleaseLookupResult.Failure("GitHub could not be reached")));

        // Act: check now
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();

        // Assert: could not check, with the reason
        Assert.Equal("Could not check for updates: GitHub could not be reached.", harness.ViewModel.ManualCheckMessage);
        Assert.False(harness.ViewModel.ManualReleaseAvailable);
    }

    /// <summary>
    ///     Test that a manual check asks whatever the stored choices say, and changes none of them.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_ChecksOffSkippedAndCheckedToday_StillChecks()
    {
        // Arrange: checking off, the version skipped, a reminder running and a check made today
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        var now = harness.Time.GetUtcNow();
        harness.Settings.CheckForUpdates = false;
        harness.Settings.SkippedUpdateVersion = "1.3.0";
        harness.Settings.UpdateRemindAfter = now.AddDays(3);
        harness.Settings.LastUpdateCheck = now.AddHours(-1);

        // Act: check now
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();

        // Assert: asked and reported; nothing stored changed
        Assert.Equal(1, harness.Calls);
        Assert.Equal("AgentControl 1.3.0 is available.", harness.ViewModel.ManualCheckMessage);
        Assert.Equal(0, harness.Commits);
        Assert.Equal(now.AddHours(-1), harness.Settings.LastUpdateCheck);
    }

    /// <summary>
    ///     Test that a manual check of a development build asks nothing and says why.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_DevelopmentBuild_ReportsNotChecked()
    {
        // Arrange: a development build
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")), runningVersion: "0.0.0-run.7+abc");

        // Act: check now
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();

        // Assert: nothing asked; the reason is given
        Assert.Equal(0, harness.Calls);
        Assert.Equal(
            "This is a development build of AgentControl; it does not check for updates.",
            harness.ViewModel.ManualCheckMessage);
    }

    /// <summary>
    ///     Test that clearing the choices (the Settings window's Reset) shows the release found earlier in
    ///     the session again.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_SettingsChanged_ChoicesReset_ShowsKnownReleaseAgain()
    {
        // Arrange: the notice was shown, then the version skipped
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        await harness.RunBackgroundCheckAsync();
        harness.ViewModel.SkipVersionCommand.Execute(null);

        // Act: the choices are reset and the settings applied
        harness.Settings.SkippedUpdateVersion = null;
        harness.ViewModel.SettingsChanged();

        // Assert: shown again
        Assert.True(harness.ViewModel.IsVisible);
        Assert.Equal("AgentControl 1.3.0 is available", harness.ViewModel.Message);
    }

    /// <summary>
    ///     Test that turning checking off in Settings hides the notice.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_SettingsChanged_ChecksTurnedOff_HidesNotice()
    {
        // Arrange: the notice is shown
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        await harness.RunBackgroundCheckAsync();

        // Act: checking is turned off and the settings applied
        harness.Settings.CheckForUpdates = false;
        harness.ViewModel.SettingsChanged();

        // Assert: hidden
        Assert.False(harness.ViewModel.IsVisible);
    }

    /// <summary>
    ///     Test that a look-up that throws is treated as a failed check: nothing is shown, the attempt still
    ///     counts as the day's check, and the exception is logged as a warning.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_LookupThrows_ShowsNothingAndLogsWarning()
    {
        // Arrange: a look-up that throws instead of returning a result
        var logger = new LevelLogger();
        var harness = new Harness(
            _ => throw new InvalidOperationException("the look-up broke"), logger: logger);

        // Act: run the background check
        await harness.RunBackgroundCheckAsync();

        // Assert: nothing shown, the attempt recorded, the exception logged as a warning
        Assert.False(harness.ViewModel.IsVisible);
        Assert.NotNull(harness.Settings.LastUpdateCheck);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Warning && entry.Text.Contains("the look-up broke", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that disposing the view model cancels the look-up that is in flight and then records and
    ///     shows nothing.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Dispose_CheckInFlight_CancelsLookupAndRecordsNothing()
    {
        // Arrange: a look-up that waits until its token is canceled
        CancellationToken lookupToken = default;
        var harness = new Harness(async token =>
        {
            lookupToken = token;
            await Task.Delay(Timeout.Infinite, token);
            return Found("1.3.0");
        });
        harness.ViewModel.Start();
        harness.Time.Advance(UpdateNoticeViewModel.DefaultStartupDelay);
        await WaitUntilAsync(() => harness.Calls == 1);

        // Act: dispose while the look-up runs, and wait for the check to end
        harness.ViewModel.Dispose();
        await harness.ViewModel.BackgroundCheck;

        // Assert: the look-up was canceled; nothing was recorded or shown
        Assert.True(lookupToken.IsCancellationRequested);
        Assert.Null(harness.Settings.LastUpdateCheck);
        Assert.Equal(0, harness.Commits);
        Assert.False(harness.ViewModel.IsVisible);
        Assert.Null(harness.ViewModel.Message);
    }

    /// <summary>
    ///     Test that an answer that arrives after the view model was disposed (from a look-up that ignores
    ///     its token) is dropped: nothing is recorded or shown.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Dispose_AnswerArrivesAfterwards_RecordsAndShowsNothing()
    {
        // Arrange: a look-up held until released, that never looks at its token
        var gate = new TaskCompletionSource<ReleaseLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var harness = new Harness(_ => gate.Task);
        harness.ViewModel.Start();
        harness.Time.Advance(UpdateNoticeViewModel.DefaultStartupDelay);
        await WaitUntilAsync(() => harness.Calls == 1);

        // Act: dispose, then let the answer arrive
        harness.ViewModel.Dispose();
        gate.SetResult(Found("1.3.0"));
        await harness.ViewModel.BackgroundCheck;

        // Assert: nothing recorded or shown
        Assert.Null(harness.Settings.LastUpdateCheck);
        Assert.Equal(0, harness.Commits);
        Assert.False(harness.ViewModel.IsVisible);
    }

    /// <summary>
    ///     Test that a manual check whose latest release is a draft or a prerelease (no usable release)
    ///     reports the running version as up to date and offers no release page.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_NoUsableRelease_ReportsUpToDate()
    {
        // Arrange: GitHub's latest release is a prerelease
        var harness = new Harness(_ => Task.FromResult(ReleaseLookupResult.NoUsable("the latest release is a prerelease")));

        // Act: check now
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();

        // Assert: up to date, nothing to view
        Assert.Equal("AgentControl is up to date (1.2.3).", harness.ViewModel.ManualCheckMessage);
        Assert.False(harness.ViewModel.ManualReleaseAvailable);
        Assert.False(harness.ViewModel.IsCheckingNow);
    }

    /// <summary>
    ///     Test that a manual check whose look-up throws an exception without a message reports a generic
    ///     failure, and logs the exception as a warning, instead of failing.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_CheckNow_LookupThrowsWithoutMessage_ReportsUnexpectedFailure()
    {
        // Arrange: a look-up that throws an exception whose message is null
        var logger = new LevelLogger();
        var harness = new Harness(_ => throw new NullMessageException(), logger: logger);

        // Act: check now
        await harness.ViewModel.CheckNowCommand.ExecuteAsync();

        // Assert: a generic failure is reported and a warning logged
        Assert.Equal(
            "Could not check for updates: the check failed unexpectedly.", harness.ViewModel.ManualCheckMessage);
        Assert.False(harness.ViewModel.ManualReleaseAvailable);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    /// <summary>
    ///     Test that calling Start again does nothing: it starts no second background check.
    /// </summary>
    [Fact]
    public async Task UpdateNoticeViewModel_Start_CalledAgain_DoesNothing()
    {
        // Arrange: the background check is started
        var harness = new Harness(_ => Task.FromResult(Found("1.3.0")));
        harness.ViewModel.Start();
        var firstCheck = harness.ViewModel.BackgroundCheck;

        // Act: start again, and let the delay pass
        harness.ViewModel.Start();
        var secondCheck = harness.ViewModel.BackgroundCheck;
        harness.Time.Advance(UpdateNoticeViewModel.DefaultStartupDelay);
        await firstCheck;

        // Assert: the same check runs, and asks once
        Assert.Same(firstCheck, secondCheck);
        Assert.Equal(1, harness.Calls);
    }

    /// <summary>
    ///     Builds a found release of a version, with <see cref="ReleasePage"/>.
    /// </summary>
    /// <param name="version">The version text.</param>
    /// <returns>The look-up result.</returns>
    private static ReleaseLookupResult Found(string version)
    {
        Assert.True(PackageVersion.TryParse(version, out var parsed));
        return ReleaseLookupResult.FoundRelease(new LatestRelease(parsed!, ReleasePage));
    }

    /// <summary>
    ///     Waits, at most about ten seconds, until a condition holds.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 1000 && !condition(); attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }

    /// <summary>
    ///     An exception whose message is <see langword="null"/>.
    /// </summary>
    public sealed class NullMessageException : Exception
    {
        /// <inheritdoc />
        public override string Message => null!;
    }

    /// <summary>
    ///     A logger that records the level and text of every message, with each exception's text.
    /// </summary>
    private sealed class LevelLogger : ILogger
    {
        /// <summary>Gets the messages received.</summary>
        public List<(LogLevel Level, string Text)> Entries { get; } = [];

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception) + (exception is null ? string.Empty : " " + exception)));
            }
        }
    }

    /// <summary>
    ///     The view model under test with its fakes: settings in memory, a fake clock, a counting look-up,
    ///     a recording browser opener and a list logger.
    /// </summary>
    private sealed class Harness
    {
        /// <summary>
        ///     Initializes the harness.
        /// </summary>
        /// <param name="lookup">The fake look-up.</param>
        /// <param name="runningVersion">The running version; a release build by default.</param>
        /// <param name="logger">The logger the view model receives; <see cref="Logger"/> by default.</param>
        public Harness(
            Func<CancellationToken, Task<ReleaseLookupResult>> lookup,
            string runningVersion = "1.2.3+abc",
            ILogger? logger = null)
        {
            ViewModel = new UpdateNoticeViewModel(
                runningVersion,
                token =>
                {
                    Interlocked.Increment(ref _calls);
                    return lookup(token);
                },
                () => Settings,
                change =>
                {
                    Commits++;
                    change(Settings);
                },
                page =>
                {
                    Opened.Add(page);
                    return Task.CompletedTask;
                },
                Time,
                logger: logger ?? Logger);
        }

        /// <summary>Backing field for <see cref="Calls"/>.</summary>
        private int _calls;

        /// <summary>Gets the settings in memory.</summary>
        public AppSettings Settings { get; } = new();

        /// <summary>Gets the fake clock.</summary>
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2027, 3, 15, 9, 30, 0, TimeSpan.Zero));

        /// <summary>Gets the pages opened.</summary>
        public List<Uri> Opened { get; } = [];

        /// <summary>Gets the logger.</summary>
        public ListLogger Logger { get; } = new();

        /// <summary>Gets how many settings changes were committed.</summary>
        public int Commits { get; private set; }

        /// <summary>Gets how many look-ups were made.</summary>
        public int Calls => Volatile.Read(ref _calls);

        /// <summary>Gets the view model under test.</summary>
        public UpdateNoticeViewModel ViewModel { get; }

        /// <summary>
        ///     Starts the background check, lets the start-up delay pass and waits for the check.
        /// </summary>
        /// <returns>A task that completes when the check is over.</returns>
        public async Task RunBackgroundCheckAsync()
        {
            ViewModel.Start();
            Time.Advance(UpdateNoticeViewModel.DefaultStartupDelay);
            await ViewModel.BackgroundCheck;
        }
    }
}
