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
///     Unit tests for <see cref="GitClient.PreviewClean"/> and <see cref="GitClient.Clean"/>: the
///     command lines against a stub git, and the effect on real repositories against a real git
///     (skipped when git is not installed, failing when the environment variable <c>CI</c> is set).
/// </summary>
[Collection("RealProcess")]
public class GitClientCleanTests
{
    /// <summary>
    ///     Logger passed to every <see cref="GitClient"/> constructed by this class.
    /// </summary>
    private readonly ILogger<GitClient> _logger;

    /// <summary>
    ///     Initializes a new instance of <see cref="GitClientCleanTests"/>.
    /// </summary>
    /// <param name="loggingFixture">The shared test-assembly logging fixture.</param>
    public GitClientCleanTests(TestLoggingFixture loggingFixture)
    {
        _logger = loggingFixture.CreateLogger<GitClient>();
    }

    /// <summary>
    ///     Test that the dry run lists the untracked and ignored entries of a real repository, leaves a
    ///     nested repository in the skipped list, and changes nothing on disk.
    /// </summary>
    [Fact]
    public void GitClient_PreviewClean_RealRepo_ListsUntrackedAndIgnoredAndChangesNothing()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreateDirtyRepository(fixture);
        var client = CreateClient(fixture);

        // Act
        var preview = client.PreviewClean(repo, TestContext.Current.CancellationToken);

        // Assert: the listing is exact and every file is still there
        Assert.True(preview.Succeeded, preview.StandardError);
        Assert.Equal(["build.log", "ignored/", "untracked.txt"], preview.Entries.Order(StringComparer.Ordinal));
        Assert.Equal(["vendor/lib"], preview.SkippedRepositories);
        Assert.True(File.Exists(Path.Combine(repo, "untracked.txt")));
        Assert.True(File.Exists(Path.Combine(repo, "build.log")));
        Assert.True(File.Exists(Path.Combine(repo, "ignored", "out.bin")));
    }

    /// <summary>
    ///     Test that a repository with nothing to clean gets an empty listing.
    /// </summary>
    [Fact]
    public void GitClient_PreviewClean_RealRepoWithNothingToClean_ListsNothing()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        fixture.Commit(new Dictionary<string, string> { ["tracked.txt"] = "v1" }, "Initial");

        // Act
        var preview = CreateClient(fixture).PreviewClean(fixture.WorkPath, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(preview.Succeeded, preview.StandardError);
        Assert.Empty(preview.Entries);
        Assert.Empty(preview.SkippedRepositories);
    }

    /// <summary>
    ///     Test that a nested repository is reported as skipped and never as removed.
    /// </summary>
    [Fact]
    public void GitClient_PreviewClean_NestedRepository_ListedAsSkippedNotAsRemoved()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreateDirtyRepository(fixture);

        // Act
        var preview = CreateClient(fixture).PreviewClean(repo, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains("vendor/lib", preview.SkippedRepositories);
        Assert.DoesNotContain(preview.Entries, entry => entry.StartsWith("vendor", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that the clean removes the untracked and the ignored files and keeps the tracked files
    ///     together with their uncommitted changes.
    /// </summary>
    [Fact]
    public void GitClient_Clean_RealRepo_RemovesUntrackedAndIgnoredKeepsTrackedChanges()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreateDirtyRepository(fixture);
        var client = CreateClient(fixture);

        // Act
        var result = client.Clean(repo, TestContext.Current.CancellationToken);

        // Assert: untracked and ignored files are gone, tracked content (and its edit) stays
        Assert.True(result.Succeeded, result.StandardError);
        Assert.False(File.Exists(Path.Combine(repo, "untracked.txt")));
        Assert.False(File.Exists(Path.Combine(repo, "build.log")));
        Assert.False(Directory.Exists(Path.Combine(repo, "ignored")));
        Assert.Equal("edited", File.ReadAllText(Path.Combine(repo, "tracked.txt")));
        Assert.True(File.Exists(Path.Combine(repo, ".gitignore")));
    }

    /// <summary>
    ///     Test that a nested repository and everything in it survive the clean.
    /// </summary>
    [Fact]
    public void GitClient_Clean_RealRepo_NestedRepositoryUntouched()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var repo = CreateDirtyRepository(fixture);

        // Act
        var result = CreateClient(fixture).Clean(repo, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.Succeeded, result.StandardError);
        Assert.True(Directory.Exists(Path.Combine(repo, "vendor", "lib", ".git")));
        Assert.Equal("inner", File.ReadAllText(Path.Combine(repo, "vendor", "lib", "inner.txt")));
    }

    /// <summary>
    ///     Test that a clean of a subfolder of a repository is refused and git is never started, so a
    ///     subfolder can never be cleaned relative to itself.
    /// </summary>
    [Fact]
    public void GitClient_Clean_SubfolderOfRepository_IsRefusedAndNothingStarted()
    {
        // Arrange: a stub that logs every call, in a folder below a repository root
        var invocationLog = TempFilePath();
        var stub = GitStub.Create(invocationLogPath: invocationLog);
        var root = CreateTempRepositoryRoot();
        var subfolder = Directory.CreateDirectory(Path.Combine(root, "sub")).FullName;
        try
        {
            var client = new GitClient(stub.Path, _logger);

            // Act / Assert: both calls are refused, nothing started, nothing deleted
            Assert.Throws<ArgumentException>(() => client.Clean(subfolder, TestContext.Current.CancellationToken));
            Assert.Throws<ArgumentException>(() => client.PreviewClean(subfolder, TestContext.Current.CancellationToken));
            Assert.False(File.Exists(invocationLog));
            Assert.True(Directory.Exists(subfolder));
        }
        finally
        {
            stub.Delete();
            Directory.Delete(root, recursive: true);
            File.Delete(invocationLog);
        }
    }

    /// <summary>
    ///     Test that a blank path is refused.
    /// </summary>
    /// <param name="path">The blank path.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void GitClient_Clean_BlankPath_ThrowsArgumentException(string path)
    {
        // Arrange
        var client = new GitClient("git", _logger);

        // Act / Assert
        Assert.ThrowsAny<ArgumentException>(() => client.Clean(path, TestContext.Current.CancellationToken));
        Assert.ThrowsAny<ArgumentException>(() => client.PreviewClean(path, TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Test that the commands are exactly <c>clean -f -d -x</c> and <c>clean -n -d -x</c> as argument
    ///     lists: no second <c>-f</c>, no pathspec, nothing else.
    /// </summary>
    [Fact]
    public void GitClient_Clean_RunsCleanFDXWithoutDoubleForceOrPathspec()
    {
        // Arrange
        var argumentLog = TempFilePath();
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("clean", Output: "Would remove a.txt\n")]);
        var root = CreateTempRepositoryRoot();
        try
        {
            var client = new GitClient(stub.Path, _logger);

            // Act
            var preview = client.PreviewClean(root, TestContext.Current.CancellationToken);
            var result = client.Clean(root, TestContext.Current.CancellationToken);

            // Assert
            Assert.True(preview.Succeeded);
            Assert.Equal(["a.txt"], preview.Entries);
            Assert.True(result.Succeeded);
            Assert.Equal(["clean -n -d -x", "clean -f -d -x"], ReadLines(argumentLog));
        }
        finally
        {
            stub.Delete();
            Directory.Delete(root, recursive: true);
            File.Delete(argumentLog);
        }
    }

    /// <summary>
    ///     Test that the dry run output is parsed: removed entries, skipped nested repositories, and
    ///     other lines ignored.
    /// </summary>
    [Fact]
    public void GitClient_PreviewClean_StubOutput_SplitsRemovedAndSkippedRepositories()
    {
        // Arrange
        var stub = GitStub.Create(extraCommands:
        [
            new GitStub.Command(
                "clean",
                Output: "Would remove bin/\r\nWould skip repository vendor/lib/\r\nWould remove notes.txt\r\nsomething else\r\n")
        ]);
        var root = CreateTempRepositoryRoot();
        try
        {
            var client = new GitClient(stub.Path, _logger);

            // Act
            var preview = client.PreviewClean(root, TestContext.Current.CancellationToken);

            // Assert
            Assert.Equal(["bin/", "notes.txt"], preview.Entries);
            Assert.Equal(["vendor/lib/"], preview.SkippedRepositories);
        }
        finally
        {
            stub.Delete();
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a clean runs under the clean limit, not the much shorter local-command limit.
    /// </summary>
    [Fact]
    public void GitClient_Clean_UsesCleanTimeoutNotLocalTimeout()
    {
        // Arrange: a clean that takes two seconds, a one-second local limit and a generous clean limit
        var stub = GitStub.Create(extraCommands: [new GitStub.Command("clean", SleepSeconds: 2)]);
        var root = CreateTempRepositoryRoot();
        try
        {
            var client = new GitClient(
                stub.Path,
                _logger,
                new GitClientTimeouts(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(10)));

            // Act
            var result = client.Clean(root, TestContext.Current.CancellationToken);

            // Assert: it ran to its end and succeeded
            Assert.True(result.Succeeded);
            Assert.True(stub.WroteFinishedMarker());
        }
        finally
        {
            stub.Delete();
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a failed clean is returned (not thrown) with git's message and without the
    ///     credentials a URL in that message carried.
    /// </summary>
    [Fact]
    public void GitClient_Clean_Failure_ReturnsRedactedGitMessage()
    {
        // Arrange
        var stub = GitStub.Create(extraCommands:
        [
            new GitStub.Command(
                "clean",
                Error: "warning: failed to remove x: see https://svc:sentinel@example.com/repo.git\n",
                ExitCode: 1)
        ]);
        var root = CreateTempRepositoryRoot();
        try
        {
            var client = new GitClient(stub.Path, _logger);

            // Act
            var result = client.Clean(root, TestContext.Current.CancellationToken);

            // Assert
            Assert.False(result.Succeeded);
            Assert.Contains("failed to remove x", result.StandardError, StringComparison.Ordinal);
            Assert.DoesNotContain("sentinel", result.StandardError, StringComparison.Ordinal);
        }
        finally
        {
            stub.Delete();
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    ///     Creates a client that runs the real git with the fixture's isolated configuration.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The client.</returns>
    private GitClient CreateClient(GitRepositoryFixture fixture) =>
        new("git", _logger, null, fixture.IsolationEnvironment);

    /// <summary>
    ///     Builds a repository with a tracked file that has an uncommitted edit, an untracked file, an
    ///     ignored file, an ignored folder and a nested repository.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    /// <returns>The repository's root folder.</returns>
    private static string CreateDirtyRepository(GitRepositoryFixture fixture)
    {
        fixture.Commit(
            new Dictionary<string, string>
            {
                [".gitignore"] = "ignored/\n*.log\n",
                ["tracked.txt"] = "committed"
            },
            "Initial");
        var repo = fixture.WorkPath;
        File.WriteAllText(Path.Combine(repo, "tracked.txt"), "edited");
        File.WriteAllText(Path.Combine(repo, "untracked.txt"), "untracked");
        File.WriteAllText(Path.Combine(repo, "build.log"), "log");
        Directory.CreateDirectory(Path.Combine(repo, "ignored"));
        File.WriteAllText(Path.Combine(repo, "ignored", "out.bin"), "bin");
        var nested = Directory.CreateDirectory(Path.Combine(repo, "vendor", "lib")).FullName;
        fixture.Git(nested, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(nested, "inner.txt"), "inner");
        return repo;
    }

    /// <summary>
    ///     Creates a temporary folder that looks like a repository root (it has a <c>.git</c> folder) for
    ///     the tests that use a stub git.
    /// </summary>
    /// <returns>The folder.</returns>
    private static string CreateTempRepositoryRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "agentcontrol_git_clean_" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Path.Combine(root, ".git"));
        return root;
    }

    /// <summary>
    ///     Gets a path for a temporary file that does not exist yet.
    /// </summary>
    /// <returns>The path.</returns>
    private static string TempFilePath() =>
        Path.Combine(Path.GetTempPath(), "agentcontrol_git_clean_file_" + Guid.NewGuid().ToString("N"));

    /// <summary>
    ///     Reads the non-blank lines of a stub log file; none when the file does not exist.
    /// </summary>
    /// <param name="path">The log file.</param>
    /// <returns>The trimmed lines.</returns>
    private static string[] ReadLines(string path) =>
        File.Exists(path)
            ? [.. File.ReadAllLines(path).Select(line => line.Trim()).Where(line => line.Length > 0)]
            : [];
}
