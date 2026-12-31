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

using System.Collections.Specialized;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Utilities;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests of the view model's responsiveness while it adds many repositories: the folders of an
///     add are produced and inspected away from the caller, and the repo lists are updated with a handful
///     of change notifications. No window is constructed (the window's own responsiveness is verified in
///     <see cref="MainWindowResponsivenessWindowTests"/>).
/// </summary>
/// <remarks>
///     Runs in the <c>RealProcess</c> collection because showing cards spawns real git subprocesses as
///     part of each card's background repo-state read.
/// </remarks>
[Collection("RealProcess")]
public sealed class MainWindowResponsivenessTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that the folders of an add that are produced by a function are produced in the background,
    ///     not by the caller: with the function held, the caller has its task back, nothing is added yet and
    ///     the function runs on another (unguarded) thread; released, the folder is added.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_EnqueueAddReposFrom_PathsFunctionHeld_CallerIsNotHeldAndNothingAddedYet() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: a view model with no repos and a path function held at a gate
        var callingThread = Environment.CurrentManagedThreadId;
        var viewModel = new MainWindowViewModel(
            new AppSettings { GitExecutablePath = Path.Combine(CreateTempDirectory(), "no-such-git.exe") },
            configDirectory: CreateTempDirectory());
        var folder = CreateRepoFolder("repo");
        var producing = new TaskCompletionSource<(int Thread, bool Guarded)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim(false);

        // Act: start the add; its function is asked for the paths when the add's turn comes
        var add = viewModel.EnqueueAddReposFromAsync(
            () =>
            {
                producing.TrySetResult((Environment.CurrentManagedThreadId, BlockingCallGuard.IsCurrentThreadGuarded));
                release.Wait();
                return [folder];
            },
            null);
        var ran = await producing.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // Assert: the caller got its task back at once, the function runs elsewhere, nothing is added yet
        Assert.NotEqual(callingThread, ran.Thread);
        Assert.False(ran.Guarded);
        Assert.False(add.IsCompleted);
        Assert.Empty(viewModel.RepoCards);

        // Act: the function ends
        release.Set();
        var result = await add;

        // Assert: the folder was added
        Assert.Equal(AddRepoResult.Added, Assert.Single(result.Outcomes).Result);
        Assert.Equal([folder], viewModel.RepoCards.Select(card => card.RepoPath));

        // Cleanup: close, so nothing still writes when the folders go
        await viewModel.CloseAsync();
    });

    /// <summary>
    ///     Test that adding two hundred repositories updates every repo list with a handful of change
    ///     notifications (a run of new items is one notification), not one per repo, and adds them all in
    ///     the order given.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_EnqueueAddRepos_TwoHundredRepos_UpdatesTheListsWithAHandfulOfChanges() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: two hundred repository folders and a git that cannot be started (so each card's facts
        // are read without spawning a process), with a counter on each list
        var repos = Enumerable.Range(0, 200).Select(index => CreateRepoFolder("repo" + index)).ToList();
        var viewModel = new MainWindowViewModel(
            new AppSettings { GitExecutablePath = Path.Combine(CreateTempDirectory(), "no-such-git.exe") },
            configDirectory: CreateTempDirectory());
        var repoCardChanges = new List<NotifyCollectionChangedEventArgs>();
        var displayedChanges = 0;
        var displayedCardChanges = 0;
        viewModel.RepoCards.CollectionChanged += (_, e) => repoCardChanges.Add(e);
        viewModel.DisplayedItems.CollectionChanged += (_, _) => displayedChanges++;
        viewModel.DisplayedRepoCards.CollectionChanged += (_, _) => displayedCardChanges++;

        // Act
        var outcomes = await viewModel.AddFoldersAsync(repos, null);

        // Assert: all added, in order, with a few notifications in all
        Assert.All(outcomes, outcome => Assert.Equal(AddRepoResult.Added, outcome.Result));
        Assert.Equal(repos, viewModel.RepoCards.Select(card => card.RepoPath));
        Assert.Equal(repos, viewModel.DisplayedRepoCards.Select(card => card.RepoPath));
        Assert.Equal(200, viewModel.DisplayedItems.Count);
        var change = Assert.Single(repoCardChanges);
        Assert.Equal(200, change.NewItems!.Count);
        Assert.True(displayedChanges <= 2, $"The displayed items changed {displayedChanges} times.");
        Assert.True(displayedCardChanges <= 2, $"The displayed cards changed {displayedCardChanges} times.");

        // Cleanup: close, so nothing still writes when the folders go
        await viewModel.CloseAsync();
    });

    /// <summary>
    ///     Test that reading a folder for an add is a guard point: on a thread the tests have guarded (the UI
    ///     thread) it is refused and recorded, so no UI code can inspect a folder there.
    /// </summary>
    [Fact]
    public void MainWindowViewModel_InspectFolder_OnGuardedThread_IsRefused()
    {
        // Arrange
        var folder = CreateRepoFolder("repo");
        BlockingCallGuard.TakeViolations();

        // Act
        Exception? refusal;
        using (BlockingCallGuard.GuardCurrentThread())
        {
            refusal = Record.Exception(
                () => MainWindowViewModel.InspectFolder(
                    folder, listed: false, "git", cancellationToken: TestContext.Current.CancellationToken));
        }

        // Assert
        Assert.IsType<BlockingCallOnGuardedThreadException>(refusal);
        Assert.Equal(["folder inspection"], BlockingCallGuard.TakeViolations());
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
    ///     Creates a unique temporary directory that is removed on disposal.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlResponsive-" + Guid.NewGuid().ToString("N"));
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

    /// <summary>
    ///     Creates a folder that looks like the top folder of a Git repository.
    /// </summary>
    /// <param name="name">The folder's name.</param>
    /// <returns>The folder's path.</returns>
    private string CreateRepoFolder(string name)
    {
        var path = CreatePlainFolder(name);
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main\n");
        return path;
    }
}
