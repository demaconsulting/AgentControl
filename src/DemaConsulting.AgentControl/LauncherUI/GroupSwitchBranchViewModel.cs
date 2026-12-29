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

using DemaConsulting.AgentControl.PackageCredentials;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     One repository a group's "Switch branch" dialog reads.
/// </summary>
/// <param name="RepoName">The repository's display name.</param>
/// <param name="ReadAsync">Reads the repository's branches and working tree live: the first argument is
///     whether to fetch every remote first, the second cancels the read. Supplied by the repository's card
///     (see <see cref="RepoCardViewModel.ReadBranchesForGroupAsync"/>), so the dialog never builds a git
///     client.</param>
internal sealed record GroupBranchRepo(string RepoName, Func<bool, CancellationToken, Task<RepoBranchSnapshot>> ReadAsync);

/// <summary>
///     One row of a group's "Switch branch" dialog: a branch name with how much of the group has it and
///     is on it.
/// </summary>
/// <remarks>
///     Immutable and created by <see cref="GroupSwitchBranchViewModel"/> from a
///     <see cref="GroupBranchRow"/> and the <see cref="GroupSwitchPreview"/> of switching to it; exists so
///     the list binds to text and flags instead of to the aggregation types.
/// </remarks>
internal sealed class GroupBranchItemViewModel
{
    /// <summary>
    ///     Initializes a row.
    /// </summary>
    /// <param name="row">What the group's repositories have of the branch. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="preview">What switching the group to the branch would do. Must not be
    ///     <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="row"/> or
    ///     <paramref name="preview"/> is <see langword="null"/>.</exception>
    public GroupBranchItemViewModel(GroupBranchRow row, GroupSwitchPreview preview)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(preview);

        Row = row;
        Preview = preview;
    }

    /// <summary>
    ///     Gets what the group's repositories have of the branch.
    /// </summary>
    public GroupBranchRow Row { get; }

    /// <summary>
    ///     Gets what switching the group to the branch would do.
    /// </summary>
    public GroupSwitchPreview Preview { get; }

    /// <summary>
    ///     Gets the branch name.
    /// </summary>
    public string Name => Row.Name;

    /// <summary>
    ///     Gets how much of the group has the branch: <c>in all 12</c> or <c>in 7 of 12</c>.
    /// </summary>
    public string CoverageText => Row.CoverageText;

    /// <summary>
    ///     Gets a value indicating whether every repository that was read has the branch.
    /// </summary>
    public bool IsInAll => Row.IsInAll;

    /// <summary>
    ///     Gets how many repositories are on the branch already (<c>2 on it</c>, <c>all on it</c>), or
    ///     empty for none.
    /// </summary>
    public string OnBranchText => Row.OnBranchText;

    /// <summary>
    ///     Gets a value indicating whether <see cref="OnBranchText"/> has text.
    /// </summary>
    public bool HasOnBranchText => OnBranchText.Length > 0;

    /// <summary>
    ///     Gets a value indicating whether choosing the branch would switch at least one repository.
    /// </summary>
    public bool CanSwitch => Preview.HasWork;

    /// <summary>
    ///     Gets the row's tooltip: the repositories that lack the branch, or that every repository has it.
    /// </summary>
    public string ToolTip => IsInAll ? "In every repository" : Row.MissingText;

    /// <summary>
    ///     Gets the text screen readers announce for the row.
    /// </summary>
    public string AccessibleText => HasOnBranchText ? $"{Name}, {CoverageText}, {OnBranchText}" : $"{Name}, {CoverageText}";
}

/// <summary>
///     View model of a group's "Switch branch" dialog: reads the branches of every repository of the
///     group live, lists the branch names they share with how many have each one and are on it, lets the
///     user filter and choose one, asks before a branch only some repositories have, and completes with the
///     choice.
/// </summary>
/// <remarks>
///     <para>
///     Every repository is read when the dialog opens (<see cref="LoadAsync"/>), and again when
///     <see cref="FetchFirst"/> changes: nothing is cached, so the dialog shows what is true now. The reads
///     are started together; each repository's card queues them with every other git job (two at a time),
///     so the window stays responsive and shows how many repositories have been read. A repository whose
///     read fails is named in <see cref="NotesText"/> and left out of the counts; the others are listed.
///     The repositories with uncommitted changes are named too, because the switch skips them.
///     </para>
///     <para>
///     The dialog only chooses; the switch is made by the group's cards after the dialog closes, each one
///     deciding again on a live read. Like every view model here it is created and used on the UI thread;
///     only the count of repositories read may be raised from a worker thread when no synchronization
///     context is captured (the tests).
///     </para>
/// </remarks>
internal sealed class GroupSwitchBranchViewModel : ViewModelBase
{
    /// <summary>
    ///     The hint under the list while no branch is selected: where the branches come from and what is
    ///     left alone.
    /// </summary>
    internal const string Hint =
        "Branches are the ones each repository already knows; check Fetch first to update them from the " +
        "remotes. Repositories with uncommitted changes are skipped, and nothing is forced or stashed.";

    /// <summary>
    ///     The most lines of read and fetch problems <see cref="NotesText"/> lists, so it stays readable.
    /// </summary>
    private const int MaximumListedProblems = 10;

    /// <summary>
    ///     The group's repositories, in the order the list shows them.
    /// </summary>
    private readonly IReadOnlyList<GroupBranchRepo> _repos;

    /// <summary>
    ///     Every row of the last completed load, most covered first; empty until loaded.
    /// </summary>
    private IReadOnlyList<GroupBranchItemViewModel> _allItems = [];

    /// <summary>
    ///     What the last completed load found per repository; empty until loaded.
    /// </summary>
    private IReadOnlyList<GroupRepoBranches> _results = [];

    /// <summary>Backing field for <see cref="FilterText"/>.</summary>
    private string _filterText = string.Empty;

    /// <summary>Backing field for <see cref="Items"/>.</summary>
    private IReadOnlyList<GroupBranchItemViewModel> _items = [];

    /// <summary>Backing field for <see cref="SelectedItem"/>.</summary>
    private GroupBranchItemViewModel? _selectedItem;

    /// <summary>Backing field for <see cref="IsLoading"/>.</summary>
    private bool _isLoading = true;

    /// <summary>Backing field for <see cref="LoadedCount"/>; incremented atomically.</summary>
    private int _loadedCount;

    /// <summary>Backing field for <see cref="FetchFirst"/>.</summary>
    private bool _fetchFirst;

    /// <summary>Backing field for <see cref="NotesText"/>.</summary>
    private string? _notesText;

    /// <summary>
    ///     The dialog's lifetime token given to the first <see cref="LoadAsync"/>, used by the loads that
    ///     follow a change of <see cref="FetchFirst"/>; <see langword="null"/> until the first load.
    /// </summary>
    private CancellationToken? _lifetime;

    /// <summary>
    ///     Cancels the load in progress, or <see langword="null"/> when none runs.
    /// </summary>
    private CancellationTokenSource? _loadCancellation;

    /// <summary>
    ///     Counts the loads, so a load that was superseded shows nothing.
    /// </summary>
    private int _loadGeneration;

    /// <summary>
    ///     The row the user is asked to confirm, or <see langword="null"/> when no question is open.
    /// </summary>
    private GroupBranchItemViewModel? _pendingConfirmation;

    /// <summary>
    ///     Whether <see cref="Completed"/> was already raised.
    /// </summary>
    private bool _isCompleted;

    /// <summary>
    ///     Initializes the dialog's view model; call <see cref="LoadAsync"/> to read the repositories.
    /// </summary>
    /// <param name="subject">What the dialog acts on, for the title and the scope text: the group's name,
    ///     or for example <c>3 groups</c>. Must not be <see langword="null"/>.</param>
    /// <param name="repos">The repositories of the group and its subgroups, in list order. Must not be
    ///     <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="subject"/> or
    ///     <paramref name="repos"/> is <see langword="null"/>.</exception>
    public GroupSwitchBranchViewModel(string subject, IReadOnlyList<GroupBranchRepo> repos)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(repos);

        _repos = repos;
        Title = $"Switch branch - {subject}";
        ScopeText = $"{GroupBranchCoverage.CountRepositories(repos.Count)} in {subject}, subgroups included";
        SwitchCommand = new RelayCommand(Switch, () => CanSwitch);
        CancelCommand = new RelayCommand(Cancel);
    }

    /// <summary>
    ///     Gets the window title.
    /// </summary>
    public string Title { get; }

    /// <summary>
    ///     Gets what the dialog acts on: <c>12 repositories in Work, subgroups included</c>.
    /// </summary>
    public string ScopeText { get; }

    /// <summary>
    ///     Gets how many repositories the dialog reads.
    /// </summary>
    public int TotalCount => _repos.Count;

    /// <summary>
    ///     Gets how many repositories of the current load have been read (successfully or not).
    /// </summary>
    public int LoadedCount => Volatile.Read(ref _loadedCount);

    /// <summary>
    ///     Gets a value indicating whether the repositories are being read, so the dialog shows its
    ///     progress and the switch cannot be chosen yet.
    /// </summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetField(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(ProgressText));
                OnPropertyChanged(nameof(EmptyText));
                OnPropertyChanged(nameof(HasEmptyText));
                RaiseCanSwitchChanged();
            }
        }
    }

    /// <summary>
    ///     Gets the progress of the load: <c>Reading branches... (5 of 12)</c>, or
    ///     <c>Fetching and reading branches... (5 of 12)</c>; empty when no load runs.
    /// </summary>
    public string ProgressText
    {
        get
        {
            if (!_isLoading)
            {
                return string.Empty;
            }

            var what = _fetchFirst ? "Fetching and reading branches" : "Reading branches";
            return $"{what}... ({LoadedCount} of {TotalCount})";
        }
    }

    /// <summary>
    ///     Gets or sets a value indicating whether every remote of every repository is fetched before its
    ///     branches are read, so branches pushed since the last fetch are listed. Off by default (a fetch
    ///     talks to the remotes and may ask for a sign-in). Changing it reads every repository again.
    /// </summary>
    public bool FetchFirst
    {
        get => _fetchFirst;
        set
        {
            if (SetField(ref _fetchFirst, value) && _lifetime is { } lifetime && !_isCompleted)
            {
                LoadTask = LoadAsync(lifetime);
            }
        }
    }

    /// <summary>
    ///     Gets the load started by the last change of <see cref="FetchFirst"/>, so a test can wait for
    ///     it; a completed task until then.
    /// </summary>
    internal Task LoadTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    ///     Gets or sets the text the list is filtered by: a branch is listed when its name contains the
    ///     text, ignoring letter case; blank lists everything.
    /// </summary>
    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetField(ref _filterText, value ?? string.Empty))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>
    ///     Gets the rows shown: the branches that match <see cref="FilterText"/>, the ones in every
    ///     repository first.
    /// </summary>
    public IReadOnlyList<GroupBranchItemViewModel> Items
    {
        get => _items;
        private set
        {
            if (SetField(ref _items, value))
            {
                OnPropertyChanged(nameof(EmptyText));
                OnPropertyChanged(nameof(HasEmptyText));
            }
        }
    }

    /// <summary>
    ///     Gets or sets the row the user selected, or <see langword="null"/> for none.
    /// </summary>
    public GroupBranchItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetField(ref _selectedItem, value))
            {
                RaiseCanSwitchChanged();
            }
        }
    }

    /// <summary>
    ///     Gets the sentence shown in place of an empty list - no repository could be read, the
    ///     repositories have no branches, or none matches the filter - or <see langword="null"/> while
    ///     loading and when rows are listed.
    /// </summary>
    public string? EmptyText
    {
        get
        {
            if (_isLoading || _items.Count > 0)
            {
                return null;
            }

            if (_results.All(repo => repo.Snapshot is null))
            {
                return "No repository could be read.";
            }

            return _allItems.Count == 0 ? "The repositories have no branches yet." : "No branch matches the filter.";
        }
    }

    /// <summary>
    ///     Gets a value indicating whether <see cref="EmptyText"/> has a sentence.
    /// </summary>
    public bool HasEmptyText => EmptyText is not null;

    /// <summary>
    ///     Gets what the user should know about the repositories, one line each: those with uncommitted
    ///     changes (skipped by the switch), those that could not be read, and fetches that failed; or
    ///     <see langword="null"/> when there is nothing to say.
    /// </summary>
    public string? NotesText
    {
        get => _notesText;
        private set
        {
            if (SetField(ref _notesText, value))
            {
                OnPropertyChanged(nameof(HasNotes));
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether <see cref="NotesText"/> has text.
    /// </summary>
    public bool HasNotes => _notesText is not null;

    /// <summary>
    ///     Gets the hint under the list: what switching to the selected branch would do
    ///     (<c>Switches 7 repositories, 2 already on it, skips 3.</c>), or where the branches come from
    ///     while none is selected.
    /// </summary>
    public string HintText
    {
        get
        {
            if (_selectedItem is not { Preview: var preview })
            {
                return Hint;
            }

            if (!preview.HasWork)
            {
                return $"Nothing to switch: every repository is on '{preview.BranchName}' already or is skipped.";
            }

            var text = $"Switches {GroupBranchCoverage.CountRepositories(preview.ToSwitch)}";
            if (preview.AlreadyOn > 0)
            {
                text += $", {preview.AlreadyOn} already on it";
            }

            return preview.SkipCount > 0 ? $"{text}, skips {preview.SkipCount}." : $"{text}.";
        }
    }

    /// <summary>
    ///     Gets a value indicating whether the repositories have been read and a branch that would switch
    ///     at least one of them is selected.
    /// </summary>
    public bool CanSwitch => !_isLoading && _selectedItem is { CanSwitch: true };

    /// <summary>
    ///     Gets the command that ends the dialog with the selected branch - after a question when the
    ///     branch is not in every repository; available while <see cref="CanSwitch"/>.
    /// </summary>
    public RelayCommand SwitchCommand { get; }

    /// <summary>
    ///     Gets the command that closes the dialog without a choice.
    /// </summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>
    ///     Raised once when the dialog ends: with the chosen branch name, or <see langword="null"/> when
    ///     canceled.
    /// </summary>
    public event EventHandler<string?>? Completed;

    /// <summary>
    ///     Raised when the chosen branch is not in every repository that was read, with the question to
    ///     ask (for example <c>Switch 7 repositories to 'feature' and skip 5?</c>); the view asks it and
    ///     calls <see cref="ConfirmSwitch"/> only when the user agrees.
    /// </summary>
    public event EventHandler<string>? ConfirmationRequested;

    /// <summary>
    ///     Reads every repository of the group, at once, and lists the branch names they share; a
    ///     repository whose read fails is named in <see cref="NotesText"/> instead of failing the load.
    /// </summary>
    /// <remarks>
    ///     A load already in progress is canceled first, and a load that was superseded or canceled shows
    ///     nothing. The selection is kept when its branch is still listed. The reads honor
    ///     <see cref="FetchFirst"/> as it was when the load started.
    /// </remarks>
    /// <param name="dialogLifetime">Signaled when the dialog closes: stops the reads (a fetch is killed)
    ///     and keeps for the loads that follow a change of <see cref="FetchFirst"/>.</param>
    /// <returns>A task that completes when the branches are listed, or the load was superseded or
    ///     canceled. Never faults for a repository's failure, nor for a cancellation.</returns>
    public async Task LoadAsync(CancellationToken dialogLifetime)
    {
        if (_isCompleted)
        {
            return;
        }

        // A new load replaces the one in progress, whose answer would describe the other setting
        _lifetime = dialogLifetime;
        CancelLoad();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(dialogLifetime);
        _loadCancellation = cancellation;
        var generation = ++_loadGeneration;
        var fetchFirst = _fetchFirst;
        Interlocked.Exchange(ref _loadedCount, 0);
        OnPropertyChanged(nameof(LoadedCount));
        IsLoading = true;
        OnPropertyChanged(nameof(ProgressText));
        try
        {
            // Every repository is asked at once; the cards' queue bounds how many git processes run
            var results = await Task.WhenAll(
                _repos.Select(repo => ReadRepoAsync(repo, fetchFirst, generation, cancellation.Token)));
            if (generation == _loadGeneration && !cancellation.IsCancellationRequested)
            {
                ShowResults(results);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer load, or the dialog closed: nothing is left to show
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                _loadCancellation = null;
                IsLoading = false;
            }
        }
    }

    /// <summary>
    ///     Chooses a branch at once: selects the row and switches to it, as a double-click or Enter on the
    ///     row does (asking first when the branch is not in every repository).
    /// </summary>
    /// <param name="item">The row to choose. Must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is
    ///     <see langword="null"/>.</exception>
    public void Confirm(GroupBranchItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        SelectedItem = item;
        Switch();
    }

    /// <summary>
    ///     Ends the dialog with the branch the user was asked about, once they agreed to skip the
    ///     repositories that lack it. Does nothing when no question was asked.
    /// </summary>
    public void ConfirmSwitch()
    {
        if (_pendingConfirmation is { } item)
        {
            _pendingConfirmation = null;
            Complete(item.Name);
        }
    }

    /// <summary>
    ///     Ends the dialog without a choice and stops the reads. Safe to call more than once and after the
    ///     dialog ended (the window closes by any route through here, and listeners must not be told
    ///     twice).
    /// </summary>
    public void Cancel()
    {
        CancelLoad();
        Complete(null);
    }

    /// <summary>
    ///     Reads one repository, turning a failure into a read problem and counting it as read.
    /// </summary>
    /// <param name="repo">The repository.</param>
    /// <param name="fetchFirst">Whether to fetch first.</param>
    /// <param name="generation">The load this read belongs to; a superseded load's reads are not
    ///     counted.</param>
    /// <param name="token">Cancels the read.</param>
    /// <returns>What the read found.</returns>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> was
    ///     signaled.</exception>
    private async Task<GroupRepoBranches> ReadRepoAsync(
        GroupBranchRepo repo, bool fetchFirst, int generation, CancellationToken token)
    {
        GroupRepoBranches result;
        try
        {
            result = new GroupRepoBranches(repo.RepoName, await repo.ReadAsync(fetchFirst, token), null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            result = new GroupRepoBranches(repo.RepoName, null, SecretRedactor.SafeMessage(ex));
        }

        // Counted however it ended, so the progress reaches the total
        if (generation == _loadGeneration)
        {
            Interlocked.Increment(ref _loadedCount);
            OnPropertyChanged(nameof(LoadedCount));
            OnPropertyChanged(nameof(ProgressText));
        }

        return result;
    }

    /// <summary>
    ///     Lists what a load found: the rows, the notes, and the selection when its branch is still listed.
    /// </summary>
    /// <param name="results">What each repository's read found, in list order.</param>
    private void ShowResults(IReadOnlyList<GroupRepoBranches> results)
    {
        var selectedName = _selectedItem?.Name;
        _results = results;
        _allItems =
        [
            .. GroupBranchCoverage.Aggregate(results)
                .Select(row => new GroupBranchItemViewModel(row, GroupBranchCoverage.Preview(results, row.Name)))
        ];
        NotesText = DescribeNotes(results);
        SelectedItem = null;
        ApplyFilter();
        SelectedItem = _items.FirstOrDefault(item => item.Name == selectedName) ?? _selectedItem;
    }

    /// <summary>
    ///     Words what the user should know about the repositories, one line each.
    /// </summary>
    /// <param name="results">What each repository's read found.</param>
    /// <returns>The notes, or <see langword="null"/> when there is nothing to say.</returns>
    private static string? DescribeNotes(IReadOnlyList<GroupRepoBranches> results)
    {
        var lines = new List<string>();

        // The switch skips these (except where one is on the chosen branch already, which it leaves as it is),
        // so the user learns it before choosing
        var dirty = results.Where(repo => repo.Snapshot is { IsWorkingTreeClean: false }).Select(repo => repo.RepoName).ToList();
        if (dirty.Count > 0)
        {
            lines.Add(
                $"{GroupBranchCoverage.CountRepositories(dirty.Count)} {(dirty.Count == 1 ? "has" : "have")} uncommitted " +
                $"changes and {(dirty.Count == 1 ? "is" : "are")} skipped unless already on the chosen branch: " +
                $"{GroupBranchCoverage.ListNames(dirty)}.");
        }

        // Each problem on its own line, so its reason can be read whole
        var problems = results.Select(DescribeProblem).OfType<string>().ToList();
        lines.AddRange(problems.Take(MaximumListedProblems));
        if (problems.Count > MaximumListedProblems)
        {
            lines.Add($"... and {problems.Count - MaximumListedProblems} more.");
        }

        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    /// <summary>
    ///     Words one repository's problem for <see cref="NotesText"/>: a read that failed, or a fetch that
    ///     failed before a read that worked.
    /// </summary>
    /// <param name="repo">What the repository's read found.</param>
    /// <returns>The line, or <see langword="null"/> when the repository had no problem.</returns>
    private static string? DescribeProblem(GroupRepoBranches repo)
    {
        if (repo.ReadProblem is not null)
        {
            return $"Could not read {repo.RepoName}: {repo.ReadProblem}";
        }

        return repo.Snapshot?.FetchProblem is { } fetchProblem ? $"{repo.RepoName}: {fetchProblem}" : null;
    }

    /// <summary>
    ///     Applies <see cref="FilterText"/> to the rows, keeping the selection when its row is still listed
    ///     and choosing the only branch that would switch a repository when the user has typed a filter.
    /// </summary>
    private void ApplyFilter()
    {
        var text = _filterText.Trim();
        Items = text.Length == 0
            ? _allItems
            : [.. _allItems.Where(item => item.Name.Contains(text, StringComparison.OrdinalIgnoreCase))];

        // A selection that is no longer listed is dropped; a filter that leaves exactly one branch to
        // switch to selects it, so typing a name and pressing Enter is enough
        if (_selectedItem is not null && !_items.Contains(_selectedItem))
        {
            SelectedItem = null;
        }

        if (_selectedItem is null && text.Length > 0)
        {
            var candidates = _items.Where(item => item.CanSwitch).Take(2).ToList();
            if (candidates.Count == 1)
            {
                SelectedItem = candidates[0];
            }
        }
    }

    /// <summary>
    ///     Ends the dialog with the selected branch, if it would switch a repository - asking first, through
    ///     <see cref="ConfirmationRequested"/>, when the branch is not in every repository.
    /// </summary>
    private void Switch()
    {
        if (!CanSwitch)
        {
            return;
        }

        var item = _selectedItem!;
        if (item.Preview.NeedsConfirmation)
        {
            _pendingConfirmation = item;
            ConfirmationRequested?.Invoke(this, item.Preview.ConfirmationText);
            return;
        }

        Complete(item.Name);
    }

    /// <summary>
    ///     Cancels the load in progress, if any.
    /// </summary>
    private void CancelLoad()
    {
        try
        {
            _loadCancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The load finished between the check and the cancel; nothing is left to stop
        }
    }

    /// <summary>
    ///     Tells the commands and the properties that depend on the selection and the loading state that
    ///     they changed.
    /// </summary>
    private void RaiseCanSwitchChanged()
    {
        OnPropertyChanged(nameof(CanSwitch));
        OnPropertyChanged(nameof(HintText));
        SwitchCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    ///     Raises <see cref="Completed"/> the first time only.
    /// </summary>
    /// <param name="result">The chosen branch name, or <see langword="null"/> when canceled.</param>
    private void Complete(string? result)
    {
        if (_isCompleted)
        {
            return;
        }

        _isCompleted = true;
        Completed?.Invoke(this, result);
    }
}
