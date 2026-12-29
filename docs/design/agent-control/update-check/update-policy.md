### UpdatePolicy

![UpdateCheck Structure](UpdateCheckView.svg)

#### Purpose

`UpdatePolicy` holds the rules of the release notice: which builds check, when a background check is due, whether a
release is announced, and when a reminder pause ends. It is kept apart from the network and the window so every decision
is a pure function that can be tested with plain values. Its behavior is specified by
`AgentControl-UpdatePolicy-DevelopmentBuildNeverChecks`, `-CheckDueOncePerDay`, `-NotifyOnlyNewer`, `-SkippedVersion`,
`-Reminder` and `-MalformedValues`.

#### Data Model

**CheckInterval** (`TimeSpan`, static): one day, the shortest time between two background checks.

**UpdateReminderDelay** (`enum`, supporting type in the same file): `OneDay`, `OneWeek`, `OneMonth` - the delays of
"Remind me in".

The class is static and holds no state.

#### Key Methods

**GetCheckableVersion(informationalVersion)**: Parses the running application's informational version with
`PackageVersion.TryParse`. Returns `null` for text that is not a version and for a development build - version `0.0.0`
with any prerelease suffix or build metadata (local builds are `0.0.0+<commit>`, CI builds `0.0.0-run.N+<commit>`) -
because a development build is not a release and every release would look newer. Otherwise returns the version without
its build metadata (`AgentControl-UpdatePolicy-DevelopmentBuildNeverChecks`).

**IsCheckDue(checksEnabled, lastCheck, now)**: `false` while checking is off; otherwise `true` when there was no check,
the last check is in the future (the clock was set back, so the stored time means nothing), or at least `CheckInterval`
has passed (`AgentControl-UpdatePolicy-CheckDueOncePerDay`).

**ShouldNotify(running, latest, skippedVersion, remindAfter, now)**: `true` only when all of these hold:

1. the release has no prerelease suffix and is newer than `running` (`AgentControl-UpdatePolicy-NotifyOnlyNewer`);
2. it is newer than the skipped version, when one is stored and readable - a later release is announced again
   (`AgentControl-UpdatePolicy-SkippedVersion`);
3. no reminder pause runs (`IsReminderActive` is `false`) (`AgentControl-UpdatePolicy-Reminder`).

A reminder pauses every notice, whatever the release.

**IsReminderActive(remindAfter, now)**: `true` only when a reminder is stored, ends after `now`, and ends no more than
one month and one day from now; a later end AgentControl cannot have set (the longest delay is a month), so a damaged
value cannot silence the notice for good. `SettingsWindowViewModel` uses the same rule to decide whether the stored
reminder is described (`AgentControl-UpdatePolicy-Reminder`).

**RemindAfter(delay, now)**: `now` plus one day, seven days or one calendar month (`AddMonths(1)`); an undefined delay
throws `ArgumentOutOfRangeException` (`AgentControl-UpdatePolicy-Reminder`).

#### Error Handling

`ShouldNotify` throws `ArgumentNullException` for a missing running version or release, and `RemindAfter`
`ArgumentOutOfRangeException` for an undefined delay; both are programming errors. Unreadable text (the running version,
a stored skipped version) is never an error: it means "no version" (`AgentControl-UpdatePolicy-MalformedValues`).

#### Dependencies

- `PackageVersion` (`AgentPackageManagement`): parsing and Semantic Versioning precedence (build metadata ignored).
- `GitHubReleaseClient`: only for its `LatestRelease` value type.

#### Callers

- `UpdateNoticeViewModel` (`LauncherUI`): whether this build checks, whether the background check is due, whether the
  found release is shown, and when a reminder ends.
- `SettingsWindowViewModel` (`LauncherUI`): whether the stored reminder still runs, so only a running one is described.
