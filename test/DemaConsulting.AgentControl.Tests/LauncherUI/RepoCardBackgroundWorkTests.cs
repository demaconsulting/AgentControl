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
///     Tests that a repo card runs its blocking work only through its <see cref="IBackgroundWorkRunner"/>,
///     so a test (and the shutdown) controls all of it the same way.
/// </summary>
/// <remarks>
///     Runs in the <c>RealProcess</c> collection because the card reads its repo state with a stub git.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardBackgroundWorkTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a pull runs git through the background runner: while the runner holds the work, git has
    ///     not been asked to pull and the card is busy, and once it is released the pull completes.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_Pull_RunsGitThroughTheBackgroundRunner()
    {
        // Arrange: a clean repo whose card knows its state, and a runner that holds all work
        var invocationLog = Path.Combine(Path.GetTempPath(), "agentcontrol_card_work_" + Guid.NewGuid() + ".log");
        _tempPaths.Add(invocationLog);
        var stub = GitStub.Create(statusOutput: "", pullOutput: "Already up to date.", invocationLogPath: invocationLog);
        _tempPaths.Add(stub.Path);
        var repo = CreateRepo();
        var gate = new GatedBackgroundWorkRunner();
        var card = new RepoCardViewModel(
            new RecentRepo { Path = repo },
            () => new AppSettings { GitExecutablePath = stub.Path },
            new PackageVersionCache(),
            backgroundWork: gate);
        card.RefreshCheap();
        card.RefreshDirtyStatus();
        Assert.True(card.CanPull);
        var pullsBefore = CountPulls(invocationLog);

        // Act: pull; the runner holds the git work
        var pull = card.PullCommand.ExecuteAsync();
        await gate.FirstCall;

        // Assert: the card is busy, nothing pulled yet, the pull did not complete
        Assert.True(card.IsBusy);
        Assert.False(pull.IsCompleted);
        Assert.Equal(pullsBefore, CountPulls(invocationLog));

        // Act: the runner lets the work go
        gate.Release();
        await pull;

        // Assert: the pull ran, once, and succeeded
        Assert.Equal(pullsBefore + 1, CountPulls(invocationLog));
        Assert.Equal("Pull succeeded.", card.StatusMessage);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that the extension for work without a result runs the work through the runner and
    ///     completes when it has finished, or faults with its exception.
    /// </summary>
    [Fact]
    public async Task BackgroundWorkRunner_RunAsyncAction_RunsTheWorkAndPropagatesItsFailure()
    {
        // Arrange
        var gate = new GatedBackgroundWorkRunner();
        var ran = false;

        // Act: the work is held, then released
        var work = gate.RunAsync(() => ran = true, CancellationToken.None);
        await gate.FirstCall;
        var heldWhileGated = !work.IsCompleted && !ran;
        gate.Release();
        await work;

        // Assert
        Assert.True(heldWhileGated);
        Assert.True(ran);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => gate.RunAsync(() => throw new InvalidOperationException("boom"), CancellationToken.None));
    }

    /// <summary>
    ///     Deletes the temporary files and folders the tests created.
    /// </summary>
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A git process of the stub may still hold the file; a left-over temporary file is harmless
            }
        }
    }

    /// <summary>
    ///     Counts the pulls a stub git logged.
    /// </summary>
    /// <param name="invocationLog">The stub's invocation log.</param>
    /// <returns>The number of logged <c>pull</c> invocations.</returns>
    private static int CountPulls(string invocationLog) =>
        File.Exists(invocationLog)
            ? File.ReadAllLines(invocationLog).Count(line => line.TrimStart().StartsWith("pull", StringComparison.Ordinal))
            : 0;

    /// <summary>
    ///     Creates a temporary folder that looks like a repo.
    /// </summary>
    /// <returns>The folder's path.</returns>
    private string CreateRepo()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_card_work_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(path, ".git"));
        File.WriteAllText(Path.Combine(path, ".git", "HEAD"), "ref: refs/heads/main\n");
        _tempPaths.Add(path);
        return path;
    }
}
