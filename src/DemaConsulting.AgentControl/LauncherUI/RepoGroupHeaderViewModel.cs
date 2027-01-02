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

using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     Which kind of section of the main window's repo list a header introduces.
/// </summary>
internal enum RepoGroupKind
{
    /// <summary>
    ///     The built-in section of favorite repos, always first.
    /// </summary>
    Favorites,

    /// <summary>
    ///     One of the user's own groups.
    /// </summary>
    Group,

    /// <summary>
    ///     The built-in section of repos that belong to no group, always last.
    /// </summary>
    Ungrouped
}

/// <summary>
///     How many of the repos a section header counts need attention, by kind: the numbers the
///     header's status summary chips show.
/// </summary>
/// <remarks>
///     A plain value computed by the owning <see cref="MainWindowViewModel"/> and handed to
///     <see cref="RepoGroupHeaderViewModel.UpdateSummary"/>; one repo may be counted under more than
///     one kind (an upgradable repo whose last action failed counts as both). Immutable and therefore
///     safe to pass between threads.
/// </remarks>
/// <param name="UpgradesAvailable">The number of repos with a newer package version available.</param>
/// <param name="CommittedAgentFiles">The number of repos with agent files committed to source
///     control.</param>
/// <param name="Problems">The number of repos with a problem (missing folder, package source problem,
///     failed last action, Git not answering).</param>
internal readonly record struct RepoGroupStatusSummary(int UpgradesAvailable, int CommittedAgentFiles, int Problems)
{
    /// <summary>
    ///     Gets the summary of a section in which no repo needs attention (all counts 0).
    /// </summary>
    public static RepoGroupStatusSummary Empty => default;
}

/// <summary>
///     The collapsible header row that starts a section of the main window's repo list: the
///     section's name, how many repos match in it, how many of those need attention (the status
///     summary: upgrades available, committed agent files, problems), and (for the user's own groups) the group's
///     color, its place in the tree of groups inside groups, and the actions that add a repo to,
///     create a subgroup in, move, sort by name, color, rename or delete (keeping the contents or
///     together with them) the group, and that pull (Pull all), refresh (Refresh) or switch the branch
///     of (Switch branch) every repo of the group, its subgroups and every other selected group.
/// </summary>
/// <remarks>
///     Headers sit among the repo cards in <see cref="MainWindowViewModel.DisplayedItems"/>. The
///     owning <see cref="MainWindowViewModel"/> keeps one instance per section and updates its
///     <see cref="Count"/>, collapsed state, tree place (<see cref="UpdatePlace"/>), color
///     (<see cref="UpdateColor"/>), move availability (<see cref="UpdateOrder"/>), sort availability
///     (<see cref="UpdateSort"/>), whether the group has contents (<see cref="UpdateContents"/>)
///     and its status summary (<see cref="UpdateSummary"/>) in place (so a header keeps keyboard focus when it is toggled), and handles the request
///     events; the actions that need a dialog are forwarded to the window. A group nested deeper
///     than <see cref="MaxIndentedDepth"/> levels is drawn no further in (its depth in the data is
///     not limited), and its accessible name still says which group it is inside. Not
///     thread-safe; used on the UI thread only.
/// </remarks>
internal sealed class RepoGroupHeaderViewModel : ViewModelBase
{
    /// <summary>Backing field for <see cref="Count"/>.</summary>
    private int _count;

    /// <summary>Backing field for <see cref="DirectCount"/>.</summary>
    private int _directCount;

    /// <summary>Backing field for <see cref="Depth"/>.</summary>
    private int _depth;

    /// <summary>Backing field for <see cref="ParentName"/>.</summary>
    private string? _parentName;

    /// <summary>Backing field for <see cref="HasContents"/>.</summary>
    private bool _hasContents;

    /// <summary>Backing field for <see cref="IsCollapsed"/>.</summary>
    private bool _isCollapsed;

    /// <summary>Backing field for <see cref="IsToggleEnabled"/>.</summary>
    private bool _isToggleEnabled = true;

    /// <summary>Backing field for <see cref="ColorName"/>.</summary>
    private string? _colorName;

    /// <summary>Why "Move up" is unavailable now, or <see langword="null"/> when it is available.</summary>
    private string? _moveUpDisabledReason = NotMovableReason;

    /// <summary>Why "Move down" is unavailable now, or <see langword="null"/> when it is available.</summary>
    private string? _moveDownDisabledReason = NotMovableReason;

    /// <summary>Why "Sort by name" is unavailable now, or <see langword="null"/> when it is available.</summary>
    private string? _sortDisabledReason = NotSortableReason;

    /// <summary>
    ///     The explanation of a disabled Sort by name item before the owning view model has said where
    ///     the group stands (a header that is not in the list yet has nothing to sort).
    /// </summary>
    private const string NotSortableReason = "This section cannot be sorted.";

    /// <summary>
    ///     The explanation of a disabled Move item before the owning view model has said where the
    ///     group stands (a header that is not in the list yet cannot be moved).
    /// </summary>
    private const string NotMovableReason = "This section cannot be moved.";

    /// <summary>
    ///     Initializes a new header.
    /// </summary>
    /// <param name="kind">Which kind of section the header introduces.</param>
    /// <param name="name">The section's display name: the user's group name, or the built-in
    ///     <see cref="RepoGroupName.FavoritesName"/> / <see cref="RepoGroupName.UngroupedName"/>.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or blank.</exception>
    public RepoGroupHeaderViewModel(RepoGroupKind kind, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Kind = kind;
        Name = name;
        ToggleCommand = new RelayCommand(
            () => ToggleRequested?.Invoke(this, EventArgs.Empty), () => IsToggleEnabled);
        RenameCommand = new RelayCommand(() => RenameRequested?.Invoke(this, EventArgs.Empty));
        AddRepoCommand = new RelayCommand(() => AddRepoRequested?.Invoke(this, EventArgs.Empty));
        NewSubgroupCommand = new RelayCommand(() => NewSubgroupRequested?.Invoke(this, EventArgs.Empty));
        RemoveGroupCommand = new RelayCommand(() => RemoveGroupRequested?.Invoke(this, EventArgs.Empty));
        PullAllCommand = new RelayCommand(() => PullAllRequested?.Invoke(this, EventArgs.Empty), () => _count > 0);
        RefreshAllCommand = new RelayCommand(() => RefreshAllRequested?.Invoke(this, EventArgs.Empty), () => _count > 0);
        SwitchBranchAllCommand = new RelayCommand(
            () => SwitchBranchAllRequested?.Invoke(this, EventArgs.Empty), () => _count > 0);
        RemoveGroupWithContentsCommand = new RelayCommand(
            () => RemoveGroupWithContentsRequested?.Invoke(this, EventArgs.Empty), () => _hasContents);
        MoveUpCommand = new RelayCommand(
            () => MoveRequested?.Invoke(this, RepoGroupMove.Up), () => _moveUpDisabledReason is null);
        MoveDownCommand = new RelayCommand(
            () => MoveRequested?.Invoke(this, RepoGroupMove.Down), () => _moveDownDisabledReason is null);
        SortByNameCommand = new RelayCommand(
            () => SortByNameRequested?.Invoke(this, EventArgs.Empty), () => _sortDisabledReason is null);
    }

    /// <summary>
    ///     Gets which kind of section this header introduces.
    /// </summary>
    public RepoGroupKind Kind { get; }

    /// <summary>
    ///     Gets the section's display name; also the key under which its collapsed state is stored.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     Gets a value indicating whether this is the built-in favorites section.
    /// </summary>
    public bool IsFavoritesSection => Kind == RepoGroupKind.Favorites;

    /// <summary>
    ///     Gets a value indicating whether this is one of the user's own groups, whose header offers
    ///     the rename and remove actions.
    /// </summary>
    public bool IsUserGroup => Kind == RepoGroupKind.Group;

    /// <summary>
    ///     Gets a value indicating whether this is the built-in section of repos in no group.
    /// </summary>
    public bool IsUngroupedSection => Kind == RepoGroupKind.Ungrouped;

    /// <summary>
    ///     Gets the number of repos in the section that match the current filter (all of its repos
    ///     when there is no filter), whether or not the section is collapsed. For a group this
    ///     includes the repos in the groups inside it, however deeply. Set through <see cref="Update"/>.
    /// </summary>
    public int Count => _count;

    /// <summary>
    ///     Gets the number of repos listed directly under this section (those in a group inside it are
    ///     not counted); equal to <see cref="Count"/> for a group with no group inside it and for the
    ///     built-in sections. Set through <see cref="Update"/>.
    /// </summary>
    public int DirectCount => _directCount;

    /// <summary>
    ///     Gets how many groups this section is inside: 0 for a top-level group and for the built-in
    ///     sections.
    /// </summary>
    public int Depth
    {
        get => _depth;
        private set
        {
            if (SetField(ref _depth, value))
            {
                OnPropertyChanged(nameof(IndentWidth));
            }
        }
    }

    /// <summary>
    ///     Gets the name of the group this group is inside, or <see langword="null"/> for a top-level
    ///     group and for the built-in sections.
    /// </summary>
    public string? ParentName
    {
        get => _parentName;
        private set
        {
            if (SetField(ref _parentName, value))
            {
                OnPropertyChanged(nameof(HasParent));
                OnPropertyChanged(nameof(AccessibleName));
                OnPropertyChanged(nameof(RemoveGroupTooltip));
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether this group is inside another group.
    /// </summary>
    public bool HasParent => _parentName is not null;

    /// <summary>
    ///     Gets how far the header is indented from the left edge of the list, in device-independent
    ///     pixels: <see cref="IndentPerLevel"/> for each level the group is inside, up to
    ///     <see cref="MaxIndentedDepth"/> levels (a deeper group is shown as deep as that, so the
    ///     header can never be pushed out of view; its depth in the data is not limited).
    /// </summary>
    public double IndentWidth => GetIndentWidth(Depth);

    /// <summary>
    ///     The indent for each level a group is inside, in device-independent pixels.
    /// </summary>
    public const double IndentPerLevel = 20;

    /// <summary>
    ///     The deepest level that is indented further; deeper groups are drawn at this level.
    /// </summary>
    public const int MaxIndentedDepth = 8;

    /// <summary>
    ///     Gets the indent for a depth, shared by the headers and the repo cards under them so a group
    ///     and its repos line up.
    /// </summary>
    /// <param name="depth">How many groups the row is inside; a negative depth counts as 0.</param>
    /// <returns>The indent in device-independent pixels.</returns>
    public static double GetIndentWidth(int depth) => Math.Clamp(depth, 0, MaxIndentedDepth) * IndentPerLevel;

    /// <summary>
    ///     Gets a value indicating whether the section's cards are hidden. Never
    ///     <see langword="true"/> while a filter is active: a filter shows every match. Set through
    ///     <see cref="Update"/>.
    /// </summary>
    public bool IsCollapsed => _isCollapsed;

    /// <summary>
    ///     Gets a value indicating whether the section's cards are shown (the opposite of
    ///     <see cref="IsCollapsed"/>), for the view's expanded-chevron binding.
    /// </summary>
    public bool IsExpanded => !_isCollapsed;

    /// <summary>
    ///     Gets a value indicating whether the user can collapse or expand the section now. False
    ///     while a filter is active, because the filter shows every match regardless. Set through
    ///     <see cref="Update"/>.
    /// </summary>
    public bool IsToggleEnabled => _isToggleEnabled;

    /// <summary>
    ///     Gets the header's accessible name, which says the section, how many repos it has and
    ///     whether it is collapsed, so a screen reader (and a UI test) needs no other context. A group
    ///     that is inside another group says which one, so nested groups are told apart. When some of
    ///     the repos need attention, the sentences of <see cref="StatusSummaryText"/> follow, so the
    ///     summary the chips show is heard too; otherwise nothing is added.
    /// </summary>
    public string AccessibleName =>
        $"{Name}, {Count} {(Count == 1 ? "repo" : "repos")}, {(IsCollapsed ? "collapsed" : "expanded")}" +
        (_parentName is null ? string.Empty : $", inside {_parentName}") +
        (StatusSummaryText.Length == 0 ? string.Empty : $", {StatusSummaryText}");

    /// <summary>Backing field for <see cref="UpgradeAvailableCount"/>.</summary>
    private int _upgradeAvailableCount;

    /// <summary>Backing field for <see cref="CommittedAgentFilesCount"/>.</summary>
    private int _committedAgentFilesCount;

    /// <summary>Backing field for <see cref="ProblemCount"/>.</summary>
    private int _problemCount;

    /// <summary>
    ///     Gets how many of the repos the header counts (see <see cref="Count"/>) have a newer
    ///     package version available; never negative. Set through <see cref="UpdateSummary"/>.
    /// </summary>
    public int UpgradeAvailableCount => _upgradeAvailableCount;

    /// <summary>
    ///     Gets how many of the repos the header counts have agent files committed to source control;
    ///     never negative. Set through <see cref="UpdateSummary"/>.
    /// </summary>
    public int CommittedAgentFilesCount => _committedAgentFilesCount;

    /// <summary>
    ///     Gets how many of the repos the header counts have a problem; never negative. Set through
    ///     <see cref="UpdateSummary"/>.
    /// </summary>
    public int ProblemCount => _problemCount;

    /// <summary>
    ///     Gets a value indicating whether any counted repo has an upgrade available, which shows the
    ///     header's upgrade chip.
    /// </summary>
    public bool HasUpgradesAvailable => _upgradeAvailableCount > 0;

    /// <summary>
    ///     Gets a value indicating whether any counted repo has committed agent files, which shows the
    ///     header's committed agent files chip.
    /// </summary>
    public bool HasCommittedAgentFiles => _committedAgentFilesCount > 0;

    /// <summary>
    ///     Gets a value indicating whether any counted repo has a problem, which shows the header's
    ///     problem chip.
    /// </summary>
    public bool HasProblems => _problemCount > 0;

    /// <summary>
    ///     Gets the upgrade chip's tooltip and accessible name, <c>1 repo has an upgrade available</c>
    ///     or <c>3 repos have upgrades available</c>, or <see langword="null"/> when no counted repo has
    ///     one (the chip is hidden then).
    /// </summary>
    public string? UpgradeSummaryText => _upgradeAvailableCount switch
    {
        <= 0 => null,
        1 => "1 repo has an upgrade available",
        var n => $"{n} repos have upgrades available"
    };

    /// <summary>
    ///     Gets the committed agent files chip's tooltip and accessible name, <c>1 repo has committed
    ///     agent files</c> or <c>3 repos have committed agent files</c>, or <see langword="null"/> when no
    ///     counted repo has them (the chip is hidden then).
    /// </summary>
    public string? CommittedAgentFilesSummaryText => _committedAgentFilesCount switch
    {
        <= 0 => null,
        1 => "1 repo has committed agent files",
        var n => $"{n} repos have committed agent files"
    };

    /// <summary>
    ///     Gets the problem chip's tooltip and accessible name, <c>1 repo has a problem</c> or
    ///     <c>3 repos have problems</c>, or <see langword="null"/> when no counted repo has one (the chip
    ///     is hidden then).
    /// </summary>
    public string? ProblemSummaryText => _problemCount switch
    {
        <= 0 => null,
        1 => "1 repo has a problem",
        var n => $"{n} repos have problems"
    };

    /// <summary>
    ///     Gets the whole status summary in words: the sentences of the counts above zero in the fixed
    ///     order upgrades, committed agent files, problems, separated by <c>", "</c>; an empty string
    ///     when no counted repo needs attention.
    /// </summary>
    public string StatusSummaryText =>
        string.Join(
            ", ",
            new[] { UpgradeSummaryText, CommittedAgentFilesSummaryText, ProblemSummaryText }.OfType<string>());

    /// <summary>
    ///     Brings the header's status summary up to date: how many of the repos it counts have an
    ///     upgrade available, committed agent files, or a problem.
    /// </summary>
    /// <remarks>
    ///     Updates this instance in place and announces only the values that changed (the counts, the
    ///     chip visibility and sentences, <see cref="StatusSummaryText"/> and
    ///     <see cref="AccessibleName"/>), so the owner may call it as often as it likes; an unchanged
    ///     summary raises nothing. All three counts are installed before any notification is raised,
    ///     and the combined <see cref="StatusSummaryText"/> and <see cref="AccessibleName"/> are
    ///     announced once however many counts changed, so a bound screen reader never hears a partial
    ///     summary that was never the real one. Applies to every kind of section. Not thread-safe; call
    ///     it on the UI thread (or under the owner's lock when there is no UI thread).
    /// </remarks>
    /// <param name="summary">The counts; a negative count (which the owner never produces) is treated
    ///     as 0.</param>
    public void UpdateSummary(RepoGroupStatusSummary summary)
    {
        // Normalize the counts and work out which of them changed before touching any state
        var upgrades = Math.Max(summary.UpgradesAvailable, 0);
        var committed = Math.Max(summary.CommittedAgentFiles, 0);
        var problems = Math.Max(summary.Problems, 0);
        var upgradesChanged = upgrades != _upgradeAvailableCount;
        var committedChanged = committed != _committedAgentFilesCount;
        var problemsChanged = problems != _problemCount;

        // Install the complete summary first, so every handler below reads the final state
        _upgradeAvailableCount = upgrades;
        _committedAgentFilesCount = committed;
        _problemCount = problems;

        // Announce each changed count together with its chip's visibility and sentence
        if (upgradesChanged)
        {
            OnPropertyChanged(nameof(UpgradeAvailableCount));
            OnPropertyChanged(nameof(HasUpgradesAvailable));
            OnPropertyChanged(nameof(UpgradeSummaryText));
        }

        if (committedChanged)
        {
            OnPropertyChanged(nameof(CommittedAgentFilesCount));
            OnPropertyChanged(nameof(HasCommittedAgentFiles));
            OnPropertyChanged(nameof(CommittedAgentFilesSummaryText));
        }

        if (problemsChanged)
        {
            OnPropertyChanged(nameof(ProblemCount));
            OnPropertyChanged(nameof(HasProblems));
            OnPropertyChanged(nameof(ProblemSummaryText));
        }

        // Announce the values that combine all three counts once, and only when something changed
        if (upgradesChanged || committedChanged || problemsChanged)
        {
            OnPropertyChanged(nameof(StatusSummaryText));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>
    ///     Gets the tooltip of the collapse toggle.
    /// </summary>
    public string ToggleTooltip
    {
        get
        {
            if (!IsToggleEnabled)
            {
                return "Groups stay expanded while a filter is active, so no match is hidden.";
            }

            return IsCollapsed ? $"Expand {Name}" : $"Collapse {Name}";
        }
    }

    /// <summary>
    ///     Gets the tooltip of the repo count; for a group with a group inside it, it also says how many
    ///     of the repos are directly in the group.
    /// </summary>
    public string CountTooltip =>
        (Count == 1 ? "1 repo" : $"{Count} repos") +
        (DirectCount == Count ? string.Empty : $" ({DirectCount} directly in this group)");

    /// <summary>
    ///     Gets the command that collapses or expands the section; it raises
    ///     <see cref="ToggleRequested"/>.
    /// </summary>
    public RelayCommand ToggleCommand { get; }

    /// <summary>
    ///     Gets the command that asks to add a repository straight into this group; it raises
    ///     <see cref="AddRepoRequested"/>. Offered for the user's own groups only.
    /// </summary>
    public RelayCommand AddRepoCommand { get; }

    /// <summary>
    ///     Gets the command that asks to create a new group inside this group; it raises
    ///     <see cref="NewSubgroupRequested"/>. Offered for the user's own groups only.
    /// </summary>
    public RelayCommand NewSubgroupCommand { get; }

    /// <summary>
    ///     Gets the command that asks to rename the group; it raises <see cref="RenameRequested"/>.
    ///     Offered for the user's own groups only.
    /// </summary>
    public RelayCommand RenameCommand { get; }

    /// <summary>
    ///     Gets the command that asks to pull every repo of the group, the groups inside it included
    ///     (and of every selected group when this one is one of several); it raises
    ///     <see cref="PullAllRequested"/>. Available while the group has a repo.
    /// </summary>
    public RelayCommand PullAllCommand { get; }

    /// <summary>
    ///     Gets the command that asks to refresh every repo of the group, the groups inside it included
    ///     (and of every selected group when this one is one of several), the same way each card's own
    ///     Refresh does; it raises <see cref="RefreshAllRequested"/>. Available while the group has a repo,
    ///     the same rule as <see cref="PullAllCommand"/>, because there is nothing to refresh otherwise.
    /// </summary>
    public RelayCommand RefreshAllCommand { get; }

    /// <summary>
    ///     Gets the command that asks to switch every repo of the group, the groups inside it included (and
    ///     of every selected group when this one is one of several), to a branch the user chooses in the
    ///     group branch dialog; it raises <see cref="SwitchBranchAllRequested"/>. Available while the group
    ///     has a repo, the same rule as <see cref="PullAllCommand"/>, because there is nothing to switch
    ///     otherwise.
    /// </summary>
    public RelayCommand SwitchBranchAllCommand { get; }

    /// <summary>
    ///     Gets the command that asks to remove the group, leaving its repos ungrouped; it raises
    ///     <see cref="RemoveGroupRequested"/>. Offered for the user's own groups only.
    /// </summary>
    public RelayCommand RemoveGroupCommand { get; }

    /// <summary>
    ///     Gets the command that asks to delete the group together with its repos and the groups inside
    ///     it; it raises <see cref="RemoveGroupWithContentsRequested"/>. Offered for the user's own groups
    ///     that have contents only (see <see cref="HasContents"/>).
    /// </summary>
    public RelayCommand RemoveGroupWithContentsCommand { get; }

    /// <summary>
    ///     Gets a value indicating whether the group has a repo (a favorite too) or a group inside it, so
    ///     that deleting it has contents to keep or to delete as well; the menu then offers both ways of
    ///     deleting, otherwise one plain delete. Always <see langword="false"/> for Favorites and
    ///     Ungrouped.
    /// </summary>
    public bool HasContents
    {
        get => _hasContents;
        private set
        {
            if (SetField(ref _hasContents, value))
            {
                OnPropertyChanged(nameof(RemoveGroupText));
                OnPropertyChanged(nameof(RemoveGroupTooltip));
                RemoveGroupWithContentsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    ///     Gets the text of the delete item that keeps what is in the group: <c>Delete group, keep
    ///     contents</c>, or just <c>Delete group</c> for a group with nothing in it.
    /// </summary>
    public string RemoveGroupText => _hasContents ? "Delete group, keep contents" : "Delete group";

    /// <summary>
    ///     Gets the tooltip of the delete item that keeps what is in the group: where its repos and
    ///     subgroups go - into the group this one is inside, or, for a top-level group, the repos
    ///     become ungrouped and the subgroups become top-level groups.
    /// </summary>
    public string RemoveGroupTooltip
    {
        get
        {
            if (!_hasContents)
            {
                return "Delete this group; it has no repos or subgroups";
            }

            return HasParent
                ? "Delete this group but keep its repos and subgroups: they stay in the list, in the group this one is inside"
                : "Delete this group but keep its repos and subgroups: its repos stay in the list, ungrouped, and its subgroups become top-level groups";
        }
    }

    /// <summary>
    ///     Raised when the user asks to collapse or expand the section.
    /// </summary>
    public event EventHandler? ToggleRequested;

    /// <summary>
    ///     Raised when the user asks to add a repository to the group; the window shows the folder
    ///     picker and adds the chosen folder to this group.
    /// </summary>
    public event EventHandler? AddRepoRequested;

    /// <summary>
    ///     Raised when the user asks to create a group inside this group; the window shows the name
    ///     prompt.
    /// </summary>
    public event EventHandler? NewSubgroupRequested;

    /// <summary>
    ///     Raised when the user asks to rename the group; the window shows the name prompt.
    /// </summary>
    public event EventHandler? RenameRequested;

    /// <summary>
    ///     Raised when the user asks to pull all the repos of the group; the
    ///     <see cref="MainWindowViewModel"/> pulls them.
    /// </summary>
    public event EventHandler? PullAllRequested;

    /// <summary>
    ///     Raised when the user asks to refresh all the repos of the group; the
    ///     <see cref="MainWindowViewModel"/> refreshes them.
    /// </summary>
    public event EventHandler? RefreshAllRequested;

    /// <summary>
    ///     Raised when the user asks to switch all the repos of the group to a branch; the
    ///     <see cref="MainWindowViewModel"/> has the window show the group branch dialog.
    /// </summary>
    public event EventHandler? SwitchBranchAllRequested;

    /// <summary>
    ///     Raised when the user asks to remove the group; the window confirms first.
    /// </summary>
    public event EventHandler? RemoveGroupRequested;

    /// <summary>
    ///     Raised when the user asks to delete the group together with its contents; the window confirms
    ///     first.
    /// </summary>
    public event EventHandler? RemoveGroupWithContentsRequested;

    /// <summary>
    ///     Brings what the header knows about the group's contents up to date.
    /// </summary>
    /// <param name="hasContents">Whether the group has a repo (a favorite too) or a group inside it.
    ///     Ignored (no contents) for Favorites and Ungrouped.</param>
    public void UpdateContents(bool hasContents) => HasContents = IsUserGroup && hasContents;

    /// <summary>
    ///     Gets the command that asks to move the group one place up; it raises
    ///     <see cref="MoveRequested"/> with <see cref="RepoGroupMove.Up"/>. Available only when
    ///     <see cref="UpdateOrder"/> said so (never for Favorites or Ungrouped).
    /// </summary>
    public RelayCommand MoveUpCommand { get; }

    /// <summary>
    ///     Gets the command that asks to move the group one place down; it raises
    ///     <see cref="MoveRequested"/> with <see cref="RepoGroupMove.Down"/>. Available only when
    ///     <see cref="UpdateOrder"/> said so (never for Favorites or Ungrouped).
    /// </summary>
    public RelayCommand MoveDownCommand { get; }

    /// <summary>
    ///     Gets the tooltip of the "Move up" item: what it does, or why it is unavailable now.
    /// </summary>
    public string MoveUpTooltip => _moveUpDisabledReason ?? "Move this group one place up among its sibling groups";

    /// <summary>
    ///     Gets the tooltip of the "Move down" item: what it does, or why it is unavailable now.
    /// </summary>
    public string MoveDownTooltip => _moveDownDisabledReason ?? "Move this group one place down among its sibling groups";

    /// <summary>
    ///     Raised when the user asks to move the group up or down; the owning view model moves it.
    /// </summary>
    public event EventHandler<RepoGroupMove>? MoveRequested;

    /// <summary>
    ///     Gets the command that asks to sort the repos listed directly under the group by name; it
    ///     raises <see cref="SortByNameRequested"/>. Available only when <see cref="UpdateSort"/> said so
    ///     (never for Favorites or Ungrouped).
    /// </summary>
    public RelayCommand SortByNameCommand { get; }

    /// <summary>
    ///     Gets the tooltip of the "Sort by name" item: what it does, or why it is unavailable now.
    /// </summary>
    public string SortByNameTooltip =>
        _sortDisabledReason ?? "Sort the repos in this group alphabetically by name (the repos in its subgroups are left as they are)";

    /// <summary>
    ///     Raised when the user asks to sort the group's repos by name; the owning view model sorts them.
    /// </summary>
    public event EventHandler? SortByNameRequested;

    /// <summary>
    ///     Brings the availability of "Sort by name" up to date.
    /// </summary>
    /// <param name="sortDisabledReason">Why the group's repos cannot be sorted now (shown as the item's
    ///     tooltip), or <see langword="null"/> when they can. Ignored for Favorites and Ungrouped,
    ///     which are never sorted.</param>
    public void UpdateSort(string? sortDisabledReason)
    {
        var reason = IsUserGroup ? sortDisabledReason : NotSortableReason;
        if (!string.Equals(reason, _sortDisabledReason, StringComparison.Ordinal))
        {
            _sortDisabledReason = reason;
            OnPropertyChanged(nameof(SortByNameTooltip));
            SortByNameCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>
    ///     Gets the name of the palette color the user chose for this group, or
    ///     <see langword="null"/> for none (always none for Favorites and Ungrouped).
    /// </summary>
    public string? ColorName
    {
        get => _colorName;
        private set
        {
            if (SetField(ref _colorName, value))
            {
                OnPropertyChanged(nameof(HasColor));
                OnPropertyChanged(nameof(ColorStyleClass));
                OnPropertyChanged(nameof(ColorHeading));
                OnPropertyChanged(nameof(ColorDescription));
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether the group has a color, which shows the accent bar on its
    ///     header.
    /// </summary>
    public bool HasColor => _colorName is not null;

    /// <summary>
    ///     Gets the style class (<c>groupAccent0</c>, <c>groupAccent1</c>, ...) that selects the
    ///     accent bar's theme-aware brush, or an empty string when the group has no color, so no color
    ///     value lives in the view model or the template.
    /// </summary>
    public string ColorStyleClass =>
        CardColorPalette.Find(_colorName) is { } color ? $"groupAccent{color.Index}" : string.Empty;

    /// <summary>
    ///     Gets the group palette's heading: <c>Group color: Teal</c>, or <c>Group color: None</c>, so
    ///     the chosen color is named in words in the palette itself.
    /// </summary>
    public string ColorHeading => $"Group color: {_colorName ?? "None"}";

    /// <summary>
    ///     Gets the accent bar's tooltip and accessible name, <c>Group color: Teal</c>, so the color is
    ///     never conveyed by color alone.
    /// </summary>
    public string ColorDescription => $"Group color: {_colorName ?? "None"}";

    /// <summary>
    ///     Brings the header's color up to date.
    /// </summary>
    /// <param name="colorName">The group's palette color name (letter case ignored), or
    ///     <see langword="null"/> for none. Ignored (no color) for Favorites and Ungrouped, which
    ///     cannot be colored, and for a name the palette does not know.</param>
    public void UpdateColor(string? colorName) =>
        ColorName = IsUserGroup ? CardColorPalette.Find(colorName)?.Name : null;

    /// <summary>
    ///     Brings the availability of "Move up" and "Move down" up to date.
    /// </summary>
    /// <param name="moveUpDisabledReason">Why the group cannot move up now (shown as the item's
    ///     tooltip), or <see langword="null"/> when it can. Ignored for Favorites and Ungrouped,
    ///     which never move.</param>
    /// <param name="moveDownDisabledReason">Why the group cannot move down now, or
    ///     <see langword="null"/> when it can. Ignored for Favorites and Ungrouped.</param>
    public void UpdateOrder(string? moveUpDisabledReason, string? moveDownDisabledReason)
    {
        var up = IsUserGroup ? moveUpDisabledReason : NotMovableReason;
        var down = IsUserGroup ? moveDownDisabledReason : NotMovableReason;
        if (!string.Equals(up, _moveUpDisabledReason, StringComparison.Ordinal))
        {
            _moveUpDisabledReason = up;
            OnPropertyChanged(nameof(MoveUpTooltip));
            MoveUpCommand.RaiseCanExecuteChanged();
        }

        if (!string.Equals(down, _moveDownDisabledReason, StringComparison.Ordinal))
        {
            _moveDownDisabledReason = down;
            OnPropertyChanged(nameof(MoveDownTooltip));
            MoveDownCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Backing field for <see cref="SelectionSize"/>.</summary>
    private int _selectionSize;

    /// <summary>
    ///     Gets how many groups are selected together with this one (this one included), or 0 when this group
    ///     is not selected; set by the owning <see cref="MainWindowViewModel"/> when the selection changes.
    ///     Favorites and Ungrouped are never selected, so it is always 0 for them.
    /// </summary>
    public int SelectionSize
    {
        get => _selectionSize;
        private set
        {
            if (SetField(ref _selectionSize, value))
            {
                OnPropertyChanged(nameof(IsSelected));
                OnPropertyChanged(nameof(MoveIntoMenuText));
                OnPropertyChanged(nameof(MoveIntoMenuTooltip));
                OnPropertyChanged(nameof(PullAllMenuText));
                OnPropertyChanged(nameof(RefreshAllMenuText));
                OnPropertyChanged(nameof(SwitchBranchAllMenuText));
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether this group is selected (alone or with other groups); the header's
    ///     check mark is shown for it, in addition to the selection state of its list row.
    /// </summary>
    public bool IsSelected => _selectionSize > 0;

    /// <summary>
    ///     Gets the text of the "Move into group" menu item: it says how many groups it moves when this group
    ///     is one of several selected, because the item (and the "New group..." and "Move to top level"
    ///     items in its submenu) then acts on all of them.
    /// </summary>
    public string MoveIntoMenuText => _selectionSize > 1 ? $"Move {_selectionSize} selected groups into group" : "Move into group";

    /// <summary>
    ///     Gets the tooltip of the "Move into group" menu item.
    /// </summary>
    public string MoveIntoMenuTooltip => _selectionSize > 1
        ? $"Put the {_selectionSize} selected groups inside another group, a new group or back at the top level, without dragging; a group selected inside another selected group moves with it"
        : "Put this group inside another group, a new group or back at the top level, without dragging";

    /// <summary>
    ///     Gets the text of the "Pull all" menu item: it says how many groups it pulls when this group is
    ///     one of several selected, because the item then acts on all of them.
    /// </summary>
    public string PullAllMenuText => _selectionSize > 1 ? $"Pull all in {_selectionSize} selected groups" : "Pull all";

    /// <summary>
    ///     Gets the tooltip of the "Pull all" menu item: what it does and what it leaves alone.
    /// </summary>
    public static string PullAllTooltip =>
        "Pull the current branch of every repo in the group and the groups inside it, fast-forward only. A repo with " +
        "uncommitted changes, no upstream branch, a detached HEAD or a branch that is not a fast-forward is skipped, " +
        "with the reason shown on its card.";

    /// <summary>
    ///     Gets the text of the "Refresh" menu item: it says how many groups it refreshes when this group is
    ///     one of several selected, because the item then acts on all of them.
    /// </summary>
    public string RefreshAllMenuText => _selectionSize > 1 ? $"Refresh {_selectionSize} selected groups" : "Refresh";

    /// <summary>
    ///     Gets the tooltip of the "Refresh" menu item: what it reads again and what it leaves alone.
    /// </summary>
    public static string RefreshAllTooltip =>
        "Refresh every repo in the group and the groups inside it: read each repo's branch, pin and working tree " +
        "again and check the package sources again for newer versions, reading each source once for the whole " +
        "group. A repo that is busy with another operation is skipped, with the reason shown on its card.";

    /// <summary>
    ///     Gets the text of the "Switch branch..." menu item: it says how many groups it switches when this
    ///     group is one of several selected, because the item then acts on all of them; the ellipsis says a
    ///     dialog opens first.
    /// </summary>
    public string SwitchBranchAllMenuText =>
        _selectionSize > 1 ? $"Switch branch in {_selectionSize} selected groups..." : "Switch branch...";

    /// <summary>
    ///     Gets the tooltip of the "Switch branch..." menu item: what it offers and what it leaves alone.
    /// </summary>
    public static string SwitchBranchAllTooltip =>
        "Switch every repo in the group and the groups inside it to a branch they share: the dialog reads each " +
        "repo's branches now and shows how many repos have each one. A repo with uncommitted changes, without the " +
        "branch, with the branch on several remotes but no local branch, or busy with another operation is skipped, with the reason shown on its card. Branches are never " +
        "created from scratch, forced or stashed.";

    /// <summary>
    ///     Records how many groups are selected together with this one.
    /// </summary>
    /// <param name="size">The number of selected groups when this group is selected, otherwise 0. Ignored (0)
    ///     for Favorites and Ungrouped, which cannot be selected.</param>
    internal void UpdateSelection(int size) => SelectionSize = IsUserGroup ? Math.Max(size, 0) : 0;

    /// <summary>
    ///     Gets the text that identifies this row to assistive technology: the list item that hosts
    ///     the header takes its accessible name from the row's text, which would otherwise be the
    ///     type's name.
    /// </summary>
    /// <returns><see cref="AccessibleName"/>.</returns>
    public override string ToString() => AccessibleName;

    /// <summary>
    ///     Brings the header up to date with the current list.
    /// </summary>
    /// <remarks>
    ///     Updates this instance in place and announces only the values that changed. The complete new
    ///     state is installed before any notification is raised, and each derived value
    ///     (<see cref="AccessibleName"/>, <see cref="CountTooltip"/>, <see cref="ToggleTooltip"/>) is
    ///     announced once however many of its inputs changed, so a bound screen reader never hears a
    ///     half-updated description. Not thread-safe; call it on the UI thread.
    /// </remarks>
    /// <param name="count">The number of repos in the section that match the filter (for a group, in
    ///     the group and all the groups inside it).</param>
    /// <param name="isCollapsed">Whether the section's cards are hidden.</param>
    /// <param name="isToggleEnabled">Whether the user can collapse or expand the section now.</param>
    /// <param name="directCount">The number of those repos listed directly under the section, or
    ///     <see langword="null"/> when that is all of them.</param>
    public void Update(int count, bool isCollapsed, bool isToggleEnabled, int? directCount = null)
    {
        // Work out which values changed before touching any state
        var direct = directCount ?? count;
        var countChanged = count != _count;
        var directCountChanged = direct != _directCount;
        var collapsedChanged = isCollapsed != _isCollapsed;
        var toggleEnabledChanged = isToggleEnabled != _isToggleEnabled;

        // Install the complete new state first, so every handler below reads the final state
        _count = count;
        _directCount = direct;
        _isCollapsed = isCollapsed;
        _isToggleEnabled = isToggleEnabled;

        // Announce each changed value together with what depends on it alone
        if (countChanged)
        {
            OnPropertyChanged(nameof(Count));
            PullAllCommand.RaiseCanExecuteChanged();
            RefreshAllCommand.RaiseCanExecuteChanged();
            SwitchBranchAllCommand.RaiseCanExecuteChanged();
        }

        if (directCountChanged)
        {
            OnPropertyChanged(nameof(DirectCount));
        }

        if (collapsedChanged)
        {
            OnPropertyChanged(nameof(IsCollapsed));
            OnPropertyChanged(nameof(IsExpanded));
        }

        if (toggleEnabledChanged)
        {
            OnPropertyChanged(nameof(IsToggleEnabled));
            ToggleCommand.RaiseCanExecuteChanged();
        }

        // Announce each value derived from several inputs once, however many of its inputs changed
        if (countChanged || directCountChanged)
        {
            OnPropertyChanged(nameof(CountTooltip));
        }

        if (collapsedChanged || toggleEnabledChanged)
        {
            OnPropertyChanged(nameof(ToggleTooltip));
        }

        if (countChanged || collapsedChanged)
        {
            OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>
    ///     Brings the header's place in the group tree up to date.
    /// </summary>
    /// <param name="depth">How many groups the section is inside; ignored (0) for Favorites and
    ///     Ungrouped, which are never inside a group.</param>
    /// <param name="parentName">The group it is inside, or <see langword="null"/> (or blank) for a
    ///     top-level group; ignored for Favorites and Ungrouped.</param>
    public void UpdatePlace(int depth, string? parentName)
    {
        Depth = IsUserGroup ? Math.Max(depth, 0) : 0;
        ParentName = IsUserGroup && !string.IsNullOrWhiteSpace(parentName) ? parentName : null;
    }
}
