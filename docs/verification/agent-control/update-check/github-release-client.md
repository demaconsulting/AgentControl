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
- A release page that is not an https address on `github.com` is a failure.
- Error statuses (403, 404, 429, 500), a redirect (not followed: no second request is sent), a network error, a
  time-out, an answer over the size limit and answers that are not a release are failures with a reason (the status is
  named and logged); only the caller's cancellation is thrown. The default handler does not follow redirects.

#### Test Scenarios

**Reads the latest release**: `GitHubReleaseClient_GetLatestReleaseAsync_ReleaseJson_ReturnsVersionAndPage`,
`GitHubReleaseClient_GetLatestReleaseAsync_TagWithLeadingV_ParsesVersion` and
`GitHubReleaseClient_GetLatestReleaseAsync_DefaultEndpoint_RequestsAgentControlLatestRelease`. Cover
`AgentControl-GitHubReleaseClient-ReadsLatestRelease`.

**Anonymous request**: `GitHubReleaseClient_GetLatestReleaseAsync_SendsUserAgentAndGitHubJsonAcceptWithoutAuthorization`
checks the recorded request's headers. Covers `AgentControl-GitHubReleaseClient-AnonymousRequest`.

**Prereleases ignored**: `GitHubReleaseClient_GetLatestReleaseAsync_PrereleaseVersion_ReturnsNoUsableRelease` (tags
`1.3.0-alpha.1`, `1.3.0-beta`, `v1.3.0-rc.2`) and
`GitHubReleaseClient_GetLatestReleaseAsync_PrereleaseOrDraftFlag_ReturnsNoUsableRelease`. Cover
`AgentControl-GitHubReleaseClient-IgnoresPrerelease`.

**GitHub page only**: `GitHubReleaseClient_GetLatestReleaseAsync_PageNotOnGitHub_ReturnsFailure` (plain http, another
host, a host that only starts with `github.com`, a script address and a relative address). Covers
`AgentControl-GitHubReleaseClient-GitHubPageOnly`.

**Failures as results**: `GitHubReleaseClient_GetLatestReleaseAsync_HttpErrorStatus_ReturnsFailure` (403, 404, 429, 500;
the status is in the reason and in the log),
`GitHubReleaseClient_GetLatestReleaseAsync_Redirect_ReturnsFailureWithoutFollowing` (302, 301, 307 to another host; a
logged failure naming the status and only the one request to GitHub),
`GitHubReleaseClient_CreateDefaultHandler_DoesNotFollowRedirects` (the default handler's redirect, cookie and proxy
settings), `GitHubReleaseClient_GetLatestReleaseAsync_AnswerOverSizeLimit_ReturnsFailure` (a release answer padded past
`MaxResponseBytes`), `GitHubReleaseClient_GetLatestReleaseAsync_NetworkError_ReturnsFailure`,
`GitHubReleaseClient_GetLatestReleaseAsync_Timeout_ReturnsFailure`,
`GitHubReleaseClient_GetLatestReleaseAsync_MalformedJson_ReturnsFailure` (not JSON, an array, no tag, a tag that is not
a version, no page) and `GitHubReleaseClient_GetLatestReleaseAsync_CallerCanceled_ThrowsOperationCanceledException`.
Cover `AgentControl-GitHubReleaseClient-FailuresAsResult`.
