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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.UpdateCheck;
using Microsoft.Extensions.Time.Testing;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Headless subsystem tests of the release notice in the LauncherUI windows: the notice under the
///     app bar, the About window's "Check for updates" and the Settings window's Updates section.
/// </summary>
/// <remarks>
///     The release look-up is a fake (no network), answered on the thread pool; the results are
///     applied on the headless UI thread, which refuses blocking calls.
/// </remarks>
public sealed class UpdateNoticeWindowTests : IDisposable
{
    /// <summary>
    ///     The release page of the fake release.
    /// </summary>
    private static readonly Uri ReleasePage = new("https://github.com/demaconsulting/AgentControl/releases/tag/9.9.9");

    /// <summary>
    ///     The temporary folders to remove.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a newer release shows the notice under the app bar, with its version and its four
    ///     choices all in view at the window's narrowest width, and that a choice hides it.
    /// </summary>
    [Fact]
    public void MainWindow_UpdateAvailable_ShowsNoticeUnderAppBarWithItsChoices() => HeadlessTestApp.Run(() =>
    {
        // Arrange: a release build 1.0.0 whose check finds 9.9.9, in a window at its minimum width
        var viewModel = new MainWindowViewModel(
            new AppSettings(),
            configDirectory: CreateTempDirectory(),
            saveSettings: _ => { },
            releaseLookup: _ => Task.FromResult(Found("9.9.9")),
            runningVersion: "1.0.0",
            updateCheckDelay: TimeSpan.Zero);
        var window = new MainWindow { DataContext = viewModel, Width = 560 };

        // Act: show the window; the check starts and its result is applied on the UI thread
        window.Show();
        HeadlessTestApp.RunJobsUntil(() => viewModel.UpdateNotice.IsVisible, "The release notice was not shown.");
        Dispatcher.UIThread.RunJobs();

        // Assert: the notice is shown below the app bar with the version and every choice in view
        var notice = window.FindControl<Border>("UpdateNotice");
        var appBar = window.FindControl<Border>("AppBar");
        Assert.NotNull(notice);
        Assert.NotNull(appBar);
        Assert.True(notice.IsVisible);
        Assert.True(notice.Bounds.Top >= appBar.Bounds.Bottom);
        Assert.Equal("AgentControl 9.9.9 is available", window.FindControl<TextBlock>("UpdateNoticeText")!.Text);
        foreach (var name in new[]
                 {
                     "UpdateNoticeViewReleaseButton", "UpdateNoticeRemindButton", "UpdateNoticeSkipButton",
                     "UpdateNoticeDontCheckButton"
                 })
        {
            var button = window.FindControl<Button>(name);
            Assert.NotNull(button);
            Assert.True(button.IsEffectivelyVisible);
            var right = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), window);
            Assert.NotNull(right);
            Assert.True(right.Value.X <= window.Bounds.Width, $"{name} is clipped at the window's right edge.");
        }

        // Act: remind me in a week
        DialogWindowTests.ClickMenuItem(window, "UpdateNoticeRemindButton", "UpdateNoticeRemindWeekItem");
        Dispatcher.UIThread.RunJobs();

        // Assert: the notice is gone and the reminder stored
        Assert.False(notice.IsVisible);
        Assert.NotNull(viewModel.Settings.UpdateRemindAfter);
        window.Close();
    });

    /// <summary>
    ///     Test that the About window's "Check for updates" shows the answer, and offers the newer
    ///     release's page.
    /// </summary>
    [Fact]
    public void AboutWindow_CheckForUpdates_ShowsTheResult() => HeadlessTestApp.Run(() =>
    {
        // Arrange: a release build 1.0.0 whose check finds 9.9.9
        var settings = new AppSettings();
        var opened = new List<Uri>();
        var updates = new UpdateNoticeViewModel(
            "1.0.0",
            _ => Task.FromResult(Found("9.9.9")),
            () => settings,
            change => change(settings),
            page =>
            {
                opened.Add(page);
                return Task.CompletedTask;
            },
            TimeProvider.System);
        var about = new AboutWindow(updates);
        about.Show();
        var viewRelease = about.FindControl<Button>("AboutViewReleaseButton");
        Assert.NotNull(viewRelease);
        Assert.False(viewRelease.IsVisible);

        // Act: check for updates and wait for the answer
        DialogWindowTests.Click(about, "AboutCheckForUpdatesButton");
        HeadlessTestApp.RunJobsUntil(() => updates.ManualReleaseAvailable, "The check did not answer.");
        Dispatcher.UIThread.RunJobs();

        // Assert: the answer is shown with View release, which opens the page
        Assert.Equal("AgentControl 9.9.9 is available.", about.FindControl<TextBlock>("AboutUpdateCheckText")!.Text);
        Assert.True(viewRelease.IsVisible);
        DialogWindowTests.Click(about, "AboutViewReleaseButton");
        HeadlessTestApp.RunJobsUntil(() => opened.Count == 1, "The release page was not opened.");
        Assert.Equal(ReleasePage, opened[0]);
        about.Close();
    });

    /// <summary>
    ///     Test that the Settings window's Updates section shows the switch (on by default), the skipped
    ///     version and the reminder, and that Reset clears both choices.
    /// </summary>
    [Fact]
    public void SettingsWindow_UpdatesSection_ShowsSwitchChoicesAndReset() => HeadlessTestApp.Run(() =>
    {
        // Arrange: a skipped version and a reminder are stored
        var remindAfter = new DateTimeOffset(2027, 3, 22, 9, 30, 0, TimeSpan.Zero);
        var initial = new AppSettings { SkippedUpdateVersion = "1.3.0", UpdateRemindAfter = remindAfter };
        var viewModel = new SettingsWindowViewModel(
            initial,
            _ => Task.CompletedTask,
            folderExists: (_, _) => Task.FromResult(true),
            timeProvider: new FakeTimeProvider(remindAfter.AddDays(-21)));
        var window = new SettingsWindow(viewModel);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var choices = window.FindControl<TextBlock>("UpdateChoicesText");
        var reset = window.FindControl<Button>("ResetUpdateChoicesButton");
        Assert.NotNull(choices);
        Assert.NotNull(reset);

        // Assert: the switch is on and both choices are described
        Assert.True(window.FindControl<CheckBox>("CheckForUpdatesCheckBox")!.IsChecked);
        Assert.Contains("Skipped version: 1.3.0.", choices.Text);
        Assert.Contains(SettingsWindowViewModel.FormatReminder(remindAfter), choices.Text);
        Assert.True(reset.IsEffectivelyEnabled);

        // Act: Reset
        DialogWindowTests.Click(window, "ResetUpdateChoicesButton");
        Dispatcher.UIThread.RunJobs();

        // Assert: nothing is skipped or reminded any more, and Reset has nothing left to clear
        Assert.Equal("No version is skipped and no reminder is set.", choices.Text);
        Assert.False(reset.IsEffectivelyEnabled);
        window.Close();
    });

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A background settings write may still hold the folder; leaving it is harmless
            }
        }
    }

    /// <summary>
    ///     Builds a found release of a version, with <see cref="ReleasePage"/>.
    /// </summary>
    /// <param name="version">The version text.</param>
    /// <returns>The look-up result.</returns>
    private static ReleaseLookupResult Found(string version)
    {
        Assert.True(PackageVersion.TryParse(version, out var parsed));
        return ReleaseLookupResult.FoundRelease(new LatestRelease(parsed!, ReleasePage));
    }

    /// <summary>
    ///     Creates a unique temporary folder, removed on disposal.
    /// </summary>
    /// <returns>The folder's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlHeadless-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
