### GitHubReleaseClient

![UpdateCheck Structure](UpdateCheckView.svg)

#### Purpose

`GitHubReleaseClient` finds out which AgentControl release is the latest by asking GitHub's REST API, anonymously, and
turns every answer - including no answer - into a `ReleaseLookupResult`. It is the only place AgentControl contacts a
server other than the package sources the user configures. Its behavior is specified by
`AgentControl-GitHubReleaseClient-ReadsLatestRelease`, `-AnonymousRequest`, `-IgnoresPrerelease`, `-GitHubPageOnly`,
`-SafeTagInReason`, `-FailuresAsResult`, `-ThrowsOnlyOnCancellationOrDisposal` and `-ConstructorArguments`.

#### Data Model

**DefaultEndpoint** (`Uri`, static): `https://api.github.com/repos/demaconsulting/AgentControl/releases/latest`,
GitHub's latest-release resource, which already leaves out drafts and prereleases.

**DefaultTimeout** (`TimeSpan`, static): 15 seconds. **MaxResponseBytes** (`int`, constant): 1 MiB; a release's JSON is
a few kilobytes.

**_client** (`HttpClient`): owns its handler; `MaxResponseContentBufferSize` is set from the value above and its own
`Timeout` is infinite, because the time limit is applied per look-up by the class itself (**_timeout**, and the nested
`LookUpCancellation` below). The default handler (`CreateDefaultHandler`) is a `SocketsHttpHandler` with the system
proxy (`HttpClient.DefaultProxy`), the user's Windows credentials offered only to a proxy that asks for them
(`DefaultProxyCredentials`), cookies off, redirects not followed (`AllowAutoRedirect = false`, so no host but the one
asked is contacted) and automatic decompression. **_endpoint** (`Uri`): the address asked. **_userAgent**
(`ProductInfoHeaderValue`): `AgentControl/<version>`, or `AgentControl` when the version is not a valid header token.
**_logger** (`ILogger`). **_activeCalls**: the look-ups that wait, so `Dispose` can end them.

**LookUpCancellation** (nested, private): the cancellation of one look-up. It owns the token the request is sent with
and is canceled only through `End(cause)`, which records the cause - the caller, the time limit or the disposal - with
one compare-and-exchange *before* it cancels, so the first cause wins and whoever observes the cancellation also
observes which cause came first. The caller's token and the time limit are watched by registrations that call `End`;
`Dispose` calls `End` for every active look-up. `GetLatestReleaseAsync` decides from that recorded cause - never from
whether the client happens to be disposed by now - whether a cancellation is thrown (caller, disposal) or reported as
"GitHub did not answer" (time limit), so a disposal that races after a time-out cannot turn the time-out into a
cancellation.

Supporting value types (in `ReleaseLookupResult.cs`):

- **LatestRelease** (`record`): `Version` (`PackageVersion`, never a prerelease) and `Page` (`Uri`, an https address on
  `github.com`).
- **ReleaseLookupOutcome** (`enum`): `Found`, `NoUsableRelease`, `Failed`.
- **ReleaseLookupResult** (`class`): `Outcome`, `Release` (set exactly for `Found`) and `Reason` (set for the two other
  outcomes), created only by `FoundRelease`, `NoUsable` and `Failure`, which keep these invariants.

#### Key Methods

**GitHubReleaseClient(userAgentVersion, endpoint, handler, timeout, logger)**: Validates that the endpoint is an
absolute http or https address and that the time limit is positive, then builds the client. Tests inject a fake handler
and a short time limit; the composition root (`App`) passes the address override of `StartupOptions`. These arguments
are test seams, not product behavior, so they have no requirement; their tests are defensive tests of the constructor.

**GetLatestReleaseAsync(cancellationToken)**:

1. Asks `BlockingCallGuard.ThrowIfGuarded("check for AgentControl updates")`, so a call on the UI thread fails the
   headless tests.
2. Sends `GET` with the `User-Agent`, `Accept: application/vnd.github+json` and `X-GitHub-Api-Version: 2022-11-28`
   headers, and nothing else (`AgentControl-GitHubReleaseClient-AnonymousRequest`).
3. A non-success status becomes `Failed`: 403 and 429 read "GitHub refused the request or limited the rate of requests
   (HTTP n)", 404 "GitHub has no published release (HTTP 404)", a redirect (3xx, not followed) "GitHub redirected the
   request elsewhere, which is not followed (HTTP n)", others "GitHub answered with an error (HTTP n)".
4. The body is parsed with `JsonDocument`. A `draft` or `prerelease` flag gives `NoUsableRelease`; a missing `tag_name`
   gives `Failed`; the tag, with a leading `v` or `V` removed, is parsed with `PackageVersion.TryParse` (`Failed` when
   it is not a version, naming the tag as `SanitizeTag` gives it - control characters removed, at most `MaxTagLength`
   (64) characters followed by "..." - `AgentControl-GitHubReleaseClient-SafeTagInReason`; `NoUsableRelease` when it has a prerelease suffix -
   `AgentControl-GitHubReleaseClient-IgnoresPrerelease`).
5. `html_url` must be exactly the release's page of the AgentControl repository (`TryGetReleasePage`): the text,
   unescaped, holds no `..` and no backslash, and holds no `?` or `#`; it is an absolute `https` address on host
   `github.com` with the default port, no user information, no query and no fragment; and its path is
   `/demaconsulting/AgentControl/releases/tag/{tag}` - owner and repository compared without regard to case, as GitHub
   does, `releases` and `tag` exactly, and the last segment, unescaped, equal to `tag_name`. Anything else (another
   repository, a `/releases/download/...` asset, `/login`, another release's tag, a traversal) is `Failed` with "the
   release page is not the release's page of the AgentControl repository on GitHub"
   (`AgentControl-GitHubReleaseClient-GitHubPageOnly`). The traversal check runs on the unescaped text because `Uri`
   resolves `..` segments before the path is compared, which would otherwise let
   `https://github.com/evil/../demaconsulting/...` pass.
6. Otherwise `Found` with the version and page (`AgentControl-GitHubReleaseClient-ReadsLatestRelease`).
7. The outcome is logged at information level.

**Dispose()**: Records that the client is disposed, ends every look-up that waits with the cause "disposed" (unless one
already ended another way), then disposes the `HttpClient` and its handler.

#### Error Handling

Every failure is returned, never thrown (`AgentControl-GitHubReleaseClient-FailuresAsResult`): an
`OperationCanceledException` that neither the caller nor `Dispose` caused - or whose first cause was the time limit,
even when `Dispose` followed - is the client's own time limit ("GitHub did not answer within 15 seconds");
`HttpRequestException` (offline, DNS, TLS, refused connection, an answer over the size limit) reads "GitHub could not be
reached (...)"; `JsonException` reads "GitHub's answer was not readable"; `IOException` while reading the body reads
"GitHub's answer could not be read (...)". The exception message in a reason passes through
`SecretRedactor.SafeMessage`, like every other error message AgentControl shows. Only a cancellation propagates, as an
`OperationCanceledException`: the caller's own, or the one that disposing the client causes in a call that is still
waiting (that is never reported as "did not answer"). A call on a thread the tests guard throws
`BlockingCallOnGuardedThreadException` before anything is sent; that refusal is a test-only guard (it cannot happen in
the application, which never guards a thread) and is not part of the contract the requirement states. A call after
`Dispose` throws `ObjectDisposedException` through the task (the view model turns it into a failure); these exceptions
are thrown through the task, never returned as a result
(`AgentControl-GitHubReleaseClient-ThrowsOnlyOnCancellationOrDisposal`). The constructor throws `ArgumentNullException`
for a missing version, `ArgumentException` for an address that is not an absolute http or https address and
`ArgumentOutOfRangeException` for a time limit that is not positive.

#### Dependencies

- `PackageVersion` (`AgentPackageManagement`): parses the tag and decides whether it is a prerelease.
- `SecretRedactor` (`PackageCredentials`): removes secrets from an exception message put into a reason.
- `BlockingCallGuard` (`Utilities`): refuses a call on a guarded thread.
- `Microsoft.Extensions.Logging.Abstractions` (runtime OTS): logs the outcome.
- .NET `System.Net.Http` and `System.Text.Json`.

#### Callers

- `App` (see *Program*) creates one instance with the running version and the test override of the address, passes
  `GetLatestReleaseAsync` to `MainWindowViewModel` as the release look-up, and disposes it when the application exits.
- `UpdateNoticeViewModel` (`LauncherUI`) calls the look-up on the thread pool and reads the results.
