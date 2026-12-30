### UpdateNoticeViewModel

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`UpdateNoticeViewModel` backs the release notice under the main window's app bar and the About window's "Check for
updates". It runs the background check shortly after start-up, shows "AgentControl X.Y.Z is available" for a release the
policy announces, carries out the user's choices about it, and answers a check the user asks for in About. Its behavior
is specified by `AgentControl-UpdateNoticeViewModel-BackgroundCheck`, `-DisposeStopsCheck`, `-ShowsNotice`,
`-SilentFailure`, `-ViewRelease`, `-RemindLater`, `-SkipVersion`, `-TurnOff`, `-CheckNow` and `-SettingsChanged`; with
`MainWindowViewModel` it provides `AgentControl-LauncherUI-UpdateNotice`, `AgentControl-LauncherUI-AboutUpdateCheck` and
(with the Settings window) `AgentControl-LauncherUI-UpdateCheckSetting`.

#### Data Model

**DefaultStartupDelay** (`TimeSpan`, static): ten seconds, so the window, the cards' reads and the start-up package
checks go first.

Injected (constructor): **_lookup** (`Func<CancellationToken, Task<ReleaseLookupResult>>?`, `null` when this session
cannot check), **_getSettings** (`Func<AppSettings>`, the live settings), **_commitChange**
(`Action<Action<AppSettings>>`, applies a change and saves the settings in the background), **_openInBrowser**
(`Func<Uri, Task>`), **_timeProvider** (`TimeProvider`), **_startupDelay** (`TimeSpan`) and **_logger** (`ILogger`).
**_runningVersion** (`PackageVersion?`): `UpdatePolicy.GetCheckableVersion` of the running version; `null` for a
development build, which never checks. **_disposal** (`CancellationTokenSource`): canceled by `Dispose`.

State: **_knownRelease** (`LatestRelease?`, the release the background check found this session), **_manualRelease**
(`LatestRelease?`, the newer release the last manual check found), **_started** and **_disposed** (`bool`).

Bound properties: **IsVisible** (`bool`) and **Message** (`string?`, `AgentControl X.Y.Z is available`, `null` while
hidden); **IsCheckingNow** (`bool`, mirrors `CheckNowCommand.IsRunning`), **CheckNowButtonText** (`string`,
`Checking...` while `IsCheckingNow`, otherwise `Check for updates`; the command cannot run again while it runs, so the
About window's button is disabled and shows it), **ManualCheckMessage** (`string?`) and **ManualReleaseAvailable**
(`bool`). Commands: **ViewReleaseCommand** and **ViewManualReleaseCommand** (`AsyncRelayCommand`),
**RemindInDayCommand**, **RemindInWeekCommand**, **RemindInMonthCommand**, **SkipVersionCommand**, **DontCheckCommand**
(`RelayCommand`) and **CheckNowCommand** (`AsyncRelayCommand`). **BackgroundCheck** (`Task`, internal): the background
check, for tests; never faults.

Invariant: `IsVisible` is `true` exactly when checking is on, the build is checkable, a release was found and
`UpdatePolicy.ShouldNotify` accepts it with the live settings and the current time; `Message` is set exactly then.

#### Key Methods

**Start()**: Once, and not after `Dispose`: starts `RunBackgroundCheckAsync` on the calling (UI) thread and returns at
once.

**RunBackgroundCheckAsync** (private):

1. Returns for a development build or when there is no look-up.
2. Waits `_startupDelay` on `_timeProvider` (so tests move a fake clock).
3. Reads the live settings; returns unless `UpdatePolicy.IsCheckDue` (checking on, last check at least a day ago).
4. Runs the look-up with `Task.Run` on the thread pool, so no network work - not even proxy or name resolution - runs on
   the UI thread; the continuation resumes on the UI thread's synchronization context.
5. Records `LastUpdateCheck = now` through `_commitChange` for every completed attempt, found or failed (a failing
   network is not asked again until tomorrow).
6. A found release is kept and `Reevaluate` decides the notice; any other result is logged only
   (`AgentControl-UpdateNoticeViewModel-SilentFailure`). A cancellation by `Dispose` ends it quietly.

**LookUpOffThreadAsync** (private): runs the look-up on the thread pool and turns an unexpected exception (other than
the caller's cancellation) into a failure, logged as a warning.

**Reevaluate** (private): sets `IsVisible` and `Message` from the invariant above. **SettingsChanged()** calls it after
the Settings window's settings were adopted, so Reset shows a release found earlier in the session again and turning
checking off hides it (`AgentControl-UpdateNoticeViewModel-SettingsChanged`).

**Choices**: `ViewReleaseCommand` opens `_knownRelease.Page` through `_openInBrowser` and changes nothing else
(`-ViewRelease`); the remind commands store `UpdateRemindAfter = UpdatePolicy.RemindAfter(delay, now)` (`-RemindLater`);
`SkipVersionCommand` stores `SkippedUpdateVersion` = the release's version text (`-SkipVersion`); `DontCheckCommand`
stores `CheckForUpdates = false` (`-TurnOff`). Each change goes through `_commitChange` and is followed by `Reevaluate`,
which hides the notice.

**CheckNowAsync** (the About window's "Check for updates", private): clears the last answer; a development build gets
"This is a development build of AgentControl; it does not check for updates." without asking; otherwise it shows
"Checking for updates...", asks the look-up on the thread pool (canceled by the command or by `Dispose`) and reports
"AgentControl X.Y.Z is available." with `ManualReleaseAvailable` for a newer release, "AgentControl is up to date
(X.Y.Z)." for the same or an older release or no usable release, and "Could not check for updates: <reason>." for a
failure. It ignores the switch, the skipped version, the reminder and the last check time and stores nothing
(`-CheckNow`).

**Dispose()**: Cancels the background check and a running manual check; nothing is recorded or shown afterwards
(`AgentControl-UpdateNoticeViewModel-DisposeStopsCheck`).

#### Error Handling

The look-up reports its failures as results; an unexpected exception from it is logged and treated as a failure, so
neither check can fault. A release page that cannot be opened is logged by the commands' error callback. The
constructor throws `ArgumentNullException` for a missing required argument and `ArgumentOutOfRangeException` for a
negative start-up delay.

#### Dependencies

- `UpdatePolicy` (`UpdateCheck`): every decision.
- `GitHubReleaseClient` (`UpdateCheck`): its result types (`ReleaseLookupResult`, `LatestRelease`), through the injected
  look-up.
- `PackageVersion` (`AgentPackageManagement`): the running version it holds and compares releases with.
- `AppSettings` (`Settings`): `CheckForUpdates`, `LastUpdateCheck`, `SkippedUpdateVersion`, `UpdateRemindAfter`.
- `AsyncRelayCommand`, `RelayCommand`, `ViewModelBase` (supporting types of `LauncherUI`).
- `AppLogging` (`Logging`): the logger factory it takes its logger from when none is injected.
- `Microsoft.Extensions.Logging.Abstractions` (runtime OTS).

#### Callers

- `MainWindowViewModel` creates it over the live settings and `CommitSettingsChange`, exposes it as `UpdateNotice`,
  starts it from `StartUpdateCheck`, calls `SettingsChanged` when it adopts the Settings window's settings and disposes
  it.
- `MainWindow.axaml` binds the notice under the progress strip; `AboutWindow` binds its "Check for updates" section.
