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
    ///     Test that a launch profile choice is described by its label, which is what a combo box exposes
    ///     to assistive technology as its value, not by the record's member listing.
    /// </summary>
    [Fact]
    public void LaunchProfileChoice_ToString_IsTheLabel()
    {
        // Arrange
        var choice = new LaunchProfileChoice("profile-id", "Everyday", "Uses Everyday.", IsCurrent: true);

        // Act / Assert
        Assert.Equal("Everyday", choice.ToString());
    }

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
    ///     Test that without a repo or group choice the global default applies; a global default that names
    ///     no profile resolves to the first profile, and settings without any profile to the GitHub Copilot
    ///     CLI profile a load would make (no implicit default).
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_NoRepoOrGroupChoice_GlobalThenFirstProfile()
    {
        // Arrange
        var none = new Dictionary<string, string>();

        // Act
        var global = LaunchProfileResolver.Resolve(Profiles, null, ["Child"], none, "global");
        var unset = LaunchProfileResolver.Resolve(Profiles, null, [], none, null);
        var noProfiles = LaunchProfileResolver.Resolve([], null, [], none, null);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(GlobalProfile, LaunchProfileOrigin.Global, null), global),
            () => Assert.Equal(new LaunchProfileResolution(RepoProfile, LaunchProfileOrigin.Global, null), unset),
            () => Assert.Equal(LaunchProfileOrigin.Global, noProfiles.Origin),
            () => Assert.Equal("GitHub Copilot CLI", noProfiles.Profile.Name),
            () => Assert.Equal(AgentToolKind.CopilotCli, noProfiles.Profile.AgentTool!.Value),
            () => Assert.Null(noProfiles.Profile.Id));
    }

    /// <summary>
    ///     Test that the implicit default earlier development builds stored (<c>default</c>) names no profile,
    ///     so at the repo and group levels it reads as inherit and as the global default as the first profile.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Resolve_LegacyImplicitDefault_ReadsAsInherit()
    {
        // Arrange
        var groups = new Dictionary<string, string> { ["Child"] = "default", ["Parent"] = "group" };

        // Act
        var forRepo = LaunchProfileResolver.Resolve(Profiles, "default", ["Child"], groups, "global");
        var forGroup = LaunchProfileResolver.Resolve(Profiles, null, ["Child", "Parent"], groups, "global");
        var forGlobal = LaunchProfileResolver.Resolve(Profiles, null, [], groups, "default");

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchProfileResolution(GlobalProfile, LaunchProfileOrigin.Global, null), forRepo),
            () => Assert.Equal(new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Parent"), forGroup),
            () => Assert.Equal(new LaunchProfileResolution(RepoProfile, LaunchProfileOrigin.Global, null), forGlobal));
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
            () => Assert.Equal(new LaunchProfileResolution(RepoProfile, LaunchProfileOrigin.Global, null), allMissing));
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
    ///     Test that what a profile launches comes from the profile itself: its tool, custom command and
    ///     cleaned-up arguments.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetLaunchSpec_Profile_ReturnsWhatTheLaunchRuns()
    {
        // Arrange
        var untrimmed = new LaunchProfile { Id = "x", Name = "X", AgentTool = AgentToolKind.ClaudeCode, Arguments = " --effort low\n" };

        // Act
        var forCustom = LaunchProfileResolver.GetLaunchSpec(GlobalProfile);
        var forClaude = LaunchProfileResolver.GetLaunchSpec(untrimmed);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(new LaunchSpec(AgentToolKind.Custom, "my-agent", null), forCustom),
            () => Assert.Equal(new LaunchSpec(AgentToolKind.ClaudeCode, null, "--effort low"), forClaude));
    }

    /// <summary>
    ///     Test the labels and descriptions shown for profiles and their origins.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_Labels_DescribeProfilesAndOrigins()
    {
        // Act / Assert
        Assert.Multiple(
            () => Assert.Equal("from the group Client", LaunchProfileResolver.DescribeOrigin(new(RepoProfile, LaunchProfileOrigin.Group, "Client"))),
            () => Assert.Equal("set for this repo", LaunchProfileResolver.DescribeOrigin(new(RepoProfile, LaunchProfileOrigin.Repo, null))),
            () => Assert.Equal("the default launch profile", LaunchProfileResolver.DescribeOrigin(new(RepoProfile, LaunchProfileOrigin.Global, null))),
            () => Assert.Equal("Claude Code (claude --effort high)", LaunchProfileResolver.DescribeSpec(new(AgentToolKind.ClaudeCode, null, "--effort high"))),
            () => Assert.Equal("Custom command", LaunchProfileResolver.DescribeSpec(new(AgentToolKind.Custom, null, null))));
    }

    /// <summary>
    ///     Test that the Launch drop-down lists only the real profiles (no implicit default), marking the
    ///     resolved one.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetLaunchOnceChoices_ListsProfilesMarkingCurrent()
    {
        // Act
        var choices = LaunchProfileResolver.GetLaunchOnceChoices(
            Profiles, new LaunchProfileResolution(GroupProfile, LaunchProfileOrigin.Group, "Child"));

        // Assert
        Assert.Multiple(
            () => Assert.Equal(["repo", "group", "global"], choices.Select(choice => choice.ProfileId)),
            () => Assert.Equal(["Review", "Quick fix", "Everyday"], choices.Select(choice => choice.Label)),
            () => Assert.Equal([false, true, false], choices.Select(choice => choice.IsCurrent)),
            () => Assert.All(choices, choice => Assert.Contains("stays as it is", choice.ToolTip, StringComparison.Ordinal)));
    }

    /// <summary>
    ///     Test that a repo or group default picker starts with "Inherit" naming what applies without a
    ///     choice, then lists only the real profiles (no implicit default), marks the stored choice, and
    ///     treats a removed profile and the legacy implicit default as unset.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetDefaultChoices_WithInherit_MarksStoredChoice()
    {
        // Arrange
        var inherited = new LaunchProfileResolution(GlobalProfile, LaunchProfileOrigin.Global, null);

        // Act
        var inherit = LaunchProfileResolver.GetDefaultChoices(Profiles, null, inherited);
        var removed = LaunchProfileResolver.GetDefaultChoices(Profiles, "removed", inherited);
        var legacyDefault = LaunchProfileResolver.GetDefaultChoices(Profiles, "default", inherited);
        var profile = LaunchProfileResolver.GetDefaultChoices(Profiles, "GROUP", inherited);

        // Assert
        Assert.Multiple(
            () => Assert.Equal([null, "repo", "group", "global"], inherit.Select(choice => choice.ProfileId)),
            () => Assert.Equal(["Inherit (now: Everyday)", "Review", "Quick fix", "Everyday"], inherit.Select(choice => choice.Label)),
            () => Assert.True(inherit[0].IsCurrent),
            () => Assert.True(removed[0].IsCurrent),
            () => Assert.True(legacyDefault[0].IsCurrent),
            () => Assert.True(profile[2].IsCurrent),
            () => Assert.Single(profile, choice => choice.IsCurrent));
    }

    /// <summary>
    ///     Test that the Settings default picker lists only the real profiles (no "Inherit", no implicit
    ///     default) and marks the first profile when nothing (or a removed profile) is chosen.
    /// </summary>
    [Fact]
    public void LaunchProfileResolver_GetDefaultChoices_WithoutInherit_UnsetIsFirstProfile()
    {
        // Act
        var unset = LaunchProfileResolver.GetDefaultChoices(Profiles, null, null);
        var removed = LaunchProfileResolver.GetDefaultChoices(Profiles, "removed", null);
        var chosen = LaunchProfileResolver.GetDefaultChoices(Profiles, "global", null);

        // Assert
        Assert.Multiple(
            () => Assert.Equal(["repo", "group", "global"], unset.Select(choice => choice.ProfileId)),
            () => Assert.True(unset[0].IsCurrent),
            () => Assert.True(removed[0].IsCurrent),
            () => Assert.True(chosen[2].IsCurrent),
            () => Assert.Single(chosen, choice => choice.IsCurrent));
    }
}
