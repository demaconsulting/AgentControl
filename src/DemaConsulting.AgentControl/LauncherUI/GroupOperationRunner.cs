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
using DemaConsulting.AgentControl.PackageCredentials;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     What Clean would remove from one repo of a clean plan.
/// </summary>
/// <param name="Card">The repo's card.</param>
/// <param name="Entries">The files and folders that would be removed (a folder ends with <c>/</c>),
///     relative to the repo's root; never empty.</param>
/// <param name="SkippedRepositories">The nested repositories that are left alone.</param>
internal sealed record CleanPlanItem(
    RepoCardViewModel Card, IReadOnlyList<string> Entries, IReadOnlyList<string> SkippedRepositories);

/// <summary>
///     What Clean would do for the cards the user chose, found by dry runs that changed nothing.
/// </summary>
/// <param name="Items">The repos that have something to remove.</param>
/// <param name="Busy">The repos that were busy with another operation, so were not checked.</param>
/// <param name="Unchecked">The repos whose dry run failed or did not run; each shows why on its card.</param>
/// <param name="CheckedCount">How many cards were asked.</param>
internal sealed record CleanPlan(
    IReadOnlyList<CleanPlanItem> Items,
    IReadOnlyList<RepoCardViewModel> Busy,
    IReadOnlyList<RepoCardViewModel> Unchecked,
    int CheckedCount)
{
    /// <summary>
    ///     Gets a value indicating whether there is nothing to remove from any repo.
    /// </summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>
    ///     Gets the total number of entries Clean would remove.
    /// </summary>
    public int EntryCount => Items.Sum(item => item.Entries.Count);
}

/// <summary>
///     One repo's part of a "Pull all" that was not simply pulled or up to date.
/// </summary>
/// <param name="RepoName">The repo's name.</param>
/// <param name="Kind"><see cref="PullAllCardKind.Skipped"/>, <see cref="PullAllCardKind.Failed"/> or
///     <see cref="PullAllCardKind.Canceled"/>.</param>
/// <param name="Reason">Why.</param>
internal sealed record PullAllProblem(string RepoName, PullAllCardKind Kind, string Reason);

/// <summary>
///     How a "Pull all" ended.
/// </summary>
/// <param name="Pulled">How many repos were fast-forwarded.</param>
/// <param name="UpToDate">How many had nothing to take.</param>
/// <param name="Skipped">How many were left alone for a reason.</param>
/// <param name="Failed">How many failed.</param>
/// <param name="Canceled">How many were not started because the pull was canceled.</param>
/// <param name="Problems">The skipped, failed and canceled repos with their reasons, in list order.</param>
internal sealed record PullAllSummary(
    int Pulled, int UpToDate, int Skipped, int Failed, int Canceled, IReadOnlyList<PullAllProblem> Problems)
{
    /// <summary>
    ///     Gets the number of repos the pull covered.
    /// </summary>
    public int Total => Pulled + UpToDate + Skipped + Failed + Canceled;

    /// <summary>
    ///     Words the summary for the user: the counts, then up to ten repos that were skipped or failed,
    ///     each with its reason.
    /// </summary>
    /// <returns>The text.</returns>
    public string ToText()
    {
        var counts = $"Pulled {Pulled}, up to date {UpToDate}, skipped {Skipped}, failed {Failed}";
        var text = new System.Text.StringBuilder(Canceled > 0 ? $"{counts}, canceled {Canceled}." : $"{counts}.");
        GroupActionSummaryText.AppendProblems(text, Problems.Select(problem => (problem.RepoName, problem.Reason)));
        return text.ToString();
    }
}

/// <summary>
///     One repo's part of a group's "Refresh" that was not simply refreshed.
/// </summary>
/// <param name="RepoName">The repo's name.</param>
/// <param name="Kind"><see cref="RefreshAllCardKind.Skipped"/>, <see cref="RefreshAllCardKind.Failed"/> or
///     <see cref="RefreshAllCardKind.Canceled"/>.</param>
/// <param name="Reason">Why.</param>
internal sealed record RefreshAllProblem(string RepoName, RefreshAllCardKind Kind, string Reason);

/// <summary>
///     How a group's "Refresh" ended.
/// </summary>
/// <param name="Refreshed">How many repos were refreshed.</param>
/// <param name="Skipped">How many were left alone because they were busy.</param>
/// <param name="Failed">How many failed.</param>
/// <param name="Canceled">How many were not refreshed to the end because the refresh was canceled.</param>
/// <param name="Problems">The skipped, failed and canceled repos with their reasons, in list order.</param>
internal sealed record RefreshAllSummary(
    int Refreshed, int Skipped, int Failed, int Canceled, IReadOnlyList<RefreshAllProblem> Problems)
{
    /// <summary>
    ///     Gets the number of repos the refresh covered.
    /// </summary>
    public int Total => Refreshed + Skipped + Failed + Canceled;

    /// <summary>
    ///     Gets a value indicating whether a repo was skipped, failed or canceled - the only case in which
    ///     the user is shown the summary; a refresh where every repo was refreshed shows its result on the
    ///     cards alone.
    /// </summary>
    public bool HasProblems => Skipped + Failed + Canceled > 0;

    /// <summary>
    ///     Words the summary for the user: the counts, then up to ten repos that were skipped, failed or
    ///     canceled, each with its reason.
    /// </summary>
    /// <returns>The text.</returns>
    public string ToText()
    {
        var counts = $"Refreshed {Refreshed}, skipped {Skipped}, failed {Failed}";
        var text = new System.Text.StringBuilder(Canceled > 0 ? $"{counts}, canceled {Canceled}." : $"{counts}.");
        GroupActionSummaryText.AppendProblems(text, Problems.Select(problem => (problem.RepoName, problem.Reason)));
        return text.ToString();
    }
}

/// <summary>
///     One repo's part of a group's "Switch branch" that was not switched or already on the branch.
/// </summary>
/// <param name="RepoName">The repo's name.</param>
/// <param name="Kind"><see cref="SwitchBranchAllCardKind.Skipped"/>, <see cref="SwitchBranchAllCardKind.Failed"/>
///     or <see cref="SwitchBranchAllCardKind.Canceled"/>.</param>
/// <param name="Reason">Why.</param>
internal sealed record SwitchBranchAllProblem(string RepoName, SwitchBranchAllCardKind Kind, string Reason);

/// <summary>
///     How a group's "Switch branch" ended.
/// </summary>
/// <param name="BranchName">The branch the group was switched to.</param>
/// <param name="Switched">How many repos were switched.</param>
/// <param name="AlreadyOn">How many were on the branch already.</param>
/// <param name="Skipped">How many were left alone (busy, uncommitted changes, no such branch, the branch
///     on several remotes).</param>
/// <param name="Failed">How many failed.</param>
/// <param name="Canceled">How many were not switched because the switch was canceled.</param>
/// <param name="Problems">The skipped, failed and canceled repos with their reasons, in list order.</param>
internal sealed record SwitchBranchAllSummary(
    string BranchName,
    int Switched,
    int AlreadyOn,
    int Skipped,
    int Failed,
    int Canceled,
    IReadOnlyList<SwitchBranchAllProblem> Problems)
{
    /// <summary>
    ///     Gets the number of repos the switch covered.
    /// </summary>
    public int Total => Switched + AlreadyOn + Skipped + Failed + Canceled;

    /// <summary>
    ///     Gets a value indicating whether a repo was skipped, failed or canceled - the only case in which
    ///     the user is shown the summary; a switch where every repo ended on the branch shows its result on
    ///     the cards alone.
    /// </summary>
    public bool HasProblems => Skipped + Failed + Canceled > 0;

    /// <summary>
    ///     Words the summary for the user: the counts, then up to ten repos that were skipped, failed or
    ///     canceled, each with its reason.
    /// </summary>
    /// <returns>The text.</returns>
    public string ToText()
    {
        var counts = $"Switched {Switched} to '{BranchName}', already on {AlreadyOn}, skipped {Skipped}, failed {Failed}";
        var text = new System.Text.StringBuilder(Canceled > 0 ? $"{counts}, canceled {Canceled}." : $"{counts}.");
        GroupActionSummaryText.AppendProblems(text, Problems.Select(problem => (problem.RepoName, problem.Reason)));
        return text.ToString();
    }
}

/// <summary>
///     Words the per-repo problems of a group action's summary (Pull all, Refresh, Switch branch) the same
///     way for every group action.
/// </summary>
internal static class GroupActionSummaryText
{
    /// <summary>
    ///     The most problems a summary lists by name, so a large group's summary stays readable.
    /// </summary>
    private const int MaximumListedProblems = 10;

    /// <summary>
    ///     Appends up to ten problems, one per line as <c>- repo: reason</c>, then <c>... and n more.</c>
    ///     when there are more.
    /// </summary>
    /// <param name="text">The summary text being built; the counts are already in it. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="problems">The problems in list order; enumerated once. Must not be
    ///     <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="text"/> or
    ///     <paramref name="problems"/> is <see langword="null"/>.</exception>
    public static void AppendProblems(
        System.Text.StringBuilder text, IEnumerable<(string RepoName, string Reason)> problems)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(problems);

        var count = 0;
        foreach (var (repoName, reason) in problems)
        {
            if (count < MaximumListedProblems)
            {
                text.Append("\n- ").Append(repoName).Append(": ").Append(reason);
            }

            count++;
        }

        if (count > MaximumListedProblems)
        {
            text.Append("\n... and ").Append(count - MaximumListedProblems).Append(" more.");
        }
    }
}

/// <summary>
///     How a group operation shows in the global progress strip: its verb and how its Cancel button is
///     named.
/// </summary>
/// <param name="Verb">The strip's verb, for example <c>Pulling</c>; the strip shows
///     <c>{Verb} {n} repositories... ({k} of {n})</c>.</param>
/// <param name="CancelDescription">How the strip's Cancel button is named while the operation shows.</param>
internal sealed record GroupOperationProgress(string Verb, GlobalProgressCancelDescription CancelDescription);

/// <summary>
///     Runs the operations that act on many repo cards at once - Clean of the selected cards, and a
///     group's Pull all, Refresh and Switch branch - and turns what each card reports into the
///     operation's result.
/// </summary>
/// <remarks>
///     <para>
///     Exists so that the orchestration those operations share is written once and kept out of the main
///     window's view model: running a card's part on every card at once (the shared refresh queue, not
///     this class, limits how many git processes run), isolating one card's failure from the others,
///     showing the progress with a Cancel button in the global progress strip, the cancellation every
///     card is given (the strip's Cancel, the caller's token and <see cref="Stop"/>), reading each
///     package source once for an operation whose cards read them (one <see cref="PackageSourceReadRound"/>
///     over a failure memo the owner registers), and counting the cards' results into the operation's
///     summary. Which cards an operation acts on, and how its summary is presented, is the caller's.
///     </para>
///     <para>
///     Its dependencies are explicit: the strip it reports to, the package-version cache whose listings
///     an operation that reads the sources drops once, and the owner's pair of delegates that begin and
///     end a shared source-read scope (the owner counts the scope as a background check in flight, so no
///     periodic upgrade round starts and drops the listings meanwhile, and registers the scope's failure
///     memo, so a Settings save makes it forget). Not thread-safe: every member is called on the UI
///     thread, like the cards it drives. A card's part may do its work on another thread, but the runner
///     goes on from each part in a continuation that resumes on the caller's synchronization context (no
///     <c>ConfigureAwait(false)</c>), so the strip is only ever reported to on the UI thread.
///     </para>
/// </remarks>
internal sealed class GroupOperationRunner
{
    /// <summary>
    ///     How a "Pull all" shows in the strip.
    /// </summary>
    private static readonly GroupOperationProgress PullAllProgress = new(
        "Pulling",
        new GlobalProgressCancelDescription(
            "Cancel pulling repositories",
            "Stop pulling; repositories already pulled stay pulled, and a pull that has started finishes"));

    /// <summary>
    ///     How a group's "Refresh" shows in the strip.
    /// </summary>
    private static readonly GroupOperationProgress RefreshAllProgress = new(
        "Refreshing",
        new GlobalProgressCancelDescription(
            "Cancel refreshing repositories",
            "Stop refreshing; repositories already refreshed keep their new state, a package source being read stops, " +
            "and a repository read that has started finishes"));

    /// <summary>
    ///     How a group's "Switch branch" shows in the strip.
    /// </summary>
    private static readonly GroupOperationProgress SwitchBranchAllProgress = new(
        "Switching",
        new GlobalProgressCancelDescription(
            "Cancel switching repositories",
            "Stop switching; repositories already switched stay on the new branch, a switch that has started " +
            "finishes, and the others stay on their branch"));

    /// <summary>
    ///     The strip the operations show their progress and Cancel button in.
    /// </summary>
    private readonly GlobalProgressViewModel _progress;

    /// <summary>
    ///     The cache shared by every card, whose listings an operation that reads the package sources drops
    ///     once before its cards start.
    /// </summary>
    private readonly PackageVersionCache _packageVersionCache;

    /// <summary>
    ///     Begins a shared source-read scope at the owner and returns the scope's failure memo; see the
    ///     constructor.
    /// </summary>
    private readonly Func<SourceFailureMemo> _beginSourceReads;

    /// <summary>
    ///     Ends a shared source-read scope at the owner; see the constructor.
    /// </summary>
    private readonly Action<SourceFailureMemo> _endSourceReads;

    /// <summary>
    ///     The cancellations of the operations shown in the strip that are going, which <see cref="Stop"/>
    ///     signals; guarded by <see cref="_runningGate"/>, because an operation that ends removes its own
    ///     on whatever thread its continuation runs.
    /// </summary>
    private readonly List<CancellationTokenSource> _running = [];

    /// <summary>
    ///     Guards <see cref="_running"/>.
    /// </summary>
    private readonly Lock _runningGate = new();

    /// <summary>
    ///     Whether <see cref="Stop"/> was called, after which no progress is reported any more and no
    ///     operation starts; set under <see cref="_runningGate"/>, where an operation checks it before
    ///     registering, and read outside it only to decide whether to report.
    /// </summary>
    private volatile bool _stopped;

    /// <summary>
    ///     Initializes a new runner.
    /// </summary>
    /// <param name="progress">The global progress strip the operations report to. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="packageVersionCache">The package-version cache the cards share; an operation that
    ///     reads the package sources drops its listings once. Must not be <see langword="null"/>.</param>
    /// <param name="beginSourceReads">Called once when an operation that reads the package sources
    ///     starts, before anything else it does; returns the failure memo the operation's
    ///     <see cref="PackageSourceReadRound"/> uses, which the owner keeps registered (so a Settings save
    ///     can clear it) and counts as a background check in flight until
    ///     <paramref name="endSourceReads"/>. Must not be <see langword="null"/>.</param>
    /// <param name="endSourceReads">Called once with that memo when the operation has ended, however it
    ///     ended. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <see langword="null"/>.</exception>
    public GroupOperationRunner(
        GlobalProgressViewModel progress,
        PackageVersionCache packageVersionCache,
        Func<SourceFailureMemo> beginSourceReads,
        Action<SourceFailureMemo> endSourceReads)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(packageVersionCache);
        ArgumentNullException.ThrowIfNull(beginSourceReads);
        ArgumentNullException.ThrowIfNull(endSourceReads);

        _progress = progress;
        _packageVersionCache = packageVersionCache;
        _beginSourceReads = beginSourceReads;
        _endSourceReads = endSourceReads;
    }

    /// <summary>
    ///     Asks every one of the cards what Clean would remove, without removing anything (dry runs, run
    ///     through the shared queue), and sorts the answers into what there is to remove, what was busy
    ///     and what could not be checked.
    /// </summary>
    /// <remarks>
    ///     Every card shows its busy badge while its dry run waits or runs; a card whose dry run failed
    ///     shows its error badge. A card that has nothing to clean says so as its status and drops out
    ///     of the plan. Not shown in the strip: the user waits for the confirmation. Needs no runner
    ///     state, so it is static. A dry run that throws (a card's dry run reports its own failures, so
    ///     only the unexpected) lists its card as not checked, like a dry run that failed.
    /// </remarks>
    /// <param name="cards">The cards to clean (the selection, or the card the menu belongs to). Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="cancellationToken">Gives up the dry runs that have not started.</param>
    /// <returns>The plan; the cards keep their order within each list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> is
    ///     <see langword="null"/>.</exception>
    public static async Task<CleanPlan> PrepareCleanAsync(
        IReadOnlyList<RepoCardViewModel> cards, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cards);

        var answers = await RunOnEveryCardAsync(
            cards,
            (card, token) => card.PreviewCleanAsync(token),
            _ => new CleanPreviewResult(CleanPreviewKind.Failed, null),
            static () => { },
            cancellationToken);
        var items = new List<CleanPlanItem>();
        var busy = new List<RepoCardViewModel>();
        var notChecked = new List<RepoCardViewModel>();
        foreach (var (card, result) in answers)
        {
            if (result is { Kind: CleanPreviewKind.Ready, Preview: { Entries.Count: > 0 } preview })
            {
                items.Add(new CleanPlanItem(card, preview.Entries, preview.SkippedRepositories));
            }
            else if (result.Kind == CleanPreviewKind.Busy)
            {
                busy.Add(card);
            }
            else if (result.Kind != CleanPreviewKind.Ready)
            {
                notChecked.Add(card);
            }
        }

        return new CleanPlan(items, busy, notChecked, cards.Count);
    }

    /// <summary>
    ///     Cleans the repos of a confirmed plan, each through its card (so each card shows its busy
    ///     badge, its error badge when git refuses, and is refreshed afterwards). One repo failing does
    ///     not stop the others.
    /// </summary>
    /// <param name="plan">The confirmed plan. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Gives up the cleans that have not started.</param>
    /// <returns>A task that completes when every repo has been cleaned or has failed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plan"/> is
    ///     <see langword="null"/>.</exception>
    public static async Task RunCleanAsync(CleanPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        // A card's clean never throws for a failure of its own (it shows the error badge), so the cleans
        // are simply all started and awaited together
        await Task.WhenAll(plan.Items.Select(item => item.Card.CleanAsync(cancellationToken)));
    }

    /// <summary>
    ///     Pulls the current branch of every card's repo, fast-forward only, with the progress and a
    ///     Cancel button in the strip, and counts the outcomes.
    /// </summary>
    /// <remarks>
    ///     Each card shows its own outcome and decides what is safe (see
    ///     <see cref="RepoCardViewModel.PullFastForwardOnlyAsync"/>); one repo's failure never stops
    ///     another. Cancel gives up the pulls whose git has not started.
    /// </remarks>
    /// <param name="cards">The cards, in list order. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the pull, like the strip's Cancel button.</param>
    /// <returns>The summary; its problems are in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> is
    ///     <see langword="null"/>.</exception>
    public Task<PullAllSummary> PullAllAsync(
        IReadOnlyList<RepoCardViewModel> cards, CancellationToken cancellationToken = default) =>
        RunPullAllAsync(cards, (card, token) => card.PullFastForwardOnlyAsync(token), cancellationToken);

    /// <summary>
    ///     Runs a "Pull all" with the given card part - the seam that lets the counting, the strip and the
    ///     failure mapping be tested without git; see <see cref="PullAllAsync(IReadOnlyList{RepoCardViewModel}, CancellationToken)"/>.
    /// </summary>
    /// <param name="cards">The cards, in list order. Must not be <see langword="null"/>.</param>
    /// <param name="pullCard">Pulls one card with the operation's token. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the pull, like the strip's Cancel button.</param>
    /// <returns>The summary; its problems are in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> or
    ///     <paramref name="pullCard"/> is <see langword="null"/>.</exception>
    internal async Task<PullAllSummary> RunPullAllAsync(
        IReadOnlyList<RepoCardViewModel> cards,
        Func<RepoCardViewModel, CancellationToken, Task<PullAllCardResult>> pullCard,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(pullCard);

        var results = await RunWithProgressAsync(
            cards,
            PullAllProgress,
            pullCard,
            ex => new PullAllCardResult(PullAllCardKind.Failed, SecretRedactor.SafeMessage(ex)),
            static () => new PullAllCardResult(PullAllCardKind.Canceled, "Canceled."),
            cancellationToken);

        var counts = CountByKind(results, result => result.Kind);
        return new PullAllSummary(
            counts.GetValueOrDefault(PullAllCardKind.Pulled),
            counts.GetValueOrDefault(PullAllCardKind.UpToDate),
            counts.GetValueOrDefault(PullAllCardKind.Skipped),
            counts.GetValueOrDefault(PullAllCardKind.Failed),
            counts.GetValueOrDefault(PullAllCardKind.Canceled),
            [
                .. results
                    .Where(r => r.Result.Kind is PullAllCardKind.Skipped or PullAllCardKind.Failed or PullAllCardKind.Canceled)
                    .Select(r => new PullAllProblem(r.Card.RepoName, r.Result.Kind, r.Result.Reason))
            ]);
    }

    /// <summary>
    ///     Refreshes every card the way its own Refresh does, reading each package source once for the
    ///     whole refresh, with the progress and a Cancel button in the strip, and counts the outcomes.
    /// </summary>
    /// <remarks>
    ///     The cards share one <see cref="PackageSourceReadRound"/> (see
    ///     <see cref="RunWithSharedSourceReadsAsync{TResult}"/>): the cached listings are dropped once, the
    ///     first card of each package reads the sources in its turn, every later card is answered from
    ///     what it read, and a sign-in canceled or rejected on a source is given to the cards of every
    ///     package of that source. Cancel gives up the repo reads that have not started, the turns not
    ///     taken yet, and a package-source read in progress.
    /// </remarks>
    /// <param name="cards">The cards, in list order. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the refresh, like the strip's Cancel button.</param>
    /// <returns>The summary; its problems are in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> is
    ///     <see langword="null"/>.</exception>
    public Task<RefreshAllSummary> RefreshAllAsync(
        IReadOnlyList<RepoCardViewModel> cards, CancellationToken cancellationToken = default) =>
        RunRefreshAllAsync(cards, (card, round, token) => card.RefreshAsPartOfGroupAsync(round, token), cancellationToken);

    /// <summary>
    ///     Runs a group's "Refresh" with the given card part - the seam that lets the shared reads, the
    ///     counting, the strip and the failure mapping be tested without git; see
    ///     <see cref="RefreshAllAsync(IReadOnlyList{RepoCardViewModel}, CancellationToken)"/>.
    /// </summary>
    /// <param name="cards">The cards, in list order. Must not be <see langword="null"/>.</param>
    /// <param name="refreshCard">Refreshes one card in the operation's round with the operation's
    ///     token. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the refresh, like the strip's Cancel button.</param>
    /// <returns>The summary; its problems are in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> or
    ///     <paramref name="refreshCard"/> is <see langword="null"/>.</exception>
    internal async Task<RefreshAllSummary> RunRefreshAllAsync(
        IReadOnlyList<RepoCardViewModel> cards,
        Func<RepoCardViewModel, PackageSourceReadRound, CancellationToken, Task<RefreshAllCardResult>> refreshCard,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(refreshCard);

        var results = await RunWithSharedSourceReadsAsync(cards, round => RunWithProgressAsync(
            cards,
            RefreshAllProgress,
            (card, token) => refreshCard(card, round, token),
            ex => new RefreshAllCardResult(RefreshAllCardKind.Failed, SecretRedactor.SafeMessage(ex)),
            static () => new RefreshAllCardResult(RefreshAllCardKind.Canceled, "Canceled."),
            cancellationToken));

        var counts = CountByKind(results, result => result.Kind);
        return new RefreshAllSummary(
            counts.GetValueOrDefault(RefreshAllCardKind.Refreshed),
            counts.GetValueOrDefault(RefreshAllCardKind.Skipped),
            counts.GetValueOrDefault(RefreshAllCardKind.Failed),
            counts.GetValueOrDefault(RefreshAllCardKind.Canceled),
            [
                .. results
                    .Where(r => r.Result.Kind != RefreshAllCardKind.Refreshed)
                    .Select(r => new RefreshAllProblem(r.Card.RepoName, r.Result.Kind, r.Result.Reason))
            ]);
    }

    /// <summary>
    ///     Switches every card's repo to a branch where that is safe, refreshing each switched card with the
    ///     package sources read once for the whole switch, with the progress and a Cancel button in the
    ///     strip, and counts the outcomes.
    /// </summary>
    /// <remarks>
    ///     Each card decides again on a live read (see
    ///     <see cref="RepoCardViewModel.SwitchBranchAsPartOfGroupAsync"/>); one repo's outcome never stops
    ///     another. The cards share one <see cref="PackageSourceReadRound"/> for the refresh after a
    ///     switch (see <see cref="RunWithSharedSourceReadsAsync{TResult}"/>). Cancel gives up the switches
    ///     git has not been asked to make.
    /// </remarks>
    /// <param name="cards">The cards, in list order. Must not be <see langword="null"/>.</param>
    /// <param name="branchName">The branch: the name shared by local and remote-tracking branches
    ///     (<c>main</c> for <c>origin/main</c>). Must not be blank.</param>
    /// <param name="cancellationToken">Cancels the switch, like the strip's Cancel button.</param>
    /// <returns>The summary; its problems are in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="branchName"/> is
    ///     <see langword="null"/>, empty or whitespace.</exception>
    public Task<SwitchBranchAllSummary> SwitchBranchAllAsync(
        IReadOnlyList<RepoCardViewModel> cards, string branchName, CancellationToken cancellationToken = default) =>
        RunSwitchBranchAllAsync(
            cards,
            branchName,
            (card, round, token) => card.SwitchBranchAsPartOfGroupAsync(branchName, round, token),
            cancellationToken);

    /// <summary>
    ///     Runs a group's "Switch branch" with the given card part - the seam that lets the shared reads,
    ///     the counting, the strip and the failure mapping be tested without git; see
    ///     <see cref="SwitchBranchAllAsync(IReadOnlyList{RepoCardViewModel}, string, CancellationToken)"/>.
    /// </summary>
    /// <param name="cards">The cards, in list order. Must not be <see langword="null"/>.</param>
    /// <param name="branchName">The branch the summary names. Must not be blank.</param>
    /// <param name="switchCard">Switches one card to the branch in the operation's round with the
    ///     operation's token. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the switch, like the strip's Cancel button.</param>
    /// <returns>The summary; its problems are in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="cards"/> or
    ///     <paramref name="switchCard"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="branchName"/> is
    ///     <see langword="null"/>, empty or whitespace.</exception>
    internal async Task<SwitchBranchAllSummary> RunSwitchBranchAllAsync(
        IReadOnlyList<RepoCardViewModel> cards,
        string branchName,
        Func<RepoCardViewModel, PackageSourceReadRound, CancellationToken, Task<SwitchBranchAllCardResult>> switchCard,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        ArgumentNullException.ThrowIfNull(switchCard);

        var results = await RunWithSharedSourceReadsAsync(cards, round => RunWithProgressAsync(
            cards,
            SwitchBranchAllProgress,
            (card, token) => switchCard(card, round, token),
            ex => new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Failed, SecretRedactor.SafeMessage(ex)),
            static () => new SwitchBranchAllCardResult(SwitchBranchAllCardKind.Canceled, "Canceled."),
            cancellationToken));

        var counts = CountByKind(results, result => result.Kind);
        return new SwitchBranchAllSummary(
            branchName,
            counts.GetValueOrDefault(SwitchBranchAllCardKind.Switched),
            counts.GetValueOrDefault(SwitchBranchAllCardKind.AlreadyOn),
            counts.GetValueOrDefault(SwitchBranchAllCardKind.Skipped),
            counts.GetValueOrDefault(SwitchBranchAllCardKind.Failed),
            counts.GetValueOrDefault(SwitchBranchAllCardKind.Canceled),
            [
                .. results
                    .Where(r => r.Result.Kind is SwitchBranchAllCardKind.Skipped or SwitchBranchAllCardKind.Failed or SwitchBranchAllCardKind.Canceled)
                    .Select(r => new SwitchBranchAllProblem(r.Card.RepoName, r.Result.Kind, r.Result.Reason))
            ]);
    }

    /// <summary>
    ///     Stops every operation shown in the strip that is going, for good: the token every one of its
    ///     cards was given is canceled, no progress is reported any more, and no operation starts
    ///     afterwards.
    /// </summary>
    /// <remarks>
    ///     Called when the window closes. A card's part that waits gives up; a pull or a switch git has
    ///     started, or a read that has started, finishes. An operation started afterwards is refused: it
    ///     shows nothing in the strip, runs no card's part, and every one of its cards ends canceled.
    ///     Call on the UI thread.
    /// </remarks>
    public void Stop()
    {
        // Set and canceled while holding the lock: an operation checks this flag and registers its
        // cancellation under the same lock, so it is either registered here and canceled, or sees the
        // stop and is refused - none can start in between. An operation also removes its cancellation
        // under the lock before disposing it, so none is canceled after its disposal. The copy is walked
        // because a card's part may end inline, on this thread, and remove its operation's cancellation
        // meanwhile
        lock (_runningGate)
        {
            _stopped = true;
            foreach (var operation in _running.ToArray())
            {
                operation.Cancel();
            }
        }
    }

    /// <summary>
    ///     Runs a card's part of an operation on every card at once and shows the progress, with a Cancel
    ///     button, in the global progress strip - the part Pull all, Refresh and Switch branch share.
    /// </summary>
    /// <remarks>
    ///     The strip shows <c>{verb} {n} repositories... ({k} of {n})</c>, counting each card as it
    ///     finishes, however it ended; its Cancel button, the caller's token and <see cref="Stop"/> cancel
    ///     the token every card was given. A card whose part throws gets <paramref name="describeFailure"/>'s
    ///     result, so one card's failure never stops another. The strip entry is removed when every card
    ///     has finished, and the cancellation is then forgotten. Once the runner has been stopped the
    ///     operation is refused: it shows nothing in the strip, runs no card's part, and every card gets
    ///     <paramref name="describeCanceled"/>'s result.
    /// </remarks>
    /// <typeparam name="TResult">How one card's part ended.</typeparam>
    /// <param name="cards">The cards, in the order the results are returned. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="display">How the operation shows in the strip. Must not be <see langword="null"/>.</param>
    /// <param name="runOnCard">Runs the operation on one card with the operation's token. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="describeFailure">Describes an exception that escaped <paramref name="runOnCard"/>
    ///     (other than <see cref="OutOfMemoryException"/>, which propagates). Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="describeCanceled">Gives a card's result when the operation is refused because the
    ///     runner was stopped - the same result a card's part gives when canceled before it started. Must
    ///     not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the operation, like the strip's Cancel button.</param>
    /// <returns>Each card with its result, in the order of <paramref name="cards"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when any argument other than
    ///     <paramref name="cancellationToken"/> is <see langword="null"/>.</exception>
    internal async Task<(RepoCardViewModel Card, TResult Result)[]> RunWithProgressAsync<TResult>(
        IReadOnlyList<RepoCardViewModel> cards,
        GroupOperationProgress display,
        Func<RepoCardViewModel, CancellationToken, Task<TResult>> runOnCard,
        Func<Exception, TResult> describeFailure,
        Func<TResult> describeCanceled,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(display);
        ArgumentNullException.ThrowIfNull(runOnCard);
        ArgumentNullException.ThrowIfNull(describeFailure);
        ArgumentNullException.ThrowIfNull(describeCanceled);

        // The operation's own cancellation: the strip's Cancel, the caller's token and Stop. The stop is
        // checked and the cancellation registered under the lock Stop sets the flag and cancels under,
        // so an operation is either canceled by Stop or refused here - no work starts after Stop
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_runningGate)
        {
            if (_stopped)
            {
                return [.. cards.Select(card => (card, describeCanceled()))];
            }

            _running.Add(cancellation);
        }

        var total = cards.Count;
        var done = 0;
        var noun = total == 1 ? "repository" : "repositories";
        // codeql[cs/missed-using-statement] Disposed in the finally block before the operation leaves the running list, in that order (see the comment there); a using declaration would dispose it after
        var progress = _progress.Begin(
            $"{display.Verb} {total} {noun}...", () => cancellation.Cancel(), display.CancelDescription);
        try
        {
            // Every card starts at once; each one counts towards the strip as it finishes, however it ended
#pragma warning disable S2589 // _stopped is volatile and Stop sets it from another thread after the locked check above
            if (!_stopped)
#pragma warning restore S2589
            {
                progress.Report(0, total, $"{display.Verb} {total} {noun}... (0 of {total})");
            }

            return await RunOnEveryCardAsync(
                cards,
                runOnCard,
                describeFailure,
                () =>
                {
                    var finished = Interlocked.Increment(ref done);
                    if (!_stopped)
                    {
                        progress.Report(finished, total, $"{display.Verb} {total} {noun}... ({finished} of {total})");
                    }
                },
                cancellation.Token);
        }
        finally
        {
            // The caller's context orders these in the application; the strip and the list are guarded
            // too, so operations whose continuations end on different threads at once (a caller without
            // a single-threaded context) cannot corrupt them
            progress.Dispose();
            lock (_runningGate)
            {
                _running.Remove(cancellation);
            }
        }
    }

    /// <summary>
    ///     Runs an operation whose cards may read the package sources (Refresh, and the refresh after each
    ///     switch of Switch branch) so that each source is read once for the whole operation.
    /// </summary>
    /// <remarks>
    ///     The owner's source-read scope begins before anything else (see the constructor), so no periodic
    ///     round starts meanwhile and drops the listings the operation reads, and a Settings save or closing
    ///     Settings without saving makes the scope's memo forget the source failures recorded before. The
    ///     cached package listings are dropped once, before the cards start, when there is a card - never
    ///     once per card, not at all for none, and not once the runner has been stopped (its operation is
    ///     refused, see <see cref="Stop"/>). The round is disposed and the scope ended however the
    ///     operation ends.
    /// </remarks>
    /// <typeparam name="TResult">What the operation returns.</typeparam>
    /// <param name="cards">The cards the operation acts on. Must not be <see langword="null"/>.</param>
    /// <param name="run">Runs the operation with the round its cards share. Must not be
    ///     <see langword="null"/>.</param>
    /// <returns>What <paramref name="run"/> returned.</returns>
    internal async Task<TResult> RunWithSharedSourceReadsAsync<TResult>(
        IReadOnlyList<RepoCardViewModel> cards, Func<PackageSourceReadRound, Task<TResult>> run)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(run);

        // Begun before the first await, so a periodic round cannot start and drop the listings this
        // operation reads; the scope's memo is the one a Settings save can make forget
        var failures = _beginSourceReads();
        try
        {
            using var round = new PackageSourceReadRound(failures);

            // The operation exists to see what is true now: what an earlier listing cached is dropped once
            // for the whole operation, never once per card - and not by a stopped runner, whose operation
            // is refused and reads nothing
            if (cards.Count > 0 && !_stopped)
            {
                _packageVersionCache.Invalidate();
            }

            return await run(round);
        }
        finally
        {
            _endSourceReads(failures);
        }
    }

    /// <summary>
    ///     Runs a card's part of an operation on every card at once and collects the results in card
    ///     order - the core every operation of this runner shares.
    /// </summary>
    /// <remarks>
    ///     All cards are started together: the shared queue, not this loop, limits how many git processes
    ///     run. A card whose part throws gets <paramref name="describeFailure"/>'s result, so one card's
    ///     failure never stops another; <paramref name="cardFinished"/> is called once per card after its
    ///     part has ended, however it ended. Each card's part is awaited without
    ///     <c>ConfigureAwait(false)</c>, so <paramref name="cardFinished"/> runs on the synchronization
    ///     context of the caller - the UI thread in the application - wherever the part itself finished.
    /// </remarks>
    /// <typeparam name="TResult">How one card's part ended.</typeparam>
    /// <param name="cards">The cards.</param>
    /// <param name="runOnCard">Runs the part on one card with <paramref name="cancellationToken"/>.</param>
    /// <param name="describeFailure">Describes an exception that escaped <paramref name="runOnCard"/>.</param>
    /// <param name="cardFinished">Called when a card's part has ended, on the caller's synchronization
    ///     context (the UI thread in the application; any thread only when the caller has no context, as
    ///     in a test).</param>
    /// <param name="cancellationToken">Given to every card's part.</param>
    /// <returns>Each card with its result, in the order of <paramref name="cards"/>.</returns>
    private static Task<(RepoCardViewModel Card, TResult Result)[]> RunOnEveryCardAsync<TResult>(
        IReadOnlyList<RepoCardViewModel> cards,
        Func<RepoCardViewModel, CancellationToken, Task<TResult>> runOnCard,
        Func<Exception, TResult> describeFailure,
        Action cardFinished,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runOnCard);
        ArgumentNullException.ThrowIfNull(describeFailure);

        return Task.WhenAll(cards.Select(async card =>
        {
            TResult result;
            try
            {
                // Deliberately without ConfigureAwait(false): the rest of this card's continuation, and so
                // cardFinished's report to the strip, resumes on the caller's (UI) synchronization context
                result = await runOnCard(card, cancellationToken);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                result = describeFailure(ex);
            }

            cardFinished();
            return (Card: card, Result: result);
        }));
    }

    /// <summary>
    ///     Counts the cards' results by how they ended.
    /// </summary>
    /// <typeparam name="TResult">How one card's part ended.</typeparam>
    /// <typeparam name="TKind">The kinds of ending.</typeparam>
    /// <param name="results">The cards with their results.</param>
    /// <param name="kindOf">Reads a result's kind.</param>
    /// <returns>The number of cards per kind; a kind no card ended with is absent.</returns>
    private static Dictionary<TKind, int> CountByKind<TResult, TKind>(
        IEnumerable<(RepoCardViewModel Card, TResult Result)> results, Func<TResult, TKind> kindOf)
        where TKind : struct, Enum =>
        results.GroupBy(r => kindOf(r.Result)).ToDictionary(group => group.Key, group => group.Count());
}
