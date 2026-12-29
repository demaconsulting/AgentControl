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
- A newer release published on GitHub is found, with its version and page, by a request that carries no credential and
  no cookie, and is announced to a release build.
- A draft or prerelease is no usable release (not a failure) and a release whose page is not the release's own page of
  the AgentControl repository on GitHub is a failure; neither announces anything.
- A rate limit, a network failure, a time-out and an unreadable answer each come back as a failure with a reason, never
  as an exception, and announce nothing.
- A skipped release, and any release while a reminder runs, is not announced; nor is a release the running build is
  already as new as or newer than; a release newer than the skipped version is announced.
- A background check is due a day after the last one but not an hour after it, never while checking is off, and never
  for a development build.

### Test Scenarios

**UpdateCheckSubsystem_LatestRelease_NewerReleasePublished_IsFoundAndAnnounced**: The fake answers with release 1.3.0 to
a release build 1.2.3; the look-up finds version 1.3.0 with its release page, the one recorded request has no
`Authorization`, `Cookie` or `Proxy-Authorization` header, and the policy announces it. Covers
`AgentControl-UpdateCheck-LatestRelease`.

**UpdateCheckSubsystem_LatestRelease_DraftOrPrerelease_NoUsableReleaseAndNothingAnnounced**: The fake answers with a
release flagged as a draft, one flagged as a prerelease and one tagged `1.3.0-beta.1`; each look-up returns
`NoUsableRelease` and no release, so nothing can be announced. Covers `AgentControl-UpdateCheck-LatestRelease`.

**UpdateCheckSubsystem_LatestRelease_PageNotTheReleasePage_FailedAndNothingAnnounced**: The fake answers with release
1.3.0 whose page is on another host, in another repository, an asset download, or not an address; each look-up returns
`Failed` with a reason and no release. Covers `AgentControl-UpdateCheck-LatestRelease`.

**UpdateCheckSubsystem_Failures_EachKind_ReportedWithoutException**: The fake answers 429, throws the TLS error of a
failed connection, never answers (100 ms time limit) and answers with HTML; each look-up returns `Failed` with a reason
and no release. Covers `AgentControl-UpdateCheck-FailuresReported`.

**UpdateCheckSubsystem_NotifyDecision_SkippedAndRemindedReleasesAreNotAnnounced**: Release 1.3.0 is found; with 1.3.0
skipped, and with a week's reminder, the policy announces nothing. Covers `AgentControl-UpdateCheck-NotifyDecision`.

**UpdateCheckSubsystem_NotifyDecision_SameOrOlderReleaseNotAnnouncedNewerThanSkippedIs**: Release 1.3.0 is found; it is
not announced to a running 1.3.0 or 1.4.0, and is announced to a running 1.2.3 that skipped 1.2.5. Covers
`AgentControl-UpdateCheck-NotifyDecision`.

**UpdateCheckSubsystem_CheckFrequency_AtMostOncePerDayAndNeverForDevelopmentBuilds**: A check an hour ago is not due, a
check a day ago is, and a development build (`0.0.0-run.12+abc`) has no version to check with. Covers
`AgentControl-UpdateCheck-CheckFrequency`.

**UpdateCheckSubsystem_CheckFrequency_CheckingOff_NeverDue**: With checking off, no check is due - never checked,
checked a year ago, or with the last check in the future. Covers `AgentControl-UpdateCheck-CheckFrequency` (and through
it the "turn off" of `AgentControl-System-UpdateCheckSetting`).
