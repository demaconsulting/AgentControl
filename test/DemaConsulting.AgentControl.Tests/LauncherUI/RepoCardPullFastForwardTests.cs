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
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for the card's fast-forward-only pull (the card's part of a group's "Pull all"): how
///     each outcome shows on the card's badges, and that a busy card is left alone.
/// </summary>
/// <remarks>
///     The repos are real clones of a local bare remote (real git, skipped when git is not installed).
///     A card whose work is held is held at a <see cref="GatedBackgroundWorkRunner"/> the test opens;
///     nothing waits on a timer.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardPullFastForwardTests
{
    /// <summary>
    ///     Test that a repo that was dirty when the card last read it but is clean now, and is skipped for
    ///     another reason (not a fast-forward), no longer shows the uncommitted-changes badge: the skip
    ///     re-reads the working tree.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_RepoCleanedSinceLastRead_SkipShowsCurrentWorkingTree()
    {
        // Arrange: a card that read an uncommitted file; the file is then removed outside the app and
        // the history diverges, so the pull is skipped as not a fast-forward
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var scratch = Path.Combine(clone, "scratch.txt");
        await File.WriteAllTextAsync(scratch, "scratch", TestContext.Current.CancellationToken);
        var card = await CreateRefreshedCardAsync(clone);
        await card.RefreshDirtyStatusInBackgroundAsync();
        Assert.True(card.IsWorkingTreeDirty);
        File.Delete(scratch);
        await File.WriteAllTextAsync(Path.Combine(clone, "local.txt"), "local", TestContext.Current.CancellationToken);
        fixture.Git(clone, "add", "local.txt");
        fixture.Git(clone, "commit", "-q", "-m", "Local");

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert: the skip is for the history, and the card no longer claims uncommitted changes
        Assert.Equal(PullAllCardKind.Skipped, result.Kind);
        Assert.StartsWith("Not a fast-forward", result.Reason, StringComparison.Ordinal);
        Assert.True(card.ShowSkippedBadge);
        Assert.False(card.IsWorkingTreeDirty);
        Assert.True(card.CanPull);
    }

    /// <summary>
    ///     Test that a repo that became dirty since the card last read it is shown as dirty after the pull
    ///     skipped it for its uncommitted changes.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_RepoDirtiedSinceLastRead_SkipShowsCurrentWorkingTree()
    {
        // Arrange: a card that read a clean tree; a file is then created outside the app
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var card = await CreateRefreshedCardAsync(clone);
        await card.RefreshDirtyStatusInBackgroundAsync();
        Assert.False(card.IsWorkingTreeDirty);
        await File.WriteAllTextAsync(Path.Combine(clone, "scratch.txt"), "scratch", TestContext.Current.CancellationToken);

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PullAllCardKind.Skipped, result.Kind);
        Assert.Equal("Uncommitted changes.", result.Reason);
        Assert.True(card.IsWorkingTreeDirty);
    }

    /// <summary>
    ///     Test that a repo that is behind its upstream is fast-forwarded, the card showing no badge and
    ///     reporting what was pulled.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_BehindRepo_PullsAndShowsNoBadge()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var card = await CreateRefreshedCardAsync(clone);

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PullAllCardKind.Pulled, result.Kind);
        Assert.True(File.Exists(Path.Combine(clone, "second.txt")));
        Assert.Equal("Pulled 1 commit.", card.StatusMessage);
        Assert.False(card.ShowBusyBadge);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.ShowSkippedBadge);
    }

    /// <summary>
    ///     Test that a repo with uncommitted changes is skipped: a skipped badge with the reason, no error,
    ///     nothing changed in the repo, and that the next operation clears the badge.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_DirtyRepo_ShowsSkippedBadgeNotErrorUntilNextOperation()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        await File.WriteAllTextAsync(Path.Combine(clone, "scratch.txt"), "scratch", TestContext.Current.CancellationToken);
        var card = await CreateRefreshedCardAsync(clone);

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PullAllCardKind.Skipped, result.Kind);
        Assert.Equal("Uncommitted changes.", result.Reason);
        Assert.True(card.ShowSkippedBadge);
        Assert.Equal("Skipped: Uncommitted changes.", card.SkippedBadgeAccessibleName);
        Assert.False(card.ShowErrorBadge);
        Assert.False(File.Exists(Path.Combine(clone, "second.txt")));

        // Act: the next operation
        await card.RefreshAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(card.ShowSkippedBadge);
    }

    /// <summary>
    ///     Test that a repo whose remote cannot be reached shows the error badge with git's message.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_FetchFails_ShowsErrorBadgeWithGitMessage()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        fixture.Git(clone, "remote", "set-url", "origin", Path.Combine(fixture.Root, "no-such-remote"));
        var card = await CreateRefreshedCardAsync(clone);

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PullAllCardKind.Failed, result.Kind);
        Assert.True(card.ShowErrorBadge);
        Assert.StartsWith("Pull failed:", card.ErrorDetail, StringComparison.Ordinal);
        Assert.False(card.ShowSkippedBadge);
    }

    /// <summary>
    ///     Test that a card that is busy with another operation is skipped, with the busy reason on its
    ///     skipped badge, and no git is started.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_BusyCard_IsSkippedWithoutStartingGit()
    {
        // Arrange: the card's refresh is held, so the card is busy
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(clone, gate);
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        var calls = gate.Calls;

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PullAllCardKind.Skipped, result.Kind);
        Assert.Equal("Busy with another operation.", card.SkipReason);
        Assert.Equal(calls, gate.Calls);
        Assert.False(File.Exists(Path.Combine(clone, "second.txt")));

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that skipping a busy card clears a failure the card was showing, so the error and skipped
    ///     badges are never shown together.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_BusyCardWithPriorFailure_ShowsOnlySkippedBadge()
    {
        // Arrange: the card is busy and has a failure showing
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(clone, gate);
        gate.Close();
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        typeof(RepoCardViewModel).GetProperty(nameof(RepoCardViewModel.LastActionFailed))!.SetValue(card, true);
        Assert.True(card.ShowErrorBadge);

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(PullAllCardKind.Skipped, result.Kind);
        Assert.True(card.ShowSkippedBadge);
        Assert.False(card.LastActionFailed);
        Assert.False(card.ShowErrorBadge);

        gate.Release();
        await refresh;
    }

    /// <summary>
    ///     Test that the busy badge shows with the pull's text while the pull waits for its turn in the
    ///     queue, and goes when it ends.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_Held_ShowsBusyBadgeWhileQueuedAndRunning()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(clone, gate);
        gate.Close();

        // Act: the pull starts and is held
        var pull = card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Assert
        Assert.True(card.ShowBusyBadge);
        Assert.Equal("Pulling...", card.BusyBadgeText);

        // Act
        gate.Release();
        var result = await pull;

        // Assert
        Assert.Equal(PullAllCardKind.Pulled, result.Kind);
        Assert.False(card.ShowBusyBadge);
    }

    /// <summary>
    ///     Test that a pull the user cancels before git has started changes nothing and is not an error.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_CanceledBeforeGitStarts_ChangesNothingAndShowsNoError()
    {
        // Arrange: the pull is held at the gate
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(clone, gate);
        gate.Close();
        using var cancellation = new CancellationTokenSource();
        var pull = card.PullFastForwardOnlyAsync(cancellation.Token);
        await gate.FirstCall;

        // Act
        await cancellation.CancelAsync();
        gate.Release();
        var result = await pull;

        // Assert
        Assert.Equal(PullAllCardKind.Canceled, result.Kind);
        Assert.False(File.Exists(Path.Combine(clone, "second.txt")));
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.ShowBusyBadge);
    }

    /// <summary>
    ///     Test that a pull canceled while the card still waits for its pending repo-state read (before the
    ///     pull is queued) is reported as canceled from the operation's outcome, pulls nothing and is not
    ///     an error.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_CanceledWhileStateReadWaits_ReportsCanceledAndPullsNothing()
    {
        // Arrange: a read card whose next background read is held at the gate, so the pull waits for it
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = await CreateRefreshedCardAsync(clone, gate);
        gate.Close();
        var pendingRead = card.RefreshCheapInBackgroundAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        using var cancellation = new CancellationTokenSource();
        var pull = card.PullFastForwardOnlyAsync(cancellation.Token);
        Assert.True(card.IsBusy);

        // Act: the pull is canceled while the card waits for its read
        await cancellation.CancelAsync();
        var result = await pull;
        gate.Release();
        await pendingRead;

        // Assert: canceled, nothing pulled, no error or skip shown, not busy
        Assert.Equal(new PullAllCardResult(PullAllCardKind.Canceled, "Canceled."), result);
        Assert.False(File.Exists(Path.Combine(clone, "second.txt")));
        Assert.Equal("The operation was canceled.", card.StatusMessage);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.ShowSkippedBadge);
        Assert.False(card.ShowBusyBadge);
    }

    /// <summary>
    ///     Test that a pull refused because the repo's folder is missing is reported as skipped with the
    ///     card's reason on its skipped badge, not as an error.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_FolderMissing_IsSkippedWithTheReason()
    {
        // Arrange: a card whose folder does not exist, its state read
        var missing = Path.Combine(Path.GetTempPath(), "agentcontrol_pull_missing_" + Guid.NewGuid().ToString("N")[..12]);
        var settings = new AppSettings();
        var card = new RepoCardViewModel(new RecentRepo { Path = missing }, () => settings, new PackageVersionCache());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(card.IsMissing);

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert: skipped with the card's reason, shown on the skipped badge; no error
        Assert.Equal(
            new PullAllCardResult(PullAllCardKind.Skipped, "This repo's folder could not be found; nothing was done."),
            result);
        Assert.True(card.ShowSkippedBadge);
        Assert.Equal(result.Reason, card.SkipReason);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a pull refused because the card was removed from the list is reported as skipped with
    ///     the card's reason, and pulls nothing.
    /// </summary>
    [Fact]
    public async Task RepoCardPullFastForward_CardRemoved_IsSkippedWithTheReasonAndPullsNothing()
    {
        // Arrange: a clone behind its remote whose card was removed from the list
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneBehind(fixture);
        var card = await CreateRefreshedCardAsync(clone);
        card.Retire();

        // Act
        var result = await card.PullFastForwardOnlyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new PullAllCardResult(PullAllCardKind.Skipped, "This repo was removed from the list; nothing was done."),
            result);
        Assert.Equal(result.Reason, card.SkipReason);
        Assert.False(card.ShowErrorBadge);
        Assert.False(File.Exists(Path.Combine(clone, "second.txt")));
    }

    /// <summary>
    ///     Clones a fresh remote into a folder, then pushes one more commit to the remote, so the clone is
    ///     one commit behind its upstream.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The clone's path.</returns>
    private static string CloneBehind(GitRepositoryFixture fixture)
    {
        fixture.Commit(new Dictionary<string, string> { ["first.txt"] = "first" }, "First");
        fixture.Push();
        fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");
        var clone = Path.Combine(fixture.Root, "clone");
        fixture.Git(fixture.Root, "clone", "-q", fixture.RemotePath, clone);
        fixture.Commit(new Dictionary<string, string> { ["second.txt"] = "second" }, "Second");
        fixture.Push();
        return clone;
    }

    /// <summary>
    ///     Creates a card over a clone and reads its state.
    /// </summary>
    /// <param name="clone">The clone's path.</param>
    /// <param name="gate">Runs the card's background work, or <see langword="null"/> for the thread pool;
    ///     open while the card is created.</param>
    /// <returns>The card.</returns>
    private static async Task<RepoCardViewModel> CreateRefreshedCardAsync(string clone, GatedBackgroundWorkRunner? gate = null)
    {
        var settings = new AppSettings();
        var card = new RepoCardViewModel(
            new RecentRepo { Path = clone }, () => settings, new PackageVersionCache(), backgroundWork: gate);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(card.HasRepoState);
        return card;
    }
}
