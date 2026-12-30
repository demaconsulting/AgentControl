### UpdatePolicy

#### Verification Approach

`UpdatePolicy` is verified with unit tests in `UpdatePolicyTests.cs`. Its functions are pure, so the tests call them
with plain values and a fixed clock reading; nothing is mocked. `PackageVersion` is real.

#### Test Environment

N/A - standard test environment.

#### Acceptance Criteria

- A development build (`0.0.0`, `0.0.0+abc`, `0.0.0-run.5+abc`) and unreadable text have no version to check with; a
  release build checks with its version without build metadata.
- A check is due when there was none, a day after the last one, or when the last one lies in the future; not less than a
  day after it, and never while checking is off.
- Only a release version newer than the running one is announced; not the skipped version or one older than it, but a
  newer one; nothing before a reminder ends, and a reminder more than a month and a day away is ignored.
- A reminder ends one day, seven days or one calendar month later.
- A stored skipped version that is blank or not a version is ignored (one with surrounding white space still counts); a
  missing running version or release and an undefined reminder delay are refused with an argument exception.

#### Test Scenarios

**Development builds never check**: `UpdatePolicy_GetCheckableVersion_DevelopmentOrUnreadableBuild_ReturnsNull` and
`UpdatePolicy_GetCheckableVersion_ReleaseBuild_ReturnsVersionWithoutMetadata`. Cover
`AgentControl-UpdatePolicy-DevelopmentBuildNeverChecks`.

**Once a day**: `UpdatePolicy_IsCheckDue_NeverChecked_ReturnsTrue`,
`UpdatePolicy_IsCheckDue_CheckedLessThanADayAgo_ReturnsFalse` (the boundary minus one minute),
`UpdatePolicy_IsCheckDue_CheckedADayAgo_ReturnsTrue` (the boundary),
`UpdatePolicy_IsCheckDue_LastCheckInFuture_ReturnsTrue` and `UpdatePolicy_IsCheckDue_ChecksTurnedOff_ReturnsFalse`.
Cover `AgentControl-UpdatePolicy-CheckDueOncePerDay`.

**Only newer releases**: `UpdatePolicy_ShouldNotify_NewerRelease_ReturnsTrue`,
`UpdatePolicy_ShouldNotify_SameOrOlderRelease_ReturnsFalse` and
`UpdatePolicy_ShouldNotify_PrereleaseLatest_ReturnsFalse`. Cover `AgentControl-UpdatePolicy-NotifyOnlyNewer`.

**Skipped version**: `UpdatePolicy_ShouldNotify_SkippedVersion_ReturnsFalse`,
`UpdatePolicy_ShouldNotify_SkippedOrOlderThanSkipped_ReturnsFalse` (latest 1.3.0 to a running 1.2.3 with 1.3.0 and with
1.4.0 skipped), `UpdatePolicy_ShouldNotify_SkippedVersionWithWhiteSpace_StillSkips` (`" 1.3.0 "` skipped) and
`UpdatePolicy_ShouldNotify_NewerThanSkippedVersion_ReturnsTrue`. Cover `AgentControl-UpdatePolicy-SkippedVersion`.

**Reminder**: `UpdatePolicy_RemindAfter_EachDelay_AddsADayAWeekOrAMonth`,
`UpdatePolicy_ShouldNotify_BeforeReminderDate_ReturnsFalse`, `UpdatePolicy_ShouldNotify_ReminderDatePassed_ReturnsTrue`,
`UpdatePolicy_ShouldNotify_ReminderImplausiblyFarAway_IsIgnored` and
`UpdatePolicy_IsReminderActive_OnlyFutureAndPlausibleReminderRuns` (none, an hour ago, now, an hour, 30 days and a year
ahead), `UpdatePolicy_IsReminderActive_AtPlausibilityBoundary_AcceptsEndOnItAndRejectsJustPast` (a reminder ending
exactly one month and a day from now runs, one a tick later is ignored) and
`UpdatePolicy_RemindAfter_OneMonthAtEndOfMonth_EndsOnLastDayOfNextMonth` (a month from January 31, also in a leap
year, from March 31 and from December 31). Cover `AgentControl-UpdatePolicy-Reminder`.

**Error paths and malformed values**: `UpdatePolicy_ShouldNotify_MalformedSkippedVersion_IsIgnored` (an empty, a
white-space, a non-version and a two-part skipped version each leave latest 1.3.0 announced to a running 1.2.3),
`UpdatePolicy_ShouldNotify_NullRunningOrLatest_ThrowsArgumentNullException` (a `null` running version, then a `null`
release) and `UpdatePolicy_RemindAfter_UndefinedDelay_ThrowsArgumentOutOfRangeException` (delay value 99). Cover
`AgentControl-UpdatePolicy-MalformedValues`.
