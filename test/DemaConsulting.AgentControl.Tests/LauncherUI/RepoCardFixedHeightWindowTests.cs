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
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Headless tests of the repo card's fixed height and its status badges in the main window: a card is
///     the same height whether it is idle, busy or failed (and no taller than its content, with no space
///     reserved for a status line), and the error badge carries the full text in its tooltip and its
///     accessible name.
/// </summary>
/// <remarks>
///     The window shows three repos over a stub git whose pull fails with a long message.
///     The cards' background reads run through a <see cref="GatedBackgroundWorkRunner"/> that is open
///     until the test closes it to hold one read, so the busy state is observed while the work is held,
///     with no timing assumption. Runs in the <c>RealProcess</c> collection because the stub git is a
///     real subprocess.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardFixedHeightWindowTests : IDisposable
{
    /// <summary>
    ///     The height of an idle card in the headless test window (900 wide, the test font), as it was
    ///     before the status badges: the card keeps its layout and gains no row.
    /// </summary>
    private const double IdleCardHeight = 112;

    /// <summary>
    ///     A git message much longer than the card is wide.
    /// </summary>
    private static readonly string LongFailure =
        "CONFLICT: " + string.Join(" ", Enumerable.Repeat("the merge stopped because both sides changed the same lines.", 8));

    /// <summary>
    ///     The files and folders the test created, removed when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that every card has the same height, and that it does not change when work starts, when
    ///     it ends and when it fails with a message far longer than the card.
    /// </summary>
    [Fact]
    public void MainWindow_RepoCard_HeightIsFixedWhenWorkStartsFinishesAndFails() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: three settled cards, none with a message
        var (window, viewModel, gate) = CreateWindow();
        try
        {
            var card = viewModel.RepoCards.First(c => c.RepoName == "r1");
            var baseline = CardBorder(window, "r1").Bounds.Height;

            // Assert: all cards alike, and the idle card is exactly as tall as it was before the badges
            // (no space is reserved for a status line or a second chip line)
            Assert.Equal(IdleCardHeight, baseline);
            Assert.All(viewModel.RepoCards, c => Assert.Equal(baseline, CardBorder(window, c.RepoName).Bounds.Height));

            // Act: a read of the first card starts and is held
            gate.Close();
            var refresh = card.RefreshCheapInBackgroundAsync(TestContext.Current.CancellationToken);
            await gate.FirstCall;
            Dispatcher.UIThread.RunJobs();

            // Assert: the busy badge shows, and no card changed height
            Assert.True(card.ShowBusyBadge);
            Assert.True(Badge(window, "r1", "BusyBadge").IsEffectivelyVisible);
            Assert.All(viewModel.RepoCards, c => Assert.Equal(baseline, CardBorder(window, c.RepoName).Bounds.Height));

            // Act: the read ends, then a pull fails with the long message
            gate.Release();
            await refresh;
            await card.PullCommand.ExecuteAsync();
            Dispatcher.UIThread.RunJobs();

            // Assert: the error badge shows, the message is long, and still no card changed height
            Assert.True(card.ShowErrorBadge);
            Assert.True(Badge(window, "r1", "ErrorBadge").IsEffectivelyVisible);
            Assert.True(card.StatusMessage!.Length > 300);
            Assert.All(viewModel.RepoCards, c => Assert.Equal(baseline, CardBorder(window, c.RepoName).Bounds.Height));
            Assert.Empty(CardBorder(window, "r1").GetVisualDescendantsOf<TextBlock>("RepoStatusMessageText"));

            // Act: a skip with a reason, as the next operation would leave it
            card.MarkSkipped("Uncommitted changes.");
            Dispatcher.UIThread.RunJobs();

            // Assert: the skipped badge shows and the height is the same
            Assert.True(Badge(window, "r1", "SkippedBadge").IsEffectivelyVisible);
            Assert.All(viewModel.RepoCards, c => Assert.Equal(baseline, CardBorder(window, c.RepoName).Bounds.Height));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the error badge has the full text of the failure in its tooltip and in its accessible
    ///     name (what UI Automation reads), and the card draws no status text line.
    /// </summary>
    [Fact]
    public void MainWindow_RepoCard_ErrorBadge_TooltipAndAutomationNameCarryFullText() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange
        var (window, viewModel, _) = CreateWindow();
        try
        {
            var card = viewModel.RepoCards.First(c => c.RepoName == "r1");

            // Act
            await card.PullCommand.ExecuteAsync();
            Dispatcher.UIThread.RunJobs();

            // Assert: the badge says what it is, its tooltip and automation name hold the whole message
            var badge = Badge(window, "r1", "ErrorBadge");
            Assert.True(badge.IsEffectivelyVisible);
            Assert.Equal("Pull failed: " + LongFailure, card.ErrorDetail);
            Assert.Equal(card.ErrorDetail, ToolTip.GetTip(badge));
            Assert.Equal("Failed: " + card.ErrorDetail, AutomationProperties.GetName(badge));
            Assert.Equal("Failed: " + card.ErrorDetail, ControlAutomationPeer.CreatePeerForElement(badge).GetName());
            Assert.Empty(CardBorder(window, "r1").GetVisualDescendantsOf<TextBlock>("RepoStatusMessageText"));

            // Assert: the badge sits on the path row, right of the path, and is no taller than the path text
            var path = Assert.Single(CardBorder(window, "r1").GetVisualDescendantsOf<Control>("RepoPathText"));
            Assert.True(badge.Bounds.Height <= path.Bounds.Height);
            var badges = Assert.IsType<Visual>(badge.GetVisualParent(), exactMatch: false);
            Assert.True(badges.Bounds.X >= path.Bounds.Right - 0.5);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that a card that has no problem shows none of the badges, and that the skipped badge has
    ///     its reason as tooltip and accessible name.
    /// </summary>
    [Fact]
    public void MainWindow_RepoCard_IdleCardShowsNoBadge_SkippedBadgeCarriesReason() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, viewModel, _) = CreateWindow();
        try
        {
            var card = viewModel.RepoCards.First(c => c.RepoName == "r2");

            // Assert: nothing is shown on an idle card
            Assert.False(Badge(window, "r2", "BusyBadge").IsEffectivelyVisible);
            Assert.False(Badge(window, "r2", "ErrorBadge").IsEffectivelyVisible);
            Assert.False(Badge(window, "r2", "SkippedBadge").IsEffectivelyVisible);

            // Act
            card.MarkSkipped("No upstream branch.");
            Dispatcher.UIThread.RunJobs();

            // Assert
            var badge = Badge(window, "r2", "SkippedBadge");
            Assert.True(badge.IsEffectivelyVisible);
            Assert.Equal("No upstream branch.", ToolTip.GetTip(badge));
            Assert.Equal("Skipped: No upstream branch.", AutomationProperties.GetName(badge));
            Assert.False(Badge(window, "r2", "ErrorBadge").IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    });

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
    ///     Creates a shown main window with three repos over a stub git whose pull fails with
    ///     <see cref="LongFailure"/>, and waits for the cards' repo state.
    /// </summary>
    /// <returns>The window, its view model and the gate of the cards' background reads (open).</returns>
    private (MainWindow Window, MainWindowViewModel ViewModel, GatedBackgroundWorkRunner Gate) CreateWindow()
    {
        var stub = GitStub.Create(pullExitCode: 1, pullError: LongFailure);
        _tempPaths.Add(stub.Path);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var settings = new AppSettings
        {
            GitExecutablePath = stub.Path,
            RecentRepos = [.. new[] { "r1", "r2", "r3" }.Select(name => new RecentRepo { Path = CreateTempDirectory(name) })]
        };
        var viewModel = new MainWindowViewModel(settings, configDirectory: CreateTempDirectory("config"), backgroundWork: gate);
        var window = new MainWindow { DataContext = viewModel, Width = 900, Height = 1200 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        HeadlessTestApp.RunJobsUntilRepoStateSettled(viewModel);
        return (window, viewModel, gate);
    }

    /// <summary>
    ///     Creates a temporary folder whose name ends with the given name.
    /// </summary>
    /// <param name="name">The folder's name.</param>
    /// <returns>The folder's path.</returns>
    private string CreateTempDirectory(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_fixed_height_" + Guid.NewGuid().ToString("N")[..12], name);
        Directory.CreateDirectory(path);
        _tempPaths.Add(Path.GetDirectoryName(path)!);
        return path;
    }

    /// <summary>
    ///     Finds the border that draws a repo's card.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="repoName">The repo's folder name.</param>
    /// <returns>The border.</returns>
    private static Border CardBorder(MainWindow window, string repoName) =>
        window.GetVisualDescendants().OfType<ListBoxItem>()
            .Single(row => row.DataContext is RepoCardViewModel card && card.RepoName == repoName)
            .GetVisualDescendants().OfType<Border>().First(border => border.Classes.Contains("RepoCard"));

    /// <summary>
    ///     Finds a badge of a card by its name.
    /// </summary>
    /// <param name="window">The main window.</param>
    /// <param name="repoName">The repo's folder name.</param>
    /// <param name="badgeName">The badge's name: <c>BusyBadge</c>, <c>ErrorBadge</c> or <c>SkippedBadge</c>.</param>
    /// <returns>The badge.</returns>
    private static Border Badge(MainWindow window, string repoName, string badgeName) =>
        Assert.Single(CardBorder(window, repoName).GetVisualDescendantsOf<Border>(badgeName));
}
