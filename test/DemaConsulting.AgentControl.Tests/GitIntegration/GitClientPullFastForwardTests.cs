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

using DemaConsulting.AgentControl.GitIntegration;
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.Tests.GitIntegration;

/// <summary>
///     Unit tests for <see cref="GitClient.PullFastForwardOnly"/> against a real git and real
///     repositories: a bare "remote" on disk and a clone of it (skipped when git is not installed,
///     failing when the environment variable <c>CI</c> is set).
/// </summary>
[Collection("RealProcess")]
public class GitClientPullFastForwardTests
{
    /// <summary>
    ///     Logger passed to every <see cref="GitClient"/> constructed by this class.
    /// </summary>
    private readonly ILogger<GitClient> _logger;

    /// <summary>
    ///     Initializes a new instance of <see cref="GitClientPullFastForwardTests"/>.
    /// </summary>
    /// <param name="loggingFixture">The shared test-assembly logging fixture.</param>
    public GitClientPullFastForwardTests(TestLoggingFixture loggingFixture)
    {
        _logger = loggingFixture.CreateLogger<GitClient>();
    }

    /// <summary>
    ///     Test that a branch that is behind its upstream is fast-forwarded.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_FastForwardsBehindBranch()
    {
        // Arrange: the remote gets a second commit the clone does not have
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        PushNewCommit(fixture, "second.txt");

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.Pulled, outcome.Kind);
        Assert.True(File.Exists(Path.Combine(clone, "second.txt")));
        Assert.Equal(fixture.Resolve("HEAD"), fixture.Git(clone, "rev-parse", "HEAD").Trim());
    }

    /// <summary>
    ///     Test that a branch level with its upstream is up to date and nothing changes.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_LevelBranchIsUpToDate()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        var before = fixture.Git(clone, "rev-parse", "HEAD").Trim();

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.UpToDate, outcome.Kind);
        Assert.Equal(before, fixture.Git(clone, "rev-parse", "HEAD").Trim());
    }

    /// <summary>
    ///     Test that a branch that is only ahead of its upstream (local commits not pushed yet) is up to date.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_AheadOnlyIsUpToDate()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        File.WriteAllText(Path.Combine(clone, "local.txt"), "local");
        fixture.Git(clone, "add", "local.txt");
        fixture.Git(clone, "commit", "-q", "-m", "Local");
        var before = fixture.Git(clone, "rev-parse", "HEAD").Trim();

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.UpToDate, outcome.Kind);
        Assert.Equal(before, fixture.Git(clone, "rev-parse", "HEAD").Trim());
    }

    /// <summary>
    ///     Test that a working tree with uncommitted changes is skipped before anything is fetched or
    ///     merged: the remote-tracking branch is not even updated.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_DirtyTreeSkipsWithoutFetchingOrMerging()
    {
        // Arrange: an untracked file counts as a change; the remote has a newer commit
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        PushNewCommit(fixture, "second.txt");
        File.WriteAllText(Path.Combine(clone, "scratch.txt"), "scratch");
        var head = fixture.Git(clone, "rev-parse", "HEAD").Trim();
        var tracking = fixture.Git(clone, "rev-parse", "origin/main").Trim();

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.SkippedUncommittedChanges, outcome.Kind);
        Assert.Equal(head, fixture.Git(clone, "rev-parse", "HEAD").Trim());
        Assert.Equal(tracking, fixture.Git(clone, "rev-parse", "origin/main").Trim());
        Assert.False(File.Exists(Path.Combine(clone, "second.txt")));
    }

    /// <summary>
    ///     Test that a branch without an upstream is skipped.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_NoUpstreamSkips()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        fixture.Git(clone, "switch", "-q", "-c", "local-only");

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.SkippedNoUpstream, outcome.Kind);
    }

    /// <summary>
    ///     Test that a detached <c>HEAD</c> is skipped.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_DetachedHeadSkips()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        fixture.Git(clone, "switch", "-q", "--detach");

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.SkippedDetachedHead, outcome.Kind);
    }

    /// <summary>
    ///     Test that diverged history is skipped as not a fast-forward and nothing is merged.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_DivergedHistorySkipsNotFastForwardAndMergesNothing()
    {
        // Arrange: a local commit and a different commit on the remote
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        PushNewCommit(fixture, "remote-side.txt");
        File.WriteAllText(Path.Combine(clone, "local.txt"), "local");
        fixture.Git(clone, "add", "local.txt");
        fixture.Git(clone, "commit", "-q", "-m", "Local");
        var before = fixture.Git(clone, "rev-parse", "HEAD").Trim();

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert: HEAD is the local commit still (no merge commit), and the remote file was not merged
        Assert.Equal(GitPullOutcomeKind.SkippedNotFastForward, outcome.Kind);
        Assert.Equal(before, fixture.Git(clone, "rev-parse", "HEAD").Trim());
        Assert.False(File.Exists(Path.Combine(clone, "remote-side.txt")));
    }

    /// <summary>
    ///     Test that a fetch that cannot reach the remote is a failure carrying git's message, and
    ///     nothing changes.
    /// </summary>
    [Fact]
    public void GitClient_PullFastForwardOnly_RealRepo_FetchFailsReturnsFailed()
    {
        // Arrange: the remote's address no longer exists
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        fixture.Git(clone, "remote", "set-url", "origin", Path.Combine(fixture.Root, "missing.git"));
        var before = fixture.Git(clone, "rev-parse", "HEAD").Trim();

        // Act
        var outcome = CreateClient(fixture).PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.Failed, outcome.Kind);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Message));
        Assert.Equal(before, fixture.Git(clone, "rev-parse", "HEAD").Trim());
    }

    /// <summary>
    ///     Subsystem test: the clean and the fast-forward pull follow their contract on real
    ///     repositories - a clean removes only untracked and ignored files, and the pull then
    ///     fast-forwards the same repository.
    /// </summary>
    [Fact]
    public void GitIntegrationSubsystem_CleanAndFastForwardPull_OnRealRepositories_FollowTheContract()
    {
        // Arrange: a clone with an untracked file, behind its remote
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clone = CloneWithUpstream(fixture);
        PushNewCommit(fixture, "second.txt");
        File.WriteAllText(Path.Combine(clone, "scratch.txt"), "scratch");
        var client = CreateClient(fixture);

        // Act
        var blocked = client.PullFastForwardOnly(clone, TestContext.Current.CancellationToken);
        var preview = client.PreviewClean(clone, TestContext.Current.CancellationToken);
        var cleaned = client.Clean(clone, TestContext.Current.CancellationToken);
        var pulled = client.PullFastForwardOnly(clone, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GitPullOutcomeKind.SkippedUncommittedChanges, blocked.Kind);
        Assert.Equal(["scratch.txt"], preview.Entries);
        Assert.True(cleaned.Succeeded, cleaned.StandardError);
        Assert.False(File.Exists(Path.Combine(clone, "scratch.txt")));
        Assert.Equal(GitPullOutcomeKind.Pulled, pulled.Kind);
        Assert.True(File.Exists(Path.Combine(clone, "second.txt")));
        Assert.True(File.Exists(Path.Combine(clone, "first.txt")));
    }

    /// <summary>
    ///     Creates a client that runs the real git with the fixture's isolated configuration.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The client.</returns>
    private GitClient CreateClient(GitRepositoryFixture fixture) =>
        new("git", _logger, null, fixture.IsolationEnvironment);

    /// <summary>
    ///     Commits <c>first.txt</c> in the fixture's working repository, pushes it to the bare remote and
    ///     clones the remote; the clone's <c>main</c> tracks <c>origin/main</c>.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The path of the clone.</returns>
    private static string CloneWithUpstream(GitRepositoryFixture fixture)
    {
        fixture.Commit(new Dictionary<string, string> { ["first.txt"] = "first" }, "First");
        fixture.Push();
        fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");
        var clone = Path.Combine(fixture.Root, "clone");
        fixture.Git(fixture.Root, "clone", "-q", fixture.RemotePath, clone);
        return clone;
    }

    /// <summary>
    ///     Commits a new file in the fixture's working repository and pushes it to the remote.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <param name="fileName">The new file's name.</param>
    private static void PushNewCommit(GitRepositoryFixture fixture, string fileName)
    {
        fixture.Commit(new Dictionary<string, string> { [fileName] = fileName }, "Add " + fileName);
        fixture.Push();
    }
}
