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

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace DemaConsulting.AgentControl.UiTests;

/// <summary>
///     End-to-end test of the release notice: the background check, the About window's "Check for
///     updates" and "Don't check for updates", against a local stand-in for GitHub's latest-release
///     resource (<see cref="MockReleaseServer"/>), so the test never contacts GitHub.
/// </summary>
public sealed class UpdateCheckTests
{
    /// <summary>
    ///     A release build (1.0.0 given through <c>--update-check-version</c>) whose check finds release
    ///     9.9.9 shows the notice under the app bar shortly after start-up; About's "Check for updates"
    ///     reports the same release; and "Don't check for updates" hides the notice and turns the setting
    ///     off in the settings file.
    /// </summary>
    [Fact]
    public async Task UpdateCheck_NewerReleasePublished_ShowsNoticeReportsItInAboutAndTurnsOffFromNotice()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: GitHub's stand-in announces 9.9.9 to a running 1.0.0
        await using var server = await MockReleaseServer.StartAsync("9.9.9");
        using var context = new AgentControlTestContext
        {
            UpdateCheckUrl = server.LatestReleaseUrl,
            UpdateCheckVersion = "1.0.0"
        };

        // Act: launch; the background check runs shortly after start-up
        var mainWindow = context.Launch();
        var noticeText = Retry.WhileNull(
            () => mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("UpdateNoticeText"))?.AsLabel(),
            timeout: TimeSpan.FromSeconds(45),
            interval: TimeSpan.FromMilliseconds(250),
            ignoreException: true).Result;

        // Assert: the notice shows the version and its choices
        Assert.NotNull(noticeText);
        Assert.Equal("AgentControl 9.9.9 is available", noticeText.Text);
        foreach (var id in new[]
                 {
                     "UpdateNoticeViewReleaseButton", "UpdateNoticeRemindButton", "UpdateNoticeSkipButton",
                     "UpdateNoticeDontCheckButton"
                 })
        {
            Assert.NotNull(mainWindow.FindFirstDescendant(cf => cf.ByAutomationId(id)));
        }

        // Act: About's "Check for updates"
        mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("OpenAboutButton"))!.AsButton().Invoke();
        var about = context.WaitForWindowWithDescendant("AboutCheckForUpdatesButton", TimeSpan.FromSeconds(15));
        Assert.NotNull(about);
        about.FindFirstDescendant(cf => cf.ByAutomationId("AboutCheckForUpdatesButton"))!.AsButton().Invoke();
        var answer = Retry.WhileFalse(
            () => about.FindFirstDescendant(cf => cf.ByAutomationId("AboutUpdateCheckText"))?.AsLabel().Text
                  == "AgentControl 9.9.9 is available.",
            timeout: TimeSpan.FromSeconds(30),
            interval: TimeSpan.FromMilliseconds(250),
            ignoreException: true).Result;

        // Assert: the same release is reported, with View release, and GitHub's stand-in was asked twice
        Assert.True(answer, "About did not report release 9.9.9.");
        Assert.NotNull(about.FindFirstDescendant(cf => cf.ByAutomationId("AboutViewReleaseButton")));
        Assert.Equal(2, server.RequestCount);
        about.FindFirstDescendant(cf => cf.ByAutomationId("AboutCloseButton"))!.AsButton().Invoke();

        // Act: "Don't check for updates" (never "View release": nothing is opened in a browser here)
        Retry.WhileNull(
            () => mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("UpdateNoticeDontCheckButton"))?.AsButton(),
            timeout: TimeSpan.FromSeconds(10),
            ignoreException: true).Result!.Invoke();
        var hidden = Retry.WhileFalse(
            () => mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("UpdateNoticeText")) is null,
            timeout: TimeSpan.FromSeconds(10),
            ignoreException: true).Result;
        var settingsFile = Path.Combine(context.ConfigDirectory, "settings.json");
        var turnedOff = Retry.WhileFalse(
            () => File.Exists(settingsFile)
                  && SharedFile.ReadAllText(settingsFile).Contains("\"CheckForUpdates\": false", StringComparison.Ordinal),
            timeout: TimeSpan.FromSeconds(15),
            interval: TimeSpan.FromMilliseconds(250),
            ignoreException: true).Result;

        // Assert: the notice is gone and the setting is off in the file
        Assert.True(hidden, "The release notice is still shown.");
        Assert.True(turnedOff, "The settings file does not turn the release check off.");
    }
}
