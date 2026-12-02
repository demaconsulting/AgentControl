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
///     Unit tests for the badge state of <see cref="RepoCardViewModel"/>: the busy, error and skipped
///     badges which replace the status text lines a card used to grow.
/// </summary>
/// <remarks>
///     Git is a stub script (see <see cref="GitStub"/>) and the background reads are held at a gate
///     the test opens, so every state is observed at a point the test controls; the only waiting is a
///     bounded wait for an observable state, never a fixed delay.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardBadgeTests : IDisposable
{
    /// <summary>
    ///     The files and folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a new card shows no badge and has no error detail, skip reason or busy text.
    /// </summary>
    [Fact]
    public void RepoCardBadge_NewCard_ShowsNoBadge()
    {
        // Arrange / Act
        var card = CreateCard(GitStub.Create());

        // Assert
        Assert.False(card.ShowBusyBadge);
        Assert.Null(card.BusyBadgeText);
        Assert.False(card.ShowErrorBadge);
        Assert.Null(card.ErrorDetail);
        Assert.Equal("Failed", card.ErrorBadgeAccessibleName);
        Assert.False(card.ShowSkippedBadge);
        Assert.Null(card.SkipReason);
    }

    /// <summary>
    ///     Test that the busy badge shows, with the refreshing text, while the card's repo state read is
    ///     held, and goes when the read ends.
    /// </summary>
    [Fact]
    public async Task RepoCardBadge_RefreshHeld_ShowsBusyBadgeWithRefreshingTextUntilItEnds()
    {
        // Arrange: a card whose background read is held at the gate
        var gate = new GatedBackgroundWorkRunner();
        var card = CreateCard(GitStub.Create(), gate);
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act: the read starts and is held
        var refresh = card.RefreshCheapInBackgroundAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;

        // Assert: the badge is shown with the refreshing text, and the change was announced
        Assert.True(card.IsRefreshing);
        Assert.True(card.ShowBusyBadge);
        Assert.Equal("Refreshing...", card.BusyBadgeText);
        Assert.Contains(nameof(RepoCardViewModel.ShowBusyBadge), changed);

        // Act: the read runs to its end
        gate.Release();
        await refresh;

        // Assert
        Assert.False(card.ShowBusyBadge);
        Assert.Null(card.BusyBadgeText);
    }

    /// <summary>
    ///     Test that a pull git refuses shows the error badge with the full text of git's message, and that the next operation clears the badge.
    /// </summary>
    [Fact]
    public async Task RepoCardBadge_FailedPull_ShowsErrorBadgeWithFullDetailUntilNextOperation()
    {
        // Arrange: a card whose pull fails
        var card = await CreateRefreshedCardAsync(GitStub.Create(pullExitCode: 1, pullError: "CONFLICT: merge conflict"));
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        await card.PullCommand.ExecuteAsync();

        // Assert: the badge, its full text and its accessible name
        Assert.True(card.ShowErrorBadge);
        Assert.Equal("Pull failed: CONFLICT: merge conflict", card.ErrorDetail);
        Assert.Equal("Failed: Pull failed: CONFLICT: merge conflict", card.ErrorBadgeAccessibleName);
        Assert.Contains(nameof(RepoCardViewModel.ShowErrorBadge), changed);
        Assert.Contains(nameof(RepoCardViewModel.ErrorDetail), changed);
        Assert.False(card.ShowSkippedBadge);

        // Act: the next operation starts from a clean slate
        await card.RefreshCommand.ExecuteAsync();

        // Assert: nothing of the failure is left
        Assert.False(card.ShowErrorBadge);
        Assert.Null(card.ErrorDetail);
        Assert.Equal("Failed", card.ErrorBadgeAccessibleName);
    }

    /// <summary>
    ///     Test that the error detail never contains a credential that git's message carried.
    /// </summary>
    [Fact]
    public async Task RepoCardBadge_FailedPull_ErrorDetailIsRedacted()
    {
        // Arrange: git's message names a URL with a password
        var card = await CreateRefreshedCardAsync(GitStub.Create(
            pullExitCode: 128, pullError: "fatal: unable to access https://svc:sentinel@example.com/repo.git"));

        // Act
        await card.PullCommand.ExecuteAsync();

        // Assert: the badge says what failed and the secret is nowhere in it
        Assert.True(card.ShowErrorBadge);
        Assert.Contains("example.com", card.ErrorDetail, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel", card.ErrorDetail, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel", card.ErrorBadgeAccessibleName, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a skip shows the skipped badge with its reason and a one-line status, is not an error
    ///     (the card is not a problem), and that the next operation clears it.
    /// </summary>
    [Fact]
    public async Task RepoCardBadge_Skipped_ShowsSkippedBadgeNotErrorUntilNextOperation()
    {
        // Arrange
        var card = await CreateRefreshedCardAsync(GitStub.Create());
        var statusBefore = card.Status;

        // Act: an operation skips the repo with a reason that has a line break in it
        card.MarkSkipped("Uncommitted changes,\r\nso nothing was pulled.");

        // Assert: skipped, not failed; the tooltip text is the whole reason
        Assert.True(card.ShowSkippedBadge);
        Assert.Equal("Uncommitted changes,\r\nso nothing was pulled.", card.SkipReason);
        Assert.Equal(card.SkipReason, card.SkippedBadgeTooltip);
        Assert.Equal("Skipped: Uncommitted changes,\r\nso nothing was pulled.", card.SkippedBadgeAccessibleName);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.LastActionFailed);
        Assert.Equal(statusBefore, card.Status);

        // Act: the next operation
        await card.RefreshCommand.ExecuteAsync();

        // Assert: the skip is gone
        Assert.False(card.ShowSkippedBadge);
        Assert.Null(card.SkipReason);
        Assert.Equal("Skipped", card.SkippedBadgeAccessibleName);
    }

    /// <summary>
    ///     Test that a skip needs a reason.
    /// </summary>
    [Fact]
    public void RepoCardBadge_MarkSkipped_BlankReason_ThrowsArgumentException()
    {
        // Arrange
        var card = CreateCard(GitStub.Create());

        // Act / Assert
        Assert.ThrowsAny<ArgumentException>(() => card.MarkSkipped("  "));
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
    ///     Creates a card over a temporary folder, with the stub as its git.
    /// </summary>
    /// <param name="stub">The stub git.</param>
    /// <param name="backgroundWork">Runs the card's background reads, or <see langword="null"/> for the
    ///     thread pool.</param>
    /// <returns>The card.</returns>
    private RepoCardViewModel CreateCard(GitStub stub, IBackgroundWorkRunner? backgroundWork = null)
    {
        _tempPaths.Add(stub.Path);
        var repo = Path.Combine(Path.GetTempPath(), "agentcontrol_badge_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(repo);
        _tempPaths.Add(repo);
        var settings = new AppSettings { GitExecutablePath = stub.Path };
        return new RepoCardViewModel(
            new RecentRepo { Path = repo }, () => settings, new PackageVersionCache(), backgroundWork: backgroundWork);
    }

    /// <summary>
    ///     Creates a card and reads its state, so a pull is available.
    /// </summary>
    /// <param name="stub">The stub git.</param>
    /// <returns>The card.</returns>
    private async Task<RepoCardViewModel> CreateRefreshedCardAsync(GitStub stub)
    {
        var card = CreateCard(stub);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(card.CanPull);
        return card;
    }
}
