### UpdateNoticeViewModel

#### Verification Approach

`UpdateNoticeViewModel` is verified with unit tests in `UpdateNoticeViewModelTests.cs`. The release look-up is a fake
that counts its calls and returns a found release, a failure, or a task held at a gate; the clock is a
`FakeTimeProvider`, so the start-up delay passes without waiting; the settings are an `AppSettings` in memory changed
through a counting commit callback; the browser opener records the pages; the logger is the test `ListLogger`.
`UpdatePolicy` is real. That the look-up never runs on the calling thread is checked with `BlockingCallGuard`: the test
starts the check and lets the delay pass on a guarded thread, and the fake look-up refuses a guarded thread like the
real client, so a look-up run there would fail and show nothing.

#### Test Environment

N/A - standard test environment.

#### Acceptance Criteria

- Nothing is asked before the start-up delay; one look-up after it when a check is due, and its time is recorded; none
  within a day of the last check, while checking is off, or for a development build.
- Starting returns at once and the look-up runs off the calling thread.
- A newer release shows "AgentControl 1.3.0 is available"; a skipped release or a running reminder shows nothing; a
  failure shows nothing, is logged and still counts as the day's check.
- View release opens the page and stores nothing; each remind delay, Skip this version and Don't check for updates hide
  the notice and store their choice.
- A manual check reports available (with View release), up to date, could not check (with the reason) or a development
  build, asks whatever the stored choices are and stores nothing.
- A reset of the choices shows the known release again; turning checking off hides it.

#### Test Scenarios

**Background check**: `UpdateNoticeViewModel_Start_CheckDue_ChecksAfterStartupDelayAndRecordsTime`,
`UpdateNoticeViewModel_Start_CheckedWithinADay_DoesNotCheck`, `UpdateNoticeViewModel_Start_ChecksOff_DoesNotCheck`,
`UpdateNoticeViewModel_Start_DevelopmentBuild_DoesNotCheck` and
`UpdateNoticeViewModel_Start_LookupHeld_ReturnsWithoutWaiting`, and, for the check being made once,
`UpdateNoticeViewModel_Start_CalledAgain_DoesNothing` (a second `Start` makes no second look-up). Cover
`AgentControl-UpdateNoticeViewModel-BackgroundCheck`.

**Dispose**: `UpdateNoticeViewModel_Dispose_CheckInFlight_CancelsLookupAndRecordsNothing` (a held look-up sees its token
canceled and nothing is recorded) and `UpdateNoticeViewModel_Dispose_AnswerArrivesAfterwards_RecordsAndShowsNothing` (an
answer that arrives after disposal changes nothing). Cover `AgentControl-UpdateNoticeViewModel-DisposeStopsCheck`.

**Notice shown**: `UpdateNoticeViewModel_Start_NewerRelease_ShowsNoticeWithVersion` and
`UpdateNoticeViewModel_Start_SkippedOrReminded_ShowsNothing`. Cover `AgentControl-UpdateNoticeViewModel-ShowsNotice`.

**Silent failure**: `UpdateNoticeViewModel_Start_LookupFails_ShowsNothingAndLogs` (HTTP 429) and
`UpdateNoticeViewModel_Start_LookupThrows_ShowsNothingAndLogsWarning` (a look-up that throws is a failure too, logged as
a Warning). Cover `AgentControl-UpdateNoticeViewModel-SilentFailure`.

**Choices**: `UpdateNoticeViewModel_ViewRelease_NoticeShown_OpensReleasePageOnly` (`-ViewRelease`),
`UpdateNoticeViewModel_RemindLater_EachDelay_HidesNoticeAndStoresDate` (`-RemindLater`),
`UpdateNoticeViewModel_SkipVersion_NoticeShown_HidesNoticeAndStoresVersion` (`-SkipVersion`) and
`UpdateNoticeViewModel_DontCheck_NoticeShown_HidesNoticeAndTurnsSettingOff` (`-TurnOff`), each prefixed
`AgentControl-UpdateNoticeViewModel`.

**Manual check**: `UpdateNoticeViewModel_CheckNow_NewerRelease_ReportsAvailableWithViewRelease`,
`UpdateNoticeViewModel_CheckNow_SameVersion_ReportsUpToDate`,
`UpdateNoticeViewModel_CheckNow_LookupFails_ReportsCouldNotCheck`,
`UpdateNoticeViewModel_CheckNow_LookupThrowsWithoutMessage_ReportsUnexpectedFailure` (an exception with no message),
`UpdateNoticeViewModel_CheckNow_NoUsableRelease_ReportsUpToDate` (only a draft or prerelease exists),
`UpdateNoticeViewModel_CheckNow_ChecksOffSkippedAndCheckedToday_StillChecks`,
`UpdateNoticeViewModel_CheckNow_DevelopmentBuild_ReportsNotChecked` and
`UpdateNoticeViewModel_CheckNow_WhileRunning_ShowsBusyStateAndDisablesCommand` (a held look-up: the button text reads
"Checking..." and the command cannot run until the answer arrives, then it reads "Check for updates" again). Cover
`AgentControl-UpdateNoticeViewModel-CheckNow`.

**Settings changed**: `UpdateNoticeViewModel_SettingsChanged_ChoicesReset_ShowsKnownReleaseAgain` and
`UpdateNoticeViewModel_SettingsChanged_ChecksTurnedOff_HidesNotice`. Cover
`AgentControl-UpdateNoticeViewModel-SettingsChanged`.
