// Copyright (c) DEMA Consulting
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Net;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.PackageCredentials;
using DemaConsulting.AgentControl.UpdateCheck;

namespace DemaConsulting.AgentControl.Tests.UpdateCheck;

/// <summary>
///     Unit tests for <see cref="GitHubReleaseClient"/>, with a fake HTTP handler in place of the
///     network.
/// </summary>
public class GitHubReleaseClientTests
{
    /// <summary>
    ///     Test that a release answer gives its version and release page.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_ReleaseJson_ReturnsVersionAndPage()
    {
        // Arrange: GitHub answers with release 1.2.3
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3")));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: the release and its page are found
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal("1.2.3", result.Release!.Version.ToString());
        Assert.Equal(new Uri("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3"), result.Release.Page);
        Assert.Null(result.Reason);
    }

    /// <summary>
    ///     Test that a tag with a leading v is read as the version after it.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_TagWithLeadingV_ParsesVersion()
    {
        // Arrange: GitHub answers with tag v2.0.1
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("v2.0.1")));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: the version is 2.0.1
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal("2.0.1", result.Release!.Version.ToString());
    }

    /// <summary>
    ///     Test that, without an address of its own, the client asks GitHub's latest-release resource of
    ///     the AgentControl repository with a GET.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_DefaultEndpoint_RequestsAgentControlLatestRelease()
    {
        // Arrange: a fake handler in place of the network
        var handler = FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3"));
        using var client = new GitHubReleaseClient("1.0.0", handler: handler);

        // Act: ask for the latest release
        await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: one GET of the AgentControl repository's latest release
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(
            new Uri("https://api.github.com/repos/demaconsulting/AgentControl/releases/latest"), request.RequestUri);
    }

    /// <summary>
    ///     Test that the request names AgentControl in the User-Agent header, asks for GitHub's JSON and
    ///     carries no credential and no cookie.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_SendsUserAgentAndGitHubJsonAcceptWithoutAuthorization()
    {
        // Arrange: a fake handler that records the request
        var handler = FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3"));
        using var client = new GitHubReleaseClient("1.4.0", handler: handler);

        // Act: ask for the latest release
        await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: the headers GitHub needs, and nothing that identifies the user
        var request = Assert.Single(handler.Requests);
        Assert.Equal("AgentControl/1.4.0", request.Headers.UserAgent.ToString());
        Assert.Contains(request.Headers.Accept, accept => accept.MediaType == "application/vnd.github+json");
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Cookie"));
    }

    /// <summary>
    ///     Test that a latest release whose version has a prerelease suffix gives no usable release.
    /// </summary>
    /// <param name="tag">The release tag.</param>
    [Theory]
    [InlineData("1.3.0-alpha.1")]
    [InlineData("1.3.0-beta")]
    [InlineData("v1.3.0-rc.2")]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_PrereleaseVersion_ReturnsNoUsableRelease(string tag)
    {
        // Arrange: GitHub's answer names a prerelease version (but no prerelease flag)
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson(tag)));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: nothing is offered
        Assert.Equal(ReleaseLookupOutcome.NoUsableRelease, result.Outcome);
        Assert.Null(result.Release);
    }

    /// <summary>
    ///     Test that a release flagged as a draft or a prerelease gives no usable release.
    /// </summary>
    /// <param name="draft">The draft flag.</param>
    /// <param name="prerelease">The prerelease flag.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_PrereleaseOrDraftFlag_ReturnsNoUsableRelease(
        bool draft, bool prerelease)
    {
        // Arrange: a release version flagged as a draft or a prerelease
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: FakeHttpMessageHandler.Json(
                FakeHttpMessageHandler.ReleaseJson("1.3.0", draft: draft, prerelease: prerelease)));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: nothing is offered
        Assert.Equal(ReleaseLookupOutcome.NoUsableRelease, result.Outcome);
    }

    /// <summary>
    ///     Test that a release page that is not exactly the release's page of the AgentControl repository
    ///     on GitHub is refused, because it would be handed to the user's browser.
    /// </summary>
    /// <param name="page">The release page address.</param>
    [Theory]
    [InlineData("http://github.com/demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("https://example.com/demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("https://github.com.example.com/releases/tag/1.2.3")]
    [InlineData("javascript:alert(1)")]
    [InlineData("releases/tag/1.2.3")]
    [InlineData("https://github.com/someone/AgentControl/releases/tag/1.2.3")]
    [InlineData("https://github.com/demaconsulting/OtherTool/releases/tag/1.2.3")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/download/1.2.3/AgentControl.msi")]
    [InlineData("https://github.com/login")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.4")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3/extra")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3/../../../../login")]
    [InlineData("https://github.com/evil/../demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("https://github.com/evil/%2e%2e/demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3?next=https://example.com")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3?")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3#fragment")]
    [InlineData("https://user:secret@github.com/demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("https://github.com:8443/demaconsulting/AgentControl/releases/tag/1.2.3")]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_PageNotOnGitHub_ReturnsFailure(string page)
    {
        // Arrange: the release page is somewhere else
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3", page)));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: refused as a failure
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Null(result.Release);
    }

    /// <summary>
    ///     Test that the release's page of the AgentControl repository is accepted, with the owner and
    ///     repository in any case (as GitHub treats them), an explicit default port, and an escaped tag.
    /// </summary>
    /// <param name="tag">The release tag.</param>
    /// <param name="page">The release page address.</param>
    [Theory]
    [InlineData("1.2.3", "https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("v2.0.1", "https://GitHub.com/DemaConsulting/agentcontrol/releases/tag/v2.0.1")]
    [InlineData("1.2.3", "https://github.com:443/demaconsulting/AgentControl/releases/tag/1.2.3")]
    [InlineData("1.2.3+build.5", "https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3%2Bbuild.5")]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_ReleaseTagPage_IsAccepted(string tag, string page)
    {
        // Arrange: the page of the release the answer names
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson(tag, page)));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: found, with that page
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal(new Uri(page), result.Release!.Page);
    }

    /// <summary>
    ///     Test that a tag that is not a version reaches the failure reason without its control
    ///     characters and cut short, so an answer cannot forge log lines or flood the About window.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_UnsafeTag_ReasonHasNoControlCharactersAndIsCutShort()
    {
        // Arrange: a tag with a line break, an escape character and far too many characters
        var tag = "forged\\n\\u001b[31m line " + new string('x', 500);
        var json = $"{{\"tag_name\":\"{tag}\",\"html_url\":\"https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3\"}}";
        using var client = new GitHubReleaseClient("1.0.0", handler: FakeHttpMessageHandler.Json(json));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure whose reason holds no control character and a shortened tag
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        var reason = Assert.IsType<string>(result.Reason);
        Assert.DoesNotContain(reason, char.IsControl);
        Assert.Contains("forged[31m line", reason, StringComparison.Ordinal);
        Assert.True(reason.Length < 200);
    }

    /// <summary>
    ///     Test that a tag is shown without control characters and at most
    ///     <see cref="GitHubReleaseClient.MaxTagLength"/> characters long.
    /// </summary>
    [Fact]
    public void GitHubReleaseClient_SanitizeTag_ControlCharactersAndLongTag_RemovedAndCutShort()
    {
        // Act
        var shortTag = GitHubReleaseClient.SanitizeTag("1.2\r\n.3\t");
        var longTag = GitHubReleaseClient.SanitizeTag(new string('x', 100));

        // Assert
        Assert.Equal("1.2.3", shortTag);
        Assert.Equal(new string('x', GitHubReleaseClient.MaxTagLength) + "...", longTag);
    }

    /// <summary>
    ///     Test that an HTTP error status (refused, rate-limited, not found, server error) is returned as
    ///     a failure that names the status, and is logged.
    /// </summary>
    /// <param name="status">The status GitHub answers with.</param>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_HttpErrorStatus_ReturnsFailure(HttpStatusCode status)
    {
        // Arrange: GitHub answers with an error status
        var logger = new ListLogger();
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json("{\"message\":\"API rate limit exceeded\"}", status), logger: logger);

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure naming the status, logged
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Contains($"HTTP {(int)status}", result.Reason);
        Assert.Contains(logger.Snapshot(), line => line.Contains($"HTTP {(int)status}"));
    }

    /// <summary>
    ///     Test that a redirect is not followed: it is returned as a failure that names the status, and
    ///     no request is sent to the host it names.
    /// </summary>
    /// <param name="status">The redirect status GitHub answers with.</param>
    [Theory]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_Redirect_ReturnsFailureWithoutFollowing(
        HttpStatusCode status)
    {
        // Arrange: the answer redirects to another host
        var logger = new ListLogger();
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            // codeql[cs/local-not-disposed] The response is returned to the HttpClient under test, which owns and disposes it
            var response = new HttpResponseMessage(status);
            response.Headers.Location = new Uri("https://example.com/releases/latest");
            return Task.FromResult(response);
        });
        using var client = new GitHubReleaseClient("1.0.0", handler: handler, logger: logger);

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a logged failure naming the status, and only the one request to GitHub
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Contains($"HTTP {(int)status}", result.Reason);
        Assert.Contains(logger.Snapshot(), line => line.Contains($"HTTP {(int)status}"));
        var request = Assert.Single(handler.Requests);
        Assert.Equal(GitHubReleaseClient.DefaultEndpoint, request.RequestUri);
    }

    /// <summary>
    ///     Test that the default handler does not follow redirects, uses no cookies and goes through
    ///     the system proxy, so only the address asked is contacted.
    /// </summary>
    [Fact]
    public void GitHubReleaseClient_CreateDefaultHandler_DoesNotFollowRedirects()
    {
        // Arrange / Act: create the handler the client uses without an injected one
        using var handler = GitHubReleaseClient.CreateDefaultHandler();

        // Assert: redirects and cookies are off, and the system proxy is used
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.True(handler.UseProxy);
    }

    /// <summary>
    ///     Test that an answer larger than the size limit is refused as a failure instead of being
    ///     read.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_AnswerOverSizeLimit_ReturnsFailure()
    {
        // Arrange: a release answer padded past the limit
        var padding = new string('a', GitHubReleaseClient.MaxResponseBytes);
        var json = "{\"padding\":\"" + padding + "\",\"tag_name\":\"1.2.3\"," +
                   "\"html_url\":\"https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3\"}";
        using var client = new GitHubReleaseClient("1.0.0", handler: FakeHttpMessageHandler.Json(json));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure, not the release
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Null(result.Release);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    /// <summary>
    ///     Test that a network failure (offline, DNS, TLS) is returned as a failure, not thrown.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_NetworkError_ReturnsFailure()
    {
        // Arrange: the handler fails as an unreachable host does
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler((_, _) => throw new HttpRequestException("No such host is known.")));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure that says GitHub could not be reached
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Contains("No such host is known.", result.Reason);
    }

    /// <summary>
    ///     Test that an answer that does not come within the time limit is returned as a failure.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_Timeout_ReturnsFailure()
    {
        // Arrange: the handler never answers until canceled; the client's time limit is short
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            timeout: TimeSpan.FromMilliseconds(100));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure, not an exception
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Contains("did not answer", result.Reason);
    }

    /// <summary>
    ///     Test that an answer that is not a release (malformed JSON, missing or unreadable fields) is
    ///     returned as a failure.
    /// </summary>
    /// <param name="json">The answer.</param>
    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("{\"html_url\":\"https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3\"}")]
    [InlineData("{\"tag_name\":\"latest\",\"html_url\":\"https://github.com/demaconsulting/AgentControl/releases/tag/1.2.3\"}")]
    [InlineData("{\"tag_name\":\"1.2.3\"}")]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_MalformedJson_ReturnsFailure(string json)
    {
        // Arrange: GitHub answers with something that is not a usable release
        using var client = new GitHubReleaseClient("1.0.0", handler: FakeHttpMessageHandler.Json(json));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure, not an exception
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    /// <summary>
    ///     Test that the caller's own cancellation is thrown, not reported as a failure.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_CallerCanceled_ThrowsOperationCanceledException()
    {
        // Arrange: a handler that waits until canceled, and a canceled token
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act / Assert: the cancellation is thrown
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetLatestReleaseAsync(cancellation.Token));
    }

    /// <summary>
    ///     Test that a release tag with a fourth numeric segment is read as that four-part version.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_FourPartTag_ParsesVersionWithRevision()
    {
        // Arrange: GitHub answers with the four-part tag 1.2.3.4
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3.4")));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: found, with the fourth segment kept
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal("1.2.3.4", result.Release!.Version.ToString());
        Assert.Equal(4, result.Release.Version.Revision);
    }

    /// <summary>
    ///     Test that a release tag with build metadata is a usable release whose version keeps the
    ///     metadata, which takes no part in the comparison.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_TagWithBuildMetadata_ParsesVersionWithMetadata()
    {
        // Arrange: GitHub answers with the tag 1.2.3+build.5
        using var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3+build.5")));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: found, with the metadata kept and the same precedence as 1.2.3
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal("build.5", result.Release!.Version.Metadata);
        Assert.Equal(0, result.Release.Version.CompareTo(new PackageVersion(1, 2, 3)));
    }

    /// <summary>
    ///     Test that an empty answer body is returned as a failure that says the answer was not readable.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_EmptyBody_ReturnsFailure()
    {
        // Arrange: GitHub answers 200 with no body
        using var client = new GitHubReleaseClient("1.0.0", handler: FakeHttpMessageHandler.Json(string.Empty));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure, not an exception
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Null(result.Release);
        Assert.Equal("GitHub's answer was not readable", result.Reason);
    }

    /// <summary>
    ///     Test that an I/O error while the answer is read is returned as a failure, not thrown.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_IOExceptionReadingAnswer_ReturnsFailure()
    {
        // Arrange: the connection breaks while the answer is read
        var logger = new ListLogger();
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler((_, _) => throw new IOException("The connection was reset.")),
            logger: logger);

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a logged failure that says the answer could not be read
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Contains("could not be read", result.Reason);
        Assert.Contains("The connection was reset.", result.Reason);
        Assert.Contains(logger.Snapshot(), line => line.Contains("could not be read"));
    }

    /// <summary>
    ///     Test that a body that fails with an I/O error while it is streamed is returned as a failure, not
    ///     thrown.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_BodyStreamFails_ReturnsFailure()
    {
        // Arrange: the answer's body throws an I/O error when it is read
        using var client = new GitHubReleaseClient(
            "1.0.0",
            // codeql[cs/local-not-disposed] The response is returned to the HttpClient under test, which owns and disposes it
            handler: new FakeHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new FailingContent()
            })));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure, not an exception
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Null(result.Release);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    /// <summary>
    ///     Test that a call after the client was disposed ends in an <see cref="ObjectDisposedException"/>
    ///     through the task, not in a failure result.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        // Arrange: a client that was disposed
        var client = new GitHubReleaseClient(
            "1.0.0", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3")));
        client.Dispose();

        // Act / Assert: the call faults with the disposal
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => client.GetLatestReleaseAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Test that a missing version argument is refused.
    /// </summary>
    [Fact]
    public void GitHubReleaseClient_Constructor_NullUserAgentVersion_ThrowsArgumentNullException()
    {
        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => new GitHubReleaseClient(null!));
    }

    /// <summary>
    ///     Test that an address that is relative or is not http or https is refused.
    /// </summary>
    /// <param name="address">The address text.</param>
    [Theory]
    [InlineData("/repos/demaconsulting/AgentControl/releases/latest")]
    [InlineData("ftp://api.github.com/releases/latest")]
    [InlineData("file:///C:/releases/latest")]
    public void GitHubReleaseClient_Constructor_EndpointNotAbsoluteHttp_ThrowsArgumentException(string address)
    {
        // Arrange
        var endpoint = new Uri(address, UriKind.RelativeOrAbsolute);

        // Act / Assert
        var exception = Assert.Throws<ArgumentException>(() => new GitHubReleaseClient("1.0.0", endpoint));
        Assert.Equal("endpoint", exception.ParamName);
    }

    /// <summary>
    ///     Test that a time limit that is zero or negative is refused.
    /// </summary>
    /// <param name="milliseconds">The time limit in milliseconds.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GitHubReleaseClient_Constructor_TimeoutNotPositive_ThrowsArgumentOutOfRangeException(int milliseconds)
    {
        // Arrange
        var timeout = TimeSpan.FromMilliseconds(milliseconds);

        // Act / Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new GitHubReleaseClient("1.0.0", timeout: timeout));
    }

    /// <summary>
    ///     Test that an http address of its own is accepted and is the one asked.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_HttpEndpoint_RequestsThatAddress()
    {
        // Arrange: a local http address in place of GitHub's
        var endpoint = new Uri("http://localhost:8080/releases/latest");
        var handler = FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3"));
        using var client = new GitHubReleaseClient("1.0.0", endpoint, handler);

        // Act: ask for the latest release
        await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: that address was asked
        Assert.Equal(endpoint, Assert.Single(handler.Requests).RequestUri);
    }

    /// <summary>
    ///     Test that a version that is not a valid header token is left out of the User-Agent header, which
    ///     then names only AgentControl, and that surrounding blanks are trimmed from one that is valid.
    /// </summary>
    /// <param name="version">The version text given to the client.</param>
    /// <param name="expected">The expected User-Agent header.</param>
    [Theory]
    [InlineData("1.0 beta", "AgentControl")]
    [InlineData("1.0/beta", "AgentControl")]
    [InlineData("  1.4.0  ", "AgentControl/1.4.0")]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_InvalidUserAgentVersion_FallsBackToProductName(
        string version, string expected)
    {
        // Arrange: a fake handler that records the request
        var handler = FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.2.3"));
        using var client = new GitHubReleaseClient(version, handler: handler);

        // Act: ask for the latest release
        await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: the header GitHub needs, with or without the version
        Assert.Equal(expected, Assert.Single(handler.Requests).Headers.UserAgent.ToString());
    }

    /// <summary>
    ///     Test that disposing the client while a call waits ends the call as a cancellation, not as the
    ///     failure "GitHub did not answer".
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_DisposedDuringCall_ThrowsOperationCanceledException()
    {
        // Arrange: a handler that waits until canceled and tells when the request has arrived
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler(async (_, token) =>
            {
                arrived.TrySetResult();
                await Task.Delay(Timeout.Infinite, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));
        var call = client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);
        await arrived.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act: dispose the client while the call waits
        client.Dispose();

        // Assert: the call ends as a cancellation, never as a result that blames GitHub
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    /// <summary>
    ///     Test that a time-out is always reported as "GitHub did not answer", even when the client is
    ///     disposed after the time limit ran out and before the call has seen the cancellation: the
    ///     disposal must not turn the time-out into a cancellation.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_DisposedAfterTimeout_StillReportsTheTimeout()
    {
        // Arrange: a handler that waits until the time limit cancels it, and then - before it reports the
        // cancellation to the client - disposes the client, so the disposal certainly follows the time-out
        GitHubReleaseClient? client = null;
        client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler(async (_, token) =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    client!.Dispose();
                    throw;
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            timeout: TimeSpan.FromMilliseconds(100));

        // Act: ask for the latest release
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: the time-out is a failure result, not a cancellation
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.Contains("did not answer", result.Reason);
    }

    /// <summary>
    ///     Test that when the client is disposed first and the time limit runs out afterwards, the call is
    ///     still a cancellation: whichever end comes first is the cause.
    /// </summary>
    [Fact]
    public async Task GitHubReleaseClient_GetLatestReleaseAsync_TimeoutAfterDispose_StillThrowsOperationCanceledException()
    {
        // Arrange: a handler that tells when the request has arrived and, once canceled, waits until the
        // time limit has certainly run out before it reports the cancellation
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new GitHubReleaseClient(
            "1.0.0",
            handler: new FakeHttpMessageHandler(async (_, token) =>
            {
                arrived.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(1300), CancellationToken.None);
                    throw;
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            timeout: TimeSpan.FromSeconds(1));
        var call = client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);
        await arrived.Task.WaitAsync(TestContext.Current.CancellationToken);

        // Act: dispose at once (long before the time limit), then let the time limit pass
        client.Dispose();

        // Assert: the call ends as a cancellation
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
    }

    /// <summary>
    ///     HTTP content that fails with an I/O error when it is streamed.
    /// </summary>
    private sealed class FailingContent : HttpContent
    {
        /// <inheritdoc />
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new IOException("The connection was reset.");

        /// <inheritdoc />
        protected override bool TryComputeLength(out long length)
        {
            length = -1;
            return false;
        }
    }
}
