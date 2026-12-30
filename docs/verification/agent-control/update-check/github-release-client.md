### GitHubReleaseClient

#### Verification Approach

`GitHubReleaseClient` is verified with unit tests in `GitHubReleaseClientTests.cs`. The HTTP handler is replaced by
`FakeHttpMessageHandler`, which answers each request from a delegate (a JSON body and a status, an exception, or a wait
until canceled) and records the requests, so the tests see exactly what would be sent to GitHub and no test reaches a
network. A short time limit (100 ms) stands in for GitHub not answering. `PackageVersion` is real. The logger is the
test `ListLogger`, so the logged outcome can be checked.

#### Test Environment

N/A - standard test environment; no network access is needed.

#### Acceptance Criteria

- A release answer gives its version (a leading `v` removed) and page, and the request is a `GET` of the AgentControl
  repository's latest release.
- The request carries `User-Agent: AgentControl/<version>` and the GitHub JSON media type, and no `Authorization` or
  `Cookie` header.
- A draft or prerelease flag, or a version with a prerelease suffix, gives no usable release.
- A release page that is not exactly the release's page of the AgentControl repository on GitHub (another host or
  scheme, another repository, an asset download, `/login`, another tag, a traversal even escaped, a query, a fragment,
  user information, another port) is a failure; the release's page itself is accepted, with owner and repository in any
  case, an explicit port 443 or an escaped tag.
- A tag that is not a version reaches the failure reason without control characters and cut to 64 characters.
- Error statuses (403, 404, 429, 500), a redirect (not followed: no second request is sent), a network error, a
  time-out, an answer over the size limit and answers that are not a release are failures with a reason (the status is
  named and logged); only a cancellation (the caller's, or the client's disposal during the call) is thrown. The default
  handler does not follow redirects.

#### Test Scenarios

**Reads the latest release**: `GitHubReleaseClient_GetLatestReleaseAsync_ReleaseJson_ReturnsVersionAndPage`,
`GitHubReleaseClient_GetLatestReleaseAsync_TagWithLeadingV_ParsesVersion` and
`GitHubReleaseClient_GetLatestReleaseAsync_DefaultEndpoint_RequestsAgentControlLatestRelease`,
`GitHubReleaseClient_GetLatestReleaseAsync_FourPartTag_ParsesVersionWithRevision` (`v1.2.3.4`) and
`GitHubReleaseClient_GetLatestReleaseAsync_TagWithBuildMetadata_ParsesVersionWithMetadata`. Cover
`AgentControl-GitHubReleaseClient-ReadsLatestRelease`.

**Anonymous request**: `GitHubReleaseClient_GetLatestReleaseAsync_SendsUserAgentAndGitHubJsonAcceptWithoutAuthorization`
checks the recorded request's headers, and
`GitHubReleaseClient_GetLatestReleaseAsync_InvalidUserAgentVersion_FallsBackToProductName` checks that a version that is
not a valid header token is left out of the User-Agent, which then names only AgentControl. Cover
`AgentControl-GitHubReleaseClient-AnonymousRequest`.

**Prereleases ignored**: `GitHubReleaseClient_GetLatestReleaseAsync_PrereleaseVersion_ReturnsNoUsableRelease` (tags
`1.3.0-alpha.1`, `1.3.0-beta`, `v1.3.0-rc.2`) and
`GitHubReleaseClient_GetLatestReleaseAsync_PrereleaseOrDraftFlag_ReturnsNoUsableRelease`. Cover
`AgentControl-GitHubReleaseClient-IgnoresPrerelease`.

**GitHub page only**: `GitHubReleaseClient_GetLatestReleaseAsync_PageNotOnGitHub_ReturnsFailure` (plain http, another
host, a host that only starts with `github.com`, a script address, a relative address, another owner, another
repository, a `/releases/download/...` asset, `/login`, another release's tag, an extra segment, `..` after the tag,
`..` before the owner, an escaped `%2e%2e`, a query, an empty query, a fragment, user information and port 8443) and
`GitHubReleaseClient_GetLatestReleaseAsync_ReleaseTagPage_IsAccepted` (the plain page, owner and repository in another
case with a `v` tag, an explicit port 443, and a tag with build metadata escaped as `%2B`). Cover
`AgentControl-GitHubReleaseClient-GitHubPageOnly`.

**Safe tag in reason**: `GitHubReleaseClient_GetLatestReleaseAsync_UnsafeTag_ReasonHasNoControlCharactersAndIsCutShort`
(a tag with a line break, an escape character and 500 more characters gives a failure whose reason has no control
character and stays short) and `GitHubReleaseClient_SanitizeTag_ControlCharactersAndLongTag_RemovedAndCutShort`
(`1.2\r\n.3\t` becomes `1.2.3`; 100 characters become 64 followed by "..."). Cover
`AgentControl-GitHubReleaseClient-SafeTagInReason`.

**Failures as results**: `GitHubReleaseClient_GetLatestReleaseAsync_HttpErrorStatus_ReturnsFailure` (403, 404, 429, 500;
the status is in the reason and in the log),
`GitHubReleaseClient_GetLatestReleaseAsync_Redirect_ReturnsFailureWithoutFollowing` (302, 301, 307 to another host; a
logged failure naming the status and only the one request to GitHub),
`GitHubReleaseClient_CreateDefaultHandler_DoesNotFollowRedirects` (the default handler's redirect, cookie and proxy
settings), `GitHubReleaseClient_GetLatestReleaseAsync_AnswerOverSizeLimit_ReturnsFailure` (a release answer padded past
`MaxResponseBytes`), `GitHubReleaseClient_GetLatestReleaseAsync_NetworkError_ReturnsFailure`,
`GitHubReleaseClient_GetLatestReleaseAsync_Timeout_ReturnsFailure`,
`GitHubReleaseClient_GetLatestReleaseAsync_MalformedJson_ReturnsFailure` (not JSON, an array, no tag, a tag that is not
a version, no page), `GitHubReleaseClient_GetLatestReleaseAsync_EmptyBody_ReturnsFailure` (an empty body),
`GitHubReleaseClient_GetLatestReleaseAsync_IOExceptionReadingAnswer_ReturnsFailure` and
`GitHubReleaseClient_GetLatestReleaseAsync_BodyStreamFails_ReturnsFailure` (an I/O error while the body is read or
streamed). Cover `AgentControl-GitHubReleaseClient-FailuresAsResult`.

**Throws only on cancellation or disposal**:
`GitHubReleaseClient_GetLatestReleaseAsync_CallerCanceled_ThrowsOperationCanceledException`,
`GitHubReleaseClient_GetLatestReleaseAsync_DisposedDuringCall_ThrowsOperationCanceledException` (the client is disposed
while the handler waits: the call is canceled, not reported as "did not answer") and
`GitHubReleaseClient_GetLatestReleaseAsync_AfterDispose_ThrowsObjectDisposedException` (a call after `Dispose` throws
through the task). Two deterministic scenarios settle the race between the time limit and the disposal:
`GitHubReleaseClient_GetLatestReleaseAsync_DisposedAfterTimeout_StillReportsTheTimeout` (the handler disposes the client
after the time limit has canceled it and before it reports the cancellation: the result is still the failure "did not
answer") and `GitHubReleaseClient_GetLatestReleaseAsync_TimeoutAfterDispose_StillThrowsOperationCanceledException` (the
client is disposed first and the time limit runs out while the handler still waits: the call is a cancellation).
Cover `AgentControl-GitHubReleaseClient-ThrowsOnlyOnCancellationOrDisposal`.

**Constructor arguments** (defensive tests of the test seams; no requirement covers them):
`GitHubReleaseClient_Constructor_NullUserAgentVersion_ThrowsArgumentNullException`,
`GitHubReleaseClient_Constructor_EndpointNotAbsoluteHttp_ThrowsArgumentException` (relative and non-http addresses),
`GitHubReleaseClient_Constructor_TimeoutNotPositive_ThrowsArgumentOutOfRangeException` and
`GitHubReleaseClient_GetLatestReleaseAsync_HttpEndpoint_RequestsThatAddress` (an http address of its own is accepted and
asked).
