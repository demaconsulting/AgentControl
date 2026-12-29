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

namespace DemaConsulting.AgentControl.Tests.Settings;

/// <summary>
///     Unit tests for <see cref="LaunchProfileResolver"/>: which launch profile a repo launches with,
///     what the launch runs, and the entries of the launch profile menus.
/// </summary>
public class LaunchProfileResolverTests
{
    /// <summary>
    ///     The profile chosen for the repo in the tests.
    /// </summary>
    private static readonly LaunchProfile RepoProfile =
        new() { Id = "repo", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--effort high" };

    /// <summary>
    ///     The profile chosen for a group in the tests.
    /// </summary>
    private static readonly LaunchProfile GroupProfile =
        new() { Id = "group", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli, Arguments = "--model m" };

    /// <summary>
    ///     The profile chosen as the global default in the tests.
    /// </summary>
    private static readonly LaunchProfile GlobalProfile =
        new() { Id = "global", Name = "Everyday", AgentTool = AgentToolKind.Custom, CustomCommand = "my-agent" };

    /// <summary>
    ///     All the profiles of the tests.
    /// </summary>
    private static readonly IReadOnlyList<LaunchProfile> Profiles = [RepoProfile, GroupProfile, GlobalProfile];

    /// <summary>
    ///     Test that the repo's own choice wins over its groups and the global default.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_RepoChoice_Wins()
    {
        // Act
        var resolution = LaunchProfileResolver.Resolve(
            Profiles, "repo", ["Child", "Parent"], new Dictionary<string, string> { ["Child"] = "group" }, "global");

        // Assert
        Assert.Equal(new LaunchProfileResolution(RepoProfile, LaunchProfileOrigin.Repo, null), resolution);
    }

    /// <summary>
    ///     Test that without a repo choice the nearest group that chose wins, and an ancestor group's
    ///     choice applies when the nearer groups chose nothing.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_NoRepoChoice_NearestGroupWins()
    {
        // Arrange
        var groups = new Dictionary<string, string> { ["Child"] = "group", ["Parent"] = "global" };
        var onlyParent = new Dictionary<string, string> { ["Parent"] = "group" };

        // Act
        var nearest = LaunchProfileResolver.Resolve(Profiles, null, ["Child", "Parent"], groups, "repo");
        var ancestor = LaunchProfileResolver.Resolve(Profiles, null, ["Child", "Parent"], onlyParent, "repo");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Child"), nearest),
            () => Assert.Equal(new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Parent"), ancestor));
    }

    /// <summary>
    ///     Test that without a repo or group choice the global default applies, and without one either the
    ///     implicit default.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_NoRepoOrGroupChoice_GlobalThenImplicitDefault()
    {
        // Arrange
        var none = new Dictionary<string, string>();

        // Act
        var global = LaunchProfileResolver.Resolve(Profiles, null, ["Child"], none, "global");
        var implicitDefault = LaunchProfileResolver.Resolve(Profiles, null, [], none, null);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(GlobalProfile, LaunchProfileOrigin.Global, null), global),
            () => Assert.Equal(new LaunchProfileResolution(null, LaunchProfileOrigin.ImplicitDefault, null), implicitDefault));
    }

    /// <summary>
    ///     Test that an explicit choice of the implicit default stops the walk at its level.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_ExplicitDefault_StopsTheWalk()
    {
        // Arrange
        var groups = new Dictionary<string, string> { ["Child"] = "default", ["Parent"] = "group" };

        // Act
        var forRepo = LaunchProfileResolver.Resolve(Profiles, "default", ["Child"], groups, "global");
        var forGroup = LaunchProfileResolver.Resolve(Profiles, null, ["Child", "Parent"], groups, "global");
        var forGlobal = LaunchProfileResolver.Resolve(Profiles, null, [], groups, "default");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(null, LaunchProfileOrigin.Repo, null), forRepo),
            () => Assert.Equal(new LaunchProfileResolution(null, LaunchProfileOrigin.Group, "Child"), forGroup),
            () => Assert.Equal(new LaunchProfileResolution(null, LaunchProfileOrigin.ImplicitDefault, null), forGlobal));
    }

    /// <summary>
    ///     Test that a reference to a profile that does not exist is skipped as if unset at every level,
    ///     and that references and group names are compared ignoring letter case.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_MissingProfileAndLetterCase_SkippedAndIgnored()
    {
        // Arrange: a case-sensitive dictionary, as a test or a damaged file may build
        var groups = new Dictionary<string, string>(StringComparer.Ordinal) { ["child"] = "removed", ["PARENT"] = "GROUP" };

        // Act
        var resolution = LaunchProfileResolver.Resolve(Profiles, "removed", ["Child", "Parent"], groups, "removed");
        var allMissing = LaunchProfileResolver.Resolve(Profiles, "removed", ["Child"], new Dictionary<string, string>(), "removed");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Parent"), resolution),
            () => Assert.Equal(LaunchProfileOrigin.ImplicitDefault, allMissing.Origin));
    }

    /// <summary>
    ///     Test that the resolution over the settings walks the repo's group and the groups it is inside,
    ///     and survives a hierarchy with a cycle.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_Settings_WalksTheGroupHierarchy()
    {
        // Arrange: Child is inside Parent, which chose a profile; A and B form a damaged cycle
        var settings = new AppSettings
        {
            LaunchProfiles = [.. Profiles],
            GroupParents = new Dictionary<string, string> { ["Child"] = "Parent", ["Parent"] = "", ["A"] = "B", ["B"] = "A" },
            GroupLaunchProfiles = new Dictionary<string, string> { ["parent"] = "group" },
            DefaultLaunchProfileId = "global"
        };

        // Act
        var inChild = LaunchProfileResolver.Resolve(settings, null, "Child");
        var inCycle = LaunchProfileResolver.Resolve(settings, null, "A");
        var chain = LaunchProfileResolver.GetGroupChain(settings, "A");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Parent"), inChild),
            () => Assert.Equal(LaunchProfileOrigin.Global, inCycle.Origin),
            () => Assert.Equal(["A", "B"], chain),
            () => Assert.Empty(LaunchProfileResolver.GetGroupChain(settings, null)));
    }

    /// <summary>
    ///     Test that the repo helpers over the settings resolve the repo's own choice and list its pickers'
    ///     entries, Inherit naming what its group gives.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_RepoHelpers_ResolveAndListChoices()
    {
        // Arrange: the repo chose Review; its group chose Quick fix
        var repo = new RecentRepo { Path = @"C:\repos\a", GroupName = "Work", LaunchProfileId = "repo" };
        var settings = new AppSettings
        {
            LaunchProfiles = [.. Profiles],
            GroupLaunchProfiles = new Dictionary<string, string> { ["Work"] = "group" },
            RecentRepos = [repo]
        };

        // Act
        var resolution = LaunchProfileResolver.Resolve(settings, repo);
        var defaults = LaunchProfileResolver.GetRepoDefaultChoices(settings, repo);
        var once = LaunchProfileResolver.GetRepoLaunchOnceChoices(settings, repo);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(RepoProfile, LaunchProfileOrigin.Repo, null), resolution),
            () => Assert.Equal("Inherit (now: Quick fix)", defaults[0].Label),
            () => Assert.Equal("repo", Assert.Single(defaults, choice => choice.IsCurrent).ProfileId),
            () => Assert.Equal("repo", Assert.Single(once, choice => choice.IsCurrent).ProfileId));
    }

    /// <summary>
    ///     Test that what a profile launches comes from the profile itself, and the implicit default from the
    ///     Settings tool with that tool's arguments.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetLaunchSpec_ProfileOrImplicitDefault_ReturnsWhatTheLaunchRuns()
    {
        // Arrange
        var settings = new AppSettings
        {
            AgentTool = AgentToolKind.ClaudeCode,
            CustomAgentCommand = "unused",
            AgentToolArguments = new Dictionary<string, string> { ["ClaudeCode"] = "--effort low", ["CopilotCli"] = "--x" }
        };

        // Act
        var forProfile = LaunchProfileResolver.GetLaunchSpec(settings, GlobalProfile);
        var forDefault = LaunchProfileResolver.GetLaunchSpec(settings, null);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchSpec(AgentToolKind.Custom, "my-agent", null), forProfile),
            () => Assert.Equal(new LaunchSpec(AgentToolKind.ClaudeCode, "unused", "--effort low"), forDefault));
    }

    /// <summary>
    ///     Test the labels and descriptions shown for profiles and their origins.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Labels_DescribeProfilesAndOrigins()
    {
        // Act / Assert
        Assert.Multiple(
            () => Assert.Equal("Default (GitHub Copilot CLI)", LaunchProfileResolver.GetImplicitDefaultLabel(AgentToolKind.CopilotCli)),
            () => Assert.Equal("Default (Claude Code)", LaunchProfileResolver.GetLabel(AgentToolKind.ClaudeCode, null)),
            () => Assert.Equal("Review", LaunchProfileResolver.GetLabel(AgentToolKind.ClaudeCode, RepoProfile)),
            () => Assert.Equal("from the group Client", LaunchProfileResolver.DescribeOrigin(new(null, LaunchProfileOrigin.Group, "Client"))),
            () => Assert.Equal("set for this repo", LaunchProfileResolver.DescribeOrigin(new(null, LaunchProfileOrigin.Repo, null))),
            () => Assert.Equal("Claude Code (claude --effort high)", LaunchProfileResolver.DescribeSpec(new(AgentToolKind.ClaudeCode, null, "--effort high"))),
            () => Assert.Equal("Custom command", LaunchProfileResolver.DescribeSpec(new(AgentToolKind.Custom, null, null))));
    }

    /// <summary>
    ///     Test that the Launch drop-down lists the implicit default and every profile, marking the
    ///     resolved one.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetLaunchOnceChoices_ListsDefaultAndProfilesMarkingCurrent()
    {
        // Arrange
        var implicitSpec = new LaunchSpec(AgentToolKind.CopilotCli, null, null);

        // Act
        var choices = LaunchProfileResolver.GetLaunchOnceChoices(
            Profiles, implicitSpec, new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Child"));

        // Assert
        Assert.Multiple(
            () => Assert.Equal(["default", "repo", "group", "global"], choices.Select(choice => choice.ProfileId)),
            () => Assert.Equal(["Default (GitHub Copilot CLI)", "Review", "Quick fix", "Everyday"], choices.Select(choice => choice.Label)),
            () => Assert.Equal([false, false, true, false], choices.Select(choice => choice.IsCurrent)),
            () => Assert.All(choices, choice => Assert.Contains("stays as it is", choice.ToolTip, StringComparison.Ordinal)));
    }

    /// <summary>
    ///     Test that a repo or group default picker starts with "Inherit" naming what applies without a
    ///     choice, marks the stored choice, and treats a removed profile as unset.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetDefaultChoices_WithInherit_MarksStoredChoice()
    {
        // Arrange
        var implicitSpec = new LaunchSpec(AgentToolKind.Cursor, null, null);
        var inherited = new LaunchProfileResolution(GlobalProfile, LaunchProfileOrigin.Global, null);

        // Act
        var inherit = LaunchProfileResolver.GetDefaultChoices(Profiles, implicitSpec, null, inherited);
        var removed = LaunchProfileResolver.GetDefaultChoices(Profiles, implicitSpec, "removed", inherited);
        var explicitDefault = LaunchProfileResolver.GetDefaultChoices(Profiles, implicitSpec, "default", inherited);
        var profile = LaunchProfileResolver.GetDefaultChoices(Profiles, implicitSpec, "GROUP", inherited);

        // Assert
        Assert.Multiple(
            () => Assert.Equal([null, "default", "repo", "group", "global"], inherit.Select(choice => choice.ProfileId)),
            () => Assert.Equal("Inherit (now: Everyday)", inherit[0].Label),
            () => Assert.Equal("Default (Cursor)", inherit[1].Label),
            () => Assert.True(inherit[0].IsCurrent),
            () => Assert.True(removed[0].IsCurrent),
            () => Assert.True(explicitDefault[1].IsCurrent),
            () => Assert.True(profile[3].IsCurrent),
            () => Assert.Single(profile, choice => choice.IsCurrent));
    }

    /// <summary>
    ///     Test that the Settings default picker has no "Inherit" entry and marks the implicit default when
    ///     nothing (or a removed profile) is chosen.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetDefaultChoices_WithoutInherit_UnsetIsImplicitDefault()
    {
        // Arrange
        var implicitSpec = new LaunchSpec(AgentToolKind.CopilotCli, null, null);

        // Act
        var unset = LaunchProfileResolver.GetDefaultChoices(Profiles, implicitSpec, null, null);
        var removed = LaunchProfileResolver.GetDefaultChoices(Profiles, implicitSpec, "removed", null);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(["default", "repo", "group", "global"], unset.Select(choice => choice.ProfileId)),
            () => Assert.True(unset[0].IsCurrent),
            () => Assert.True(removed[0].IsCurrent));
    }
}
