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
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.UpdateCheck;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     View model of the release notice under the app bar and of the About window's "Check for
///     updates": runs the background check shortly after start-up and offers the user's choices about a
///     newer AgentControl release.
/// </summary>
/// <remarks>
///     <para>
///     The background check (<see cref="Start"/>) waits <see cref="DefaultStartupDelay"/> so it never
///     competes with the window's start-up, then asks the release look-up when
///     <see cref="UpdatePolicy.IsCheckDue"/> says a check is due (checking on, last check at least a day
///     ago, not a development build). The look-up runs on the thread pool, so no network work - not even
///     the proxy or name resolution - happens on the UI thread; its result is applied on the thread
///     <see cref="Start"/> was called on (the UI thread, through its synchronization context). Every
///     completed attempt, found or failed, is recorded as the last check time; a failure is only logged,
///     never shown. A release <see cref="UpdatePolicy.ShouldNotify"/> accepts shows the notice
///     (<see cref="IsVisible"/>, <see cref="Message"/>).
///     </para>
///     <para>
///     The notice's choices change the settings through the owner's commit callback, which saves them
///     in the background: <see cref="ViewReleaseCommand"/> opens the release page in the user's browser
///     (nothing is downloaded or installed), the remind commands pause every notice for a day, a week or
///     a month, <see cref="SkipVersionCommand"/> skips the version announced (a newer one is announced
///     again) and <see cref="DontCheckCommand"/> turns checking off. <see cref="CheckNowCommand"/>, the
///     About window's button, always asks - whatever the setting, the skipped version, the reminder and
///     the last check time - and reports the answer in <see cref="ManualCheckMessage"/> without changing
///     anything stored. Not thread-safe: create and use it on the UI thread.
///     </para>
/// </remarks>
internal sealed class UpdateNoticeViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    ///     How long after <see cref="Start"/> the background check begins: ten seconds, so the window,
    ///     the cards' reads and the package checks of start-up go first.
    /// </summary>
    public static readonly TimeSpan DefaultStartupDelay = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Asks for the latest release, or <see langword="null"/> when this session cannot check.
    /// </summary>
    private readonly Func<CancellationToken, Task<ReleaseLookupResult>>? _lookup;

    /// <summary>
    ///     Returns the live settings.
    /// </summary>
    private readonly Func<AppSettings> _getSettings;

    /// <summary>
    ///     Applies a change to the live settings and saves them in the background.
    /// </summary>
    private readonly Action<Action<AppSettings>> _commitChange;

    /// <summary>
    ///     Opens a release page in the user's browser.
    /// </summary>
    private readonly Func<Uri, Task> _openInBrowser;

    /// <summary>
    ///     The clock of the start-up delay, the due check and the reminders.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     How long the background check waits after <see cref="Start"/>.
    /// </summary>
    private readonly TimeSpan _startupDelay;

    /// <summary>
    ///     Receives what the checks did.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    ///     The running version releases are compared with, or <see langword="null"/> for a development
    ///     build, which never checks.
    /// </summary>
    private readonly PackageVersion? _runningVersion;

    /// <summary>
    ///     Stops the background check and a manual check when this view model is disposed.
    /// </summary>
    private readonly CancellationTokenSource _disposal = new();

    /// <summary>
    ///     The release the background check found in this session, or <see langword="null"/>.
    /// </summary>
    private LatestRelease? _knownRelease;

    /// <summary>
    ///     The newer release the last manual check found, or <see langword="null"/>.
    /// </summary>
    private LatestRelease? _manualRelease;

    /// <summary>
    ///     Whether <see cref="Start"/> was called.
    /// </summary>
    private bool _started;

    /// <summary>
    ///     Whether <see cref="Dispose"/> was called.
    /// </summary>
    private bool _disposed;

    /// <summary>Backing field for <see cref="IsVisible"/>.</summary>
    private bool _isVisible;

    /// <summary>Backing field for <see cref="Message"/>.</summary>
    private string? _message;

    /// <summary>Backing field for <see cref="IsCheckingNow"/>.</summary>
    private bool _isCheckingNow;

    /// <summary>Backing field for <see cref="ManualCheckMessage"/>.</summary>
    private string? _manualCheckMessage;

    /// <summary>Backing field for <see cref="ManualReleaseAvailable"/>.</summary>
    private bool _manualReleaseAvailable;

    /// <summary>
    ///     Initializes the view model; nothing is checked until <see cref="Start"/> or
    ///     <see cref="CheckNowCommand"/>.
    /// </summary>
    /// <param name="runningVersion">The running application's version (its informational version);
    ///     version <c>0.0.0</c> (a development build) or text that is not a version never checks. Must
    ///     not be <see langword="null"/>.</param>
    /// <param name="lookup">Asks for the latest release; called on a thread-pool thread and must not
    ///     touch UI state. <see langword="null"/> when this session cannot check (tests that must never
    ///     reach a network).</param>
    /// <param name="getSettings">Returns the live settings. Must not be <see langword="null"/>.</param>
    /// <param name="commitChange">Applies a change to the live settings and saves them in the
    ///     background. Must not be <see langword="null"/>.</param>
    /// <param name="openInBrowser">Opens a release page in the user's browser. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="timeProvider">The clock of the start-up delay, the due check and the reminders.
    ///     Must not be <see langword="null"/>.</param>
    /// <param name="startupDelay">How long the background check waits after <see cref="Start"/>, or
    ///     <see langword="null"/> for <see cref="DefaultStartupDelay"/>. Must not be negative.</param>
    /// <param name="logger">Receives what the checks did, or <see langword="null"/> for the application
    ///     log.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="startupDelay"/> is
    ///     negative.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "The notice takes its collaborators as delegates (version lookup, settings, commit, browser) so it needs no reference to the window, plus a clock, delay and logger that the application can leave at their defaults and tests replace; one more than the limit, and an options type would only repeat the list.")]
    public UpdateNoticeViewModel(
        string runningVersion,
        Func<CancellationToken, Task<ReleaseLookupResult>>? lookup,
        Func<AppSettings> getSettings,
        Action<Action<AppSettings>> commitChange,
        Func<Uri, Task> openInBrowser,
        TimeProvider timeProvider,
        TimeSpan? startupDelay = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(runningVersion);
        ArgumentNullException.ThrowIfNull(getSettings);
        ArgumentNullException.ThrowIfNull(commitChange);
        ArgumentNullException.ThrowIfNull(openInBrowser);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (startupDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(startupDelay), startupDelay, "The start-up delay must not be negative.");
        }

        _runningVersion = UpdatePolicy.GetCheckableVersion(runningVersion);
        _lookup = lookup;
        _getSettings = getSettings;
        _commitChange = commitChange;
        _openInBrowser = openInBrowser;
        _timeProvider = timeProvider;
        _startupDelay = startupDelay ?? DefaultStartupDelay;
        _logger = logger ?? AppLogging.Factory.CreateLogger<UpdateNoticeViewModel>();

        ViewReleaseCommand = new AsyncRelayCommand(_ => OpenReleaseAsync(_knownRelease), OnOpenFailed);
        RemindInDayCommand = new RelayCommand(() => RemindLater(UpdateReminderDelay.OneDay));
        RemindInWeekCommand = new RelayCommand(() => RemindLater(UpdateReminderDelay.OneWeek));
        RemindInMonthCommand = new RelayCommand(() => RemindLater(UpdateReminderDelay.OneMonth));
        SkipVersionCommand = new RelayCommand(SkipVersion);
        DontCheckCommand = new RelayCommand(TurnChecksOff);
        CheckNowCommand = new AsyncRelayCommand(CheckNowAsync, OnManualCheckFailed);
        ViewManualReleaseCommand = new AsyncRelayCommand(_ => OpenReleaseAsync(_manualRelease), OnOpenFailed);
        CheckNowCommand.IsRunningChanged += (_, _) => IsCheckingNow = CheckNowCommand.IsRunning;
    }

    /// <summary>
    ///     Gets a value indicating whether the notice is shown.
    /// </summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetField(ref _isVisible, value);
    }

    /// <summary>
    ///     Gets the notice text, such as <c>AgentControl 1.2.3 is available</c>, or
    ///     <see langword="null"/> while no notice is shown.
    /// </summary>
    public string? Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    /// <summary>
    ///     Gets the command of the notice's "View release": opens the release page in the user's
    ///     browser; the notice stays.
    /// </summary>
    public AsyncRelayCommand ViewReleaseCommand { get; }

    /// <summary>
    ///     Gets the command of "Remind me in 1 day": no notice until a day from now.
    /// </summary>
    public RelayCommand RemindInDayCommand { get; }

    /// <summary>
    ///     Gets the command of "Remind me in 1 week": no notice until a week from now.
    /// </summary>
    public RelayCommand RemindInWeekCommand { get; }

    /// <summary>
    ///     Gets the command of "Remind me in 1 month": no notice until a month from now.
    /// </summary>
    public RelayCommand RemindInMonthCommand { get; }

    /// <summary>
    ///     Gets the command of "Skip this version": the version announced, and older ones, are never
    ///     announced again.
    /// </summary>
    public RelayCommand SkipVersionCommand { get; }

    /// <summary>
    ///     Gets the command of "Don't check for updates": turns the setting off.
    /// </summary>
    public RelayCommand DontCheckCommand { get; }

    /// <summary>
    ///     Gets the command of the About window's "Check for updates": asks now, whatever the stored
    ///     choices, and reports the answer in <see cref="ManualCheckMessage"/>.
    /// </summary>
    public AsyncRelayCommand CheckNowCommand { get; }

    /// <summary>
    ///     Gets the command of the About window's "View release": opens the page of the newer release the
    ///     last manual check found.
    /// </summary>
    public AsyncRelayCommand ViewManualReleaseCommand { get; }

    /// <summary>
    ///     Gets a value indicating whether a manual check runs. <see cref="CheckNowCommand"/> cannot be
    ///     run again while it does, and <see cref="CheckNowButtonText"/> says so.
    /// </summary>
    public bool IsCheckingNow
    {
        get => _isCheckingNow;
        private set
        {
            if (SetField(ref _isCheckingNow, value))
            {
                OnPropertyChanged(nameof(CheckNowButtonText));
            }
        }
    }

    /// <summary>
    ///     Gets the text of the About window's "Check for updates" button: <c>Checking...</c> while a
    ///     manual check runs (the button is disabled meanwhile), otherwise <c>Check for updates</c>.
    /// </summary>
    public string CheckNowButtonText => _isCheckingNow ? "Checking..." : "Check for updates";

    /// <summary>
    ///     Gets the answer of the last manual check (up to date, a newer version is available, could not
    ///     check, or a development build that does not check), or <see langword="null"/> before the
    ///     first one.
    /// </summary>
    public string? ManualCheckMessage
    {
        get => _manualCheckMessage;
        private set => SetField(ref _manualCheckMessage, value);
    }

    /// <summary>
    ///     Gets a value indicating whether the last manual check found a newer release, whose page
    ///     <see cref="ViewManualReleaseCommand"/> opens.
    /// </summary>
    public bool ManualReleaseAvailable
    {
        get => _manualReleaseAvailable;
        private set => SetField(ref _manualReleaseAvailable, value);
    }

    /// <summary>
    ///     Gets the task of the background check started by <see cref="Start"/> (completed before), so a
    ///     caller (a test) can wait for it; never faults.
    /// </summary>
    internal Task BackgroundCheck { get; private set; } = Task.CompletedTask;

    /// <summary>
    ///     Starts the background check: after the start-up delay, and only when a check is due. Does
    ///     nothing when called again or after <see cref="Dispose"/>. Call it on the UI thread.
    /// </summary>
    public void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        BackgroundCheck = RunBackgroundCheckAsync(_disposal.Token);
    }

    /// <summary>
    ///     Decides again whether the notice is shown, after the settings were replaced (the Settings
    ///     window's switch or Reset): Reset shows a release found earlier in this session again; turning
    ///     checking off hides it. Call it on the UI thread.
    /// </summary>
    public void SettingsChanged() => Reevaluate();

    /// <summary>
    ///     Stops the background check and a manual check that runs; nothing is changed or shown
    ///     afterwards.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposal.Cancel();
        _disposal.Dispose();
    }

    /// <summary>
    ///     Waits for the start-up delay, asks for the latest release when a check is due, records the
    ///     check and shows the notice when the release is announced.
    /// </summary>
    /// <param name="cancellationToken">Canceled by <see cref="Dispose"/>.</param>
    /// <returns>A task that completes when the check is over; never faults.</returns>
    private async Task RunBackgroundCheckAsync(CancellationToken cancellationToken)
    {
        if (_runningVersion is null)
        {
            _logger.LogDebug("This is a development build of AgentControl; it does not check for updates");
            return;
        }

        if (_lookup is null)
        {
            return;
        }

        try
        {
            // Start-up goes first
            await Task.Delay(_startupDelay, _timeProvider, cancellationToken);

            var settings = _getSettings();
            if (!UpdatePolicy.IsCheckDue(settings.CheckForUpdates, settings.LastUpdateCheck, _timeProvider.GetUtcNow()))
            {
                return;
            }

            // The look-up runs on the thread pool; the result is applied back here, on the UI thread
            var result = await LookUpOffThreadAsync(cancellationToken);
            if (_disposed)
            {
                return;
            }

            // Every completed attempt counts, so a failing network is not asked again until tomorrow
            _commitChange(live => live.LastUpdateCheck = _timeProvider.GetUtcNow());
            if (result.Outcome == ReleaseLookupOutcome.Found)
            {
                _knownRelease = result.Release;
                Reevaluate();
            }
            else
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("The background check for AgentControl updates found no release: {Reason}", result.Reason);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The window closed: nothing more to do
        }
    }

    /// <summary>
    ///     Asks the look-up on a thread-pool thread and turns an unexpected exception into a failure.
    /// </summary>
    /// <param name="cancellationToken">Cancels the look-up.</param>
    /// <returns>A task that completes with the result.</returns>
    /// <exception cref="OperationCanceledException">Thrown through the task when
    ///     <paramref name="cancellationToken"/> is canceled.</exception>
    private async Task<ReleaseLookupResult> LookUpOffThreadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(() => _lookup!(cancellationToken), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The look-up reports its failures as results; anything else must not escape a check either
            _logger.LogWarning(ex, "Checking for AgentControl updates failed");
            return ReleaseLookupResult.Failure("the check failed unexpectedly");
        }
    }

    /// <summary>
    ///     Shows or hides the notice for the release found, from the live settings and the clock.
    /// </summary>
    private void Reevaluate()
    {
        var settings = _getSettings();
        var show = !_disposed
                   && settings.CheckForUpdates
                   && _runningVersion is not null
                   && _knownRelease is not null
                   && UpdatePolicy.ShouldNotify(
                       _runningVersion, _knownRelease, settings.SkippedUpdateVersion, settings.UpdateRemindAfter,
                       _timeProvider.GetUtcNow());
        Message = show ? $"AgentControl {_knownRelease!.Version} is available" : null;
        IsVisible = show;
    }

    /// <summary>
    ///     Pauses every notice for the chosen delay and hides the notice.
    /// </summary>
    /// <param name="delay">The delay the user chose.</param>
    private void RemindLater(UpdateReminderDelay delay)
    {
        var until = UpdatePolicy.RemindAfter(delay, _timeProvider.GetUtcNow());
        _commitChange(settings => settings.UpdateRemindAfter = until);
        Reevaluate();
    }

    /// <summary>
    ///     Skips the version announced and hides the notice.
    /// </summary>
    private void SkipVersion()
    {
        if (_knownRelease is not { } release)
        {
            return;
        }

        _commitChange(settings => settings.SkippedUpdateVersion = release.Version.ToString());
        Reevaluate();
    }

    /// <summary>
    ///     Turns checking for updates off and hides the notice.
    /// </summary>
    private void TurnChecksOff()
    {
        _commitChange(settings => settings.CheckForUpdates = false);
        Reevaluate();
    }

    /// <summary>
    ///     Opens a release page in the user's browser.
    /// </summary>
    /// <param name="release">The release, or <see langword="null"/> for none (nothing is opened).</param>
    /// <returns>A task that completes when the browser was asked to open the page.</returns>
    private Task OpenReleaseAsync(LatestRelease? release) =>
        release is null ? Task.CompletedTask : _openInBrowser(release.Page);

    /// <summary>
    ///     Logs a release page that could not be opened.
    /// </summary>
    /// <param name="ex">The failure.</param>
    private void OnOpenFailed(Exception ex) =>
        _logger.LogWarning(ex, "The AgentControl release page could not be opened");

    /// <summary>
    ///     Asks for the latest release now and reports the answer, whatever the stored choices.
    /// </summary>
    /// <param name="cancellationToken">Canceled when the command is canceled.</param>
    /// <returns>A task that completes when the answer is shown.</returns>
    private async Task CheckNowAsync(CancellationToken cancellationToken)
    {
        _manualRelease = null;
        ManualReleaseAvailable = false;
        if (_runningVersion is null)
        {
            ManualCheckMessage = "This is a development build of AgentControl; it does not check for updates.";
            return;
        }

        if (_lookup is null || _disposed)
        {
            ManualCheckMessage = "Could not check for updates: checking is not available.";
            return;
        }

        ManualCheckMessage = "Checking for updates...";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposal.Token);
        var result = await LookUpOffThreadAsync(linked.Token);
        // codeql[cs/constant-condition] _disposed is set by Dispose while the look-up above is awaited, so it can differ from its value at the start of the method
        if (_disposed)
        {
            return;
        }

        switch (result.Outcome)
        {
            case ReleaseLookupOutcome.Found when result.Release is { } found && found.Version > _runningVersion:
                _manualRelease = found;
                ManualReleaseAvailable = true;
                ManualCheckMessage = $"AgentControl {found.Version} is available.";
                break;

            case ReleaseLookupOutcome.Found or ReleaseLookupOutcome.NoUsableRelease:
                ManualCheckMessage = $"AgentControl is up to date ({_runningVersion}).";
                break;

            default:
                ManualCheckMessage = $"Could not check for updates: {result.Reason}.";
                break;
        }
    }

    /// <summary>
    ///     Reports an unexpected failure of a manual check.
    /// </summary>
    /// <param name="ex">The failure.</param>
    private void OnManualCheckFailed(Exception ex)
    {
        _logger.LogWarning(ex, "Checking for AgentControl updates failed");
        ManualCheckMessage = "Could not check for updates: the check failed unexpectedly.";
    }
}
