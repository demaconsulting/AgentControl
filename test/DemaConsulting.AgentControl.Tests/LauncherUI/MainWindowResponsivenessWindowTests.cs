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
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Utilities;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Tests, at the level of the LauncherUI subsystem, that the main window stays responsive while it does
///     the slow things the user asks for - closing while the settings are written, closing at an
///     operating-system shutdown, and dropping many folders - each with a held background step and a
///     dispatcher heartbeat (jobs posted to the UI thread keep running while the step is held), and no
///     wall-clock assumption.
/// </summary>
/// <remarks>
///     These tests construct a real <see cref="MainWindow"/> in the headless platform, so they verify
///     subsystem requirements; the view model's own responsiveness is verified without any window in
///     <see cref="MainWindowResponsivenessTests"/>. Runs in the <c>RealProcess</c> collection because
///     showing cards spawns real git subprocesses as part of each card's background repo-state read.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowResponsivenessWindowTests : IDisposable
{
    /// <summary>
    ///     How many posted jobs the heartbeat runs while a step is held.
    /// </summary>
    private const int Beats = 20;

    private readonly List<string> _tempPaths = [];
    /// <summary>
    ///     Test that closing the window while the settings write is held does not freeze it: the close is
    ///     held back (the window stays open, disabled) while jobs posted to the UI thread keep running, and
    ///     once the write ends the window closes for real and the settings are on disk.
    /// </summary>
    [Fact]
    public void MainWindow_Close_WhileTheSettingsWriteIsHeld_KeepsTheUiPumpingUntilItEnds() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: a window whose settings write is held at a gate
        var configDirectory = CreateTempDirectory();
        using var release = new ManualResetEventSlim(false);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new MainWindowViewModel(
            new AppSettings(),
            configDirectory: configDirectory,
            saveSettings: settings =>
            {
                writing.TrySetResult();
                release.Wait();
                SettingsStore.Save(settings, configDirectory);
            });
        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var closed = false;
        window.Closed += (_, _) => closed = true;

        // Act: the user closes the window; the close's write is held
        window.Close();
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var beats = await HeartbeatAsync();

        // Assert: the UI thread kept running its jobs, and the window is waiting, not closed
        Assert.Equal(Beats, beats);
        Assert.False(closed);
        Assert.True(window.IsVisible);
        Assert.False(window.IsEnabled);
        Assert.False(viewModel.CloseSettingsWrite!.IsCompleted);

        // Act: a second attempt to close meanwhile changes nothing; then the write ends
        window.Close();
        Assert.False(closed);
        release.Set();
        await viewModel.CloseAsync();
        for (var attempt = 0; attempt < 400 && !closed; attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        // Assert: the window closed for real, and the settings were written first
        Assert.True(closed);
        Assert.True(File.Exists(Path.Combine(configDirectory, "settings.json")));
    });

    /// <summary>
    ///     Test that an operating-system shutdown, which cannot be deferred, still waits (bounded) for the
    ///     view model's close: with the settings write held for a moment, the window does not cancel the
    ///     shutdown, returns only once the write has ended, and the settings are on disk.
    /// </summary>
    [Fact]
    public void MainWindow_OsShutdown_WhileTheSettingsWriteIsHeld_WaitsForTheWriteAndDoesNotCancel() => HeadlessTestApp.Run(() =>
    {
        // Arrange: a window whose settings write waits at a gate that a worker opens shortly
        var configDirectory = CreateTempDirectory();
        using var release = new ManualResetEventSlim(false);
        var viewModel = new MainWindowViewModel(
            new AppSettings(),
            configDirectory: configDirectory,
            saveSettings: settings =>
            {
                release.Wait();
                SettingsStore.Save(settings, configDirectory);
            });
        var window = new MainWindow { DataContext = viewModel, ShutdownCloseLimit = TimeSpan.FromSeconds(30) };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            release.Set();
        });

        // Act: the operating system announces its shutdown to the window
        var canceled = AnnounceOsShutdown(window);

        // Assert: the shutdown was not canceled, and the close had finished by the time it returned
        Assert.False(canceled);
        Assert.True(viewModel.CloseSettingsWrite!.IsCompleted);
        Assert.True(File.Exists(Path.Combine(configDirectory, "settings.json")));
    });

    /// <summary>
    ///     Test that the shutdown's wait is bounded: with the settings write held for good, the window
    ///     gives up after its limit, still does not cancel the shutdown, and the held write is not complete.
    /// </summary>
    [Fact]
    public void MainWindow_OsShutdown_WhenTheCloseNeverFinishes_GivesUpAfterTheLimit() => HeadlessTestApp.Run(() =>
    {
        // Arrange: a settings write held until the test ends, and a short limit for the shutdown's wait
        var configDirectory = CreateTempDirectory();
        using var release = new ManualResetEventSlim(false);
        var viewModel = new MainWindowViewModel(
            new AppSettings(),
            configDirectory: configDirectory,
            settingsFlushTimeout: TimeSpan.FromSeconds(60),
            saveSettings: settings =>
            {
                release.Wait();
                SettingsStore.Save(settings, configDirectory);
            });
        var window = new MainWindow { DataContext = viewModel, ShutdownCloseLimit = TimeSpan.FromMilliseconds(200) };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            // Act: the operating system announces its shutdown to the window
            var canceled = AnnounceOsShutdown(window);

            // Assert: the window did not wait for good, and did not cancel the shutdown
            Assert.False(canceled);
            Assert.False(viewModel.CloseSettingsWrite!.IsCompleted);
        }
        finally
        {
            release.Set();
            Assert.True(viewModel.CloseSettingsWrite!.Wait(TimeSpan.FromSeconds(30)));
        }
    });

    /// <summary>
    ///     Test that an operating-system shutdown that arrives while a user close is already awaiting the
    ///     view model's close is not ignored: the window does not cancel it, waits (bounded) on the same
    ///     shared close task, and the window then closes once the held write ends.
    /// </summary>
    [Fact]
    public void MainWindow_OsShutdown_WhileAUserCloseIsInProgress_DoesNotCancelWaitsBoundedAndTheWindowCloses() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: a window whose settings write is held; a short limit for the shutdown's wait
        var configDirectory = CreateTempDirectory();
        using var release = new ManualResetEventSlim(false);
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var viewModel = new MainWindowViewModel(
            new AppSettings(),
            configDirectory: configDirectory,
            settingsFlushTimeout: TimeSpan.FromSeconds(60),
            saveSettings: settings =>
            {
                writing.TrySetResult();
                release.Wait();
                SettingsStore.Save(settings, configDirectory);
            });
        var window = new MainWindow { DataContext = viewModel, ShutdownCloseLimit = TimeSpan.FromMilliseconds(200) };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var closed = false;
        window.Closed += (_, _) => closed = true;

        try
        {
            // Act: the user closes the window (held back, the write is held), then the system shuts down
            window.Close();
            await writing.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.False(window.IsEnabled);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var canceled = AnnounceOsShutdown(window);
            stopwatch.Stop();

            // Assert: the shutdown was not canceled; the wait was bounded (the write is still held)
            Assert.False(canceled);
            Assert.False(viewModel.CloseSettingsWrite!.IsCompleted);
            Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(150));

            // Act: the write ends (the window may already have gone: the shutdown let it)
            release.Set();
            await viewModel.CloseAsync();
            for (var attempt = 0; attempt < 400 && !closed; attempt++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            // Assert: the window closed, and the settings were written
            Assert.True(closed);
            Assert.True(File.Exists(Path.Combine(configDirectory, "settings.json")));
        }
        finally
        {
            release.Set();
        }
    });

    /// <summary>
    ///     Test that folders dropped from the file manager are turned into paths in the background add and
    ///     not by the drop handler: with the conversion of two hundred dropped items held, the UI thread
    ///     keeps running its jobs, nothing is added yet and the strip shows the add; released, the add
    ///     completes and tells what became of every folder.
    /// </summary>
    [Fact]
    public void MainWindow_DropTwoHundredFolders_ConversionHeldWhileTheUiKeepsPumping() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: a window with no repos, two hundred plain folders, and a held path conversion
        var viewModel = new MainWindowViewModel(new AppSettings(), configDirectory: CreateTempDirectory());
        var window = new MainWindow { DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var folders = Enumerable.Range(0, 200).Select(index => CreatePlainFolder("folder" + index)).ToArray();
        var convert = window.StoragePathExtractor;
        var converting = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);
        window.StoragePathExtractor = items =>
        {
            converting.TrySetResult(items.Count);
            release.Wait();
            return convert(items);
        };
        var panel = window.FindControl<Border>("EmptyStatePanel")!;
        var center = panel.TranslatePoint(new Point(panel.Bounds.Width / 2, panel.Bounds.Height / 2), window)!.Value;

        try
        {
            // Act: drop all of them on the empty-state panel; the conversion is held
            RepoReorderWindowTests.DropExternal(window, center, folders);
            var itemCount = await converting.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            var beats = await HeartbeatAsync();

            // Assert: the conversion got all two hundred items, the UI thread kept running its jobs while
            // it was held, and the add is under way but has added nothing
            Assert.Equal(200, itemCount);
            Assert.Equal(Beats, beats);
            Assert.False(viewModel.PendingAddRepos.IsCompleted);
            Assert.True(viewModel.GlobalProgress.IsActive);
            Assert.Empty(viewModel.RepoCards);

            // Act: the conversion ends
            release.Set();
            await RepoReorderWindowTests.SettleAddsAsync(viewModel);

            // Assert: every folder was looked at (none is a repository, so the user is told so)
            var message = Assert.Single(window.OwnedWindows.OfType<MessageBoxWindow>());
            Assert.StartsWith(
                "Added 0 of 200 folders.", message.FindControl<TextBlock>("MessageText")!.Text, StringComparison.Ordinal);
            message.Close();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Announces an operating-system shutdown to a window the way the platform does (Avalonia's internal
    ///     closing step, which raises <see cref="Window.Closing"/> with <see cref="WindowCloseReason.OSShutdown"/>).
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns><see langword="true"/> when the window canceled the shutdown.</returns>
    private static bool AnnounceOsShutdown(Window window)
    {
        var handleClosing = typeof(Window).GetMethod("HandleClosing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Avalonia's Window.HandleClosing was not found.");
        return (bool)handleClosing.Invoke(window, [WindowCloseReason.OSShutdown])!;
    }

    /// <summary>
    ///     Deletes the temporary folders the tests created.
    /// </summary>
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
                // A background step may still have the folder open; a left-over temporary folder is harmless
            }
        }
    }

    /// <summary>
    ///     Runs jobs posted to the UI thread one after the other, each completing only when the UI thread has
    ///     run it - the proof that the UI thread is not blocked.
    /// </summary>
    /// <returns>How many of the posted jobs ran.</returns>
    private static async Task<int> HeartbeatAsync()
    {
        var beats = 0;
        for (var beat = 0; beat < Beats; beat++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => beats++, DispatcherPriority.Background, TestContext.Current.CancellationToken);
        }

        return beats;
    }

    /// <summary>
    ///     Creates a unique temporary directory that is removed on disposal.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlResponsiveWindow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <summary>
    ///     Creates a folder that is not a Git repository.
    /// </summary>
    /// <param name="name">The folder's name.</param>
    /// <returns>The folder's path.</returns>
    private string CreatePlainFolder(string name)
    {
        var path = Path.Combine(CreateTempDirectory(), name);
        Directory.CreateDirectory(path);
        return path;
    }
}
