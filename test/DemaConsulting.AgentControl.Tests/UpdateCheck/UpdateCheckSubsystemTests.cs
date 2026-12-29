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
    ///     Test that a newer release published on GitHub is found and announced to a release build.
    /// </summary>
    [Fact]
    public async Task UpdateCheckSubsystem_LatestRelease_NewerReleasePublished_IsFoundAndAnnounced()
    {
        // Arrange: a release build 1.2.3 and GitHub answering with release 1.3.0
        var running = UpdatePolicy.GetCheckableVersion("1.2.3+abc");
        using var client = new GitHubReleaseClient(
            "1.2.3",
            handler: FakeHttpMessageHandler.Json(FakeHttpMessageHandler.ReleaseJson(
                "1.3.0", "https://github.com/demaconsulting/AgentControl/releases/tag/1.3.0")));

        // Act: look the release up and decide
        var result = await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken);

        // Assert: found and announced
        Assert.NotNull(running);
        Assert.Equal(ReleaseLookupOutcome.Found, result.Outcome);
        Assert.True(UpdatePolicy.ShouldNotify(running, result.Release!, null, null, Now));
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

        // Act: decide with the version skipped, and with a week's reminder
        var skipped = UpdatePolicy.ShouldNotify(running!, result.Release!, "1.3.0", null, Now);
        var reminded = UpdatePolicy.ShouldNotify(
            running!, result.Release!, null, UpdatePolicy.RemindAfter(UpdateReminderDelay.OneWeek, Now), Now);

        // Assert: neither is announced
        Assert.False(skipped);
        Assert.False(reminded);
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
