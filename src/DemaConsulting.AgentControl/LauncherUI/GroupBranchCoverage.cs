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

using System.Text;
using DemaConsulting.AgentControl.GitIntegration;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     What one live read of a repository found for a group's "Switch branch": its branches and whether
///     its working tree has uncommitted changes.
/// </summary>
/// <param name="Branches">The branches git reported (local and remote-tracking, see
///     <see cref="GitClient.GetBranches"/>). Must not be <see langword="null"/>.</param>
/// <param name="IsWorkingTreeClean"><see langword="true"/> when <c>git status --porcelain</c> printed
///     nothing; untracked files count as uncommitted changes.</param>
/// <param name="FetchProblem">Why the fetch the user asked for before the read failed (redacted), or
///     <see langword="null"/> when no fetch was asked for or it worked; the branches are then what the
///     repository already knew.</param>
internal sealed record RepoBranchSnapshot(GitBranchList Branches, bool IsWorkingTreeClean, string? FetchProblem);

/// <summary>
///     One repository of a group's "Switch branch", read or not: exactly one of
///     <see cref="Snapshot"/> and <see cref="ReadProblem"/> is set.
/// </summary>
/// <param name="RepoName">The repository's display name.</param>
/// <param name="Snapshot">What the read found, or <see langword="null"/> when it failed.</param>
/// <param name="ReadProblem">Why the read failed (redacted), or <see langword="null"/> when it
///     worked.</param>
internal sealed record GroupRepoBranches(string RepoName, RepoBranchSnapshot? Snapshot, string? ReadProblem);

/// <summary>
///     One branch name of a group's "Switch branch" list: how many of the repositories that were read
///     have it, which ones lack it, and how many are on it already.
/// </summary>
/// <param name="Name">The branch name; a local <c>main</c> and a remote-tracking <c>origin/main</c> are
///     the same name, <c>main</c>.</param>
/// <param name="ReadCount">How many repositories were read (the ones that could not be read are not
///     counted).</param>
/// <param name="OnBranchCount">How many of them have the branch checked out.</param>
/// <param name="ReposWith">The repositories that have the branch, in group order.</param>
/// <param name="ReposWithout">The repositories that were read and lack the branch, in group order.</param>
internal sealed record GroupBranchRow(
    string Name,
    int ReadCount,
    int OnBranchCount,
    IReadOnlyList<string> ReposWith,
    IReadOnlyList<string> ReposWithout)
{
    /// <summary>
    ///     Gets a value indicating whether every repository that was read has the branch.
    /// </summary>
    public bool IsInAll => ReposWithout.Count == 0;

    /// <summary>
    ///     Gets how much of the group has the branch, for the row's caption: <c>in all 12</c> or
    ///     <c>in 7 of 12</c>.
    /// </summary>
    public string CoverageText => IsInAll ? $"in all {ReadCount}" : $"in {ReposWith.Count} of {ReadCount}";

    /// <summary>
    ///     Gets how many repositories are on the branch already: empty for none, <c>all on it</c> when
    ///     every repository that was read is, otherwise <c>2 on it</c>.
    /// </summary>
    public string OnBranchText
    {
        get
        {
            if (OnBranchCount == 0)
            {
                return string.Empty;
            }

            return OnBranchCount == ReadCount ? "all on it" : $"{OnBranchCount} on it";
        }
    }

    /// <summary>
    ///     Gets the repositories that lack the branch, for the tooltip of a row that is not in every
    ///     repository: <c>Not in: A, B, C</c> (at most ten names, then <c>and n more</c>); empty when the
    ///     branch is in every repository.
    /// </summary>
    public string MissingText => IsInAll ? string.Empty : $"Not in: {GroupBranchCoverage.ListNames(ReposWithout)}";
}

/// <summary>
///     What a group's "Switch branch" does with one repository; see <see cref="GroupSwitchPlan"/>.
/// </summary>
internal enum GroupSwitchPlanKind
{
    /// <summary>
    ///     The repository is on the branch already; nothing is done.
    /// </summary>
    AlreadyOn,

    /// <summary>
    ///     The repository has a local branch of that name; it is switched to it.
    /// </summary>
    SwitchLocal,

    /// <summary>
    ///     The repository knows the branch on exactly one remote and has no local branch of that name;
    ///     a local branch tracking the remote one is created by the switch (<c>git switch --track</c>).
    /// </summary>
    SwitchRemote,

    /// <summary>
    ///     Skipped: the working tree has uncommitted changes (including untracked files).
    /// </summary>
    SkipUncommittedChanges,

    /// <summary>
    ///     Skipped: the repository knows no branch of that name.
    /// </summary>
    SkipMissing,

    /// <summary>
    ///     Skipped: no local branch of that name, and more than one remote has it, so which one to track
    ///     is the user's choice.
    /// </summary>
    SkipAmbiguous
}

/// <summary>
///     What a group's "Switch branch" does with one repository, decided from a live read.
/// </summary>
/// <param name="Kind">What is done.</param>
/// <param name="GitName">The name git is given: the local branch name for
///     <see cref="GroupSwitchPlanKind.SwitchLocal"/>, the remote-tracking <c>&lt;remote&gt;/&lt;name&gt;</c>
///     for <see cref="GroupSwitchPlanKind.SwitchRemote"/>; <see langword="null"/> otherwise.</param>
/// <param name="Reason">A short sentence for the user: why nothing is done, or what is done.</param>
internal sealed record GroupSwitchPlan(GroupSwitchPlanKind Kind, string? GitName, string Reason)
{
    /// <summary>
    ///     Gets a value indicating whether the repository is switched.
    /// </summary>
    public bool Switches => Kind is GroupSwitchPlanKind.SwitchLocal or GroupSwitchPlanKind.SwitchRemote;
}

/// <summary>
///     What a group's "Switch branch" to one branch would do, as the dialog shows and confirms it.
/// </summary>
/// <param name="BranchName">The branch.</param>
/// <param name="ToSwitch">How many repositories would be switched.</param>
/// <param name="AlreadyOn">How many are on the branch already.</param>
/// <param name="Missing">The repositories that were read and lack the branch, in group order.</param>
/// <param name="Uncommitted">The repositories skipped for uncommitted changes, in group order.</param>
/// <param name="Ambiguous">The repositories skipped because several remotes have the branch, in group
///     order.</param>
/// <param name="Unreadable">The repositories that could not be read, in group order; they are still
///     tried when the switch runs, which reads each repository again.</param>
/// <param name="LackingBranch">How many repositories that were read lack the branch, whatever else is
///     true of them: unlike <paramref name="Missing"/>, it includes those listed under
///     <paramref name="Uncommitted"/> because they also have uncommitted changes.</param>
internal sealed record GroupSwitchPreview(
    string BranchName,
    int ToSwitch,
    int AlreadyOn,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Uncommitted,
    IReadOnlyList<string> Ambiguous,
    IReadOnlyList<string> Unreadable,
    int LackingBranch)
{
    /// <summary>
    ///     Gets a value indicating whether at least one repository would be switched, so the switch is
    ///     worth starting.
    /// </summary>
    public bool HasWork => ToSwitch > 0;

    /// <summary>
    ///     Gets a value indicating whether the user is asked before the switch: the branch is not in every
    ///     repository that was read, so some of the group would be left on another branch. Decided by the
    ///     branch's coverage alone, so it holds even when every repository lacking the branch is skipped
    ///     for uncommitted changes first.
    /// </summary>
    public bool NeedsConfirmation => LackingBranch > 0;

    /// <summary>
    ///     Gets how many repositories that were read would be skipped.
    /// </summary>
    public int SkipCount => Missing.Count + Uncommitted.Count + Ambiguous.Count;

    /// <summary>
    ///     Gets the question asked before the switch, for example
    ///     <c>Switch 7 repositories to 'feature' and skip 5?</c>, followed by one line per reason a
    ///     repository is left alone, naming at most ten repositories each.
    /// </summary>
    public string ConfirmationText
    {
        get
        {
            var text = new StringBuilder(
                $"Switch {GroupBranchCoverage.CountRepositories(ToSwitch)} to '{BranchName}' and skip {SkipCount}?");
            AppendLine(text, Missing, "does not have the branch", "do not have the branch");
            AppendLine(text, Uncommitted, "has uncommitted changes", "have uncommitted changes");
            AppendLine(text, Ambiguous, "has the branch on several remotes", "have the branch on several remotes");
            AppendLine(text, Unreadable, "could not be read and will be tried again", "could not be read and will be tried again");
            if (AlreadyOn > 0)
            {
                text.Append('\n').Append(AlreadyOn).Append(AlreadyOn == 1 ? " is already on it." : " are already on it.");
            }

            return text.ToString();
        }
    }

    /// <summary>
    ///     Appends one line of <see cref="ConfirmationText"/>: <c>4 do not have the branch: A, B, C, D.</c>
    /// </summary>
    /// <param name="text">The text being built.</param>
    /// <param name="names">The repositories; nothing is appended when empty.</param>
    /// <param name="singular">The words for one repository.</param>
    /// <param name="plural">The words for several.</param>
    private static void AppendLine(StringBuilder text, IReadOnlyList<string> names, string singular, string plural)
    {
        if (names.Count == 0)
        {
            return;
        }

        text.Append('\n').Append(names.Count).Append(' ').Append(names.Count == 1 ? singular : plural)
            .Append(": ").Append(GroupBranchCoverage.ListNames(names)).Append('.');
    }
}

/// <summary>
///     The rules of a group's "Switch branch": which branch names the group's repositories share, and
///     what the switch does with each repository.
/// </summary>
/// <remarks>
///     Pure: no git, no I/O and no user interface, so the dialog and the cards apply exactly the same
///     rules and the rules are tested on their own. A branch is identified by its name: a local branch and
///     a remote-tracking branch of the same name (<c>main</c> and <c>origin/main</c>) are one branch,
///     because switching to either ends on a local <c>main</c>. Names are compared exactly, letter case included (git's own
///     rule). Nothing here ever creates a branch from scratch, forces, merges or stashes: the only switch
///     it plans is to a local branch, or to a remote branch on exactly one remote with tracking. Stateless
///     and thread-safe.
/// </remarks>
internal static class GroupBranchCoverage
{
    /// <summary>
    ///     The most repository names a list of names shows, so a large group's texts stay readable.
    /// </summary>
    private const int MaximumListedNames = 10;

    /// <summary>
    ///     Merges the branches of the repositories into one row per branch name, with how many
    ///     repositories have it and are on it.
    /// </summary>
    /// <remarks>
    ///     A repository that could not be read is left out of every count, so "in all" means every
    ///     repository that was read. The rows are ordered by how many repositories have the branch, most
    ///     first (so the branches in every repository come first), then by name ignoring letter case,
    ///     then by name exactly.
    /// </remarks>
    /// <param name="repos">The group's repositories, in group order. Must not be
    ///     <see langword="null"/>.</param>
    /// <returns>The rows; empty when no repository was read or none has a branch.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="repos"/> is
    ///     <see langword="null"/>.</exception>
    public static IReadOnlyList<GroupBranchRow> Aggregate(IReadOnlyList<GroupRepoBranches> repos)
    {
        ArgumentNullException.ThrowIfNull(repos);

        // Only the repositories that were read count; each one's local and remote names form one set
        var read = repos.Where(repo => repo.Snapshot is not null).ToList();
        var namesByRepo = read.Select(repo => (Repo: repo, Names: GetBranchNames(repo.Snapshot!.Branches))).ToList();
        var allNames = namesByRepo.SelectMany(entry => entry.Names).ToHashSet(StringComparer.Ordinal);

        // One row per name, with who has it, who lacks it and who is on it
        return
        [
            .. allNames
                .Select(name => new GroupBranchRow(
                    name,
                    read.Count,
                    read.Count(repo => string.Equals(repo.Snapshot!.Branches.CurrentBranch, name, StringComparison.Ordinal)),
                    [.. namesByRepo.Where(entry => entry.Names.Contains(name)).Select(entry => entry.Repo.RepoName)],
                    [.. namesByRepo.Where(entry => !entry.Names.Contains(name)).Select(entry => entry.Repo.RepoName)]))
                .OrderByDescending(row => row.ReposWith.Count)
                .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.Ordinal)
        ];
    }

    /// <summary>
    ///     Decides what a group's "Switch branch" does with one repository, from what a live read of it
    ///     found.
    /// </summary>
    /// <remarks>
    ///     In this order: on the branch already does nothing; uncommitted changes (untracked files
    ///     included, the same rule as Pull all) are skipped, because the switch could carry them onto
    ///     another branch or be refused part-way; a local branch is switched to; a remote branch on
    ///     exactly one remote is switched to with tracking; on several remotes is skipped, because which
    ///     remote to track is the user's choice; otherwise the branch is missing and is skipped. A detached
    ///     <c>HEAD</c> is on no branch, so it is switched like any other repository.
    /// </remarks>
    /// <param name="snapshot">What the read found. Must not be <see langword="null"/>.</param>
    /// <param name="branchName">The branch to switch to. Must not be blank.</param>
    /// <returns>The decision.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="snapshot"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="branchName"/> is
    ///     <see langword="null"/>, empty or whitespace.</exception>
    public static GroupSwitchPlan PlanSwitch(RepoBranchSnapshot snapshot, string branchName)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);

        var branches = snapshot.Branches;
        if (string.Equals(branches.CurrentBranch, branchName, StringComparison.Ordinal))
        {
            return new GroupSwitchPlan(GroupSwitchPlanKind.AlreadyOn, null, $"Already on '{branchName}'.");
        }

        if (!snapshot.IsWorkingTreeClean)
        {
            return new GroupSwitchPlan(GroupSwitchPlanKind.SkipUncommittedChanges, null, "Uncommitted changes.");
        }

        if (branches.Local.Contains(branchName, StringComparer.Ordinal))
        {
            return new GroupSwitchPlan(GroupSwitchPlanKind.SwitchLocal, branchName, $"Switch to '{branchName}'.");
        }

        // GitClient lists a remote branch only when no local branch has its name, so every match here
        // is a remote the switch could track
        var remotes = branches.Remote.Where(branch => string.Equals(branch.Name, branchName, StringComparison.Ordinal)).ToList();
        return remotes.Count switch
        {
            1 => new GroupSwitchPlan(
                GroupSwitchPlanKind.SwitchRemote,
                remotes[0].FullName,
                $"Switch to '{branchName}', tracking '{remotes[0].FullName}'."),
            > 1 => new GroupSwitchPlan(
                GroupSwitchPlanKind.SkipAmbiguous,
                null,
                $"'{branchName}' is on several remotes ({string.Join(", ", remotes.Select(remote => remote.Remote))}); " +
                "switch this repository from its card."),
            _ => new GroupSwitchPlan(GroupSwitchPlanKind.SkipMissing, null, $"No branch '{branchName}' in this repository.")
        };
    }

    /// <summary>
    ///     Works out what a group's "Switch branch" to one branch would do with the repositories the dialog
    ///     read, for its confirmation and for whether the switch is worth starting.
    /// </summary>
    /// <param name="repos">The group's repositories, in group order. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="branchName">The branch. Must not be blank.</param>
    /// <returns>The preview.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="repos"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="branchName"/> is
    ///     <see langword="null"/>, empty or whitespace.</exception>
    public static GroupSwitchPreview Preview(IReadOnlyList<GroupRepoBranches> repos, string branchName)
    {
        ArgumentNullException.ThrowIfNull(repos);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);

        // Every repository that was read is planned exactly as its card will plan it; the others are
        // listed apart
        var plans = repos
            .Where(repo => repo.Snapshot is not null)
            .Select(repo => (repo.RepoName, Plan: PlanSwitch(repo.Snapshot!, branchName)))
            .ToList();
        List<string> Named(GroupSwitchPlanKind kind) =>
            [.. plans.Where(entry => entry.Plan.Kind == kind).Select(entry => entry.RepoName)];

        return new GroupSwitchPreview(
            branchName,
            plans.Count(entry => entry.Plan.Switches),
            plans.Count(entry => entry.Plan.Kind == GroupSwitchPlanKind.AlreadyOn),
            Named(GroupSwitchPlanKind.SkipMissing),
            Named(GroupSwitchPlanKind.SkipUncommittedChanges),
            Named(GroupSwitchPlanKind.SkipAmbiguous),
            [.. repos.Where(repo => repo.Snapshot is null).Select(repo => repo.RepoName)],
            repos.Count(repo => repo.Snapshot is not null && !GetBranchNames(repo.Snapshot.Branches).Contains(branchName)));
    }

    /// <summary>
    ///     Lists repository names for a sentence: <c>A, B, C</c>, or the first ten followed by
    ///     <c>and n more</c>.
    /// </summary>
    /// <param name="names">The names, in the order to list them. Must not be
    ///     <see langword="null"/>.</param>
    /// <returns>The list; empty for no names.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="names"/> is
    ///     <see langword="null"/>.</exception>
    public static string ListNames(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var listed = string.Join(", ", names.Take(MaximumListedNames));
        return names.Count > MaximumListedNames ? $"{listed} and {names.Count - MaximumListedNames} more" : listed;
    }

    /// <summary>
    ///     Counts repositories in words: <c>1 repository</c>, <c>7 repositories</c>.
    /// </summary>
    /// <param name="count">How many.</param>
    /// <returns>The words.</returns>
    public static string CountRepositories(int count) => count == 1 ? "1 repository" : $"{count} repositories";

    /// <summary>
    ///     Gets the branch names a repository has: its local branches and the names of its
    ///     remote-tracking branches, as one set.
    /// </summary>
    /// <param name="branches">What git reported.</param>
    /// <returns>The names.</returns>
    private static HashSet<string> GetBranchNames(GitBranchList branches) =>
        [.. branches.Local, .. branches.Remote.Select(branch => branch.Name)];
}
