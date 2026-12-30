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
using DemaConsulting.AgentControl.GitIntegration;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.PackageCredentials;
using DemaConsulting.AgentControl.RepoConfig;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;
using DemaConsulting.AgentControl.Tests.GitIntegration;
using DemaConsulting.AgentControl.Tests.PackageCredentials;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for the "Switch branch" part of <see cref="RepoCardViewModel"/>: the command, the
///     request that opens the dialog, and the switch itself (<see cref="RepoCardViewModel.SwitchBranchAsync"/>).
/// </summary>
/// <remarks>
///     Tests that need git's real behavior (the pin file following the branch, a switch git refuses)
///     use a real working repository, a local bare repository and a clone of it (built by
///     <see cref="GitRepositoryFixture"/>, skipped where git is not installed and failed when the
///     environment variable <c>CI</c> is set); the others use <see cref="GitStub"/>. No Avalonia window is
///     constructed.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardSwitchBranchTests : IDisposable
{
    /// <summary>
    ///     Files and folders to delete when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that the command is not available for a card whose repo state has not been read, whose
    ///     folder is missing, or while the card runs another operation, and is available otherwise.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchCommand_RepoMissingOrBusy_CannotExecute()
    {
        // Arrange: a stub git whose switch takes a moment, a card for an existing folder and one for a missing folder
        var stub = GitStub.Create(extraCommands: [new GitStub.Command("switch", SleepSeconds: 2)]);
        _tempPaths.Add(stub.Path);
        var settings = new AppSettings { GitExecutablePath = stub.Path };
        var card = CreateCard(CreateTempDirectory(), settings);
        var missing = CreateCard(Path.Combine(Path.GetTempPath(), "agentcontrol_missing_" + Guid.NewGuid()), settings);

        // Assert: the state was not read yet
        Assert.False(card.SwitchBranchCommand.CanExecute(null));

        // Act: read the state
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        await missing.RefreshAsync(TestContext.Current.CancellationToken);

        // Assert: available for the existing folder only
        Assert.True(card.SwitchBranchCommand.CanExecute(null));
        Assert.False(missing.SwitchBranchCommand.CanExecute(null));

        // Act: a switch is running
        var switching = card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);
        var availableWhileBusy = card.SwitchBranchCommand.CanExecute(null);
        var busy = card.IsBusy;
        await switching;

        // Assert: not available while busy, available again afterwards
        Assert.True(busy);
        Assert.False(availableWhileBusy);
        Assert.True(card.SwitchBranchCommand.CanExecute(null));
    }

    /// <summary>
    ///     Test that executing the command raises the request the window answers by showing the dialog
    ///     and does nothing else.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchCommand_Executes_RaisesRequestForTheDialog()
    {
        // Arrange: a card whose state was read
        var stub = GitStub.Create();
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var requests = 0;
        card.SwitchBranchRequested += (_, _) => requests++;

        // Act
        card.SwitchBranchCommand.Execute(null);

        // Assert
        Assert.Equal(1, requests);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a switch asks git for the chosen branch, tells the user it was made and leaves the
    ///     card ready again.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_Success_RunsSwitchAndSetsStatusMessage()
    {
        // Arrange: a stub git that accepts the switch
        var argumentLog = Path.Combine(Path.GetTempPath(), "agentcontrol_switch_args_" + Guid.NewGuid() + ".log");
        _tempPaths.Add(argumentLog);
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("switch", Error: "Switched to a new branch 'feature/x'")]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);

        // Act: switch to a remote branch
        await card.SwitchBranchAsync(new BranchChoice("feature/x", "origin/feature/x", true), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("Switched to branch 'feature/x'.", card.StatusMessage);
        Assert.False(card.LastActionFailed);
        Assert.False(card.IsBusy);
        Assert.Contains("switch --track -- origin/feature/x", (await File.ReadAllLinesAsync(argumentLog, TestContext.Current.CancellationToken)).Select(line => line.Trim()));
    }

    /// <summary>
    ///     Test that a switch git refuses is reported in git's words, with the same text in the card's
    ///     status and in the error the window shows, and that the card is marked as failed.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_Refused_ShowsGitsReasonAndMarksTheCardFailed()
    {
        // Arrange: a stub git that refuses the switch
        var stub = GitStub.Create(extraCommands:
        [
            new GitStub.Command(
                "switch",
                Error: "error: Your local changes to the following files would be overwritten by checkout:\n\tfile.txt\nAborting\n",
                ExitCode: 1)
        ]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith("Could not switch to 'other': error: Your local changes", card.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("file.txt", card.StatusMessage, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was changed.", card.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(card.StatusMessage, Assert.Single(errors));
        Assert.True(card.LastActionFailed);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that git failing to start is reported as an error of the card, not thrown.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_GitCannotBeStarted_ReportsErrorWithoutThrowing()
    {
        // Arrange: a git executable that does not exist
        var card = CreateCard(
            CreateTempDirectory(),
            new AppSettings { GitExecutablePath = Path.Combine(Path.GetTempPath(), "no-such-git-" + Guid.NewGuid() + ".exe") });
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith("Failed to switch branch:", Assert.Single(errors), StringComparison.Ordinal);
        Assert.True(card.LastActionFailed);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a switch to a branch that pins another version makes the card show the new branch
    ///     and the new pin, because the card is refreshed in full after the switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_RealRepoWithOtherPin_PinChipFollowsTheNewBranch()
    {
        // Arrange: a clone whose main branch pins 1.0.0 and whose remote feature branch pins 2.0.0
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("main", card.CurrentBranch);
        Assert.Equal("1.0.0", card.PinnedPackageVersion);

        // Act: switch to the remote branch
        await card.SwitchBranchAsync(new BranchChoice("feature", "origin/feature", true), TestContext.Current.CancellationToken);

        // Assert: the branch chip and the pin follow, and the outcome of the switch is the status
        Assert.Equal("feature", card.CurrentBranch);
        Assert.Equal("contoso-agents", card.PinnedPackageName);
        Assert.Equal("2.0.0", card.PinnedPackageVersion);
        Assert.Equal("Switched to branch 'feature'.", card.StatusMessage);
        Assert.False(card.LastActionFailed);
        Assert.False(card.IsBusy);
        Assert.True(card.CanPull);

        // Act: and back to the local branch
        await card.SwitchBranchAsync(new BranchChoice("main", "main", false), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("main", card.CurrentBranch);
        Assert.Equal("1.0.0", card.PinnedPackageVersion);
    }

    /// <summary>
    ///     Test that a switch that would overwrite an uncommitted change is refused with git's reason
    ///     and changes nothing: the card stays on its branch and the change is intact.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_Blocked_ShowsGitReasonAndKeepsBranch()
    {
        // Arrange: a clone with an edit of the pin file that the feature branch also changes
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        fixture.Git(clonePath, "branch", "feature", "origin/feature");
        var pinFile = Path.Combine(clonePath, ".agentcontrol.json");
        await File.WriteAllTextAsync(pinFile, "{ \"edited\": true }", TestContext.Current.CancellationToken);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("feature", "feature", false), TestContext.Current.CancellationToken);

        // Assert: git's reason names the file; the branch and the edit are as they were
        Assert.StartsWith("Could not switch to 'feature':", card.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(".agentcontrol.json", card.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(card.StatusMessage, Assert.Single(errors));
        Assert.True(card.LastActionFailed);
        Assert.Equal("main", card.CurrentBranch);
        Assert.Equal("{ \"edited\": true }", await File.ReadAllTextAsync(pinFile, TestContext.Current.CancellationToken));
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a switch from a branch with an uncommitted change that does not conflict with the
    ///     target branch succeeds, the change travels with it, and the card still shows the working tree
    ///     as having uncommitted changes (so a pull stays unavailable).
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_RealRepo_UnrelatedDirtyFile_StaysDirtyAfterSwitch()
    {
        // Arrange: notes.md is the same on both branches; only the pin differs
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        fixture.Commit(
            new Dictionary<string, string> { [".agentcontrol.json"] = PinFileText("1.0.0"), ["notes.md"] = "notes" },
            "Pin 1.0.0");
        fixture.Git(fixture.WorkPath, "switch", "-q", "-c", "feature");
        fixture.Commit(new Dictionary<string, string> { [".agentcontrol.json"] = PinFileText("2.0.0") }, "Pin 2.0.0");
        fixture.Git(fixture.WorkPath, "switch", "-q", "main");
        fixture.Git(fixture.WorkPath, "push", "-q", fixture.RemotePath, "main", "feature");
        fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");
        var clonePath = Path.Combine(fixture.Root, "clone");
        fixture.Git(fixture.Root, "clone", "-q", "-b", "main", fixture.RemotePath, clonePath);
        var notes = Path.Combine(clonePath, "notes.md");
        await File.WriteAllTextAsync(notes, "my edit", TestContext.Current.CancellationToken);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(card.IsWorkingTreeDirty);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("feature", "origin/feature", true), TestContext.Current.CancellationToken);

        // Assert: the switch worked, the pin follows, the edit is intact and the card still shows it
        Assert.False(card.LastActionFailed);
        Assert.Equal("feature", card.CurrentBranch);
        Assert.Equal("2.0.0", card.PinnedPackageVersion);
        Assert.Equal("my edit", await File.ReadAllTextAsync(notes, TestContext.Current.CancellationToken));
        Assert.True(card.IsWorkingTreeDirty);
        Assert.False(card.CanPull);
    }

    /// <summary>
    ///     Test that a switch from a detached HEAD to a branch works and the card then shows the branch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_DetachedHead_ShowsDetachedAndSwitchesToBranch()
    {
        // Arrange: a clone whose HEAD is detached
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        fixture.Git(clonePath, "checkout", "-q", "--detach");
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("(detached)", card.CurrentBranch);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("main", "main", false), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("main", card.CurrentBranch);
        Assert.Equal("Switched to branch 'main'.", card.StatusMessage);
    }

    /// <summary>
    ///     Test that the switch runs git off the calling (UI) thread: started on a guarded thread it
    ///     records no blocking call, and the git is only run once the work proceeds.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_RunsGitOffTheUiThread()
    {
        // Arrange: a card whose state was read, with a stub git that accepts the switch
        var stub = GitStub.Create(extraCommands: [new GitStub.Command("switch", SleepSeconds: 1)]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        BlockingCallGuard.TakeViolations();

        // Act: start the switch on a guarded thread; the record of refused calls is read before any await
        Task switching;
        using (BlockingCallGuard.GuardCurrentThread())
        {
            switching = card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);
        }

        var violations = BlockingCallGuard.TakeViolations();
        var busyWhileRunning = card.IsBusy;
        await switching;

        // Assert: nothing blocked on the guarded thread; the card was busy meanwhile and is ready again
        Assert.Empty(violations);
        Assert.True(busyWhileRunning);
        Assert.False(card.IsBusy);
        Assert.Equal("Switched to branch 'other'.", card.StatusMessage);
    }

    /// <summary>
    ///     Test that the dialog's view model reads the branches through the card's git, off the UI thread.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_CreateSwitchBranchViewModel_ListsTheBranchesGitReports()
    {
        // Arrange: a stub git that reports two branches
        var stub = GitStub.Create(extraCommands:
        [
            new GitStub.Command("for-each-ref", Output: "*\trefs/heads/main\n \trefs/heads/other\n"),
            new GitStub.Command("remote")
        ]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });

        // Act
        var viewModel = card.CreateSwitchBranchViewModel();
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(["main", "other"], viewModel.Items.Select(item => item.Name));
        Assert.Equal("Currently on main", viewModel.CurrentText);
        Assert.Contains(card.RepoName, viewModel.Title, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a switch git does not finish within the switch limit is stopped, the card then reads
    ///     its branch and working tree from disk again, and the card, and the error the window shows, say
    ///     that the result is unknown; the card stays marked as failed and ready.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_TimesOut_RefreshesAndSaysResultIsUnknown()
    {
        // Arrange: a git whose switch hangs, a one-second switch limit and a card whose state was read
        var argumentLog = TempFile("switch_timeout_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("switch", SleepSeconds: GitStub.HangSeconds)]);
        _tempPaths.Add(stub.Path);
        _tempPaths.Add(stub.FinishedMarkerPath);
        var card = CreateCard(
            CreateTempDirectory(),
            new AppSettings { GitExecutablePath = stub.Path },
            gitTimeouts: new GitClientTimeouts(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(10))
            {
                SwitchBranch = TimeSpan.FromSeconds(1)
            });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);

        // Assert: said as unknown, in the status and in the error; marked failed; ready again
        var expected =
            "Switching to 'other' did not finish within 1 second and was stopped; the result is unknown. " +
            "The card shows what is on disk now.";
        Assert.Equal(expected, card.StatusMessage);
        Assert.Equal(expected, Assert.Single(errors));
        Assert.True(card.LastActionFailed);
        Assert.False(card.IsBusy);

        // Assert: after the stopped switch git was asked for the branch and the working tree again
        var calls = ReadLog(argumentLog);
        var switchIndex = Array.FindIndex(calls, call => call.StartsWith("switch", StringComparison.Ordinal));
        Assert.True(switchIndex >= 0);
        var after = calls.Skip(switchIndex + 1).ToArray();
        Assert.Contains(after, call => call.StartsWith("rev-parse --abbrev-ref", StringComparison.Ordinal));
        Assert.Contains(after, call => call.StartsWith("status", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a card that was removed from the list while its switch ran reads nothing afterwards
    ///     (no git call follows the switch), and still reports the outcome of the switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_CardRetiredDuringSwitch_ReadsNothingAndReportsOutcome()
    {
        // Arrange: a switch that takes a moment
        var argumentLog = TempFile("switch_retired_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("switch", SleepSeconds: 2)]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var switching = card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => ReadLog(argumentLog).Any(call => call.StartsWith("switch", StringComparison.Ordinal)));

        // Act: the repo is removed from the list while git switches
        card.Retire();
        await switching;

        // Assert: the switch's outcome is reported, and git was not asked anything after the switch
        Assert.Equal("Switched to branch 'other'.", card.StatusMessage);
        Assert.False(card.LastActionFailed);
        Assert.False(card.IsBusy);
        var calls = ReadLog(argumentLog);
        var switchIndex = Array.FindIndex(calls, call => call.StartsWith("switch", StringComparison.Ordinal));
        Assert.Empty(calls.Skip(switchIndex + 1));
    }

    /// <summary>
    ///     Test that a caller who gives up while the switch runs does not turn a switch that was made into
    ///     "The operation was canceled.": the card keeps saying it switched, and still reads the branch
    ///     and the working tree after it.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_RefreshCanceledAfterSwitch_KeepsSwitchedMessageAndReadsBranch()
    {
        // Arrange: a switch that takes a moment and a caller that gives up while it runs
        var argumentLog = TempFile("switch_canceled_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("switch", SleepSeconds: 2)]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var switching = card.SwitchBranchAsync(new BranchChoice("other", "other", false), giveUp.Token);
        await WaitUntilAsync(() => ReadLog(argumentLog).Any(call => call.StartsWith("switch", StringComparison.Ordinal)));

        // Act: the switch is not interrupted; the refresh that follows starts canceled
        await giveUp.CancelAsync();
        await switching;

        // Assert: the switch's outcome stands, and the branch and working tree were read after it
        Assert.Equal("Switched to branch 'other'.", card.StatusMessage);
        Assert.False(card.LastActionFailed);
        Assert.False(card.IsBusy);
        var calls = ReadLog(argumentLog);
        var switchIndex = Array.FindIndex(calls, call => call.StartsWith("switch", StringComparison.Ordinal));
        var after = calls.Skip(switchIndex + 1).ToArray();
        Assert.Contains(after, call => call.StartsWith("rev-parse --abbrev-ref", StringComparison.Ordinal));
        Assert.Contains(after, call => call.StartsWith("status", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a switch asked for while the card runs another operation is not started and says so.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_CardBusy_DropsTheSwitchWithAMessage()
    {
        // Arrange: a switch is running
        var argumentLog = TempFile("switch_busy_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("switch", SleepSeconds: 2)]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var first = card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);
        Assert.True(card.IsBusy);

        // Act: a second switch is asked for
        await card.SwitchBranchAsync(new BranchChoice("third", "third", false), TestContext.Current.CancellationToken);
        var messageWhileBusy = card.StatusMessage;
        await first;

        // Assert: the second one was dropped with a message, the first one ended normally
        Assert.Equal("Another operation is running on this card; switching to 'third' was not started.", messageWhileBusy);
        Assert.Equal("Switched to branch 'other'.", card.StatusMessage);
        Assert.Single(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a switch to a remote branch (a new local branch tracking it) that would overwrite an
    ///     uncommitted change is refused with git's reason and changes nothing: no local branch is made
    ///     and the card stays on its branch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_RemoteBranchBlocked_ShowsGitsReasonAndNothingChanges()
    {
        // Arrange: a clone with an edit of the pin file that the remote feature branch also changes
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var pinFile = Path.Combine(clonePath, ".agentcontrol.json");
        await File.WriteAllTextAsync(pinFile, "{ \"edited\": true }", TestContext.Current.CancellationToken);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        await card.SwitchBranchAsync(new BranchChoice("feature", "origin/feature", true), TestContext.Current.CancellationToken);

        // Assert: git's reason names the file, and neither the branches nor the edit changed
        Assert.StartsWith("Could not switch to 'feature':", card.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(".agentcontrol.json", card.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(card.StatusMessage, Assert.Single(errors));
        Assert.True(card.LastActionFailed);
        Assert.Equal("main", card.CurrentBranch);
        Assert.Equal("main", fixture.Git(clonePath, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.Equal(string.Empty, fixture.Git(clonePath, "branch", "--list", "feature").Trim());
        Assert.Equal("{ \"edited\": true }", await File.ReadAllTextAsync(pinFile, TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Test that reads of the card that were queued behind the switch's refresh end with the card
    ///     showing the new branch: the switch's git runs first (outside the held reads), its refresh and a
    ///     background read queued beside it are then held together and released, and every read sees the
    ///     branch after the switch, so none can put the old one back.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_OverlappingQueuedReads_EndsWithTheNewBranch()
    {
        // Arrange: a clone whose state was read; from now on the card's background work is held at a gate
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var gate = new GatedBackgroundWorkRunner();
        var card = CreateCard(clonePath, new AppSettings(), backgroundWork: gate);
        var firstRead = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        gate.Release();
        await firstRead;
        Assert.Equal("main", card.CurrentBranch);
        gate.Close();

        // Act: the switch's own git job is held first, and let through alone (the gate closes again in the
        // same step), so git's switch has ended before any read starts; the refresh that follows it is held
        // at the gate, and a background read is queued beside it
        var switching = card.SwitchBranchAsync(new BranchChoice("feature", "origin/feature", true), TestContext.Current.CancellationToken);
        await gate.FirstCall;
        gate.ReleaseHeldAndClose();
        await gate.FirstCall;
        var background = card.RefreshRepoStateAsync(
            RepoRefreshPriority.Background, cheapFacts: true, workingTree: true, cancellationToken: TestContext.Current.CancellationToken);
        gate.Release();
        await switching;
        await background;

        // Assert
        Assert.Equal("feature", card.CurrentBranch);
        Assert.Equal("2.0.0", card.PinnedPackageVersion);
        Assert.Equal("Switched to branch 'feature'.", card.StatusMessage);
        Assert.False(card.LastActionFailed);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a background read that read the repo before the switch was made, and whose answer lands
    ///     only after the switch's own refresh was applied, is dropped: the older answer never puts the old
    ///     branch back, whatever the order in which the answers arrive.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsync_ReadOfTheOldBranchLandsLate_IsDropped()
    {
        // Arrange: a clone whose state was read; then the switch's git job is held, and a background read
        // that has read "main" has its answer held
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var runner = new StaleReadRunner();
        var card = CreateCard(clonePath, new AppSettings(), backgroundWork: runner);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("main", card.CurrentBranch);
        runner.Arm();
        var switching = card.SwitchBranchAsync(new BranchChoice("feature", "origin/feature", true), TestContext.Current.CancellationToken);
        await runner.SwitchJobHeld;
        var stale = card.RefreshRepoStateAsync(
            RepoRefreshPriority.Background, cheapFacts: true, workingTree: false, cancellationToken: TestContext.Current.CancellationToken);
        await runner.StaleReadExecuted;

        // Act: the switch is made and its refresh applied while the older answer is still held
        runner.ReleaseSwitchJob();
        await switching;
        var branchBeforeTheOlderAnswer = card.CurrentBranch;
        runner.ReleaseStaleAnswer();
        await stale;

        // Assert: the card showed the new branch before the older answer arrived and still does
        Assert.Equal("feature", branchBeforeTheOlderAnswer);
        Assert.Equal("feature", card.CurrentBranch);
        Assert.Equal("2.0.0", card.PinnedPackageVersion);
        Assert.Equal("Switched to branch 'feature'.", card.StatusMessage);
        Assert.False(card.LastActionFailed);
    }

    /// <summary>
    ///     Test that the group dialog's read of a card reports its branches, current branch and dirty
    ///     working tree, and runs through the card's shared queue (its background work), not on the
    ///     caller's thread.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_ReadBranchesForGroup_ReadsBranchesAndWorkingTreeThroughTheQueue()
    {
        // Arrange: a clone on main with an untracked file; the card's background work is held at a gate
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        await File.WriteAllTextAsync(Path.Combine(clonePath, "scratch.txt"), "scratch", TestContext.Current.CancellationToken);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = CreateCard(clonePath, new AppSettings(), backgroundWork: gate);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        gate.Close();

        // Act: the read waits at the gate until it is opened
        var reading = card.ReadBranchesForGroupAsync(fetchFirst: false, TestContext.Current.CancellationToken);
        await gate.FirstCall;
        var completedWhileHeld = reading.IsCompleted;
        gate.Release();
        var snapshot = await reading;

        // Assert
        Assert.False(completedWhileHeld);
        Assert.Equal("main", snapshot.Branches.CurrentBranch);
        Assert.Equal(["main"], snapshot.Branches.Local);
        Assert.Equal(["origin/feature"], snapshot.Branches.Remote.Select(branch => branch.FullName));
        Assert.False(snapshot.IsWorkingTreeClean);
        Assert.Null(snapshot.FetchProblem);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a read with "Fetch first" lists a branch pushed to the remote after the clone, which
    ///     a read without the fetch does not know, and leaves the current branch alone.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_ReadBranchesForGroup_FetchFirst_SeesBranchPushedMeanwhile()
    {
        // Arrange: a clone; then a branch is pushed to the remote
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        fixture.Git(fixture.WorkPath, "switch", "-q", "-c", "pushed-later");
        fixture.Commit(new Dictionary<string, string> { ["later.txt"] = "later" }, "Later");
        fixture.Git(fixture.WorkPath, "push", "-q", fixture.RemotePath, "pushed-later");
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);

        // Act
        var withoutFetch = await card.ReadBranchesForGroupAsync(fetchFirst: false, TestContext.Current.CancellationToken);
        var withFetch = await card.ReadBranchesForGroupAsync(fetchFirst: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.DoesNotContain(withoutFetch.Branches.Remote, branch => branch.Name == "pushed-later");
        Assert.Contains(withFetch.Branches.Remote, branch => branch.FullName == "origin/pushed-later");
        Assert.Null(withFetch.FetchProblem);
        Assert.Equal("main", withFetch.Branches.CurrentBranch);
        Assert.True(withFetch.IsWorkingTreeClean);
    }

    /// <summary>
    ///     Test that a fetch that cannot reach the remote is reported as the read's fetch problem, and the
    ///     branches the repository already knows are still read.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_ReadBranchesForGroup_FetchFails_ReportsProblemAndStillReads()
    {
        // Arrange: a clone whose remote is gone
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        fixture.Git(clonePath, "remote", "set-url", "origin", Path.Combine(fixture.Root, "no-such-remote"));
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);

        // Act
        var snapshot = await card.ReadBranchesForGroupAsync(fetchFirst: true, TestContext.Current.CancellationToken);

        // Assert
        Assert.StartsWith("Fetch failed:", snapshot.FetchProblem, StringComparison.Ordinal);
        Assert.Equal("main", snapshot.Branches.CurrentBranch);
        Assert.Equal(["origin/feature"], snapshot.Branches.Remote.Select(branch => branch.FullName));
    }

    /// <summary>
    ///     Test that a read that is given up while it waits in the queue throws a cancellation and never
    ///     starts git.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_ReadBranchesForGroup_CanceledWhileWaiting_StartsNoGit()
    {
        // Arrange: a stub git; the card's background work is held at a gate after the first read
        var argumentLog = TempFile("group_read_canceled_args.log");
        var stub = GitStub.Create(argumentLogPath: argumentLog);
        _tempPaths.Add(stub.Path);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path }, backgroundWork: gate);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        gate.Close();
        var callsBefore = ReadLog(argumentLog).Length;
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var reading = card.ReadBranchesForGroupAsync(fetchFirst: true, giveUp.Token);
        await gate.FirstCall;

        // Act
        await giveUp.CancelAsync();
        gate.Release();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        Assert.Equal(callsBefore, ReadLog(argumentLog).Length);
    }

    /// <summary>
    ///     Test that a group's switch to a branch the repository knows only on its remote creates the
    ///     tracking branch, and the card follows the branch and the pin of the new branch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_RemoteOnlyBranch_SwitchesWithTrackingAndFollowsPin()
    {
        // Arrange: main pins 1.0.0, the remote feature branch pins 2.0.0
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("feature", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Switched, "Switched to branch 'feature'."), result);
        Assert.Equal("feature", card.CurrentBranch);
        Assert.Equal("2.0.0", card.PinnedPackageVersion);
        Assert.Equal("origin", fixture.Git(clonePath, "config", "branch.feature.remote").Trim());
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.ShowSkippedBadge);
        Assert.False(card.IsBusy);
        Assert.Empty(errors);
    }

    /// <summary>
    ///     Test that a group's switch to a branch the repository has locally switches to it, and the card
    ///     shows the new branch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_LocalBranch_SwitchesAndShowsNewBranch()
    {
        // Arrange: a local feature branch
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        fixture.Git(clonePath, "branch", "feature", "origin/feature");
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("feature", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SwitchBranchAllCardKind.Switched, result.Kind);
        Assert.Equal("feature", card.CurrentBranch);
        Assert.Equal("feature", fixture.Git(clonePath, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.Equal("Switched to branch 'feature'.", card.StatusMessage);
    }

    /// <summary>
    ///     Test that a repository on the branch already is left as it is and counted as already on it,
    ///     without a badge.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_AlreadyOnBranch_ChangesNothingAndCountsAlreadyOn()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("main", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.AlreadyOn, "Already on 'main'."), result);
        Assert.Equal("Already on 'main'.", card.StatusMessage);
        Assert.Equal("main", card.CurrentBranch);
        Assert.False(card.ShowSkippedBadge);
        Assert.False(card.ShowErrorBadge);
    }

    /// <summary>
    ///     Test that a repository with uncommitted changes is skipped with the reason on its skipped badge,
    ///     and nothing is changed: the branch and the change stay.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_UncommittedChanges_SkipsWithReasonAndChangesNothing()
    {
        // Arrange: an untracked file that would travel with a switch
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var scratch = Path.Combine(clonePath, "scratch.txt");
        await File.WriteAllTextAsync(scratch, "scratch", TestContext.Current.CancellationToken);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("feature", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Skipped, "Uncommitted changes."), result);
        Assert.Equal("Uncommitted changes.", card.SkipReason);
        Assert.True(card.ShowSkippedBadge);
        Assert.False(card.ShowErrorBadge);
        Assert.Equal("main", fixture.Git(clonePath, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.Equal(string.Empty, fixture.Git(clonePath, "branch", "--list", "feature").Trim());
        Assert.Equal("scratch", await File.ReadAllTextAsync(scratch, TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Test that a repository without the branch is skipped with the reason, and no branch is created.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_BranchMissing_SkipsWithReason()
    {
        // Arrange
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("nope", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Skipped, "No branch 'nope' in this repository."), result);
        Assert.True(card.ShowSkippedBadge);
        Assert.Equal(string.Empty, fixture.Git(clonePath, "branch", "--list", "nope").Trim());
        Assert.Equal("main", card.CurrentBranch);
    }

    /// <summary>
    ///     Test that a repository that has the branch on two remotes and no local branch of the name is
    ///     skipped as ambiguous, naming the remotes, and nothing is created.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_SeveralRemotes_SkipsAsAmbiguous()
    {
        // Arrange: a second remote with the same branches
        using var fixture = GitRepositoryFixture.CreateOrSkip();
        var clonePath = CloneWithFeatureBranch(fixture);
        fixture.Git(clonePath, "remote", "add", "fork", fixture.RemotePath);
        fixture.Git(clonePath, "fetch", "-q", "fork");
        var card = CreateCard(clonePath, new AppSettings());
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("feature", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SwitchBranchAllCardKind.Skipped, result.Kind);
        Assert.Contains("several remotes (fork, origin)", result.Reason, StringComparison.Ordinal);
        Assert.True(card.ShowSkippedBadge);
        Assert.Equal(string.Empty, fixture.Git(clonePath, "branch", "--list", "feature").Trim());
    }

    /// <summary>
    ///     Test that a switch git refuses shows the error badge with git's words, and raises no error for
    ///     a message box: the group's summary reports it.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_GitRefuses_ShowsErrorBadgeWithoutMessageBox()
    {
        // Arrange: a stub git that lists a local branch "other" and refuses the switch
        var stub = GitStub.Create(extraCommands:
        [
            new GitStub.Command("for-each-ref", Output: "*\trefs/heads/main\n \trefs/heads/other\n"),
            new GitStub.Command("remote", Output: "origin\n"),
            new GitStub.Command("switch", Error: "error: cannot switch: a lock is held\n", ExitCode: 128)
        ]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SwitchBranchAllCardKind.Failed, result.Kind);
        Assert.Equal("Could not switch to 'other': error: cannot switch: a lock is held Nothing was changed.", result.Reason);
        Assert.True(card.ShowErrorBadge);
        Assert.Equal(result.Reason, card.ErrorDetail);
        Assert.False(card.ShowSkippedBadge);
        Assert.Empty(errors);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a card busy with another operation is skipped with the reason, and git is not asked
    ///     anything for the group's switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_BusyCard_IsSkippedWithoutGit()
    {
        // Arrange: the card's own switch is running
        var argumentLog = TempFile("group_switch_busy_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands: [new GitStub.Command("switch", SleepSeconds: 2)]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var own = card.SwitchBranchAsync(new BranchChoice("other", "other", false), TestContext.Current.CancellationToken);
        Assert.True(card.IsBusy);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("third", round, TestContext.Current.CancellationToken);
        var skipReason = card.SkipReason;
        await own;

        // Assert
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Skipped, "Busy with another operation."), result);
        Assert.Equal("Busy with another operation.", skipReason);
        Assert.Single(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("for-each-ref", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch given up while it waits in the queue is reported as canceled, without
    ///     an error, and git is neither asked for the branches nor to switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_CanceledBeforeGitStarts_ReportsCanceledWithoutError()
    {
        // Arrange: the card's background work is held at a gate after its first read
        var argumentLog = TempFile("group_switch_canceled_args.log");
        var stub = GitStub.Create(argumentLogPath: argumentLog, extraCommands: [new GitStub.Command("switch")]);
        _tempPaths.Add(stub.Path);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path }, backgroundWork: gate);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        gate.Close();
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var switching = card.SwitchBranchAsPartOfGroupAsync("other", round, giveUp.Token);
        await gate.FirstCall;

        // Act
        await giveUp.CancelAsync();
        gate.Release();
        var result = await switching;

        // Assert
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Canceled, "Canceled."), result);
        Assert.Equal("Switch canceled.", card.StatusMessage);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.IsBusy);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("for-each-ref", StringComparison.Ordinal));
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch canceled while the card still waits for its pending repo-state read
    ///     (before the switch job is queued) is reported as canceled from the operation's outcome, without
    ///     an error, and git is neither asked for the branches nor to switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_CanceledWhileStateReadWaits_ReportsCanceledWithoutError()
    {
        // Arrange: a read card whose next background read is held at the gate, so the group's switch
        // waits for it before it can decide anything
        var argumentLog = TempFile("group_switch_state_wait_args.log");
        var stub = GitStub.Create(argumentLogPath: argumentLog, extraCommands: [new GitStub.Command("switch")]);
        _tempPaths.Add(stub.Path);
        var gate = new GatedBackgroundWorkRunner();
        gate.Release();
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path }, backgroundWork: gate);
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        gate.Close();
        var pendingRead = card.RefreshCheapInBackgroundAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var switching = card.SwitchBranchAsPartOfGroupAsync("other", round, giveUp.Token);
        Assert.True(card.IsBusy);

        // Act: the group's switch is canceled while the card waits for its read
        await giveUp.CancelAsync();
        var result = await switching;
        gate.Release();
        await pendingRead;

        // Assert: canceled without an error, not busy, and no git job of the switch ran
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Canceled, "Canceled."), result);
        Assert.Equal("The operation was canceled.", card.StatusMessage);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.ShowSkippedBadge);
        Assert.False(card.IsBusy);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("for-each-ref", StringComparison.Ordinal));
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a switch git refuses with an error that carries credentials - a remote URL with a
    ///     user, a password and a query string, and an Authorization header a hook echoed - shows and
    ///     logs only the redacted text: the result's reason, the card's status and error badge, and
    ///     every line the card logs.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_GitRefusesWithCredentials_ShowsAndLogsOnlyRedactedText()
    {
        // Arrange: capture what the card logs, and a stub git that lists a local branch "other" and
        // refuses the switch with credential-bearing text
        var log = new ListLogger();
        var previousFactory = AppLogging.Factory;
        AppLogging.Factory = new SingleLoggerFactory(log);
        try
        {
            var stub = GitStub.Create(extraCommands:
            [
                new GitStub.Command("for-each-ref", Output: "*\trefs/heads/main\n \trefs/heads/other\n"),
                new GitStub.Command("remote", Output: "origin\n"),
                new GitStub.Command(
                    "switch",
                    Error: "fatal: unable to access 'https://svc:sentinel-password@git.example.com/repo.git/?token=sentinel-query': " +
                           "hook said Authorization: Basic sentinel-authorization\n",
                    ExitCode: 128)
            ]);
            _tempPaths.Add(stub.Path);
            var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
            await card.RefreshAsync(TestContext.Current.CancellationToken);
            using var round = new PackageSourceReadRound(new SourceFailureMemo());

            // Act
            var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

            // Assert: refused in git's words with the secrets removed, on the result, the status and the badge
            Assert.Equal(SwitchBranchAllCardKind.Failed, result.Kind);
            Assert.StartsWith("Could not switch to 'other': fatal: unable to access", result.Reason, StringComparison.Ordinal);
            Assert.Contains(SecretRedactor.Redacted, result.Reason, StringComparison.Ordinal);
            Assert.DoesNotContain("sentinel", result.Reason, StringComparison.Ordinal);
            Assert.DoesNotContain("sentinel", card.StatusMessage ?? string.Empty, StringComparison.Ordinal);
            Assert.True(card.ShowErrorBadge);
            Assert.DoesNotContain("sentinel", card.ErrorDetail ?? string.Empty, StringComparison.Ordinal);
        }
        finally
        {
            AppLogging.Factory = previousFactory;
        }

        // Assert: the refusal was logged, and nothing logged holds a secret
        Assert.Contains(log.Snapshot(), line => line.Contains("was refused", StringComparison.Ordinal));
        Assert.All(log.Snapshot(), line => Assert.DoesNotContain("sentinel", line, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch canceled while its job reads the repo's branches - the job has
    ///     started, git has not been asked to switch - stops the read, switches nothing and is reported
    ///     as canceled without an error.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_CanceledDuringLiveRead_SwitchesNothingAndReportsCanceled()
    {
        // Arrange: a stub git whose branch listing hangs, so the group's switch job is held in its live
        // read; the branch "other" exists locally, so the job would switch once the read finished
        var argumentLog = TempFile("group_switch_read_cancel_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands:
            [
                new GitStub.Command(
                    "for-each-ref", Output: "*\trefs/heads/main\n \trefs/heads/other\n", SleepSeconds: GitStub.HangSeconds),
                new GitStub.Command("remote", Output: "origin\n"),
                new GitStub.Command("switch")
            ]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var switching = card.SwitchBranchAsPartOfGroupAsync("other", round, giveUp.Token);
        await WaitUntilAsync(() => ReadLog(argumentLog).Any(call => call.StartsWith("for-each-ref", StringComparison.Ordinal)));

        // Act: the group's switch is canceled while the live read runs
        await giveUp.CancelAsync();
        var result = await switching;

        // Assert: canceled without an error, and git was never asked to switch
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Canceled, "Canceled."), result);
        Assert.Equal("Switch canceled.", card.StatusMessage);
        Assert.False(card.ShowErrorBadge);
        Assert.False(card.IsBusy);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch refused because the repo's folder is missing is reported as skipped
    ///     with the card's reason on its skipped badge, and git is not asked anything for it.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_FolderMissing_SkipsWithReasonWithoutGit()
    {
        // Arrange: a card whose folder does not exist, its state read
        var argumentLog = TempFile("group_switch_missing_args.log");
        var stub = GitStub.Create(argumentLogPath: argumentLog, extraCommands: [new GitStub.Command("switch")]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(
            Path.Combine(Path.GetTempPath(), "agentcontrol_missing_" + Guid.NewGuid()), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.True(card.IsMissing);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Skipped, "This repo's folder could not be found; nothing was done."),
            result);
        Assert.True(card.ShowSkippedBadge);
        Assert.Equal(result.Reason, card.SkipReason);
        Assert.False(card.ShowErrorBadge);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("for-each-ref", StringComparison.Ordinal));
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch refused because the card was removed from the list is reported as
    ///     skipped with the card's reason, and git is not asked anything for it.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_CardRemoved_SkipsWithReasonWithoutGit()
    {
        // Arrange: a read card that was then removed from the list
        var argumentLog = TempFile("group_switch_removed_args.log");
        var stub = GitStub.Create(argumentLogPath: argumentLog, extraCommands: [new GitStub.Command("switch")]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        card.Retire();
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Skipped, "This repo was removed from the list; nothing was done."),
            result);
        Assert.Equal(result.Reason, card.SkipReason);
        Assert.False(card.ShowErrorBadge);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("for-each-ref", StringComparison.Ordinal));
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch git does not finish within the switch limit is reported as failed on
    ///     the card's error badge - the result unknown - without a message box, and that the card then
    ///     reads its branch and working tree from disk again.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_TimesOut_FailsSayingResultIsUnknown()
    {
        // Arrange: a stub git that lists a local branch "other" and whose switch hangs past a one-second limit
        var argumentLog = TempFile("group_switch_timeout_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands:
            [
                new GitStub.Command("for-each-ref", Output: "*\trefs/heads/main\n \trefs/heads/other\n"),
                new GitStub.Command("remote", Output: "origin\n"),
                new GitStub.Command("switch", SleepSeconds: GitStub.HangSeconds)
            ]);
        _tempPaths.Add(stub.Path);
        _tempPaths.Add(stub.FinishedMarkerPath);
        var card = CreateCard(
            CreateTempDirectory(),
            new AppSettings { GitExecutablePath = stub.Path },
            gitTimeouts: new GitClientTimeouts(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(10))
            {
                SwitchBranch = TimeSpan.FromSeconds(1)
            });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

        // Assert: failed with the unknown result on the error badge, no message box
        var expected =
            "Switching to 'other' did not finish within 1 second and was stopped; the result is unknown. " +
            "The card shows what is on disk now.";
        Assert.Equal(new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Failed, expected), result);
        Assert.True(card.ShowErrorBadge);
        Assert.Equal(expected, card.ErrorDetail);
        Assert.Empty(errors);
        Assert.False(card.IsBusy);

        // Assert: after the stopped switch git was asked for the branch and the working tree again
        var calls = ReadLog(argumentLog);
        var switchIndex = Array.FindIndex(calls, call => call.StartsWith("switch", StringComparison.Ordinal));
        Assert.True(switchIndex >= 0);
        var after = calls.Skip(switchIndex + 1).ToArray();
        Assert.Contains(after, call => call.StartsWith("rev-parse --abbrev-ref", StringComparison.Ordinal));
        Assert.Contains(after, call => call.StartsWith("status", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch with a git that cannot be started is reported as failed on the card's
    ///     error badge with the reason, without a message box: the job's first git call, its live read,
    ///     cannot run, so nothing is decided or switched.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_GitCannotBeStarted_FailsWithErrorBadge()
    {
        // Arrange: a git executable that does not exist
        var card = CreateCard(
            CreateTempDirectory(),
            new AppSettings { GitExecutablePath = Path.Combine(Path.GetTempPath(), "no-such-git-" + Guid.NewGuid() + ".exe") });
        var errors = new List<string>();
        card.ErrorOccurred += (_, message) => errors.Add(message);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SwitchBranchAllCardKind.Failed, result.Kind);
        Assert.StartsWith("Reading the branches failed:", result.Reason, StringComparison.Ordinal);
        Assert.True(card.ShowErrorBadge);
        Assert.Equal(result.Reason, card.ErrorDetail);
        Assert.Empty(errors);
        Assert.False(card.IsBusy);
    }

    /// <summary>
    ///     Test that a group's switch whose live read of the branches fails (git refuses to list them) is
    ///     reported as failed with the reason on the error badge, and git is not asked to switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_BranchesCannotBeRead_FailsWithoutSwitching()
    {
        // Arrange: a stub git that cannot list the branches
        var argumentLog = TempFile("group_switch_read_problem_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands:
            [
                new GitStub.Command("for-each-ref", Error: "fatal: not a git repository\n", ExitCode: 128),
                new GitStub.Command("switch")
            ]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("other", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(SwitchBranchAllCardKind.Failed, result.Kind);
        Assert.StartsWith("Reading the branches failed:", result.Reason, StringComparison.Ordinal);
        Assert.Contains("not a git repository", result.Reason, StringComparison.Ordinal);
        Assert.True(card.ShowErrorBadge);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Test that a group's switch to a branch whose name git's client refuses (it starts with a dash, so
    ///     it could be read as an option) is reported as failed with the reason, and git is never asked to
    ///     switch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_SwitchBranchAsPartOfGroup_InvalidBranchName_FailsWithoutSwitching()
    {
        // Arrange: a stub git that lists a local branch named "-bad"
        var argumentLog = TempFile("group_switch_invalid_name_args.log");
        var stub = GitStub.Create(
            argumentLogPath: argumentLog,
            extraCommands:
            [
                new GitStub.Command("for-each-ref", Output: "*\trefs/heads/main\n \trefs/heads/-bad\n"),
                new GitStub.Command("remote", Output: "origin\n"),
                new GitStub.Command("switch")
            ]);
        _tempPaths.Add(stub.Path);
        var card = CreateCard(CreateTempDirectory(), new AppSettings { GitExecutablePath = stub.Path });
        await card.RefreshAsync(TestContext.Current.CancellationToken);
        using var round = new PackageSourceReadRound(new SourceFailureMemo());

        // Act
        var result = await card.SwitchBranchAsPartOfGroupAsync("-bad", round, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            new SwitchBranchAllCardResult(
                SwitchBranchAllCardKind.Failed, "Could not switch to '-bad': the branch name is not valid. Nothing was changed."),
            result);
        Assert.True(card.ShowErrorBadge);
        Assert.DoesNotContain(ReadLog(argumentLog), call => call.StartsWith("switch", StringComparison.Ordinal));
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
                    GitSourceProvider.DeleteDirectory(path);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup; leftover temp files do not fail the test.
            }
        }
    }

    /// <summary>
    ///     Creates a card for a repo folder that never starts a real agent tool.
    /// </summary>
    /// <param name="repoPath">The repo folder.</param>
    /// <param name="settings">The settings the card reads.</param>
    /// <param name="backgroundWork">The runner of the card's background work, or <see langword="null"/> for the
    ///     thread pool.</param>
    /// <param name="gitTimeouts">The git time limits, or <see langword="null"/> for the defaults.</param>
    /// <returns>The card.</returns>
    private static RepoCardViewModel CreateCard(
        string repoPath,
        AppSettings settings,
        IBackgroundWorkRunner? backgroundWork = null,
        GitClientTimeouts? gitTimeouts = null) =>
        new(
            new RecentRepo { Path = repoPath },
            () => settings,
            new PackageVersionCache(),
            processStarter: new FakeAgentToolProcessStarter(),
            shellDetector: FakeAgentToolProcessStarter.CreateShellDetector(),
            backgroundWork: backgroundWork,
            gitTimeouts: gitTimeouts);

    /// <summary>
    ///     Gets the path of a file in a fresh temporary folder, deleted when the test ends.
    /// </summary>
    /// <param name="name">The file's name.</param>
    /// <returns>The path; the file does not exist yet.</returns>
    private string TempFile(string name) => Path.Combine(CreateTempDirectory(), name);

    /// <summary>
    ///     Reads the arguments of the git calls a stub logged so far.
    /// </summary>
    /// <param name="argumentLog">The stub's log file.</param>
    /// <returns>One trimmed line per call, oldest first; empty when nothing was logged or the file is
    ///     being written right now.</returns>
    private static string[] ReadLog(string argumentLog)
    {
        try
        {
            return File.Exists(argumentLog) ? File.ReadAllLines(argumentLog).Select(line => line.Trim()).ToArray() : [];
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>
    ///     Waits until a condition holds, failing the test when it does not within thirty seconds.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met in time.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    ///     Creates a unique temporary directory deleted when the test ends.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_switch_card_test_" + Guid.NewGuid());
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <summary>
    ///     Makes the fixture's remote hold <c>main</c>, whose pin file names version 1.0.0, and
    ///     <c>feature</c>, whose pin file names 2.0.0, and clones it (on <c>main</c>).
    /// </summary>
    /// <param name="fixture">The git fixture whose working repository plays the origin.</param>
    /// <returns>The path of the clone.</returns>
    private string CloneWithFeatureBranch(GitRepositoryFixture fixture)
    {
        fixture.Commit(new Dictionary<string, string> { [".agentcontrol.json"] = PinFileText("1.0.0") }, "Pin 1.0.0");
        fixture.Git(fixture.WorkPath, "switch", "-q", "-c", "feature");
        fixture.Commit(new Dictionary<string, string> { [".agentcontrol.json"] = PinFileText("2.0.0") }, "Pin 2.0.0");
        fixture.Git(fixture.WorkPath, "switch", "-q", "main");
        fixture.Git(fixture.WorkPath, "push", "-q", fixture.RemotePath, "main", "feature");
        fixture.Git(fixture.RemotePath, "symbolic-ref", "HEAD", "refs/heads/main");

        var clonePath = Path.Combine(fixture.Root, "clone");
        fixture.Git(fixture.Root, "clone", "-q", "-b", "main", fixture.RemotePath, clonePath);
        return clonePath;
    }

    /// <summary>
    ///     Gets the text of a <c>.agentcontrol.json</c> pin file that pins <c>contoso-agents</c> to a version.
    /// </summary>
    /// <param name="version">The pinned version.</param>
    /// <returns>The file's text.</returns>
    private string PinFileText(string version)
    {
        var scratch = CreateTempDirectory();
        RepoPinStore.Save(scratch, new RepoPin { PackageName = "contoso-agents", Version = version });
        return File.ReadAllText(Path.Combine(scratch, ".agentcontrol.json"));
    }

    /// <summary>
    ///     A logger factory that hands every category the same logger, so a test can capture what a
    ///     card created while it is installed as <see cref="AppLogging.Factory"/> logs.
    /// </summary>
    private sealed class SingleLoggerFactory : ILoggerFactory
    {
        /// <summary>
        ///     The logger every category receives.
        /// </summary>
        private readonly ILogger _logger;

        /// <summary>
        ///     Initializes the factory.
        /// </summary>
        /// <param name="logger">The logger every category receives.</param>
        public SingleLoggerFactory(ILogger logger) => _logger = logger;

        /// <inheritdoc />
        public void AddProvider(ILoggerProvider provider)
        {
            // Providers are not used by this factory
        }

        /// <inheritdoc />
        public ILogger CreateLogger(string categoryName) => _logger;

        /// <inheritdoc />
        public void Dispose()
        {
            // Nothing to release
        }
    }

    /// <summary>
    ///     A background work runner that lets everything through until it is armed; then it holds the
    ///     first piece of work (the switch's git job) before it runs, lets the second (a background read)
    ///     run at once but holds its answer, and lets everything after that through.
    /// </summary>
    /// <remarks>
    ///     Lets a test arrange, with no timing assumption, a read that read the repo before a switch was
    ///     made and whose answer lands only after the switch's own refresh was applied.
    /// </remarks>
    private sealed class StaleReadRunner : IBackgroundWorkRunner
    {
        /// <summary>
        ///     Completes when the first armed piece of work reached the runner.
        /// </summary>
        private readonly TaskCompletionSource _switchJobHeld = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     Opens the first armed piece of work.
        /// </summary>
        private readonly TaskCompletionSource _switchJobGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     Completes when the second armed piece of work has run, before its answer is handed back.
        /// </summary>
        private readonly TaskCompletionSource _staleReadExecuted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     Opens the answer of the second armed piece of work.
        /// </summary>
        private readonly TaskCompletionSource _staleAnswerGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     How many pieces of work arrived since <see cref="Arm"/>.
        /// </summary>
        private int _armedCalls;

        /// <summary>
        ///     Whether <see cref="Arm"/> was called.
        /// </summary>
        private bool _armed;

        /// <summary>
        ///     Gets a task that completes when the first armed piece of work is held.
        /// </summary>
        public Task SwitchJobHeld => _switchJobHeld.Task;

        /// <summary>
        ///     Gets a task that completes when the second armed piece of work has run.
        /// </summary>
        public Task StaleReadExecuted => _staleReadExecuted.Task;

        /// <summary>
        ///     Starts holding work: the next two pieces are the held ones.
        /// </summary>
        public void Arm() => Volatile.Write(ref _armed, true);

        /// <summary>
        ///     Lets the first armed piece of work run.
        /// </summary>
        public void ReleaseSwitchJob() => _switchJobGate.TrySetResult();

        /// <summary>
        ///     Hands back the answer of the second armed piece of work.
        /// </summary>
        public void ReleaseStaleAnswer() => _staleAnswerGate.TrySetResult();

        /// <inheritdoc />
        public async Task<T> RunAsync<T>(Func<T> work, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(work);
            var number = Volatile.Read(ref _armed) ? Interlocked.Increment(ref _armedCalls) : 0;
            switch (number)
            {
                case 1:
                    _switchJobHeld.TrySetResult();
                    await _switchJobGate.Task.ConfigureAwait(false);
                    return await Task.Run(work, CancellationToken.None).ConfigureAwait(false);
                case 2:
                    var answer = await Task.Run(work, CancellationToken.None).ConfigureAwait(false);
                    _staleReadExecuted.TrySetResult();
                    await _staleAnswerGate.Task.ConfigureAwait(false);
                    return answer;
                default:
                    return await Task.Run(work, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
