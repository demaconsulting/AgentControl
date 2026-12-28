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
///     End-to-end tests of the repo maintenance actions - a card's Clean and a group's Pull all and Refresh -
///     in the published application. Clean and Pull all run the real <c>git</c> against local repositories (see
///     <see cref="GitFixtureRepository"/>; skipped when git is not installed, failed when the environment
///     variable <c>CI</c> is set); Refresh reads a local zip package folder. Nothing touches a network, the
///     user's git configuration or a credential store. What is checked is on disk and on the cards; no log
///     file is read.
/// </summary>
public sealed class RepoMaintenanceTests
{
    /// <summary>
    ///     Clean in a card's menu first shows a confirmation that says it cannot be undone and lists what
    ///     would go; declining removes nothing; confirming removes the untracked and the git-ignored files
    ///     and leaves the tracked file with its uncommitted change alone.
    /// </summary>
    [Fact]
    public void CleanMenuItem_ConfirmationThenRemovesUntrackedAndIgnoredFilesOnly()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: a clone with an uncommitted change to a tracked file, an untracked file and an ignored folder
        using var fixture = GitFixtureRepository.CreateOrSkip();
        using var context = new AgentControlTestContext(useRealGit: true)
        {
            LaunchEnvironment = fixture.IsolationEnvironment
        };
        var repo = context.RepoPath;
        fixture.Git(fixture.Root, "clone", "-q", fixture.BarePath, repo);
        var tracked = Path.Combine(repo, "release-notes.md");
        var untracked = Path.Combine(repo, "scratch.txt");
        var ignoredFolder = Path.Combine(repo, "ignored-cache");
        File.WriteAllText(tracked, "my uncommitted work\n");
        File.WriteAllText(untracked, "scratch\n");
        Directory.CreateDirectory(ignoredFolder);
        File.WriteAllText(Path.Combine(ignoredFolder, "cache.bin"), "cache");
        File.AppendAllText(Path.Combine(repo, ".git", "info", "exclude"), "ignored-cache/\n");
        var mainWindow = context.Launch();
        Assert.True(CardRefreshWait.WaitUntilCardsAreRead(mainWindow, TimeSpan.FromSeconds(30)));

        // Act: Clean..., which asks first; decline
        GitSourceTests.OpenCardMenuItem(mainWindow, "CleanMenuItem").AsMenuItem().Invoke();
        var question = context.WaitForWindowWithDescendant("ConfirmationYesButton", TimeSpan.FromSeconds(30));
        Assert.NotNull(question);

        // Assert: the question says what it removes and that it cannot be undone
        var text = GitSourceTests.Find(question, "ConfirmationMessageText").Name;
        Assert.Contains("cannot be undone", text, StringComparison.Ordinal);
        Assert.Contains("scratch.txt", text, StringComparison.Ordinal);
        Assert.Contains("ignored-cache/", text, StringComparison.Ordinal);
        Assert.Contains("restored from the pinned agent package", text, StringComparison.Ordinal);
        GitSourceTests.Find(question, "ConfirmationNoButton").AsButton().Invoke();

        // Assert: declining removed nothing
        Assert.Null(context.WaitForDialog("ConfirmationYesButton", TimeSpan.FromMilliseconds(500)));
        Assert.True(File.Exists(untracked));
        Assert.True(File.Exists(Path.Combine(ignoredFolder, "cache.bin")));

        // Act: Clean... again, and confirm
        GitSourceTests.OpenCardMenuItem(mainWindow, "CleanMenuItem").AsMenuItem().Invoke();
        question = context.WaitForWindowWithDescendant("ConfirmationYesButton", TimeSpan.FromSeconds(30));
        Assert.NotNull(question);
        GitSourceTests.Find(question, "ConfirmationYesButton").AsButton().Invoke();

        // Assert: the untracked and the ignored files are gone, the tracked file keeps its change, and the
        // card shows no error
        Assert.True(Retry.WhileFalse(
            () => !File.Exists(untracked) && !Directory.Exists(ignoredFolder),
            TimeSpan.FromSeconds(60),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.Equal("my uncommitted work\n", File.ReadAllText(tracked));
        Assert.True(CardRefreshWait.WaitUntilCardsAreRead(mainWindow, TimeSpan.FromSeconds(30)));
        Assert.Empty(mainWindow.FindAllDescendants(cf => cf.ByAutomationId("ErrorBadge")));
    }

    /// <summary>
    ///     Pull all in a group header's menu pulls the repo that is behind its remote on its current
    ///     branch, leaves the repo with uncommitted changes alone and marks its card with a skipped badge
    ///     whose accessible name holds the reason, and ends with a summary of what happened.
    /// </summary>
    [Fact]
    public void GroupPullAllMenuItem_PullsBehindRepoAndSkipsDirtyRepoWithReasonBadge()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: two clones in the group "Work"; the remote then gets a commit; one clone has an
        // untracked file
        using var fixture = GitFixtureRepository.CreateOrSkip();
        string? secondPath = null;
        using var context = new AgentControlTestContext(
            useRealGit: true,
            customizeSettings: (settings, self) =>
            {
                secondPath = Path.Combine(self.RootDirectory, "second");
                settings["RecentRepos"] = new object[]
                {
                    new { Path = self.RepoPath, GroupName = "Work" },
                    new { Path = secondPath, GroupName = "Work" }
                };
            })
        {
            LaunchEnvironment = fixture.IsolationEnvironment
        };
        var behind = context.RepoPath;
        var dirty = secondPath!;
        fixture.Git(fixture.Root, "clone", "-q", fixture.BarePath, behind);
        fixture.Git(fixture.Root, "clone", "-q", fixture.BarePath, dirty);
        var pusher = Path.Combine(fixture.Root, "pusher");
        fixture.Git(fixture.Root, "clone", "-q", fixture.BarePath, pusher);
        File.WriteAllText(Path.Combine(pusher, "pushed.txt"), "pushed\n");
        fixture.Git(pusher, "add", "pushed.txt");
        fixture.Git(pusher, "commit", "-q", "-m", "Pushed");
        fixture.Git(pusher, "push", "-q", "origin", "main");
        File.WriteAllText(Path.Combine(dirty, "scratch.txt"), "scratch\n");
        var mainWindow = context.Launch();
        Assert.True(CardRefreshWait.WaitUntilCardsAreRead(mainWindow, TimeSpan.FromSeconds(30)));

        // Act: ... on the Work header > Pull all
        GitSourceTests.Find(mainWindow, "GroupHeaderMenuButton").AsButton().Invoke();
        GitSourceTests.Find(mainWindow, "GroupPullAllMenuItem").AsMenuItem().Invoke();

        // Assert: the summary says what happened
        var summary = context.WaitForWindowWithDescendant("MessageText", TimeSpan.FromSeconds(60));
        Assert.NotNull(summary);
        var text = GitSourceTests.Find(summary, "MessageText").Name;
        Assert.Contains("Pulled 1", text, StringComparison.Ordinal);
        Assert.Contains("skipped 1", text, StringComparison.Ordinal);
        Assert.Contains("Uncommitted changes.", text, StringComparison.Ordinal);
        GitSourceTests.Find(summary, "MessageBoxOkButton").AsButton().Invoke();

        // Assert: the repo that was behind has the commit, the dirty repo is untouched
        Assert.True(File.Exists(Path.Combine(behind, "pushed.txt")));
        Assert.False(File.Exists(Path.Combine(dirty, "pushed.txt")));
        Assert.True(File.Exists(Path.Combine(dirty, "scratch.txt")));

        // Assert: exactly one card shows a skipped badge, with the reason as its accessible name
        Assert.True(Retry.WhileFalse(
            () => mainWindow.FindAllDescendants(cf => cf.ByAutomationId("SkippedBadge"))
                .Select(badge => badge.Name)
                .SequenceEqual(["Skipped: Uncommitted changes."]),
            TimeSpan.FromSeconds(15),
            TimeSpan.FromMilliseconds(200)).Result);
        Assert.Empty(mainWindow.FindAllDescendants(cf => cf.ByAutomationId("ErrorBadge")));
    }

    /// <summary>
    ///     Refresh in a group header's menu reads the package source again for the repos of the group, so a
    ///     version published after the launch-time check (whose listing would otherwise be reused for five
    ///     minutes) is offered on the repo's card at once, and a refresh where every repo was refreshed ends
    ///     without a summary dialog.
    /// </summary>
    [Fact]
    public void GroupRefreshMenuItem_VersionPublishedAfterLaunch_ShowsUpgradeChip()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        const string packageName = "contoso-agents";
        var sourceDirectory = Path.Combine(Path.GetTempPath(), "AgentControlUiTests-source-" + Guid.NewGuid());

        try
        {
            // Arrange: a repo in the group "Work" pinned to 1.0.0, the only version the source has at launch
            FixturePackageBuilder.Create(sourceDirectory, packageName, "1.0.0", "# v1.0.0\n");
            using var context = new AgentControlTestContext(
                packageSourcePath: sourceDirectory,
                pinnedPackageName: packageName,
                pinnedPackageVersion: "1.0.0",
                customizeSettings: (settings, self) =>
                    settings["RecentRepos"] = new object[]
                    {
                        new
                        {
                            Path = self.RepoPath,
                            GroupName = "Work",
                            PinnedPackageName = packageName,
                            PinnedPackageVersion = "1.0.0"
                        }
                    });
            var mainWindow = context.Launch();
            Assert.True(CardRefreshWait.WaitUntilCardsAreRead(mainWindow, TimeSpan.FromSeconds(30)));

            // Act: a newer version is published, then ... on the Work header > Refresh
            FixturePackageBuilder.Create(sourceDirectory, packageName, "1.1.0", "# v1.1.0\n");
            GitSourceTests.Find(mainWindow, "GroupHeaderMenuButton").AsButton().Invoke();
            GitSourceTests.Find(mainWindow, "GroupRefreshMenuItem").AsMenuItem().Invoke();

            // Assert: the card offers the new version, shows no error, and no summary was shown
            Assert.True(GitSourceTests.WaitForText(mainWindow, "UpgradeChipText", "1.1.0"));
            Assert.Empty(mainWindow.FindAllDescendants(cf => cf.ByAutomationId("ErrorBadge")));
            Assert.Null(context.WaitForDialog("MessageBoxOkButton", TimeSpan.FromSeconds(2)));
        }
        finally
        {
            try
            {
                Directory.Delete(sourceDirectory, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort cleanup only.
            }
        }
    }
}
