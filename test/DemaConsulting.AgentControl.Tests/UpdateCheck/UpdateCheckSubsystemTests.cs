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
using DemaConsulting.AgentControl.UpdateCheck;

namespace DemaConsulting.AgentControl.Tests.UpdateCheck;

/// <summary>
///     Subsystem tests for the UpdateCheck subsystem: the release client and the notice policy working
///     together, with a fake HTTP handler in place of GitHub.
/// </summary>
public class UpdateCheckSubsystemTests
{
    /// <summary>
    ///     A fixed clock reading for the tests.
    /// </summary>
    private static readonly DateTimeOffset Now = new(2027, 3, 15, 9, 30, 0, TimeSpan.Zero);

    /// <summary>
    ///     Test that a newer release published on GitHub is found, with its version and page, by an
    ///     anonymous request and announced to a release build.
    /// </summary>
    [Fact]
    public async Task UpdateCheckSubsystem_LatestRelease_NewerReleasePublished_IsFoundAndAnnounced()
    {
        // Arrange: a release build 1.2.3 and GitHub answering with release 1.3.0
        var running = UpdatePolicy.GetCheckableVersion("1.2.3+abc");
        var handler = FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson(
            "1.3.0", "https://github.com/demaconsulting/AgentControl/releases/tag/1.3.0"));
        using var client = new GitHubReleaseClient("1.2.3", handler: handler);

        // Act: look the release up and decide
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: found with its version and page, and announced
        Assert.NotNull(running);
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal("1.3.0", result.Release!.Version.ToString());
        Assert.Equal(new Uri("https://github.com/demaconsulting/AgentControl/releases/tag/1.3.0"), result.Release.Page);
        Assert.True(UpdatePolicy.ShouldNotify(running, result.Release, null, null, Now));

        // Assert: the one request carried no credential and no cookie
        var request = Assert.Single(handler.Requests);
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Cookie"));
        Assert.False(request.Headers.Contains("Proxy-Authorization"));
    }

    /// <summary>
    ///     Test that a latest release that is a draft or a prerelease is no usable release, not a
    ///     failure, and announces nothing.
    /// </summary>
    /// <param name="tag">The release tag.</param>
    /// <param name="draft">The draft flag.</param>
    /// <param name="prerelease">The prerelease flag.</param>
    [Theory]
    [InlineData("1.3.0", true, false)]
    [InlineData("1.3.0", false, true)]
    [InlineData("1.3.0-beta.1", false, false)]
    public async Task UpdateCheckSubsystem_LatestRelease_DraftOrPrerelease_NoUsableReleaseAndNothingAnnounced(
        string tag, bool draft, bool prerelease)
    {
        // Arrange: GitHub answering a release build 1.2.3 with a draft or a prerelease
        using var client = new GitHubReleaseClient(
            "1.2.3",
            handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson(tag, draft: draft, prerelease: prerelease)));

        // Act: look the release up
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: no usable release, so there is nothing to announce
        Assert.Equal(ReleaseLookupOutcome.NoUsableRelease, result.Outcome);
        Assert.Null(result.Release);
    }

    /// <summary>
    ///     Test that a release whose page is not the release's own page of the AgentControl repository on
    ///     GitHub is a failure and announces nothing.
    /// </summary>
    /// <param name="page">The release page address.</param>
    [Theory]
    [InlineData("https://example.com/demaconsulting/AgentControl/releases/tag/1.3.0")]
    [InlineData("https://github.com/someone/else/releases/tag/1.3.0")]
    [InlineData("https://github.com/demaconsulting/AgentControl/releases/download/1.3.0/AgentControl.msi")]
    [InlineData("not an address")]
    public async Task UpdateCheckSubsystem_LatestRelease_PageNotTheReleasePage_FailedAndNothingAnnounced(string page)
    {
        // Arrange: GitHub's answer names a newer release with another page
        using var client = new GitHubReleaseClient(
            "1.2.3", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.3.0", page)));

        // Act: look the release up
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: a failure with a reason, and no release to announce
        Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
        Assert.Null(result.Release);
    }

    /// <summary>
    ///     Test that every kind of failure is reported as a result, never as an exception, and announces
    ///     nothing.
    /// </summary>
    [Fact]
    public async Task UpdateCheckSubsystem_Failures_EachKind_ReportedWithoutException()
    {
        // Arrange: a rate limit, a network failure, a time-out and an unreadable answer
        var handlers = new HttpMessageHandler[]
        {
            FakeHttpMessageHandler.Json("{}", HttpStatusCode.TooManyRequests),
            new FakeHttpMessageHandler((_, _) => throw new HttpRequestException("The SSL connection could not be established.")),
            new FakeHttpMessageHandler(async (_, token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }),
            FakeHttpMessageHandler.Json("<html>not json</html>")
        };

        foreach (var handler in handlers)
        {
            using var client = new GitHubReleaseClient("1.2.3", handler: handler, timeout: TimeSpan.FromMilliseconds(100));

            // Act: look the release up
            var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

            // Assert: a failure with a reason, and no release to announce
            Assert.Equal(ReleaseLookupOutcome.Failed, result.Outcome);
            Assert.False(string.IsNullOrWhiteSpace(result.Reason));
            Assert.Null(result.Release);
        }
    }

    /// <summary>
    ///     Test that a skipped release, and any release while a reminder runs, is not announced.
    /// </summary>
    [Fact]
    public async Task UpdateCheckSubsystem_NotifyDecision_SkippedAndRemindedReleasesAreNotAnnounced()
    {
        // Arrange: GitHub answering with release 1.3.0 to a release build 1.2.3
        var running = UpdatePolicy.GetCheckableVersion("1.2.3");
        using var client = new GitHubReleaseClient(
            "1.2.3", handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.3.0")));
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);

        // Act: decide with the version skipped, and with a week's reminder
        var skipped = UpdatePolicy.ShouldNotify(running!, result.Release!, "1.3.0", null, Now);
        var reminded = UpdatePolicy.ShouldNotify(
            running!, result.Release!, null, UpdatePolicy.RemindAfter(UpdateReminderDelay.OneWeek, Now), Now);

        // Assert: neither is announced
        Assert.False(skipped);
        Assert.False(reminded);
    }

    /// <summary>
    ///     Test that a release found on GitHub is not announced to a build that is as new or newer, and
    ///     that a release newer than the skipped version is announced.
    /// </summary>
    /// <param name="runningVersion">The running build's version.</param>
    /// <param name="skippedVersion">The skipped version, or <see langword="null"/>.</param>
    /// <param name="expected">Whether the release 1.3.0 is announced.</param>
    [Theory]
    [InlineData("1.3.0", null, false)]
    [InlineData("1.4.0", null, false)]
    [InlineData("1.2.3", "1.2.5", true)]
    public async Task UpdateCheckSubsystem_NotifyDecision_SameOrOlderReleaseNotAnnouncedNewerThanSkippedIs(
        string runningVersion, string? skippedVersion, bool expected)
    {
        // Arrange: GitHub answering with release 1.3.0
        var running = UpdatePolicy.GetCheckableVersion(runningVersion);
        using var client = new GitHubReleaseClient(
            runningVersion, handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson("1.3.0")));
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Act: decide
        var announced = UpdatePolicy.ShouldNotify(running!, result.Release!, skippedVersion, null, Now);

        // Assert
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.Equal(expected, announced);
    }

    /// <summary>
    ///     Test that no background check is ever due while checking is turned off, however long ago the
    ///     last one was.
    /// </summary>
    [Fact]
    public void UpdateCheckSubsystem_CheckFrequency_CheckingOff_NeverDue()
    {
        // Act: the decisions with checking off, never checked, checked a year ago and checked "tomorrow"
        var neverChecked = UpdatePolicy.IsCheckDue(false, null, Now);
        var checkedAYearAgo = UpdatePolicy.IsCheckDue(false, Now.AddYears(-1), Now);
        var checkedInTheFuture = UpdatePolicy.IsCheckDue(false, Now.AddDays(1), Now);

        // Assert: none is due
        Assert.False(neverChecked);
        Assert.False(checkedAYearAgo);
        Assert.False(checkedInTheFuture);
    }

    /// <summary>
    ///     Test that a check is due at most once a day, and never for a development build.
    /// </summary>
    [Fact]
    public void UpdateCheckSubsystem_CheckFrequency_AtMostOncePerDayAndNeverForDevelopmentBuilds()
    {
        // Act: the decisions of a release build checked an hour ago and a day ago, and of a development build
        var checkedAnHourAgo = UpdatePolicy.IsCheckDue(true, Now.AddHours(-1), Now);
        var checkedADayAgo = UpdatePolicy.IsCheckDue(true, Now.AddDays(-1), Now);
        var developmentBuild = UpdatePolicy.GetCheckableVersion("0.0.0-run.12+abc");

        // Assert: only the day-old check is due again; a development build has no version to check with
        Assert.False(checkedAnHourAgo);
        Assert.True(checkedADayAgo);
        Assert.Null(developmentBuild);
    }
}
