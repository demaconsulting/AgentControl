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
- Only a release version newer than the running one is announced; not the skipped version, but a newer one; nothing
  before a reminder ends, and a reminder more than a month and a day away is ignored.
- A reminder ends one day, seven days or one calendar month later.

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

**Skipped version**: `UpdatePolicy_ShouldNotify_SkippedVersion_ReturnsFalse` and
`UpdatePolicy_ShouldNotify_NewerThanSkippedVersion_ReturnsTrue`. Cover `AgentControl-UpdatePolicy-SkippedVersion`.

**Reminder**: `UpdatePolicy_RemindAfter_EachDelay_AddsADayAWeekOrAMonth`,
`UpdatePolicy_ShouldNotify_BeforeReminderDate_ReturnsFalse`, `UpdatePolicy_ShouldNotify_ReminderDatePassed_ReturnsTrue`,
`UpdatePolicy_ShouldNotify_ReminderImplausiblyFarAway_IsIgnored` and
`UpdatePolicy_IsReminderActive_OnlyFutureAndPlausibleReminderRuns` (none, an hour ago, now, an hour, 30 days and a year
ahead). Cover `AgentControl-UpdatePolicy-Reminder`.
