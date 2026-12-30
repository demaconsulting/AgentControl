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
using DemaConsulting.AgentControl.LauncherUI;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for <see cref="GroupBranchCoverage"/>: how the branches of a group's repositories are
///     merged into rows with their coverage, how the switch of one repository is decided, and what the
///     confirmation of a group's switch says.
/// </summary>
/// <remarks>
///     The unit is pure, so every test builds <see cref="GitBranchList"/> values by hand; no git runs.
/// </remarks>
public sealed class GroupBranchCoverageTests
{
    /// <summary>
    ///     Test that a local branch in one repository and a remote-tracking branch of the same name in
    ///     another are one row that both repositories have.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Aggregate_LocalAndRemoteSameName_CountsAsOneBranch()
    {
        // Arrange: A has a local main, B knows main only as origin/main
        var repos = new[]
        {
            Read("A", Snapshot("main", ["main"], [])),
            Read("B", Snapshot("other", ["other"], ["origin/main"]))
        };

        // Act
        var rows = GroupBranchCoverage.Aggregate(repos);

        // Assert
        var main = Assert.Single(rows, row => row.Name == "main");
        Assert.True(main.IsInAll);
        Assert.Equal(["A", "B"], main.ReposWith);
        Assert.Equal("in all 2", main.CoverageText);
    }

    /// <summary>
    ///     Test that the rows come in order of coverage - the branches in every repository first - and,
    ///     at the same coverage, by name ignoring letter case.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Aggregate_OrdersBranchesInAllReposFirstThenByCoverageAndName()
    {
        // Arrange
        var repos = new[]
        {
            Read("A", Snapshot("main", ["main", "zeta", "Beta", "solo"], [])),
            Read("B", Snapshot("main", ["main", "zeta", "Beta"], [])),
            Read("C", Snapshot("main", ["main", "alpha"], ["origin/zeta"]))
        };

        // Act
        var rows = GroupBranchCoverage.Aggregate(repos);

        // Assert: main and zeta are in all three, Beta in two, alpha and solo in one
        Assert.Equal(["main", "zeta", "Beta", "alpha", "solo"], rows.Select(row => row.Name));
        Assert.Equal(["in all 3", "in all 3", "in 2 of 3", "in 1 of 3", "in 1 of 3"], rows.Select(row => row.CoverageText));
    }

    /// <summary>
    ///     Test that, at the same coverage, names that differ in letter case are ordered ignoring it: an
    ///     ordinal order would put <c>Beta</c> before <c>alpha</c>.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Aggregate_SameCoverageMixedLetterCase_OrdersIgnoringCase()
    {
        // Arrange: Beta and alpha are both in all repositories, so they are in the same tier
        var repos = new[]
        {
            Read("A", Snapshot("main", ["main", "Beta", "alpha"], [])),
            Read("B", Snapshot("main", ["main", "Beta", "alpha"], []))
        };

        // Act
        var rows = GroupBranchCoverage.Aggregate(repos);

        // Assert
        Assert.Equal(["alpha", "Beta", "main"], rows.Select(row => row.Name));
    }

    /// <summary>
    ///     Test that a row counts the repositories on the branch and names the repositories without it,
    ///     at most ten of them.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Aggregate_CountsReposOnTheBranchAndNamesReposWithout()
    {
        // Arrange: twelve repositories on main; two of them have feature and one is on it
        var repos = Enumerable.Range(1, 12)
            .Select(i => i switch
            {
                1 => Read("r1", Snapshot("feature", ["feature", "main"], [])),
                2 => Read("r2", Snapshot("main", ["main"], ["origin/feature"])),
                _ => Read($"r{i}", Snapshot("main", ["main"], []))
            })
            .ToList();

        // Act
        var rows = GroupBranchCoverage.Aggregate(repos);

        // Assert
        var main = rows.Single(row => row.Name == "main");
        Assert.Equal(11, main.OnBranchCount);
        Assert.Equal("11 on it", main.OnBranchText);
        var feature = rows.Single(row => row.Name == "feature");
        Assert.Equal(1, feature.OnBranchCount);
        Assert.Equal("1 on it", feature.OnBranchText);
        Assert.Equal("in 2 of 12", feature.CoverageText);
        Assert.Equal("Not in: r3, r4, r5, r6, r7, r8, r9, r10, r11, r12", feature.MissingText);
        Assert.Equal(string.Empty, main.MissingText);
    }

    /// <summary>
    ///     Test that a branch the only repository read is on says all repositories are on it.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Aggregate_OnlyRepoOnTheBranch_SaysAllOnIt()
    {
        // Arrange
        var repos = new[] { Read("a", Snapshot("main", ["main"], [])) };

        // Act
        var rows = GroupBranchCoverage.Aggregate(repos);

        // Assert
        Assert.Equal("all on it", Assert.Single(rows).OnBranchText);
    }

    /// <summary>
    ///     Test that a row names at most ten of the repositories without its branch and counts the rest.
    /// </summary>
    [Fact]
    public void GroupBranchRow_MissingText_MoreThanTenReposWithout_NamesTenAndCountsTheRest()
    {
        // Arrange: a branch twelve of thirteen repositories lack
        var row = new GroupBranchRow("x", 13, 0, ["y"], [.. Enumerable.Range(1, 12).Select(i => $"n{i}")]);

        // Act
        var text = row.MissingText;

        // Assert
        Assert.Equal("Not in: n1, n2, n3, n4, n5, n6, n7, n8, n9, n10 and 2 more", text);
    }

    /// <summary>
    ///     Test that a list of names has no "and n more" up to ten names, and counts the rest beyond
    ///     them.
    /// </summary>
    /// <param name="count">How many names.</param>
    /// <param name="expected">The expected text.</param>
    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "n1")]
    [InlineData(10, "n1, n2, n3, n4, n5, n6, n7, n8, n9, n10")]
    [InlineData(11, "n1, n2, n3, n4, n5, n6, n7, n8, n9, n10 and 1 more")]
    public void GroupBranchCoverage_ListNames_AroundTheTenNameLimit_AddsAndMoreOnlyBeyondTen(int count, string expected)
    {
        // Arrange
        var names = Enumerable.Range(1, count).Select(i => $"n{i}").ToList();

        // Act
        var text = GroupBranchCoverage.ListNames(names);

        // Assert
        Assert.Equal(expected, text);
    }

    /// <summary>
    ///     Test that the methods refuse a missing argument.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PublicMethods_NullArgument_ThrowArgumentNullException()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main"], []);
        var repos = new[] { Read("a", snapshot) };

        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => GroupBranchCoverage.Aggregate(null!));
        Assert.Throws<ArgumentNullException>(() => GroupBranchCoverage.PlanSwitch(null!, "main"));
        Assert.Throws<ArgumentNullException>(() => GroupBranchCoverage.Preview(null!, "main"));
        Assert.Throws<ArgumentNullException>(() => GroupBranchCoverage.ListNames(null!));
        Assert.Throws<ArgumentNullException>(() => GroupBranchCoverage.PlanSwitch(snapshot, null!));
        Assert.Throws<ArgumentNullException>(() => GroupBranchCoverage.Preview(repos, null!));
    }

    /// <summary>
    ///     Test that a blank branch name is refused when planning or previewing a switch.
    /// </summary>
    /// <param name="branchName">The blank branch name.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void GroupBranchCoverage_PlanSwitchAndPreview_BlankBranchName_ThrowArgumentException(string branchName)
    {
        // Arrange
        var snapshot = Snapshot("main", ["main"], []);
        var repos = new[] { Read("a", snapshot) };

        // Act / Assert
        Assert.Throws<ArgumentException>(() => GroupBranchCoverage.PlanSwitch(snapshot, branchName));
        Assert.Throws<ArgumentException>(() => GroupBranchCoverage.Preview(repos, branchName));
    }

    /// <summary>
    ///     Test that a repository that could not be read is left out of every count, so a branch every
    ///     other repository has is still "in all".
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Aggregate_UnreadableRepo_IsLeftOutOfTheCount()
    {
        // Arrange
        var repos = new[]
        {
            Read("A", Snapshot("main", ["main"], [])),
            new GroupRepoBranches("Broken", null, "not a git repository"),
            Read("B", Snapshot("main", ["main"], []))
        };

        // Act
        var rows = GroupBranchCoverage.Aggregate(repos);

        // Assert
        var main = Assert.Single(rows);
        Assert.Equal(2, main.ReadCount);
        Assert.True(main.IsInAll);
        Assert.Equal("in all 2", main.CoverageText);
        Assert.Equal("all on it", main.OnBranchText);
    }

    /// <summary>
    ///     Test that a repository on the branch already is not switched, even with uncommitted changes.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_AlreadyOnBranch_IsNoOp()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main"], [], clean: false);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "main");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.AlreadyOn, plan.Kind);
        Assert.False(plan.Switches);
        Assert.Null(plan.GitName);
        Assert.Equal("Already on 'main'.", plan.Reason);
    }

    /// <summary>
    ///     Test that a repository with uncommitted changes is skipped although it has the branch.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_UncommittedChanges_Skips()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main", "feature"], [], clean: false);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "feature");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.SkipUncommittedChanges, plan.Kind);
        Assert.Equal("Uncommitted changes.", plan.Reason);
        Assert.Null(plan.GitName);
    }

    /// <summary>
    ///     Test that a repository with a local branch of the name is switched to that local branch.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_LocalBranch_SwitchesLocal()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main", "feature"], []);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "feature");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.SwitchLocal, plan.Kind);
        Assert.True(plan.Switches);
        Assert.Equal("feature", plan.GitName);
    }

    /// <summary>
    ///     Test that a repository that knows the branch on one remote only is switched to it with
    ///     tracking, through its remote-qualified name.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_RemoteOnOneRemote_SwitchesWithTracking()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main"], ["upstream/feature/x"]);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "feature/x");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.SwitchRemote, plan.Kind);
        Assert.Equal("upstream/feature/x", plan.GitName);
    }

    /// <summary>
    ///     Test that a repository that knows the branch on several remotes and has no local branch of the
    ///     name is skipped, naming the remotes.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_RemoteOnSeveralRemotes_SkipsAsAmbiguous()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main"], ["origin/feature", "upstream/feature"]);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "feature");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.SkipAmbiguous, plan.Kind);
        Assert.Null(plan.GitName);
        Assert.Contains("(origin, upstream)", plan.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a repository without the branch is skipped with the reason, and that the name is
    ///     compared exactly (letter case matters, as in git).
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_BranchMissing_Skips()
    {
        // Arrange
        var snapshot = Snapshot("main", ["main", "Feature"], []);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "feature");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.SkipMissing, plan.Kind);
        Assert.Equal("No branch 'feature' in this repository.", plan.Reason);
    }

    /// <summary>
    ///     Test that a repository with a detached HEAD is on no branch, so it is switched.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_PlanSwitch_DetachedHead_Switches()
    {
        // Arrange
        var snapshot = Snapshot(null, ["main"], []);

        // Act
        var plan = GroupBranchCoverage.PlanSwitch(snapshot, "main");

        // Assert
        Assert.Equal(GroupSwitchPlanKind.SwitchLocal, plan.Kind);
        Assert.Equal("main", plan.GitName);
    }

    /// <summary>
    ///     Test that the preview of a branch only some repositories have counts what would be switched,
    ///     already on it and skipped, asks for confirmation and names the repositories left alone.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Preview_BranchInSomeRepos_CountsAndAsksToSkipTheRest()
    {
        // Arrange
        var repos = new[]
        {
            Read("local", Snapshot("main", ["main", "feature"], [])),
            Read("remote", Snapshot("main", ["main"], ["origin/feature"])),
            Read("on-it", Snapshot("feature", ["feature"], [])),
            Read("dirty", Snapshot("main", ["main", "feature"], [], clean: false)),
            Read("missing", Snapshot("main", ["main"], [])),
            Read("ambiguous", Snapshot("main", ["main"], ["origin/feature", "fork/feature"])),
            new GroupRepoBranches("broken", null, "no access")
        };

        // Act
        var preview = GroupBranchCoverage.Preview(repos, "feature");

        // Assert
        Assert.Equal(2, preview.ToSwitch);
        Assert.Equal(1, preview.AlreadyOn);
        Assert.Equal(["missing"], preview.Missing);
        Assert.Equal(["dirty"], preview.Uncommitted);
        Assert.Equal(["ambiguous"], preview.Ambiguous);
        Assert.Equal(["broken"], preview.Unreadable);
        Assert.Equal(3, preview.SkipCount);
        Assert.True(preview.HasWork);
        Assert.True(preview.NeedsConfirmation);
        Assert.Equal(
            "Switch 2 repositories to 'feature' and skip 3?\n" +
            "1 does not have the branch: missing.\n" +
            "1 has uncommitted changes: dirty.\n" +
            "1 has the branch on several remotes: ambiguous.\n" +
            "1 could not be read and will be tried again: broken.\n" +
            "1 is already on it.",
            preview.ConfirmationText);
    }

    /// <summary>
    ///     Test that the question is asked whenever the branch is not in every repository that was read,
    ///     even when each repository lacking it also has uncommitted changes and is therefore listed under
    ///     them rather than as missing.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Preview_EveryRepoLackingBranchIsDirty_StillAsks()
    {
        // Arrange: "dirty" lacks feature and has uncommitted changes; "clean" has feature
        var repos = new[]
        {
            Read("clean", Snapshot("main", ["main", "feature"], [])),
            Read("dirty", Snapshot("main", ["main"], [], clean: false))
        };

        // Act
        var preview = GroupBranchCoverage.Preview(repos, "feature");

        // Assert
        Assert.Empty(preview.Missing);
        Assert.Equal(["dirty"], preview.Uncommitted);
        Assert.Equal(1, preview.LackingBranch);
        Assert.True(preview.HasWork);
        Assert.True(preview.NeedsConfirmation);
        Assert.Equal(
            "Switch 1 repository to 'feature' and skip 1?\n" +
            "1 has uncommitted changes: dirty.",
            preview.ConfirmationText);
    }

    /// <summary>
    ///     Test that a branch every repository has needs no confirmation, and that a branch every
    ///     repository is on has nothing to switch.
    /// </summary>
    [Fact]
    public void GroupBranchCoverage_Preview_BranchInEveryRepo_AsksNothing()
    {
        // Arrange
        var repos = new[]
        {
            Read("a", Snapshot("main", ["main", "feature"], [])),
            Read("b", Snapshot("main", ["main"], ["origin/feature"]))
        };

        // Act
        var feature = GroupBranchCoverage.Preview(repos, "feature");
        var main = GroupBranchCoverage.Preview(repos, "main");

        // Assert
        Assert.Equal(2, feature.ToSwitch);
        Assert.False(feature.NeedsConfirmation);
        Assert.True(feature.HasWork);
        Assert.Equal(2, main.AlreadyOn);
        Assert.False(main.HasWork);
        Assert.False(main.NeedsConfirmation);
    }

    /// <summary>
    ///     Builds a repository that was read.
    /// </summary>
    /// <param name="name">The repository's name.</param>
    /// <param name="snapshot">What the read found.</param>
    /// <returns>The repository.</returns>
    private static GroupRepoBranches Read(string name, RepoBranchSnapshot snapshot) => new(name, snapshot, null);

    /// <summary>
    ///     Builds what a read found, the way <see cref="GitClient.GetBranches"/> reports it.
    /// </summary>
    /// <param name="current">The checked-out branch, or <see langword="null"/> for a detached HEAD.</param>
    /// <param name="local">The local branches.</param>
    /// <param name="remote">The remote-tracking branches as <c>remote/name</c>.</param>
    /// <param name="clean">Whether the working tree is clean.</param>
    /// <returns>The snapshot.</returns>
    private static RepoBranchSnapshot Snapshot(string? current, string[] local, string[] remote, bool clean = true) =>
        new(
            new GitBranchList(
                current,
                current is null ? "abc1234" : null,
                local,
                [
                    .. remote.Select(fullName =>
                    {
                        var slash = fullName.IndexOf('/');
                        return new GitRemoteBranch(fullName[..slash], fullName[(slash + 1)..], fullName);
                    })
                ]),
            clean,
            null);
}
