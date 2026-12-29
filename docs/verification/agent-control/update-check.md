## UpdateCheck

### Verification Approach

The `UpdateCheck` subsystem is verified by integration tests in `UpdateCheckSubsystemTests.cs` that use
`GitHubReleaseClient` and `UpdatePolicy` together the way the release notice does: the client looks the release up and
the policy decides about it. GitHub is replaced by `FakeHttpMessageHandler` (a test `HttpMessageHandler` that answers
from a delegate and records the requests), so no test reaches a network; everything else is real.

### Test Environment

N/A - standard test environment; no network access is needed.

### Acceptance Criteria

- All subsystem tests pass with zero failures.
- A newer release published on GitHub is found and announced to a release build.
- A rate limit, a network failure, a time-out and an unreadable answer each come back as a failure with a reason, never
  as an exception, and announce nothing.
- A skipped release, and any release while a reminder runs, is not announced.
- A background check is due a day after the last one but not an hour after it, and never for a development build.

### Test Scenarios

**UpdateCheckSubsystem_LatestRelease_NewerReleasePublished_IsFoundAndAnnounced**: The fake answers with release 1.3.0 to
a release build 1.2.3; the look-up finds it and the policy announces it. Covers
`AgentControl-UpdateCheck-LatestRelease`.

**UpdateCheckSubsystem_Failures_EachKind_ReportedWithoutException**: The fake answers 429, throws the TLS error of a
failed connection, never answers (100 ms time limit) and answers with HTML; each look-up returns `Failed` with a reason
and no release. Covers `AgentControl-UpdateCheck-FailuresReported`.

**UpdateCheckSubsystem_NotifyDecision_SkippedAndRemindedReleasesAreNotAnnounced**: Release 1.3.0 is found; with 1.3.0
skipped, and with a week's reminder, the policy announces nothing. Covers `AgentControl-UpdateCheck-NotifyDecision`.

**UpdateCheckSubsystem_CheckFrequency_AtMostOncePerDayAndNeverForDevelopmentBuilds**: A check an hour ago is not due, a
check a day ago is, and a development build (`0.0.0-run.12+abc`) has no version to check with. Covers
`AgentControl-UpdateCheck-CheckFrequency`.
