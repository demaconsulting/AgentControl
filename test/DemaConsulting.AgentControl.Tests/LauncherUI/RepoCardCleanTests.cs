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

using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for the card's Clean: the dry run that says what would be removed, the clean itself,
///     and the card's busy and error badges around them.
/// </summary>
/// <remarks>
///     Git is a stub script (see <see cref="GitStub"/>) that answers <c>clean -n</c> and
///     <c>clean -f</c> with canned text, and the card's background work is held at a gate the test opens,
///     so every state is observed at a point the test controls; nothing waits on a timer.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardCleanTests : IDisposable
{
    /// <summary>
    ///     The files and folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that the dry run lists what git would remove and the nested repositories it would leave
    ///     alone, and leaves the card without a badge.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Preview_ListsEntriesAndSkippedRepositoriesWithoutBadge()
    {
        // Arrange
        var card = await CreateRefreshedCardAsync(PreviewCommand("Would remove scratch.txt\nWould remove build/\nWould skip repository sub/\n"));

        // Act
        var result = await card.PreviewCleanAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CleanPreviewKind.Ready, result.Kind);
        Assert.Equal(["scratch.txt", "build/"], result.Preview!.Entries);
        Assert.Equal(["sub/"], result.Preview.SkippedRepositories);
        Assert.False(card.IsBusy);
        Assert.False(card.ShowBusyBadge);
        Assert.False(card.ShowErrorBadge);
    }

    /// <summary>
    ///     Test that a repo with nothing to remove says so and shows no badge.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Preview_NothingToRemove_SaysSo()
    {
        // Arrange
        var card = await CreateRefreshedCardAsync(PreviewCommand(string.Empty));

        // Act
        var result = await card.PreviewCleanAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CleanPreviewKind.Ready, result.Kind);
        Assert.Empty(result.Preview!.Entries);
        Assert.Equal("Nothing to clean.", card.StatusMessage);
        Assert.False(card.ShowErrorBadge);
    }

    /// <summary>
    ///     Test that a dry run git refuses shows the error badge with git's message and no dialog.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Preview_GitRefuses_ShowsErrorBadgeWithGitMessage()
    {
        // Arrange
        var card = await CreateRefreshedCardAsync(
            new GitStub.Command("clean", "-n", Error: "fatal: boom, secret https://svc:sentinel@example.com/x.git", ExitCode: 128));
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        var result = await card.PreviewCleanAsync(TestContext.Current.CancellationToken);

        // Assert: failed, the badge has git's words with the secret redacted, and no message box was asked for
        Assert.Equal(CleanPreviewKind.Failed, result.Kind);
        Assert.Null(result.Preview);
        Assert.True(card.ShowErrorBadge);
        Assert.Contains("boom", card.ErrorDetail, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel", card.ErrorDetail, StringComparison.Ordinal);
        Assert.Empty(errors);
    }

    /// <summary>
    ///     Test that a folder that is not the root of a repository is refused without starting git, and
    ///     the card says so on its error badge.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Preview_NotARepositoryRoot_IsRefusedWithErrorBadge()
    {
        // Arrange: no .git in the folder
        var card = await CreateRefreshedCardAsync(PreviewCommand("Would remove x\n"), withGitFolder: false);

        // Act
        var result = await card.PreviewCleanAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(CleanPreviewKind.Failed, result.Kind);
        Assert.True(card.ShowErrorBadge);
        Assert.Contains("not the root of a Git repository", card.ErrorDetail, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the busy badge shows, with the dry run's text, while the dry run waits for its turn in
    ///     the queue, and goes when it ends.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Preview_ShowsBusyBadgeWhileHeld()
    {
        // Arrange: a card whose state is read; the next background work is held
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(PreviewCommand("Would remove a.txt\n"), gate: gate);
        gate.Close();

        // Act: the dry run starts and is held
        var preview = card.PreviewCleanAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Assert
        Assert.True(card.ShowBusyBadge);
        Assert.Equal("Checking what Clean would remove...", card.BusyBadgeText);

        // Act
        gate.Release();
        var result = await preview;

        // Assert
        Assert.Equal(CleanPreviewKind.Ready, result.Kind);
        Assert.False(card.ShowBusyBadge);
    }

    /// <summary>
    ///     Test that a card that is busy with another operation does not start a dry run or a clean.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_BusyCard_DoesNotStart()
    {
        // Arrange: a refresh of the card is held, so the card is busy
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(PreviewCommand("Would remove a.txt\n"), gate: gate);
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        Assert.True(card.IsBusy);
        var calls = gate.Calls;

        // Act
        var result = await card.PreviewCleanAsync(TestContext.Current.CancellationToken);
        await card.CleanAsync(TestContext.Current.CancellationToken);

        // Assert: nothing was handed to the background, and the command is not available
        Assert.Equal(CleanPreviewKind.Busy, result.Kind);
        Assert.Equal(calls, gate.Calls);
        Assert.False(card.CleanCommand.CanExecute(null));

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that a clean that works shows no badge, refreshes the card and leaves "Cleaned." as its
    ///     status, with the busy badge shown while it runs.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Clean_Succeeds_ShowsBusyBadgeWhileRunningThenNothing()
    {
        // Arrange
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(new GitStub.Command("clean", "-f", Output: "Removing a.txt\n"), gate: gate);
        gate.Close();

        // Act: the clean starts and is held
        var clean = card.CleanAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Assert
        Assert.True(card.ShowBusyBadge);
        Assert.Equal("Cleaning...", card.BusyBadgeText);

        // Act
        gate.Release();
        await clean;

        // Assert
        Assert.False(card.ShowBusyBadge);
        Assert.False(card.ShowErrorBadge);
        Assert.Equal("Cleaned.", card.StatusMessage);
        Assert.False(card.IsRefreshing);
    }

    /// <summary>
    ///     Test that a clean git cannot finish shows the error badge with git's message and no dialog, and
    ///     that the next operation clears the badge.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Clean_GitFails_ShowsErrorBadgeAndRefreshes()
    {
        // Arrange
        var card = await CreateRefreshedCardAsync(
            new GitStub.Command("clean", "-f", Error: "warning: failed to remove x: Permission denied", ExitCode: 1));
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        await card.CleanAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(card.ShowErrorBadge);
        Assert.Contains("Permission denied", card.ErrorDetail, StringComparison.Ordinal);
        Assert.StartsWith("Clean failed:", card.StatusMessage, StringComparison.Ordinal);
        Assert.Empty(errors);
        Assert.False(card.IsRefreshing);

        // Act: the next operation
        await card.RefreshAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(card.ShowErrorBadge);
    }

    /// <summary>
    ///     Test that the menu text says how many repos Clean acts on when the card is one of several
    ///     selected, and that the change is announced.
    /// </summary>
    [Fact]
    public void RepoCardClean_MenuText_CountsTheSelection()
    {
        // Arrange
        var card = CreateCard(PreviewCommand(string.Empty), withGitFolder: true, gate: null);
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Clean...", card.CleanMenuText);

        // Act
        card.UpdateSelection(3);

        // Assert
        Assert.Equal("Clean 3 selected repos...", card.CleanMenuText);
        Assert.Contains("3 selected repos", card.CleanMenuTooltip, StringComparison.Ordinal);
        Assert.Contains(nameof(RepoCardViewModel.CleanMenuText), changed);

        // Act
        card.UpdateSelection(0);

        // Assert
        Assert.Equal("Clean...", card.CleanMenuText);
    }

    /// <summary>
    ///     Test that the command asks the window to start the clean flow once the card's state is read, and
    ///     not before.
    /// </summary>
    [Fact]
    public async Task RepoCardClean_Command_RaisesRequestOnlyOnceStateIsRead()
    {
        // Arrange: a card whose state has not been read
        var card = CreateCard(PreviewCommand(string.Empty), withGitFolder: true, gate: null);
        var requests = 0;
        card.CleanRequested += (_, _) => requests++;
        Assert.False(card.CleanCommand.CanExecute(null));

        // Act
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        card.CleanCommand.Execute(null);

        // Assert
        Assert.True(card.CleanCommand.CanExecute(null));
        Assert.Equal(1, requests);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var path in _tempPaths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // A stub the operating system still holds; the temp folder is cleaned up eventually
            }
        }
    }

    /// <summary>
    ///     The stub's answer to the dry run.
    /// </summary>
    /// <param name="output">What <c>git clean -n -d -x</c> prints.</param>
    /// <returns>The command.</returns>
    private static GitStub.Command PreviewCommand(string output) => new("clean", "-n", Output: output);

    /// <summary>
    ///     Creates a card over a temporary repo folder, with the stub as its git.
    /// </summary>
    /// <param name="clean">The stub's answer to the clean command being tested.</param>
    /// <param name="withGitFolder">Whether the folder looks like a repository root (has a <c>.git</c>).</param>
    /// <param name="gate">Runs the card's background work, or <see langword="null"/> for the thread pool.</param>
    /// <returns>The card.</returns>
    private RepoCardViewModel CreateCard(GitStub.Command clean, bool withGitFolder, GatedBackgroundWorkRunner? gate)
    {
        var stub = GitStub.Create(extraCommands: [clean]);
        _tempPaths.Add(stub.Path);
        var repo = Path.Combine(Path.GetTempPath(), "agentcontrol_clean_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(repo);
        if (withGitFolder)
        {
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
        }

        _tempPaths.Add(repo);
        var settings = new AppSettings { GitExecutablePath = stub.Path };
        return new RepoCardViewModel(
            new RecentRepo { Path = repo }, () => settings, new PackageVersionCache(), backgroundWork: gate);
    }

    /// <summary>
    ///     Creates a card and reads its state, so its commands are available.
    /// </summary>
    /// <param name="clean">The stub's answer to the clean command being tested.</param>
    /// <param name="withGitFolder">Whether the folder looks like a repository root.</param>
    /// <param name="gate">Runs the card's background work, or <see langword="null"/> for the thread pool.</param>
    /// <returns>The card.</returns>
    private async Task<RepoCardViewModel> CreateRefreshedCardAsync(
        GitStub.Command clean, bool withGitFolder = true, GatedBackgroundWorkRunner? gate = null)
    {
        var card = CreateCard(clean, withGitFolder, gate);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(card.HasRepoState);
        return card;
    }
}
