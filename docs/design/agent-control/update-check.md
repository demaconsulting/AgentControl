## UpdateCheck

![UpdateCheck Structure](UpdateCheckView.svg)

### Overview

The `UpdateCheck` subsystem finds out whether a newer AgentControl release is published and decides whether the user is
told about it. It is a subsystem of its own because nothing else fits: `AgentPackageManagement` reads the agent
packages from the sources the user configures (its registry, cache and credentials must never see the application's
own updates), `Settings` only keeps values, and `Utilities` holds generic helpers. The release check is a distinct
responsibility with the only outbound interface AgentControl itself uses besides the package sources and the git remotes
of the user's repositories (and the certificate revocation checks of signed packages): GitHub's REST API.

The subsystem contains two units:

- `GitHubReleaseClient` asks GitHub's latest-release resource of the `demaconsulting/AgentControl` repository,
  anonymously, and returns every outcome - a release, no usable release, or a failure with its reason - as a
  `ReleaseLookupResult` (with `LatestRelease`, its supporting value types).
- `UpdatePolicy` holds the pure rules of the notice: which builds check, when a background check is due, whether a
  release is announced, and when a reminder ends.

The notice that shows the decision, its choices and the About window's check are the `LauncherUI` subsystem's
(`UpdateNoticeViewModel`); the stored choices are the `Settings` subsystem's (`AppSettings`).

### Interfaces

**GitHubReleaseClient.GetLatestReleaseAsync**: Finds out the latest release.

- *Type*: In-process .NET asynchronous method on a disposable instance.
- *Role*: Provider (to `LauncherUI`, through the look-up delegate `App` hands to the main window's view model).
- *Contract*: Returns a `ReleaseLookupResult`: `Found` with the release's version and its page (only the release's own
  page of the AgentControl repository on GitHub is accepted), `NoUsableRelease` for a draft or prerelease (not a
  failure), or `Failed` with a reason; throws only the caller's cancellation
  (`AgentControl-UpdateCheck-LatestRelease`, `AgentControl-UpdateCheck-FailuresReported`).
- *Constraints*: Must be called off the UI thread (it refuses a thread the tests guard); safe for concurrent use.

**GitHub REST API (consumed)**: `GET https://api.github.com/repos/demaconsulting/AgentControl/releases/latest`.

- *Type*: HTTPS request through the system proxy, JSON answer.
- *Role*: Consumer.
- *Contract*: Sends a `User-Agent` (`AgentControl/<version>`), `Accept: application/vnd.github+json` and the API version
  header; no `Authorization`, no cookies. Reads `tag_name`, `html_url`, `draft` and `prerelease`.
- *Constraints*: 15-second time limit and a 1 MiB answer limit; anonymous requests are rate limited by GitHub (a 403 or
  429 is a failure like any other). The address can be overridden for tests (`--update-check-url`).

**UpdatePolicy**: `GetCheckableVersion`, `IsCheckDue`, `ShouldNotify`, `IsReminderActive`, `RemindAfter`.

- *Type*: In-process .NET static methods (pure; the clock reading is a parameter).
- *Role*: Provider (to `UpdateNoticeViewModel`, which uses all but `IsReminderActive` directly, and to
  `SettingsWindowViewModel`, which uses `IsReminderActive` to show a reminder in Settings only while it runs).
- *Contract*: See *UpdatePolicy* (`AgentControl-UpdateCheck-NotifyDecision`, `AgentControl-UpdateCheck-CheckFrequency`).
- *Constraints*: Stateless and thread-safe.

### Design

The two units do not call each other at run time: `LauncherUI` asks the client (on the thread pool) and hands the found
`LatestRelease` to the policy, together with the running version and the stored choices. `UpdatePolicy` depends on
`GitHubReleaseClient` only for the `LatestRelease` value type. Both compare versions with `PackageVersion` from
`AgentPackageManagement` - the Semantic Versioning comparison the package pins already use, with build metadata
ignored - so the release check needs no comparison of its own. The client logs through `Microsoft.Extensions.Logging`
and refuses a thread guarded by `BlockingCallGuard` (`Utilities`), because resolving the system proxy and the host name
can block. Exception messages in its failure reasons pass through SecretRedactor.SafeMessage (PackageCredentials).

The subsystem's dependencies, from `sysml2tools query dependencies`:

| Unit | Depends on |
| --- | --- |
| `GitHubReleaseClient` | `PackageVersion`, `BlockingCallGuard`, `SecretRedactingLogger`, `LoggingAbstractions` |
| `UpdatePolicy` | `PackageVersion`, `GitHubReleaseClient` (the `LatestRelease` value type) |
