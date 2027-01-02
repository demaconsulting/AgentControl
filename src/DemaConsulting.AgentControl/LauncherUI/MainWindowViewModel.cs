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

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.AgentToolLauncher;
using DemaConsulting.AgentControl.GitIntegration;
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.PackageCredentials;
using DemaConsulting.AgentControl.RepoConfig;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Startup;
using DemaConsulting.AgentControl.UpdateCheck;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     What became of a folder that was asked to be added to the repo list (see
///     <see cref="MainWindowViewModel.EnqueueAddReposAsync"/>).
/// </summary>
internal enum AddRepoResult
{
    /// <summary>
    ///     The repo was added as a new entry (in the requested group, if one was given).
    /// </summary>
    Added,

    /// <summary>
    ///     The repo was already listed, and its existing entry was moved into the requested group.
    /// </summary>
    MovedExisting,

    /// <summary>
    ///     The repo is already listed and no group was requested, so nothing changed.
    /// </summary>
    AlreadyListed,

    /// <summary>
    ///     The folder does not exist.
    /// </summary>
    Missing,

    /// <summary>
    ///     The path is not the top folder of a Git repository (it has no <c>.git</c> folder or file
    ///     directly in it), or it is a file rather than a folder; nothing was added.
    /// </summary>
    NotAGitRepository,

    /// <summary>
    ///     The repo could not be added because the settings could not be saved; nothing changed.
    /// </summary>
    SaveFailed
}

/// <summary>
///     What became of one folder of a multi-folder add (see <see cref="MainWindowViewModel.EnqueueAddReposAsync"/>).
/// </summary>
/// <param name="Path">The folder's path, as it was given.</param>
/// <param name="Result">What became of it.</param>
/// <param name="Problem">For <see cref="AddRepoResult.SaveFailed"/>, the reason the settings could not
///     be saved, safe to show (secrets redacted); otherwise <see langword="null"/>.</param>
internal sealed record AddRepoOutcome(string Path, AddRepoResult Result, string? Problem = null);

/// <summary>
///     What a folder that was asked to be added turned out to be, as read from the file system (see
///     <see cref="MainWindowViewModel.InspectFolder"/>).
/// </summary>
internal enum RepoFolderKind
{
    /// <summary>
    ///     Nothing exists at the path.
    /// </summary>
    Missing,

    /// <summary>
    ///     A file exists at the path (a dropped file), not a folder.
    /// </summary>
    NotAFolder,

    /// <summary>
    ///     A folder that is not the top folder of a Git repository.
    /// </summary>
    NotAGitRepositoryRoot,

    /// <summary>
    ///     The top folder of a Git repository.
    /// </summary>
    GitRoot
}

/// <summary>
///     What the background part of an add learned about one folder; immutable, so it can be handed
///     from a worker thread to the UI thread, where the add is committed.
/// </summary>
/// <param name="Path">The folder's path, as it was given.</param>
/// <param name="NormalizedPath">The folder's path in its normalized form (see
///     <see cref="MainWindowViewModel.NormalizeRepoPath"/>), the form a new entry is stored in.</param>
/// <param name="Kind">What the folder is.</param>
/// <param name="ListedAtStart">Whether the repo was already listed when the add started; such a repo
///     is never subject to the Git check's facts, so its cheap facts were not read.</param>
/// <param name="Cheap">The cheap-refresh facts of a Git repository root that was not listed (its pin,
///     branch and committed-files answer), or <see langword="null"/> when not read.</param>
internal sealed record RepoFolderFacts(
    string Path, string NormalizedPath, RepoFolderKind Kind, bool ListedAtStart, RepoCheapFacts? Cheap);

/// <summary>
///     How far a background add has got: how many of its folders have been checked.
/// </summary>
/// <param name="Completed">How many folders have been checked so far.</param>
/// <param name="Total">How many folders the add checks.</param>
internal readonly record struct AddReposProgress(int Completed, int Total);

/// <summary>
///     What became of a background add (see <see cref="MainWindowViewModel.AddReposAsync"/>).
/// </summary>
/// <param name="Outcomes">One outcome per distinct, non-blank folder, in the order given; empty when
///     the add was canceled.</param>
/// <param name="Canceled">Whether the add was canceled before anything was saved or added.</param>
internal sealed record AddReposBatchResult(IReadOnlyList<AddRepoOutcome> Outcomes, bool Canceled);

/// <summary>
///     How a clone ended (see <see cref="MainWindowViewModel.CloneRepositoryAsync"/>).
/// </summary>
internal enum CloneRepositoryOutcome
{
    /// <summary>The repository was cloned and its card was added.</summary>
    Added,

    /// <summary>The repository was cloned but its card was not added (the add was canceled, refused
    ///     or could not be saved); the folder is still on disk.</summary>
    ClonedNotAdded,

    /// <summary>Git could not clone the repository; nothing was added.</summary>
    Failed,

    /// <summary>The clone was canceled (or the window closed); nothing was added. The partial folder
    ///     was removed, or - when it could not be - the notice names what remains.</summary>
    Canceled,

    /// <summary>The clone was not started because another clone, or another operation that can be
    ///     canceled (an add), is still running; one runs at a time.</summary>
    Refused
}

/// <summary>
///     What became of a clone and what the user needs to be told about it.
/// </summary>
/// <param name="Outcome">How the clone ended.</param>
/// <param name="Notice">The message for the user, or <see langword="null"/> when there is nothing to
///     tell (the repository was cloned and added, or the user canceled and nothing was left behind).</param>
internal sealed record CloneRepositoryResult(CloneRepositoryOutcome Outcome, string? Notice);

/// <summary>
///     Carries the question the view asks when the settings could not be saved while repos were being
///     added - try saving again, or discard the add - and carries the answer back.
/// </summary>
/// <remarks>
///     Raised by <see cref="MainWindowViewModel.AddSaveFailed"/>. The add waits for
///     <see cref="Answer"/>; nothing of the add has been applied at that point, so Discard needs no
///     undo. The message is written for the user. The first answer wins; later calls to
///     <see cref="Respond"/> are ignored. Thread-safe.
/// </remarks>
internal sealed class SettingsSaveRetryRequest
{
    /// <summary>
    ///     Completes with the user's answer; runs continuations asynchronously so answering from the
    ///     view never runs the add inside the dialog's close handling.
    /// </summary>
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    ///     Initializes a request.
    /// </summary>
    /// <param name="message">The complete question to show: what failed, why, and what Retry and
    ///     Discard do. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="message"/> is
    ///     <see langword="null"/>.</exception>
    public SettingsSaveRetryRequest(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Message = message;
    }

    /// <summary>
    ///     Gets the complete question to show the user.
    /// </summary>
    public string Message { get; }

    /// <summary>
    ///     Gets the task that completes with <see langword="true"/> for Retry and
    ///     <see langword="false"/> for Discard (or when the question could not be shown).
    /// </summary>
    public Task<bool> Answer => _answer.Task;

    /// <summary>
    ///     Records the user's answer.
    /// </summary>
    /// <param name="retry"><see langword="true"/> to try saving again; <see langword="false"/> to
    ///     discard the add.</param>
    public void Respond(bool retry) => _answer.TrySetResult(retry);
}

/// <summary>
///     The two ways the "Move" items of a group header's menu change the group's place in the list.
/// </summary>
internal enum RepoGroupMove
{
    /// <summary>
    ///     One place towards the top of the list (never above Favorites).
    /// </summary>
    Up,

    /// <summary>
    ///     One place towards the bottom of the list (never below Ungrouped).
    /// </summary>
    Down
}

/// <summary>
///     Where a dragged group header is dropped: next to another of the user's groups, or inside it.
/// </summary>
/// <param name="GroupName">The group whose header the dragged one is dropped on.</param>
/// <param name="InsertBefore"><see langword="true"/> to put the dragged group before
///     <paramref name="GroupName"/> (the upper third of its header), <see langword="false"/> after it
///     (the lower third). The dragged group becomes a sibling of <paramref name="GroupName"/>, so it
///     leaves the group it was in when that is another one. Ignored when <paramref name="Inside"/> is
///     set.</param>
/// <param name="Inside"><see langword="true"/> to put the dragged group inside
///     <paramref name="GroupName"/>, as its last subgroup (the middle third of the header).</param>
internal sealed record GroupDropTarget(string GroupName, bool InsertBefore, bool Inside = false);

/// <summary>
///     How a click on a group header (with a modifier key) changes the selection of groups.
/// </summary>
internal enum GroupSelectionMode
{
    /// <summary>
    ///     Ctrl+click: the clicked group is added to the selection, or taken out when it is selected; it
    ///     becomes the anchor of later range selections.
    /// </summary>
    Toggle,

    /// <summary>
    ///     Shift+click: the selection becomes the groups between the anchor and the clicked group
    ///     (both included), counting the group headers only; the anchor stays.
    /// </summary>
    Range,

    /// <summary>
    ///     Ctrl+Shift+click: the groups between the anchor and the clicked group are added to the selection;
    ///     the anchor stays.
    /// </summary>
    AddRange
}

/// <summary>
///     What is in a group, for the confirmations of the two ways of deleting it.
/// </summary>
/// <param name="Name">The group's name as stored (its own spelling, whatever letter case was asked
///     for); the name asked for when the group does not exist.</param>
/// <param name="DirectRepoCount">The repos whose group it is, favorites included (a favorite keeps its
///     group, though it is listed under Favorites).</param>
/// <param name="DirectSubgroupCount">The groups directly inside it.</param>
/// <param name="RepoCount">The repos in it and in every group inside it, favorites included.</param>
/// <param name="SubgroupCount">The groups inside it, however deeply.</param>
/// <param name="FavoriteCount">How many of the <paramref name="RepoCount"/> repos are favorites.</param>
/// <param name="DirectFavoriteCount">How many of the <paramref name="DirectRepoCount"/> repos are
///     favorites.</param>
internal readonly record struct GroupContents(
    string Name,
    int DirectRepoCount,
    int DirectSubgroupCount,
    int RepoCount,
    int SubgroupCount,
    int FavoriteCount,
    int DirectFavoriteCount)
{
    /// <summary>
    ///     Gets a value indicating whether the group has no repo and no group inside it, so there is
    ///     nothing to keep or to delete with it.
    /// </summary>
    public bool IsEmpty => RepoCount == 0 && SubgroupCount == 0;
}

/// <summary>
///     The four ways the "Move" items of a card's menu change a repo's place within its section.
/// </summary>
internal enum RepoMove
{
    /// <summary>
    ///     To the first place of the repo's section.
    /// </summary>
    Top,

    /// <summary>
    ///     One place towards the top of the repo's section.
    /// </summary>
    Up,

    /// <summary>
    ///     One place towards the bottom of the repo's section.
    /// </summary>
    Down,

    /// <summary>
    ///     To the last place of the repo's section.
    /// </summary>
    Bottom
}

/// <summary>
///     Where a dragged card is dropped: a section (a group, Favorites or Ungrouped) and a place in
///     it, given as a card of that section to insert next to or, for a section header, "the end".
/// </summary>
/// <param name="Kind">The kind of the target section.</param>
/// <param name="Name">The target section's display name (a group's name, or the built-in
///     <see cref="RepoGroupName.FavoritesName"/>/<see cref="RepoGroupName.UngroupedName"/>).</param>
/// <param name="Anchor">The card of the target section to insert next to, or <see langword="null"/>
///     for the end of the section (a drop on its header).</param>
/// <param name="InsertBefore"><see langword="true"/> to insert before <paramref name="Anchor"/>,
///     <see langword="false"/> to insert after it; ignored when there is no anchor.</param>
internal sealed record RepoDropTarget(RepoGroupKind Kind, string Name, RepoCardViewModel? Anchor, bool InsertBefore)
{
    /// <summary>
    ///     Creates the target for a drop on a section's header: the end of that section.
    /// </summary>
    /// <param name="header">The header the card was dropped on.</param>
    /// <returns>The target.</returns>
    public static RepoDropTarget ForHeader(RepoGroupHeaderViewModel header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return new RepoDropTarget(header.Kind, header.Name, null, false);
    }

    /// <summary>
    ///     Creates the target for a drop on a card: just before or after it, in its section.
    /// </summary>
    /// <param name="anchor">The card that was dropped on.</param>
    /// <param name="insertBefore"><see langword="true"/> for the upper half of the card,
    ///     <see langword="false"/> for the lower half.</param>
    /// <param name="kind">The kind of the anchor's section.</param>
    /// <param name="name">The anchor's section's display name.</param>
    /// <returns>The target.</returns>
    public static RepoDropTarget ForCard(RepoCardViewModel anchor, bool insertBefore, RepoGroupKind kind, string name)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return new RepoDropTarget(kind, name, anchor, insertBefore);
    }
}

/// <summary>
///     View model for the main launcher window: owns the user-ordered repo list and the settings///     persistence lifecycle.
/// </summary>
/// <remarks>
///     Window-management concerns (opening <c>SettingsWindow</c>/<c>ReleaseNotesViewer</c>,
///     showing folder-browse dialogs) are intentionally left to <c>MainWindow</c>'s code-behind,
///     since they require live Avalonia <c>Window</c>/<c>IStorageProvider</c> instances that
///     cannot be constructed in a headless unit test; every other behavior (recent-repo list
///     population, upgrade-badge/pull-eligibility state, settings round-tripping) lives here so
///     it can be tested directly. Not thread-safe; every member is expected to be called from
///     the UI thread.
/// </remarks>
internal sealed class MainWindowViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    ///     The most upgrade checks that read package sources at the same time, across every check that
    ///     runs (startup, added repos, after Settings, the periodic round); see
    ///     <see cref="_upgradeCheckSlots"/>.
    /// </summary>
    private const int MaxConcurrentUpgradeChecks = 4;

    /// <summary>
    ///     The one limit every background upgrade check shares, so overlapping checks (the startup
    ///     check, an added repo's, the one after Settings closed and a periodic round) never read more
    ///     than <see cref="MaxConcurrentUpgradeChecks"/> package sources at once between them. Never
    ///     disposed: a check that is still unwinding when the window closes may release its slot.
    /// </summary>
    private readonly SemaphoreSlim _upgradeCheckSlots = new(MaxConcurrentUpgradeChecks);

    /// <summary>
    ///     The longest the window's closing waits for the settings that are not written yet (see
    ///     <see cref="Dispose"/>).
    /// </summary>
    /// <remarks>
    ///     A write normally takes milliseconds; a file locked by another process is given up after
    ///     about a second (see <see cref="SettingsStore.ReplaceMaxAttempts"/>). Five seconds covers a
    ///     confirmed write that is still running at the close and the close's own write after it, each
    ///     on a held file, without keeping a closed window's process alive for long. A write still
    ///     running after it means the disk itself is not answering, which waiting longer does not
    ///     cure.
    /// </remarks>
    internal static readonly TimeSpan SettingsFlushTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The longest the window's closing waits for the clones that run to stop git and remove their
    ///     partial folders.
    /// </summary>
    /// <remarks>
    ///     Stopping git and removing a folder take well under a second; a folder held open by another
    ///     process is retried for a few seconds at most (see <see cref="GitClient.Clone"/>). Five
    ///     seconds lets that finish without keeping a closed window's process alive for long.
    /// </remarks>
    internal static readonly TimeSpan CloneStopTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The longest the window's closing waits for a clone's cleanup: <see cref="CloneStopTimeout"/>
    ///     unless a test supplied another (see the constructor).
    /// </summary>
    private readonly TimeSpan _cloneStopTimeout;

    /// <summary>
    ///     The longest the window's closing waits for the settings that are not written yet:
    ///     <see cref="SettingsFlushTimeout"/> unless a test supplied a shorter one (see the
    ///     constructor).
    /// </summary>
    private readonly TimeSpan _settingsFlushTimeout;

    /// <summary>
    ///     Writes the settings in the background, one write at a time, the latest state winning; every
    ///     settings save of the window goes through it, so none runs on the UI thread. See the
    ///     constructor.
    /// </summary>
    // codeql[cs/missed-using-statement] A field, not a local: it lives as long as the view model, which disposes it in its own Dispose
    private readonly SettingsWriter _settingsWriter;

    /// <summary>
    ///     The last settings snapshot <see cref="_settingsWriter"/> wrote, or the settings as they were
    ///     when the view model was created while nothing was written yet: what the settings file is
    ///     known to hold, against which the close logs what it could not write (see
    ///     <see cref="Dispose"/>). Set on the writing thread, read with <see cref="Volatile"/>.
    /// </summary>
    private AppSettings _lastWrittenSettings;

    /// <summary>
    ///     The confirmed saves (an add, the Settings window's Save) that are running, oldest first; while
    ///     any is, a change made in the window is not handed to <see cref="_settingsWriter"/> but
    ///     remembered in <see cref="_saveDeferred"/> (see <see cref="ScheduleSettingsSave"/>). The close
    ///     (see <see cref="Dispose"/>) writes the changes made meanwhile after their writes have ended,
    ///     together with the change of each one whose write succeeded.
    /// </summary>
    private readonly List<RunningConfirmedSave> _runningConfirmedSaves = [];

    /// <summary>
    ///     Whether the live settings hold something that has to be written once the confirmed saves
    ///     that are running have ended: a change made while they ran, or a confirmed save that ended
    ///     while another one still ran (see <see cref="SaveConfirmedAsync"/>). Used only while the
    ///     window is open, so that a confirmed save with no other change costs one write; the close
    ///     never reads it, because it always writes the intended state last (see
    ///     <see cref="Dispose"/>).
    /// </summary>
    private bool _saveDeferred;

    /// <summary>
    ///     Logs what cannot be shown once the window has closed (settings that could not be written
    ///     at the close), through a <see cref="SecretRedactingLogger"/>, so a failure logged with its
    ///     exception carries no secret.
    /// </summary>
    private static readonly ILogger Logger = new SecretRedactingLogger(AppLogging.Factory.CreateLogger<MainWindowViewModel>());

    /// <summary>
    ///     Runs the blocking reads of adds and refreshes off the UI thread; see the constructor.
    /// </summary>
    private readonly IBackgroundWorkRunner _backgroundWork;

    /// <summary>
    ///     Bounds how many card pictures are looked up and decoded at once, shared by every card
    ///     this window creates, so adding many repos queues the pictures.
    /// </summary>
    private readonly RepoImageLoadLimiter _imageLimiter = new();

    /// <summary>
    ///     The one queue every lazy repo-state read goes through - the folder checks of adds, the
    ///     cards' refresh after a settings save and the working-tree checks of the cards shown - so only
    ///     a few git processes run at once; see the constructor.
    /// </summary>
    private readonly RepoRefreshQueue _refreshQueue;

    /// <summary>
    ///     Whether <see cref="_refreshQueue"/> was created here (none was supplied), so
    ///     <see cref="Dispose"/> shuts it down.
    /// </summary>
    private readonly bool _ownsRefreshQueue;

    /// <summary>
    ///     The time limits of every git command the cards and adds run, or <see langword="null"/> for
    ///     <see cref="GitClientTimeouts.Default"/>; see the constructor.
    /// </summary>
    private readonly GitClientTimeouts? _gitTimeouts;

    /// <summary>
    ///     The global progress operation that shows the refresh queue's current wave, or
    ///     <see langword="null"/> while no wave runs.
    /// </summary>
    private GlobalProgressOperation? _refreshProgress;

    /// <summary>
    ///     The adds that are running or queued and share one Cancel and one progress operation, or
    ///     <see langword="null"/> when none is (see <see cref="EnqueueAddReposAsync"/>).
    /// </summary>
    private AddQueueSession? _addSession;

    /// <summary>
    ///     Identifies the most recent card refresh started by <see cref="ApplySettingsAsync"/>, so an older
    ///     one that is still running does not update the list or start the upgrade check after it.
    /// </summary>
    private int _settingsRefreshGeneration;

    /// <summary>
    ///     How often the periodic background upgrade re-check runs by default: the lifetime of a
    ///     cached listing, so no card's upgrade badge is older than the listing it was derived from
    ///     is allowed to be.
    /// </summary>
    internal static readonly TimeSpan DefaultUpgradeRecheckInterval = PackageVersionCache.EntryLifetime;

    /// <summary>
    ///     Builds the registry of configured sources for every card, or <see langword="null"/> for
    ///     the real providers; see the constructor.
    /// </summary>
    private readonly Func<AppSettings, PackageSourceRegistry>? _registryFactory;

    /// <summary>
    ///     Starts the agent-tool process for every card, or <see langword="null"/> for the real
    ///     one; see the constructor.
    /// </summary>
    private readonly IAgentToolProcessStarter? _processStarter;

    /// <summary>
    ///     Detects the shell for every card's launch, or <see langword="null"/> for a real
    ///     detector; see the constructor.
    /// </summary>
    private readonly ShellDetector? _shellDetector;

    /// <summary>
    ///     The clock that drives the periodic upgrade re-check (and dates the package-version
    ///     cache's entries).
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     How often the periodic upgrade re-check runs.
    /// </summary>
    private readonly TimeSpan _upgradeRecheckInterval;

    /// <summary>
    ///     The timer that triggers the periodic upgrade re-check, or <see langword="null"/> when it
    ///     is not running (not started yet, or this view model was disposed).
    /// </summary>
    private ITimer? _recheckTimer;

    /// <summary>
    ///     Cancels the periodic re-check round that is running, or <see langword="null"/> when none is.
    /// </summary>
    private CancellationTokenSource? _recheckCancellation;

    /// <summary>
    ///     Runs an action on the UI thread; the periodic timer fires on a thread-pool thread, and
    ///     every property this view model's cards expose is updated on the UI thread.
    /// </summary>
    private Action<Action>? _runOnUiThread;

    /// <summary>
    ///     Whether this view model was disposed, after which no re-check starts.
    /// </summary>
    private bool _disposed;

    /// <summary>
    ///     The task of the close's waits, or <see langword="null"/> before the close (see
    ///     <see cref="CloseAsync"/>); makes closing, and disposing after closing, happen once.
    /// </summary>
    private Task? _closeTask;

    /// <summary>
    ///     The synchronization context that was current when this view model was created - the UI
    ///     thread's, for the application's view model - or <see langword="null"/> when there was none
    ///     (a view model built outside a UI); the close must start on it (see <see cref="CloseAsync"/>).
    /// </summary>
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    /// <summary>
    ///     Cancels the background upgrade check started by the most recent
    ///     <see cref="BeginUpgradeRefresh()"/>, or <see langword="null"/> before the first one.
    /// </summary>
    private CancellationTokenSource? _refreshCancellation;

    /// <summary>
    ///     How many launch-time (or settings-change, or added-repo) upgrade checks are still running,
    ///     superseded and canceled ones included until they have unwound, and the group Refreshes and
    ///     group Switch branches running (<see cref="BeginSharedSourceReads"/>). A periodic round
    ///     does not start while this is above zero.
    /// </summary>
    private int _launchChecksInFlight;

    /// <summary>
    ///     The failure memos of the background checks that are running (periodic rounds, launch-style
    ///     checks, group Refreshes and group Switch branches, superseded ones included until they have unwound), so that a
    ///     Settings save (<see cref="AdoptSettings"/>) or closing Settings without saving
    ///     (<see cref="RecheckAfterSettingsClosed"/>) can make them forget the failures they recorded
    ///     before a sign-in, a returned connection or a changed source. Guarded by
    ///     <see cref="_activeFailureMemosLock"/>.
    /// </summary>
    private readonly List<SourceFailureMemo> _activeFailureMemos = [];

    /// <summary>
    ///     Guards <see cref="_activeFailureMemos"/>: a check may register or drop its memo from a
    ///     thread-pool continuation when no UI thread runner is in use (tests).
    /// </summary>
    private readonly Lock _activeFailureMemosLock = new();


    /// <summary>
    ///     Test-only startup overrides passed through to every <see cref="RepoCardViewModel"/>.
    /// </summary>
    private readonly StartupOptions? _startupOptions;

    /// <summary>
    ///     Applies the user's theme choice to the running application, or <see langword="null"/>
    ///     for none; see the constructor.
    /// </summary>
    private readonly Action<ThemePreference>? _applyTheme;
    /// <summary>
    ///     The live application settings instance; mutated in place by
    ///     <see cref="CommitSettingsChange"/>, replaced by <see cref="ApplySettingsAsync"/> and written
    ///     in the background by <see cref="_settingsWriter"/>.
    /// </summary>
    private AppSettings _settings;

    /// <summary>
    ///     The package-version cache passed to every <see cref="RepoCardViewModel"/>, per
    ///     architecture.md's repo-fact caching strategy; its entries expire after five minutes.
    /// </summary>
    private readonly PackageVersionCache _packageVersionCache;

    /// <summary>
    ///     Runs the operations on many cards - Pull all, Refresh and Switch branch of groups - with their
    ///     progress and Cancel in the strip, their shared reading of the package sources and their
    ///     summaries; this view model resolves the cards and presents the summaries. Stopped by
    ///     <see cref="Dispose"/>.
    /// </summary>
    private readonly GroupOperationRunner _groupOperations;

    /// <summary>
    ///     The current filter text typed into the recent-repos search box, or
    ///     <see langword="null"/>/empty for no filter.
    /// </summary>
    private string? _filterText;

    /// <summary>
    ///     The section headers in use, one instance per section (keyed by kind and name) so a header
    ///     is updated in place rather than replaced and keeps keyboard focus.
    /// </summary>
    private readonly Dictionary<string, RepoGroupHeaderViewModel> _headers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     The listed section headers, each with the cards its <see cref="RepoGroupHeaderViewModel.Count"/>
    ///     covers, from which the headers' status summaries are computed (see
    ///     <see cref="RefreshGroupSummaries"/>). Replaced as a whole (never changed in place) by
    ///     <see cref="UpdateDisplayedRepoCards"/> and read with <see cref="Volatile"/>, so a recompute
    ///     always sees one complete list.
    /// </summary>
    private IReadOnlyList<GroupSummaryScope> _summaryScopes = [];

    /// <summary>
    ///     1 while a recompute of the status summaries is scheduled and has not started yet, otherwise 0,
    ///     so a burst of card changes costs one recompute (see <see cref="ScheduleGroupSummaryRefresh"/>).
    ///     Changed with <see cref="Interlocked"/> only.
    /// </summary>
    private int _groupSummaryRefreshPending;

    /// <summary>
    ///     Serializes the computing and applying of the status summaries. Never contended on the UI thread;
    ///     needed only when there is no UI synchronization context (a view model built outside a UI, as in
    ///     tests), where card changes may be announced on thread-pool threads and the recompute runs on
    ///     them.
    /// </summary>
    private readonly Lock _groupSummaryLock = new();

    /// <summary>
    ///     Initializes a new <see cref="MainWindowViewModel"/>, populating
    ///     <see cref="RepoCards"/> from <paramref name="settings"/>'s recent-repos list.
    /// </summary>
    /// <param name="settings">The loaded application settings.</param>
    /// <param name="startupOptions">Test-only startup overrides, or <see langword="null"/>.</param>
    /// <param name="configDirectory">The configuration directory settings are persisted to, or
    ///     <see langword="null"/> to use the default.</param>
    /// <param name="credentials">The credential facilities (session store and sign-in prompt) that
    ///     NuGet server sources use, shared by every card and by the settings window's connection
    ///     test; <see langword="null"/> for none.</param>
    /// <param name="applyTheme">Applies the user's theme choice to the running application; called
    ///     by <see cref="ApplySettingsAsync"/> after the settings were saved. <see langword="null"/>
    ///     applies nothing (the view model then has no dependency on the UI framework, so tests
    ///     can observe the call with a fake).</param>
    /// <param name="timeProvider">The clock behind the package-version cache's expiry and the
    ///     periodic upgrade re-check, or <see langword="null"/> for the system clock. Supplied so
    ///     tests can move time without waiting.</param>
    /// <param name="upgradeRecheckInterval">How often the periodic upgrade re-check runs once
    ///     <see cref="StartPeriodicUpgradeRecheck"/> was called, or <see langword="null"/> for
    ///     <see cref="DefaultUpgradeRecheckInterval"/> (five minutes).</param>
    /// <param name="registryFactory">Builds the registry of configured sources for every card from
    ///     the settings; <see langword="null"/> uses the real providers. Supplied so tests can
    ///     substitute in-memory sources whose reads they count.</param>
    /// <param name="processStarter">Starts the agent-tool process for every card;
    ///     <see langword="null"/> uses the real one. Supplied so tests can capture launches without
    ///     starting a shell.</param>
    /// <param name="shellDetector">Detects the shell for every card's launch;
    ///     <see langword="null"/> uses a real <see cref="ShellDetector"/>. Supplied so tests get a
    ///     deterministic shell.</param>
    /// <param name="saveSettings">Writes one settings snapshot to disk; <see langword="null"/> uses
    ///     <see cref="SettingsStore.Save"/> into <paramref name="configDirectory"/>. Supplied so tests
    ///     can count saves, hold them and make them fail. It is called by the background settings
    ///     writer on a thread-pool thread, one call at a time, and must throw
    ///     <see cref="InvalidOperationException"/> when the settings could not be written.</param>
    /// <param name="backgroundWork">Runs the blocking reads of adds and card refreshes off the UI
    ///     thread, for this view model and every card; <see langword="null"/> uses the thread pool.
    ///     Supplied so tests can hold the reads at a gate.</param>
    /// <param name="refreshQueue">The queue every lazy repo-state read goes through, shared with every
    ///     card; <see langword="null"/> creates one over <paramref name="backgroundWork"/> (two reads at
    ///     a time), which <see cref="Dispose"/> shuts down. Create the view model on the UI thread: the
    ///     queue reports its progress to the synchronization context current then.</param>
    /// <param name="gitTimeouts">The time limits of every git command the cards and adds run, or
    ///     <see langword="null"/> for <see cref="GitClientTimeouts.Default"/>. Supplied so tests can use a
    ///     short limit against a git that hangs.</param>
    /// <param name="settingsWriteDelay">How long a change waits for the next one before the settings
    ///     are written in the background, or <see langword="null"/> for
    ///     <see cref="SettingsWriter.DefaultDelay"/>; measured on <paramref name="timeProvider"/>. Create
    ///     the view model on the UI thread: a failed background write is reported there.</param>
    /// <param name="settingsFlushTimeout">The longest the window's closing waits for the settings
    ///     that are not written yet (see <see cref="Dispose"/>), or <see langword="null"/> for
    ///     <see cref="SettingsFlushTimeout"/>. Supplied so tests can close without waiting for a write
    ///     they hold.</param>
    /// <param name="cloneStopTimeout">The longest the window's closing waits for the clones that run to
    ///     stop git and remove their partial folders (see <see cref="Dispose"/>), or
    ///     <see langword="null"/> for <see cref="CloneStopTimeout"/>. Supplied so tests can close
    ///     without waiting for a clone that never ends.</param>
    /// <param name="releaseLookup">Asks for the latest AgentControl release, for the release notice
    ///     (see <see cref="UpdateNotice"/>); called on a thread-pool thread. <see langword="null"/> (the
    ///     default) never checks, so tests never reach a network unless they supply a fake.</param>
    /// <param name="runningVersion">The version the release notice compares releases with, or
    ///     <see langword="null"/> for <see cref="Program.Version"/>.</param>
    /// <param name="updateCheckDelay">How long after <see cref="StartUpdateCheck"/> the background release
    ///     check begins, measured on <paramref name="timeProvider"/>, or <see langword="null"/> for
    ///     <see cref="UpdateNoticeViewModel.DefaultStartupDelay"/>.</param>
    /// <param name="openReleasePage">Opens a release page in the user's browser, or
    ///     <see langword="null"/> to hand it to the operating system's default browser.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when
    ///     <paramref name="upgradeRecheckInterval"/> is zero or negative, or
    ///     <paramref name="settingsWriteDelay"/>, <paramref name="settingsFlushTimeout"/> or
    ///     <paramref name="cloneStopTimeout"/> or <paramref name="updateCheckDelay"/> is negative.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "The window's composition root: after the settings every parameter is an optional seam (clock, delays, factories) that the application leaves null and tests replace; grouping them would need an options type that repeats this list.")]
    public MainWindowViewModel(
        AppSettings settings,
        StartupOptions? startupOptions = null,
        string? configDirectory = null,
        PackageCredentialContext? credentials = null,
        Action<ThemePreference>? applyTheme = null,
        TimeProvider? timeProvider = null,
        TimeSpan? upgradeRecheckInterval = null,
        Func<AppSettings, PackageSourceRegistry>? registryFactory = null,
        IAgentToolProcessStarter? processStarter = null,
        ShellDetector? shellDetector = null,
        Action<AppSettings>? saveSettings = null,
        IBackgroundWorkRunner? backgroundWork = null,
        RepoRefreshQueue? refreshQueue = null,
        GitClientTimeouts? gitTimeouts = null,
        TimeSpan? settingsWriteDelay = null,
        TimeSpan? settingsFlushTimeout = null,
        TimeSpan? cloneStopTimeout = null,
        Func<CancellationToken, Task<ReleaseLookupResult>>? releaseLookup = null,
        string? runningVersion = null,
        TimeSpan? updateCheckDelay = null,
        Func<Uri, Task>? openReleasePage = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            upgradeRecheckInterval ?? DefaultUpgradeRecheckInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(settingsWriteDelay ?? TimeSpan.Zero, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(settingsFlushTimeout ?? TimeSpan.Zero, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(cloneStopTimeout ?? TimeSpan.Zero, TimeSpan.Zero);

        _settings = settings;
        _settingsFlushTimeout = settingsFlushTimeout ?? SettingsFlushTimeout;
        _cloneStopTimeout = cloneStopTimeout ?? CloneStopTimeout;

        // A first run, or settings built in memory, still have to get the order older versions
        // displayed; a stored user order is left alone
        settings.EnsureRepoOrder();

        // Settings built in memory have not been through the load's repair: the group colors and
        // order are made to match the groups that exist, as a load would leave them
        settings.RepairGroupSettings();
        _registryFactory = registryFactory;
        _processStarter = processStarter;
        _shellDetector = shellDetector;
        _startupOptions = startupOptions;
        _backgroundWork = backgroundWork ?? ThreadPoolBackgroundWorkRunner.Instance;
        GlobalProgress = new GlobalProgressViewModel();
        GlobalProgress.PropertyChanged += OnGlobalProgressPropertyChanged;
        _ownsRefreshQueue = refreshQueue is null;
        _refreshQueue = refreshQueue ?? new RepoRefreshQueue(_backgroundWork);
        _refreshQueue.ProgressChanged += OnRefreshQueueProgressChanged;
        _gitTimeouts = gitTimeouts;
        _applyTheme = applyTheme;
        _timeProvider = timeProvider ?? TimeProvider.System;
        var save = saveSettings ?? (snapshot => SettingsStore.Save(snapshot, configDirectory));
        _lastWrittenSettings = settings.CreateSnapshot();
        _settingsWriter = new SettingsWriter(
            snapshot =>
            {
                // The writer makes one write at a time, so the last one that succeeded is the file
                save(snapshot);
                Volatile.Write(ref _lastWrittenSettings, snapshot);
            },
            _timeProvider,
            settingsWriteDelay);
        _settingsWriter.WriteFailed += OnSettingsWriteFailed;
        _upgradeRecheckInterval = upgradeRecheckInterval ?? DefaultUpgradeRecheckInterval;
        _packageVersionCache = new PackageVersionCache(_timeProvider);
        _groupOperations = new GroupOperationRunner(
            GlobalProgress, _packageVersionCache, BeginSharedSourceReads, EndSharedSourceReads);
        Credentials = credentials;

        // The release notice reads and changes the live settings, so its choices are saved in the
        // background like every other change made in the window
        UpdateNotice = new UpdateNoticeViewModel(
            runningVersion ?? Program.Version,
            releaseLookup,
            () => _settings,
            CommitSettingsChange,
            openReleasePage ?? (page => RepoSync.ReleaseNotesViewer.OpenInBrowserAsync(page.AbsoluteUri)),
            _timeProvider,
            updateCheckDelay);

        RepoCards = [];
        DisplayedRepoCards = [];
        DisplayedItems = [];
        foreach (var card in settings.RecentRepos.Select(CreateCard))
        {
            AttachCardEvents(card);
            RepoCards.Add(card);
        }

        UpdateDisplayedRepoCards();

        // Nothing is read from the disk or git here: the cards are shown at once from the settings
        // and read in the background through the shared queue (see StartStartupRefresh)
        PendingStartupRefresh = StartStartupRefresh();
    }

    /// <summary>
    ///     Gets the task of the cards' startup read (see <see cref="StartStartupRefresh"/>), so a caller
    ///     (a test) can wait for it; never faults.
    /// </summary>
    internal Task PendingStartupRefresh { get; }

    /// <summary>
    ///     Queues the startup read of every card's repo state - the folder, the pin file, the branch and
    ///     the committed agent folders - in the shared refresh queue at background priority, in display
    ///     order, counted in the progress wave.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The window is shown at once, from the settings alone: no disk access and no git on the UI
    ///     thread before or after it appears. Each card shows that its state is being read
    ///     (<see cref="RepoCardViewModel.HasRepoState"/>, <see cref="RepoCardViewModel.IsRefreshing"/>)
    ///     until its read lands, and the global strip shows "Refreshing repositories {n} of
    ///     {total}..." meanwhile (see <see cref="OnRefreshQueueProgressChanged"/>). Even the pin file is
    ///     read in the background: a repo on an offline network share can take tens of seconds to
    ///     answer a single file read. The pinned package the settings remember is shown until then.
    ///     </para>
    ///     <para>
    ///     The cards shown come first (top of the list first), then the collapsed and filtered-out
    ///     ones; a card the window realizes moves its read ahead of the background ones (see
    ///     <c>MainWindow.RepoCard_AttachedToVisualTree</c>), and a user action on a card moves it to
    ///     the front (see <see cref="RepoCardViewModel.EnsureCurrentRepoStateAsync"/>). The working-tree
    ///     check is not part of startup; it is made for the cards the window shows.
    ///     </para>
    /// </remarks>
    /// <returns>A task that completes when every card's startup read was applied or dropped.</returns>
    private Task StartStartupRefresh()
    {
        var reads = DisplayedRepoCards.Concat(RepoCards).Distinct()
            .Select(card => card.RefreshRepoStateAsync(
                RepoRefreshPriority.Background, cheapFacts: true, workingTree: false, reportsProgress: true, CancellationToken.None))
            .ToList();
        return Task.WhenAll(reads);
    }

    /// <summary>
    ///     Waits until no card's repo-state read waits in the shared queue or runs, including reads that
    ///     start while it waits (for example a card's working-tree check started when the window showed
    ///     it); a test seam for code that must see the cards' settled state.
    /// </summary>
    /// <returns>A task that completes when every card's state has settled; never faults.</returns>
    internal async Task WhenRepoStateSettledAsync()
    {
        while (true)
        {
            var cards = RepoCards.ToList();
            await Task.WhenAll(cards.Select(card => card.WhenRepoStateSettledAsync()));
            if (RepoCards.All(card => card.CheapRefreshTask.IsCompleted && card.GitStatusRefreshTask.IsCompleted))
            {
                return;
            }
        }
    }

    /// <summary>
    ///     Gets the repo list in the user's own order, backing this view model's underlying state
    ///     (settings persistence, additions/removals, reordering).
    /// </summary>
    /// <remarks>
    ///     The order is the one stored in <see cref="AppSettings.RecentRepos"/>: a new repo is added
    ///     at the end, <see cref="MoveCard"/> and <see cref="DropCard"/> reorder it, and nothing
    ///     else does (launching, refreshing and filtering never move a card). Each section of
    ///     <see cref="DisplayedItems"/> shows its cards in this relative order.
    /// </remarks>
    internal RangeObservableCollection<RepoCardViewModel> RepoCards { get; }

    /// <summary>
    ///     Gets the filtered cards that are currently shown: those of
    ///     <see cref="RepoCards"/> that match <see cref="FilterText"/> (a case-insensitive substring
    ///     match against <see cref="RepoCardViewModel.RepoName"/>/<see cref="RepoCardViewModel.RepoPath"/>),
    ///     in the order <see cref="DisplayedItems"/> shows them, without the cards hidden inside
    ///     collapsed sections.
    /// </summary>
    /// <remarks>
    ///     See <see cref="DisplayedItems"/> for the order. When no repo is in a group the list is
    ///     flat: favorites first, then the user's own order.
    /// </remarks>
    internal RangeObservableCollection<RepoCardViewModel> DisplayedRepoCards { get; }

    /// <summary>
    ///     The cards the user selected in the list, in the order the list shows them; kept by
    ///     <see cref="SetSelectedCards"/> and <see cref="UpdateDisplayedRepoCards"/>.
    /// </summary>
    private readonly List<RepoCardViewModel> _selectedCards = [];

    /// <summary>
    ///     Whether the list is being brought to a new state: the selection reported by the list then is not
    ///     the user's (rows that move are deselected by the list itself), so it is ignored.
    /// </summary>
    private bool _isUpdatingList;

    /// <summary>
    ///     Gets the cards the user selected in the list (with Ctrl+click, Shift+click or Ctrl+A), in the
    ///     order the list shows them: favorites first, then the groups as a tree, then the repos in no group.
    /// </summary>
    /// <remarks>
    ///     Only cards that are shown can be selected: a card hidden by a collapsed group or by the filter is
    ///     taken out of the selection when it disappears, so an action on the selection can never reach a
    ///     repo the user cannot see. Section headers are never part of this selection (the groups the user
    ///     selected are <see cref="SelectedGroups"/>, and cards and groups are never selected together).
    ///     Change notifications are raised for this property whenever the list may have changed (also when the cards are the
    ///     same), so a view that mirrors the selection can bring itself up to date.
    /// </remarks>
    public IReadOnlyList<RepoCardViewModel> SelectedCards => _selectedCards;

    /// <summary>
    ///     Gets how many cards are selected.
    /// </summary>
    public int SelectedCount => _selectedCards.Count;

    /// <summary>
    ///     Sets the selected cards, as the list reports them.
    /// </summary>
    /// <param name="cards">The selected cards in any order; a card that is not shown (or is listed twice)
    ///     is left out, and so is every row that is not a card, as the caller passes only cards.
    ///     <see langword="null"/> clears the selection.</param>
    public void SetSelectedCards(IEnumerable<RepoCardViewModel>? cards)
    {
        // While the list is being rebuilt the view's selection is incomplete (moved rows are deselected by
        // the list); the selection is pruned when the rebuild is done, which the view then mirrors
        if (_isUpdatingList)
        {
            return;
        }

        var wanted = cards is null ? [] : OrderCards(cards).Where(DisplayedRepoCards.Contains).ToList();

        // Cards and groups are never selected together: selecting a card ends the selection of groups
        var groupsCleared = wanted.Count > 0 && SetGroupState([]);
        ApplySelection(wanted);
        if (groupsCleared)
        {
            _groupAnchor = null;
            OnPropertyChanged(nameof(SelectedGroups));
        }
    }

    /// <summary>
    ///     Makes the selection the given cards (already in the order of the list) and tells the cards
    ///     whether they are one of several, which their remove item says.
    /// </summary>
    /// <param name="wanted">The new selection.</param>
    private void ApplySelection(List<RepoCardViewModel> wanted)
    {
        var changed = SetCardState(wanted);
        if (changed || _selectedCards.Count > 0)
        {
            OnPropertyChanged(nameof(SelectedCards));
        }
    }

    /// <summary>
    ///     Stores the selected cards and tells the cards how many are selected, without telling anyone that
    ///     <see cref="SelectedCards"/> changed (see <see cref="ApplySelection"/>).
    /// </summary>
    /// <param name="wanted">The new selection, in the order of the list.</param>
    /// <returns><see langword="true"/> when the selection is not what it was.</returns>
    private bool SetCardState(List<RepoCardViewModel> wanted)
    {
        var changed = !wanted.SequenceEqual(_selectedCards, ReferenceEqualityComparer.Instance);
        if (changed)
        {
            _selectedCards.Clear();
            _selectedCards.AddRange(wanted);
            var members = new HashSet<RepoCardViewModel>(wanted, ReferenceEqualityComparer.Instance);
            foreach (var card in RepoCards)
            {
                card.UpdateSelection(members.Contains(card) ? wanted.Count : 0);
            }

            OnPropertyChanged(nameof(SelectedCount));
        }

        return changed;
    }

    /// <summary>
    ///     The groups the user selected in the list, in the order the list shows them; kept by
    ///     <see cref="SetSelectedGroups"/>, <see cref="SelectGroup"/> and <see cref="UpdateDisplayedRepoCards"/>.
    /// </summary>
    private readonly List<string> _selectedGroups = [];

    /// <summary>
    ///     The group a range selection (Shift+click) starts from: the group last clicked with Ctrl.
    /// </summary>
    private string? _groupAnchor;

    /// <summary>
    ///     Gets the groups the user selected in the list (with Ctrl+click or Shift+click on their headers), in
    ///     the order the list shows them (each group followed by its subgroups).
    /// </summary>
    /// <remarks>
    ///     Only the headers of the user's own groups that are shown can be selected - not Favorites or
    ///     Ungrouped - so a group hidden by a collapsed parent or by the filter, deleted or renamed is taken out
    ///     of the selection, and an action on the selection can never reach a group the user cannot see. Groups
    ///     and cards are never selected together (see <see cref="SelectedCards"/>). A group selected inside
    ///     another selected group stays selected, but moves with the other (see <see cref="GetActionGroups"/>).
    ///     Change notifications are raised for this property whenever the list may have changed (also when the
    ///     groups are the same), so a view that mirrors the selection can bring itself up to date.
    /// </remarks>
    public IReadOnlyList<string> SelectedGroups => _selectedGroups;

    /// <summary>
    ///     Gets how many groups are selected.
    /// </summary>
    public int SelectedGroupCount => _selectedGroups.Count;

    /// <summary>
    ///     Sets the selected groups, as the list reports them.
    /// </summary>
    /// <param name="names">The selected groups' names in any order; a name that is not a shown group (or is
    ///     listed twice) is left out. <see langword="null"/> clears the selection.</param>
    public void SetSelectedGroups(IEnumerable<string>? names)
    {
        // See SetSelectedCards: the list's selection is not the user's while the list is rebuilt
        if (_isUpdatingList)
        {
            return;
        }

        var wanted = names is null ? [] : OrderGroups(names);
        if (wanted.Count > 0 && (_groupAnchor is null || !wanted.Contains(_groupAnchor, RepoGroupName.Comparer)))
        {
            _groupAnchor = wanted[0];
        }

        ApplyGroupSelection(wanted);
    }

    /// <summary>
    ///     Changes the selection of groups by a click on a group's header with Ctrl and/or Shift held.
    /// </summary>
    /// <remarks>
    ///     A range counts the headers of the user's groups only, in the order the list shows them (the cards
    ///     between them are not selected). With no anchor yet, or an anchor that is not shown any more, a range
    ///     selects just the clicked group and makes it the anchor. Selecting a group ends the selection of
    ///     cards. Nothing changes for a name that is not a shown group.
    /// </remarks>
    /// <param name="groupName">The clicked group's name; letter case is ignored.</param>
    /// <param name="mode">How the click changes the selection.</param>
    public void SelectGroup(string groupName, GroupSelectionMode mode)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var names = GetShownGroupHeaders().Select(header => header.Name).ToList();
        var clickedIndex = names.FindIndex(name => RepoGroupName.Comparer.Equals(name, groupName));
        if (clickedIndex < 0)
        {
            return;
        }

        var clicked = names[clickedIndex];
        var wanted = new HashSet<string>(_selectedGroups, RepoGroupName.Comparer);
        if (mode == GroupSelectionMode.Toggle)
        {
            if (!wanted.Remove(clicked))
            {
                wanted.Add(clicked);
            }

            _groupAnchor = clicked;
        }
        else
        {
            var anchorIndex = _groupAnchor is null
                ? -1
                : names.FindIndex(name => RepoGroupName.Comparer.Equals(name, _groupAnchor));
            if (anchorIndex < 0)
            {
                anchorIndex = clickedIndex;
                _groupAnchor = clicked;
            }

            if (mode == GroupSelectionMode.Range)
            {
                wanted.Clear();
            }

            var first = Math.Min(anchorIndex, clickedIndex);
            var last = Math.Max(anchorIndex, clickedIndex);
            wanted.UnionWith(names.Skip(first).Take(last - first + 1));
        }

        ApplyGroupSelection(OrderGroups(wanted));
    }

    /// <summary>
    ///     Gets the headers of the user's own groups that the list shows, first to last.
    /// </summary>
    /// <returns>The headers.</returns>
    private IEnumerable<RepoGroupHeaderViewModel> GetShownGroupHeaders() =>
        DisplayedItems.OfType<RepoGroupHeaderViewModel>().Where(header => header.IsUserGroup);

    /// <summary>
    ///     Keeps the names that are shown groups, in the order the list shows them.
    /// </summary>
    /// <param name="names">The names in any order.</param>
    /// <returns>The shown groups' names as spelled, without duplicates.</returns>
    private List<string> OrderGroups(IEnumerable<string> names)
    {
        var requested = new HashSet<string>(names, RepoGroupName.Comparer);
        return [.. GetShownGroupHeaders().Select(header => header.Name).Where(requested.Contains)];
    }

    /// <summary>
    ///     Makes the selection the given groups (shown, in the order of the list), which ends the selection
    ///     of cards, and tells the headers whether they are one of several, which their menu says.
    /// </summary>
    /// <param name="wanted">The new selection.</param>
    private void ApplyGroupSelection(List<string> wanted)
    {
        var cardsCleared = wanted.Count > 0 && SetCardState([]);
        var changed = SetGroupState(wanted);
        if (cardsCleared)
        {
            OnPropertyChanged(nameof(SelectedCards));
        }

        if (changed || _selectedGroups.Count > 0)
        {
            OnPropertyChanged(nameof(SelectedGroups));
        }
    }

    /// <summary>
    ///     Stores the selected groups and tells the headers how many are selected, without telling anyone that
    ///     <see cref="SelectedGroups"/> changed (see <see cref="ApplyGroupSelection"/>).
    /// </summary>
    /// <param name="wanted">The new selection, in the order of the list.</param>
    /// <returns><see langword="true"/> when the selection is not what it was.</returns>
    private bool SetGroupState(List<string> wanted)
    {
        var changed = !wanted.SequenceEqual(_selectedGroups, RepoGroupName.Comparer);
        if (changed)
        {
            _selectedGroups.Clear();
            _selectedGroups.AddRange(wanted);
            foreach (var header in _headers.Values)
            {
                header.UpdateSelection(wanted.Contains(header.Name, RepoGroupName.Comparer) ? wanted.Count : 0);
            }

            OnPropertyChanged(nameof(SelectedGroupCount));
        }

        return changed;
    }

    /// <summary>
    ///     Gets the groups an action on a group's header acts on: all selected groups when the group is one of
    ///     several selected, otherwise the group alone.
    /// </summary>
    /// <remarks>
    ///     This is what the header's "Move into group" items and a drag from the header move. A group that is
    ///     selected inside another selected group is not listed: it moves with the other.
    /// </remarks>
    /// <param name="groupName">The group whose header the menu or the drag belongs to; letter case is
    ///     ignored.</param>
    /// <returns>The groups' names as spelled, in the order the list shows them (the first is the first selected
    ///     group); the group alone when it is not selected or the only selected group.</returns>
    public IReadOnlyList<string> GetActionGroups(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var tree = BuildGroupHierarchy();
        if (_selectedGroups.Count > 1 && _selectedGroups.Contains(groupName, RepoGroupName.Comparer))
        {
            var roots = NormalizeGroups(tree, _selectedGroups);
            if (roots.Count > 0)
            {
                return roots;
            }
        }

        return [tree.GetName(groupName) ?? groupName];
    }

    /// <summary>
    ///     Resolves group names to the groups that are moved: those that exist, without duplicates and without
    ///     any group that is inside another of the groups, in the order the list shows them.
    /// </summary>
    /// <param name="tree">The group tree.</param>
    /// <param name="names">The requested groups' names; letter case is ignored.</param>
    /// <returns>The groups' names as spelled; the first is the first of them in display order.</returns>
    private static List<string> NormalizeGroups(RepoGroupHierarchy tree, IEnumerable<string> names)
    {
        var known = names.Select(tree.GetName).OfType<string>().Distinct(RepoGroupName.Comparer).ToList();
        var rank = new Dictionary<string, int>(RepoGroupName.Comparer);
        foreach (var node in tree.GetTreeOrder())
        {
            rank.TryAdd(node.Name, rank.Count);
        }

        return
        [
            .. known
                .Where(group => !tree.GetAncestors(group).Any(ancestor => known.Contains(ancestor, RepoGroupName.Comparer)))
                .OrderBy(group => rank.GetValueOrDefault(group, int.MaxValue))
        ];
    }

    /// <summary>
    ///     Orders cards the way the list shows them; cards that are not shown follow, in the stored order.
    /// </summary>
    /// <param name="cards">The cards.</param>
    /// <returns>The cards without duplicates, in that order.</returns>
    private List<RepoCardViewModel> OrderCards(IEnumerable<RepoCardViewModel> cards)
    {
        var rank = new Dictionary<RepoCardViewModel, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < DisplayedRepoCards.Count; i++)
        {
            rank.TryAdd(DisplayedRepoCards[i], i);
        }

        for (var i = 0; i < RepoCards.Count; i++)
        {
            rank.TryAdd(RepoCards[i], DisplayedRepoCards.Count + i);
        }

        var seen = new HashSet<RepoCardViewModel>(ReferenceEqualityComparer.Instance);
        return [.. cards.Where(seen.Add).OrderBy(card => rank.GetValueOrDefault(card, int.MaxValue))];
    }

    /// <summary>
    ///     Gets the cards a drag that starts on a card moves: all selected cards when the grabbed card is
    ///     one of them, otherwise the grabbed card alone.
    /// </summary>
    /// <param name="card">The card the drag started on.</param>
    /// <returns>The cards in the order the list shows them.</returns>
    public IReadOnlyList<RepoCardViewModel> GetDragCards(RepoCardViewModel card)
    {
        ArgumentNullException.ThrowIfNull(card);

        return _selectedCards.Contains(card) ? [.. _selectedCards] : [card];
    }

    /// <summary>
    ///     The most entries a clean confirmation lists by path.
    /// </summary>
    private const int MaximumListedCleanPaths = 5;

    /// <summary>
    ///     Lists the cards a clean plan leaves out, each with its reason, and says that only the repos
    ///     listed in the confirmation will be cleaned.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The text (a blank line first, a newline last), or an empty string when no card was left
    ///     out.</returns>
    internal static string DescribeCleanOmissions(CleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Busy.Count + plan.Unchecked.Count == 0)
        {
            return string.Empty;
        }

        var text = new System.Text.StringBuilder();
        text.Append("\nNot cleaned (only the repos listed above will be cleaned):\n");
        foreach (var card in plan.Busy)
        {
            text.Append($"  {card.RepoName}: busy with another operation\n");
        }

        foreach (var card in plan.Unchecked)
        {
            var reason = card.ErrorDetail ?? card.StatusMessage;
            text.Append(string.IsNullOrWhiteSpace(reason)
                ? $"  {card.RepoName}: could not check (see the badge on its card)\n"
                : $"  {card.RepoName}: could not check: {reason.Trim()}\n");
        }

        return text.ToString();
    }

    /// <summary>
    ///     Words the message shown when a clean plan has nothing to remove: that there is nothing to
    ///     clean, and, when some cards were left out (busy, or the dry run failed), which and why.
    /// </summary>
    /// <param name="plan">The plan; must be empty.</param>
    /// <returns>The text.</returns>
    internal static string BuildNothingToCleanMessage(CleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var omitted = plan.Busy.Count + plan.Unchecked.Count;
        if (omitted == 0)
        {
            return plan.CheckedCount == 1
                ? "Nothing to clean: the repo has no untracked or git-ignored files."
                : "Nothing to clean.";
        }

        var others = plan.CheckedCount - omitted;
        string opening;
        if (others > 0)
        {
            var verb = others == 1 ? "repo has" : "repos have";
            opening = $"Nothing was cleaned: the {others} other {verb} nothing to clean, and {omitted} could not be checked.";
        }
        else
        {
            var subject = omitted == 1 ? "the repo" : $"all {omitted} repos";
            opening = $"Nothing was cleaned: {subject} could not be checked.";
        }

        return opening + "\n" + DescribeCleanOmissions(plan);
    }

    /// <summary>
    ///     Words the confirmation of a clean: that it cannot be undone, how many entries go from which
    ///     repos, the first few paths, and what else the user should know before saying yes.
    /// </summary>
    /// <param name="plan">The plan; must not be empty.</param>
    /// <returns>The text.</returns>
    internal static string BuildCleanConfirmation(CleanPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var text = new System.Text.StringBuilder();
        var several = plan.Items.Count > 1;
        var total = plan.EntryCount;
        var entryNoun = total == 1 ? "file or folder" : "files and folders";
        if (several)
        {
            text.Append($"Clean {plan.Items.Count} repos? This permanently removes {total} {entryNoun}:\n");
            foreach (var item in plan.Items)
            {
                text.Append($"  {item.Card.RepoName}: {item.Entries.Count}\n");
            }
        }
        else
        {
            var only = plan.Items[0];
            text.Append($"Clean {only.Card.RepoName}? This permanently removes {total} {entryNoun} from {only.Card.RepoPath}.\n");
        }

        text.Append("\nFor example:\n");
        var listed = plan.Items
            .SelectMany(item => item.Entries.Select(entry => several ? $"{item.Card.RepoName}: {entry}" : entry))
            .ToList();
        foreach (var path in listed.Take(MaximumListedCleanPaths))
        {
            text.Append($"  {path}\n");
        }

        if (listed.Count > MaximumListedCleanPaths)
        {
            text.Append($"  ... and {listed.Count - MaximumListedCleanPaths} more\n");
        }

        text.Append(DescribeCleanOmissions(plan));
        text.Append("\nThis cannot be undone. Files that are not tracked by Git are removed, and so are files Git ignores. ");
        text.Append("Tracked files and your changes to them are not touched, and repositories inside the repo are left alone.\n");
        text.Append("\nThe agent folders AgentControl manages (.github/agents, .github/standards, .github/templates, .github/skills) are ");
        text.Append("ignored by Git, so they are removed too; they are restored from the pinned agent package the next time you launch the repo.");
        var pinLost = plan.Items
            .Where(item => item.Entries.Any(entry =>
                string.Equals(entry, ".agentcontrol.json", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry, "AGENTS.md", StringComparison.OrdinalIgnoreCase)))
            .Select(item => item.Card.RepoName)
            .ToList();
        if (pinLost.Count > 0)
        {
            text.Append($"\n\nWarning: in {string.Join(", ", pinLost)} the pin file (.agentcontrol.json) or AGENTS.md is not tracked by Git, ");
            text.Append("so it is removed too and cannot be restored.");
        }

        return text.ToString();
    }

    /// <summary>
    ///     Pulls the current branch of every repo in the groups, and the groups inside them,
    ///     fast-forward only, through the shared queue, and reports what happened.
    /// </summary>
    /// <remarks>
    ///     Each card shows its own outcome (busy badge while it waits or runs; skipped badge with the
    ///     reason for uncommitted changes, no upstream, a detached <c>HEAD</c> or a branch that is not a
    ///     fast-forward; error badge for a failure), and one repo's failure never stops another. The pull
    ///     itself, with the progress and Cancel in the strip, is run by <see cref="GroupOperationRunner"/>
    ///     (see <see cref="GroupOperationRunner.PullAllAsync"/>): waiting pulls are given up, a pull git has
    ///     started finishes. <see cref="PullAllCompleted"/> is raised at the end, unless the groups had no
    ///     repo or the window has closed.
    /// </remarks>
    /// <param name="groupNames">The groups to pull (see <see cref="GetActionGroups"/>); letter case is
    ///     ignored.</param>
    /// <param name="cancellationToken">Cancels the pull, like the strip's Cancel button.</param>
    /// <returns>The summary.</returns>
    internal async Task<PullAllSummary> PullAllAsync(
        IReadOnlyList<string> groupNames, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        var cards = GetGroupCards(groupNames);
        var summary = await _groupOperations.PullAllAsync(cards, cancellationToken);
        if (!_disposed && cards.Count > 0)
        {
            PullAllCompleted?.Invoke(this, summary);
        }

        return summary;
    }

    /// <summary>
    ///     Gets the cards a group action (Pull all, Refresh, Switch branch) acts on: every card of the
    ///     groups and of the groups inside them, each once, in the order the list shows them.
    /// </summary>
    /// <param name="groupNames">The groups (see <see cref="GetActionGroups"/>); letter case is ignored, and
    ///     a name that is not a group adds nothing.</param>
    /// <returns>The cards; empty when the groups have none.</returns>
    private List<RepoCardViewModel> GetGroupCards(IReadOnlyList<string> groupNames)
    {
        var tree = BuildGroupHierarchy();
        var inside = new HashSet<string>(RepoGroupName.Comparer);
        foreach (var group in groupNames)
        {
            inside.UnionWith(tree.GetSubtree(group));
        }

        return OrderCards(RepoCards.Where(card => card.HasGroup && inside.Contains(card.GroupName!)));
    }

    /// <summary>
    ///     Refreshes every repo in the groups, and the groups inside them, the way each card's own Refresh
    ///     does - its repo state through the shared queue, then its upgrade status - reading each package
    ///     source once for the whole refresh, and reports what did not go well.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The refresh itself - every card at once, each package source read once for the whole refresh in
    ///     one <see cref="PackageSourceReadRound"/>, at most one sign-in per source, the progress and Cancel
    ///     in the strip and the counting of the outcomes - is run by <see cref="GroupOperationRunner"/>
    ///     (see <see cref="GroupOperationRunner.RefreshAllAsync"/>). Its source-read scope is counted in
    ///     <see cref="_launchChecksInFlight"/> and its memo registered here (see
    ///     <see cref="BeginSharedSourceReads"/>), so no periodic round starts meanwhile and drops the
    ///     listings the refresh has just read, and a Settings save (which does not cancel this refresh) or
    ///     closing Settings without saving makes it forget the failures recorded before. A periodic round
    ///     that is already running when the refresh starts is not stopped: it skips the cards the refresh
    ///     holds busy, but a card outside the groups that pins the same package may read a source again
    ///     after the listings were dropped (one more listing; a periodic round never asks for a sign-in).
    ///     </para>
    ///     <para>
    ///     Each card shows its own outcome (busy badge while it waits or runs; skipped badge with the
    ///     reason for a card busy with another operation, which reads nothing; error badge for a failure).
    ///     <see cref="RefreshAllCompleted"/> is raised at the end only when a repo was skipped, failed or
    ///     canceled, and not after the window has closed.
    ///     </para>
    /// </remarks>
    /// <param name="groupNames">The groups to refresh (see <see cref="GetActionGroups"/>); letter case is
    ///     ignored.</param>
    /// <param name="cancellationToken">Cancels the refresh, like the strip's Cancel button.</param>
    /// <returns>The summary.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="groupNames"/> is
    ///     <see langword="null"/>.</exception>
    internal async Task<RefreshAllSummary> RefreshAllAsync(
        IReadOnlyList<string> groupNames, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        var summary = await _groupOperations.RefreshAllAsync(GetGroupCards(groupNames), cancellationToken);

        // A refresh where every repo was refreshed shows its result on the cards; only one that left
        // something out tells the user what and why
        if (!_disposed && summary.HasProblems)
        {
            RefreshAllCompleted?.Invoke(this, summary);
        }

        return summary;
    }

    /// <summary>
    ///     Begins a group operation's shared source-read scope for the <see cref="GroupOperationRunner"/>:
    ///     counts it in <see cref="_launchChecksInFlight"/>, so no periodic round starts meanwhile and drops
    ///     the listings the operation reads, and registers its failure memo, so a Settings save or closing
    ///     Settings without saving makes it forget the source failures recorded before.
    /// </summary>
    /// <returns>The scope's new, registered memo; handed back to <see cref="EndSharedSourceReads"/>.</returns>
    private SourceFailureMemo BeginSharedSourceReads()
    {
        Interlocked.Increment(ref _launchChecksInFlight);
        return RegisterFailureMemo();
    }

    /// <summary>
    ///     Ends a group operation's shared source-read scope begun by <see cref="BeginSharedSourceReads"/>.
    /// </summary>
    /// <param name="memo">The scope's memo.</param>
    private void EndSharedSourceReads(SourceFailureMemo memo)
    {
        UnregisterFailureMemo(memo);
        Interlocked.Decrement(ref _launchChecksInFlight);
    }

    /// <summary>
    ///     Raised when a group's "Refresh" has ended with a repo that was skipped, failed or canceled,
    ///     with what happened; the window shows it. Not raised when every repo was refreshed, nor after
    ///     the window has closed.
    /// </summary>
    internal event EventHandler<RefreshAllSummary>? RefreshAllCompleted;

    /// <summary>
    ///     Starts a group's "Refresh" for a group's header (the selected groups when the group is one of
    ///     several selected) and does not wait for it; its outcome is shown on the cards and, when something
    ///     was left out, in the summary.
    /// </summary>
    /// <param name="groupName">The group whose header was used.</param>
    /// <returns>A task that completes when the refresh has ended; never faults (an unexpected failure is
    ///     logged).</returns>
    private async Task StartRefreshAllAsync(string groupName)
    {
        try
        {
            await RefreshAllAsync(GetActionGroups(groupName), CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Logger.LogError(ex, "Refreshing all repos of group '{Group}' failed unexpectedly", groupName);
        }
    }

    /// <summary>
    ///     Creates the view model of a group's "Switch branch" dialog: it reads, live, the branches of
    ///     every repo of the groups and of the groups inside them, through each repo's card.
    /// </summary>
    /// <remarks>
    ///     Exists so the dialog never builds a git client: each repo is read through its card (see
    ///     <see cref="RepoCardViewModel.ReadBranchesForGroupAsync"/>), which knows which git executable and
    ///     time limits apply and queues the reads with every other git job. The repos are the ones the
    ///     switch acts on (<see cref="GetGroupCards"/>), in the order the list shows them.
    /// </remarks>
    /// <param name="groupNames">The groups (see <see cref="GetActionGroups"/>); letter case is ignored.
    ///     Must not be <see langword="null"/>.</param>
    /// <returns>The view model; the dialog loads it when it opens.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="groupNames"/> is
    ///     <see langword="null"/>.</exception>
    internal GroupSwitchBranchViewModel CreateGroupSwitchBranchViewModel(IReadOnlyList<string> groupNames)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        var subject = groupNames.Count == 1 ? groupNames[0] : $"{groupNames.Count} groups";
        return new GroupSwitchBranchViewModel(
            subject,
            [.. GetGroupCards(groupNames).Select(card => new GroupBranchRepo(card.RepoName, card.ReadBranchesForGroupAsync))]);
    }

    /// <summary>
    ///     Switches every repo in the groups, and the groups inside them, to a branch where that is safe,
    ///     through the cards and the shared queue, and reports what did not go well.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Each card decides again on a live read (see
    ///     <see cref="RepoCardViewModel.SwitchBranchAsPartOfGroupAsync"/>): a repo on the branch already
    ///     changes nothing; one with uncommitted changes, without the branch, with the branch on several
    ///     remotes, or busy with another operation is skipped with the reason on its skipped badge; a
    ///     switch git refuses shows the error badge with git's words and no message box. Nothing is ever
    ///     created from scratch, forced, merged or stashed. One repo's failure never stops another.
    ///     </para>
    ///     <para>
    ///     After a switch each card is refreshed like after its own switch, so its branch and the pin of
    ///     the new branch show, but the package sources are read once for the whole switch, so a source
    ///     that needs a sign-in asks at most once; the switch, with that shared reading, is run by
    ///     <see cref="GroupOperationRunner"/> (see <see cref="GroupOperationRunner.SwitchBranchAllAsync"/>).
    ///     The strip shows the progress with a Cancel button: switches still waiting in the queue
    ///     are given up, a switch git has started finishes. <see cref="SwitchBranchAllCompleted"/> is
    ///     raised at the end only when a repo was skipped, failed or canceled.
    ///     </para>
    /// </remarks>
    /// <param name="groupNames">The groups to switch (see <see cref="GetActionGroups"/>); letter case is
    ///     ignored. Must not be <see langword="null"/>.</param>
    /// <param name="branchName">The branch: the name shared by local and remote-tracking branches
    ///     (<c>main</c> for <c>origin/main</c>). Must not be blank.</param>
    /// <param name="cancellationToken">Cancels the switch, like the strip's Cancel button.</param>
    /// <returns>The summary.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="groupNames"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="branchName"/> is
    ///     <see langword="null"/>, empty or whitespace.</exception>
    internal async Task<SwitchBranchAllSummary> SwitchBranchAllAsync(
        IReadOnlyList<string> groupNames, string branchName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groupNames);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);

        var summary = await _groupOperations.SwitchBranchAllAsync(GetGroupCards(groupNames), branchName, cancellationToken);

        // A switch where every repo ended on the branch shows its result on the cards; only one that
        // left something out tells the user what and why
        if (!_disposed && summary.HasProblems)
        {
            SwitchBranchAllCompleted?.Invoke(this, summary);
        }

        return summary;
    }

    /// <summary>
    ///     Raised when a group's "Switch branch" has ended with a repo that was skipped, failed or canceled,
    ///     with what happened; the window shows it. Not raised when every repo ended on the branch, nor
    ///     after the window has closed.
    /// </summary>
    internal event EventHandler<SwitchBranchAllSummary>? SwitchBranchAllCompleted;

    /// <summary>
    ///     Raised when the user asks, from a group's header, to switch the group's repos to a branch,
    ///     with the group's name; the window resolves the groups (<see cref="GetActionGroups"/>), shows the
    ///     group branch dialog and starts the switch the user chose.
    /// </summary>
    public event EventHandler<string>? GroupSwitchBranchRequested;

    /// <summary>
    ///     Starts a group's "Switch branch" the user chose in the group branch dialog and waits for it;
    ///     its outcome is shown on the cards and, when something was left out, in the summary.
    /// </summary>
    /// <param name="groupNames">The groups the dialog was opened for.</param>
    /// <param name="branchName">The branch the user chose.</param>
    /// <returns>A task that completes when the switch has ended; never faults (an unexpected failure is
    ///     logged).</returns>
    internal async Task StartSwitchBranchAllAsync(IReadOnlyList<string> groupNames, string branchName)
    {
        try
        {
            await SwitchBranchAllAsync(groupNames, branchName, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Logger.LogError(ex, "Switching the repos of groups {Groups} to '{Branch}' failed unexpectedly", groupNames, branchName);
        }
    }

    /// <summary>
    ///     Raised when a "Pull all" has ended, with what happened; the window shows it.
    /// </summary>
    internal event EventHandler<PullAllSummary>? PullAllCompleted;

    /// <summary>
    ///     Starts a "Pull all" for a group's header (the selected groups when the group is one of several
    ///     selected) and does not wait for it; its outcome is shown on the cards and in the summary.
    /// </summary>
    /// <param name="groupName">The group whose header was used.</param>
    private async Task StartPullAllAsync(string groupName)
    {
        try
        {
            await PullAllAsync(GetActionGroups(groupName), CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Logger.LogError(ex, "Pulling all repos of group '{Group}' failed unexpectedly", groupName);
        }
    }
    /// <summary>
    ///     Gets what the main window's list binds to: the cards of <see cref="DisplayedRepoCards"/>
    ///     interleaved with the <see cref="RepoGroupHeaderViewModel"/> that starts each section.
    /// </summary>
    /// <remarks>
    ///     <b>Sections.</b> When at least one repo is in a group (<see cref="HasGroups"/>) the list is
    ///     sectioned: <c>Favorites</c> first (the favorite repos - a favorite is listed only there,
    ///     not again under its group, and its card shows a group chip), then the user's groups in the
    ///     user's own order (<see cref="AppSettings.GroupOrder"/>; groups without a stored position
    ///     follow alphabetically), then <c>Ungrouped</c> last; sections with no matching repo have no header.
    ///     When no repo is in a group there are no headers at all and the list looks as it always
    ///     did, favorites first. Within a section repos are in the user's own order (the relative
    ///     order of <see cref="RepoCards"/>); the time of a launch plays no part. <b>Collapsing.</b>
    ///     The cards of a collapsed section are left out
    ///     (its header stays, with the count of its matches); the state is remembered per user in
    ///     <see cref="AppSettings.CollapsedGroups"/>. <b>Filtering.</b> While a filter is active
    ///     every section is shown expanded and sections without a match disappear, so a match is
    ///     never hidden; the remembered collapsed state and the order are not changed by filtering.
    /// </remarks>
    internal RangeObservableCollection<object> DisplayedItems { get; }

    /// <summary>
    ///     Gets a value indicating whether at least one repo is in a group of the user's own, or a
    ///     group exists in the hierarchy with no repo in it, which is what switches the list from flat to
    ///     sectioned (with headers).
    /// </summary>
    public bool HasGroups => RepoCards.Any(card => card.HasGroup) || (_settings.GroupParents?.Count ?? 0) > 0;

    /// <summary>
    ///     Gets the names of the groups that exist now, alphabetically.
    /// </summary>
    public IReadOnlyList<string> GroupNames => _settings.GetGroupNames();

    /// <summary>
    ///     Gets a value indicating whether <see cref="DisplayedItems"/> is currently empty (no repo
    ///     matches, or there is none), so the view can swap the repo list for an explanatory
    ///     empty-state placeholder instead of just rendering nothing.
    /// </summary>
    /// <remarks>
    ///     Recomputed (and its change notified) every time <see cref="UpdateDisplayedRepoCards"/>
    ///     runs, which covers every path that can change the displayed set: adding/removing a
    ///     repo, filtering, favorite-toggling and grouping. A list whose sections are all collapsed
    ///     is not empty: the headers are still shown.
    /// </remarks>
    public bool HasNoDisplayedRepos => DisplayedItems.Count == 0;

    /// <summary>
    ///     Gets a value indicating whether the view shows the empty-state placeholder: nothing is
    ///     displayed (<see cref="HasNoDisplayedRepos"/>), except while repos are being added to a list that
    ///     has none yet, when "No repos yet" would be wrong because the progress strip says they are on
    ///     their way and the cards appear when the add ends.
    /// </summary>
    public bool ShowEmptyState => HasNoDisplayedRepos && !(RepoCards.Count == 0 && _addSession is not null);
    /// <summary>
    ///     Gets the message shown by the empty-state placeholder when
    ///     <see cref="HasNoDisplayedRepos"/> is <see langword="true"/>, distinguishing "no repos
    ///     added yet" from "no repos match the current filter" so the user knows which action
    ///     (add a repo, or clear the filter) would resolve it.
    /// </summary>
    public string EmptyStateMessage =>
        RepoCards.Count == 0
            ? "No repos yet. Click the folder-with-a-plus button above to add your first repository. " +
              "Use the gear button to set up where your agent packages come from."
            : $"No repos match \"{FilterText}\". Try a different filter.";

    /// <summary>
    ///     Gets or sets the current filter text typed into the recent-repos search box.
    /// </summary>
    public string? FilterText
    {
        get => _filterText;
        set
        {
            if (SetField(ref _filterText, value))
            {
                OnPropertyChanged(nameof(IsReorderEnabled));
                UpdateDisplayedRepoCards();
            }
        }
    }

    /// <summary>
    ///     The explanation shown (as a tooltip on the disabled Move items) while the filter has text
    ///     and so the order cannot be changed.
    /// </summary>
    public const string ReorderDisabledWhileFilteringMessage =
        "Clear the filter to change the order: while the filter has text only some repos are shown, " +
        "so their positions cannot be changed.";

    /// <summary>
    ///     Gets a value indicating whether the user may change the order of the repos now: only while
    ///     the filter is empty, because a filtered list shows just some of the repos.
    /// </summary>
    /// <remarks>
    ///     Governs the Move menu items and the start of a drag; <see cref="MoveCard"/> and
    ///     <see cref="CanDrop"/> refuse too, so no path changes the order while the filter has text.
    /// </remarks>
    public bool IsReorderEnabled => string.IsNullOrWhiteSpace(_filterText);

    /// <summary>
    ///     Gets the current application settings, for building a
    ///     <see cref="SettingsWindowViewModel"/> from the main window's code-behind.
    /// </summary>
    public AppSettings Settings => _settings;

    /// <summary>
    ///     Gets the state of the global progress strip under the app bar, which shows the bulk
    ///     operations of this view model (adding repositories, refreshing the cards after Settings were
    ///     saved) and lets the user cancel an add.
    /// </summary>
    public GlobalProgressViewModel GlobalProgress { get; }

    /// <summary>
    ///     Gets the release notice under the app bar and the About window's "Check for updates" (see
    ///     <see cref="StartUpdateCheck"/>).
    /// </summary>
    public UpdateNoticeViewModel UpdateNotice { get; }

    /// <summary>
    ///     Starts the background check for a newer AgentControl release: shortly after start-up, at most
    ///     once a day, in the background (see <see cref="UpdateNoticeViewModel.Start"/>). Calling it again
    ///     does nothing. Call it on the UI thread once the window shows its data.
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown when this view model was disposed.</exception>
    public void StartUpdateCheck()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        UpdateNotice.Start();
    }

    /// <summary>
    ///     Gets the credential facilities that NuGet server sources use to sign in, or
    ///     <see langword="null"/> when there are none.
    /// </summary>
    internal PackageCredentialContext? Credentials { get; }

    /// <summary>
    ///     Checks the group an add was asked to put repos in and finds how it is spelled.
    /// </summary>
    /// <param name="groupName">The requested group name.</param>
    /// <returns>The canonical name: the existing group's spelling when one matches ignoring letter
    ///     case, otherwise the normalized requested name.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="groupName"/> is not a valid
    ///     group name.</exception>
    private string ResolveAddTargetGroup(string groupName)
    {
        var requested = RepoGroupName.Normalize(groupName);
        if (requested is null || RepoGroupName.Validate(requested) != RepoGroupNameProblem.None)
        {
            throw new ArgumentException("The group name is not valid.", nameof(groupName));
        }

        return RepoGroupName.Canonicalize(requested, GroupNames);
    }

    /// <summary>
    ///     Gets the task of the adds that are running or queued (see
    ///     <see cref="EnqueueAddReposAsync"/>), so a caller (the window's tests) can wait for them to
    ///     settle; completed when no add is running. Never faults.
    /// </summary>
    internal Task PendingAddRepos { get; private set; } = Task.CompletedTask;

    /// <summary>
    ///     Raised when the settings could not be saved at the end of a background add: the view asks
    ///     the user whether to try saving again (Retry) or to drop the add (Discard), and answers
    ///     through <see cref="SettingsSaveRetryRequest.Respond"/>.
    /// </summary>
    /// <remarks>
    ///     Nothing of the add has been applied when this is raised, so the list still shows it as it was
    ///     before the add; Retry saves the add again (re-checked against the list as it is then) and
    ///     raises this again if that save fails too, and Discard leaves everything as it is. Without a
    ///     subscriber nobody can be asked, so the add is discarded and its folders are reported as not
    ///     saved.
    /// </remarks>
    public event EventHandler<SettingsSaveRetryRequest>? AddSaveFailed;

    /// <summary>
    ///     Adds folders (from the folder picker or dropped from the file manager) in the background,
    ///     after any add that is already running or queued, showing progress in
    ///     <see cref="GlobalProgress"/>; the add the window uses.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Adding many folders used to freeze the window, because every folder was checked with git on
    ///     the UI thread and saved on its own. Here each folder is read off the UI thread (see
    ///     <see cref="AddReposAsync"/>) and the whole batch is committed on the UI thread with one save
    ///     and one list rebuild, so the window stays usable: the filter, collapsing, renaming and
    ///     removing keep working while an add runs. The commit re-checks every folder against the list
    ///     as it is then, so a repo listed meanwhile is never added twice, and a target group removed
    ///     meanwhile is created again by the add (the user asked for that group).
    ///     </para>
    ///     <para>
    ///     A further request while an add runs waits for it and then runs; adds never run at the same
    ///     time. The running add and the queued ones share one progress operation with one Cancel
    ///     (<see cref="CancelAddRepos"/>), which stops them all before they save anything. When the
    ///     save fails the user is asked through <see cref="AddSaveFailed"/>. Must be called on the UI
    ///     thread.
    ///     </para>
    /// </remarks>
    /// <param name="repoPaths">The folders' absolute paths, in the order to add them. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="groupName">The group to put the repos in, or <see langword="null"/> for none;
    ///     when given it must be a valid group name.</param>
    /// <returns>A task that completes with what became of each folder, or with a canceled result
    ///     (nothing saved or added) when the user canceled or the window closed. It never faults for
    ///     an expected failure (a failed save is part of the result).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="repoPaths"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="groupName"/> is given but is
    ///     not a valid group name; nothing was queued.</exception>
    public Task<AddReposBatchResult> EnqueueAddReposAsync(IReadOnlyList<string> repoPaths, string? groupName)
    {
        ArgumentNullException.ThrowIfNull(repoPaths);
        return EnqueueAdd(repoPaths, null, groupName);
    }

    /// <summary>
    ///     Adds folders like <see cref="EnqueueAddReposAsync"/>, but obtains their paths in the
    ///     background, when the add's turn comes, instead of taking them ready-made.
    /// </summary>
    /// <remarks>
    ///     For a caller whose paths cost work to produce: converting the items of a drop or of a folder
    ///     picker to local paths is linear in their number and may touch the file system, so the window
    ///     captures the items in its event handler and hands the conversion here, where it runs through
    ///     the <see cref="IBackgroundWorkRunner"/> and never on the UI thread. Everything else is as for
    ///     <see cref="EnqueueAddReposAsync"/>; a cancel before the paths are known adds nothing.
    /// </remarks>
    /// <param name="resolvePaths">Produces the folders' absolute paths, in the order to add them; runs
    ///     off the UI thread and must not touch view-model state. A failure of it faults the returned
    ///     task.</param>
    /// <param name="groupName">The group to put the repos in, or <see langword="null"/> for none;
    ///     when given it must be a valid group name.</param>
    /// <returns>A task that completes with what became of each folder, or with a canceled result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolvePaths"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="groupName"/> is given but is
    ///     not a valid group name; nothing was queued.</exception>
    public Task<AddReposBatchResult> EnqueueAddReposFromAsync(Func<IReadOnlyList<string>> resolvePaths, string? groupName)
    {
        ArgumentNullException.ThrowIfNull(resolvePaths);
        return EnqueueAdd(null, resolvePaths, groupName);
    }

    /// <summary>
    ///     Queues an add whose paths are given or produced in the background (see
    ///     <see cref="EnqueueAddReposAsync"/>).
    /// </summary>
    /// <param name="repoPaths">The folders' paths, or <see langword="null"/> when
    ///     <paramref name="resolvePaths"/> produces them.</param>
    /// <param name="resolvePaths">Produces the paths in the background, or <see langword="null"/> when
    ///     <paramref name="repoPaths"/> is given.</param>
    /// <param name="groupName">The group to put the repos in, or <see langword="null"/>.</param>
    /// <returns>What became of each folder.</returns>
    private Task<AddReposBatchResult> EnqueueAdd(
        IReadOnlyList<string>? repoPaths, Func<IReadOnlyList<string>>? resolvePaths, string? groupName)
    {
        if (groupName is not null)
        {
            ResolveAddTargetGroup(groupName);
        }

        // A closed window adds nothing
        if (_disposed)
        {
            return Task.FromResult(new AddReposBatchResult([], Canceled: true));
        }

        // Join the adds that are running, unless there are none or they were canceled: a canceled
        // session's Cancel must not reach an add the user asked for afterwards
        if (_addSession is null || _addSession.Cancellation.IsCancellationRequested)
        {
            _addSession = new AddQueueSession(this);
            OnPropertyChanged(nameof(ShowEmptyState));
        }

        var session = _addSession;
        session.Pending++;
        var batch = RunQueuedAddAsync(PendingAddRepos, session, repoPaths, resolvePaths, groupName);
        PendingAddRepos = batch;
        return batch;
    }

    /// <summary>
    ///     Cancels the add that is running and every add queued after it (the global progress strip's
    ///     Cancel). An add that is already saving completes; nothing else is saved or added. No
    ///     message is shown afterwards.
    /// </summary>
    public void CancelAddRepos() => _addSession?.Cancel();

    /// <summary>
    ///     Gets the groups a cloned repository can be put in, for the "Clone repository" dialog:
    ///     Ungrouped first (the default), then every group in the order the list shows them, each named
    ///     by its path through the tree.
    /// </summary>
    /// <remarks>
    ///     Only groups that exist are offered; the built-in Favorites is not a place a repo is put at
    ///     add time. Reads the in-memory settings only. Must be called on the UI thread.
    /// </remarks>
    /// <returns>The choices.</returns>
    public IReadOnlyList<CloneGroupChoice> GetGroupChoices()
    {
        var tree = BuildGroupHierarchy();
        return
        [
            CloneGroupChoice.Ungrouped,
            .. tree.GetTreeOrder().Select(node => new CloneGroupChoice(
                node.Name, string.Join(" > ", tree.GetAncestors(node.Name).Reverse().Append(node.Name))))
        ];
    }

    /// <summary>
    ///     Clones a repository in the background and adds the new folder's card, showing progress with
    ///     Cancel in <see cref="GlobalProgress"/>; the clone the "Clone repository" dialog asks for.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The clone runs through the <see cref="IBackgroundWorkRunner"/>, off the UI thread, while the
    ///     strip shows an indeterminate "Cloning {folder}..." with a Cancel that stops git and removes the
    ///     partial folder (see <see cref="GitClient.Clone"/>); the rest of the window stays usable. When
    ///     git succeeds the folder is added through <see cref="EnqueueAddReposAsync"/>, the path every
    ///     add takes, so the same checks, group placement and expansion and the same question when the
    ///     settings cannot be saved apply. A cloned folder whose add is canceled, refused or not saved
    ///     stays on disk, and the notice says so.
    ///     </para>
    ///     <para>
    ///     Only one clone runs at a time, and none while another operation that can be canceled (an
    ///     add) is running: <see cref="CanCloneRepository"/> is then <see langword="false"/> (the
    ///     window disables its Clone button) and a request is refused without starting git. That also
    ///     keeps the removal after a cancel from touching a folder another clone is filling. The
    ///     guard holds from the start of the clone until the add that follows it has ended. A failure
    ///     (git's reason, redacted of credentials; the folder was refused after all; git cannot be
    ///     started; the time limit) is reported in the result and never thrown. A cancel is silent,
    ///     unless the partial folder could not be removed: the notice then says what remains. Closing the view
    ///     model (<see cref="CloseAsync"/>) cancels the clones that run and waits, at most <see cref="CloneStopTimeout"/>, for
    ///     git to stop and the partial folders to be removed. Must be called on the UI thread.
    ///     </para>
    /// </remarks>
    /// <param name="request">What to clone and where, as the dialog collected it.</param>
    /// <returns>How the clone ended and what to tell the user, if anything.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when the request's group is given but is not a valid
    ///     group name; nothing was started.</exception>
    public async Task<CloneRepositoryResult> CloneRepositoryAsync(CloneRepositoryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.GroupName is not null)
        {
            ResolveAddTargetGroup(request.GroupName);
        }

        // A closed window clones nothing
        if (_disposed)
        {
            return new CloneRepositoryResult(CloneRepositoryOutcome.Canceled, null);
        }

        // One at a time: the button is disabled in this state, so this is the guard for any other caller
        if (!CanCloneRepository)
        {
            return new CloneRepositoryResult(
                CloneRepositoryOutcome.Refused,
                "A clone or another operation that can be canceled is still running; wait for it to end or cancel it, then clone again.");
        }

        var destination = NormalizeRepoPath(request.DestinationPath);
        SetCloneActive(true);
        try
        {
            var clone = await RunCloneAsync(request, destination);
            if (clone.Outcome != CloneRepositoryOutcome.Added)
            {
                return clone;
            }

            // The clone is on disk: add it the way every add is made
            var add = await EnqueueAddReposAsync([destination], request.GroupName);
            if (add.Canceled)
            {
                return new CloneRepositoryResult(
                    CloneRepositoryOutcome.ClonedNotAdded, $"'{destination}' was cloned but was not added to the list.");
            }

            var notice = DescribeAddOutcomes(add.Outcomes, request.GroupName);
            return notice is null
                ? new CloneRepositoryResult(CloneRepositoryOutcome.Added, null)
                : new CloneRepositoryResult(CloneRepositoryOutcome.ClonedNotAdded, $"{notice} The cloned folder is still on disk.");
        }
        finally
        {
            SetCloneActive(false);
        }
    }

    /// <summary>
    ///     Gets a value indicating whether a clone may be started now: false after the window closed,
    ///     while a clone (and the add that follows it) runs and while any other operation that can be
    ///     canceled shows in the progress strip; the window's Clone button is enabled by it.
    /// </summary>
    public bool CanCloneRepository => !_disposed && !_cloneActive && !GlobalProgress.HasCancelableOperation;

    /// <summary>
    ///     Gets the tooltip of the Clone button: what it does, or why it is unavailable right now.
    /// </summary>
    public string CloneRepositoryToolTip => CanCloneRepository
        ? "Clone a repository"
        : "Wait for the running clone or other operation to finish, or cancel it, before cloning again";

    /// <summary>
    ///     Whether a clone, including the add of its folder, is running (UI thread only).
    /// </summary>
    private bool _cloneActive;

    /// <summary>
    ///     Sets <see cref="_cloneActive"/> and tells the window when <see cref="CanCloneRepository"/>
    ///     may have changed.
    /// </summary>
    /// <param name="active">Whether a clone is running now.</param>
    private void SetCloneActive(bool active)
    {
        _cloneActive = active;
        OnCanCloneRepositoryChanged();
    }

    /// <summary>
    ///     Raises the change notifications of <see cref="CanCloneRepository"/> and
    ///     <see cref="CloneRepositoryToolTip"/>.
    /// </summary>
    private void OnCanCloneRepositoryChanged()
    {
        OnPropertyChanged(nameof(CanCloneRepository));
        OnPropertyChanged(nameof(CloneRepositoryToolTip));
    }

    /// <summary>
    ///     Follows the progress strip: the Clone button is enabled again when the last operation that
    ///     can be canceled has ended.
    /// </summary>
    /// <param name="sender">The progress view model.</param>
    /// <param name="e">The change.</param>
    private void OnGlobalProgressPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GlobalProgressViewModel.HasCancelableOperation))
        {
            OnCanCloneRepositoryChanged();
        }
    }

    /// <summary>
    ///     Runs git's clone off the UI thread under a progress operation, and ends the operation when
    ///     the work has ended however it ended.
    /// </summary>
    /// <param name="request">What to clone.</param>
    /// <param name="destination">The normalized destination.</param>
    /// <returns><see cref="CloneRepositoryOutcome.Added"/> when git succeeded (the caller adds the
    ///     card), otherwise how it ended.</returns>
    private async Task<CloneRepositoryResult> RunCloneAsync(CloneRepositoryRequest request, string destination)
    {
        // codeql[cs/missed-using-statement] The source is registered in _cloneCancellations so that closing the window can cancel the clone; it is removed and disposed in the finally block below
        var cancellation = new CancellationTokenSource();
        _cloneCancellations.Add(cancellation);
        // codeql[cs/missed-using-statement] Ended first in the finally block, before the work is forgotten and the cancellation source is unregistered and disposed; a using declaration would end it last
        var operation = GlobalProgress.Begin(
            $"Cloning {GetFolderDisplayName(destination)}...",
            () => cancellation.Cancel(),
            CloneCancelDescription);
        Task<GitCommandResult>? work = null;
        try
        {
            var gitPath = RepoCardViewModel.ResolveGitExecutablePath(_settings, _startupOptions);
            var timeouts = _gitTimeouts;
            work = _backgroundWork.RunAsync(
                () => new GitClient(gitPath, timeouts: timeouts).Clone(request.Url, destination, cancellation.Token),
                cancellation.Token);

            // Dispose waits for this task: git's stop and the removal of the partial folder happen in it
            _cloneWork.Add(work);
            var result = await work;
            if (_disposed)
            {
                return new CloneRepositoryResult(CloneRepositoryOutcome.Canceled, null);
            }

            return result.Succeeded
                ? new CloneRepositoryResult(CloneRepositoryOutcome.Added, null)
                : new CloneRepositoryResult(CloneRepositoryOutcome.Failed, $"Cloning failed: {DescribeCloneFailure(result)}");
        }
        catch (GitCloneCanceledException ex)
        {
            // Canceled, but the partial folder could not be removed (something still holds a file): a
            // deliberate cancel is silent, a folder left behind is not. The window closing says nothing
            Logger.LogWarning(ex, "The clone into {Destination} was canceled but left its working folder", destination);
            return new CloneRepositoryResult(
                CloneRepositoryOutcome.Canceled,
                _disposed ? null : $"Cloning was canceled. {SecretRedactor.Redact(ex.Message)}");
        }
        catch (OperationCanceledException)
        {
            // The user pressed Cancel (or the window closed): git was stopped and what it had written is
            // removed; nothing is said about a deliberate cancel
            return new CloneRepositoryResult(CloneRepositoryOutcome.Canceled, null);
        }
        catch (ArgumentException ex)
        {
            // The client names what is wrong with the address or the folder; the framework's
            // " (Parameter 'x')" suffix names a code parameter the user cannot see
            Logger.LogWarning(ex, "Cloning into {Destination} was refused", destination);
            var reason = SecretRedactor.Redact(ex.Message.Replace($" (Parameter '{ex.ParamName}')", string.Empty, StringComparison.Ordinal));
            return new CloneRepositoryResult(CloneRepositoryOutcome.Failed, $"Cloning failed: {reason}");
        }
        catch (Exception ex)
        {
            // Never thrown on: the caller is an async void event handler. The message is redacted
            // because git may echo the address, which may carry credentials
            Logger.LogWarning(ex, "Cloning into {Destination} failed", destination);
            return new CloneRepositoryResult(
                CloneRepositoryOutcome.Failed, $"Cloning failed: {SecretRedactor.SafeMessage(ex)}");
        }
        finally
        {
            operation.Dispose();
            if (work is not null)
            {
                _cloneWork.Remove(work);
            }

            _cloneCancellations.Remove(cancellation);
            cancellation.Dispose();
        }
    }

    /// <summary>
    ///     Words why git's clone did not succeed: git's own message, with credentials removed.
    /// </summary>
    /// <param name="result">The failed command's result.</param>
    /// <returns>The message.</returns>
    private static string DescribeCloneFailure(GitCommandResult result)
    {
        var text = (string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError).Trim();

        // Git opens its message with the progress line "Cloning into '<folder>'...", which says nothing
        // about why it failed; the reason is what follows
        var reason = string.Join(
            '\n',
            text.Split('\n').Select(line => line.TrimEnd()).Where(line => !line.StartsWith("Cloning into ", StringComparison.Ordinal)))
            .Trim();
        if (reason.Length > 0)
        {
            text = reason;
        }

        return text.Length == 0
            ? $"git exited with code {result.ExitCode}."
            : SecretRedactor.Redact(text);
    }

    /// <summary>
    ///     How the strip's Cancel button is named while a clone is shown.
    /// </summary>
    private static readonly GlobalProgressCancelDescription CloneCancelDescription = new(
        "Cancel cloning repository",
        "Stop cloning; the partly cloned folder is removed");

    /// <summary>
    ///     The background tasks of the clones that run, which <see cref="Dispose"/> waits for (UI
    ///     thread only).
    /// </summary>
    private readonly List<Task> _cloneWork = [];

    /// <summary>
    ///     The cancellations of the clones that run, which <see cref="Dispose"/> signals (UI thread
    ///     only).
    /// </summary>
    private readonly List<CancellationTokenSource> _cloneCancellations = [];

    /// <summary>
    ///     Runs one queued add once the adds before it have ended, and ends the shared progress
    ///     operation after the last add of its session.
    /// </summary>
    /// <param name="previous">The adds queued before this one; may have faulted, which does not stop
    ///     this one.</param>
    /// <param name="session">The session this add belongs to.</param>
    /// <param name="repoPaths">The folders to add, or <see langword="null"/> when
    ///     <paramref name="resolvePaths"/> produces them.</param>
    /// <param name="resolvePaths">Produces the folders' paths in the background, or
    ///     <see langword="null"/> when <paramref name="repoPaths"/> is given.</param>
    /// <param name="groupName">The group to put them in, or <see langword="null"/>.</param>
    /// <returns>What became of each folder.</returns>
    private async Task<AddReposBatchResult> RunQueuedAddAsync(
        Task previous,
        AddQueueSession session,
        IReadOnlyList<string>? repoPaths,
        Func<IReadOnlyList<string>>? resolvePaths,
        string? groupName)
    {
        try
        {
            // Adds never run at the same time: wait for the ones before, whatever became of them
            await Task.WhenAny(previous);

            var operation = session.Progress;
            operation.AllowCancel = true;
            operation.SetIndeterminate("Adding repositories...");

            // Paths that cost work to produce (the items of a drop or a picker) are converted here, in
            // the background, after the add's turn has come
            if (repoPaths is null)
            {
                try
                {
                    repoPaths = await _backgroundWork.RunAsync(resolvePaths!, session.Cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    return new AddReposBatchResult([], Canceled: true);
                }
            }

            var progress = new ImmediateProgress<AddReposProgress>(report =>
                operation.Report(
                    report.Completed,
                    report.Total,
                    $"Adding {report.Completed} of {report.Total} repositories..."));
            return await AddReposAsync(
                repoPaths,
                groupName,
                progress,
                session.Cancellation.Token,
                onSaving: () =>
                {
                    operation.AllowCancel = false;
                    operation.SetIndeterminate("Saving...");
                });
        }
        finally
        {
            session.Pending--;
            if (session.Pending == 0)
            {
                session.End();
                if (ReferenceEquals(_addSession, session))
                {
                    _addSession = null;
                    OnPropertyChanged(nameof(ShowEmptyState));
                }
            }
        }
    }

    /// <summary>
    ///     Adds folders as <see cref="EnqueueAddReposAsync"/> describes, reading each folder off the UI thread and
    ///     can be canceled until it saves; the body of every queued add.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Steps: plan on the UI thread (blank and duplicate paths dropped, which folders are already
    ///     listed, which git to run); read each folder through the shared refresh queue
    ///     (<see cref="RepoRefreshQueue"/>, a couple at a time across every repo read of the window, at
    ///     the priority of a visible card) (whether it exists, whether it is the
    ///     top folder of a Git repository and, for a repo not yet listed, its pin, branch and
    ///     committed agent folders - the slow part), reporting progress as each completes; then, on
    ///     the UI thread, commit the batch: one save and one list rebuild. The working-tree check of
    ///     the new repos is not made: it runs in the background when a card is first shown, and until
    ///     then the card shows its status as not checked yet.
    ///     </para>
    ///     <para>
    ///     Canceled (or the view model disposed) before the commit, nothing is saved or added. A
    ///     failed save asks the user through <see cref="AddSaveFailed"/> (see
    ///     <see cref="CommitAddBatchAsync"/>). The awaits resume on the caller's synchronization
    ///     context, which is the UI thread in the application, so every change to the list happens
    ///     there.
    ///     </para>
    /// </remarks>
    /// <param name="repoPaths">The folders' absolute paths, in the order to add them. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="groupName">The group to put the repos in, or <see langword="null"/>; when given it
    ///     must be a valid group name.</param>
    /// <param name="progress">Told how many folders have been checked, from 0 up to the total, or
    ///     <see langword="null"/>. Called on the thread the awaits resume on.</param>
    /// <param name="cancellationToken">Cancels the add before it saves.</param>
    /// <param name="onSaving">Called once the folders have been checked and the add is about to save,
    ///     or <see langword="null"/>; the strip shows "Saving..." from then on.</param>
    /// <returns>What became of each folder, or a canceled result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="repoPaths"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="groupName"/> is given but is
    ///     not a valid group name.</exception>
    internal async Task<AddReposBatchResult> AddReposAsync(
        IReadOnlyList<string> repoPaths,
        string? groupName,
        IProgress<AddReposProgress>? progress,
        CancellationToken cancellationToken,
        Action? onSaving = null)
    {
        ArgumentNullException.ThrowIfNull(repoPaths);
        if (groupName is not null)
        {
            ResolveAddTargetGroup(groupName);
        }

        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return new AddReposBatchResult([], Canceled: true);
        }

        // Plan on the UI thread: cheap, no file-system access
        var plan = PlanAddBatch(repoPaths);
        var total = plan.Folders.Count;
        progress?.Report(new AddReposProgress(0, total));

        // Read every folder in the background through the shared refresh queue (a couple at a time,
        // across everything else that reads repos); the results keep the request order
        var facts = new RepoFolderFacts[total];
        var completed = 0;
        var inspections = plan.Folders.Select(async (folder, index) =>
        {
            facts[index] = await _refreshQueue.EnqueueAsync(
                new RepoRefreshKey(NormalizeRepoPath(folder.Path), RepoRefreshKind.FolderInspection),
                RepoRefreshPriority.Visible,
                token => InspectFolder(folder.Path, folder.Listed, plan.GitExecutablePath, _gitTimeouts, token),
                reportsProgress: false,
                cancellationToken);
            progress?.Report(new AddReposProgress(Interlocked.Increment(ref completed), total));
        }).ToList();

        try
        {
            await Task.WhenAll(inspections);
        }
        catch (OperationCanceledException)
        {
            return new AddReposBatchResult([], Canceled: true);
        }

        // The last moment to stop: nothing has been saved or added yet
        // codeql[cs/constant-condition] _disposed is set by Dispose while the inspections above are awaited, so it can differ from its value at the start of the method
        if (_disposed || cancellationToken.IsCancellationRequested)
        {
            return new AddReposBatchResult([], Canceled: true);
        }

        onSaving?.Invoke();
        return await CommitAddBatchAsync(facts, groupName);
    }

    /// <summary>
    ///     Commits a background add on the UI thread, asking the user what to do when the save fails.
    /// </summary>
    /// <remarks>
    ///     Each attempt re-checks the folders against the list as it is at that moment and saves
    ///     everything in one confirmed write (see <see cref="ApplyAddCommitAsync"/>), applying the add
    ///     only once it is on disk, so a failed save changed nothing. The user is then asked through
    ///     <see cref="AddSaveFailed"/>: Retry tries again and asks again each time that save fails (the
    ///     loop), Discard (or no one to ask, or a closed window) gives up and reports the folders that
    ///     would have been added or moved as not saved, with the reason. Memory, the cards and the
    ///     displayed list are then as they were before the add, including the groups, order and
    ///     collapsed state of repos the add would have moved; a change the user made meanwhile is kept
    ///     and written in the background as usual.
    /// </remarks>
    /// <param name="facts">What was read about each folder, in request order.</param>
    /// <param name="groupName">The requested group, or <see langword="null"/>.</param>
    /// <returns>What became of each folder.</returns>
    private async Task<AddReposBatchResult> CommitAddBatchAsync(IReadOnlyList<RepoFolderFacts> facts, string? groupName)
    {
        while (true)
        {
            // Re-resolved on every attempt: the groups may have changed while the user was asked
            var commit = PrepareAddCommit(facts, groupName is null ? null : ResolveAddTargetGroup(groupName));
            string problem;
            try
            {
                await ApplyAddCommitAsync(commit);
                return new AddReposBatchResult(commit.Outcomes, Canceled: false);
            }
            catch (InvalidOperationException ex)
            {
                problem = SecretRedactor.SafeMessage(ex);
            }

            // Ask whether to try again; nobody to ask (or a closed window) means Discard
            var request = new SettingsSaveRetryRequest(
                $"The repositories could not be added because the settings could not be saved. {problem}\n\n" +
                "Retry to save again, or Discard to leave the list as it is.");
            if (_disposed || AddSaveFailed is null)
            {
                request.Respond(false);
            }
            else
            {
                AddSaveFailed.Invoke(this, request);
            }

            if (!await request.Answer || _disposed)
            {
                return new AddReposBatchResult(commit.ToSaveFailedOutcomes(problem), Canceled: false);
            }
        }
    }

    /// <summary>
    ///     Plans an add on the UI thread: drops blank and repeated paths, notes which folders are
    ///     already listed and which git executable to run, without touching the file system.
    /// </summary>
    /// <param name="repoPaths">The requested paths, in order.</param>
    /// <returns>The distinct, non-blank folders in request order, and the git executable.</returns>
    private AddBatchPlan PlanAddBatch(IEnumerable<string> repoPaths)
    {
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in RepoCards.Select(card => card.RepoPath).Concat(_settings.RecentRepos.Select(repo => repo.Path)))
        {
            listed.Add(NormalizeRepoPath(path));
        }

        var folders = repoPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .DistinctBy(NormalizeRepoPath, StringComparer.OrdinalIgnoreCase)
            .Select(path => new PlannedFolder(path, listed.Contains(NormalizeRepoPath(path))))
            .ToList();
        return new AddBatchPlan(folders, RepoCardViewModel.ResolveGitExecutablePath(_settings, _startupOptions));
    }

    /// <summary>
    ///     Reads what an add needs to know about one folder from the file system and git; safe on any
    ///     thread (it touches no view-model state).
    /// </summary>
    /// <remarks>
    ///     A path that is not a folder is <see cref="RepoFolderKind.Missing"/>, or
    ///     <see cref="RepoFolderKind.NotAFolder"/> when it is a file; a folder is checked for being the
    ///     top folder of a Git repository (see <see cref="GitClient.IsRepositoryRoot"/>, file system
    ///     only). Only for a Git repository root that is not listed are the card's cheap facts read
    ///     (its pin, branch, <c>HEAD</c> and committed agent folders, see
    ///     <see cref="RepoCardViewModel.ReadCheapFacts"/>), so the new card needs no git call on the UI
    ///     thread. The working tree is not checked.
    /// </remarks>
    /// <param name="path">The folder's path, as given.</param>
    /// <param name="listed">Whether the repo was listed when the add was planned.</param>
    /// <param name="gitExecutablePath">The git executable to run.</param>
    /// <param name="gitTimeouts">The time limits of the git commands, or <see langword="null"/> for
    ///     <see cref="GitClientTimeouts.Default"/>.</param>
    /// <param name="cancellationToken">Stops a running git when signaled (the window closed).</param>
    /// <returns>The facts.</returns>
    /// <exception cref="OperationCanceledException">Thrown when
    ///     <paramref name="cancellationToken"/> was signaled; git was stopped.</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread a test has
    ///     guarded (see <see cref="BlockingCallGuard"/>); nothing was read.</exception>
    internal static RepoFolderFacts InspectFolder(
        string path,
        bool listed,
        string gitExecutablePath,
        GitClientTimeouts? gitTimeouts = null,
        CancellationToken cancellationToken = default)
    {
        BlockingCallGuard.ThrowIfGuarded("folder inspection");
        var normalized = NormalizeRepoPath(path);
        if (!Directory.Exists(path))
        {
            return new RepoFolderFacts(
                path, normalized, File.Exists(path) ? RepoFolderKind.NotAFolder : RepoFolderKind.Missing, listed, null);
        }

        if (!GitClient.IsRepositoryRoot(path))
        {
            return new RepoFolderFacts(path, normalized, RepoFolderKind.NotAGitRepositoryRoot, listed, null);
        }

        var cheap = listed ? null : RepoCardViewModel.ReadCheapFacts(
            normalized, new GitClient(gitExecutablePath, timeouts: gitTimeouts), cache: null, cancellationToken);
        return new RepoFolderFacts(path, normalized, RepoFolderKind.GitRoot, listed, cheap);
    }

    /// <summary>
    ///     Decides, on the UI thread and against the list as it is now, what becomes of each folder of
    ///     an add, without changing anything.
    /// </summary>
    /// <remarks>
    ///     The checks, in order: a path that is not a folder is <see cref="AddRepoResult.Missing"/>, or
    ///     <see cref="AddRepoResult.NotAGitRepository"/> when it is a file (a dropped file); a repo that
    ///     is listed now (see <see cref="IsSameRepoPath"/>) is <see cref="AddRepoResult.AlreadyListed"/>
    ///     or, with a group and a card, moved into the group - it is never subject to the Git check, so
    ///     the repos already in the list are left as they are; a folder that is not the top folder of a
    ///     Git repository is <see cref="AddRepoResult.NotAGitRepository"/>; anything else is added,
    ///     stored in its normalized form (see <see cref="NormalizeRepoPath"/>). A folder added earlier
    ///     in the same batch counts as listed for the folders after it.
    /// </remarks>
    /// <param name="facts">What was read about each folder, in request order.</param>
    /// <param name="target">The canonical group to put the repos in, or <see langword="null"/>.</param>
    /// <returns>The outcomes and the steps that carry them out.</returns>
    private AddBatchCommit PrepareAddCommit(IReadOnlyList<RepoFolderFacts> facts, string? target)
    {
        // The list as it is now: the cards by normalized path, and every listed path
        var cards = new Dictionary<string, RepoCardViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in RepoCards)
        {
            cards.TryAdd(NormalizeRepoPath(card.RepoPath), card);
        }

        var listed = new HashSet<string>(cards.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var repo in _settings.RecentRepos)
        {
            listed.Add(NormalizeRepoPath(repo.Path));
        }

        var outcomes = new List<AddRepoOutcome>();
        var steps = new List<AddStep>();
        foreach (var folder in facts)
        {
            AddRepoResult result;
            if (folder.Kind == RepoFolderKind.Missing)
            {
                result = AddRepoResult.Missing;
            }
            else if (folder.Kind == RepoFolderKind.NotAFolder)
            {
                result = AddRepoResult.NotAGitRepository;
            }
            else if (listed.Contains(folder.NormalizedPath))
            {
                // Listed: moved into the group when there is one (and a card to move), else refused
                if (target is not null && cards.TryGetValue(folder.NormalizedPath, out var existing))
                {
                    steps.Add(new AddStep(null, null, existing));
                    result = AddRepoResult.MovedExisting;
                }
                else
                {
                    result = AddRepoResult.AlreadyListed;
                }
            }
            else if (folder.Kind != RepoFolderKind.GitRoot)
            {
                result = AddRepoResult.NotAGitRepository;
            }
            else
            {
                var pin = folder.Cheap?.Pin;
                var recentRepo = new RecentRepo
                {
                    Path = folder.NormalizedPath,
                    GroupName = target,
                    PinnedPackageName = pin?.PackageName,
                    PinnedPackageVersion = pin?.Version
                };
                steps.Add(new AddStep(recentRepo, folder.Cheap, null));
                listed.Add(folder.NormalizedPath);
                result = AddRepoResult.Added;
            }

            outcomes.Add(new AddRepoOutcome(folder.Path, result));
        }

        return new AddBatchCommit(target, outcomes, steps);
    }

    /// <summary>
    ///     Carries out a prepared add in the background: saves everything it changes in one confirmed
    ///     write and, only once that succeeded, applies it (see <see cref="AdoptAddCommit"/>).
    /// </summary>
    /// <remarks>
    ///     The candidate is a snapshot of the live settings with the add's change (see
    ///     <see cref="ApplyAddSteps"/>) applied, written by the background settings writer (see
    ///     <see cref="SaveConfirmedAsync"/>), so the window stays usable while it is written. A failed
    ///     save leaves memory, the cards and the displayed list exactly as they were. A batch that
    ///     changes nothing saves nothing.
    /// </remarks>
    /// <param name="commit">The prepared add.</param>
    /// <returns>A task that completes when the add was saved and applied.</returns>
    /// <exception cref="InvalidOperationException">Thrown (through the task) when the settings file
    ///     cannot be written; nothing changed.</exception>
    private Task ApplyAddCommitAsync(AddBatchCommit commit) =>
        commit.Steps.Count == 0
            ? Task.CompletedTask
            : SaveConfirmedAsync(
                settings => ApplyAddChange(settings, commit), () => AdoptAddCommit(commit), commit.Describe());

    /// <summary>
    ///     Applies an add's change to settings that are not the live ones (a candidate or the snapshot
    ///     written at the close) and repairs their group colors and order.
    /// </summary>
    /// <param name="target">The settings to change.</param>
    /// <param name="commit">The prepared add.</param>
    /// <returns><paramref name="target"/>, changed.</returns>
    private static AppSettings ApplyAddChange(AppSettings target, AddBatchCommit commit)
    {
        ApplyAddSteps(target, commit);
        target.RepairGroupSettings();
        return target;
    }

    /// <summary>
    ///     Applies an add that was saved: changes the live settings the same way, creates the new
    ///     cards, puts the cards in the stored order, rebuilds the list once and starts the new repos'
    ///     upgrade checks.
    /// </summary>
    /// <remarks>
    ///     The settings change (see <see cref="ApplyAddSteps"/>) appends the new entries, moves the
    ///     listed repos into the group at the bottom of their section, and opens the group when
    ///     anything joined it. It runs against the live settings as they are now, so a change the user
    ///     made while the add was saved (a repo removed, a group renamed) is kept. The cards are then put
    ///     in the stored order; a card that order does not hold (there is one card per stored path, the
    ///     one already listed first) leaves the list through <see cref="RemoveCard"/>, like any removed
    ///     card, and is not checked for upgrades.
    /// </remarks>
    /// <param name="commit">The prepared add.</param>
    private void AdoptAddCommit(AddBatchCommit commit)
    {
        ApplyAddSteps(_settings, commit);
        _settings.RepairGroupSettings();

        // Saved: create the new cards from what was read in the background (a folder read before it
        // was listed has facts; one whose facts are missing is refreshed in the background)
        var newCards = new List<RepoCardViewModel>();
        foreach (var step in commit.Steps.Where(step => step.NewRepo is not null))
        {
            var card = CreateCard(step.NewRepo!);
            if (step.Cheap is { } cheap)
            {
                card.ApplyCheapFacts(cheap);
            }
            else
            {
                _ = card.RefreshRepoStateAsync(
                    RepoRefreshPriority.Visible, cheapFacts: true, workingTree: false, cancellationToken: CancellationToken.None);
            }

            AttachCardEvents(card);
            newCards.Add(card);
        }

        // The cards follow the stored order, which the change set
        var candidates = RepoCards.Concat(newCards).ToList();
        var byPath = new Dictionary<string, RepoCardViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in candidates)
        {
            byPath.TryAdd(card.RepoPath, card);
        }

        var ordered = _settings.RecentRepos
            .Select(repo => byPath.GetValueOrDefault(repo.Path))
            .OfType<RepoCardViewModel>()
            .Distinct()
            .ToList();
        SyncCollection(RepoCards, ordered);

        // A card the stored order does not hold (a second card for a path that already has one) has
        // left the list: it goes the way of every removed card, so nothing keeps following it
        var kept = new HashSet<RepoCardViewModel>(ordered, ReferenceEqualityComparer.Instance);
        foreach (var dropped in candidates.Where(card => !kept.Contains(card)))
        {
            RemoveCard(dropped);
        }

        // The moved cards' group changed on their shared entries: tell their views, then rebuild once
        foreach (var step in commit.Steps.Where(step => step.MovedCard is not null))
        {
            step.MovedCard!.RaiseGroupPropertiesChanged();
        }

        UpdateDisplayedRepoCards();

        // The new cards' upgrade checks read package sources, so they run in the background
        BeginCardsUpgradeRefresh([.. newCards.Where(kept.Contains)]);
    }

    /// <summary>
    ///     The settings change of an add, run by <see cref="CommitSettingsChange"/> on the candidate and
    ///     then on the live settings; deterministic, as that requires.
    /// </summary>
    /// <remarks>
    ///     In request order: a new repo's entry is appended; a listed repo's entry gets the group and is
    ///     moved to the bottom of its section (after the section's last other entry, or the end of the
    ///     list when the section has no other entry), which makes the order the user's own. When anything
    ///     joined the group, the group is removed from the collapsed sections so the repos are visible.
    /// </remarks>
    /// <param name="settings">The settings to change.</param>
    /// <param name="commit">The prepared add.</param>
    private static void ApplyAddSteps(AppSettings settings, AddBatchCommit commit)
    {
        var joinedGroup = false;
        foreach (var step in commit.Steps)
        {
            if (step.NewRepo is { } newRepo)
            {
                settings.RecentRepos.Add(newRepo);
                joinedGroup |= commit.Target is not null;
                continue;
            }

            var entry = settings.RecentRepos.FirstOrDefault(
                repo => string.Equals(repo.Path, step.MovedCard!.RepoPath, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                continue;
            }

            entry.GroupName = commit.Target;
            if (MoveToSectionEnd(settings.RecentRepos, entry))
            {
                settings.HasUserRepoOrder = true;
            }

            joinedGroup = true;
        }

        if (joinedGroup && commit.Target is { } target)
        {
            settings.CollapsedGroups?.RemoveAll(name => RepoGroupName.Comparer.Equals(name, target));
        }
    }

    /// <summary>
    ///     Moves an entry to the bottom of its section in a repo list: after the last other entry of the
    ///     same section, or to the end of the list when the section has no other entry. The list
    ///     instance is kept (the settings share it by reference).
    /// </summary>
    /// <param name="repos">The repo list.</param>
    /// <param name="entry">The entry to move; it is in <paramref name="repos"/>.</param>
    /// <returns><see langword="true"/> when the order changed.</returns>
    private static bool MoveToSectionEnd(List<RecentRepo> repos, RecentRepo entry)
    {
        var section = GetSectionOf(entry);
        var ordered = repos.Where(other => !ReferenceEquals(other, entry)).ToList();
        var index = ordered.FindLastIndex(other =>
            GetSectionOf(other) is var otherSection &&
            otherSection.Kind == section.Kind &&
            RepoGroupName.Comparer.Equals(otherSection.Name, section.Name)) + 1;
        if (index == 0)
        {
            index = ordered.Count;
        }

        ordered.Insert(index, entry);
        if (ordered.SequenceEqual(repos, ReferenceEqualityComparer.Instance))
        {
            return false;
        }

        repos.Clear();
        repos.AddRange(ordered);
        return true;
    }

    /// <summary>
    ///     Gets the section a repo entry is listed in, by the same rule as
    ///     <see cref="GetSectionOf(RepoCardViewModel)"/> for its card.
    /// </summary>
    /// <param name="repo">The entry.</param>
    /// <returns>The section's kind and display name.</returns>
    private static (RepoGroupKind Kind, string Name) GetSectionOf(RecentRepo repo)
    {
        if (repo.IsFavorite)
        {
            return (RepoGroupKind.Favorites, RepoGroupName.FavoritesName);
        }

        return RepoGroupName.Sanitize(repo.GroupName) is { } group
            ? (RepoGroupKind.Group, group)
            : (RepoGroupKind.Ungrouped, RepoGroupName.UngroupedName);
    }

    /// <summary>
    ///     One folder of a planned add.
    /// </summary>
    /// <param name="Path">The folder's path, as given.</param>
    /// <param name="Listed">Whether the repo was listed when the add was planned.</param>
    private sealed record PlannedFolder(string Path, bool Listed);

    /// <summary>
    ///     A planned add: its folders and the git executable to read them with.
    /// </summary>
    /// <param name="Folders">The distinct, non-blank folders in request order.</param>
    /// <param name="GitExecutablePath">The git executable.</param>
    private sealed record AddBatchPlan(IReadOnlyList<PlannedFolder> Folders, string GitExecutablePath);

    /// <summary>
    ///     One change a commit makes: a new repo (with the facts read for its card) or a listed repo
    ///     moved into the group.
    /// </summary>
    /// <param name="NewRepo">The new entry, or <see langword="null"/> for a move.</param>
    /// <param name="Cheap">The new card's facts, or <see langword="null"/> when not read.</param>
    /// <param name="MovedCard">The card of the listed repo to move, or <see langword="null"/> for an
    ///     add.</param>
    private sealed record AddStep(RecentRepo? NewRepo, RepoCheapFacts? Cheap, RepoCardViewModel? MovedCard);

    /// <summary>
    ///     A prepared add: the outcomes it gives and the steps that carry them out.
    /// </summary>
    /// <param name="Target">The canonical group, or <see langword="null"/>.</param>
    /// <param name="Outcomes">One outcome per folder, in request order.</param>
    /// <param name="Steps">The changes, in request order.</param>
    private sealed record AddBatchCommit(string? Target, IReadOnlyList<AddRepoOutcome> Outcomes, IReadOnlyList<AddStep> Steps)
    {
        /// <summary>
        ///     Gets the outcomes when the save failed: every folder that would have been added or moved
        ///     is <see cref="AddRepoResult.SaveFailed"/> with the reason; the others keep their outcome.
        /// </summary>
        /// <param name="problem">Why the settings could not be saved, safe to show.</param>
        /// <returns>The outcomes.</returns>
        public IReadOnlyList<AddRepoOutcome> ToSaveFailedOutcomes(string problem) =>
        [
            .. Outcomes.Select(outcome => outcome.Result is AddRepoResult.Added or AddRepoResult.MovedExisting
                ? new AddRepoOutcome(outcome.Path, AddRepoResult.SaveFailed, problem)
                : outcome)
        ];

        /// <summary>
        ///     Describes what the add changes, for the log of a close that could not save it.
        /// </summary>
        /// <remarks>
        ///     Reads the moved cards' paths, so it is called on the UI thread.
        /// </remarks>
        /// <returns>The repos it adds and moves, and the group it puts them in.</returns>
        public string Describe()
        {
            var added = Steps.Where(step => step.NewRepo is not null).Select(step => step.NewRepo!.Path).ToList();
            var moved = Steps.Where(step => step.MovedCard is not null).Select(step => step.MovedCard!.RepoPath).ToList();
            var parts = new List<string>();
            if (added.Count > 0)
            {
                parts.Add("adding " + string.Join(", ", added));
            }

            if (moved.Count > 0)
            {
                parts.Add("moving " + string.Join(", ", moved));
            }

            var group = Target is null ? string.Empty : $" into group '{Target}'";
            return $"the add ({string.Join(" and ", parts)}){group}";
        }
    }

    /// <summary>
    ///     The adds that run one after the other under one progress operation and one Cancel.
    /// </summary>
    private sealed class AddQueueSession
    {
        /// <summary>
        ///     Whether the session has ended.
        /// </summary>
        private bool _ended;

        /// <summary>
        ///     Initializes a session and shows its progress operation.
        /// </summary>
        /// <param name="owner">The view model whose strip shows it.</param>
        public AddQueueSession(MainWindowViewModel owner)
        {
            Progress = owner.GlobalProgress.Begin("Adding repositories...", Cancel);
        }

        /// <summary>
        ///     Gets the cancellation shared by the session's adds.
        /// </summary>
        public CancellationTokenSource Cancellation { get; } = new();

        /// <summary>
        ///     Gets the session's progress operation.
        /// </summary>
        public GlobalProgressOperation Progress { get; }

        /// <summary>
        ///     Gets or sets how many of the session's adds have not ended yet.
        /// </summary>
        public int Pending { get; set; }

        /// <summary>
        ///     Cancels the session's adds (once it has ended, nothing is left to cancel).
        /// </summary>
        public void Cancel()
        {
            if (!_ended)
            {
                Cancellation.Cancel();
            }
        }

        /// <summary>
        ///     Ends the session: removes its progress operation and releases its cancellation.
        /// </summary>
        public void End()
        {
            if (_ended)
            {
                return;
            }

            _ended = true;
            Progress.Dispose();
            Cancellation.Dispose();
        }
    }

    /// <summary>
    ///     An <see cref="IProgress{T}"/> that reports on the calling thread at once, unlike
    ///     <see cref="Progress{T}"/>, which posts; the add reports from its UI-thread continuations, so
    ///     the strip is updated in step with the work.
    /// </summary>
    /// <typeparam name="T">The report type.</typeparam>
    /// <param name="report">What to do with each report.</param>
    private sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
    {
        /// <inheritdoc />
        public void Report(T value) => report(value);
    }

    /// <summary>
    ///     The most folder names one category of <see cref="DescribeAddOutcomes"/>'s summary lists
    ///     before it says how many more there are, so the message box stays a manageable size.
    /// </summary>
    private const int MaxNamesPerSummaryLine = 5;

    /// <summary>
    ///     Words what the user needs to know about an add: nothing when everything was added, the
    ///     single-add message for one folder, or one combined summary for several.
    /// </summary>
    /// <remarks>
    ///     A single folder gets the same messages a single add always gave, with the reason made
    ///     specific (already listed, missing, not a Git repository, could not be saved, moved into the
    ///     group); an added folder, or one whose move failed (already reported), needs no message.
    ///     Several folders get one message, so a drop of many folders never opens a box per folder:
    ///     <c>Added N of M folders.</c> followed by one line per kind of outcome that occurred, each
    ///     naming the folders (at most five, then how many more). Pure.
    /// </remarks>
    /// <param name="outcomes">What became of each folder (see <see cref="EnqueueAddReposAsync"/>).</param>
    /// <param name="groupName">The group the folders were added to, or <see langword="null"/>.</param>
    /// <returns>The message, or <see langword="null"/> when there is nothing to tell.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outcomes"/> is
    ///     <see langword="null"/>.</exception>
    internal static string? DescribeAddOutcomes(IReadOnlyList<AddRepoOutcome> outcomes, string? groupName)
    {
        ArgumentNullException.ThrowIfNull(outcomes);

        // One folder: the single-add messages
        if (outcomes.Count == 1)
        {
            var (path, result, saveProblem) = outcomes[0];
            return result switch
            {
                AddRepoResult.MovedExisting =>
                    $"'{path}' is already in the list, so it was moved into the group \"{groupName}\".",
                AddRepoResult.AlreadyListed => $"'{path}' could not be added: it is already in the list.",
                AddRepoResult.Missing => $"'{path}' could not be added: it does not exist.",
                AddRepoResult.NotAGitRepository =>
                    $"'{path}' could not be added: it is not the top folder of a Git repository " +
                    "(it has no .git folder or file).",
                AddRepoResult.SaveFailed => $"'{path}' could not be added. {saveProblem}",
                _ => null
            };
        }

        // Several folders: silent when all were added, otherwise one summary by kind of outcome
        if (outcomes.All(outcome => outcome.Result == AddRepoResult.Added))
        {
            return null;
        }

        var added = outcomes.Count(outcome => outcome.Result == AddRepoResult.Added);
        var lines = new List<string> { $"Added {added} of {outcomes.Count} folders." };
        AddSummaryLine(lines, outcomes, $"Already in the list, moved into \"{groupName}\"", AddRepoResult.MovedExisting);
        AddSummaryLine(lines, outcomes, "Already in the list", AddRepoResult.AlreadyListed);
        AddSummaryLine(
            lines, outcomes, "Not the top folder of a Git repository (no .git folder or file)", AddRepoResult.NotAGitRepository);
        AddSummaryLine(lines, outcomes, "Not found", AddRepoResult.Missing);
        AddSummaryLine(lines, outcomes, "Not saved", AddRepoResult.SaveFailed);
        var problem = outcomes.FirstOrDefault(outcome => outcome.Problem is not null)?.Problem;
        if (problem is not null)
        {
            lines.Add(problem);
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    ///     Adds one line of the multi-folder summary, naming the folders that had one of the given
    ///     outcomes, when there are any.
    /// </summary>
    /// <param name="lines">The summary's lines so far.</param>
    /// <param name="outcomes">Every folder's outcome.</param>
    /// <param name="caption">The line's caption, for example <c>Not found</c>.</param>
    /// <param name="results">The outcomes the line covers.</param>
    private static void AddSummaryLine(
        List<string> lines, IReadOnlyList<AddRepoOutcome> outcomes, string caption, params AddRepoResult[] results)
    {
        var names = outcomes
            .Where(outcome => results.Contains(outcome.Result))
            .Select(outcome => GetFolderDisplayName(outcome.Path))
            .ToList();
        if (names.Count == 0)
        {
            return;
        }

        var shown = string.Join(", ", names.Take(MaxNamesPerSummaryLine));
        var more = names.Count > MaxNamesPerSummaryLine ? $" and {names.Count - MaxNamesPerSummaryLine} more" : string.Empty;
        lines.Add($"{caption}: {shown}{more}.");
    }

    /// <summary>
    ///     Gets the short name a summary uses for a folder: its last path segment, or the whole path
    ///     when it has none (a drive root).
    /// </summary>
    /// <param name="path">The folder's path.</param>
    /// <returns>The display name.</returns>
    private static string GetFolderDisplayName(string path)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    /// <summary>
    ///     Gets the form of a repo path that identifies its folder: the full path without a trailing
    ///     directory separator, while a root (such as <c>C:\</c> or <c>/</c>) keeps the separator it
    ///     needs.
    /// </summary>
    /// <remarks>
    ///     New entries are stored in this form; entries saved before are left as they were and are
    ///     matched through <see cref="IsSameRepoPath"/>. Performs no file-system I/O. A path the
    ///     platform cannot make full (an invalid path) is returned as given, so it is still compared
    ///     and later reported as missing rather than throwing.
    /// </remarks>
    /// <param name="path">The repo path.</param>
    /// <returns>The normalized path.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is
    ///     <see langword="null"/>.</exception>
    internal static string NormalizeRepoPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    /// <summary>
    ///     Tells whether two repo paths name the same folder: their normalized forms (see
    ///     <see cref="NormalizeRepoPath"/>) are equal ignoring letter case, so a folder written with
    ///     and without a trailing directory separator, or in another letter case, is one repo.
    /// </summary>
    /// <param name="first">One repo path.</param>
    /// <param name="second">The other repo path.</param>
    /// <returns><see langword="true"/> when both paths name the same folder.</returns>
    /// <exception cref="ArgumentNullException">Thrown when either path is
    ///     <see langword="null"/>.</exception>
    internal static bool IsSameRepoPath(string first, string second) =>
        string.Equals(NormalizeRepoPath(first), NormalizeRepoPath(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     Removes a repo card from the recent-repos list, unconditionally, and persists the
    ///     updated settings.
    /// </summary>
    /// <remarks>
    ///     This method itself performs no confirmation - per the plan's event-based
    ///     view/view-model separation, <c>MainWindow</c>'s code-behind is responsible for showing
    ///     a confirmation dialog (via <c>ConfirmationWindow</c>) before calling this, in response
    ///     to <paramref name="card"/> raising <see cref="RepoCardViewModel.RemoveRequested"/>.
    ///     The removal is applied at once and saved in the background (see
    ///     <see cref="CommitSettingsChange"/>); the removed card is retired (see
    ///     <see cref="RepoCardViewModel.Retire"/>) so nothing it still has running can report back.
    /// </remarks>
    /// <param name="card">The card to remove.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="card"/> is
    ///     <see langword="null"/>.</exception>
    public void RemoveRepo(RepoCardViewModel card)
    {
        ArgumentNullException.ThrowIfNull(card);

        CommitSettingsChange(settings => settings.RecentRepos.RemoveAll(
            r => string.Equals(r.Path, card.RepoPath, StringComparison.OrdinalIgnoreCase)));
        RemoveCard(card);

        UpdateDisplayedRepoCards();
    }

    /// <summary>
    ///     Replaces the current settings with <paramref name="updated"/> (preserving the
    ///     repo list and its order, the collapsed sections and the group colors and order, which are
    ///     only ever changed from the main window, e.g. via <see cref="EnqueueAddReposAsync"/>/
    ///     <see cref="RemoveRepo"/>/<see cref="MoveCard"/>/<see cref="DropCard"/>/<see cref="SetGroupColor"/>/<see cref="MoveGroup"/>),
    ///     persists them in the background (adopting them only once that succeeded), invalidates the shared
    ///     <see cref="PackageVersionCache"/> for each package source that was changed or removed
    ///     (cached results for an edited source would otherwise be silently reused; sources that
    ///     did not change keep theirs), and
    ///     starts re-running each card's cheap refresh (pin file, branch, committed-files badge,
    ///     whether the pin's source is configured) in the background so those properties reflect any
    ///     changed package-source/git-path settings, then the background upgrade-availability check
    ///     (<see cref="BeginUpgradeRefresh()"/>) against the new sources.
    /// </summary>
    /// <remarks>
    ///     The save is a confirmed write made by the background settings writer on a worker thread (see
    ///     <see cref="SaveConfirmedAsync"/>), so the window is not frozen while the file is written; the
    ///     returned task completes once it was saved and adopted. A change made in the main window
    ///     meanwhile is kept and written after it. The card refresh runs in the
    ///     background through the shared refresh queue (see <see cref="RefreshCardsAfterSettingsAsync"/>),
    ///     reading git off the UI thread and showing "Refreshing repositories {n} of {total}..." in
    ///     <see cref="GlobalProgress"/>, so the
    ///     window stays usable however many repos are listed. <see cref="PendingRefresh"/> (and
    ///     <see cref="RecheckAfterSettingsClosed"/> after a save) completes when the refresh and the
    ///     upgrade check that follows it have finished.
    ///     Deliberately refreshes only the cards' cheap facts rather than running a full
    ///     <see cref="RepoCardViewModel.RefreshAsync"/> for every card: the
    ///     <c>git status</c> call scans the whole working tree, so refreshing every tracked repo's
    ///     dirty status could take long for a large or slow/networked
    ///     repo list. A fresh Git status check is instead requested only for the cards that
    ///     actually need one - those that reappeared (were missing, now present) since they were
    ///     last checked (unlike a newly-constructed card, an already-realized card's one-time
    ///     lazy <see cref="RepoCardViewModel.RefreshDirtyStatusInBackgroundAsync"/> trigger in
    ///     <c>MainWindow.axaml.cs</c> will not fire again for it), or every present card when
    ///     <see cref="AppSettings.GitExecutablePath"/> itself changed - a previously-cached
    ///     <see cref="RepoCardViewModel.CanPull"/>/<see cref="RepoCardViewModel.PullTooltip"/>
    ///     computed against the old executable could otherwise keep being shown even though
    ///     subsequent Pull operations use the newly configured one.
    /// </remarks>
    /// <param name="updated">The updated settings, typically built by
    ///     <see cref="SettingsWindowViewModel.SaveCommand"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="updated"/> is
    ///     <see langword="null"/>.</exception>
    /// <returns>A task that completes when the settings were saved and adopted.</returns>
    /// <exception cref="InvalidOperationException">Thrown, before anything is saved, when a source
    ///     location embeds a credential; thrown through the task when the settings file cannot be
    ///     written. Either way the current settings are left unchanged (the candidate is adopted only
    ///     after it has been persisted).</exception>
    public Task ApplySettingsAsync(AppSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);

        // Refuse a credential-bearing source before anything is saved or adopted, so the rejected
        // values never reach the file or the live in-memory settings
        var problem = updated.GetEffectiveSources()
            .Select(source => source.GetCredentialProblem())
            .FirstOrDefault(found => found is not null);
        if (problem is not null)
        {
            throw new InvalidOperationException($"Settings were not applied. {problem}");
        }

        // The candidate: the new settings with the user's repos and organizing choices as they are
        // now, as a snapshot the writer can write while the window keeps running. Written in the
        // background; adopted only once it is on disk, so a failed write (thrown through the task)
        // leaves the live settings as they were and a later save can never write the rejected values
        return SaveConfirmedAsync(
            settings => WithOrganizingFrom(updated, settings), () => AdoptSettings(updated), "the Settings window's settings");
    }

    /// <summary>
    ///     Builds what a Settings save writes: a snapshot of the new settings with the repos and
    ///     organizing choices of other settings (the live ones, or the snapshot written at the close).
    /// </summary>
    /// <param name="updated">The new settings from the Settings window; left untouched.</param>
    /// <param name="organizing">A snapshot holding the repos and organizing choices to keep; nobody
    ///     changes it any more, and it is left untouched (the repos are copied before the candidate's
    ///     launch profile references are repaired).</param>
    /// <returns>The settings to write.</returns>
    internal static AppSettings WithOrganizingFrom(AppSettings updated, AppSettings organizing)
    {
        var candidate = updated.CreateSnapshot();
        candidate.RecentRepos = [.. (organizing.RecentRepos ?? []).Select(repo => repo.Clone())];
        candidate.HasUserRepoOrder = organizing.HasUserRepoOrder;
        candidate.CollapsedGroups = organizing.CollapsedGroups;
        candidate.GroupColors = organizing.GroupColors;
        candidate.GroupOrder = organizing.GroupOrder;
        candidate.GroupParents = organizing.GroupParents;
        candidate.GroupLaunchProfiles = organizing.GroupLaunchProfiles;

        // The repos and groups keep their launch profile defaults unless the save removed the profile
        candidate.RepairGroupSettings();

        // The time of the last release check is not the Settings window's to change: a check that
        // ended while the window was open is kept
        candidate.LastUpdateCheck = organizing.LastUpdateCheck;
        return candidate;
    }

    /// <summary>
    ///     Adopts settings from the Settings window once they were saved: keeps the live repo list and
    ///     organizing choices, refreshes every card's Launch label and tooltip, applies the theme, drops the cached results of changed sources, makes the
    ///     running checks forget the source failures they recorded (a group Refresh or Switch branch, which
    ///     the save does not cancel, included) and starts the cards' refresh and the upgrade check (see
    ///     <see cref="ApplySettingsAsync"/>).
    /// </summary>
    /// <param name="updated">The settings that were saved.</param>
    private void AdoptSettings(AppSettings updated)
    {
        var gitExecutablePathChanged = !string.Equals(
            _settings.GitExecutablePath, updated.GitExecutablePath, StringComparison.Ordinal);

        // Note which sources were configured before the swap so cached results for any that were
        // edited or removed can be dropped afterwards
        var previousSources = _settings.GetEffectiveSources().ToList();

        // The live repo list and organizing choices are kept, including a change made while the
        // settings were saved (it is written by the save scheduled after this, see SaveConfirmedAsync)
        updated.RecentRepos = _settings.RecentRepos;
        updated.HasUserRepoOrder = _settings.HasUserRepoOrder;
        updated.CollapsedGroups = _settings.CollapsedGroups;
        updated.GroupColors = _settings.GroupColors;
        updated.GroupOrder = _settings.GroupOrder;
        updated.GroupParents = _settings.GroupParents;
        updated.GroupLaunchProfiles = _settings.GroupLaunchProfiles;
        updated.LastUpdateCheck = _settings.LastUpdateCheck;
        _settings = updated;

        // A launch profile the save removed is forgotten by the repos and groups that chose it
        _settings.RepairGroupSettings();
        OnPropertyChanged(nameof(Settings));

        // The profiles or the default the save changed show on every card's Launch label and tooltip now,
        // not only when its own refresh below ends
        RaiseCardsLaunchProfileChanged();

        // The switch and Reset of the release choices take effect on the notice at once
        UpdateNotice.SettingsChanged();

        // The new settings are saved: make the theme choice take effect straight away, without a
        // restart. A rejected save never reaches here, so a refused value is never applied.
        _applyTheme?.Invoke(updated.Theme);

        InvalidateChangedSources(previousSources, updated.GetEffectiveSources());

        // The source failures the running checks recorded were met before the save: the user may have
        // signed in with Test connection, or the save may have pointed a source somewhere else. A group
        // Refresh is not canceled below and goes on, so it must read those sources again rather than
        // give its later cards the old failure; the checks canceled below lose nothing by forgetting
        ForgetRecordedSourceFailures();

        // Every check still running was started for the previous settings: this refresh, and the
        // upgrade check it starts when it is done, supersede them
        var previousRefresh = _refreshCancellation;
        var cancellation = new CancellationTokenSource();
        _refreshCancellation = cancellation;
        if (previousRefresh is not null)
        {
            previousRefresh.Cancel();
            previousRefresh.Dispose();
        }

        CancelPeriodicRecheck();

        // The cards are refreshed in the background (git runs for each), showing progress; the
        // upgrade check against the new sources follows
        var generation = ++_settingsRefreshGeneration;
        PendingRefresh = RefreshCardsAfterSettingsAsync(generation, gitExecutablePathChanged, cancellation.Token);
    }
    /// <summary>
    ///     Refreshes every card after the settings were saved - its cheap checks and, where needed, its
    ///     working-tree check - through the shared refresh queue, then rebuilds the list once and starts
    ///     the upgrade check against the new sources.
    /// </summary>
    /// <remarks>
    ///     Each card's cheap facts are queued at background priority in display order (the cards shown
    ///     first, then the collapsed and filtered-out ones) and counted in the queue's progress wave, so
    ///     the strip shows "Refreshing repositories {n} of {total}..." without Cancel (the refresh only
    ///     reads) and the window stays usable however many repos are listed; the queue runs only a
    ///     couple of reads at a time across everything that reads repos. A card whose folder came back,
    ///     or every present card when the git executable changed, also gets a fresh working-tree check
    ///     (see <see cref="ApplySettingsAsync"/>). Counted as a launch-style check while it runs, so the
    ///     periodic round does not start meanwhile. A newer <see cref="ApplySettingsAsync"/> supersedes it:
    ///     the superseded one neither rebuilds the list nor starts the upgrade check (the card-level
    ///     generations already make the newest read win). <see cref="Dispose"/> cancels it.
    /// </remarks>
    /// <param name="generation">This refresh's number (see <see cref="_settingsRefreshGeneration"/>).</param>
    /// <param name="gitExecutablePathChanged">Whether the git executable setting changed.</param>
    /// <param name="cancellationToken">Gives up the reads that have not started.</param>
    /// <returns>A task that completes when the cards were refreshed and the upgrade check that
    ///     follows has finished; cancellation is not an error.</returns>
    private async Task RefreshCardsAfterSettingsAsync(
        int generation, bool gitExecutablePathChanged, CancellationToken cancellationToken)
    {
        // Display order: the cards on screen first, then the rest
        var cards = DisplayedRepoCards.Concat(RepoCards).Distinct().ToList();
        Interlocked.Increment(ref _launchChecksInFlight);
        try
        {
            var refreshes = cards.Select(async card =>
            {
                var wasMissing = card.IsMissing;
                await card.RefreshRepoStateAsync(
                    RepoRefreshPriority.Background,
                    cheapFacts: true,
                    workingTree: false,
                    reportsProgress: true,
                    cancellationToken);
                if (!cancellationToken.IsCancellationRequested && !card.IsMissing && (wasMissing || gitExecutablePathChanged))
                {
                    await card.RefreshRepoStateAsync(
                        RepoRefreshPriority.Background,
                        cheapFacts: false,
                        workingTree: true,
                        cancellationToken: cancellationToken);
                }
            }).ToList();

            await Task.WhenAll(refreshes);
        }
        finally
        {
            Interlocked.Decrement(ref _launchChecksInFlight);
        }

        // A newer save took over (it rebuilds and checks itself), or the window closed
        if (_disposed || cancellationToken.IsCancellationRequested || generation != _settingsRefreshGeneration)
        {
            return;
        }

        UpdateDisplayedRepoCards();

        // Re-check upgrades against the new sources in the background
        await BeginUpgradeRefresh();
    }

    /// <summary>
    ///     Shows the shared refresh queue's current wave of counted reads in
    ///     <see cref="GlobalProgress"/>: "Refreshing repositories {n} of {total}..." without Cancel while
    ///     the wave runs, and nothing once it ended.
    /// </summary>
    /// <remarks>
    ///     The queue posts its progress to the UI thread's synchronization context in the application
    ///     (it was created there), so the global progress is only changed on the UI thread. A closed
    ///     window shows nothing more.
    /// </remarks>
    /// <param name="sender">The queue.</param>
    /// <param name="progress">The wave's progress.</param>
    private void OnRefreshQueueProgressChanged(object? sender, RepoRefreshProgress progress)
    {
        if (!progress.IsActive || _disposed)
        {
            _refreshProgress?.Dispose();
            _refreshProgress = null;
            return;
        }

        var text = $"Refreshing repositories {progress.Completed} of {progress.Total}...";
        _refreshProgress ??= GlobalProgress.Begin(text);
        _refreshProgress.Report(progress.Completed, progress.Total, text);
    }

    /// <summary>
    ///     Gets the task of the most recently started background upgrade check, so a caller (a
    ///     test, or code that must wait for the cards to settle) can await it; completed when no
    ///     check has been started.
    /// </summary>
    internal Task PendingRefresh { get; private set; } = Task.CompletedTask;

    /// <summary>
    ///     Starts checking, in the background and without blocking the UI thread, whether a newer
    ///     package version is available for every repo card, canceling any such check still
    ///     running.
    /// </summary>
    /// <remarks>
    ///     Called by the main window once it is shown, and after settings change. Each card reads
    ///     only the source its pin names; at most a few cards read sources at the same time so a
    ///     long recent-repos list cannot flood a slow source. A failing source only affects the
    ///     cards pinned to it. A card busy with an action of its own when its turn comes is skipped
    ///     and checked once that action ends (see <see cref="CheckUpgradesAsync"/>).
    /// </remarks>
    /// <returns>A task that completes when every card's check has finished (also available as
    ///     <see cref="PendingRefresh"/>).</returns>
    public Task BeginUpgradeRefresh() => StartUpgradeRefresh([.. RepoCards]);

    /// <summary>
    ///     Starts the background upgrade check for the given cards - those of repos that were just added,
    ///     or a card whose action ended owing a check - without canceling the check of the other cards.
    /// </summary>
    /// <param name="cards">The cards to check; nothing starts for none.</param>
    private void BeginCardsUpgradeRefresh(IReadOnlyList<RepoCardViewModel> cards)
    {
        // A disposed view model (the window closed) starts no check
        if (_disposed || cards.Count == 0)
        {
            return;
        }

        var token = _refreshCancellation?.Token ?? CancellationToken.None;
        var previous = PendingRefresh;
        PendingRefresh = Task.WhenAll(previous, CheckUpgradesAsync(cards, token));
    }

    /// <summary>
    ///     Checks again, in the background, the repo cards that show a package source problem or a
    ///     failed upgrade check, once the Settings window has closed.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     While the Settings window is open the user may sign in to a source with
    ///     <b>Test connection</b>, or the network may have come back; without this the cards would
    ///     keep showing "Sign-in needed" (or a failed check) until the next periodic round. When the
    ///     settings were saved, <see cref="ApplySettingsAsync"/> has already started the check of every
    ///     card and made the running checks forget their recorded source failures (see
    ///     <see cref="AdoptSettings"/>), so nothing more is started and the pending check is returned -
    ///     the cards are never checked twice for one Settings session.
    ///     </para>
    ///     <para>
    ///     Otherwise only the cards that a periodic round would check (not busy, folder present, a
    ///     pin) and that show a source problem or a failed check, or whose background check is
    ///     reading a source at this moment, are checked; a card whose state is already known reads
    ///     no source. A card in the middle of a background check is included because its read began
    ///     before the sign-in: if that read fails it would put "Sign-in needed" on the card when it
    ///     finishes, so a newer check of the card is started and, the newest check of a card being
    ///     the one whose result is shown, the older one's result is ignored. A card that becomes busy
    ///     with an action of its own while it waits for its turn is skipped when the turn comes and
    ///     checked once that action ends (see
    ///     <see cref="CheckUpgradesAsync"/>). The check is the
    ///     background one: it never asks the user to sign in, and it uses the credentials of this
    ///     session's <see cref="PackageCredentialContext"/> - the same store the connection test
    ///     signs in to - so a sign-in typed during the test is used. Failures are never cached, so
    ///     each of these cards reads its source again. Like the check of an added repo it does not
    ///     cancel a check that is running, it is canceled by a later full check or by
    ///     <see cref="Dispose"/>, and it holds off the periodic round while it runs. Must be called
    ///     on the UI thread.
    ///     </para>
    ///     <para>
    ///     A check that is running (a periodic round, a launch-style check, a group Refresh or a group
    ///     Switch branch) may have
    ///     recorded a source failure in its <see cref="SourceFailureMemo"/> before the sign-in; when
    ///     Settings closes without a save it is made to forget it here (see
    ///     <see cref="ForgetRecordedSourceFailures"/>; a save already did so when the settings were
    ///     adopted), even when no card needs this re-check, so the cards it checks from now on read the
    ///     source again instead of being given the old failure - which, as the newer check of the card,
    ///     would replace what this re-check shows. A read that is still in flight cannot record its
    ///     failure afterwards either (the memo moves to a new generation when it is cleared). The
    ///     package-version cache is not cleared: it never holds a failure, so the source behind a
    ///     problem has no listing to serve, and the listings it holds for sources that answered are
    ///     within their five minutes, as for any background check.
    ///     </para>
    /// </remarks>
    /// <param name="settingsSaved"><see langword="true"/> when the Settings window saved the
    ///     settings (its <see cref="SettingsWindowViewModel.Saved"/> event was raised) before it
    ///     closed; <see langword="false"/> when it was canceled or closed without saving.</param>
    /// <returns>A task that completes when the checks it started (or, after a save, the check the
    ///     save started) have finished; already completed when this view model was disposed or no
    ///     card needs checking. Cancellation is not an error. The check is also merged into
    ///     <see cref="PendingRefresh"/>.</returns>
    public Task RecheckAfterSettingsClosed(bool settingsSaved)
    {
        // A disposed view model (the window closed) starts no check
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        // Saving already re-checked every card against the saved settings: do not do it twice
        if (settingsSaved)
        {
            return PendingRefresh;
        }

        // A check still running may have recorded a failure before the sign-in (or before the
        // connection came back): it must read those sources again rather than put that failure
        // back on a card this re-check clears
        ForgetRecordedSourceFailures();

        // Only the cards whose shown state a sign-in or a returned connection could change: those
        // showing a problem or a failed check, and those a running background check is reading
        // for - such a read began before the sign-in and its failure must not land on the card, so
        // a newer check of the card is started and the older one's result is ignored
        var cards = RepoCards
            .Where(card => CanRecheckUpgrade(card)
                && (card.HasSourceProblem || card.IsUpgradeStatusUnknown || card.IsCheckingUpgrade))
            .ToList();
        if (cards.Count == 0)
        {
            return Task.CompletedTask;
        }

        // Run alongside any check that is running, as the check of an added repo does
        var token = _refreshCancellation?.Token ?? CancellationToken.None;
        var check = CheckUpgradesAsync(cards, token);
        PendingRefresh = Task.WhenAll(PendingRefresh, check);
        return check;
    }

    /// <summary>
    ///     Replaces the running background upgrade check with a new one for the given cards.
    /// </summary>
    /// <param name="cards">The cards to check.</param>
    /// <returns>A task that completes when the new check has finished.</returns>
    private Task StartUpgradeRefresh(IReadOnlyList<RepoCardViewModel> cards)
    {
        var previous = _refreshCancellation;
        var cancellation = new CancellationTokenSource();
        _refreshCancellation = cancellation;
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }

        // A periodic re-check still running was started for the previous settings: this check
        // supersedes it
        CancelPeriodicRecheck();

        PendingRefresh = CheckUpgradesAsync(cards, cancellation.Token);
        return PendingRefresh;
    }

    /// <summary>
    ///     Gets the task of the most recently started periodic upgrade re-check round, so a caller
    ///     (a test) can await it; completed when none has been started.
    /// </summary>
    internal Task PendingPeriodicRecheck { get; private set; } = Task.CompletedTask;

    /// <summary>
    ///     Starts re-checking every card's upgrade availability each
    ///     <see cref="DefaultUpgradeRecheckInterval"/> (or the interval given to the constructor) for
    ///     as long as the application runs, until <see cref="Dispose"/>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Users leave the application open all day, and packages are published meanwhile, so the
    ///     upgrade badges would otherwise show only what existed when the window opened. Each round
    ///     is the same check as the one at launch (<see cref="RepoCardViewModel.RefreshUpgradeStatusAsync(CancellationToken)"/>
    ///     without a sign-in prompt): a server that needs a sign-in is reported on the card, never by
    ///     a dialog, and any other failure is shown the way the launch-time check shows it.
    ///     </para>
    ///     <para>
    ///     A round re-reads every source once: it clears the package-version cache first, so it is
    ///     not answered by a listing from the previous round that has not expired yet, and then the
    ///     cards that pin the same package are checked one after the other, so only the first of
    ///     them reads the sources and the rest are answered from what it just fetched. That holds
    ///     for a source that cannot be read too: the failure (unreachable, sign-in needed) is not
    ///     cached, but the round remembers it per source and package (a
    ///     <see cref="SourceFailureMemo"/>), so the later cards show the same failure without
    ///     reading the source again, and the next round reads it afresh. A card that
    ///     is busy, missing, or has no pin is skipped. A tick that finds the previous round still
    ///     running (or the launch-time check still running) does nothing, so a slow source never
    ///     piles up rounds.
    ///     </para>
    ///     <para>
    ///     The timer fires on a thread-pool thread; <paramref name="runOnUiThread"/> brings each tick
    ///     back to the UI thread, where the round runs and where its awaits resume, so every card
    ///     property is updated there, like the launch-time check.
    ///     </para>
    /// </remarks>
    /// <param name="runOnUiThread">Runs an action on the UI thread (the main window passes the
    ///     dispatcher's <c>Post</c>), or <see langword="null"/> to run each tick on the timer's own
    ///     thread (for tests with a fake clock, which fire the timer on the caller's thread).</param>
    /// <exception cref="ObjectDisposedException">Thrown when this view model was disposed.</exception>
    public void StartPeriodicUpgradeRecheck(Action<Action>? runOnUiThread = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_recheckTimer is not null)
        {
            return;
        }

        _runOnUiThread = runOnUiThread;
        _recheckTimer = _timeProvider.CreateTimer(
            _ => OnRecheckTimer(), null, _upgradeRecheckInterval, _upgradeRecheckInterval);
    }

    /// <summary>
    ///     Handles the periodic timer firing (on any thread): moves to the UI thread and starts a round.
    /// </summary>
    private void OnRecheckTimer()
    {
        if (_runOnUiThread is { } runOnUiThread)
        {
            runOnUiThread(BeginPeriodicRecheck);
        }
        else
        {
            BeginPeriodicRecheck();
        }
    }

    /// <summary>
    ///     Starts one periodic re-check round unless this view model was disposed, the previous round
    ///     is still running, or any launch-time check (including one that was superseded but has not
    ///     unwound) is still running.
    /// </summary>
    private void BeginPeriodicRecheck()
    {
        if (_disposed || _recheckCancellation is not null || Volatile.Read(ref _launchChecksInFlight) > 0)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        _recheckCancellation = cancellation;
        PendingPeriodicRecheck = RecheckUpgradesAsync(cancellation);
    }

    /// <summary>
    ///     Requests cancellation of the periodic re-check round that is running, if any. The round
    ///     stays registered in <see cref="_recheckCancellation"/> until it has finished unwinding, so
    ///     no new round starts while it is still running.
    /// </summary>
    private void CancelPeriodicRecheck()
    {
        // Only request the cancellation: the field keeps referring to the round until that round has
        // actually unwound (its finally clears it), so a tick that comes while the canceled round's
        // provider call is still in flight does not start a second round on top of it
        _recheckCancellation?.Cancel();
    }

    /// <summary>
    ///     Runs one periodic re-check round; see <see cref="StartPeriodicUpgradeRecheck"/>.
    /// </summary>
    /// <param name="cancellation">The round's cancellation source, which this round disposes.</param>
    /// <returns>A task that completes when every card has been re-checked or the round was
    ///     canceled; cancellation is not an error.</returns>
    // codeql[cs/missed-using-statement] The round owns the source it was handed (see the parameter): the finally block first stops it being the current round's source, then disposes it
    private async Task RecheckUpgradesAsync(CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;

        // The round's failures; registered so that closing Settings can make it forget them
        var failures = RegisterFailureMemo();
        try
        {
            var cards = RepoCards.Where(CanRecheckUpgrade).ToList();
            if (cards.Count == 0)
            {
                return;
            }

            // What the previous round (or any earlier action) cached may still be inside its five
            // minutes: this round exists to see what the sources offer now
            _packageVersionCache.Invalidate();

            // Cards that pin the same package are checked one after the other, so only the first
            // reads the sources and the others are answered from what it just fetched; groups run
            // a few at a time. A source that cannot be read is not cached (a later round, and the
            // user's own actions, try it again), so the round remembers its failures: the cards after
            // the first get the same failure without reading that source again.
            var groups = cards
                .GroupBy(card => card.PinnedPackageName, StringComparer.OrdinalIgnoreCase)
                .Select(async group =>
                {
                    // A card whose repo state is being read again must have it applied before its
                    // check starts (applying it drops a check in flight); waited for before taking a
                    // slot, so a slow read never holds one
                    await Task.WhenAll(group.Select(card => card.WhenCheapFactsSettledAsync()));
                    await _upgradeCheckSlots.WaitAsync(token);
                    try
                    {
                        foreach (var card in group)
                        {
                            token.ThrowIfCancellationRequested();
                            if (CanRecheckUpgrade(card))
                            {
                                await card.RefreshUpgradeStatusAsync(
                                    allowPrompt: false, failureMemo: failures, cancellationToken: token);
                            }
                        }
                    }
                    finally
                    {
                        _upgradeCheckSlots.Release();
                    }
                })
                .ToList();
            await Task.WhenAll(groups);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer check, or the window is closing: the cards keep their state
        }
        finally
        {
            UnregisterFailureMemo(failures);
            if (ReferenceEquals(_recheckCancellation, cancellation))
            {
                _recheckCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    /// <summary>
    ///     Determines whether a periodic round checks a card: one that is busy with an action of its
    ///     own, whose repo state has not been read yet (its startup check follows the read), whose
    ///     folder is missing, or that pins no package has nothing to re-check.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <returns><see langword="true"/> when the card's upgrade availability is re-checked.</returns>
    private static bool CanRecheckUpgrade(RepoCardViewModel card) =>
        !card.IsBusy && card.HasRepoState && !card.IsMissing && card.PinnedPackageName is not null;

    /// <summary>
    ///     Stops the periodic upgrade re-check (see <see cref="StartPeriodicUpgradeRecheck"/>) and
    ///     cancels the round that is running, the background upgrade check (launch, settings
    ///     change, added repo) and card refresh that are running, the adds that have not saved
    ///     yet, the clones that run (waiting for git to stop and the partial folders to go), and
    ///     every repo read of the shared refresh queue (a running git is stopped), then
    ///     writes the settings that are not written yet; called when the main window closes. It starts the
    ///     close and returns at once: it never waits (see <see cref="CloseAsync"/> for the awaited close).
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The close waits (asynchronously, see <see cref="CloseAsync"/>) for the clones' own background
    ///     work, at most <see cref="CloneStopTimeout"/> in all: stopping git and removing the partial
    ///     folder need no UI thread, so it cannot deadlock, and without the wait the process could end
    ///     before the folder is removed. When the time runs out the close goes on and logs a warning; the
    ///     cleanup finishes if the process lives long enough.
    ///     </para>
    ///     <para>
    ///     The settings are written on a worker thread, after every write that is still running, by
    ///     the close's own write (see <see cref="WriteSettingsAtCloseAsync"/>): it first waits for the
    ///     confirmed saves (an add, the Settings window's Save) still running, then writes the live
    ///     settings - holding every change made in the window, those made while a confirmed save ran
    ///     included - with the change of each confirmed save whose write succeeded; one whose write
    ///     failed is left out (there is nobody left to offer Retry, so it is discarded, as Discard
    ///     would) and logged. That snapshot - the full intended state - is always written, once, as
    ///     the last write, so two overlapping confirmed saves (an add and the Settings window's Save)
    ///     both end up on disk although each one's candidate lacked the other's change, and a change
    ///     held back or still waiting is never left behind. Writes stay one at a time and in order,
    ///     so the close's snapshot is never written before a confirmed write it waits for, and that
    ///     older write can never follow it and take a change out of the file again.
    ///     </para>
    ///     <para>
    ///     The close waits for that write at most <see cref="SettingsFlushTimeout"/> in all, without
    ///     blocking the UI thread (the main window stays open, and responsive, until the wait has ended;
    ///     the writes never need the UI thread, so it cannot deadlock). When the time runs out the
    ///     close completes anyway, so the process can exit: the close's write stays queued behind the
    ///     write that is still running and still happens if the process lives that long, and what is
    ///     not on disk yet - and is lost if the process ends first - is logged, because nobody can be
    ///     told any more; so is a close's write that failed.
    ///     </para>
    ///     <para>
    ///     Every confirmed save still running at the close is decided by the close, once (see
    ///     <see cref="SaveConfirmedAsync"/>): when it ends afterwards it adopts nothing, so the closed
    ///     view model's settings, cards and list are not changed and no refresh is started; its
    ///     change is on disk exactly when its write succeeded.
    ///     </para>
    /// </remarks>
    public void Dispose()
    {
        // Starts the close and returns at once; nothing here waits. A caller that needs the close to
        // have finished (the main window before it closes, a test that reads the settings file) awaits
        // CloseAsync instead.
        _ = CloseAsync();
    }

    /// <summary>
    ///     Closes the view model like <see cref="Dispose"/> and completes once the clones' cleanup and the
    ///     close's write of the settings have ended, or their time limits ran out; the main window awaits
    ///     it before it really closes, so the UI keeps running while the disk is waited for.
    /// </summary>
    /// <remarks>
    ///     Everything that cancels work and snapshots the settings happens synchronously, before this
    ///     returns (so a view model is disposed from then on); only the waiting is asynchronous: for the
    ///     clones' own cleanup (stopping git and removing the partial folders need no UI thread, so it
    ///     cannot deadlock) at most <see cref="CloneStopTimeout"/>, and for the settings' write at most
    ///     <see cref="SettingsFlushTimeout"/>, the two waits running side by side. Calling it again, or
    ///     <see cref="Dispose"/> after it, returns the same task
    ///     and runs nothing twice: the first caller starts the close, every other caller awaits that task.
    ///     The waits never resume on the caller's synchronization context, so the one caller that must wait
    ///     on the UI thread (an operating-system shutdown; see the main window) cannot deadlock. It never
    ///     faults.
    ///     The synchronous part changes state the UI owns (the settings, the lists, the cards), so the
    ///     call that starts the close must be made on the UI thread: that is, with the synchronization
    ///     context that was current when the view model was created (a view model created with none, as in
    ///     a test without a UI, has no UI thread to enforce). The shared task is for re-entrant callers on
    ///     the UI thread (the window's closing handler and an operating-system shutdown, for example); a
    ///     call made after the close has started returns that task from any thread.
    /// </remarks>
    /// <returns>A task that completes when the close's waits have ended; never faults.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the close has not started and this call is
    ///     not on the UI thread; nothing was changed.</exception>
    public Task CloseAsync()
    {
        // The close mutates UI-owned state: refuse to start it anywhere but on the UI thread. Checked
        // before the gate, so a refused call leaves the view model open.
        if (Volatile.Read(ref _closeTask) is null && _uiContext is not null && !ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            throw new InvalidOperationException("The main window's view model must be closed on the UI thread.");
        }

        // One atomic gate: the first caller publishes the shared task and runs the close; every other
        // caller, however re-entrant, gets that same task. (A plain "??=" would let two callers both see
        // null and both run the cleanup.)
        var shared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var existing = Interlocked.CompareExchange(ref _closeTask, shared.Task, null);
        if (existing is not null)
        {
            return existing;
        }

        try
        {
            var waits = BeginClose();
            _ = waits.ContinueWith(
                _ => shared.TrySetResult(),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            // Never faults: whatever the synchronous part could not do is logged, and the close is over
            Logger.LogWarning(ex, "Closing the main window's view model failed");
            shared.TrySetResult();
        }

        return shared.Task;
    }

    /// <summary>
    ///     Does the close's synchronous part (see <see cref="CloseAsync"/>) and starts its waits.
    /// </summary>
    /// <returns>The task of the waits; never faults.</returns>
    private Task BeginClose()
    {
        _disposed = true;

        // Every confirmed save still running is decided by the close, here and once: its own completion
        // then adopts nothing into the closed view model (see SaveConfirmedAsync). The close's write
        // adds the change of those whose write succeeds and leaves out those whose write fails.
        var pending = _runningConfirmedSaves.Where(save => save.TryDecide()).ToArray();
        _runningConfirmedSaves.Clear();

        _recheckTimer?.Dispose();
        _recheckTimer = null;
        CancelPeriodicRecheck();

        // The release check stops: nothing is asked, recorded or shown after the window closed
        UpdateNotice.Dispose();

        // A Pull all, Refresh or Switch branch of a group that runs stops giving out new work; a pull or
        // a switch git has started, or a read that has started, finishes
        _groupOperations.Stop();

        // Adds that have not saved yet stop: nothing more is added after the window closed
        CancelAddRepos();

        // Clones that run stop too: git is killed and the partial folders are removed; the close waits
        // for that, a bounded time, because the process may end right after it and leave the folder
        foreach (var running in _cloneCancellations.ToArray())
        {
            running.Cancel();
        }

        var cloneWork = _cloneWork.ToArray();

        // The launch-time check must not keep waiting for a slow source (or publish to cards) after
        // the window closed
        var refresh = _refreshCancellation;
        _refreshCancellation = null;
        if (refresh is not null)
        {
            refresh.Cancel();
            refresh.Dispose();
        }

        // No repo is read any more: the waiting reads are dropped, a running git is stopped, and the
        // strip's refresh line goes
        _refreshQueue.ProgressChanged -= OnRefreshQueueProgressChanged;
        if (_ownsRefreshQueue)
        {
            _refreshQueue.Dispose();
        }

        _refreshProgress?.Dispose();
        _refreshProgress = null;

        // Picture loads still waiting for a slot are dropped; none starts after the window closed
        _imageLimiter.Shutdown();

        // The live settings hold every change made in the window and no change of a confirmed save that
        // was not adopted; taken here, on the UI thread, and always written by the worker as the last
        // write, after the confirmed writes still running have ended, with the change of each one that
        // succeeded
        var atClose = _settings.CreateSnapshot();
        var closeWrite = Task.Run(() => WriteSettingsAtCloseAsync(pending, atClose), CancellationToken.None);
        CloseSettingsWrite = closeWrite;
        return WaitForCloseAsync(cloneWork, closeWrite, pending);
    }

    /// <summary>
    ///     The close's waits (see <see cref="CloseAsync"/>): for the clones' cleanup and for the close's
    ///     write of the settings, each for a bounded time, side by side; logs what is still running when
    ///     a time runs out.
    /// </summary>
    /// <param name="cloneWork">The clones' own work, which stops git and removes the partial folders.</param>
    /// <param name="closeWrite">The close's write of the settings.</param>
    /// <param name="pending">The confirmed saves the close decided.</param>
    /// <returns>A task that completes when both waits have ended; never faults.</returns>
    private async Task WaitForCloseAsync(Task[] cloneWork, Task<bool> closeWrite, RunningConfirmedSave[] pending)
    {
        var cloneWait = cloneWork.Length == 0
            ? Task.FromResult(true)
            : CompletesWithinAsync(Task.WhenAll(cloneWork), _cloneStopTimeout);
        var writeWait = CompletesWithinAsync(closeWrite, _settingsFlushTimeout);

        if (!await cloneWait.ConfigureAwait(false))
        {
            Logger.LogWarning(
                "A clone's cleanup is still running after {Seconds} seconds; it finishes if the process lives long enough",
                _cloneStopTimeout.TotalSeconds);
        }

        if (await writeWait.ConfigureAwait(false))
        {
            return;
        }

        // Out of time: the process may end before the close's write, which still waits behind a write
        // that is running, so say what is not on disk yet; and say so again if it is written after all
        LogSettingsNotWrittenInTime(pending);
        _ = closeWrite.ContinueWith(
            write =>
            {
                if (write.Result)
                {
                    Logger.LogInformation("The settings were written after the window closed, after all");
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskScheduler.Default);
    }

    /// <summary>
    ///     Gets the close's write of the settings (see <see cref="Dispose"/>), or
    ///     <see langword="null"/> before the close; a test seam for a close that did not wait for it.
    /// </summary>
    /// <remarks>
    ///     Completes, never faulting, when the write has ended: <see langword="true"/> when everything
    ///     was written.
    /// </remarks>
    internal Task<bool>? CloseSettingsWrite { get; private set; }

    /// <summary>
    ///     The close's write of the settings, on a worker thread: waits for the confirmed writes still
    ///     running, then always writes the settings with the change of each one that succeeded (see
    ///     <see cref="Dispose"/>), and finally disposes the settings writer.
    /// </summary>
    /// <remarks>
    ///     The composed snapshot is the full intended state: every change made in the window (those
    ///     held back while a confirmed save ran included) and every confirmed change that reached the
    ///     disk. It is written with a confirmed save of the writer, asked for only once every confirmed
    ///     write it waits for has ended, so it is always the last write: after them (and after a
    ///     scheduled write that was waiting for its turn), with an older waiting snapshot dropped.
    ///     Nothing decides whether it is needed: overlapping confirmed saves each wrote a candidate
    ///     without the other's change, and a change may be waiting or held back, so writing the
    ///     intended state once, last, is what leaves the file right in every case. What could not be
    ///     written is logged.
    /// </remarks>
    /// <param name="pending">The confirmed saves the close decided, oldest first.</param>
    /// <param name="atClose">A snapshot of the live settings at the close; changed here.</param>
    /// <returns><see langword="true"/> when everything was written. Never faults.</returns>
    private async Task<bool> WriteSettingsAtCloseAsync(RunningConfirmedSave[] pending, AppSettings atClose)
    {
        try
        {
            // The confirmed writes end first: the settings are written after them, never before
            var intended = atClose;
            foreach (var save in pending)
            {
                try
                {
                    await save.Write.ConfigureAwait(false);
                    intended = save.ApplyTo(intended);
                }
                catch (Exception ex)
                {
                    // Whatever the write threw, the change is not on disk; nobody can be asked any more
                    Logger.LogWarning(
                        ex,
                        "The settings could not be saved for {Change}, which is discarded because the window closed",
                        save.Description);
                }
            }

            // The intended state, always, as the last write
            var written = true;
            try
            {
                await _settingsWriter.SaveNowAsync(intended).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Whatever the save threw, the snapshot is not on disk
                Logger.LogWarning(ex, "The settings could not be written when the window closed");
                written = false;
            }

            if (!written)
            {
                Logger.LogWarning(
                    "Settings changes lost when the window closed: {Lost}",
                    DescribeSettingsDifference(Volatile.Read(ref _lastWrittenSettings), intended));
            }

            return written;
        }
        finally
        {
            _settingsWriter.Dispose();
        }
    }

    /// <summary>
    ///     Logs, when the close's wait ran out, what is not on disk yet: the confirmed saves whose
    ///     write is still running and every change the file does not hold yet.
    /// </summary>
    /// <remarks>
    ///     Runs on the UI thread, which owns the live settings; the close's write works on its own
    ///     snapshot. The settings described assume the running confirmed writes succeed, as the
    ///     close's write would.
    /// </remarks>
    /// <param name="pending">The confirmed saves the close decided.</param>
    private void LogSettingsNotWrittenInTime(RunningConfirmedSave[] pending)
    {
        var intended = _settings.CreateSnapshot();
        var running = new List<string>();
        foreach (var save in pending.Where(save => !save.Write.IsFaulted && !save.Write.IsCanceled))
        {
            intended = save.ApplyTo(intended);
            if (!save.Write.IsCompleted)
            {
                running.Add(save.Description);
            }
        }

        Logger.LogWarning(
            "The settings were not written within {Timeout} when the window closed; the close's write waits for " +
            "the save still running ({Running}) and is lost if the application exits first. Not on disk yet: {Lost}",
            _settingsFlushTimeout,
            running.Count == 0 ? "none" : string.Join("; ", running),
            DescribeSettingsDifference(Volatile.Read(ref _lastWrittenSettings), intended));
    }

    /// <summary>
    ///     Describes how one settings state differs from another, for the log of settings that could
    ///     not be written.
    /// </summary>
    /// <param name="onDisk">What the settings file holds.</param>
    /// <param name="intended">What it should hold.</param>
    /// <returns>Every difference - repos added and removed, the changed fields of each repo, the repo
    ///     order, the collapsed sections, the group colors and order, and the Settings window's
    ///     values - or "nothing".</returns>
    private static string DescribeSettingsDifference(AppSettings onDisk, AppSettings intended)
    {
        var changes = new List<string>();
        var before = new Dictionary<string, RecentRepo>(StringComparer.OrdinalIgnoreCase);
        foreach (var repo in onDisk.RecentRepos)
        {
            before.TryAdd(repo.Path, repo);
        }

        var after = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var repo in intended.RecentRepos)
        {
            after.Add(repo.Path);
            if (!before.TryGetValue(repo.Path, out var old))
            {
                changes.Add($"repo {repo.Path} added");
                continue;
            }

            var fields = new List<string>();
            AddIfChanged(fields, "favorite", old.IsFavorite, repo.IsFavorite);
            AddIfChanged(fields, "group", old.GroupName, repo.GroupName);
            AddIfChanged(fields, "card color", old.CardColor, repo.CardColor);
            AddIfChanged(fields, "launch profile", old.LaunchProfileId, repo.LaunchProfileId);
            AddIfChanged(fields, "last launch", old.LastLaunchedUtc, repo.LastLaunchedUtc);
            AddIfChanged(fields, "pinned package", old.PinnedPackageName, repo.PinnedPackageName);
            AddIfChanged(fields, "pinned version", old.PinnedPackageVersion, repo.PinnedPackageVersion);
            AddIfChanged(fields, "package source", old.PinnedSource, repo.PinnedSource);
            if (fields.Count > 0)
            {
                changes.Add($"repo {repo.Path}: {string.Join(", ", fields)}");
            }
        }

        changes.AddRange(onDisk.RecentRepos.Where(repo => !after.Contains(repo.Path)).Select(repo => $"repo {repo.Path} removed"));

        // The order of the repos both hold
        var orderBefore = onDisk.RecentRepos.Select(repo => repo.Path).Where(after.Contains);
        var orderAfter = intended.RecentRepos.Select(repo => repo.Path).Where(before.ContainsKey);
        if (!orderBefore.SequenceEqual(orderAfter, StringComparer.OrdinalIgnoreCase))
        {
            changes.Add("repo order: " + string.Join(", ", orderAfter));
        }

        if (!onDisk.CollapsedGroups.Order(StringComparer.Ordinal).SequenceEqual(intended.CollapsedGroups.Order(StringComparer.Ordinal)))
        {
            changes.Add($"collapsed sections: [{string.Join(", ", intended.CollapsedGroups)}]");
        }

        if (!DescribeGroupColors(onDisk).SequenceEqual(DescribeGroupColors(intended)))
        {
            changes.Add($"group colors: [{string.Join(", ", DescribeGroupColors(intended))}]");
        }

        if (!onDisk.GroupOrder.SequenceEqual(intended.GroupOrder))
        {
            changes.Add($"group order: [{string.Join(", ", intended.GroupOrder)}]");
        }

        if (!DescribeGroupParents(onDisk).SequenceEqual(DescribeGroupParents(intended)))
        {
            changes.Add($"group parents: [{string.Join(", ", DescribeGroupParents(intended))}]");
        }

        if (!DescribeGroupLaunchProfiles(onDisk).SequenceEqual(DescribeGroupLaunchProfiles(intended)))
        {
            changes.Add($"group launch profiles: [{string.Join(", ", DescribeGroupLaunchProfiles(intended))}]");
        }

        if (!string.Equals(DescribeOtherSettings(onDisk), DescribeOtherSettings(intended), StringComparison.Ordinal))
        {
            changes.Add("the Settings window's settings");
        }

        return changes.Count == 0 ? "nothing" : string.Join("; ", changes);
    }

    /// <summary>
    ///     Adds a field's change to a description when its value changed.
    /// </summary>
    /// <typeparam name="T">The field's type.</typeparam>
    /// <param name="fields">The description of the changed fields.</param>
    /// <param name="name">The field's name.</param>
    /// <param name="before">The value on disk.</param>
    /// <param name="after">The value that should be on disk.</param>
    private static void AddIfChanged<T>(List<string> fields, string name, T before, T after)
    {
        if (!EqualityComparer<T>.Default.Equals(before, after))
        {
            fields.Add($"{name} {before?.ToString() ?? "none"} -> {after?.ToString() ?? "none"}");
        }
    }

    /// <summary>
    ///     Lists the group colors of settings in a stable order, for comparing and logging them.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>One "group=color" entry per group, ordered by group.</returns>
    private static List<string> DescribeGroupColors(AppSettings settings) =>
        [.. settings.GroupColors.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"{entry.Key}={entry.Value}")];

    /// <summary>
    ///     Lists the group parents of settings in a stable order, for comparing and logging them.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>One "group in parent" entry per registered group (an empty parent for a top-level
    ///     group), ordered by group.</returns>
    private static List<string> DescribeGroupParents(AppSettings settings) =>
        [.. settings.GroupParents.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"{entry.Key} in {entry.Value}")];

    /// <summary>
    ///     Lists the group launch profile defaults of settings in a stable order, for comparing and logging them.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>One "group=profile id" entry per group that chose, ordered by group.</returns>
    private static List<string> DescribeGroupLaunchProfiles(AppSettings settings) =>
        [.. settings.GroupLaunchProfiles.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => $"{entry.Key}={entry.Value}")];

    /// <summary>
    ///     Serializes the settings the Settings window edits (everything but the repos and how they
    ///     are organized), for telling whether they differ.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The JSON of those settings.</returns>
    private static string DescribeOtherSettings(AppSettings settings)
    {
        var others = settings.CreateSnapshot();
        others.RecentRepos = [];
        others.HasUserRepoOrder = false;
        others.CollapsedGroups = [];
        others.GroupColors = [];
        others.GroupOrder = [];
        others.GroupParents = [];
        others.GroupLaunchProfiles = [];
        return JsonSerializer.Serialize(others);
    }

    /// <summary>
    ///     Checks each card's upgrade availability, a few at a time.
    /// </summary>
    /// <param name="cards">The cards to check.</param>
    /// <param name="cancellationToken">Cancels the checks that have not completed.</param>
    /// <returns>A task that completes when every check has finished or been canceled; a
    ///     canceled check is not an error.</returns>
    /// <remarks>
    ///     <para>
    ///     A card that is busy with an action of its own (<see cref="RepoCardViewModel.IsBusy"/>)
    ///     when its turn comes is skipped: a background check beside the action would break the
    ///     card's one-action-at-a-time rule and could replace the action's result with its own (the
    ///     newest check of a card is the one shown). The skip is not lost: the card is marked as owing
    ///     a check (<see cref="RepoCardViewModel.MarkUpgradeCheckOwed"/>), and when its action ends
    ///     without an upgrade check of the card having finished since the skip - a pull with nothing
    ///     to pull, a launch, a switch to the branch it is on, a refused, failed or canceled action -
    ///     the card is checked then, in the background through the same shared slots (see
    ///     <see cref="OnCardUpgradeCheckOwed"/>). An action that checks the card itself (Refresh,
    ///     Upgrade, Select Package, a pull that changed the repo) leaves nothing owed. Whether the card
    ///     is busy is read once the card holds its slot,
    ///     right before its check starts, so an action started while it waited for a slot is seen.
    ///     A card whose own background check is running is not busy and is checked: the newer
    ///     check's result replaces the older one's.
    ///     </para>
    ///     <para>
    ///     A card's check waits until the card's repo-state read that is queued or running (at
    ///     startup, every card's) was applied, because applying it drops an upgrade check in flight;
    ///     the wait happens before the card takes one of the slots, which every background check
    ///     shares (<see cref="_upgradeCheckSlots"/>), so overlapping checks never read more than
    ///     <see cref="MaxConcurrentUpgradeChecks"/> sources at once between them.
    ///     </para>
    ///     <para>
    ///     Counted in <see cref="_launchChecksInFlight"/> from the call until it has unwound, so a
    ///     check that was superseded (and canceled) but is still inside a provider call that ignores
    ///     cancellation keeps holding off the periodic round, even though
    ///     <see cref="PendingRefresh"/> no longer refers to it.
    ///     </para>
    /// </remarks>
    private async Task CheckUpgradesAsync(
        IReadOnlyList<RepoCardViewModel> cards, CancellationToken cancellationToken)
    {
        // Counted before the first await, so the caller observes it as soon as this returns
        Interlocked.Increment(ref _launchChecksInFlight);

        // The failures of this check: once a source could not be read for a package, the cards that
        // follow get that failure instead of reading it again (cards that are already reading it
        // at the same moment still do, as they do for a listing that succeeds). Registered so that
        // closing Settings can make it forget them.
        var failures = RegisterFailureMemo();
        try
        {
            var checks = cards.Select(async card =>
            {
                // The card's repo state is read first (at startup it is still queued): applying it
                // drops any upgrade check in flight, so the check starts only once the read landed.
                // Waited for before taking a slot, so a slow read never holds one.
                await card.WhenCheapFactsSettledAsync();
                await _upgradeCheckSlots.WaitAsync(cancellationToken);
                try
                {
                    // Decided when the card's turn comes, not when it was queued: the user may have
                    // started an action on it (Refresh, Upgrade, Select Package, Launch, Pull) while it
                    // waited, and a check started now would run beside that action and could replace
                    // its result. The check and the start of the card's check run in one go, with no
                    // await between them, on the thread the action's busy flag is set on (the UI
                    // thread), so no action can start in between. A busy card is not forgotten: it owes
                    // a check, run once its action ends unless the action checked it meanwhile.
                    if (!card.IsBusy)
                    {
                        await card.RefreshUpgradeStatusAsync(
                            allowPrompt: false, failureMemo: failures, cancellationToken: cancellationToken);
                    }
                    else
                    {
                        card.MarkUpgradeCheckOwed();
                    }
                }
                finally
                {
                    _upgradeCheckSlots.Release();
                }
            });

            try
            {
                await Task.WhenAll(checks);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer check (or the window closing): the cards keep their state
            }
        }
        finally
        {
            UnregisterFailureMemo(failures);
            Interlocked.Decrement(ref _launchChecksInFlight);
        }
    }

    /// <summary>
    ///     Creates the failure memo of a background check that is starting and registers it as
    ///     running, so <see cref="ForgetRecordedSourceFailures"/> reaches it.
    /// </summary>
    /// <returns>The new, empty memo; the check passes it to <see cref="UnregisterFailureMemo"/>
    ///     when it has unwound.</returns>
    private SourceFailureMemo RegisterFailureMemo()
    {
        var memo = new SourceFailureMemo();
        lock (_activeFailureMemosLock)
        {
            _activeFailureMemos.Add(memo);
        }

        return memo;
    }

    /// <summary>
    ///     Drops the failure memo of a background check that has unwound from the running ones.
    /// </summary>
    /// <param name="memo">The memo <see cref="RegisterFailureMemo"/> returned to the check.</param>
    private void UnregisterFailureMemo(SourceFailureMemo memo)
    {
        lock (_activeFailureMemosLock)
        {
            _activeFailureMemos.Remove(memo);
        }
    }

    /// <summary>
    ///     Makes every background check that is running forget the source failures it has recorded,
    ///     so the cards it checks from now on read those sources again.
    /// </summary>
    /// <remarks>
    ///     A failure recorded before the user signed in (or before the connection came back, or before
    ///     a save pointed the source elsewhere) no longer holds; a round that kept replaying it would
    ///     put "Sign-in needed" back on a card after a newer check had cleared it, because the newest
    ///     check of a card is the one whose result is shown. The memos are cleared whole: every card
    ///     reads the same configured sources, and a forgotten failure only costs the round one more
    ///     read of that source. Called when Settings is saved (<see cref="AdoptSettings"/>) and when it
    ///     closes without a save (<see cref="RecheckAfterSettingsClosed"/>).
    /// </remarks>
    private void ForgetRecordedSourceFailures()
    {
        lock (_activeFailureMemosLock)
        {
            foreach (var memo in _activeFailureMemos)
            {
                memo.Clear();
            }
        }
    }

    /// <summary>
    ///     Raised when the user's latest changes in the main window (marking a favorite, choosing a
    ///     group or a card color, coloring, renaming, removing or moving a group, collapsing a section,
    ///     moving or removing a repo, a launch being recorded) could not be written to the settings
    ///     file in the background; the argument is the message for the user and the window shows it.
    /// </summary>
    /// <remarks>
    ///     The changes stay applied: they are in effect while the application runs and are written
    ///     again with the next change and when the window closes. Raised on the UI thread, once per
    ///     failure streak (the first failure after a write that succeeded), so a disk that keeps
    ///     failing does not interrupt every click; not raised after the window closed.
    /// </remarks>
    public event EventHandler<string>? SettingsSaveFailed;

    /// <summary>
    ///     Writes the settings that are waiting to be written now and waits for it; a test seam for
    ///     code that reads the settings file right after a change.
    /// </summary>
    /// <returns>A task that completes, never faulting, when every write accepted so far has ended:
    ///     <see langword="true"/> when what was waiting was written.</returns>
    internal Task<bool> FlushSettingsAsync() => _settingsWriter.FlushAsync();

    /// <summary>
    ///     Applies a change to the live settings at once and schedules them to be written in the
    ///     background.
    /// </summary>
    /// <remarks>
    ///     The change takes effect immediately, so the window never waits for the settings file; the
    ///     group colors and order are repaired afterwards (see
    ///     <see cref="AppSettings.RepairGroupSettings"/>), so a group that lost its last repo forgets
    ///     its color and position. The background writer (see <see cref="ScheduleSettingsSave"/>)
    ///     writes the newest state shortly after the last change. When a write fails the user is told
    ///     once (see <see cref="SettingsSaveFailed"/>) and the change stays in effect; it is written with
    ///     the next change or when the window closes.
    /// </remarks>
    /// <param name="change">The change, expressed on the settings it is given.</param>
    private void CommitSettingsChange(Action<AppSettings> change)
    {
        change(_settings);
        _settings.RepairGroupSettings();
        ScheduleSettingsSave();
    }

    /// <summary>
    ///     Hands a snapshot of the live settings to the background writer, or, while a confirmed save
    ///     runs (an add, the Settings window's Save), remembers that one is due once it has ended.
    /// </summary>
    /// <remarks>
    ///     A confirmed save was built from the settings as they were when it started, without the
    ///     change it has not adopted yet. A snapshot written while it runs would therefore not hold that
    ///     change and, written after it, would take it out of the file again until the next write. So
    ///     the snapshot is taken only after every confirmed save has ended and adopted its change (see
    ///     <see cref="SaveConfirmedAsync"/>). Nothing is handed to the writer after the close: the
    ///     close's own write (see <see cref="Dispose"/>) is the last one, and a later snapshot would
    ///     not hold a confirmed save the close decided.
    /// </remarks>
    private void ScheduleSettingsSave()
    {
        if (_disposed)
        {
            return;
        }

        if (_runningConfirmedSaves.Count > 0)
        {
            _saveDeferred = true;
            return;
        }

        _settingsWriter.Schedule(_settings.CreateSnapshot());
    }

    /// <summary>
    ///     Saves a candidate with a confirmed write of the background settings writer and, once it is on
    ///     disk, adopts it; for the changes that must not be applied unless they were saved (an add,
    ///     the Settings window's Save).
    /// </summary>
    /// <remarks>
    ///     The write runs on a worker thread, so the window stays usable; the adoption runs on the
    ///     caller's thread (the UI thread) when the write has succeeded. A change made in the window
    ///     while the write ran is applied at once but written only afterwards (see
    ///     <see cref="ScheduleSettingsSave"/>): when the last confirmed save has ended, the live
    ///     settings - holding both - are scheduled to be written. A confirmed save that ends while
    ///     another one still runs schedules that write too, because the other one's candidate does not
    ///     hold it. The save is tracked in <see cref="_runningConfirmedSaves"/> until it has ended, so
    ///     the close can write its change with the changes made meanwhile once its write succeeded, or
    ///     leave it out once it failed (see <see cref="Dispose"/>).
    ///     Whether the change is adopted is decided once (<see cref="RunningConfirmedSave.TryDecide"/>):
    ///     by this method when the write ends while the window is open, otherwise by the close, after
    ///     which this method adopts nothing and changes nothing of the closed view model.
    /// </remarks>
    /// <param name="applyTo">Applies the change to settings that are not the live ones and returns
    ///     the result: applied to a snapshot of the live settings it builds the candidate to write, and
    ///     at the close it is applied, on a worker thread, to the snapshot written then.</param>
    /// <param name="adopt">Applies the saved change to the live settings, the cards and the list.</param>
    /// <param name="description">What the change is, for the log of a close that could not save
    ///     it.</param>
    /// <returns>A task that completes when the candidate was written and adopted (or, when the window
    ///     closed while it was written, when it was written).</returns>
    /// <exception cref="InvalidOperationException">Thrown (through the task) when the settings file
    ///     cannot be written; nothing was adopted.</exception>
    /// <exception cref="ObjectDisposedException">Thrown (through the task) when the window has
    ///     closed; nothing was written.</exception>
    private async Task SaveConfirmedAsync(Func<AppSettings, AppSettings> applyTo, Action adopt, string description)
    {
        // A closed window saves nothing more: a write now could follow the close's own write
        ObjectDisposedException.ThrowIf(_disposed, this);
        var candidate = applyTo(_settings.CreateSnapshot());
        var write = _settingsWriter.SaveNowAsync(candidate);
        var running = new RunningConfirmedSave(write, applyTo, description);
        _runningConfirmedSaves.Add(running);
        try
        {
            await write;
        }
        catch
        {
            // Failed: nothing to adopt. Ended here unless the close took the decision already.
            if (running.TryDecide())
            {
                EndConfirmedSave(running, adopted: false);
            }

            throw;
        }

        // The decision is made once: here, or by the close when the window closed while this save ran
        // (see Dispose). Then the closed view model is left as it is: nothing is adopted, no card is
        // built and no refresh is started after the close.
        if (!running.TryDecide())
        {
            return;
        }

        var adopted = false;
        try
        {
            adopt();
            adopted = true;
        }
        finally
        {
            EndConfirmedSave(running, adopted);
        }
    }

    /// <summary>
    ///     Ends a confirmed save that decided for itself (see <see cref="SaveConfirmedAsync"/>): takes it
    ///     out of the running ones and schedules the deferred write when it was the last.
    /// </summary>
    /// <param name="running">The save that ended.</param>
    /// <param name="adopted">Whether its change was adopted.</param>
    private void EndConfirmedSave(RunningConfirmedSave running, bool adopted)
    {
        _runningConfirmedSaves.Remove(running);
        if (_runningConfirmedSaves.Count > 0)
        {
            // Another confirmed save is still running, built without this one's change
            _saveDeferred |= adopted;
        }
        else if (_saveDeferred)
        {
            _saveDeferred = false;
            ScheduleSettingsSave();
        }
    }

    /// <summary>
    ///     Waits a bounded time for a task without blocking a thread, ignoring how it ended.
    /// </summary>
    /// <param name="task">The task.</param>
    /// <param name="timeout">How long to wait at most.</param>
    /// <returns>A task that completes with <see langword="true"/> when the task ended in time
    ///     (successfully or not) and with <see langword="false"/> when the time ran out; never
    ///     faults.</returns>
    private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan timeout)
    {
        using var stopDelay = new CancellationTokenSource();
        var first = await Task.WhenAny(task, Task.Delay(timeout, stopDelay.Token)).ConfigureAwait(false);
        if (!ReferenceEquals(first, task))
        {
            return false;
        }

        await stopDelay.CancelAsync().ConfigureAwait(false);
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Ended, by failing: the task logged what it could not do
        }

        return true;
    }

    /// <summary>
    ///     A confirmed save that is running (see <see cref="SaveConfirmedAsync"/>).
    /// </summary>
    /// <remarks>
    ///     What becomes of the save's change - adopted into the live settings, written with the close's
    ///     snapshot, or left out - is decided exactly once, by whichever comes first: the save's own
    ///     completion or the close (see <see cref="Dispose"/>). <see cref="TryDecide"/> hands that
    ///     decision to one caller only.
    /// </remarks>
    /// <param name="write">The confirmed write of the background settings writer.</param>
    /// <param name="applyTo">Applies the save's change to settings that are not the live ones.</param>
    /// <param name="description">What the change is, for the log.</param>
    private sealed class RunningConfirmedSave(Task write, Func<AppSettings, AppSettings> applyTo, string description)
    {
        /// <summary>
        ///     One once the decision was taken.
        /// </summary>
        private int _decided;

        /// <summary>
        ///     Gets the confirmed write of the background settings writer.
        /// </summary>
        public Task Write { get; } = write;

        /// <summary>
        ///     Gets the function that applies the save's change to settings that are not the live ones.
        /// </summary>
        public Func<AppSettings, AppSettings> ApplyTo { get; } = applyTo;

        /// <summary>
        ///     Gets what the change is (the repos an add adds and moves, or the Settings window's
        ///     settings), for the log of a close that could not save it.
        /// </summary>
        public string Description { get; } = description;

        /// <summary>
        ///     Takes the decision about the save's change, unless it was taken already.
        /// </summary>
        /// <returns><see langword="true"/> for the first caller only.</returns>
        public bool TryDecide() => Interlocked.Exchange(ref _decided, 1) == 0;
    }

    /// <summary>
    ///     Applies a change to one repo's entry on behalf of its card and saves it in the background
    ///     (see <see cref="CommitSettingsChange"/>).
    /// </summary>
    /// <param name="repo">The repo's entry; a repo that is no longer in the list (a card that was
    ///     removed) is changed without saving anything.</param>
    /// <param name="change">The change to the repo's entry.</param>
    /// <returns><see langword="true"/>: the change is applied at once (a failed background write is
    ///     reported through <see cref="SettingsSaveFailed"/> and leaves it applied).</returns>
    private bool CommitRepoChange(RecentRepo repo, Action<RecentRepo> change)
    {
        if (!_settings.RecentRepos.Contains(repo))
        {
            change(repo);
            return true;
        }

        CommitSettingsChange(_ => change(repo));
        return true;
    }

    /// <summary>
    ///     Tells the user (through <see cref="SettingsSaveFailed"/>) that the background writer could
    ///     not write the latest changes; they stay in effect.
    /// </summary>
    /// <param name="sender">The settings writer.</param>
    /// <param name="failure">Why the write failed.</param>
    private void OnSettingsWriteFailed(object? sender, Exception failure)
    {
        // A closed window has nobody to tell; the close logged what it could not write
        if (_disposed)
        {
            return;
        }

        SettingsSaveFailed?.Invoke(
            this,
            $"Your latest changes could not be saved to the settings file. {SecretRedactor.SafeMessage(failure)}\n\n" +
            "They stay in effect while AgentControl runs, and are saved again with your next change and when " +
            "AgentControl closes.");
    }

    /// <summary>
    ///     Drops the shared cache's entries for every source that existed before a settings change
    ///     and is now removed or different, so a stale result is never reused for an edited source
    ///     while untouched sources keep their cached results.
    /// </summary>
    /// <param name="previous">The sources in effect before the change.</param>
    /// <param name="current">The sources in effect after the change.</param>
    private void InvalidateChangedSources(
        IReadOnlyList<PackageSourceDefinition> previous, IReadOnlyList<PackageSourceDefinition> current)
    {
        foreach (var before in previous)
        {
            var after = current.FirstOrDefault(
                source => string.Equals(source.Alias, before.Alias, StringComparison.OrdinalIgnoreCase));
            if (after is null || !after.IsEquivalentTo(before))
            {
                _packageVersionCache.Invalidate(before.Alias);
            }
        }
    }

    /// <summary>
    ///     Recomputes <see cref="DisplayedItems"/> and <see cref="DisplayedRepoCards"/> from
    ///     <see cref="RepoCards"/>: filters by <see cref="FilterText"/>, arranges the cards by section
    ///     and keeps the user's own order within each (see <see cref="DisplayedItems"/> for the
    ///     section rules), and brings both collections to that state with the fewest changes.
    /// </summary>
    /// <remarks>
    ///     The collections are updated in place (removing, moving and inserting only what differs)
    ///     rather than cleared and refilled, so the rows that stay keep their controls - and so the
    ///     keyboard focus - when, for example, a group is collapsed. The flat list's favorites-first
    ///     ordering uses
    ///     <see cref="Enumerable.OrderByDescending{TSource,TKey}(IEnumerable{TSource},Func{TSource,TKey})"/>,
    ///     which is documented as a stable sort, so the user's order is kept within each tier.
    /// </remarks>
    private void UpdateDisplayedRepoCards()
    {
        var filter = _filterText;
        var isFiltering = !string.IsNullOrWhiteSpace(filter);
        IEnumerable<RepoCardViewModel> filtered = RepoCards;
        if (isFiltering)
        {
            filtered = filtered.Where(card =>
                card.RepoName.Contains(filter!, StringComparison.OrdinalIgnoreCase) ||
                card.RepoPath.Contains(filter!, StringComparison.OrdinalIgnoreCase));
        }

        var build = new DisplayedListBuild(isFiltering);

        if (!HasGroups)
        {
            // No group anywhere: a flat list, favorites first, then the user's own order
            foreach (var card in filtered.OrderByDescending(card => card.IsFavorite))
            {
                card.Depth = 0;
                build.Items.Add(card);
                build.Cards.Add(card);
            }
        }
        else
        {
            var matches = filtered.ToList();
            var plan = BuildGroupPlan();

            // A favorite is listed only under Favorites; every other repo under its group, or, with
            // none, under Ungrouped. The groups form a tree: a group's header is followed by its
            // subgroups (each with theirs) and then by the group's own repos.
            AddSection(build, RepoGroupKind.Favorites, RepoGroupName.FavoritesName, matches.Where(card => card.IsFavorite));
            AddGroupTree(build, matches, plan);
            AddSection(
                build,
                RepoGroupKind.Ungrouped,
                RepoGroupName.UngroupedName,
                matches.Where(card => !card.IsFavorite && !card.HasGroup));
        }

        // Forget the headers of sections that no longer have a match
        foreach (var stale in _headers.Where(pair => !build.UsedHeaders.Contains(pair.Value)).Select(pair => pair.Key).ToList())
        {
            _headers.Remove(stale);
        }

        // Bring the status summaries up to date before the headers are listed, so a header that comes
        // into the list already shows the right chips
        Volatile.Write(ref _summaryScopes, build.SummaryScopes);
        RefreshGroupSummaries();

        _isUpdatingList = true;
        try
        {
            SyncCollection(DisplayedItems, build.Items);
            SyncCollection(DisplayedRepoCards, build.Cards);
        }
        finally
        {
            _isUpdatingList = false;
        }

        // A card that is no longer shown (collapsed, filtered out, removed) is no longer selected
        PruneSelection();

        OnPropertyChanged(nameof(HasGroups));
        OnPropertyChanged(nameof(GroupNames));
        OnPropertyChanged(nameof(HasNoDisplayedRepos));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateMessage));
    }

    /// <summary>
    ///     The rows being collected by <see cref="UpdateDisplayedRepoCards"/> before they are brought
    ///     into <see cref="DisplayedItems"/> and <see cref="DisplayedRepoCards"/>.
    /// </summary>
    /// <remarks>
    ///     Replaces the variables the two local functions of <see cref="UpdateDisplayedRepoCards"/>
    ///     used to share, so the listing steps can be separate methods. Used on the UI thread only;
    ///     not thread-safe.
    /// </remarks>
    /// <param name="isFiltering">Whether the filter has text (shows everything, whatever the remembered
    ///     collapsed state).</param>
    private sealed class DisplayedListBuild(bool isFiltering)
    {
        /// <summary>Gets a value indicating whether the filter has text.</summary>
        public bool IsFiltering { get; } = isFiltering;

        /// <summary>Gets the rows of the list: group headers and cards, in display order.</summary>
        public List<object> Items { get; } = [];

        /// <summary>Gets the cards of the list, in display order.</summary>
        public List<RepoCardViewModel> Cards { get; } = [];

        /// <summary>Gets the headers that are listed, so the others can be forgotten.</summary>
        public HashSet<RepoGroupHeaderViewModel> UsedHeaders { get; } = [];

        /// <summary>
        ///     Gets each listed header with the cards its count covers, from which its status summary is
        ///     computed.
        /// </summary>
        public List<GroupSummaryScope> SummaryScopes { get; } = [];
    }

    /// <summary>
    ///     One listed section header and the cards its <see cref="RepoGroupHeaderViewModel.Count"/>
    ///     covers: the matching favorites for Favorites, the matching non-favorite repos of a group and
    ///     all the groups inside it, or the matching non-favorite repos in no group for Ungrouped.
    /// </summary>
    /// <remarks>
    ///     Built by <see cref="UpdateDisplayedRepoCards"/> from lists it creates for the purpose and never
    ///     changes afterwards, so a scope may be read from any thread.
    /// </remarks>
    /// <param name="Header">The header whose status summary the cards make up.</param>
    /// <param name="Cards">The cards the header counts.</param>
    private readonly record struct GroupSummaryScope(RepoGroupHeaderViewModel Header, IReadOnlyList<RepoCardViewModel> Cards);

    /// <summary>
    ///     The per-group data <see cref="AddGroupTree"/> needs while it lists the group tree.
    /// </summary>
    /// <remarks>
    ///     Replaces the variables the local function used to capture. Used on the UI thread only; not
    ///     thread-safe.
    /// </remarks>
    /// <param name="Own">The shown repos listed under each group itself.</param>
    /// <param name="Subtree">The shown repos in each group's subtree (the group and every group inside
    ///     it, favorites excluded): their number is the group's count, and they make up its status
    ///     summary.</param>
    /// <param name="Stored">The repos stored in each group (favorites excluded), shown or not.</param>
    /// <param name="InGroup">The groups with a repo in them or in a group inside them, favorites
    ///     included.</param>
    /// <param name="Pending">The explicit stack of groups still to be listed.</param>
    private sealed record GroupListData(
        Dictionary<string, List<RepoCardViewModel>> Own,
        Dictionary<string, List<RepoCardViewModel>> Subtree,
        Dictionary<string, List<RepoCardViewModel>> Stored,
        HashSet<string> InGroup,
        Stack<GroupWork> Pending);

    /// <summary>
    ///     Adds one built-in section: its header (when it has any match) and, unless collapsed, its
    ///     cards. A filter shows everything, whatever the remembered collapsed state.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="UpdateDisplayedRepoCards"/> (it was a local function) so the
    ///     complexity of that method stays reviewable. Runs on the UI thread.
    /// </remarks>
    /// <param name="build">The rows being collected.</param>
    /// <param name="kind">The kind of section.</param>
    /// <param name="name">The section's name.</param>
    /// <param name="sectionCards">The matching cards that belong to the section.</param>
    private void AddSection(
        DisplayedListBuild build, RepoGroupKind kind, string name, IEnumerable<RepoCardViewModel> sectionCards)
    {
        var members = sectionCards.ToList();
        if (members.Count == 0)
        {
            return;
        }

        var collapsed = !build.IsFiltering && IsGroupCollapsed(name);
        var header = GetHeader(kind, name);
        header.Update(members.Count, collapsed, isToggleEnabled: !build.IsFiltering);
        header.UpdatePlace(depth: 0, parentName: null);
        header.UpdateColor(null);
        build.UsedHeaders.Add(header);
        build.SummaryScopes.Add(new GroupSummaryScope(header, members));
        build.Items.Add(header);
        if (!collapsed)
        {
            foreach (var member in members)
            {
                member.Depth = 0;
            }

            build.Items.AddRange(members);
            build.Cards.AddRange(members);
        }
    }

    /// <summary>
    ///     Adds the user's groups depth first with an explicit stack (so any depth works): each group's
    ///     header, then its subgroups, then its own repos.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="UpdateDisplayedRepoCards"/> (it was a local function). A group is
    ///     listed when something in it (itself or any subgroup) matches, or, with no filter, when it is
    ///     registered - so a group created empty is shown. A collapsed group hides its whole subtree; a
    ///     filter ignores that. Runs on the UI thread.
    /// </remarks>
    /// <param name="build">The rows being collected.</param>
    /// <param name="matches">The cards that match the filter.</param>
    /// <param name="plan">The group tree and the order of its groups.</param>
    private void AddGroupTree(DisplayedListBuild build, List<RepoCardViewModel> matches, GroupPlan plan)
    {
        var data = CollectGroupListData(matches, plan);
        PushGroups(data.Pending, plan.Tree, parent: null, depth: 0);
        while (data.Pending.Count > 0)
        {
            var work = data.Pending.Pop();

            // A group's own repos come after its whole subtree of subgroups
            if (work.OwnCards is not null)
            {
                foreach (var member in work.OwnCards)
                {
                    member.Depth = work.Depth;
                }

                build.Items.AddRange(work.OwnCards);
                build.Cards.AddRange(work.OwnCards);
                continue;
            }

            AddGroup(build, plan, data, work);
        }
    }

    /// <summary>
    ///     Gathers what <see cref="AddGroupTree"/> needs to know about each group before it lists any.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="UpdateDisplayedRepoCards"/>. Counts the shown repos under each group
    ///     itself and in its subtree; finds the groups with a repo in them or in a group inside them,
    ///     favorites included (a favorite keeps its group), which decides whether deleting the group has
    ///     contents to keep or delete; and the stored repos of each group, which decide whether it can be
    ///     sorted. Does not change anything. Runs on the UI thread.
    /// </remarks>
    /// <param name="matches">The cards that match the filter.</param>
    /// <param name="plan">The group tree and the order of its groups.</param>
    /// <returns>The per-group data, with an empty stack of pending groups.</returns>
    private GroupListData CollectGroupListData(List<RepoCardViewModel> matches, GroupPlan plan)
    {
        // The repos listed under each group itself, and the repos in each group's subtree
        var own = new Dictionary<string, List<RepoCardViewModel>>(RepoGroupName.Comparer);
        var subtree = new Dictionary<string, List<RepoCardViewModel>>(RepoGroupName.Comparer);
        foreach (var card in matches.Where(card => !card.IsFavorite && card.HasGroup))
        {
            if (!own.TryGetValue(card.GroupName!, out var members))
            {
                own[card.GroupName!] = members = [];
            }

            members.Add(card);
            foreach (var name in plan.Tree.GetAncestors(card.GroupName).Prepend(card.GroupName!))
            {
                if (!subtree.TryGetValue(name, out var inSubtree))
                {
                    subtree[name] = inSubtree = [];
                }

                inSubtree.Add(card);
            }
        }

        // The groups with a repo in them or in a group inside them, favorites included (a favorite
        // keeps its group), which decides whether deleting the group has contents to keep or delete
        var inGroup = new HashSet<string>(RepoGroupName.Comparer);
        foreach (var group in RepoCards.Where(card => card.HasGroup).Select(card => card.GroupName!))
        {
            inGroup.Add(group);
            inGroup.UnionWith(plan.Tree.GetAncestors(group));
        }

        var stored = new Dictionary<string, List<RepoCardViewModel>>(RepoGroupName.Comparer);
        foreach (var card in RepoCards.Where(card => !card.IsFavorite && card.HasGroup))
        {
            if (!stored.TryGetValue(card.GroupName!, out var storedMembers))
            {
                stored[card.GroupName!] = storedMembers = [];
            }

            storedMembers.Add(card);
        }

        return new GroupListData(own, subtree, stored, inGroup, new Stack<GroupWork>());
    }

    /// <summary>
    ///     Lists one group of the tree: its header and, unless the group is collapsed, schedules its own
    ///     repos and its subgroups.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="UpdateDisplayedRepoCards"/>. A group with nothing in it is skipped
    ///     when a filter is active or when it is not registered. The group's own repos are pushed first so
    ///     they are handled last, after the subgroups pushed next. Runs on the UI thread.
    /// </remarks>
    /// <param name="build">The rows being collected.</param>
    /// <param name="plan">The group tree and the order of its groups.</param>
    /// <param name="data">The per-group data and the stack of pending groups.</param>
    /// <param name="work">The group to list (not a step for the group's own repos).</param>
    private void AddGroup(DisplayedListBuild build, GroupPlan plan, GroupListData data, GroupWork work)
    {
        var name = work.Name;
        IReadOnlyList<RepoCardViewModel> subtree = data.Subtree.TryGetValue(name, out var inSubtree) ? inSubtree : [];
        var count = subtree.Count;
        if (count == 0 && (build.IsFiltering || !plan.Tree.IsRegistered(name)))
        {
            return;
        }

        var members = data.Own.TryGetValue(name, out var found) ? found : [];
        var collapsed = !build.IsFiltering && IsGroupCollapsed(name);
        var header = GetHeader(RepoGroupKind.Group, name);
        header.Update(count, collapsed, isToggleEnabled: !build.IsFiltering, directCount: members.Count);
        header.UpdatePlace(work.Depth, work.Parent);
        header.UpdateColor(_settings.FindGroupColor(name));
        header.UpdateOrder(
            GetGroupMoveReason(plan, name, RepoGroupMove.Up),
            GetGroupMoveReason(plan, name, RepoGroupMove.Down));
        header.UpdateSort(GetGroupSortReason(data.Stored.TryGetValue(name, out var storedOwn) ? storedOwn : []));
        header.UpdateContents(data.InGroup.Contains(name) || plan.Tree.GetChildren(name).Count > 0);
        build.UsedHeaders.Add(header);
        build.SummaryScopes.Add(new GroupSummaryScope(header, subtree));
        build.Items.Add(header);
        if (collapsed)
        {
            return;
        }

        // Pushed first so they are handled last, after the subgroups pushed next
        if (members.Count > 0)
        {
            data.Pending.Push(new GroupWork(name, work.Depth, work.Parent, members));
        }

        PushGroups(data.Pending, plan.Tree, name, work.Depth + 1);
    }

    /// <summary>
    ///     Keeps in the selection only the cards and groups that are shown, in the order of the list, and tells
    ///     the view to bring its own selection up to date (the list deselects the rows it moved).
    /// </summary>
    private void PruneSelection()
    {
        if (_selectedGroups.Count > 0)
        {
            var shown = GetShownGroupHeaders().Select(header => header.Name).ToHashSet(RepoGroupName.Comparer);
            ApplyGroupSelection([.. _selectedGroups.Where(shown.Contains)]);
        }

        if (_selectedCards.Count == 0)
        {
            return;
        }

        var shownCards = new HashSet<RepoCardViewModel>(DisplayedRepoCards, ReferenceEqualityComparer.Instance);
        ApplySelection(OrderCards(_selectedCards.Where(shownCards.Contains)));
    }

    /// <summary>
    ///     One step of the depth-first listing of the group tree in
    ///     <see cref="UpdateDisplayedRepoCards"/>: either a group still to be listed, or a group's own
    ///     repos, which are listed once all of its subgroups have been.
    /// </summary>
    /// <param name="Name">The group's name.</param>
    /// <param name="Depth">How many groups the group is inside.</param>
    /// <param name="Parent">The group it is inside, or <see langword="null"/> at the top level.</param>
    /// <param name="OwnCards">The group's own repos to list, or <see langword="null"/> when this step
    ///     is the group itself.</param>
    private readonly record struct GroupWork(
        string Name, int Depth, string? Parent, List<RepoCardViewModel>? OwnCards);

    /// <summary>
    ///     Pushes the groups directly inside a group (or at the top level) onto a stack so that the
    ///     first of them is popped first.
    /// </summary>
    /// <param name="stack">The stack to push onto.</param>
    /// <param name="tree">The group tree.</param>
    /// <param name="parent">The parent group, or <see langword="null"/> for the top level.</param>
    /// <param name="depth">The depth of the groups pushed.</param>
    private static void PushGroups(Stack<GroupWork> stack, RepoGroupHierarchy tree, string? parent, int depth)
    {
        var children = tree.GetChildren(parent);
        for (var index = children.Count - 1; index >= 0; index--)
        {
            stack.Push(new GroupWork(children[index], depth, parent, null));
        }
    }

    /// <summary>
    ///     Makes <paramref name="target"/> contain exactly <paramref name="desired"/>, in order, with the
    ///     fewest notifications: runs of unwanted items are removed with one change each, the items that
    ///     stay are moved only when their order changed, and runs of new items are inserted with one
    ///     change each, however many repos an add brings.
    /// </summary>
    /// <remarks>
    ///     Linear in the size of the lists apart from the moves, which cost what the collection's own
    ///     move costs; it never searches the target once per desired item. The updates are in place
    ///     (never a reset), so a bound list keeps its selection, focus and scroll position.
    /// </remarks>
    /// <typeparam name="T">The element type; compared by reference.</typeparam>
    /// <param name="target">The collection the view is bound to.</param>
    /// <param name="desired">The wanted contents, without duplicates.</param>
    internal static void SyncCollection<T>(RangeObservableCollection<T> target, IReadOnlyList<T> desired)
        where T : class
    {
        // First drop what is no longer wanted, a run at a time from the end so positions stay valid
        var wanted = new HashSet<T>(desired, ReferenceEqualityComparer.Instance);
        var end = target.Count;
        for (var i = target.Count - 1; i >= -1; i--)
        {
            if (i >= 0 && !wanted.Contains(target[i]))
            {
                continue;
            }

            // target[i + 1 .. end) is a run of unwanted items
            target.RemoveRange(i + 1, end - (i + 1));
            end = i;
        }

        // What stays, in the wanted order: every desired item that is already in the target
        var present = new HashSet<T>(target, ReferenceEqualityComparer.Instance);
        var common = desired.Where(present.Contains).ToList();

        // Reorder the items that stay: everything before position i already matches. Only a real
        // reorder gets here with a mismatch, and the wanted item is always at or after i
        for (var i = 0; i < common.Count; i++)
        {
            if (ReferenceEquals(target[i], common[i]))
            {
                continue;
            }

            var existing = i + 1;
            while (!ReferenceEquals(target[existing], common[i]))
            {
                existing++;
            }

            target.Move(existing, i);
        }

        // Now the target holds the items that stay in the wanted order: insert the new ones, a run
        // of consecutive new items at a time
        var run = new List<T>();
        for (var i = 0; i < desired.Count; i++)
        {
            if (!present.Contains(desired[i]))
            {
                run.Add(desired[i]);
                continue;
            }

            if (run.Count > 0)
            {
                target.InsertRange(i - run.Count, run);
                run.Clear();
            }
        }

        if (run.Count > 0)
        {
            target.InsertRange(desired.Count - run.Count, run);
        }
    }

    /// <summary>
    ///     Gets the header for a section, creating it (and wiring its requests) the first time it is
    ///     needed so the same instance is reused while the section exists.
    /// </summary>
    /// <param name="kind">The kind of section.</param>
    /// <param name="name">The section's display name.</param>
    /// <returns>The section's header.</returns>
    private RepoGroupHeaderViewModel GetHeader(RepoGroupKind kind, string name)
    {
        var key = $"{kind}:{name}";
        if (_headers.TryGetValue(key, out var existing) && string.Equals(existing.Name, name, StringComparison.Ordinal))
        {
            return existing;
        }

        var header = new RepoGroupHeaderViewModel(kind, name);
        header.ToggleRequested += (_, _) => ToggleGroupCollapsed(header.Name);
        header.RenameRequested += (_, _) => GroupRenameRequested?.Invoke(this, header.Name);
        header.RemoveGroupRequested += (_, _) => GroupRemoveRequested?.Invoke(this, header.Name);
        header.RemoveGroupWithContentsRequested += (_, _) => GroupRemoveWithContentsRequested?.Invoke(this, header.Name);
        header.AddRepoRequested += (_, _) => GroupAddRepoRequested?.Invoke(this, header.Name);
        header.NewSubgroupRequested += (_, _) => GroupNewSubgroupRequested?.Invoke(this, header.Name);
        header.MoveRequested += (_, move) => MoveGroup(header.Name, move);
        header.SortByNameRequested += (_, _) => SortGroupByName(header.Name);
        header.PullAllRequested += (_, _) => _ = StartPullAllAsync(header.Name);
        header.RefreshAllRequested += (_, _) => _ = StartRefreshAllAsync(header.Name);
        header.SwitchBranchAllRequested += (_, _) => GroupSwitchBranchRequested?.Invoke(this, header.Name);
        _headers[key] = header;
        return header;
    }

    /// <summary>
    ///     Gets whether a section (a group, or the built-in Favorites or Ungrouped section) is
    ///     remembered as collapsed.
    /// </summary>
    /// <param name="name">The section's name; letter case is ignored.</param>
    /// <returns><see langword="true"/> when the user collapsed the section.</returns>
    public bool IsGroupCollapsed(string name) =>
        (_settings.CollapsedGroups ?? []).Contains(name, RepoGroupName.Comparer);

    /// <summary>
    ///     Collapses an expanded section, or expands a collapsed one, remembers that in the settings
    ///     and refreshes the list.
    /// </summary>
    /// <remarks>
    ///     Allowed while a filter is active (the remembered state changes, the filtered list keeps
    ///     showing every match), though the header's toggle is disabled then.
    /// </remarks>
    /// <param name="name">The section's name (a group name, or <c>Favorites</c> or
    ///     <c>Ungrouped</c>); letter case is ignored.</param>
    public void ToggleGroupCollapsed(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var collapse = !IsGroupCollapsed(name);
        CommitSettingsChange(settings =>
        {
            settings.CollapsedGroups ??= [];
            settings.CollapsedGroups.RemoveAll(entry => RepoGroupName.Comparer.Equals(entry, name));
            if (collapse)
            {
                settings.CollapsedGroups.Add(name);
            }
        });

        UpdateDisplayedRepoCards();
    }

    /// <summary>
    ///     Renames a group: every repo in it moves to the new name, and its collapsed state, its color
    ///     and its place in the user's group order move with it.
    /// </summary>
    /// <param name="oldName">The group's current name; letter case is ignored.</param>
    /// <param name="newName">The new name. It must be valid (see <see cref="RepoGroupName.Validate"/>)
    ///     and must not be another existing group's name; changing only the letter case of the
    ///     group's own name is allowed.</param>
    /// <returns><see langword="true"/> when the group was renamed (or the name was already so);
    ///     <see langword="false"/> when the group does not exist or the new name cannot be used, in
    ///     which case nothing changed.</returns>
    public bool RenameGroup(string oldName, string newName)
    {
        var target = RepoGroupName.Normalize(newName);
        if (target is null ||
            RepoGroupName.Validate(target) != RepoGroupNameProblem.None ||
            !GroupNames.Contains(oldName, RepoGroupName.Comparer) ||
            GroupNames.Any(other =>
                RepoGroupName.Comparer.Equals(other, target) && !RepoGroupName.Comparer.Equals(other, oldName)))
        {
            return false;
        }

        // Every member takes the new spelling; the collapsed state, the color, the place in the
        // user's group order and the place in the hierarchy (as the group and as a parent) follow the name
        var wasCollapsed = IsGroupCollapsed(oldName);
        var color = _settings.FindGroupColor(oldName);
        var order = (_settings.GroupOrder ?? [])
            .Select(entry => RepoGroupName.Comparer.Equals(entry, oldName) ? target : entry)
            .ToList();
        var parents = new Dictionary<string, string>(RepoGroupName.Comparer);
        foreach (var (child, parent) in BuildGroupHierarchy().GetStoredParents())
        {
            parents[RepoGroupName.Comparer.Equals(child, oldName) ? target : child] =
                RepoGroupName.Comparer.Equals(parent, oldName) ? target : parent;
        }

        CommitSettingsChange(settings =>
        {
            foreach (var repo in settings.RecentRepos.Where(repo => IsInGroup(repo, oldName)))
            {
                repo.GroupName = target;
            }

            settings.CollapsedGroups?.RemoveAll(entry => RepoGroupName.Comparer.Equals(entry, oldName));
            if (wasCollapsed)
            {
                (settings.CollapsedGroups ??= []).Add(target);
            }

            RemoveGroupColor(settings, oldName);
            if (color is not null)
            {
                settings.GroupColors[target] = color;
            }

            settings.GroupOrder = [.. order];
            settings.GroupParents = parents;
            settings.RenameGroupLaunchProfile(oldName, target);
        });

        FinishGroupEdit();
        return true;
    }

    /// <summary>
    ///     Gets the group a group is directly inside.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The parent group's name, or <see langword="null"/> for a top-level group or a group that
    ///     does not exist.</returns>
    public string? GetGroupParent(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return BuildGroupHierarchy().GetParent(groupName);
    }

    /// <summary>
    ///     Gets the path of a group through the tree, for telling nested groups apart in a menu: the groups
    ///     it is inside, outermost first, then the group itself, joined by <c> &gt; </c>.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>For example <c>Client &gt; Project</c>; just the name for a top-level group, and the name
    ///     as given for a group that does not exist.</returns>
    public string GetGroupPath(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var tree = BuildGroupHierarchy();
        var name = tree.GetName(groupName) ?? groupName;
        return string.Join(" > ", tree.GetAncestors(name).Reverse().Append(name));
    }

    /// <summary>
    ///     Creates a group inside another group and saves it.
    /// </summary>
    /// <remarks>
    ///     The new group has no repo yet, so it is <em>registered</em> in the hierarchy (see
    ///     <see cref="AppSettings.GroupParents"/>) and exists, shown with its header and no repos, until it
    ///     is deleted; the parent and every group the parent is inside are registered too. The parent
    ///     and the groups it is inside are expanded so the new group is seen. Nothing on disk or in any repository changes. Group names are
    ///     unique across the whole tree, so a name that any group already has - whatever its place - is
    ///     refused.
    /// </remarks>
    /// <param name="parentName">The group to create the new group inside; letter case is ignored. It must
    ///     exist.</param>
    /// <param name="name">The new group's name. It must be valid (see
    ///     <see cref="RepoGroupName.Validate"/>) and must not be any existing group's name.</param>
    /// <returns><see langword="true"/> when the group was created; <see langword="false"/> when the
    ///     parent does not exist or the name cannot be used, in which case nothing changed.</returns>
    public bool CreateSubgroup(string parentName, string name)
    {
        ArgumentNullException.ThrowIfNull(parentName);

        var tree = BuildGroupHierarchy();
        var parent = tree.GetName(parentName);
        var created = RepoGroupName.Normalize(name);
        if (parent is null ||
            created is null ||
            RepoGroupName.Validate(created) != RepoGroupNameProblem.None ||
            tree.Contains(created))
        {
            return false;
        }

        // The new group, its parent and everything the parent is inside take part in the hierarchy
        var parents = tree.GetStoredParents();
        parents[created] = parent;
        foreach (var registered in tree.GetAncestors(parent).Prepend(parent))
        {
            parents.TryAdd(registered, tree.GetParent(registered) ?? string.Empty);
        }

        CommitSettingsChange(settings =>
        {
            settings.GroupParents = parents;
            settings.CollapsedGroups?.RemoveAll(entry =>
                RepoGroupName.Comparer.Equals(entry, parent) ||
                tree.GetAncestors(parent).Contains(entry, RepoGroupName.Comparer));
        });

        FinishGroupEdit();
        return true;
    }

    /// <summary>
    ///     Removes every color entry of a group (letter case ignored) from some settings.
    /// </summary>
    /// <param name="settings">The settings to change.</param>
    /// <param name="groupName">The group's name.</param>
    private static void RemoveGroupColor(AppSettings settings, string groupName)
    {
        settings.GroupColors ??= new Dictionary<string, string>(RepoGroupName.Comparer);
        foreach (var key in settings.GroupColors.Keys.Where(key => RepoGroupName.Comparer.Equals(key, groupName)).ToList())
        {
            settings.GroupColors.Remove(key);
        }
    }

    /// <summary>
    ///     Removes a group but keeps everything in it: its repos move to the group it was inside (or
    ///     become ungrouped when it was at the top level), its subgroups move there too, and its
    ///     remembered collapsed state, color, place in the group order and place in the hierarchy are
    ///     forgotten (nothing on disk or in any repository changes).
    /// </summary>
    /// <remarks>
    ///     The group's subgroups take the group's displayed place among its siblings, in their own
    ///     order, whether or not the group had a stored place in the group order (see
    ///     <see cref="RepoGroupHierarchy.Pop"/>). The repos listed directly under the group (not its
    ///     favorites, which are listed under Favorites) move as one block, in the order they were
    ///     listed in, to the end of the repos the parent group lists directly - or to the end of
    ///     Ungrouped for a top-level group - so they follow the repos the parent already had; every other
    ///     repo keeps its place, and so do the group's favorites, which only change group. The new repo
    ///     order counts as chosen by the user only when it differs from the old one. Everything is
    ///     one change of the settings (one save).
    /// </remarks>
    /// <param name="name">The group's name; letter case is ignored.</param>
    /// <returns><see langword="true"/> when the group existed and was removed.</returns>
    public bool RemoveGroup(string name)
    {
        if (!GroupNames.Contains(name, RepoGroupName.Comparer))
        {
            return false;
        }

        var tree = BuildGroupHierarchy();
        var removed = tree.GetName(name)!;
        var parent = tree.GetParent(removed);
        var (parents, order) = tree.Pop(removed);

        // The group's listed repos move as one block behind the parent's own listed repos (or, with
        // none, to the end of the list, as a drop on a header does)
        var moving = GetDirectCards(removed);
        var movingSet = new HashSet<RepoCardViewModel>(moving, ReferenceEqualityComparer.Instance);
        var ordered = RepoCards.Where(card => !movingSet.Contains(card)).ToList();
        var index = ordered.FindLastIndex(card =>
            !card.IsFavorite && RepoGroupName.Comparer.Equals(card.GroupName ?? string.Empty, parent ?? string.Empty)) + 1;
        ordered.InsertRange(index == 0 ? ordered.Count : index, moving);
        var orderChanged = !ordered.SequenceEqual(RepoCards, ReferenceEqualityComparer.Instance);
        var paths = ordered.Select(card => card.RepoPath).ToList();
        CommitSettingsChange(settings =>
        {
            foreach (var repo in settings.RecentRepos.Where(repo => IsInGroup(repo, name)))
            {
                repo.GroupName = parent;
            }

            if (orderChanged)
            {
                ApplyRepoOrder(settings.RecentRepos, paths);
                settings.HasUserRepoOrder = true;
            }

            settings.CollapsedGroups?.RemoveAll(entry => RepoGroupName.Comparer.Equals(entry, name));
            RemoveGroupColor(settings, name);
            settings.GroupParents = parents;
            settings.GroupOrder = order;
        });

        if (orderChanged)
        {
            SyncCollection(RepoCards, ordered);
        }

        FinishGroupEdit();
        return true;
    }

    /// <summary>
    ///     Gets what is in a group, for the confirmation of deleting it.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The counts; all 0 for a group that does not exist.</returns>
    public GroupContents GetGroupContents(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var tree = BuildGroupHierarchy();
        var subtree = new HashSet<string>(tree.GetSubtree(groupName), RepoGroupName.Comparer);
        var inside = RepoCards.Where(card => card.HasGroup && subtree.Contains(card.GroupName!)).ToList();
        var direct = inside.Where(card => RepoGroupName.Comparer.Equals(card.GroupName, groupName)).ToList();
        return new GroupContents(
            Name: tree.GetName(groupName) ?? groupName,
            DirectRepoCount: direct.Count,
            DirectSubgroupCount: tree.GetChildren(groupName).Count,
            RepoCount: inside.Count,
            SubgroupCount: Math.Max(subtree.Count - 1, 0),
            FavoriteCount: inside.Count(card => card.IsFavorite),
            DirectFavoriteCount: direct.Count(card => card.IsFavorite));
    }

    /// <summary>
    ///     Deletes a group together with everything in it: the group, every group inside it and every repo
    ///     in any of them are removed from AgentControl's list (nothing on disk or in any repository is
    ///     touched).
    /// </summary>
    /// <remarks>
    ///     A repo is in the group when its group is the group or one of the groups inside it - a favorite
    ///     is too, though it is listed under Favorites, so it is removed with its group. The removal is one
    ///     change of the settings (one save): the repos' entries, with their colors and favorite marks,
    ///     leave the list, and the collapsed state, color, place in the order and place in the hierarchy
    ///     of every deleted group are forgotten. Each removed card is retired, as a card removed one at a
    ///     time is, so nothing it still has running can report back. The caller confirms first.
    /// </remarks>
    /// <param name="name">The group's name; letter case is ignored.</param>
    /// <returns><see langword="true"/> when the group existed and was deleted.</returns>
    public bool RemoveGroupWithContents(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!GroupNames.Contains(name, RepoGroupName.Comparer))
        {
            return false;
        }

        var tree = BuildGroupHierarchy();
        var subtree = new HashSet<string>(tree.GetSubtree(name), RepoGroupName.Comparer);
        var doomed = RepoCards.Where(card => card.HasGroup && subtree.Contains(card.GroupName!)).ToList();
        var parents = tree.GetStoredParents();
        foreach (var group in subtree)
        {
            parents.Remove(group);
        }

        CommitSettingsChange(settings =>
        {
            settings.RecentRepos.RemoveAll(repo => subtree.Contains(RepoGroupName.Sanitize(repo.GroupName) ?? string.Empty));
            settings.CollapsedGroups?.RemoveAll(subtree.Contains);
            settings.GroupOrder?.RemoveAll(subtree.Contains);
            foreach (var group in subtree)
            {
                RemoveGroupColor(settings, group);
            }

            settings.GroupParents = parents;
        });

        foreach (var card in doomed)
        {
            RemoveCard(card);
        }

        FinishGroupEdit();
        return true;
    }

    /// <summary>
    ///     Brings the cards and the list up to date after a group rename, removal or color change.
    /// </summary>
    private void FinishGroupEdit()
    {
        foreach (var card in RepoCards)
        {
            card.RaiseGroupPropertiesChanged();
        }

        UpdateDisplayedRepoCards();
    }

    /// <summary>
    ///     Tells every card that the launch profile it launches with may have changed: a group moved into
    ///     or out of another group, so what its repos inherit through the groups changed (see
    ///     <see cref="RepoCardViewModel.RaiseLaunchProfileChanged"/>).
    /// </summary>
    private void RaiseCardsLaunchProfileChanged()
    {
        foreach (var card in RepoCards)
        {
            card.RaiseLaunchProfileChanged();
        }
    }

    /// <summary>
    ///     Gives one of the user's groups a color from the card color palette, or takes its color
    ///     away, and saves the choice.
    /// </summary>
    /// <remarks>
    ///     The color shows as an accent on the group's header and is the tile color of the group's
    ///     repos that have no card color of their own (a card's own color wins). It is stored only in
    ///     the per-user settings (<see cref="AppSettings.GroupColors"/>), never in a repository; it is
    ///     applied at once and saved in the background (see <see cref="CommitSettingsChange"/>).
    ///     Favorites and Ungrouped are not groups of the user's own and cannot be colored.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="colorName">A palette color's name (letter case ignored), or
    ///     <see langword="null"/> (or blank) for no color.</param>
    /// <returns><see langword="true"/> when the group now has the requested color (including when it
    ///     already had); <see langword="false"/> when the group does not exist (or is a built-in
    ///     section) or the color is not in the palette - nothing changed then.</returns>
    public bool SetGroupColor(string groupName, string? colorName)
    {
        var name = RepoGroupName.Sanitize(groupName);
        var requested = string.IsNullOrWhiteSpace(colorName) ? null : CardColorPalette.Find(colorName);
        if (name is null ||
            !GroupNames.Contains(name, RepoGroupName.Comparer) ||
            (requested is null && !string.IsNullOrWhiteSpace(colorName)))
        {
            return false;
        }

        // Stored under the group's own spelling; nothing to save when the color is already so
        var group = RepoGroupName.Canonicalize(name, GroupNames);
        var color = requested?.Name;
        if (string.Equals(_settings.FindGroupColor(group), color, StringComparison.Ordinal))
        {
            return true;
        }

        CommitSettingsChange(settings =>
        {
            RemoveGroupColor(settings, group);
            if (color is not null)
            {
                settings.GroupColors[group] = color;
            }
        });

        FinishGroupEdit();
        return true;
    }

    /// <summary>
    ///     Gets the entries of a group header's "Default launch profile" submenu: Inherit (what the group
    ///     gets from the group it is inside, or from Settings), then each profile.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The entries, the group's stored choice marked current (see
    ///     <see cref="LaunchProfileResolver.GetDefaultChoices"/>).</returns>
    public IReadOnlyList<LaunchProfileChoice> GetGroupLaunchProfileChoices(string groupName) =>
        LaunchProfileResolver.GetDefaultChoices(
            _settings.LaunchProfiles,
            _settings.FindGroupLaunchProfile(groupName),
            LaunchProfileResolver.Resolve(_settings, null, GetGroupParent(groupName)));

    /// <summary>
    ///     Gets the tooltip of a group header's "Default launch profile" item.
    /// </summary>
    /// <remarks>
    ///     The item changes only the group whose menu was opened (see <see cref="SetGroupLaunchProfile"/>),
    ///     so when that group is one of several selected the tooltip says the others are left as they are.
    /// </remarks>
    /// <param name="selectionSize">How many groups are selected together with the group whose menu was
    ///     opened (the header's <see cref="RepoGroupHeaderViewModel.SelectionSize"/>); 0 or 1 for a group
    ///     that is not one of several.</param>
    /// <returns>The tooltip text.</returns>
    public static string GetGroupLaunchProfileTooltip(int selectionSize) =>
        selectionSize > 1
            ? "Choose the launch profile this group's repos and subgroups launch with unless they choose their own. " +
              $"Only this group changes; the other {selectionSize - 1} selected groups keep their own choice " +
              "(stored only in your AgentControl settings)"
            : "Choose the launch profile this group's repos and subgroups launch with unless they choose their own " +
              "(stored only in your AgentControl settings)";

    /// <summary>
    ///     Chooses the default launch profile of one of the user's groups (inherited by its repos and the
    ///     groups inside it that chose none) and saves the choice, only in the per-user settings.
    /// </summary>
    /// <remarks>
    ///     Unlike Pull all, Refresh, Switch branch and Move into group, this acts on the one group whose menu
    ///     was opened, never on the other selected groups, as the group header's color, rename and sort
    ///     do; <see cref="GetGroupLaunchProfileTooltip"/> says so in the menu. Nothing is saved when the
    ///     group already has the choice.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="reference">A profile id, or <see langword="null"/> to inherit.</param>
    /// <returns><see langword="true"/> when the group now has the choice (including when it already had);
    ///     <see langword="false"/> when the
    ///     group does not exist or <paramref name="reference"/> names no profile - nothing changed then.</returns>
    public bool SetGroupLaunchProfile(string groupName, string? reference)
    {
        var name = RepoGroupName.Sanitize(groupName);
        var repaired = LaunchProfileRules.RepairReference(reference, _settings.LaunchProfiles);
        if (name is null || !GroupNames.Contains(name, RepoGroupName.Comparer) || (reference is not null && repaired is null))
        {
            return false;
        }

        // Stored under the group's own spelling; nothing to save when the choice is already so
        var group = RepoGroupName.Canonicalize(name, GroupNames);
        if (string.Equals(_settings.FindGroupLaunchProfile(group), repaired, StringComparison.Ordinal))
        {
            return true;
        }

        // Every card may inherit the choice, so every label is refreshed
        CommitSettingsChange(settings =>
        {
            foreach (var key in settings.GroupLaunchProfiles.Keys.Where(key => RepoGroupName.Comparer.Equals(key, group)).ToList())
            {
                settings.GroupLaunchProfiles.Remove(key);
            }

            if (repaired is not null)
            {
                settings.GroupLaunchProfiles[group] = repaired;
            }
        });

        FinishGroupEdit();
        return true;
    }

    /// <summary>
    ///     The explanation shown (as a tooltip on the disabled Move items of a group header's menu)
    ///     while the filter has text and so the order of the groups cannot be changed.
    /// </summary>
    public const string GroupReorderDisabledWhileFilteringMessage =
        "Clear the filter to change the order of the groups: while the filter has text only some groups " +
        "are shown, so their positions cannot be changed.";

    /// <summary>
    ///     The groups as the window needs them to decide what can be moved where: the group tree and
    ///     which groups have a section of their own.
    /// </summary>
    /// <param name="Tree">The group tree, including the groups that only a favorite repo is in and
    ///     the registered groups with no repo.</param>
    /// <param name="WithSection">The groups that have a header in the list: those with a repo that is
    ///     not a favorite anywhere in their subtree, and the registered groups.</param>
    private sealed record GroupPlan(RepoGroupHierarchy Tree, HashSet<string> WithSection);

    /// <summary>
    ///     Builds the group tree from the live settings and the cards.
    /// </summary>
    /// <remarks>
    ///     The groups of the cards are added to the groups the settings name, so a card whose group the
    ///     settings do not list yet (a moment while a repo is being added) is still shown.
    /// </remarks>
    /// <returns>The tree.</returns>
    private RepoGroupHierarchy BuildGroupHierarchy() =>
        new(
            _settings.GetGroupNames().Concat(RepoCards.Where(card => card.HasGroup).Select(card => card.GroupName!)),
            _settings.GroupParents,
            _settings.GroupOrder);

    /// <summary>
    ///     Builds the group tree and works out which groups have a section of their own.
    /// </summary>
    /// <returns>The plan.</returns>
    private GroupPlan BuildGroupPlan()
    {
        var tree = BuildGroupHierarchy();
        var withSection = new HashSet<string>(tree.Groups.Where(tree.IsRegistered), RepoGroupName.Comparer);
        foreach (var group in RepoCards.Where(card => !card.IsFavorite && card.HasGroup).Select(card => card.GroupName!))
        {
            withSection.Add(group);
            withSection.UnionWith(tree.GetAncestors(group));
        }

        return new GroupPlan(tree, withSection);
    }

    /// <summary>
    ///     Gets the groups next to a group that have a section of their own (the group itself
    ///     included), in the order the list shows them - the groups a Move or a drag can put it between.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="parent">The group they are inside, or <see langword="null"/> for the top level.</param>
    /// <returns>The groups' names, first to last.</returns>
    private static List<string> GetSiblingGroups(GroupPlan plan, string? parent) =>
        [.. plan.Tree.GetChildren(parent).Where(plan.WithSection.Contains)];

    /// <summary>
    ///     Gets why a group cannot be moved up or down now.
    /// </summary>
    /// <remarks>
    ///     The wording is what the header's menu shows as the tooltip of the disabled item. A group is
    ///     moved among the groups next to it (inside the same parent group, or at the top level) that
    ///     have a section, so a group whose repos are all favorites (it has no header) cannot be moved;
    ///     Favorites stays first and Ungrouped last.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="move">The move.</param>
    /// <returns>The reason, or <see langword="null"/> when the move is allowed: the filter has no
    ///     text, the group has a section, and it is not already at that end of the groups next to it.</returns>
    public string? GetGroupMoveDisabledReason(string groupName, RepoGroupMove move)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return GetGroupMoveReason(BuildGroupPlan(), groupName, move);
    }

    /// <summary>
    ///     Gets why a group cannot be moved up or down now, for a plan that is already built.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="move">The move.</param>
    /// <returns>The reason, or <see langword="null"/> when the move is allowed.</returns>
    private string? GetGroupMoveReason(GroupPlan plan, string groupName, RepoGroupMove move)
    {
        if (!IsReorderEnabled)
        {
            return GroupReorderDisabledWhileFilteringMessage;
        }

        if (RepoGroupName.IsReserved(groupName))
        {
            return "Favorites always come first and Ungrouped last, so they cannot be moved.";
        }

        var parent = plan.Tree.GetParent(groupName);
        var siblings = GetSiblingGroups(plan, parent);
        var index = siblings.FindIndex(group => RepoGroupName.Comparer.Equals(group, groupName));
        var within = parent is null ? string.Empty : " in its parent group";
        return index switch
        {
            < 0 => "This group is no longer in the list.",
            0 when move == RepoGroupMove.Up => $"This group is already the first group{within}.",
            _ when move == RepoGroupMove.Down && index == siblings.Count - 1 => $"This group is already the last group{within}.",
            _ => null
        };
    }

    /// <summary>
    ///     Gets whether a group can be moved the given way now.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="move">The move.</param>
    /// <returns><see langword="true"/> when <see cref="GetGroupMoveDisabledReason"/> has no reason.</returns>
    public bool CanMoveGroup(string groupName, RepoGroupMove move) => GetGroupMoveDisabledReason(groupName, move) is null;

    /// <summary>
    ///     Moves a group one place up or down among the groups next to it and saves the new order.
    /// </summary>
    /// <remarks>
    ///     The group swaps places with the group before (or after) it inside the same parent group (or at
    ///     the top level). The whole order of the groups as shown is then stored
    ///     (<see cref="AppSettings.GroupOrder"/>), so groups that had no stored position yet keep the
    ///     place they were shown at. Nothing changes (and nothing is saved) when the move is not allowed.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="move">The move.</param>
    /// <returns><see langword="true"/> when the group was moved; <see langword="false"/> when the move
    ///     is not allowed (see <see cref="GetGroupMoveDisabledReason"/>); nothing changed then.</returns>
    public bool MoveGroup(string groupName, RepoGroupMove move)
    {
        var plan = BuildGroupPlan();
        if (GetGroupMoveReason(plan, groupName, move) is not null)
        {
            return false;
        }

        var parent = plan.Tree.GetParent(groupName);
        var siblings = GetSiblingGroups(plan, parent);
        var index = siblings.FindIndex(group => RepoGroupName.Comparer.Equals(group, groupName));
        var neighbor = siblings[move == RepoGroupMove.Up ? index - 1 : index + 1];
        return PlaceGroups(plan, [siblings[index]], parent, neighbor, insertBefore: move == RepoGroupMove.Up);
    }

    /// <summary>
    ///     The explanation shown (as the tooltip of the disabled "Move into group" item of a group header's
    ///     menu) while the filter has text and so the groups cannot be rearranged.
    /// </summary>
    public const string GroupMoveIntoDisabledWhileFilteringMessage =
        "Clear the filter to move a group into another: while the filter has text only some groups are " +
        "shown, so the groups cannot be rearranged.";

    /// <summary>
    ///     Gets the groups a group can be moved into from its header's menu, in the order the list shows
    ///     them (each group followed by its subgroups).
    /// </summary>
    /// <remarks>
    ///     Every group except the group itself, the groups inside it (that would make a loop) and the group
    ///     it is inside already. Favorites and Ungrouped are not groups, so they are never listed. A group
    ///     whose repos are all favorites (it has no header) is listed too: moving a group into it makes it
    ///     visible, and putting a group inside another is not a matter of what the other holds.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The target groups' names as spelled; empty for a name that is no group.</returns>
    public IReadOnlyList<string> GetGroupMoveIntoTargets(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return GetGroupMoveIntoTargets([groupName]);
    }

    /// <summary>
    ///     Gets the groups several groups can be moved into together, in the order the list shows them
    ///     (each group followed by its subgroups).
    /// </summary>
    /// <remarks>
    ///     A group is listed only when the move into it is allowed for every one of the groups (see
    ///     <see cref="GetGroupMoveIntoTargets(string)"/>): it is none of them, not inside any of them and not
    ///     the group any of them is inside already. A group that is inside another of the groups moves with it
    ///     and is not looked at separately.
    /// </remarks>
    /// <param name="groupNames">The groups' names; letter case is ignored.</param>
    /// <returns>The target groups' names as spelled; empty when no name is a group.</returns>
    public IReadOnlyList<string> GetGroupMoveIntoTargets(IReadOnlyList<string> groupNames)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        var tree = BuildGroupHierarchy();
        var roots = NormalizeGroups(tree, groupNames);
        return
        [
            .. tree.GetTreeOrder()
                .Select(node => node.Name)
                .Where(name => roots.Count > 0 && roots.All(root => CanMoveInto(tree, root, name)))
        ];
    }

    /// <summary>
    ///     Gets whether a group can be put inside another group (or at the top level) from a header's menu:
    ///     that does not make a loop and changes where the group is.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="group">The group to move, as spelled.</param>
    /// <param name="newParent">The group to put it inside, or <see langword="null"/> for the top level.</param>
    /// <returns><see langword="true"/> when the move is allowed.</returns>
    private static bool CanMoveInto(RepoGroupHierarchy tree, string group, string? newParent) =>
        tree.CanMove(group, newParent) &&
        !RepoGroupName.Comparer.Equals(tree.GetParent(group) ?? string.Empty, tree.GetName(newParent) ?? string.Empty);

    /// <summary>
    ///     Gets whether several groups can all be taken out of their parent groups and put at the top level.
    /// </summary>
    /// <remarks>
    ///     The "Move to top level" item is offered only when every one of the groups (those that are not inside
    ///     another of them) is inside a group; a top-level group is at the top level already.
    /// </remarks>
    /// <param name="groupNames">The groups' names; letter case is ignored.</param>
    /// <returns><see langword="true"/> when the move to the top level is allowed.</returns>
    public bool CanMoveGroupsToTopLevel(IReadOnlyList<string> groupNames)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        var tree = BuildGroupHierarchy();
        var roots = NormalizeGroups(tree, groupNames);
        return roots.Count > 0 && roots.All(root => CanMoveInto(tree, root, null));
    }

    /// <summary>
    ///     Gets why the "Move into group" choices of a group's header menu are not available now.
    /// </summary>
    /// <remarks>
    ///     The wording is what the menu shows as the tooltip of the disabled item. The choices are available
    ///     whenever the filter has no text and the group exists, because "New group..." is always a place the
    ///     group can go (see <see cref="MoveGroupIntoNewGroup(string, string)"/>), also when no other group is a target.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The reason, or <see langword="null"/> when the group can be moved somewhere.</returns>
    public string? GetGroupMoveIntoDisabledReason(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return GetGroupMoveIntoDisabledReason([groupName]);
    }

    /// <summary>
    ///     Gets why the "Move into group" choices of a header menu are not available now for several groups.
    /// </summary>
    /// <param name="groupNames">The groups' names; letter case is ignored.</param>
    /// <returns>The reason, or <see langword="null"/> when the groups can be moved somewhere: the filter has
    ///     no text and at least one name is a group.</returns>
    public string? GetGroupMoveIntoDisabledReason(IReadOnlyList<string> groupNames)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        if (!IsReorderEnabled)
        {
            return GroupMoveIntoDisabledWhileFilteringMessage;
        }

        if (groupNames.Any(RepoGroupName.IsReserved))
        {
            return "Favorites always come first and Ungrouped last, so they cannot be moved.";
        }

        if (NormalizeGroups(BuildGroupHierarchy(), groupNames).Count == 0)
        {
            return "This group is no longer in the list.";
        }

        return null;
    }

    /// <summary>
    ///     Moves a group into another group, or to the top level, from its header's menu - the way to do
    ///     what dragging the header inside another does, for people who cannot or do not want to drag.
    /// </summary>
    /// <remarks>
    ///     The group becomes the last subgroup of the new parent (or the last top-level group), with its
    ///     repos and subgroups; the hierarchy and the order are stored in one save. A collapsed group stays
    ///     collapsed. Nothing changes (and nothing is saved) when the move is not allowed: the filter has
    ///     text, the group or the target does not exist, the target is the group itself or inside it, or the
    ///     group is inside that target (or at the top level) already.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <param name="newParent">The group to move it into (letter case is ignored), or
    ///     <see langword="null"/> for the top level.</param>
    /// <returns><see langword="true"/> when the group was moved; <see langword="false"/> otherwise.</returns>
    public bool MoveGroupInto(string groupName, string? newParent)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return MoveGroupInto([groupName], newParent);
    }

    /// <summary>
    ///     Moves several groups into another group, or to the top level, in one step and one save.
    /// </summary>
    /// <remarks>
    ///     The groups become the last subgroups of the new parent (or the last top-level groups), in the order
    ///     the list shows them, each with its repos and subgroups. A group that is inside another of the groups
    ///     is not moved separately: it moves with that group. Nothing changes (and nothing is saved) when the
    ///     move is not allowed for even one of the groups (see
    ///     <see cref="GetGroupMoveIntoTargets(IReadOnlyList{string})"/>) or the filter has text.
    /// </remarks>
    /// <param name="groupNames">The groups' names; letter case is ignored.</param>
    /// <param name="newParent">The group to move them into (letter case is ignored), or
    ///     <see langword="null"/> for the top level.</param>
    /// <returns><see langword="true"/> when the groups were moved; <see langword="false"/> otherwise.</returns>
    public bool MoveGroupInto(IReadOnlyList<string> groupNames, string? newParent)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        if (!IsReorderEnabled)
        {
            return false;
        }

        var plan = BuildGroupPlan();
        var tree = plan.Tree;
        var roots = NormalizeGroups(tree, groupNames);
        if (roots.Count == 0 || roots.Any(root => !CanMoveInto(tree, root, newParent)))
        {
            return false;
        }

        // After the target's last subgroup that is not moved; with none, where the first moved group is
        var parent = tree.GetName(newParent);
        var last = tree.GetChildren(parent).LastOrDefault(child => !roots.Contains(child, RepoGroupName.Comparer));
        return PlaceGroups(plan, roots, parent, last, insertBefore: false);
    }

    /// <summary>
    ///     Creates a new group in the place of a group and moves the group into it, from the group header's
    ///     menu - the way to wrap a group in a group of its own without dragging.
    /// </summary>
    /// <remarks>
    ///     The new group is created inside the group's parent (at the top level for a top-level group) and
    ///     at the group's displayed position among its siblings; the group, with its repos and subgroups,
    ///     becomes the only subgroup of the new group. The hierarchy and the order are stored in one save.
    ///     Collapsed states are not touched, so a collapsed group stays collapsed. Group names are unique
    ///     across the whole tree, so a name that any group already has (also Favorites and Ungrouped, and
    ///     whatever the letter case) is refused. Nothing changes (and nothing is saved) when the filter has
    ///     text, the group does not exist or the name cannot be used.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored. It must exist.</param>
    /// <param name="newGroupName">The new group's name. It must be valid (see
    ///     <see cref="RepoGroupName.Validate"/>) and must not be any existing group's name.</param>
    /// <returns><see langword="true"/> when the new group was created and the group moved into it;
    ///     <see langword="false"/> otherwise, in which case nothing changed.</returns>
    public bool MoveGroupIntoNewGroup(string groupName, string newGroupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return MoveGroupIntoNewGroup([groupName], newGroupName);
    }

    /// <summary>
    ///     Creates a new group in the place of the first of several groups and moves all of them into it, from
    ///     a group header's menu - the way to put groups together in a group of their own without dragging.
    /// </summary>
    /// <remarks>
    ///     The new group is created inside the first group's parent (at the top level for a top-level group)
    ///     and at the first group's displayed position among its siblings, the first being the first in the
    ///     order the list shows the groups; the groups, with their repos and subgroups, become its subgroups in
    ///     that order. A group that is inside another of the groups is not moved separately. The hierarchy and
    ///     the order are stored in one save. Collapsed states are not touched, so a collapsed group stays
    ///     collapsed. Group names are unique across the whole tree, so a name that any group already has (also
    ///     Favorites and Ungrouped, and whatever the letter case) is refused. Nothing changes (and nothing is
    ///     saved) when the filter has text, no name is a group or the name cannot be used.
    /// </remarks>
    /// <param name="groupNames">The groups' names; letter case is ignored. At least one must exist.</param>
    /// <param name="newGroupName">The new group's name. It must be valid (see
    ///     <see cref="RepoGroupName.Validate"/>) and must not be any existing group's name.</param>
    /// <returns><see langword="true"/> when the new group was created and the groups moved into it;
    ///     <see langword="false"/> otherwise, in which case nothing changed.</returns>
    public bool MoveGroupIntoNewGroup(IReadOnlyList<string> groupNames, string newGroupName)
    {
        ArgumentNullException.ThrowIfNull(groupNames);

        if (!IsReorderEnabled)
        {
            return false;
        }

        var plan = BuildGroupPlan();
        var tree = plan.Tree;
        var roots = NormalizeGroups(tree, groupNames);
        var created = RepoGroupName.Normalize(newGroupName);
        if (roots.Count == 0 ||
            created is null ||
            RepoGroupName.Validate(created) != RepoGroupNameProblem.None ||
            tree.Contains(created))
        {
            return false;
        }

        // The new group takes the first group's parent (empty for the top level), and the groups go inside it;
        // the parent needs no registering, as it already holds the first group and so is in the hierarchy
        var parents = tree.GetStoredParents();
        parents[created] = tree.GetParent(roots[0]) ?? string.Empty;
        foreach (var root in roots)
        {
            parents[root] = created;
        }

        // The whole order is stored, with the new group and the groups (in display order) where the first
        // group was, so the new group takes the first group's displayed place among its siblings
        var order = new List<string>();
        foreach (var group in RepoGroupHierarchy.ArrangeGroups(tree.Groups, _settings.GroupOrder))
        {
            if (RepoGroupName.Comparer.Equals(group, roots[0]))
            {
                order.Add(created);
                order.AddRange(roots);
            }
            else if (!roots.Contains(group, RepoGroupName.Comparer))
            {
                order.Add(group);
            }
        }

        CommitSettingsChange(settings =>
        {
            settings.GroupParents = parents;
            settings.GroupOrder = [.. order];
        });

        // The groups now inherit the new group's default launch profile (none yet, so the next one up)
        RaiseCardsLaunchProfileChanged();
        UpdateDisplayedRepoCards();
        return true;
    }

    /// <summary>
    ///     The explanation shown (as the tooltip of the disabled "Sort by name" item of a group header's
    ///     menu) while the filter has text and so only some of the repos of a group are shown.
    /// </summary>
    public const string GroupSortDisabledWhileFilteringMessage =
        "Clear the filter to sort a group: while the filter has text only some of its repos are shown, so " +
        "their order cannot be changed.";

    /// <summary>
    ///     The explanation given when a name that is no group (an empty name included) is asked to be sorted.
    /// </summary>
    public const string GroupSortNoSuchGroupMessage = "That group does not exist.";

    /// <summary>
    ///     Gets the repos listed directly under a group - those whose group it is that are not
    ///     favorites (a favorite is listed under Favorites) - in the stored order. The repos of its
    ///     subgroups are not included.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The repos' cards, in the order they are stored in; empty for a name that is no group
    ///     (the repos of no group are not a group's repos).</returns>
    private List<RepoCardViewModel> GetDirectCards(string groupName) =>
        GroupNames.Contains(groupName, RepoGroupName.Comparer)
            ? [.. RepoCards.Where(card => !card.IsFavorite && RepoGroupName.Comparer.Equals(card.GroupName ?? string.Empty, groupName))]
            : [];

    /// <summary>
    ///     Gets why a group's repos cannot be sorted by name now, for the repos listed directly under it.
    /// </summary>
    /// <param name="directCards">The group's own listed repos, in the stored order (see
    ///     <see cref="GetDirectCards"/>).</param>
    /// <returns>The reason, or <see langword="null"/> when sorting would change the order.</returns>
    private string? GetGroupSortReason(IReadOnlyList<RepoCardViewModel> directCards)
    {
        if (!IsReorderEnabled)
        {
            return GroupSortDisabledWhileFilteringMessage;
        }

        if (directCards.Count < 2)
        {
            return "This group has fewer than two repos of its own, so there is nothing to sort.";
        }

        return SortByName(directCards).SequenceEqual(directCards, ReferenceEqualityComparer.Instance)
            ? "This group's repos are already sorted by name."
            : null;
    }

    /// <summary>
    ///     Sorts cards by repo name, ignoring letter case and following the rules of the current
    ///     culture; cards with the same name keep their order.
    /// </summary>
    /// <param name="cards">The cards.</param>
    /// <returns>The cards, sorted.</returns>
    private static List<RepoCardViewModel> SortByName(IEnumerable<RepoCardViewModel> cards) =>
        [.. cards.OrderBy(card => card.RepoName, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>
    ///     Gets why a group's repos cannot be sorted by name now.
    /// </summary>
    /// <remarks>
    ///     The wording is what the header's menu shows as the tooltip of the disabled "Sort by name"
    ///     item. Only the repos listed directly under the group count (not those of its subgroups, and not
    ///     favorites, which are listed under Favorites).
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns>The reason, or <see langword="null"/> when sorting is allowed: the filter has no text, the
    ///     group has at least two repos of its own and they are not in name order already.</returns>
    public string? GetGroupSortDisabledReason(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        if (RepoGroupName.IsReserved(groupName))
        {
            return "Favorites and Ungrouped cannot be sorted.";
        }

        if (!GroupNames.Contains(groupName, RepoGroupName.Comparer))
        {
            return GroupSortNoSuchGroupMessage;
        }

        return GetGroupSortReason(GetDirectCards(groupName));
    }

    /// <summary>
    ///     Gets whether a group's repos can be sorted by name now.
    /// </summary>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns><see langword="true"/> when <see cref="GetGroupSortDisabledReason"/> has no reason.</returns>
    public bool CanSortGroup(string groupName) => GetGroupSortDisabledReason(groupName) is null;

    /// <summary>
    ///     Sorts the repos listed directly under a group alphabetically by name and saves the new order.
    /// </summary>
    /// <remarks>
    ///     The names are compared ignoring letter case, with the rules of the current culture; repos with
    ///     the same name keep their order. The sorted repos take the places the group's repos had in the
    ///     stored list, so the order of every other section, of the group's subgroups and of its
    ///     favorites is untouched. The order counts as chosen by the user. It is a one-time action, not a
    ///     setting: repos added or dragged into the group afterwards stay where they are put. Nothing
    ///     changes (and nothing is saved) when sorting is not allowed.
    /// </remarks>
    /// <param name="groupName">The group's name; letter case is ignored.</param>
    /// <returns><see langword="true"/> when the repos were sorted; <see langword="false"/> when sorting is
    ///     not allowed (see <see cref="GetGroupSortDisabledReason"/>); nothing changed then.</returns>
    public bool SortGroupByName(string groupName)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var direct = GetDirectCards(groupName);
        if (RepoGroupName.IsReserved(groupName) ||
            !GroupNames.Contains(groupName, RepoGroupName.Comparer) ||
            GetGroupSortReason(direct) is not null)
        {
            return false;
        }

        // The sorted cards go into the slots the group's cards had
        var sorted = SortByName(direct);
        var ordered = new List<RepoCardViewModel>(RepoCards);
        var next = 0;
        var directSet = new HashSet<RepoCardViewModel>(direct, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < ordered.Count; i++)
        {
            if (directSet.Contains(ordered[i]))
            {
                ordered[i] = sorted[next++];
            }
        }

        var paths = ordered.Select(card => card.RepoPath).ToList();
        CommitSettingsChange(settings =>
        {
            ApplyRepoOrder(settings.RecentRepos, paths);
            settings.HasUserRepoOrder = true;
        });

        SyncCollection(RepoCards, ordered);
        UpdateDisplayedRepoCards();
        return true;
    }

    /// <summary>
    ///     Gets whether a dragged group header may be dropped on another group's header.
    /// </summary>
    /// <remarks>
    ///     Pure: nothing is changed. Refused while the filter has text, for a group (dragged or
    ///     target) that has no section of its own, for Favorites and Ungrouped, for a drop on the
    ///     dragged group's own header, and for a drop that would put the group inside itself or one of
    ///     its own subgroups (next to or inside any of them).
    /// </remarks>
    /// <param name="groupName">The dragged group's name; letter case is ignored.</param>
    /// <param name="target">The place.</param>
    /// <returns><see langword="true"/> when <see cref="DropGroup"/> would accept the drop.</returns>
    public bool CanDropGroup(string groupName, GroupDropTarget target)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return CanDropGroups([groupName], target);
    }

    /// <summary>
    ///     Gets whether several dragged group headers may be dropped on another group's header.
    /// </summary>
    /// <remarks>
    ///     Pure: nothing is changed. The rules of <see cref="CanDropGroup"/> hold for every one of the groups
    ///     (those that are not inside another of them): the drop is refused when the target is one of them or
    ///     inside one of them, or when any of them has no section of its own.
    /// </remarks>
    /// <param name="groupNames">The dragged groups' names; letter case is ignored.</param>
    /// <param name="target">The place.</param>
    /// <returns><see langword="true"/> when <see cref="DropGroups"/> would accept the drop.</returns>
    public bool CanDropGroups(IReadOnlyList<string> groupNames, GroupDropTarget target)
    {
        ArgumentNullException.ThrowIfNull(groupNames);
        ArgumentNullException.ThrowIfNull(target);

        if (!IsReorderEnabled)
        {
            return false;
        }

        var plan = BuildGroupPlan();
        var roots = NormalizeGroups(plan.Tree, groupNames);
        var dropParent = GetDropParent(plan, target);
        return roots.Count > 0 &&
               plan.WithSection.Contains(target.GroupName) &&
               roots.All(root => !RepoGroupName.Comparer.Equals(root, target.GroupName) &&
                                 plan.WithSection.Contains(root) &&
                                 plan.Tree.CanMove(root, dropParent));
    }

    /// <summary>
    ///     Gets the group a dragged group would be inside after a drop.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="target">The place.</param>
    /// <returns>The target itself when the drop is inside it, otherwise the group the target is inside
    ///     (<see langword="null"/> for the top level).</returns>
    private static string? GetDropParent(GroupPlan plan, GroupDropTarget target) =>
        target.Inside ? plan.Tree.GetName(target.GroupName) : plan.Tree.GetParent(target.GroupName);

    /// <summary>
    ///     Drops a dragged group header before or after another group's header (as that group's sibling,
    ///     so it may leave the group it was in), or inside it, and saves the new tree and order.
    /// </summary>
    /// <remarks>
    ///     Stores the whole order of the groups as shown (see <see cref="MoveGroup"/>) and, when the group
    ///     changes its parent, the hierarchy, in one save. Dropped inside a group the dragged group
    ///     becomes its last subgroup. A collapsed group stays collapsed. A drop that leaves everything
    ///     as it was saves nothing.
    /// </remarks>
    /// <param name="groupName">The dragged group's name; letter case is ignored.</param>
    /// <param name="target">The place; see <see cref="CanDropGroup"/> for what is refused.</param>
    /// <returns><see langword="true"/> when the group is now at the place; <see langword="false"/> when
    ///     the drop was refused.</returns>
    public bool DropGroup(string groupName, GroupDropTarget target)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        return DropGroups([groupName], target);
    }

    /// <summary>
    ///     Drops several dragged group headers before or after another group's header (as that group's
    ///     siblings), or inside it, and saves the new tree and order in one save.
    /// </summary>
    /// <remarks>
    ///     The groups end up next to each other, in the order the list shows them, with their repos and
    ///     subgroups; a group that is inside another of the groups moves with it. Dropped inside a group they
    ///     become its last subgroups. See <see cref="DropGroup"/> for the rest.
    /// </remarks>
    /// <param name="groupNames">The dragged groups' names; letter case is ignored.</param>
    /// <param name="target">The place; see <see cref="CanDropGroups"/> for what is refused.</param>
    /// <returns><see langword="true"/> when the groups are now at the place; <see langword="false"/> when
    ///     the drop was refused.</returns>
    public bool DropGroups(IReadOnlyList<string> groupNames, GroupDropTarget target)
    {
        if (!CanDropGroups(groupNames, target))
        {
            return false;
        }

        var plan = BuildGroupPlan();
        var roots = NormalizeGroups(plan.Tree, groupNames);
        var anchorGroup = plan.Tree.GetName(target.GroupName)!;
        var newParent = GetDropParent(plan, target);
        if (!target.Inside)
        {
            return PlaceGroups(plan, roots, newParent, anchorGroup, target.InsertBefore);
        }

        // Inside: after the target's last other subgroup; with none, the order needs no change
        var last = plan.Tree.GetChildren(anchorGroup)
            .LastOrDefault(child => !roots.Contains(child, RepoGroupName.Comparer));
        return PlaceGroups(plan, roots, newParent, last, insertBefore: false);
    }

    /// <summary>
    ///     Puts groups inside a parent group (or at the top level) and before or after another group in
    ///     the order of all groups, saves the hierarchy and the order together and updates the list.
    /// </summary>
    /// <param name="plan">The plan the placement is decided on.</param>
    /// <param name="roots">The groups to place, as spelled, in the order the list shows them (none is inside
    ///     another).</param>
    /// <param name="newParent">The group they end up inside, or <see langword="null"/> for the top
    ///     level; the placement must be allowed (<see cref="RepoGroupHierarchy.CanMove"/>) for every group.</param>
    /// <param name="anchor">The group to place them next to, as spelled (not one of them), or
    ///     <see langword="null"/> to keep them together where the first of them is in the order.</param>
    /// <param name="insertBefore"><see langword="true"/> to place them before <paramref name="anchor"/>,
    ///     <see langword="false"/> after it.</param>
    /// <returns><see langword="true"/>: the groups are at the place (including when they already were, in
    ///     which case nothing is saved).</returns>
    private bool PlaceGroups(
        GroupPlan plan, IReadOnlyList<string> roots, string? newParent, string? anchor, bool insertBefore)
    {
        // Every group (also those whose repos are all favorites) keeps a place, so the order stays
        // complete
        var current = RepoGroupHierarchy.ArrangeGroups(plan.Tree.Groups, _settings.GroupOrder);
        var order = current.Where(group => !roots.Contains(group, RepoGroupName.Comparer)).ToList();
        var index = GetGroupInsertIndex(current, order, roots, anchor, insertBefore);
        order.InsertRange(index, roots);

        var parents = CollectPlacedParents(plan, roots, newParent);
        var stored = plan.Tree.GetStoredParents();
        var parentsChanged = parents.Count != stored.Count ||
                             parents.Any(pair => !stored.TryGetValue(pair.Key, out var was) || was != pair.Value);
        var orderChanged = !order.SequenceEqual(current, RepoGroupName.Comparer);
        if (!parentsChanged && !orderChanged)
        {
            return true;
        }

        CommitSettingsChange(settings =>
        {
            if (parentsChanged)
            {
                settings.GroupParents = parents;
            }

            if (orderChanged)
            {
                settings.GroupOrder = [.. order];
            }
        });
        if (parentsChanged)
        {
            // A group under another group inherits that group's default launch profile
            RaiseCardsLaunchProfileChanged();
        }

        UpdateDisplayedRepoCards();
        return true;
    }

    /// <summary>
    ///     Finds the position at which the placed groups are inserted into the order of the other groups.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="PlaceGroups"/>. With no anchor the groups keep together where the first
    ///     of them is in the current order (counted among the groups that stay); with an anchor they go
    ///     before or after it. Pure and thread-safe.
    /// </remarks>
    /// <param name="current">All the groups in their current order.</param>
    /// <param name="order">The groups that stay, in their current order (the placed groups removed).</param>
    /// <param name="roots">The groups to place, in the order the list shows them.</param>
    /// <param name="anchor">The group to place them next to, or <see langword="null"/>.</param>
    /// <param name="insertBefore"><see langword="true"/> to place them before the anchor.</param>
    /// <returns>The index in <paramref name="order"/> at which to insert <paramref name="roots"/>.</returns>
    private static int GetGroupInsertIndex(
        List<string> current, List<string> order, IReadOnlyList<string> roots, string? anchor, bool insertBefore)
    {
        if (anchor is null)
        {
            return current.TakeWhile(group => !RepoGroupName.Comparer.Equals(group, roots[0]))
                .Count(group => !roots.Contains(group, RepoGroupName.Comparer));
        }

        return order.FindIndex(group => RepoGroupName.Comparer.Equals(group, anchor)) + (insertBefore ? 0 : 1);
    }

    /// <summary>
    ///     Computes the parents of all the groups after the given groups are put inside a parent.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="PlaceGroups"/>. The result holds each placed group's own entry and the
    ///     ancestors of the new parent, which every placement registers alike (<c>PutInside</c> returns the
    ///     whole stored hierarchy, so only the entry of the group it moves is taken over from each call).
    ///     Does not change the plan's tree.
    /// </remarks>
    /// <param name="plan">The plan the placement is decided on.</param>
    /// <param name="roots">The groups to place, as spelled.</param>
    /// <param name="newParent">The group they end up inside, or <see langword="null"/> for the top level.</param>
    /// <returns>The group-to-parent map to store.</returns>
    private static Dictionary<string, string> CollectPlacedParents(
        GroupPlan plan, IReadOnlyList<string> roots, string? newParent)
    {
        var parents = plan.Tree.GetStoredParents();
        foreach (var root in roots)
        {
            var placed = plan.Tree.PutInside(root, newParent);
            if (placed.TryGetValue(root, out var rootParent))
            {
                parents[root] = rootParent;
            }

            foreach (var (name, parent) in placed)
            {
                parents.TryAdd(name, parent);
            }
        }

        return parents;
    }

    /// <summary>
    ///     Gets whether a repo's entry is in the named group (letter case ignored; whatever the entry
    ///     holds is read through <see cref="RepoGroupName.Sanitize"/>).
    /// </summary>
    /// <param name="repo">The repo's entry.</param>
    /// <param name="groupName">The group's name.</param>
    /// <returns><see langword="true"/> when the repo is in that group.</returns>
    private static bool IsInGroup(RecentRepo repo, string groupName) =>
        RepoGroupName.Comparer.Equals(RepoGroupName.Sanitize(repo.GroupName) ?? string.Empty, groupName);

    /// <summary>
    ///     Raised when the user asks to rename a group (its name is the argument); the window shows
    ///     the name prompt and calls <see cref="RenameGroup"/>.
    /// </summary>
    public event EventHandler<string>? GroupRenameRequested;

    /// <summary>
    ///     Raised when the user asks to remove a group (its name is the argument); the window
    ///     confirms and calls <see cref="RemoveGroup"/>.
    /// </summary>
    public event EventHandler<string>? GroupRemoveRequested;

    /// <summary>
    ///     Raised when the user asks to delete a group together with everything in it (its name is the
    ///     argument); the window confirms, saying how many repos and groups go, and calls
    ///     <see cref="RemoveGroupWithContents"/>.
    /// </summary>
    public event EventHandler<string>? GroupRemoveWithContentsRequested;

    /// <summary>
    ///     Raised when the user asks to add a repository to a group from its header's menu (the
    ///     group's name is the argument); the window shows the folder picker (several folders may be
    ///     chosen) and calls <see cref="EnqueueAddReposAsync"/> with the group.
    /// </summary>
    public event EventHandler<string>? GroupAddRepoRequested;

    /// <summary>
    ///     Raised when the user asks to create a group inside a group from its header's menu (the
    ///     parent group's name is the argument); the window shows the name prompt and calls
    ///     <see cref="CreateSubgroup"/>.
    /// </summary>
    public event EventHandler<string>? GroupNewSubgroupRequested;

    /// <summary>
    ///     Gets the section a card is listed in: Favorites for a favorite, otherwise its group, otherwise
    ///     Ungrouped.
    /// </summary>
    /// <remarks>
    ///     The same rule that <see cref="DisplayedItems"/> uses to build the sections. When no repo is in
    ///     a group the list has no headers, and this still yields two implicit tiers (Favorites, then
    ///     everything else as Ungrouped) that the favorites-first flat list is made of.
    /// </remarks>
    /// <param name="card">The card.</param>
    /// <returns>The section's kind and display name.</returns>
    internal static (RepoGroupKind Kind, string Name) GetSectionOf(RepoCardViewModel card)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (card.IsFavorite)
        {
            return (RepoGroupKind.Favorites, RepoGroupName.FavoritesName);
        }

        return card.GroupName is { } group
            ? (RepoGroupKind.Group, group)
            : (RepoGroupKind.Ungrouped, RepoGroupName.UngroupedName);
    }

    /// <summary>
    ///     Gets whether a card is listed in the given section.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="kind">The section's kind.</param>
    /// <param name="name">The section's display name (compared ignoring letter case).</param>
    /// <returns><see langword="true"/> when the card is in that section.</returns>
    private static bool IsInSection(RepoCardViewModel card, RepoGroupKind kind, string name)
    {
        var section = GetSectionOf(card);
        return section.Kind == kind && RepoGroupName.Comparer.Equals(section.Name, name);
    }

    /// <summary>
    ///     Gets why a card cannot be moved the given way now.
    /// </summary>
    /// <remarks>
    ///     The wording is what the menu shows as the tooltip of the disabled item, so the filter
    ///     explanation is the same everywhere (see <see cref="ReorderDisabledWhileFilteringMessage"/>).
    /// </remarks>
    /// <param name="card">The card.</param>
    /// <param name="move">The move.</param>
    /// <returns>The reason, or <see langword="null"/> when the move is allowed: the filter has no text,
    ///     the card is in the list, and it is not already at the place the move leads to.</returns>
    public string? GetMoveDisabledReason(RepoCardViewModel card, RepoMove move)
    {
        ArgumentNullException.ThrowIfNull(card);

        if (!IsReorderEnabled)
        {
            return ReorderDisabledWhileFilteringMessage;
        }

        if (!RepoCards.Contains(card))
        {
            return "This repo is no longer in the list.";
        }

        var members = GetSectionMembers(card);
        var index = members.IndexOf(card);
        var atTop = index == 0;
        var atBottom = index == members.Count - 1;
        return move switch
        {
            RepoMove.Top or RepoMove.Up when atTop => "This repo is already the first one in its section.",
            RepoMove.Down or RepoMove.Bottom when atBottom => "This repo is already the last one in its section.",
            _ => null
        };
    }

    /// <summary>
    ///     Gets why a card's whole Reorder submenu is unavailable now.
    /// </summary>
    /// <remarks>
    ///     The submenu is unavailable while the filter has text (with the same explanation as the
    ///     individual Move items), when the card is not in the list, and when none of the four moves
    ///     applies, which is the case for the only repo of its section.
    /// </remarks>
    /// <param name="card">The card.</param>
    /// <returns>The reason, or <see langword="null"/> when at least one move applies.</returns>
    public string? GetReorderDisabledReason(RepoCardViewModel card)
    {
        ArgumentNullException.ThrowIfNull(card);

        var reasons = new[] { RepoMove.Top, RepoMove.Up, RepoMove.Down, RepoMove.Bottom }
            .Select(move => GetMoveDisabledReason(card, move))
            .ToList();
        if (reasons.Contains(null))
        {
            return null;
        }

        // The filter and "not in the list" reasons are the same for every move; otherwise no move
        // leads anywhere because the card is the only one of its section
        return reasons[0] is ReorderDisabledWhileFilteringMessage or "This repo is no longer in the list."
            ? reasons[0]
            : "This repo is the only one in its section.";
    }

    /// <summary>
    ///     Gets whether a card can be moved the given way now.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="move">The move.</param>
    /// <returns><see langword="true"/> when <see cref="GetMoveDisabledReason"/> has no reason.</returns>
    public bool CanMoveCard(RepoCardViewModel card, RepoMove move) => GetMoveDisabledReason(card, move) is null;

    /// <summary>
    ///     Moves a card to the top, one up, one down or to the bottom of its section, and saves the
    ///     new order.
    /// </summary>
    /// <remarks>
    ///     The section is the one the card is listed in (see <see cref="GetSectionOf(RepoCardViewModel)"/>); other
    ///     sections' cards, which may be interleaved with it in the stored list, keep their relative
    ///     order. Nothing changes (and nothing is saved) when the move is not allowed.
    /// </remarks>
    /// <param name="card">The card to move.</param>
    /// <param name="move">The move.</param>
    /// <returns><see langword="true"/> when the card was moved; <see langword="false"/> when the move
    ///     is not allowed (see <see cref="GetMoveDisabledReason"/>); nothing changed then.</returns>
    public bool MoveCard(RepoCardViewModel card, RepoMove move)
    {
        if (!CanMoveCard(card, move))
        {
            return false;
        }

        var members = GetSectionMembers(card);
        var index = members.IndexOf(card);
        return move switch
        {
            RepoMove.Top => PlaceCard(card, members[0], insertBefore: true),
            RepoMove.Up => PlaceCard(card, members[index - 1], insertBefore: true),
            RepoMove.Down => PlaceCard(card, members[index + 1], insertBefore: false),
            _ => PlaceCard(card, members[^1], insertBefore: false)
        };
    }

    /// <summary>
    ///     Gets whether a dragged card may be dropped at a place.
    /// </summary>
    /// <remarks>
    ///     Pure: nothing is changed. Refused while the filter has text, for a card that is not in the
    ///     list, for an anchor that is not (or no longer) in the target section, for a header of a
    ///     group that no longer exists, and in the flat list (no groups) for a place in the other
    ///     tier - without headers a drop there could not explain the favorite change it would imply,
    ///     so the flat list only reorders. Dropping a card on itself is allowed and changes nothing.
    /// </remarks>
    /// <param name="card">The dragged card.</param>
    /// <param name="target">The place.</param>
    /// <returns><see langword="true"/> when <see cref="DropCard"/> would accept the drop.</returns>
    public bool CanDrop(RepoCardViewModel card, RepoDropTarget target)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(target);

        if (!IsReorderEnabled || !RepoCards.Contains(card))
        {
            return false;
        }

        if (target.Anchor is { } anchor &&
            (!RepoCards.Contains(anchor) || !IsInSection(anchor, target.Kind, target.Name)))
        {
            // A stale target: the anchor was removed or has moved to another section
            return false;
        }

        if (target.Anchor is null && target.Kind == RepoGroupKind.Group &&
            !GroupNames.Contains(target.Name, RepoGroupName.Comparer))
        {
            return false;
        }

        // The flat list has no headers to explain a favorite or group change, so it only reorders
        return HasGroups || IsInSection(card, target.Kind, target.Name);
    }

    /// <summary>
    ///     Drops a dragged card at a place: moves it into the target section when it is in another one,
    ///     then puts it at the drop position, and saves.
    /// </summary>
    /// <remarks>
    ///     Changing the section goes through the same paths as the menu and the star:
    ///     <see cref="RepoCardViewModel.MoveToGroup"/> for a group (or none, for Ungrouped) and
    ///     <see cref="RepoCardViewModel.IsFavorite"/> for Favorites; dropping into Favorites marks the
    ///     repo as a favorite and keeps its group, and leaving Favorites un-favorites it (and sets the
    ///     group the target section implies). The position is then set as a second change; both are
    ///     applied at once and saved in the background (the writer folds them into one write). A
    ///     collapsed target section stays collapsed (its header count shows the change). A drop on a
    ///     header (no anchor) puts the card at the end of that section.
    /// </remarks>
    /// <param name="card">The dragged card.</param>
    /// <param name="target">The place; see <see cref="CanDrop"/> for what is refused.</param>
    /// <returns><see langword="true"/> when the card is now at the place; <see langword="false"/> when
    ///     the drop was refused.</returns>
    public bool DropCard(RepoCardViewModel card, RepoDropTarget target)
    {
        if (!CanDrop(card, target))
        {
            return false;
        }

        if (!IsInSection(card, target.Kind, target.Name))
        {
            switch (target.Kind)
            {
                case RepoGroupKind.Favorites:
                    card.IsFavorite = true;
                    break;

                case RepoGroupKind.Group:
                    card.IsFavorite = false;
                    card.MoveToGroup(target.Name);
                    break;

                default:
                    card.IsFavorite = false;
                    card.MoveToGroup(null);
                    break;
            }

            // A change the card refused leaves it where it was: stop
            if (!IsInSection(card, target.Kind, target.Name))
            {
                return false;
            }
        }

        return PlaceCard(card, target.Anchor, target.InsertBefore);
    }

    /// <summary>
    ///     Gets whether several dragged cards may be dropped at a place.
    /// </summary>
    /// <remarks>
    ///     Pure: nothing is changed. Every card must be allowed at the place by the rules for a single card
    ///     (see <see cref="CanDrop"/>), so the drop is refused as a whole if one card could not go there, and
    ///     a drop next to a card that is itself one of the dragged cards is refused.
    /// </remarks>
    /// <param name="cards">The dragged cards.</param>
    /// <param name="target">The place.</param>
    /// <returns><see langword="true"/> when <see cref="DropCards"/> would accept the drop.</returns>
    public bool CanDropCards(IReadOnlyList<RepoCardViewModel> cards, RepoDropTarget target)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(target);

        var dragged = OrderCards(cards);
        return dragged.Count > 0 &&
               !(target.Anchor is { } anchor && dragged.Contains(anchor)) &&
               dragged.All(card => CanDrop(card, target));
    }

    /// <summary>
    ///     Drops several dragged cards at a place in one change: each moves into the target section when it
    ///     is in another one, and they are put together at the drop position, in the order the list shows
    ///     them, and everything is saved once.
    /// </summary>
    /// <remarks>
    ///     Each card changes section as a single dropped card does (see <see cref="DropCard"/>): dropping
    ///     into Favorites marks the repos as favorites and keeps their groups, dropping into a group or into
    ///     Ungrouped un-favorites them and sets that group or none. The first card (in the order of the list)
    ///     lands at the drop position - before or after the anchor card, or at the end of the section for a
    ///     drop on a header - and the others follow it in order. The same card twice counts once; the drop is
    ///     refused as a whole (see <see cref="CanDropCards"/>) when any of the cards is not in the list or
    ///     could not go there. The selection is kept (the cards that are still shown stay selected).
    /// </remarks>
    /// <param name="cards">The dragged cards.</param>
    /// <param name="target">The place; see <see cref="CanDropCards"/> for what is refused.</param>
    /// <returns><see langword="true"/> when the cards are now at the place; <see langword="false"/> when
    ///     the drop was refused, which changes nothing.</returns>
    public bool DropCards(IReadOnlyList<RepoCardViewModel> cards, RepoDropTarget target)
    {
        if (!CanDropCards(cards, target))
        {
            return false;
        }

        var moved = OrderCards(cards);
        var movedSet = new HashSet<RepoCardViewModel>(moved, ReferenceEqualityComparer.Instance);
        var changing = moved.Where(card => !IsInSection(card, target.Kind, target.Name)).ToList();
        var group = target.Kind == RepoGroupKind.Group
            ? RepoGroupName.Canonicalize(target.Name, GroupNames)
            : null;

        // The cards that stay, and where the moved ones go among them
        var rest = RepoCards.Where(card => !movedSet.Contains(card)).ToList();
        var index = GetCardInsertIndex(rest, target);

        var ordered = new List<RepoCardViewModel>(rest);
        ordered.InsertRange(index, moved);
        var orderChanged = !ordered.SequenceEqual(RepoCards, ReferenceEqualityComparer.Instance);
        if (changing.Count == 0 && !orderChanged)
        {
            return true;
        }

        var paths = ordered.Select(card => card.RepoPath).ToList();
        var changingPaths = new HashSet<string>(changing.Select(card => card.RepoPath), StringComparer.OrdinalIgnoreCase);
        CommitSettingsChange(settings =>
        {
            MoveReposToSection(settings, changingPaths, target.Kind, group);

            if (orderChanged)
            {
                ApplyRepoOrder(settings.RecentRepos, paths);
                settings.HasUserRepoOrder = true;
            }
        });

        foreach (var card in changing)
        {
            card.RaiseOrganizationChanged();
        }

        SyncCollection(RepoCards, ordered);
        UpdateDisplayedRepoCards();
        return true;
    }

    /// <summary>
    ///     Finds where cards dropped at a place are inserted among the cards that stay.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="DropCards"/>. Next to an anchor card the cards go before or after it;
    ///     for a drop on a header they go at the end of the section (the end of the list when the section
    ///     has no card among the others). Pure and thread-safe.
    /// </remarks>
    /// <param name="rest">The cards that stay, in their current order.</param>
    /// <param name="target">The place.</param>
    /// <returns>The index in <paramref name="rest"/> at which to insert the dropped cards.</returns>
    private static int GetCardInsertIndex(List<RepoCardViewModel> rest, RepoDropTarget target)
    {
        if (target.Anchor is { } anchor)
        {
            return rest.IndexOf(anchor) + (target.InsertBefore ? 0 : 1);
        }

        var index = rest.FindLastIndex(other => IsInSection(other, target.Kind, target.Name)) + 1;
        return index == 0 ? rest.Count : index;
    }

    /// <summary>
    ///     Puts the stored entries of the given repos into a section: Favorites marks them as favorites and
    ///     keeps their groups, any other section un-favorites them and sets the group.
    /// </summary>
    /// <remarks>
    ///     Extracted from <see cref="DropCards"/>; runs inside the settings change so the entries are
    ///     changed under the settings gate. Paths are matched ignoring letter case.
    /// </remarks>
    /// <param name="settings">The settings being changed.</param>
    /// <param name="paths">The paths of the repos that change section.</param>
    /// <param name="kind">The kind of the target section.</param>
    /// <param name="group">The group they join, or <see langword="null"/> for none (unused for Favorites).</param>
    private static void MoveReposToSection(
        AppSettings settings, HashSet<string> paths, RepoGroupKind kind, string? group)
    {
        foreach (var repo in settings.RecentRepos.Where(repo => paths.Contains(repo.Path)))
        {
            repo.IsFavorite = kind == RepoGroupKind.Favorites;
            if (kind != RepoGroupKind.Favorites)
            {
                repo.GroupName = group;
            }
        }
    }

    /// <summary>
    ///     Moves several repos into a group, or out of every group, in one change - the menu's way of doing
    ///     what a drop of the selection on a group header does, for people who cannot or do not want to drag.
    /// </summary>
    /// <remarks>
    ///     Exactly what <see cref="RepoCardViewModel.MoveToGroup"/> does for one repo, for each card: only the
    ///     group changes (a favorite stays a favorite, and every stored position is untouched), a name that
    ///     matches an existing group ignoring letter case joins that group under its own spelling, and a
    ///     built-in section's name or a name that is too long is refused. All changes are applied at once and
    ///     saved once. The cards that are still shown stay selected. Cards that are not in the list are
    ///     ignored; the same card twice counts once.
    /// </remarks>
    /// <param name="cards">The cards to move.</param>
    /// <param name="groupName">The group's name, or <see langword="null"/> (or blank) to take the repos out
    ///     of their groups.</param>
    /// <returns><see langword="true"/> when every card is now in the requested place (including when they
    ///     already were); <see langword="false"/> when the name is not a valid group name or none of the
    ///     cards is in the list, in which case nothing changed.</returns>
    public bool MoveCardsToGroup(IReadOnlyList<RepoCardViewModel> cards, string? groupName)
    {
        ArgumentNullException.ThrowIfNull(cards);

        var requested = RepoGroupName.Normalize(groupName);
        if (requested is not null && RepoGroupName.Validate(requested) != RepoGroupNameProblem.None)
        {
            return false;
        }

        var moved = OrderCards(cards).Where(RepoCards.Contains).ToList();
        if (moved.Count == 0)
        {
            return false;
        }

        var target = requested is null ? null : RepoGroupName.Canonicalize(requested, GroupNames);
        var changing = moved.Where(card => !string.Equals(card.GroupName, target, StringComparison.Ordinal)).ToList();
        if (changing.Count == 0)
        {
            return true;
        }

        var changingPaths = new HashSet<string>(changing.Select(card => card.RepoPath), StringComparer.OrdinalIgnoreCase);
        CommitSettingsChange(settings =>
        {
            foreach (var repo in settings.RecentRepos.Where(repo => changingPaths.Contains(repo.Path)))
            {
                repo.GroupName = target;
            }
        });

        foreach (var card in changing)
        {
            card.RaiseOrganizationChanged();
        }

        UpdateDisplayedRepoCards();
        return true;
    }

    /// <summary>
    ///     Removes several repo cards from the recent-repos list, unconditionally, in one change, and
    ///     persists the updated settings.
    /// </summary>
    /// <remarks>
    ///     Like <see cref="RemoveRepo"/> this performs no confirmation - the window asks first, saying how
    ///     many repos go - and only AgentControl's list changes, nothing on disk. The change is applied at
    ///     once and saved in the background once; every removed card is retired (see
    ///     <see cref="RepoCardViewModel.Retire"/>) and leaves the selection.
    /// </remarks>
    /// <param name="cards">The cards to remove; cards that are not in the list, or the same card twice,
    ///     count once.</param>
    /// <returns>How many cards were removed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> is
    ///     <see langword="null"/>.</exception>
    public int RemoveRepos(IReadOnlyList<RepoCardViewModel> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);

        var doomed = OrderCards(cards).Where(RepoCards.Contains).ToList();
        if (doomed.Count == 0)
        {
            return 0;
        }

        var paths = new HashSet<string>(doomed.Select(card => card.RepoPath), StringComparer.OrdinalIgnoreCase);
        CommitSettingsChange(settings => settings.RecentRepos.RemoveAll(repo => paths.Contains(repo.Path)));
        foreach (var card in doomed)
        {
            RemoveCard(card);
        }

        UpdateDisplayedRepoCards();
        return doomed.Count;
    }

    /// <summary>
    ///     Gets the cards of the section a card is listed in, in the stored order.
    /// </summary>
    /// <param name="card">A card of the section.</param>
    /// <returns>The section's cards, including <paramref name="card"/> when it is in the list.</returns>
    private List<RepoCardViewModel> GetSectionMembers(RepoCardViewModel card)
    {
        var section = GetSectionOf(card);
        return [.. RepoCards.Where(other => IsInSection(other, section.Kind, section.Name))];
    }

    /// <summary>
    ///     Puts a card next to an anchor card or at the end of its section in the stored order, saves
    ///     that order and updates the list.
    /// </summary>
    /// <param name="card">The card to place.</param>
    /// <param name="anchor">The card to place it next to, or <see langword="null"/> for the end of the
    ///     card's current section (after the section's last other member, or the end of the list when
    ///     it has none).</param>
    /// <param name="insertBefore"><see langword="true"/> to place it before <paramref name="anchor"/>,
    ///     <see langword="false"/> after it.</param>
    /// <returns><see langword="true"/>: the card is at the place (including when it already was, in
    ///     which case nothing is saved).</returns>
    private bool PlaceCard(RepoCardViewModel card, RepoCardViewModel? anchor, bool insertBefore)
    {
        // Placing a card next to itself is the identity
        if (ReferenceEquals(anchor, card))
        {
            return true;
        }

        var ordered = RepoCards.Where(other => !ReferenceEquals(other, card)).ToList();
        int index;
        if (anchor is not null)
        {
            index = ordered.IndexOf(anchor) + (insertBefore ? 0 : 1);
        }
        else
        {
            var section = GetSectionOf(card);
            index = ordered.FindLastIndex(other => IsInSection(other, section.Kind, section.Name)) + 1;
            if (index == 0)
            {
                index = ordered.Count;
            }
        }

        ordered.Insert(index, card);
        if (ordered.SequenceEqual(RepoCards, ReferenceEqualityComparer.Instance))
        {
            return true;
        }

        var paths = ordered.Select(other => other.RepoPath).ToList();
        CommitSettingsChange(settings =>
        {
            ApplyRepoOrder(settings.RecentRepos, paths);
            settings.HasUserRepoOrder = true;
        });

        SyncCollection(RepoCards, ordered);
        UpdateDisplayedRepoCards();
        return true;
    }

    /// <summary>
    ///     Reorders a repo list in place to follow a list of paths.
    /// </summary>
    /// <remarks>
    ///     Paths are compared ignoring letter case. An entry whose path is not listed keeps its current
    ///     relative order after the listed ones (so nothing is ever dropped). The same list instance is
    ///     kept, because the settings share it by reference.
    /// </remarks>
    /// <param name="repos">The list to reorder.</param>
    /// <param name="orderedPaths">The wanted order of the repo paths.</param>
    private static void ApplyRepoOrder(List<RecentRepo> repos, IReadOnlyList<string> orderedPaths)
    {
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < orderedPaths.Count; i++)
        {
            rank.TryAdd(orderedPaths[i], i);
        }

        // OrderBy is stable: unlisted entries keep their relative order at the end
        var sorted = repos
            .OrderBy(repo => rank.TryGetValue(repo.Path, out var position) ? position : int.MaxValue)
            .ToList();
        repos.Clear();
        repos.AddRange(sorted);
    }

    /// <summary>
    ///     Subscribes to a card's <see cref="RepoCardViewModel.FavoriteChanged"/> and
    ///     <see cref="RepoCardViewModel.GroupChanged"/> events so
    ///     <see cref="DisplayedRepoCards"/> is kept current, and to its
    ///     <see cref="RepoCardViewModel.UpgradeCheckOwed"/> event so a card a background upgrade check
    ///     skipped is checked once its action ends, and to its <see cref="INotifyPropertyChanged.PropertyChanged"/>
    ///     event so the section headers' status summaries follow the card's state (see
    ///     <see cref="OnCardPropertyChanged"/>; <see cref="RemoveCard"/> unsubscribes). The change itself has already been applied
    ///     by then (and scheduled to be saved): the card applies it through
    ///     <see cref="CommitRepoChange"/> and raises its event only when that accepted it. Deliberately
    ///     does <em>not</em> subscribe to
    ///     <c>LaunchRecorded</c>: nothing displayed depends on a launch, so a launch can never move
    ///     a card. Also deliberately does <em>not</em>
    ///     subscribe to <see cref="RepoCardViewModel.RemoveRequested"/> here - that event is a
    ///     view-layer wiring point only (the view shows a confirmation dialog and calls
    ///     <see cref="RemoveRepo"/> itself only if the user confirms); subscribing to it directly
    ///     from the view model would remove the card unconditionally, bypassing confirmation.
    /// </summary>
    /// <param name="card">The card to subscribe to.</param>
    private void AttachCardEvents(RepoCardViewModel card)
    {
        card.FavoriteChanged += (_, _) => UpdateDisplayedRepoCards();
        card.GroupChanged += (_, _) => UpdateDisplayedRepoCards();
        card.UpgradeCheckOwed += OnCardUpgradeCheckOwed;
        card.PropertyChanged += OnCardPropertyChanged;
    }

    /// <summary>
    ///     Takes a card out of <see cref="RepoCards"/> for good: stops following its state for the section
    ///     headers' status summaries and retires it (see <see cref="RepoCardViewModel.Retire"/>) so nothing
    ///     it still has running can report back.
    /// </summary>
    /// <remarks>
    ///     Every card that leaves the list goes through here, so no removal forgets to unsubscribe: the
    ///     removals call it for the cards they take out, and an add that reorders the list calls it for
    ///     a card the stored order no longer holds, which its reorder already took out of
    ///     <see cref="RepoCards"/> (the removal here then finds nothing to remove). The caller brings the
    ///     displayed list (and with it the summaries) up to date afterwards. Runs on the UI thread.
    /// </remarks>
    /// <param name="card">The card to remove.</param>
    private void RemoveCard(RepoCardViewModel card)
    {
        RepoCards.Remove(card);
        card.PropertyChanged -= OnCardPropertyChanged;
        card.Retire();
    }

    /// <summary>
    ///     Schedules a recompute of the section headers' status summaries when a card's upgrade
    ///     availability, committed agent files or problem state may have changed.
    /// </summary>
    /// <remarks>
    ///     Watches <see cref="RepoCardViewModel.Status"/> (raised when the folder goes missing or comes
    ///     back, the package source problem, the failed last action, the repo state read or the upgrade
    ///     availability changes), <see cref="RepoCardViewModel.ShowErrorBadge"/> (Git not answering),
    ///     <see cref="RepoCardViewModel.IsUpgradeAvailable"/> and
    ///     <see cref="RepoCardViewModel.HasCommittedAgentFiles"/>, and a change of all properties (no
    ///     name); every other property is ignored. Nothing is scheduled once this view model was
    ///     disposed. May be called on any thread.
    /// </remarks>
    /// <param name="sender">The card whose property changed.</param>
    /// <param name="e">Which property changed.</param>
    private void OnCardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || !IsSummaryProperty(e.PropertyName))
        {
            return;
        }

        ScheduleGroupSummaryRefresh();
    }

    /// <summary>
    ///     Tells whether a change of a card's property can change a section header's status summary.
    /// </summary>
    /// <param name="propertyName">The changed property's name; <see langword="null"/> or empty means all
    ///     properties changed.</param>
    /// <returns><see langword="true"/> for the properties the summary depends on and for a change of all
    ///     properties.</returns>
    private static bool IsSummaryProperty(string? propertyName) =>
        propertyName is null or "" or nameof(RepoCardViewModel.Status) or nameof(RepoCardViewModel.ShowErrorBadge)
            or nameof(RepoCardViewModel.IsUpgradeAvailable) or nameof(RepoCardViewModel.HasCommittedAgentFiles);

    /// <summary>
    ///     Schedules one recompute of the section headers' status summaries on the UI thread, unless one
    ///     is already scheduled and has not started.
    /// </summary>
    /// <remarks>
    ///     Coalesces: every card change that arrives before the UI thread runs the scheduled recompute
    ///     (a whole burst of state reads landing together, for example) costs one post and one
    ///     recompute. A change that arrives while the recompute runs schedules another, so none is
    ///     missed. With no UI synchronization context (a view model built outside a UI, as in tests) the
    ///     recompute runs at once on the calling thread, under <see cref="_groupSummaryLock"/>. Safe to
    ///     call from any thread.
    /// </remarks>
    private void ScheduleGroupSummaryRefresh()
    {
        if (Interlocked.Exchange(ref _groupSummaryRefreshPending, 1) != 0)
        {
            return;
        }

        if (_uiContext is null)
        {
            RunScheduledGroupSummaryRefresh();
        }
        else
        {
            _uiContext.Post(_ => RunScheduledGroupSummaryRefresh(), null);
        }
    }

    /// <summary>
    ///     Runs the recompute <see cref="ScheduleGroupSummaryRefresh"/> scheduled, unless this view model
    ///     was disposed meanwhile.
    /// </summary>
    /// <remarks>
    ///     Clears the scheduled mark first, so a card change during the recompute schedules another.
    /// </remarks>
    private void RunScheduledGroupSummaryRefresh()
    {
        Volatile.Write(ref _groupSummaryRefreshPending, 0);
        if (_disposed)
        {
            return;
        }

        RefreshGroupSummaries();
    }

    /// <summary>
    ///     Brings every listed section header's status summary up to date from the cards it counts: how
    ///     many have an upgrade available, committed agent files, or a problem (see
    ///     <see cref="IsProblem"/>).
    /// </summary>
    /// <remarks>
    ///     Reads only what the cards already know - no Git or disk access - so it is cheap enough to run
    ///     on the UI thread after every batch of changes: its cost grows with the number of cards times
    ///     how deeply they are nested, because a card is counted under its group and every group its
    ///     group is inside. Every listed header is recomputed (rather than tracking which ones a card
    ///     affects), which stays correct however the cards moved; a header whose numbers did not change
    ///     announces nothing. Serialized by <see cref="_groupSummaryLock"/>; runs on the UI thread in the
    ///     application.
    /// </remarks>
    private void RefreshGroupSummaries()
    {
        lock (_groupSummaryLock)
        {
            foreach (var scope in Volatile.Read(ref _summaryScopes))
            {
                // Count each condition on its own: one repo may be both upgradable and in a problem
                var upgrades = 0;
                var committed = 0;
                var problems = 0;
                foreach (var card in scope.Cards)
                {
                    upgrades += card.IsUpgradeAvailable ? 1 : 0;
                    committed += card.HasCommittedAgentFiles ? 1 : 0;
                    problems += IsProblem(card) ? 1 : 0;
                }

                scope.Header.UpdateSummary(new RepoGroupStatusSummary(upgrades, committed, problems));
            }
        }
    }

    /// <summary>
    ///     Tells whether a card counts as a problem in its section header's status summary: exactly what
    ///     the card itself draws in red.
    /// </summary>
    /// <remarks>
    ///     <see cref="RepoCardStatus.Problem"/> (the red accent bar) covers a missing folder, a package
    ///     source problem (a needed sign-in included) and a failed last action, and only once the repo's
    ///     state was read (unknown is not a problem); <see cref="RepoCardViewModel.ShowErrorBadge"/> (the
    ///     red error badge) adds Git not answering within its time limit. A failed update check, no
    ///     pinned package, a skipped action and uncommitted changes are not problems.
    /// </remarks>
    /// <param name="card">The card to judge.</param>
    /// <returns><see langword="true"/> when the card shows a problem.</returns>
    private static bool IsProblem(RepoCardViewModel card) =>
        card.Status == RepoCardStatus.Problem || card.ShowErrorBadge;

    /// <summary>
    ///     Checks, in the background, a card whose action has ended after a background upgrade check
    ///     skipped it because it was busy (<see cref="RepoCardViewModel.UpgradeCheckOwed"/>).
    /// </summary>
    /// <remarks>
    ///     The check is the background one, through the slots every background check shares, without
    ///     asking for a sign-in, and merged into <see cref="PendingRefresh"/> like the check of an added
    ///     repo (see <see cref="BeginCardsUpgradeRefresh"/>); nothing starts once this view model was
    ///     disposed. A card that is busy again when its turn comes is skipped and owes the check again.
    /// </remarks>
    /// <param name="sender">The card that owes the check.</param>
    /// <param name="e">Not used.</param>
    private void OnCardUpgradeCheckOwed(object? sender, EventArgs e)
    {
        if (sender is RepoCardViewModel card)
        {
            BeginCardsUpgradeRefresh([card]);
        }
    }


    /// <summary>
    ///     Creates a <see cref="RepoCardViewModel"/> for a recent-repos entry, wired to always
    ///     read the live <see cref="_settings"/>/<see cref="_startupOptions"/> fields, share
    ///     this view model's <see cref="PackageVersionCache"/> and save the card's own changes in the
    ///     background (see <see cref="CommitRepoChange"/>).
    /// </summary>
    /// <param name="recentRepo">The recent-repos entry to create a card for.</param>
    /// <returns>The created card, not yet refreshed.</returns>
    private RepoCardViewModel CreateCard(RecentRepo recentRepo) =>
        new(
            recentRepo,
            () => _settings,
            _packageVersionCache,
            _startupOptions,
            credentials: Credentials,
            commitChange: CommitRepoChange,
            registryFactory: _registryFactory,
            processStarter: _processStarter,
            shellDetector: _shellDetector,
            backgroundWork: _backgroundWork,
            refreshQueue: _refreshQueue,
            gitTimeouts: _gitTimeouts,
            imageLimiter: _imageLimiter);

    /// <summary>
    ///     Creates the provider that the settings window's "Test connection" lists versions
    ///     through for a source being edited, from the factory that holds the same credential
    ///     facilities, cache locations and git executable the cards use (see
    ///     <see cref="PackageSourceProviderFactory.CreateConnectionTestProvider"/>).
    /// </summary>
    /// <param name="definition">The source as currently edited (not yet saved).</param>
    /// <returns>A provider for the source's kind: NuGet that can sign in through the
    ///     application's sign-in dialog, or Git that may show Git's own sign-in and refuses a git
    ///     older than the supported version before listing any tag.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the definition is not an
    ///     acceptable NuGet source or, for a Git source, is not an acceptable Git source (an
    ///     unusable address, tag pattern, folder or package name).</exception>
    /// <exception cref="ArgumentException">Thrown when the definition is a Git source whose
    ///     settings the Git provider refuses.</exception>
    internal IPackageSourceProvider CreateConnectionTestProvider(PackageSourceDefinition definition) =>
        CreatePackageSourceProviderFactory().CreateConnectionTestProvider(definition);

    /// <summary>
    ///     Creates the factory of package-source providers from the live settings, startup
    ///     overrides and credential facilities of this window.
    /// </summary>
    /// <returns>The factory.</returns>
    private PackageSourceProviderFactory CreatePackageSourceProviderFactory() =>
        new(
            () => RepoCardViewModel.ResolveGitExecutablePath(_settings, _startupOptions),
            RepoCardViewModel.GetGitCacheRoot(_startupOptions),
            RepoCardViewModel.GetNuGetRootBase(_startupOptions),
            Credentials);
}

