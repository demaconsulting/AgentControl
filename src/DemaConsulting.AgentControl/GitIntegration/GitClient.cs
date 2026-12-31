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

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.PackageCredentials;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.GitIntegration;

/// <summary>
///     How long a <see cref="GitClient"/> lets a git command run before it stops it.
/// </summary>
/// <param name="LocalCommand">The limit for every command that only reads or changes the local
///     repository (status, branch, <c>HEAD</c>, the committed-files listing, stopping the tracking of agent folders). Must be
///     positive.</param>
/// <param name="Pull">The limit for <c>git pull</c>, which talks to a remote and may wait for the
///     credential helper's own sign-in window. Must be positive.</param>
/// <param name="Stop">How long to wait for a stopped command to end. Must be positive.</param>
/// <remarks>
///     A git command against a local working tree normally answers in well under a second, but one on
///     a network share or a huge tree, or a git that is stuck (a lock held by a crashed process, a
///     credential helper waiting for input nobody sees), may never answer. Without a limit such a
///     command holds its caller - and the worker slot it runs in - forever. <see cref="SwitchBranch"/>
///     and <see cref="CloneRepository"/> are init-only properties with defaults (rather than positional
///     parameters) so that the three-argument form callers and tests already use keeps compiling.
/// </remarks>
internal sealed record GitClientTimeouts(TimeSpan LocalCommand, TimeSpan Pull, TimeSpan Stop)
{
    /// <summary>
    ///     Gets the limits the application uses: a minute for a local command (enough for a cold
    ///     <c>git status</c> of a large tree on a network share), ten minutes for a pull (network work
    ///     that may include signing in), and ten seconds for a stopped command to end. A branch switch
    ///     defaults to ten minutes and a clone to an hour.
    /// </summary>
    public static GitClientTimeouts Default { get; } =
        new(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(10));

    /// <summary>
    ///     Gets the limit for <c>git switch</c>, which rewrites the working tree: checking out a large
    ///     tree can take far longer than the local-command limit. Must be positive; defaults to ten
    ///     minutes.
    /// </summary>
    public TimeSpan SwitchBranch { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    ///     Gets the limit for <c>git clone</c>, which downloads a whole repository and may wait for
    ///     the credential helper's own sign-in window. Cancel is the normal way out of a slow clone, so
    ///     the limit is only a backstop. Must be positive; defaults to sixty minutes.
    /// </summary>
    public TimeSpan CloneRepository { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>
    ///     Gets the limit for <c>git clean</c> and its dry run, which walk and delete a whole working
    ///     tree: a huge ignored folder (<c>node_modules</c>, <c>bin</c>/<c>obj</c>) takes far longer
    ///     than the local-command limit. Must be positive; defaults to ten minutes.
    /// </summary>
    public TimeSpan Clean { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
///     What <see cref="GitClient.PreviewClean"/> found: what <c>git clean</c> would remove.
/// </summary>
/// <param name="ExitCode">The exit code of the dry run; 0 when it worked.</param>
/// <param name="Entries">The files and folders (a folder ends with <c>/</c>) that <c>git clean -fdx</c>
///     would remove, relative to the repository root with <c>/</c> separators, in git's order.</param>
/// <param name="SkippedRepositories">The nested repositories (folders that have their own <c>.git</c>)
///     that the clean leaves alone, relative to the repository root.</param>
/// <param name="StandardError">Git's error text, redacted; empty when the dry run worked.</param>
internal sealed record GitCleanPreview(
    int ExitCode,
    IReadOnlyList<string> Entries,
    IReadOnlyList<string> SkippedRepositories,
    string StandardError)
{
    /// <summary>
    ///     Gets a value indicating whether the dry run worked (exit code 0).
    /// </summary>
    public bool Succeeded => ExitCode == 0;
}

/// <summary>
///     How a fast-forward-only pull ended; see <see cref="GitClient.PullFastForwardOnly"/>.
/// </summary>
internal enum GitPullOutcomeKind
{
    /// <summary>
    ///     The branch was behind its upstream and was fast-forwarded.
    /// </summary>
    Pulled,

    /// <summary>
    ///     The branch has nothing to take from its upstream (it may have local commits the upstream lacks).
    /// </summary>
    UpToDate,

    /// <summary>
    ///     Skipped: the working tree has uncommitted changes (including untracked files).
    /// </summary>
    SkippedUncommittedChanges,

    /// <summary>
    ///     Skipped: the current branch has no upstream branch.
    /// </summary>
    SkippedNoUpstream,

    /// <summary>
    ///     Skipped: <c>HEAD</c> is detached, so there is no current branch to pull.
    /// </summary>
    SkippedDetachedHead,

    /// <summary>
    ///     Skipped: local and upstream history have diverged, so a pull would need a merge or a rebase.
    /// </summary>
    SkippedNotFastForward,

    /// <summary>
    ///     A git command failed (for example the fetch could not reach the remote); nothing was merged.
    /// </summary>
    Failed
}

/// <summary>
///     The result of <see cref="GitClient.PullFastForwardOnly"/>.
/// </summary>
/// <param name="Kind">How the pull ended.</param>
/// <param name="Message">A short sentence for the user: the reason for a skip, git's redacted error
///     for a failure, otherwise what was done.</param>
internal sealed record GitPullOutcome(GitPullOutcomeKind Kind, string Message);

/// <summary>
///     A branch of a remote that the local repository already knows (a remote-tracking ref).
/// </summary>
/// <param name="Remote">The remote's name, for example <c>origin</c>.</param>
/// <param name="Name">The branch's name on the remote, for example <c>feature/x</c>.</param>
/// <param name="FullName">The name git uses for the remote-tracking ref, <c>&lt;remote&gt;/&lt;name&gt;</c>,
///     for example <c>origin/feature/x</c>.</param>
internal sealed record GitRemoteBranch(string Remote, string Name, string FullName);

/// <summary>
///     The branches of a repository as <see cref="GitClient.GetBranches"/> reports them.
/// </summary>
/// <param name="CurrentBranch">The checked-out local branch, or <see langword="null"/> when
///     <c>HEAD</c> is detached.</param>
/// <param name="DetachedAt">The short commit id <c>HEAD</c> points at while it is detached;
///     <see langword="null"/> when a branch is checked out (or when no commit can be named).</param>
/// <param name="Local">The local branch names, sorted.</param>
/// <param name="Remote">The remote-tracking branches that have no local branch of the same name
///     (the local one is the one to switch to), sorted; <c>&lt;remote&gt;/HEAD</c> is never listed.</param>
internal sealed record GitBranchList(
    string? CurrentBranch,
    string? DetachedAt,
    IReadOnlyList<string> Local,
    IReadOnlyList<GitRemoteBranch> Remote);

/// <summary>
///     Thrown by <see cref="GitClient.Clone"/> when the clone was canceled and the partial clone's
///     working folder could not be removed; <see cref="Exception.Message"/> says what remains.
/// </summary>
/// <remarks>
///     Derives from <see cref="OperationCanceledException"/>, so a caller that treats every cancel the
///     same still works; a caller that tells the user what is left on disk catches this type first. A
///     cancel that removed its folder is a plain <see cref="OperationCanceledException"/>.
/// </remarks>
internal sealed class GitCloneCanceledException : OperationCanceledException
{
    /// <summary>
    ///     Initializes the exception.
    /// </summary>
    /// <param name="message">The sentence naming the folder that could not be removed.</param>
    /// <param name="innerException">The cancellation that ended the clone.</param>
    /// <param name="cancellationToken">The token whose signal canceled the clone.</param>
    public GitCloneCanceledException(string message, Exception innerException, CancellationToken cancellationToken)
        : base(message, innerException, cancellationToken)
    {
    }
}

/// <summary>
///     Thrown by <see cref="GitClient"/> when a git command did not finish within its time limit and
///     was stopped.
/// </summary>
/// <remarks>
///     Derives from <see cref="InvalidOperationException"/>, the type every <see cref="GitClient"/>
///     method already throws when git cannot answer, so existing callers keep treating it as "git could
///     not tell"; a caller that wants to tell the user that git hung catches this type first.
/// </remarks>
internal sealed class GitCommandTimeoutException : InvalidOperationException
{
    /// <summary>
    ///     Initializes the exception with a default message and no time limit.
    /// </summary>
    public GitCommandTimeoutException()
        : base("A git command did not finish within its time limit and was stopped.")
    {
    }

    /// <summary>
    ///     Initializes the exception with a message and no time limit.
    /// </summary>
    /// <param name="message">What timed out.</param>
    public GitCommandTimeoutException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Initializes the exception with a message, no time limit and the exception that caused it.
    /// </summary>
    /// <param name="message">What timed out.</param>
    /// <param name="innerException">The cause.</param>
    public GitCommandTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    ///     Initializes the exception with a message and the limit that was exceeded.
    /// </summary>
    /// <param name="message">What timed out.</param>
    /// <param name="timeout">The time limit the command exceeded.</param>
    public GitCommandTimeoutException(string message, TimeSpan timeout)
        : base(message)
    {
        Timeout = timeout;
    }

    /// <summary>
    ///     Gets the time limit the command exceeded, or <see cref="TimeSpan.Zero"/> when not known.
    /// </summary>
    public TimeSpan Timeout { get; }
}

/// <summary>
///     Result of running a single git subcommand: exit code plus captured stdout/stderr.
/// </summary>
/// <param name="ExitCode">The process exit code; <c>0</c> conventionally means success.</param>
/// <param name="StandardOutput">Captured standard output.</param>
/// <param name="StandardError">Captured standard error.</param>
internal sealed record GitCommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    /// <summary>
    ///     Gets a value indicating whether the command completed successfully (exit code 0).
    /// </summary>
    public bool Succeeded => ExitCode == 0;
}

/// <summary>
///     Shells out to a git executable to check working-tree cleanliness and perform a pull.
/// </summary>
/// <remarks>
///     Per architecture.md, git status gates whether AgentControl offers a "pull" action (a
///     dirty working tree is not pulled automatically), and the git executable path is
///     user-configurable rather than hardcoded, defaulting to <c>"git"</c> so normal <c>PATH</c>
///     resolution applies. The executable path is a constructor parameter specifically so tests
///     can substitute a stub script/executable instead of depending on a real git installation.
///     Not thread-safe for concurrent calls against the same repository path (concurrent git
///     invocations against one working tree are inherently unsafe regardless of this wrapper).
///     Every command runs under a time limit (see <see cref="GitClientTimeouts"/>): a command that
///     does not finish in time is stopped together with every process it started and reported as a
///     <see cref="GitCommandTimeoutException"/>; a canceled command is stopped the same way. Every
///     method blocks its calling thread until git answers, so it must be called off the UI thread; a
///     call on a thread guarded by <see cref="BlockingCallGuard"/> is refused before git starts.
/// </remarks>
internal sealed partial class GitClient
{
    /// <summary>
    ///     How a no-replace rename of a folder ended when it did not throw.
    /// </summary>
    internal enum NoReplaceMoveOutcome
    {
        /// <summary>The folder now has its new name.</summary>
        Moved,

        /// <summary>Something already exists at the new name; nothing was changed.</summary>
        DestinationExists,

        /// <summary>
        ///     The platform or file system cannot rename without possibly replacing; nothing was
        ///     changed.
        /// </summary>
        Unsupported
    }

    /// <summary>
    ///     Wall-clock duration threshold above which <see cref="RunGit"/> logs a warning that the
    ///     git process took unexpectedly long to exit, to help distinguish a hung process from a
    ///     fast failure when investigating the intermittent exit-code -1 flakiness described in
    ///     <c>.agent-logs/implementation-agentcontrol-v1-final-3e91c7.md</c>.
    /// </summary>
    private static readonly TimeSpan SlowExitWarningThreshold = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Git's output is read as UTF-8 without a byte-order mark: branch names and messages can hold
    ///     any character, and git writes them as UTF-8 whatever the console code page is.
    /// </summary>
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    ///     The characters an IPv6 literal in brackets may hold (hex digits, the colons, the dots of an
    ///     embedded IPv4 address and the <c>%</c> of a zone); see <see cref="ContainsHelperSeparator"/>.
    /// </summary>
    private static readonly System.Buffers.SearchValues<char> Ipv6LiteralCharacters =
        System.Buffers.SearchValues.Create("0123456789abcdefABCDEF:.%");

    /// <summary>
    ///     The environment variable that limits how far up git looks for a repository; removed by
    ///     <see cref="ApplyBaseEnvironment"/>.
    /// </summary>
    private const string CeilingDirectoriesVariable = "GIT_CEILING_DIRECTORIES";

    /// <summary>
    ///     The transports a clone may use (<c>GIT_ALLOW_PROTOCOL</c>): local paths and <c>file</c>,
    ///     <c>git</c>, <c>http</c>, <c>https</c> and <c>ssh</c>. Nothing else, so a submodule or a
    ///     redirect can never make git run a remote helper.
    /// </summary>
    private const string AllowedCloneProtocols = "file:git:http:https:ssh";

    /// <summary>
    ///     The name prefix of the hidden folder a clone is made in, next to its destination.
    /// </summary>
    private const string CloneWorkFolderPrefix = ".agentcontrol-clone-";

    /// <summary>
    ///     The git subcommand that resolves revisions and branch names to what they name.
    /// </summary>
    private const string RevParseCommand = "rev-parse";

    /// <summary>
    ///     How many names <see cref="CreateCloneWorkFolder"/> tries before it gives up; a try fails only
    ///     when something already exists under the name it picked.
    /// </summary>
    private const int CloneWorkFolderAttempts = 5;

    /// <summary>The Windows error "the file exists" (<c>ERROR_FILE_EXISTS</c>).</summary>
    private const int ErrorFileExists = 80;

    /// <summary>The Windows error "cannot create a file when that file already exists"
    ///     (<c>ERROR_ALREADY_EXISTS</c>), which <c>CreateDirectoryW</c> and <c>MoveFileExW</c> report for
    ///     an existing name.</summary>
    private const int ErrorAlreadyExists = 183;

    /// <summary>The Unix error "file exists" (<c>EEXIST</c>; the same number on Linux and macOS).</summary>
    private const int PosixFileExists = 17;

    /// <summary>The Unix error "invalid argument" (<c>EINVAL</c>), which an old kernel or a file system
    ///     gives for a rename flag it does not know.</summary>
    private const int PosixInvalidArgument = 22;

    /// <summary>The Linux error "function not implemented" (<c>ENOSYS</c>): a kernel without
    ///     <c>renameat2</c>.</summary>
    private const int LinuxFunctionNotImplemented = 38;

    /// <summary>The Linux error "directory not empty" (<c>ENOTEMPTY</c>).</summary>
    private const int LinuxDirectoryNotEmpty = 39;

    /// <summary>The Linux error "operation not supported" (<c>EOPNOTSUPP</c>, also <c>ENOTSUP</c>): a
    ///     file system that does not support <c>RENAME_NOREPLACE</c>.</summary>
    private const int LinuxOperationNotSupported = 95;

    /// <summary>The macOS error "operation not supported" (<c>ENOTSUP</c>): a volume that does not
    ///     support <c>RENAME_EXCL</c>.</summary>
    private const int MacOperationNotSupported = 45;

    /// <summary>The macOS error "directory not empty" (<c>ENOTEMPTY</c>).</summary>
    private const int MacDirectoryNotEmpty = 66;

    /// <summary>The Linux directory descriptor that means "relative to the current directory"
    ///     (<c>AT_FDCWD</c>); the paths passed are absolute, so it is never consulted.</summary>
    private const int LinuxCurrentDirectory = -100;

    /// <summary>The Linux <c>renameat2</c> flag that makes the rename fail with <c>EEXIST</c> instead of
    ///     replacing an existing destination (<c>RENAME_NOREPLACE</c>, <c>1 &lt;&lt; 0</c>).</summary>
    private const uint LinuxRenameNoReplace = 1;

    /// <summary>The macOS <c>renamex_np</c> flag that makes the rename fail with <c>EEXIST</c> instead of
    ///     replacing an existing destination (<c>RENAME_EXCL</c>, <c>0x00000004</c> in
    ///     <c>sys/stdio.h</c>).</summary>
    private const uint MacRenameExclusive = 4;

    /// <summary>The permissions <c>mkdir</c> is asked for: <c>0777</c>, narrowed by the user's umask
    ///     like every folder the platform creates by default.</summary>
    private const uint PosixFolderMode = 511;

    /// <summary>
    ///     Gets the source of the unique part of a clone's working folder name, which
    ///     <see cref="CreateCloneWorkFolder"/> asks for once per attempt. Exists so tests can make a name
    ///     collide; the application uses a new GUID each time.
    /// </summary>
    internal Func<string> CloneWorkFolderNameSource { get; init; } = static () => Guid.NewGuid().ToString("N");

    /// <summary>
    ///     Gets the operation that renames a finished clone's working folder to the destination without
    ///     ever replacing anything there. Exists so tests can simulate a platform that has no such
    ///     operation; the application uses the operating system's own (see
    ///     <see cref="MoveFolderWithoutReplacing"/>).
    /// </summary>
    internal Func<string, string, NoReplaceMoveOutcome> NoReplaceMove { get; init; } = MoveFolderWithoutReplacing;

    /// <summary>
    ///     Gets the operation that deletes a clone's working folder once (see
    ///     <see cref="RemoveCloneWorkFolder"/>, which retries it). Exists so tests can make the removal
    ///     fail on every platform; the application uses <see cref="DeleteCloneWorkFolder"/>.
    /// </summary>
    internal Action<string> DeleteCloneFolder { get; init; } = DeleteCloneWorkFolder;


    /// <summary>
    ///     Path (or bare command name, resolved via <c>PATH</c>) to the git executable this
    ///     client invokes.
    /// </summary>
    private readonly string _gitExecutablePath;

    /// <summary>
    ///     Logger used to record process-launch diagnostics (arguments, exit code, timing,
    ///     stderr, and native error codes) for <see cref="RunGit"/>.
    /// </summary>
    private readonly ILogger<GitClient> _logger;

    /// <summary>
    ///     The time limits of the commands this client runs; see the constructor.
    /// </summary>
    private readonly GitClientTimeouts _timeouts;

    /// <summary>
    ///     Environment variables applied to every git process this client starts (a
    ///     <see langword="null"/> value removes the variable), or <see langword="null"/> for none; see
    ///     the constructor.
    /// </summary>
    private readonly IReadOnlyDictionary<string, string?>? _extraEnvironment;

    /// <summary>
    ///     Initializes a new <see cref="GitClient"/>.
    /// </summary>
    /// <param name="gitExecutablePath">
    ///     Path or command name of the git executable to invoke. Defaults to <c>"git"</c>, which
    ///     resolves via the process <c>PATH</c>. Tests may substitute a stub script/executable
    ///     here to avoid depending on a real git installation or repository.
    /// </param>
    /// <param name="logger">
    ///     Logger for process-launch diagnostics, or <see langword="null"/> to fall back to
    ///     <see cref="AppLogging.Factory"/>. Accepting the portable
    ///     <see cref="ILogger{TCategoryName}"/> abstraction (rather than a concrete Serilog type)
    ///     keeps this class decoupled from the logging backend and testable in isolation, per
    ///     coding-principles.md's "Dependency Injection" guidance. Existing call sites that do not
    ///     pass a logger are unaffected.
    /// </param>
    /// <param name="timeouts">The time limits of the commands, or <see langword="null"/> for
    ///     <see cref="GitClientTimeouts.Default"/>. Supplied so tests can use a short limit against a
    ///     stub that hangs.</param>
    /// <param name="extraEnvironment">Environment variables to apply to every git process (a
    ///     <see langword="null"/> value removes the variable), or <see langword="null"/> for none.
    ///     Exists so tests that run a real git can replace the user's global configuration (a
    ///     credential helper, <c>insteadOf</c> rewrites) with an empty one; the application passes
    ///     none.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="gitExecutablePath"/> is
    ///     null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a limit in
    ///     <paramref name="timeouts"/> is zero or negative.</exception>
    public GitClient(
        string gitExecutablePath = "git",
        ILogger<GitClient>? logger = null,
        GitClientTimeouts? timeouts = null,
        IReadOnlyDictionary<string, string?>? extraEnvironment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gitExecutablePath);
        _timeouts = timeouts ?? GitClientTimeouts.Default;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeouts.LocalCommand, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeouts.Pull, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeouts.Stop, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeouts.SwitchBranch, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeouts.CloneRepository, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_timeouts.Clean, TimeSpan.Zero);
        _gitExecutablePath = gitExecutablePath;
        _extraEnvironment = extraEnvironment;
        _logger = logger ?? AppLogging.Factory.CreateLogger<GitClient>();
    }

    /// <summary>
    ///     Determines whether a repository's working tree is clean (no uncommitted changes) by
    ///     running <c>git status --porcelain</c>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>
    ///     <see langword="true"/> if <c>git status --porcelain</c> produced no output (clean
    ///     working tree); otherwise <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started, or when <c>git status</c> exits with a non-zero code (e.g. the path is not a
    ///     git repository).</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not answer within the local
    ///     command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public bool IsWorkingTreeClean(string repositoryPath, CancellationToken cancellationToken = default)
    {
        var result = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, "status", "--porcelain");
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git status' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }

        return string.IsNullOrWhiteSpace(result.StandardOutput);
    }

    /// <summary>
    ///     Performs a <c>git pull</c> in the given repository.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The command result; callers should check <see cref="GitCommandResult.Succeeded"/>
    ///     rather than assuming success, since a failed pull (e.g. merge conflict) is a normal
    ///     outcome the caller must surface to the user rather than an exceptional one.</returns>
    /// <remarks>
    ///     Runs under the pull limit (<see cref="GitClientTimeouts.Pull"/>), not the local-command
    ///     limit: a pull talks to a remote and may wait for the user to sign in.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the pull did not finish within the
    ///     pull limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitCommandResult Pull(string repositoryPath, CancellationToken cancellationToken = default)
    {
        return RunGit(repositoryPath, _timeouts.Pull, cancellationToken, "pull");
    }

    /// <summary>
    ///     Lists what <c>git clean -fdx</c> would remove from a repository, without removing anything
    ///     (<c>git clean -n -d -x</c>).
    /// </summary>
    /// <param name="repositoryPath">Absolute path of the repository's root folder.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The listing. A dry run git refuses is a normal outcome, reported as a result that has
    ///     not <see cref="GitCleanPreview.Succeeded"/> with git's redacted explanation.</returns>
    /// <remarks>
    ///     Never passes <c>-f</c> twice, so a nested repository is listed as skipped, not as removed. Git's
    ///     message texts are translated, so the command runs with <c>LC_ALL=C</c> to make the
    ///     <c>Would remove</c> and <c>Would skip repository</c> prefixes stable. Runs under the clean
    ///     limit (<see cref="GitClientTimeouts.Clean"/>).
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is blank or
    ///     is not the root folder of a repository (see <see cref="IsRepositoryRoot"/>); git was not
    ///     started.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not finish within the clean
    ///     limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitCleanPreview PreviewClean(string repositoryPath, CancellationToken cancellationToken = default)
    {
        RequireRepositoryRoot(repositoryPath);

        var result = RunGitCore(
            repositoryPath, _timeouts.Clean, StableMessagesEnvironment, ["clean", "-n", "-d", "-x"], cancellationToken);
        var entries = new List<string>();
        var skipped = new List<string>();
        foreach (var line in result.StandardOutput.Split('\n').Select(rawLine => rawLine.TrimEnd('\r')))
        {
            if (line.StartsWith(WouldRemovePrefix, StringComparison.Ordinal))
            {
                entries.Add(line[WouldRemovePrefix.Length..]);
            }
            else if (line.StartsWith(WouldSkipRepositoryPrefix, StringComparison.Ordinal))
            {
                skipped.Add(line[WouldSkipRepositoryPrefix.Length..]);
            }
        }

        return new GitCleanPreview(result.ExitCode, entries, skipped, SecretRedactor.Redact(result.StandardError));
    }

    /// <summary>
    ///     Removes the untracked and git-ignored files and folders of a repository
    ///     (<c>git clean -f -d -x</c>). This cannot be undone.
    /// </summary>
    /// <param name="repositoryPath">Absolute path of the repository's root folder.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The command result with both streams redacted. A clean git refuses or cannot finish
    ///     (a file another process holds open) is a normal outcome, reported as a result that has not
    ///     <see cref="GitCommandResult.Succeeded"/> with git's explanation.</returns>
    /// <remarks>
    ///     Tracked files and their changes are never touched (git semantics). <c>-f</c> is passed once
    ///     and never twice, so nested repositories are left alone; no pathspec is passed, and the call
    ///     is refused unless <paramref name="repositoryPath"/> is a repository root, because git would
    ///     otherwise clean relative to the folder it runs in. Runs under the clean limit
    ///     (<see cref="GitClientTimeouts.Clean"/>).
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is blank or
    ///     is not the root folder of a repository (see <see cref="IsRepositoryRoot"/>); git was not
    ///     started.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not finish within the clean
    ///     limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitCommandResult Clean(string repositoryPath, CancellationToken cancellationToken = default)
    {
        RequireRepositoryRoot(repositoryPath);

        var result = RunGit(repositoryPath, _timeouts.Clean, cancellationToken, "clean", "-f", "-d", "-x");
        return result with
        {
            StandardOutput = SecretRedactor.Redact(result.StandardOutput),
            StandardError = SecretRedactor.Redact(result.StandardError)
        };
    }

    /// <summary>
    ///     Updates what a repository knows of the branches of all its remotes
    ///     (<c>git fetch --all --no-prune</c>), so that a branch pushed to a remote since the last fetch is listed by
    ///     <see cref="GetBranches"/>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled; the normal way
    ///     out of a fetch from a slow or unreachable remote.</param>
    /// <returns>The command result with both streams redacted. A fetch git refuses or cannot finish (a
    ///     remote that cannot be reached, a sign-in that is needed) is a normal outcome, reported as a
    ///     result that has not <see cref="GitCommandResult.Succeeded"/> with git's explanation.</returns>
    /// <remarks>
    ///     <para>
    ///     Exists for the group "Switch branch" dialog's "Fetch first" option: the dialog lists what each
    ///     repository already knows, and a fetch is the only way to learn about branches pushed since.
    ///     <c>--all</c> fetches every remote (except one configured with <c>remote.&lt;name&gt;.skipFetchAll</c>),
    ///     because the dialog merges the branches of every remote. With the default fetch configuration only
    ///     remote-tracking refs (and tags) change: the working tree, the index and every local branch, the
    ///     current one included, are left exactly as they were. <c>--no-prune</c> overrides the user's
    ///     <c>fetch.prune</c> and <c>remote.&lt;name&gt;.prune</c> settings, and with pruning off
    ///     <c>fetch.pruneTags</c> has no effect either, so no remote-tracking branch and no tag is deleted;
    ///     <c>--force</c> is not passed.
    ///     </para>
    ///     <para>
    ///     Runs under the pull limit (<see cref="GitClientTimeouts.Pull"/>), because a fetch talks to the
    ///     remotes and may wait for the credential helper's own sign-in window, and under the same
    ///     environment policy as every command (no terminal prompt). A fetch that is canceled or times out
    ///     is killed; git may then leave a <c>.lock</c> file under <c>.git</c> that a later fetch reports.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the fetch did not finish within the
    ///     pull limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitCommandResult Fetch(string repositoryPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        // --no-prune: the user's fetch.prune / remote.<name>.prune (and so fetch.pruneTags) must never delete
        // what the repository knows. Git's output can name a remote URL with credentials in it, so neither
        // stream leaves unredacted
        var result = RunGit(repositoryPath, _timeouts.Pull, cancellationToken, "fetch", "--all", "--no-prune");
        return result with
        {
            StandardOutput = SecretRedactor.Redact(result.StandardOutput),
            StandardError = SecretRedactor.Redact(result.StandardError)
        };
    }

    /// <summary>
    ///     Fast-forwards the current branch of a repository to its upstream when that is safe, and says
    ///     why when it is not.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>How it ended; see <see cref="GitPullOutcomeKind"/>. Every outcome, including a failed
    ///     fetch, is a normal result.</returns>
    /// <remarks>
    ///     <para>
    ///     Locale independent: no git message is parsed. In this order: <c>status --porcelain</c>
    ///     non-empty is skipped (uncommitted changes, the card's own pull gate); <c>symbolic-ref -q
    ///     HEAD</c> failing with exit code 1 is a detached <c>HEAD</c>; no
    ///     <c>@{upstream}</c> is skipped; <c>fetch</c> failing is a failure; then <c>rev-list
    ///     --left-right --count HEAD...@{upstream}</c> decides: nothing behind is up to date (also when
    ///     only ahead), ahead and behind is not a fast-forward, otherwise <c>merge --ff-only
    ///     @{upstream}</c> moves the branch (no second network round trip).
    ///     </para>
    ///     <para>
    ///     Never merges, rebases or changes anything but a fast-forward. The fetch runs under the pull
    ///     limit (<see cref="GitClientTimeouts.Pull"/>), the other commands under the local-command
    ///     limit. <see cref="Pull"/> (the card's plain <c>git pull</c>) is unchanged. A repository that is
    ///     skipped keeps its working tree, index and current branch unchanged; when the skip is for a
    ///     history that is not a fast-forward, the fetch has already run, so its remote-tracking branches
    ///     may have been updated.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when a git command did not finish within
    ///     its limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitPullOutcome PullFastForwardOnly(string repositoryPath, CancellationToken cancellationToken = default)
    {
        var status = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, "status", "--porcelain");
        if (!status.Succeeded)
        {
            return FailedOutcome("git status", status);
        }

        if (!string.IsNullOrWhiteSpace(status.StandardOutput))
        {
            return new GitPullOutcome(GitPullOutcomeKind.SkippedUncommittedChanges, "Uncommitted changes.");
        }

        // Exit code 1 means HEAD is not a symbolic ref (detached); anything else non-zero is a failure
        var head = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, "symbolic-ref", "-q", "HEAD");
        if (head.ExitCode == 1)
        {
            return new GitPullOutcome(GitPullOutcomeKind.SkippedDetachedHead, "Detached HEAD.");
        }

        if (!head.Succeeded)
        {
            return FailedOutcome("git symbolic-ref", head);
        }

        var upstream = RunGit(
            repositoryPath, _timeouts.LocalCommand, cancellationToken,
            RevParseCommand, "--abbrev-ref", "--symbolic-full-name", "@{upstream}");
        if (!upstream.Succeeded)
        {
            return new GitPullOutcome(GitPullOutcomeKind.SkippedNoUpstream, "No upstream branch.");
        }

        var fetch = RunGit(repositoryPath, _timeouts.Pull, cancellationToken, "fetch");
        if (!fetch.Succeeded)
        {
            return FailedOutcome("git fetch", fetch);
        }

        var counts = RunGit(
            repositoryPath, _timeouts.LocalCommand, cancellationToken,
            "rev-list", "--left-right", "--count", "HEAD...@{upstream}");
        if (!counts.Succeeded || !TryParseAheadBehind(counts.StandardOutput, out var ahead, out var behind))
        {
            return FailedOutcome("git rev-list", counts);
        }

        if (behind == 0)
        {
            return new GitPullOutcome(GitPullOutcomeKind.UpToDate, "Already up to date.");
        }

        if (ahead > 0)
        {
            return new GitPullOutcome(
                GitPullOutcomeKind.SkippedNotFastForward,
                "Not a fast-forward: local and remote commits differ.");
        }

        var merge = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, "merge", "--ff-only", "@{upstream}");
        if (!merge.Succeeded)
        {
            return FailedOutcome("git merge", merge);
        }

        var noun = behind == 1 ? "commit" : "commits";
        return new GitPullOutcome(GitPullOutcomeKind.Pulled, $"Pulled {behind} {noun}.");
    }

    /// <summary>
    ///     The prefix git prints before each entry a dry-run clean would remove (with
    ///     <c>LC_ALL=C</c>).
    /// </summary>
    private const string WouldRemovePrefix = "Would remove ";

    /// <summary>
    ///     The prefix git prints before each nested repository a dry-run clean would leave alone.
    /// </summary>
    private const string WouldSkipRepositoryPrefix = "Would skip repository ";

    /// <summary>
    ///     Environment for a command whose output is parsed: untranslated messages.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string?> StableMessagesEnvironment =
        new Dictionary<string, string?> { ["LC_ALL"] = "C" };

    /// <summary>
    ///     Refuses a path that is not the root folder of a repository.
    /// </summary>
    /// <param name="repositoryPath">The path to check.</param>
    /// <exception cref="ArgumentException">Thrown when the path is blank or has no <c>.git</c> of its
    ///     own: git would otherwise act on the repository that contains it, relative to that folder.</exception>
    private static void RequireRepositoryRoot(string repositoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        if (!IsRepositoryRoot(repositoryPath))
        {
            throw new ArgumentException("The folder is not the root of a Git repository.", nameof(repositoryPath));
        }
    }

    /// <summary>
    ///     Builds the failed outcome of a git command: git's own redacted message.
    /// </summary>
    /// <param name="command">The command's name, used when git said nothing.</param>
    /// <param name="result">The failed result.</param>
    /// <returns>The outcome.</returns>
    private static GitPullOutcome FailedOutcome(string command, GitCommandResult result)
    {
        var text = SecretRedactor.Redact(result.StandardError).Trim();
        return new GitPullOutcome(
            GitPullOutcomeKind.Failed,
            text.Length > 0 ? text : $"'{command}' failed with exit code {result.ExitCode}.");
    }

    /// <summary>
    ///     Parses the output of <c>git rev-list --left-right --count</c>: two numbers separated by a tab.
    /// </summary>
    /// <param name="output">The standard output.</param>
    /// <param name="ahead">The commits only the left side has.</param>
    /// <param name="behind">The commits only the right side has.</param>
    /// <returns><see langword="true"/> when both numbers were read.</returns>
    private static bool TryParseAheadBehind(string output, out int ahead, out int behind)
    {
        var parts = output.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        ahead = 0;
        behind = 0;
        return parts.Length == 2 && int.TryParse(parts[0], out ahead) && int.TryParse(parts[1], out behind);
    }

    /// <summary>
    ///     Gets the repository's current <c>HEAD</c> commit hash via <c>git rev-parse HEAD</c>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The trimmed <c>HEAD</c> commit hash.</returns>
    /// <remarks>
    ///     Per architecture.md's repo-fact caching strategy, this is the cheap operation used to
    ///     key the committed-agent-files cache: the commit hash changes if and only if the tree
    ///     git would report for <c>ls-files</c> could have changed.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started, or when <c>git rev-parse HEAD</c> exits with a non-zero code (e.g. the path
    ///     is not a git repository, or has no commits yet).</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not answer within the local
    ///     command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public string GetHeadCommitHash(string repositoryPath, CancellationToken cancellationToken = default)
    {
        // A repository with no commits yet is a normal state: git answers it with a failure, which must
        // not be logged as a warning. The failure is only a warning when it is not that state
        var result = RunGitCore(
            repositoryPath, _timeouts.LocalCommand, null, failureIsExpected: true, [RevParseCommand, "HEAD"], cancellationToken);
        if (!result.Succeeded)
        {
            if (HasNoCommitsYet(repositoryPath, cancellationToken))
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("The repository '{RepositoryPath}' has no commits yet", repositoryPath);
                }
            }
            else if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(
                    "git process '{GitExecutable} rev-parse HEAD' failed with exit code {ExitCode}; stderr: {StandardError}",
                    _gitExecutablePath, result.ExitCode, SecretRedactor.Redact(result.StandardError));
            }

            throw new InvalidOperationException(
                $"'git rev-parse HEAD' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }

        return result.StandardOutput.Trim();
    }

    /// <summary>
    ///     Tells whether <c>HEAD</c> names no commit in a valid repository (a fresh <c>git init</c>), after
    ///     <c>git rev-parse HEAD</c> failed.
    /// </summary>
    /// <remarks>
    ///     Locale independent: <c>git rev-parse --verify --quiet HEAD</c> exits with 1, and nothing else,
    ///     when <c>HEAD</c> does not resolve to a commit in a repository; any other failure (not a
    ///     repository, git broken) exits with another code. Exit code 1 also happens when the repository
    ///     has commits but <c>HEAD</c> is broken (it names a missing branch), so the repository is only
    ///     treated as having no commits when <c>git rev-list --all --max-count=1</c> then succeeds and
    ///     lists none.
    /// </remarks>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns><see langword="true"/> when the repository has no commits yet.</returns>
    private bool HasNoCommitsYet(string repositoryPath, CancellationToken cancellationToken)
    {
        var probe = RunGitCore(
            repositoryPath, _timeouts.LocalCommand, null, failureIsExpected: true,
            [RevParseCommand, "--verify", "--quiet", "HEAD"], cancellationToken);
        if (probe.ExitCode != 1)
        {
            return false;
        }

        var commits = RunGitCore(
            repositoryPath, _timeouts.LocalCommand, null, failureIsExpected: true,
            ["rev-list", "--all", "--max-count=1"], cancellationToken);
        return commits.Succeeded && string.IsNullOrWhiteSpace(commits.StandardOutput);
    }

    /// <summary>
    ///     Determines whether any of the four known agent folders (<c>.github/agents</c>,
    ///     <c>.github/standards</c>, <c>.github/templates</c>, <c>.github/skills</c>) are
    ///     tracked by git at <c>HEAD</c>, via <c>git ls-files</c>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>
    ///     <see langword="true"/> if <c>git ls-files</c> reports any tracked file under one of
    ///     the four known agent folders; otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    ///     Per architecture.md's "Committed agent files" badge: this query is purely advisory - it
    ///     never modifies git tracking state, it only reports whether the developer appears to
    ///     have accidentally committed proprietary agent content into a repo meant to gitignore
    ///     it. Stopping the tracking is a separate, deliberate step: see
    ///     <see cref="UntrackAgentFolders"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started, or when <c>git ls-files</c> exits with a non-zero code.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not answer within the local
    ///     command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public bool HasCommittedAgentFiles(string repositoryPath, CancellationToken cancellationToken = default)
    {
        var arguments = new List<string> { "ls-files", "--" };
        arguments.AddRange(KnownAgentFolders);

        var result = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, arguments.ToArray());
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git ls-files' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }

        return !string.IsNullOrWhiteSpace(result.StandardOutput);
    }

    /// <summary>
    ///     Lists which of the four known agent folders currently have at least one file tracked by
    ///     git (in the index), via a single <c>git ls-files</c>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <returns>
    ///     The tracked folders, as repo-relative <c>/</c>-separated paths (for example
    ///     <c>.github/agents</c>), in the fixed order of the known folders; an empty list when none
    ///     is tracked.
    /// </returns>
    /// <remarks>
    ///     Exists so a caller that is about to stop the tracking (see
    ///     <see cref="UntrackAgentFolders"/>) can tell the user exactly which folders are affected
    ///     and can untrack only those: <c>git rm</c> refuses a path that matches nothing. Reads the
    ///     index afresh on every call and never uses a cache, so the answer is current at the moment
    ///     of the decision. The output is requested NUL-separated (<c>-z</c>) so that git never
    ///     quotes an unusual file name and the folder prefix is always recognizable.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started, or when <c>git ls-files</c> exits with a non-zero code.</exception>
    public IReadOnlyList<string> GetTrackedAgentFolders(string repositoryPath)
    {
        var arguments = new List<string> { "ls-files", "-z", "--" };
        arguments.AddRange(KnownAgentFolders);

        var result = RunGit(repositoryPath, _timeouts.LocalCommand, CancellationToken.None, arguments.ToArray());
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git ls-files' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }

        // A folder is tracked when any listed path is the folder itself (a file, link or submodule
        // tracked at that exact path) or lies below it; matching is by whole path segment so a
        // sibling such as ".github/agents-old" never counts
        var trackedPaths = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return
        [
            .. KnownAgentFolders.Where(folder => trackedPaths.Any(path =>
                path.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)))
        ];
    }

    /// <summary>
    ///     Stops git tracking the given agent folders - removes their files from the index only -
    ///     by running <c>git rm -r --cached --quiet -- &lt;folders&gt;</c>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="folders">The folders to stop tracking, each one of the four known agent
    ///     folders (as returned by <see cref="GetTrackedAgentFolders"/>) and each with at least one
    ///     tracked file. Must not be empty.</param>
    /// <remarks>
    ///     This is the one place AgentControl changes git tracking state, and it is deliberately
    ///     narrow: <c>--cached</c> means the working tree is never touched (the files stay on disk
    ///     until the package replaces them), no force flag is used (so git's own protection against
    ///     losing staged work applies), the paths follow <c>--</c> so they can never be read as
    ///     options, and only the known agent folders are accepted so a caller can never untrack
    ///     anything else. Nothing is committed; the deletions stay staged for the user to commit.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace, when <paramref name="folders"/> is empty, or when it contains
    ///     anything other than a known agent folder.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folders"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started, or when <c>git rm</c> exits with a non-zero code (for example another git
    ///     process holds the index lock, or a path has staged changes git refuses to discard); the
    ///     message carries git's own explanation.</exception>
    public void UntrackAgentFolders(string repositoryPath, IReadOnlyCollection<string> folders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentNullException.ThrowIfNull(folders);

        // Only the known folders may be untracked: nothing else is AgentControl's to stop tracking
        if (folders.Count == 0)
        {
            throw new ArgumentException("At least one folder must be given.", nameof(folders));
        }

        var unknown = folders.FirstOrDefault(folder => !KnownAgentFolders.Contains(folder, StringComparer.Ordinal));
        if (unknown is not null)
        {
            throw new ArgumentException($"'{unknown}' is not one of the known agent folders.", nameof(folders));
        }

        var arguments = new List<string> { "rm", "-r", "--cached", "--quiet", "--" };
        arguments.AddRange(folders);

        var result = RunGit(repositoryPath, _timeouts.LocalCommand, CancellationToken.None, arguments.ToArray());
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git rm --cached' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }
    }

    /// <summary>
    ///     Undoes <see cref="UntrackAgentFolders"/>: restores the index entries of the given agent
    ///     folders from <c>HEAD</c> with <c>git reset -q -- &lt;folders&gt;</c>, leaving the working
    ///     tree untouched.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="folders">The folders to track again, each one of the four known agent folders.
    ///     Must not be empty.</param>
    /// <remarks>
    ///     Used to roll back a conversion whose package could not be applied, so a failed apply never
    ///     leaves the folders' removal from git staged. Accepts only the known agent folders and puts
    ///     the paths after <c>--</c>, like <see cref="UntrackAgentFolders"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace, when <paramref name="folders"/> is empty, or when it contains
    ///     anything other than a known agent folder.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="folders"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started, or when <c>git reset</c> exits with a non-zero code.</exception>
    public void RestoreAgentFolderTracking(string repositoryPath, IReadOnlyCollection<string> folders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentNullException.ThrowIfNull(folders);
        if (folders.Count == 0)
        {
            throw new ArgumentException("At least one folder must be given.", nameof(folders));
        }

        var unknown = folders.FirstOrDefault(folder => !KnownAgentFolders.Contains(folder, StringComparer.Ordinal));
        if (unknown is not null)
        {
            throw new ArgumentException($"'{unknown}' is not one of the known agent folders.", nameof(folders));
        }

        var arguments = new List<string> { "reset", "-q", "--" };
        arguments.AddRange(folders);

        var result = RunGit(repositoryPath, _timeouts.LocalCommand, CancellationToken.None, arguments.ToArray());
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git reset' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }
    }

    /// <summary>
    ///     Gets the repository's current branch name, or <c>"(detached)"</c> when <c>HEAD</c> is
    ///     detached.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops the fallback git and abandons the call when
    ///     signaled.</param>
    /// <returns>The current branch name, or <c>"(detached)"</c> for a detached <c>HEAD</c>.</returns>
    /// <remarks>
    ///     Implements a hybrid fast-path: this first attempts a direct read of
    ///     <c>&lt;repositoryPath&gt;/.git/HEAD</c> (following one level of <c>gitdir:</c>
    ///     indirection when <c>.git</c> is itself a file, as for worktrees/submodules), parsing
    ///     <c>ref: refs/heads/&lt;name&gt;</c> into <c>&lt;name&gt;</c>, or reporting
    ///     <c>"(detached)"</c> for a raw hex commit hash. On any parse/IO anomaly (missing file,
    ///     unexpected format, permission failure) this falls back unconditionally to
    ///     <c>git rev-parse --abbrev-ref HEAD</c> via <see cref="RunGit"/>, so correctness never
    ///     depends on the fast path being right - only on it usually being right, which keeps the
    ///     common case free of a subprocess spawn. The fast path reads the disk, so it is refused on
    ///     a guarded thread just like git.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the fallback git executable
    ///     cannot be started, or when <c>git rev-parse --abbrev-ref HEAD</c> exits with a
    ///     non-zero code.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the fallback git did not answer
    ///     within the local command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; nothing was read.</exception>
    public string GetCurrentBranch(string repositoryPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        BlockingCallGuard.ThrowIfGuarded("git branch");

        var fastPathResult = TryReadBranchFromGitHead(repositoryPath);
        if (fastPathResult is not null)
        {
            return fastPathResult;
        }

        var result = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, RevParseCommand, "--abbrev-ref", "HEAD");
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git rev-parse --abbrev-ref HEAD' failed with exit code {result.ExitCode}: {result.StandardError.Trim()}");
        }

        return result.StandardOutput.Trim();
    }

    /// <summary>
    ///     Attempts the fast-path direct read of <c>.git/HEAD</c> described by
    ///     <see cref="GetCurrentBranch"/>.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <returns>The resolved branch name (or <c>"(detached)"</c>), or <see langword="null"/> if
    ///     the fast path could not be completed and the caller should fall back to a subprocess
    ///     call.</returns>
    private static string? TryReadBranchFromGitHead(string repositoryPath)
    {
        try
        {
            var gitPath = Path.Combine(repositoryPath, ".git");
            string headFilePath;
            if (Directory.Exists(gitPath))
            {
                headFilePath = Path.Combine(gitPath, "HEAD");
            }
            else if (File.Exists(gitPath))
            {
                // Worktrees/submodules: ".git" is a file containing "gitdir: <path>" pointing at
                // the real git directory, which itself contains its own HEAD file.
                var indirection = File.ReadAllText(gitPath).Trim();
                const string gitdirPrefix = "gitdir:";
                if (!indirection.StartsWith(gitdirPrefix, StringComparison.Ordinal))
                {
                    return null;
                }

                var indirectPath = indirection[gitdirPrefix.Length..].Trim();
                if (!Path.IsPathRooted(indirectPath))
                {
                    indirectPath = Path.GetFullPath(Path.Combine(repositoryPath, indirectPath));
                }

                headFilePath = Path.Combine(indirectPath, "HEAD");
            }
            else
            {
                return null;
            }

            if (!File.Exists(headFilePath))
            {
                return null;
            }

            var headContent = File.ReadAllText(headFilePath).Trim();
            const string refPrefix = "ref: refs/heads/";
            if (headContent.StartsWith(refPrefix, StringComparison.Ordinal))
            {
                return headContent[refPrefix.Length..].Trim();
            }

            return LooksLikeCommitHash(headContent) ? "(detached)" : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            // A malformed "gitdir:" indirection (an embedded NUL, a stray drive colon, an invalid
            // path) is an anomaly of the repository, not of the caller: fall back to git
            return null;
        }
    }

    /// <summary>
    ///     Determines whether a string looks like a raw git commit hash (all hex digits, of a
    ///     plausible length), as opposed to some other unrecognized <c>HEAD</c> file content.
    /// </summary>
    /// <param name="value">The candidate string.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> looks like a commit hash.</returns>
    private static bool LooksLikeCommitHash(string value) =>
        value.Length is >= 4 and <= 64 && value.All(Uri.IsHexDigit);

    /// <summary>
    ///     Lists the branches the repository already knows about: its local branches and the
    ///     remote-tracking branches of its remotes, and which local branch (if any) is checked out.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The branch list; see <see cref="GitBranchList"/>.</returns>
    /// <remarks>
    ///     Runs <c>git for-each-ref</c> over <c>refs/heads</c> and <c>refs/remotes</c> and
    ///     <c>git remote</c> (so <c>&lt;remote&gt;/&lt;branch&gt;</c> can be split without guessing
    ///     where a remote name ends), plus <c>git rev-parse --short HEAD</c> when <c>HEAD</c> is
    ///     detached. It never fetches: the answer is what git already has locally, which keeps the call
    ///     fast and free of network and sign-in prompts; the user updates the remote-tracking branches
    ///     with a pull or fetch. The symbolic <c>&lt;remote&gt;/HEAD</c> ref is dropped (it names
    ///     another branch, not a branch of its own), and a remote branch that has a local branch of the
    ///     same name is dropped too, because the local branch is the one to switch to. The ref listing
    ///     is requested tab-separated (<c>%09</c>) because a tab can never occur in a ref name.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be started,
    ///     or when <c>git for-each-ref</c> or <c>git remote</c> exits with a non-zero code (for example
    ///     the path is not a git repository).</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not answer within the local
    ///     command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitBranchList GetBranches(string repositoryPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        // The refs, then the remote names that let a remote-tracking ref be split into remote and branch
        var refs = RunGit(
            repositoryPath, _timeouts.LocalCommand, cancellationToken,
            "for-each-ref", "--format=%(HEAD)%09%(refname)", "refs/heads", "refs/remotes");
        if (!refs.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git for-each-ref' failed with exit code {refs.ExitCode}: {refs.StandardError.Trim()}");
        }

        var remoteNames = ReadRemoteNames(repositoryPath, cancellationToken);

        const string localPrefix = "refs/heads/";
        const string remotePrefix = "refs/remotes/";
        string? currentBranch = null;
        var local = new List<string>();
        var remote = new List<GitRemoteBranch>();
        foreach (var line in SplitLines(refs.StandardOutput))
        {
            // "<HEAD marker>\t<full ref name>": the marker is "*" for the checked-out branch
            var tab = line.IndexOf('\t');
            if (tab < 0)
            {
                continue;
            }

            var isCurrent = line[..tab].Trim() == "*";
            var refName = line[(tab + 1)..].Trim();
            if (refName.StartsWith(localPrefix, StringComparison.Ordinal))
            {
                var name = refName[localPrefix.Length..];
                local.Add(name);
                if (isCurrent)
                {
                    currentBranch = name;
                }
            }
            else if (refName.StartsWith(remotePrefix, StringComparison.Ordinal))
            {
                var remoteBranch = ParseRemoteTrackingBranch(refName[remotePrefix.Length..], remoteNames);
                if (remoteBranch is not null)
                {
                    remote.Add(remoteBranch);
                }
            }
        }

        // A detached HEAD has no branch; the short commit id is what the user can recognize it by
        var detachedAt = currentBranch is null ? ReadDetachedCommit(repositoryPath, cancellationToken) : null;
        // The local branch of the same name is the one to switch to, so its remote twin is not listed
        var localNames = local.ToHashSet(StringComparer.Ordinal);
        return new GitBranchList(
            currentBranch,
            detachedAt,
            [.. local.Order(StringComparer.OrdinalIgnoreCase)],
            [
                .. remote
                    .Where(branch => !localNames.Contains(branch.Name))
                    .OrderBy(branch => branch.FullName, StringComparer.OrdinalIgnoreCase)
            ]);
    }

    /// <summary>
    ///     Lists the names of the repository's remotes, longest first.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="GetBranches"/>. Longest first so that a remote named <c>up</c> never
    ///     swallows the start of a remote-tracking ref of one named <c>up/stream</c>. Runs <c>git remote</c>.
    /// </remarks>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The remote names, longest first.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <c>git remote</c> cannot be started or
    ///     exits with a non-zero code.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not answer within the local
    ///     command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> was
    ///     signaled; git was stopped.</exception>
    private List<string> ReadRemoteNames(string repositoryPath, CancellationToken cancellationToken)
    {
        var remoteResult = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, "remote");
        if (!remoteResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"'git remote' failed with exit code {remoteResult.ExitCode}: {remoteResult.StandardError.Trim()}");
        }

        // Longest first, so a remote named "up" never swallows the start of one named "up/stream"
        return SplitLines(remoteResult.StandardOutput)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .OrderByDescending(name => name.Length)
            .ToList();
    }

    /// <summary>
    ///     Splits a remote-tracking ref name (without <c>refs/remotes/</c>) into remote and branch.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="GetBranches"/>. The known remote names are used so that a remote name
    ///     containing a slash is split correctly; when none matches, the text before the first slash is
    ///     taken as the remote. The symbolic <c>&lt;remote&gt;/HEAD</c> ref only says which branch is the
    ///     remote's default, so it is not a branch. Pure and thread-safe.
    /// </remarks>
    /// <param name="tracking">The ref name below <c>refs/remotes/</c>, e.g. <c>origin/main</c>.</param>
    /// <param name="remoteNames">The remote names, longest first.</param>
    /// <returns>The remote branch, or <see langword="null"/> when the ref is not a branch.</returns>
    private static GitRemoteBranch? ParseRemoteTrackingBranch(string tracking, List<string> remoteNames)
    {
        var remoteName = remoteNames.FirstOrDefault(name => tracking.StartsWith(name + "/", StringComparison.Ordinal))
                         ?? tracking[..Math.Max(tracking.IndexOf('/'), 0)];
        var branchName = tracking[Math.Min(remoteName.Length + 1, tracking.Length)..];

        // "<remote>/HEAD" only says which branch the remote's default is; it is not a branch
        return remoteName.Length > 0 && branchName.Length > 0 && branchName != "HEAD"
            ? new GitRemoteBranch(remoteName, branchName, tracking)
            : null;
    }

    /// <summary>
    ///     Reads the short commit id of a detached <c>HEAD</c>.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="GetBranches"/>. Best effort: a failing or empty <c>git rev-parse</c>
    ///     yields no id rather than an error, because the id is only a label for the user.
    /// </remarks>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The short commit id, or <see langword="null"/> when git did not give one.</returns>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not answer within the local
    ///     command limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> was
    ///     signaled; git was stopped.</exception>
    private string? ReadDetachedCommit(string repositoryPath, CancellationToken cancellationToken)
    {
        var head = RunGit(repositoryPath, _timeouts.LocalCommand, cancellationToken, RevParseCommand, "--short", "HEAD");
        return head.Succeeded && head.StandardOutput.Trim().Length > 0 ? head.StandardOutput.Trim() : null;
    }

    /// <summary>
    ///     Switches the repository to another branch with <c>git switch</c>, never forcing it and never
    ///     discarding or stashing anything.
    /// </summary>
    /// <param name="repositoryPath">Absolute path to the repository working directory.</param>
    /// <param name="branchName">For a local branch its name; for a remote-tracking branch its
    ///     <see cref="GitRemoteBranch.FullName"/> (<c>&lt;remote&gt;/&lt;name&gt;</c>). Must not be
    ///     blank, contain control characters or start with <c>-</c>.</param>
    /// <param name="createTrackingFromRemote"><see langword="true"/> when
    ///     <paramref name="branchName"/> names a remote-tracking branch: a local branch of the same
    ///     name is created from it and set up to track it (<c>git switch --track</c>).</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled.</param>
    /// <returns>The command result. A checkout git refuses (local changes that would be overwritten,
    ///     an unknown branch) is a normal outcome, reported as a result that has not
    ///     <see cref="GitCommandResult.Succeeded"/> with git's own explanation in
    ///     <see cref="GitCommandResult.StandardError"/>, exactly as <see cref="Pull"/> reports a failed
    ///     pull; nothing has been changed then.</returns>
    /// <remarks>
    ///     Runs <c>git switch -- &lt;name&gt;</c> or <c>git switch --track -- &lt;remote&gt;/&lt;name&gt;</c>.
    ///     None of <c>--force</c>, <c>--discard-changes</c>, <c>-C</c> or <c>--merge</c> is ever passed,
    ///     so git's own protection applies: uncommitted changes that do not conflict travel with the
    ///     switch, and changes that would be overwritten stop it. The name follows <c>--</c> and may not
    ///     start with <c>-</c>, so it can never be read as an option. Runs under the switch limit
    ///     (<see cref="GitClientTimeouts.SwitchBranch"/>) because a checkout of a large tree can take
    ///     longer than a local command; git writes its success text to standard error.
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace, or when <paramref name="branchName"/> is blank, contains control
    ///     characters or starts with <c>-</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when git did not finish within the switch
    ///     limit and was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; git was not started.</exception>
    public GitCommandResult SwitchBranch(
        string repositoryPath,
        string branchName,
        bool createTrackingFromRemote,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);

        // The name is data, never an option: refuse a leading '-' and control characters, and put it
        // after "--" as well
        if (branchName.StartsWith('-') || branchName.Any(char.IsControl))
        {
            throw new ArgumentException("The branch name is not valid.", nameof(branchName));
        }

        return createTrackingFromRemote
            ? RunGit(repositoryPath, _timeouts.SwitchBranch, cancellationToken, "switch", "--track", "--", branchName)
            : RunGit(repositoryPath, _timeouts.SwitchBranch, cancellationToken, "switch", "--", branchName);
    }

    /// <summary>
    ///     Clones a repository into a new folder with <c>git clone</c>.
    /// </summary>
    /// <param name="url">The repository to clone: a URL, an scp-like address or a local path. Checked
    ///     by <see cref="CheckCloneUrl"/>.</param>
    /// <param name="destinationPath">The absolute path of the folder to clone into: nothing may exist
    ///     there (no folder, file or link) and its parent folder must exist. Checked by
    ///     <see cref="CheckCloneDestination"/>.</param>
    /// <param name="cancellationToken">Stops git and abandons the call when signaled; the normal way
    ///     to leave a clone that takes too long.</param>
    /// <returns>The command result, with credentials removed from both output streams. A clone git
    ///     refuses or cannot finish (unknown repository, sign-in needed) is a normal outcome, reported as
    ///     a result that has not <see cref="GitCommandResult.Succeeded"/> and carries git's explanation;
    ///     so is a clone that worked but could not be moved to the destination (see the remarks), and a
    ///     working folder that could not be created. Nothing is left behind in those cases.</returns>
    /// <remarks>
    ///     <para>
    ///     The destination is never written to by git. The call creates a fresh, hidden folder next to
    ///     it (<c>.agentcontrol-clone-&lt;guid&gt;</c> in the destination's parent folder; the folder is
    ///     this call's own because it is created with a call that fails when the name is taken, and a
    ///     name that is taken is never used or deleted), runs
    ///     <c>git clone -- &lt;url&gt; &lt;working folder&gt;</c> there through an argument list, never a
    ///     shell, and renames the working folder to the destination only when git succeeded, with an
    ///     operating-system rename that fails instead of replacing anything (see
    ///     <see cref="MoveFolderWithoutReplacing"/>). Like every command it runs under the environment policy (see
    ///     <see cref="ApplyBaseEnvironment"/>: <c>GIT_TERMINAL_PROMPT=0</c> because there is no terminal
    ///     to ask in; a credential helper such as Git Credential Manager still shows its own sign-in
    ///     window), and in addition <c>GIT_ALLOW_PROTOCOL</c> limits the transports to local paths,
    ///     <c>file</c>, <c>git</c>, <c>http</c>, <c>https</c> and <c>ssh</c>. The URL is data: one that
    ///     starts with <c>-</c> or names a remote helper (<c>ext::</c>, <c>fd::</c>) is refused before
    ///     git starts, and <c>--</c> separates it from the options. The URL may contain credentials, so
    ///     it is redacted in every log message and exception text (see <see cref="RunGit"/>).
    ///     </para>
    ///     <para>
    ///     Because the working folder is this call's own, deleting it is always safe: when the clone is
    ///     <b>canceled</b>, <b>times out</b>, <b>fails</b> or cannot be moved into place, the whole
    ///     working folder is removed and nothing else - never the destination and never anything else
    ///     in the parent folder. Read-only attributes (git writes read-only object files) are cleared
    ///     first and links are never followed. A working folder that cannot be removed (a process still
    ///     holds a file) is logged and named in the text of the timeout exception or the failed
    ///     result, so the user can delete it. A process that is killed together with the application
    ///     leaves the hidden folder behind; nothing cleans it up automatically, because deleting a
    ///     folder without proof that it is ours is exactly what this design avoids.
    ///     </para>
    ///     <para>
    ///     If something appears at the destination while git is cloning - even an empty folder - the
    ///     move is refused and reported as a failed result; what appeared is not touched. The rename is
    ///     <c>MoveFileExW</c> without <c>MOVEFILE_REPLACE_EXISTING</c> on Windows, <c>renameat2</c> with
    ///     <c>RENAME_NOREPLACE</c> on Linux and <c>renamex_np</c> with <c>RENAME_EXCL</c> on macOS; where
    ///     the platform has no such call the clone is not completed (a plain Unix <c>rename</c> would
    ///     replace an empty folder) and the working folder is removed.
    ///     </para>
    /// </remarks>
    /// <exception cref="ArgumentException">Thrown when the URL or the destination is refused; the
    ///     message is a reason the user can read.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the git executable cannot be
    ///     started.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the clone did not finish within the
    ///     clone limit and was stopped; the working folder was removed.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped and the working folder
    ///     removed. When the folder could not be removed, the exception is a
    ///     <see cref="GitCloneCanceledException"/> that names what remains.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; nothing was checked or started.</exception>
    public GitCommandResult Clone(string url, string destinationPath, CancellationToken cancellationToken = default)
    {
        // Disk checks and git both block: refuse on a guarded thread before either
        BlockingCallGuard.ThrowIfGuarded("git clone");

        var urlProblem = CheckCloneUrl(url);
        if (urlProblem is not null)
        {
            throw new ArgumentException(urlProblem, nameof(url));
        }

        var destinationProblem = CheckCloneDestination(destinationPath);
        if (destinationProblem is not null)
        {
            throw new ArgumentException(destinationProblem, nameof(destinationPath));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // git clones into a folder of its own, so nothing that exists is ever written to or deleted
        var destination = NormalizeFolder(destinationPath);
        var parent = Path.GetDirectoryName(destination)!;
        var workFolder = CreateCloneWorkFolder(parent, out var creationFailure);
        if (workFolder is null)
        {
            return creationFailure!;
        }

        GitCommandResult result;
        try
        {
            result = RunGitCore(
                parent,
                _timeouts.CloneRepository,
                new Dictionary<string, string?> { ["GIT_ALLOW_PROTOCOL"] = AllowedCloneProtocols },
                ["clone", "--", url.Trim(), workFolder],
                cancellationToken);
        }
        catch (GitCommandTimeoutException ex)
        {
            var leftover = RemoveCloneWorkFolder(workFolder);
            if (leftover is null)
            {
                throw;
            }

            throw new GitCommandTimeoutException($"{ex.Message} {leftover}", ex.Timeout);
        }
        catch (Exception ex)
        {
            // Canceled (killed while writing), git could not be started, anything else: the partial
            // clone is of no use, and the folder is ours
            var leftover = RemoveCloneWorkFolder(workFolder);
            if (leftover is null)
            {
                throw;
            }

            // The folder is still there: say so, the way the timeout and the failed clone do. A clean
            // cancel stays a plain cancel; one that left the folder carries the message
            throw ex is OperationCanceledException canceled
                ? new GitCloneCanceledException(leftover, canceled, cancellationToken)
                : new InvalidOperationException($"{ex.Message} {leftover}", ex);
        }

        // The URL may carry credentials, and git can echo it back in its messages
        var redacted = new GitCommandResult(
            result.ExitCode,
            SecretRedactor.Redact(result.StandardOutput),
            SecretRedactor.Redact(result.StandardError));
        if (!redacted.Succeeded)
        {
            // git reports its own failure; its leftovers are in our folder, which is removed
            var leftover = RemoveCloneWorkFolder(workFolder);
            return leftover is null
                ? redacted
                : redacted with { StandardError = $"{redacted.StandardError.TrimEnd()}\n{leftover}" };
        }

        return MoveCloneIntoPlace(workFolder, destination, redacted);
    }

    /// <summary>
    ///     Creates the hidden folder a clone is made in: a fresh name next to the destination, claimed
    ///     with a create that fails when anything already exists under the name.
    /// </summary>
    /// <param name="parent">The destination's parent folder, which exists.</param>
    /// <param name="failure">When the folder could not be created, the failed result to return;
    ///     otherwise <see langword="null"/>.</param>
    /// <returns>The path of the new, empty folder, or <see langword="null"/> when it could not be
    ///     created.</returns>
    /// <remarks>
    ///     Checking that a name is free and then creating it is not a claim: <c>Directory.CreateDirectory</c>
    ///     succeeds on a folder that exists, so a folder somebody else made under the same name would be
    ///     taken for ours and later deleted. Only <see cref="TryCreateFolderExclusively"/> proves that this
    ///     call made the folder, and a name under which something exists is never used or touched.
    /// </remarks>
    private string? CreateCloneWorkFolder(string parent, out GitCommandResult? failure)
    {
        failure = null;
        try
        {
            // A name nobody has used: pick another one if, against all odds, something exists under it
            for (var attempt = 0; attempt < CloneWorkFolderAttempts; attempt++)
            {
                var candidate = Path.Combine(parent, CloneWorkFolderPrefix + CloneWorkFolderNameSource());
                if (!TryCreateFolderExclusively(candidate))
                {
                    continue;
                }

                HideBestEffort(candidate);
                return candidate;
            }

            failure = new GitCommandResult(1, string.Empty, $"Could not create a working folder in '{parent}'.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "Could not create a clone working folder in '{Parent}'", parent);
            }

            failure = new GitCommandResult(
                1, string.Empty, $"Could not create a working folder in '{parent}': {ex.Message}");
        }

        return null;
    }

    /// <summary>
    ///     Makes the finished clone the destination by renaming its working folder without ever replacing
    ///     anything, and makes it visible again.
    /// </summary>
    /// <param name="workFolder">The working folder holding the finished clone.</param>
    /// <param name="destination">The destination, which did not exist when the clone started.</param>
    /// <param name="succeeded">The (redacted) result of the successful <c>git clone</c>.</param>
    /// <returns><paramref name="succeeded"/> when the folder was moved; otherwise a failed result
    ///     that says why. The working folder is removed when it could not be moved.</returns>
    private GitCommandResult MoveCloneIntoPlace(string workFolder, string destination, GitCommandResult succeeded)
    {
        string? refusal = null;
        try
        {
            switch (NoReplaceMove(workFolder, destination))
            {
                case NoReplaceMoveOutcome.Moved:
                    break;
                case NoReplaceMoveOutcome.DestinationExists:
                    refusal = DestinationAppearedMessage(destination);
                    break;
                default:
                    // Never fall back to a rename that could replace what the user put there
                    refusal = "This computer cannot rename a folder without the risk of replacing one that " +
                              $"appeared meanwhile, so the clone was not moved to '{destination}'.";
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            refusal = PathEntryExists(destination, out _)
                ? DestinationAppearedMessage(destination)
                : $"The clone could not be moved to '{destination}': {SecretRedactor.Redact(ex.Message)}";
        }

        if (refusal is not null)
        {
            var leftover = RemoveCloneWorkFolder(workFolder);
            return new GitCommandResult(1, succeeded.StandardOutput, leftover is null ? refusal : $"{refusal} {leftover}");
        }

        // The working folder was hidden; the destination is an ordinary folder
        try
        {
            var attributes = File.GetAttributes(destination);
            if ((attributes & FileAttributes.Hidden) != 0)
            {
                File.SetAttributes(destination, attributes & ~FileAttributes.Hidden);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(ex, "The cloned folder '{Destination}' could not be made visible", destination);
            }
        }

        return succeeded;
    }

    /// <summary>
    ///     Words the failure of a clone whose destination appeared while git was working.
    /// </summary>
    /// <param name="destination">The destination.</param>
    /// <returns>The sentence for the failed result.</returns>
    private static string DestinationAppearedMessage(string destination) =>
        $"The folder '{destination}' was created while the repository was being cloned, so the clone was " +
        "not moved there. Nothing in that folder was changed.";

    /// <summary>
    ///     Creates a folder only when nothing exists under its name, in one step.
    /// </summary>
    /// <param name="path">The full path of the folder; its parent exists.</param>
    /// <returns><see langword="true"/> when this call created the folder (so it is this call's own);
    ///     <see langword="false"/> when something - a folder, a file or a link, dangling or not -
    ///     already exists under the name, and nothing was changed.</returns>
    /// <exception cref="IOException">Thrown when the folder could not be created for another reason.</exception>
    /// <remarks>
    ///     <c>CreateDirectoryW</c> on Windows and <c>mkdir</c> on Linux and macOS both fail when the
    ///     name is taken (<c>ERROR_ALREADY_EXISTS</c>, <c>EEXIST</c>) and never follow a link at the
    ///     name; <see cref="Directory.CreateDirectory(string)"/> succeeds on an existing folder and so
    ///     proves nothing.
    /// </remarks>
    private static bool TryCreateFolderExclusively(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (CreateDirectory(ToExtendedPath(path), IntPtr.Zero))
            {
                return true;
            }

            var windowsError = Marshal.GetLastPInvokeError();
            if (windowsError is not (ErrorAlreadyExists or ErrorFileExists))
            {
                throw new IOException($"The folder '{path}' could not be created: {new Win32Exception(windowsError).Message}");
            }

            return false;
        }

        if (MakeDirectory(path, PosixFolderMode) == 0)
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        if (error != PosixFileExists)
        {
            throw new IOException($"The folder '{path}' could not be created: {new Win32Exception(error).Message}");
        }

        return false;
    }

    /// <summary>
    ///     Renames a folder to a name under which nothing exists, and fails instead of replacing
    ///     anything that is there.
    /// </summary>
    /// <param name="source">The folder to rename.</param>
    /// <param name="destination">The new full path, in the same parent folder.</param>
    /// <returns>How the rename ended; an outcome other than <see cref="NoReplaceMoveOutcome.Moved"/>
    ///     means nothing was changed.</returns>
    /// <exception cref="IOException">Thrown when the rename failed for any other reason.</exception>
    /// <remarks>
    ///     Windows: <c>MoveFileExW</c> with no flags - without <c>MOVEFILE_REPLACE_EXISTING</c> it fails
    ///     with <c>ERROR_ALREADY_EXISTS</c> when the name is taken, and without
    ///     <c>MOVEFILE_COPY_ALLOWED</c> it is a single rename. Linux: <c>renameat2</c> with
    ///     <c>RENAME_NOREPLACE</c>. macOS: <c>renamex_np</c> with <c>RENAME_EXCL</c>. A plain
    ///     <c>rename</c> on Unix would replace an <em>empty</em> folder that appeared meanwhile, so when
    ///     the call does not exist (an old C library, kernel or volume) the answer is
    ///     <see cref="NoReplaceMoveOutcome.Unsupported"/> and never a fall back to it.
    /// </remarks>
    private static NoReplaceMoveOutcome MoveFolderWithoutReplacing(string source, string destination)
    {
        if (OperatingSystem.IsWindows())
        {
            if (MoveFileEx(ToExtendedPath(source), ToExtendedPath(destination), 0))
            {
                return NoReplaceMoveOutcome.Moved;
            }

            var windowsError = Marshal.GetLastPInvokeError();
            return windowsError is ErrorAlreadyExists or ErrorFileExists
                ? NoReplaceMoveOutcome.DestinationExists
                : throw new IOException($"The folder could not be renamed: {new Win32Exception(windowsError).Message}");
        }

        var isLinux = OperatingSystem.IsLinux();
        if (!isLinux && !OperatingSystem.IsMacOS())
        {
            return NoReplaceMoveOutcome.Unsupported;
        }

        return MoveFolderOnUnix(source, destination, isLinux);
    }

    /// <summary>
    ///     Renames a folder without replacing anything on Linux (<c>renameat2</c>) or macOS
    ///     (<c>renamex_np</c>).
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="MoveFolderWithoutReplacing"/> so the Unix call and its errno
    ///     classification are separate from the Windows path and the platform check. A missing native
    ///     entry point or library is reported as <see cref="NoReplaceMoveOutcome.Unsupported"/>, never a
    ///     fall back to a plain rename that could replace an empty folder.
    /// </remarks>
    /// <param name="source">The folder to rename.</param>
    /// <param name="destination">The new full path, in the same parent folder.</param>
    /// <param name="isLinux"><see langword="true"/> on Linux; <see langword="false"/> on macOS.</param>
    /// <returns>How the rename ended; an outcome other than <see cref="NoReplaceMoveOutcome.Moved"/>
    ///     means nothing was changed.</returns>
    /// <exception cref="IOException">Thrown when the rename failed for any other reason.</exception>
    private static NoReplaceMoveOutcome MoveFolderOnUnix(string source, string destination, bool isLinux)
    {
        int result;
        try
        {
            result = isLinux
                ? RenameAt2(LinuxCurrentDirectory, source, LinuxCurrentDirectory, destination, LinuxRenameNoReplace)
                : RenameExclusive(source, destination, MacRenameExclusive);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            // A C library without the call
            return NoReplaceMoveOutcome.Unsupported;
        }

        if (result == 0)
        {
            return NoReplaceMoveOutcome.Moved;
        }

        var error = Marshal.GetLastPInvokeError();
        var directoryNotEmpty = isLinux ? LinuxDirectoryNotEmpty : MacDirectoryNotEmpty;
        var notSupported = isLinux ? LinuxOperationNotSupported : MacOperationNotSupported;
        if (error == PosixFileExists || error == directoryNotEmpty)
        {
            return NoReplaceMoveOutcome.DestinationExists;
        }

        if (error == PosixInvalidArgument || error == notSupported || (isLinux && error == LinuxFunctionNotImplemented))
        {
            return NoReplaceMoveOutcome.Unsupported;
        }

        throw new IOException($"The folder could not be renamed: {new Win32Exception(error).Message}");
    }

    /// <summary>
    ///     Gives a long Windows path the <c>\\?\</c> prefix the native calls need beyond the classic
    ///     limit, which <see cref="Directory"/> adds by itself.
    /// </summary>
    /// <param name="path">A full path.</param>
    /// <returns>The path to pass to the native call.</returns>
    private static string ToExtendedPath(string path)
    {
        const int ClassicLimit = 240;
        if (path.Length < ClassicLimit || path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + path[2..]
            : @"\\?\" + path;
    }

    /// <summary>
    ///     Calls the Windows <c>CreateDirectoryW</c>: creates a folder, failing when the name exists.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="securityAttributes">Unused; zero for the default.</param>
    /// <returns><see langword="true"/> when the folder was created.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "CreateDirectoryW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateDirectory(string path, IntPtr securityAttributes);

    /// <summary>
    ///     Calls the Windows <c>MoveFileExW</c>.
    /// </summary>
    /// <param name="existingFileName">The path to rename.</param>
    /// <param name="newFileName">The new path.</param>
    /// <param name="flags">The flags; zero means neither replace nor copy.</param>
    /// <returns><see langword="true"/> when the rename happened.</returns>
    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string existingFileName, string newFileName, uint flags);

    /// <summary>
    ///     Calls the POSIX <c>mkdir</c>: creates a folder, failing with <c>EEXIST</c> when the name
    ///     exists.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="mode">The permissions.</param>
    /// <returns>Zero on success, otherwise -1.</returns>
    [LibraryImport("libc", EntryPoint = "mkdir", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int MakeDirectory(string path, uint mode);

    /// <summary>
    ///     Calls the Linux <c>renameat2</c> (glibc 2.28, kernel 3.15).
    /// </summary>
    /// <param name="oldDirectory">The directory <paramref name="oldPath"/> is relative to.</param>
    /// <param name="oldPath">The path to rename.</param>
    /// <param name="newDirectory">The directory <paramref name="newPath"/> is relative to.</param>
    /// <param name="newPath">The new path.</param>
    /// <param name="flags">The flags (<c>RENAME_NOREPLACE</c>).</param>
    /// <returns>Zero on success, otherwise -1.</returns>
    [LibraryImport("libc", EntryPoint = "renameat2", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int RenameAt2(int oldDirectory, string oldPath, int newDirectory, string newPath, uint flags);

    /// <summary>
    ///     Calls the macOS <c>renamex_np</c> (macOS 10.12).
    /// </summary>
    /// <param name="oldPath">The path to rename.</param>
    /// <param name="newPath">The new path.</param>
    /// <param name="flags">The flags (<c>RENAME_EXCL</c>).</param>
    /// <returns>Zero on success, otherwise -1.</returns>
    [LibraryImport("libc", EntryPoint = "renamex_np", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int RenameExclusive(string oldPath, string newPath, uint flags);


    /// <summary>
    ///     Marks a folder hidden on Windows, so a leftover does not clutter the user's folder; failing
    ///     to do so is harmless.
    /// </summary>
    /// <param name="folder">The folder.</param>
    private static void HideBestEffort(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.Hidden);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: a visible working folder works just as well
        }
    }

    /// <summary>
    ///     Determines whether anything exists at a path - a file, a folder, a link or a junction,
    ///     including one whose target is gone - without following links.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="attributes">The attributes of what exists there; unspecified when nothing does.</param>
    /// <returns><see langword="true"/> when something exists.</returns>
    /// <remarks>
    ///     <see cref="File.GetAttributes(string)"/> reads the entry itself, so a dangling link or
    ///     junction counts; <see cref="Directory.Exists(string)"/> and <see cref="File.Exists(string)"/>
    ///     would follow it and answer <see langword="false"/>. Any other failure (access denied, a bad
    ///     path) propagates, so a caller never takes "cannot tell" for "nothing there".
    /// </remarks>
    private static bool PathEntryExists(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            attributes = 0;
            return false;
        }
    }

    /// <summary>
    ///     Tells why a repository address cannot be cloned, or that it can.
    /// </summary>
    /// <param name="url">The address as typed.</param>
    /// <returns>The reason, in words the user can read, or <see langword="null"/> when the address is
    ///     acceptable.</returns>
    /// <remarks>
    ///     Only rules that keep the address from being read as something other than a repository: it
    ///     must not be blank, must be a single line without control characters, must not start with
    ///     <c>-</c> (git would read it as an option) and must not contain <c>::</c> before its first
    ///     <c>/</c> outside a bracketed IPv6 literal (the remote-helper syntax
    ///     <c>&lt;name&gt;::&lt;address&gt;</c>: <c>ext::</c> runs a command, <c>fd::</c> reads an open
    ///     file; neither is a repository location) or an <c>ssh://</c> host that starts with <c>-</c>
    ///     (ssh would read it as an option). Whether the repository exists is for git to say.
    ///     Static, pure and thread-safe; no disk or process access. The clone dialog uses this same rule.
    /// </remarks>
    public static string? CheckCloneUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return "Enter the address of the repository to clone.";
        }

        var trimmed = url.Trim();
        if (trimmed.Any(char.IsControl))
        {
            return "The repository address must be a single line of text.";
        }

        if (trimmed.StartsWith('-'))
        {
            return "The repository address must not start with a dash.";
        }

        // Git reads "<name>::<address>" as a remote helper, and a helper may run arbitrary commands
        if (ContainsHelperSeparator(trimmed))
        {
            return "Addresses that use a remote helper (such as ext:: or fd::) are not supported: " +
                   "an address must not contain '::' before its first '/'.";
        }

        // An ssh host that starts with a dash would be read by ssh as an option
        const string SshScheme = "ssh://";
        if (trimmed.StartsWith(SshScheme, StringComparison.OrdinalIgnoreCase))
        {
            var authority = trimmed[SshScheme.Length..];
            var slash = authority.IndexOf('/', StringComparison.Ordinal);
            if (slash >= 0)
            {
                authority = authority[..slash];
            }

            if (authority[(authority.LastIndexOf('@') + 1)..].StartsWith('-'))
            {
                return "The host of an ssh address must not start with a dash.";
            }
        }

        return null;
    }

    /// <summary>
    ///     Determines whether an address contains <c>::</c> before its first <c>/</c>, outside any
    ///     bracketed IPv6 literal - the shape of git's remote-helper syntax.
    /// </summary>
    /// <param name="address">The trimmed address.</param>
    /// <returns><see langword="true"/> when the address could be read as <c>&lt;name&gt;::&lt;address&gt;</c>.</returns>
    /// <remarks>
    ///     Git itself only treats <c>&lt;name&gt;::</c> as a helper when the name is a letter followed
    ///     by letters, digits, <c>+</c>, <c>.</c> or <c>-</c> (so <c>foo_bar::x</c> is not one); the rule
    ///     here is deliberately wider and does not depend on git's version: any <c>::</c> in the part of
    ///     the address before the first <c>/</c> is refused. The colons of a bracketed IPv6 literal
    ///     (<c>https://[::1]/r.git</c>, <c>[::1]:repo</c>) are not counted, so those addresses stay
    ///     usable; an unclosed bracket or a bracket that holds more than an IPv6 literal is not removed.
    /// </remarks>
    private static bool ContainsHelperSeparator(string address)
    {
        // Only the text before the first slash can be a helper name
        var slash = address.IndexOf('/', StringComparison.Ordinal);
        var head = slash >= 0 ? address[..slash] : address;

        // Take out the complete IPv6 literals, then look for the separator in what is left
        var rest = new StringBuilder(head.Length);
        var position = 0;
        while (position < head.Length)
        {
            var open = head.IndexOf('[', position);
            var close = open >= 0 ? head.IndexOf(']', open + 1) : -1;
            if (close < 0 || head.AsSpan(open + 1, close - open - 1).ContainsAnyExcept(Ipv6LiteralCharacters))
            {
                rest.Append(head, position, head.Length - position);
                break;
            }

            rest.Append(head, position, open - position);
            position = close + 1;
        }

        return rest.ToString().Contains("::", StringComparison.Ordinal);
    }

    /// <summary>
    ///     Tells why a folder cannot be the destination of a clone, or that it can.
    /// </summary>
    /// <param name="destinationPath">The folder to clone into, as typed.</param>
    /// <returns>The reason, in words the user can read, or <see langword="null"/> when the folder can
    ///     be used: an absolute path whose parent folder exists and where nothing exists yet - no
    ///     folder (not even an empty one), file, link or junction.</returns>
    /// <remarks>
    ///     Reads the disk, so it must be called off the UI thread; the clone dialog runs it through the
    ///     background work runner, and <see cref="Clone"/> repeats it right before git starts because
    ///     the folder may have changed in between. Links are not followed, so a link whose target is
    ///     gone is refused too. Static and thread-safe.
    /// </remarks>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread guarded
    ///     by <see cref="BlockingCallGuard"/>; nothing was read.</exception>
    public static string? CheckCloneDestination(string? destinationPath)
    {
        BlockingCallGuard.ThrowIfGuarded("git clone destination check");

        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return "Enter the folder to clone into.";
        }

        if (!Path.IsPathFullyQualified(destinationPath))
        {
            return "The folder to clone into must be an absolute path.";
        }

        try
        {
            var destination = NormalizeFolder(destinationPath);
            var parent = Path.GetDirectoryName(destination);
            if (parent is null)
            {
                return "A repository cannot be cloned into the root of a drive; choose a folder in it.";
            }

            if (!Directory.Exists(parent))
            {
                return $"The folder '{parent}' does not exist.";
            }

            // Nothing may be there: not a folder (empty or not), a file or a link, dangling or not
            if (PathEntryExists(destination, out var attributes))
            {
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return $"'{destination}' already exists and is a link; choose a new folder name.";
                }

                return (attributes & FileAttributes.Directory) != 0
                    ? $"The folder '{destination}' already exists; choose a name that does not exist yet."
                    : $"'{destination}' already exists and is a file; choose a name that does not exist yet.";
            }

            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "The folder to clone into is not a valid path.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The folder '{destinationPath}' cannot be read.";
        }
    }

    /// <summary>
    ///     Gets the full path of a folder without a trailing separator (except for a drive root).
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The normalized full path.</returns>
    private static string NormalizeFolder(string path)
    {
        var full = Path.GetFullPath(path.Trim());
        var root = Path.GetPathRoot(full);
        return full.Length > (root?.Length ?? 0) ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
    }

    /// <summary>
    ///     Splits command output into lines, accepting both <c>\n</c> and <c>\r\n</c>.
    /// </summary>
    /// <param name="text">The output.</param>
    /// <returns>The non-empty lines.</returns>
    private static string[] SplitLines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    ///     How many times a partial clone's removal is tried: git's helper processes and anti-virus
    ///     scanners may hold a file for a moment after git was killed.
    /// </summary>
    private const int RemovalAttempts = 5;

    /// <summary>
    ///     How long to wait between two attempts to remove a partial clone.
    /// </summary>
    private static readonly TimeSpan RemovalRetryDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    ///     Removes the working folder of a clone that was killed, failed or could not be moved into place.
    /// </summary>
    /// <param name="folder">The working folder this call created.</param>
    /// <returns><see langword="null"/> when nothing is left; otherwise a sentence naming what could not
    ///     be removed, which is also logged.</returns>
    /// <remarks>
    ///     Never throws and never follows a link: a link (junction, directory or file symbolic link)
    ///     anywhere below the folder is removed as a link, without entering it or changing its target,
    ///     then the read-only attributes git sets on its object files are cleared and the rest is
    ///     deleted recursively. Retries a few times because a process git started may still hold a
    ///     file for a moment after it was killed. Only ever called with the folder
    ///     <see cref="CreateCloneWorkFolder"/> made.
    /// </remarks>
    private string? RemoveCloneWorkFolder(string folder)
    {
        Exception? failure = null;
        for (var attempt = 1; attempt <= RemovalAttempts; attempt++)
        {
            try
            {
                DeleteCloneFolder(folder);
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failure = ex;
                if (attempt < RemovalAttempts)
                {
                    Thread.Sleep(RemovalRetryDelay);
                }
            }
        }

        if (_logger.IsEnabled(LogLevel.Warning))
        {
            _logger.LogWarning(failure, "The clone working folder '{Folder}' could not be removed", folder);
        }

        return $"The partly cloned folder '{folder}' could not be removed; delete it yourself.";
    }

    /// <summary>
    ///     Deletes a clone working folder once, clearing read-only attributes first.
    /// </summary>
    /// <param name="folder">The working folder.</param>
    /// <exception cref="IOException">Thrown when something cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    private static void DeleteCloneWorkFolder(string folder)
    {
        if (!PathEntryExists(folder, out var attributes))
        {
            return;
        }

        var root = new DirectoryInfo(folder);

        // Should the working folder itself have become a link, remove the link and never look behind it
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            root.Delete();
            return;
        }

        PrepareForDelete(root);
        ClearReadOnly(root);
        root.Delete(recursive: true);
    }

    /// <summary>
    ///     Removes every link below a folder as a link and clears the read-only attribute of everything
    ///     else, so the folder can then be deleted recursively.
    /// </summary>
    /// <param name="directory">The folder; not itself a link.</param>
    /// <remarks>
    ///     Walks the folders by hand so no enumeration option can ever make it enter a link. Hidden and
    ///     system entries are included.
    /// </remarks>
    private static void PrepareForDelete(DirectoryInfo directory)
    {
        // A snapshot is taken because links are removed while walking
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var entry in directory.EnumerateFileSystemInfos("*", options).ToArray())
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                RemoveLink(entry);
            }
            else if (entry is DirectoryInfo child)
            {
                PrepareForDelete(child);
                ClearReadOnly(child);
            }
            else
            {
                ClearReadOnly(entry);
            }
        }
    }

    /// <summary>
    ///     Removes a link (junction, directory or file symbolic link) without entering it or changing
    ///     its target.
    /// </summary>
    /// <param name="link">The link.</param>
    private static void RemoveLink(FileSystemInfo link)
    {
        // Acts on the link itself, not on its target. Only Windows can clear an attribute of the link
        // itself: SetFileAttributes does not follow it. On Unix the attributes of a symbolic link read as
        // those of its target and chmod follows the link, so clearing "read-only" there would make the
        // user's read-only file writable; deleting a link needs no permission on it anyway.
        if (OperatingSystem.IsWindows())
        {
            ClearReadOnly(link);
        }

        if (link is DirectoryInfo)
        {
            // A non-recursive delete removes a junction or directory link and nothing behind it
            Directory.Delete(link.FullName, recursive: false);
        }
        else
        {
            File.Delete(link.FullName);
        }
    }

    /// <summary>
    ///     Clears the read-only attribute of a file or folder.
    /// </summary>
    /// <param name="entry">The file or folder.</param>
    private static void ClearReadOnly(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    /// <summary>
    ///     Determines whether a folder is the top folder of a Git repository: it has a <c>.git</c>
    ///     folder, or a <c>.git</c> file, directly in it.
    /// </summary>
    /// <remarks>
    ///     Exists so the launcher can refuse to track a folder that is not a repository (a
    ///     tracked repo is synced, pulled and launched as a Git working tree). A <c>.git</c> file
    ///     counts because a linked worktree and a submodule have one (it names the real git
    ///     directory); its content is not read. Deliberately does not walk up to the parent
    ///     folders as <c>git</c> itself would: a subfolder of a repository is not its top folder,
    ///     and tracking it would put the agent folders in the wrong place. Starts no git process,
    ///     so it is cheap enough to call for every folder of a multi-folder add. Static, stateless
    ///     and thread-safe; it only reads the file system.
    /// </remarks>
    /// <param name="folderPath">Absolute path of the folder to check. A folder that does not exist
    ///     (or cannot be read) is not a repository root.</param>
    /// <returns><see langword="true"/> when <c>&lt;folderPath&gt;/.git</c> exists as a folder or a
    ///     file; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="folderPath"/> is null,
    ///     empty, or whitespace.</exception>
    public static bool IsRepositoryRoot(string folderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);

        // Only the folder itself is looked at: the parents are not walked, so a subfolder of a
        // repository is not a root. Directory/File.Exists never throw; an unreadable path is false.
        var gitPath = Path.Combine(folderPath, ".git");
        return Directory.Exists(gitPath) || File.Exists(gitPath);
    }

    /// <summary>
    ///     The four known agent folders whose committed-tracking status the "committed agent
    ///     files" badge checks, per architecture.md.
    /// </summary>
    private static readonly string[] KnownAgentFolders =
    [
        ".github/agents",
        ".github/standards",
        ".github/templates",
        ".github/skills"
    ];

    /// <summary>
    ///     Runs the configured git executable with the given arguments in a repository directory,
    ///     capturing stdout/stderr, under a time limit and a cancellation token.
    /// </summary>
    /// <remarks>
    ///     A command that does not exit within <paramref name="timeout"/>, or whose
    ///     <paramref name="cancellationToken"/> is signaled while it runs, is killed together with every
    ///     process it started (git may start helpers such as a credential manager or an SSH client), so
    ///     a hung git never keeps running unnoticed or holds its caller. A command that exited but whose
    ///     output is still held open, past the limit, by a process it started after it exited is
    ///     treated the same way (see <see cref="ReadOutput"/>): the wait for the output is bounded, and
    ///     an abandoned read never blocks the caller. The blocking-call guard is consulted before
    ///     anything starts.
    /// </remarks>
    /// <param name="repositoryPath">Working directory the git process runs in.</param>
    /// <param name="timeout">How long the command may run before it is stopped.</param>
    /// <param name="cancellationToken">Stops the command when signaled.</param>
    /// <param name="arguments">Command-line arguments to pass to git; the first is the
    ///     subcommand.</param>
    /// <returns>The captured exit code and output streams.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the process fails to start (e.g.
    ///     the configured executable path does not exist).</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the command did not exit within
    ///     <paramref name="timeout"/>, or its output was still held open, past the limit, by a process
    ///     it started after it exited; it was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled before or while the command ran; a running
    ///     command was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown on a thread guarded by
    ///     <see cref="BlockingCallGuard"/>; nothing was started.</exception>
    private GitCommandResult RunGit(
        string repositoryPath, TimeSpan timeout, CancellationToken cancellationToken, params string[] arguments) =>
        RunGitCore(repositoryPath, timeout, null, arguments, cancellationToken);

    /// <summary>
    ///     Runs git like <see cref="RunGit"/>, with environment variables for this one command added on
    ///     top of the client's own.
    /// </summary>
    /// <remarks>
    ///     Everything that can reach a log or an exception message is redacted with
    ///     <see cref="SecretRedactor"/> first: the argument text (a clone URL may carry
    ///     <c>user:password@</c>), git's standard error and the operating system's error text. The value
    ///     handed back to the caller is the raw output; a caller that shows it redacts it.
    /// </remarks>
    /// <param name="repositoryPath">Working directory the git process runs in.</param>
    /// <param name="timeout">How long the command may run before it is stopped.</param>
    /// <param name="environment">Environment variables for this command (a <see langword="null"/>
    ///     value removes the variable), or <see langword="null"/> for none.</param>
    /// <param name="arguments">Command-line arguments to pass to git; the first is the
    ///     subcommand.</param>
    /// <param name="cancellationToken">Stops the command when signaled.</param>
    /// <returns>The captured exit code and output streams.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the process fails to start.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the command did not finish in time; it
    ///     was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; a running command was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown on a thread guarded by
    ///     <see cref="BlockingCallGuard"/>; nothing was started.</exception>
    private GitCommandResult RunGitCore(
        string repositoryPath,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment,
        string[] arguments,
        CancellationToken cancellationToken) =>
        RunGitCore(repositoryPath, timeout, environment, failureIsExpected: false, arguments, cancellationToken);

    /// <summary>
    ///     Runs git like the overload without <paramref name="failureIsExpected"/>, optionally treating a
    ///     non-zero exit code as an ordinary answer that is logged at Debug level instead of as a warning.
    /// </summary>
    /// <param name="repositoryPath">Working directory the git process runs in.</param>
    /// <param name="timeout">How long the command may run before it is stopped.</param>
    /// <param name="environment">Environment variables for this command, or <see langword="null"/>.</param>
    /// <param name="failureIsExpected">Whether a non-zero exit code is a normal outcome of this command
    ///     (the caller decides whether it is a real failure and logs it then).</param>
    /// <param name="arguments">Command-line arguments to pass to git; the first is the
    ///     subcommand.</param>
    /// <param name="cancellationToken">Stops the command when signaled.</param>
    /// <returns>The captured exit code and output streams.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="repositoryPath"/> is null,
    ///     empty, or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the process fails to start.</exception>
    /// <exception cref="GitCommandTimeoutException">Thrown when the command did not finish in time; it
    ///     was stopped.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; a running command was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown on a thread guarded by
    ///     <see cref="BlockingCallGuard"/>; nothing was started.</exception>
    private GitCommandResult RunGitCore(
        string repositoryPath,
        TimeSpan timeout,
        IReadOnlyDictionary<string, string?>? environment,
        bool failureIsExpected,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        // Refuse before anything starts: a git process must never be waited for on a guarded thread
        BlockingCallGuard.ThrowIfGuarded($"git {arguments[0]}");
        cancellationToken.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo(_gitExecutablePath)
        {
            WorkingDirectory = repositoryPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8WithoutBom,
            StandardErrorEncoding = Utf8WithoutBom,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // The policy of every command first, then the client's own variables, then this command's
        ApplyBaseEnvironment(startInfo.Environment);
        ApplyEnvironment(startInfo, _extraEnvironment);
        ApplyEnvironment(startInfo, environment);

        // Logged before the process starts so a crash/hang mid-invocation still leaves a record
        // of exactly what was about to run and where - the key data point missing from prior
        // occurrences of the intermittent exit-code -1 failure. Lazily computed so the join is
        // only ever performed once, and only if some enabled log statement actually needs it.
        // Redacted: a clone URL may carry credentials (user:password@host) that must never be logged.
        var argumentsText = new Lazy<string>(() => SecretRedactor.Redact(string.Join(' ', arguments)));
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug(
                "Starting git process '{GitExecutable}' with arguments '{Arguments}' in working directory '{WorkingDirectory}'",
                _gitExecutablePath, argumentsText.Value, repositoryPath);
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var process = Process.Start(startInfo)
                                 ?? throw new InvalidOperationException(
                                     $"Failed to start git executable '{_gitExecutablePath}'.");

            // Read output asynchronously to avoid deadlock from full stdout/stderr buffers
            var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

            // Wait for the exit within the limit; a cancellation kills the process tree, which ends
            // the wait at once
            bool exited;
            using (cancellationToken.Register(() => TryKillProcessTree(process)))
            {
                exited = process.WaitForExit(timeout);
            }

            stopwatch.Stop();
            if (!exited)
            {
                StopTimedOutProcess(process, argumentsText.Value, timeout);

                // A cancel asked for first wins, even when killing the process outlasted the limit
                cancellationToken.ThrowIfCancellationRequested();
                throw new GitCommandTimeoutException(
                    $"'git {arguments[0]}' did not finish within {timeout.TotalSeconds:0.###} seconds and was stopped.",
                    timeout);
            }

            // Canceled while it ran: the process was killed, so its output means nothing
            cancellationToken.ThrowIfCancellationRequested();

            // A long WaitForExit points at a hung/slow process rather than a fast failure -
            // exactly the ambiguity the flaky-test investigation could not previously resolve.
            if (stopwatch.Elapsed > SlowExitWarningThreshold && _logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(
                    "git process '{GitExecutable} {Arguments}' took an unexpectedly long {ElapsedMilliseconds}ms to exit",
                    _gitExecutablePath, argumentsText.Value, stopwatch.ElapsedMilliseconds);
            }

            var (stdout, stderr) = ReadOutput(
                process, stdoutTask, stderrTask, stopwatch.Elapsed, timeout, argumentsText.Value, arguments[0], cancellationToken);

            LogCompletedProcess(process.ExitCode, stderr, stopwatch.ElapsedMilliseconds, failureIsExpected, argumentsText);

            return new GitCommandResult(process.ExitCode, stdout, stderr);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            stopwatch.Stop();

            // NativeErrorCode is the actual OS error code behind a Win32Exception - identified in
            // the prior investigation as critical missing diagnostic data (only "-1" was ever
            // observed, with no underlying Win32/IO detail).
            var nativeErrorCode = ex is Win32Exception win32Exception
                ? win32Exception.NativeErrorCode
                : (int?)null;

            if (_logger.IsEnabled(LogLevel.Error))
            {
                _logger.LogError(
                    ex,
                    "Failed to run '{GitExecutable} {Arguments}' after {ElapsedMilliseconds}ms (Win32 NativeErrorCode={NativeErrorCode})",
                    _gitExecutablePath, argumentsText.Value, stopwatch.ElapsedMilliseconds, nativeErrorCode);
            }

            throw new InvalidOperationException(
                $"Failed to run '{_gitExecutablePath} {argumentsText.Value}': {SecretRedactor.Redact(ex.Message)}", ex);
        }
    }

    /// <summary>
    ///     Logs how a git process ended: an Information record of the exit, and a record of a non-zero
    ///     exit code with git's redacted standard error.
    /// </summary>
    /// <remarks>
    ///     Extracted from <c>RunGitCore</c>
    ///     to keep the exit logging apart from the process control. The arguments text is passed lazily
    ///     so it is still only built when an enabled log statement needs it; the standard error is
    ///     redacted because git may echo a URL with credentials. An expected failure (a normal answer the
    ///     caller interprets) is logged at Debug level instead of Warning.
    /// </remarks>
    /// <param name="exitCode">The exit code of the process.</param>
    /// <param name="standardError">The captured standard error (raw; redacted here before logging).</param>
    /// <param name="elapsedMilliseconds">How long the process ran.</param>
    /// <param name="failureIsExpected">Whether a non-zero exit code is a normal outcome of this command.</param>
    /// <param name="argumentsText">The lazily computed, redacted argument text.</param>
    private void LogCompletedProcess(
        int exitCode, string standardError, long elapsedMilliseconds, bool failureIsExpected, Lazy<string> argumentsText)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation(
                "git process '{GitExecutable} {Arguments}' exited with code {ExitCode} after {ElapsedMilliseconds}ms",
                _gitExecutablePath, argumentsText.Value, exitCode, elapsedMilliseconds);
        }

        if (exitCode == 0)
        {
            return;
        }

        // An expected failure (a normal answer the caller interprets) is only a debug detail
        var level = failureIsExpected ? LogLevel.Debug : LogLevel.Warning;
        if (_logger.IsEnabled(level))
        {
            _logger.Log(
                level,
                "git process '{GitExecutable} {Arguments}' failed with exit code {ExitCode}; stderr: {StandardError}",
                _gitExecutablePath, argumentsText.Value, exitCode, SecretRedactor.Redact(standardError));
        }
    }

    /// <summary>
    ///     Applies the environment policy every git command of this client runs under to a process's
    ///     environment.
    /// </summary>
    /// <param name="environment">The child's environment, initially a copy of ours.</param>
    /// <remarks>
    ///     Removes the variables that trace git's traffic (<c>GIT_TRACE*</c>, <c>GIT_CURL_VERBOSE</c>:
    ///     they could carry an Authorization header into a message) and the ones that redirect which
    ///     repository, index, object store or git programs a command works with (<c>GIT_DIR</c>,
    ///     <c>GIT_WORK_TREE</c>, <c>GIT_EXEC_PATH</c>, <c>GIT_CEILING_DIRECTORIES</c>...), so that a
    ///     command always works on the folder it was started in. The list is the one
    ///     <see cref="GitRemoteClient"/> uses (<see cref="GitRemoteClient.IsRemovedVariable"/>) plus
    ///     <c>GIT_CEILING_DIRECTORIES</c>. Sets <c>GIT_TERMINAL_PROMPT=0</c>, because no terminal exists
    ///     to ask in. Deliberately leaves the user's sign-in and transport settings alone
    ///     (<c>GCM_INTERACTIVE</c>, <c>GIT_ASKPASS</c>, <c>SSH_ASKPASS</c>, <c>GIT_SSH</c>,
    ///     <c>GIT_SSH_COMMAND</c>) so a credential helper may show its own window and an ssh key agent
    ///     keeps working, and leaves the language (<c>LC_ALL</c>) alone so git's messages stay in the
    ///     user's language. Pure apart from changing <paramref name="environment"/>.
    /// </remarks>
    internal static void ApplyBaseEnvironment(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        foreach (var key in environment.Keys
                     .Where(key => GitRemoteClient.IsRemovedVariable(key) ||
                                   key.Equals(CeilingDirectoriesVariable, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            environment.Remove(key);
        }

        environment["GIT_TERMINAL_PROMPT"] = "0";
    }

    /// <summary>
    ///     Applies environment variables to a process about to start.
    /// </summary>
    /// <param name="startInfo">The process start information.</param>
    /// <param name="environment">The variables (a <see langword="null"/> value removes the variable),
    ///     or <see langword="null"/> for none.</param>
    private static void ApplyEnvironment(ProcessStartInfo startInfo, IReadOnlyDictionary<string, string?>? environment)
    {
        if (environment is null)
        {
            return;
        }

        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }
    }

    /// <summary>
    ///     Collects the output of a git process that has exited, waiting a bounded time for its output
    ///     streams to close.
    /// </summary>
    /// <remarks>
    ///     The streams normally close when git exits. A process git started (a credential helper, an
    ///     SSH client, a background maintenance job) that inherited them keeps them open after git
    ///     exited, so the wait is bounded: by what is left of <paramref name="timeout"/>, but at least
    ///     the stop time (<see cref="GitClientTimeouts.Stop"/>), so a git that exits at the very end of
    ///     its limit still gets to hand over its output. When the streams are still open after that,
    ///     everything git started is killed (best effort: on Windows the processes git started can
    ///     still be found after it exited; elsewhere they were handed to another parent and may
    ///     survive), the reads are abandoned (their faults are observed, so they are never reported as
    ///     unobserved) and the command is reported as timed out. An abandoned read never blocks the
    ///     caller.
    /// </remarks>
    /// <param name="process">The git process; has exited.</param>
    /// <param name="stdoutTask">The read of its standard output.</param>
    /// <param name="stderrTask">The read of its standard error.</param>
    /// <param name="elapsed">How long the command has run so far.</param>
    /// <param name="timeout">The command's time limit.</param>
    /// <param name="argumentsText">The command's arguments, for the log.</param>
    /// <param name="subcommand">The git subcommand, for the exception message.</param>
    /// <param name="cancellationToken">Stops waiting when signaled.</param>
    /// <returns>The standard output and standard error text.</returns>
    /// <exception cref="GitCommandTimeoutException">Thrown when the output was still held open past
    ///     the bound.</exception>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled while waiting.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "A private helper split out of RunGitCore: its inputs are the process, its two output reads and the values for the log and the timeout message, all of which only RunGitCore has; a parameter type used by this one call would only move the list.")]
    private (string Stdout, string Stderr) ReadOutput(
        Process process,
        Task<string> stdoutTask,
        Task<string> stderrTask,
        TimeSpan elapsed,
        TimeSpan timeout,
        string argumentsText,
        string subcommand,
        CancellationToken cancellationToken)
    {
        // What is left of the limit, but never less than the stop time
        var readLimit = timeout - elapsed;
        if (readLimit < _timeouts.Stop)
        {
            readLimit = _timeouts.Stop;
        }

        var outputs = Task.WhenAll(stdoutTask, stderrTask);
        Task[] waited = [outputs];
        try
        {
            // WaitAny never throws for a faulted read; the read's own exception is rethrown below
            if (Task.WaitAny(waited, (int)Math.Ceiling(readLimit.TotalMilliseconds), cancellationToken) == 0)
            {
                return (stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
            }
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTreeAfterExit(process);
            ObserveAbandoned(outputs);
            throw;
        }

        // Still held open by a process git started: stop it (best effort), give the reads a bounded
        // moment to end, and abandon them
        TryKillProcessTreeAfterExit(process);
        Task.WaitAny(waited, _timeouts.Stop);
        ObserveAbandoned(outputs);
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            _logger.LogWarning(
                "git process '{GitExecutable} {Arguments}' exited, but its output was still held open by a process it started after {TimeoutSeconds}s; stopped waiting",
                _gitExecutablePath, argumentsText, readLimit.TotalSeconds);
        }

        throw new GitCommandTimeoutException(
            $"'git {subcommand}' did not finish within {timeout.TotalSeconds:0.###} seconds and was stopped.",
            timeout);
    }

    /// <summary>
    ///     Observes the fault of an abandoned output read whenever it ends, so it is never reported as
    ///     an unobserved task exception.
    /// </summary>
    /// <param name="outputs">The abandoned reads.</param>
    private static void ObserveAbandoned(Task outputs) =>
        outputs.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    /// <summary>
    ///     Stops a git process that outlived its time limit: kills it and everything it started, waits
    ///     a bounded time for it to end, and logs what happened.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="argumentsText">The command's arguments, for the log.</param>
    /// <param name="timeout">The limit it exceeded, for the log.</param>
    private void StopTimedOutProcess(Process process, string argumentsText, TimeSpan timeout)
    {
        TryKillProcessTree(process);

        // The kill is asynchronous; wait (bounded) so the process is normally gone when the caller
        // hears about the timeout
        var ended = TryWaitForExit(process, _timeouts.Stop);
        if (_logger.IsEnabled(LogLevel.Warning))
        {
            _logger.LogWarning(
                "git process '{GitExecutable} {Arguments}' did not finish within {TimeoutSeconds}s and was stopped (ended: {Ended})",
                _gitExecutablePath, argumentsText, timeout.TotalSeconds, ended);
        }
    }

    /// <summary>
    ///     Kills every process a git process that has already exited started, as far as they can still
    ///     be found.
    /// </summary>
    /// <remarks>
    ///     Best effort, and never throws. Unlike <see cref="TryKillProcessTree"/> it does not skip a
    ///     process that has exited: on Windows the handle still held keeps the process's identity, so
    ///     the processes it started can still be found and killed; elsewhere they were handed to
    ///     another parent when it exited and may survive.
    /// </remarks>
    /// <param name="process">The process.</param>
    private static void TryKillProcessTreeAfterExit(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // Nothing could be found or killed; the bounded wait that follows does not depend on it
        }
    }

    /// <summary>
    ///     Kills a process and every process it started, ignoring a process that has already ended.
    /// </summary>
    /// <remarks>
    ///     Called from a cancellation callback too, so it never throws: whether the process really
    ///     ended is decided by the wait that follows, not by the kill.
    /// </remarks>
    /// <param name="process">The process.</param>
    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // The process ended between the check and the kill, or could not be killed; the wait
            // that follows tells which
        }
    }

    /// <summary>
    ///     Waits a bounded time for a process to end.
    /// </summary>
    /// <param name="process">The process.</param>
    /// <param name="limit">How long to wait.</param>
    /// <returns><see langword="true"/> when the process has ended.</returns>
    private static bool TryWaitForExit(Process process, TimeSpan limit)
    {
        try
        {
            return process.WaitForExit(limit);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // No process is associated any more: there is nothing left to wait for
            return true;
        }
    }
}
