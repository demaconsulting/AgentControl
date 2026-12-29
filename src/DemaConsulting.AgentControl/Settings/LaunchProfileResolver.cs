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

namespace DemaConsulting.AgentControl.Settings;

/// <summary>
///     Where the launch profile a repo launches with was chosen.
/// </summary>
internal enum LaunchProfileOrigin
{
    /// <summary>
    ///     Chosen for the repo itself.
    /// </summary>
    Repo,

    /// <summary>
    ///     Chosen for the repo's group or a group it is inside (see <see cref="LaunchProfileResolution.Group"/>).
    /// </summary>
    Group,

    /// <summary>
    ///     The default launch profile chosen in Settings.
    /// </summary>
    Global,

    /// <summary>
    ///     Nothing was chosen anywhere: the implicit default (the agent tool and arguments from Settings).
    /// </summary>
    ImplicitDefault
}

/// <summary>
///     The launch profile a repo (or group) launches with, and where it was chosen.
/// </summary>
/// <param name="Profile">The profile, or <see langword="null"/> for the implicit default.</param>
/// <param name="Origin">Where the choice was made.</param>
/// <param name="Group">The group whose choice it is when <paramref name="Origin"/> is
///     <see cref="LaunchProfileOrigin.Group"/>; otherwise <see langword="null"/>.</param>
internal sealed record LaunchProfileResolution(LaunchProfile? Profile, LaunchProfileOrigin Origin, string? Group);

/// <summary>
///     What a launch runs: the agent tool, its custom command and the arguments added after the command.
/// </summary>
/// <param name="Tool">The agent tool.</param>
/// <param name="CustomCommand">The custom command, used only for <see cref="AgentToolKind.Custom"/>.</param>
/// <param name="Arguments">The arguments, or <see langword="null"/> for none.</param>
internal sealed record LaunchSpec(AgentToolKind Tool, string? CustomCommand, string? Arguments);

/// <summary>
///     One entry of a launch profile menu or picker.
/// </summary>
/// <param name="ProfileId">The reference the entry stands for: a profile id,
///     <see cref="LaunchProfileRules.DefaultProfileId"/> for the implicit default, or
///     <see langword="null"/> for "Inherit".</param>
/// <param name="Label">The text shown.</param>
/// <param name="ToolTip">What choosing the entry does.</param>
/// <param name="IsCurrent">Whether the entry is the current choice (shown with a check mark).</param>
internal sealed record LaunchProfileChoice(string? ProfileId, string Label, string ToolTip, bool IsCurrent);

/// <summary>
///     Decides which launch profile a repo launches with, what that launch runs, and the entries of the
///     launch profile menus.
/// </summary>
/// <remarks>
///     The resolution order is the repo's own choice, then the choice of the nearest group it is in
///     (its group, then each group that group is inside), then the default launch profile chosen in
///     Settings, then the implicit default (the agent tool and its arguments from Settings). A choice of
///     the implicit default (<see cref="LaunchProfileRules.DefaultProfileId"/>) stops the walk; a
///     reference to a profile that does not exist is skipped as if unset. Pure, stateless and
///     thread-safe; nothing here reads a file or changes the settings.
/// </remarks>
internal static class LaunchProfileResolver
{
    /// <summary>
    ///     Resolves a launch profile from the choices at each level.
    /// </summary>
    /// <param name="profiles">The profiles that exist.</param>
    /// <param name="repoProfileId">The repo's own choice, or <see langword="null"/> to inherit.</param>
    /// <param name="groupChainNearestFirst">The repo's group, then each group it is inside, nearest first;
    ///     empty for a repo in no group.</param>
    /// <param name="groupProfileIds">The choice of each group, keyed by group name; looked up ignoring
    ///     letter case.</param>
    /// <param name="globalProfileId">The default launch profile chosen in Settings, or
    ///     <see langword="null"/> for none.</param>
    /// <returns>The first choice that names the implicit default or an existing profile, with where it was
    ///     made; the implicit default with <see cref="LaunchProfileOrigin.ImplicitDefault"/> when there is
    ///     none.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profiles"/>,
    ///     <paramref name="groupChainNearestFirst"/> or <paramref name="groupProfileIds"/> is
    ///     <see langword="null"/>.</exception>
    public static LaunchProfileResolution Resolve(
        IReadOnlyList<LaunchProfile> profiles,
        string? repoProfileId,
        IReadOnlyList<string> groupChainNearestFirst,
        IReadOnlyDictionary<string, string> groupProfileIds,
        string? globalProfileId)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(groupChainNearestFirst);
        ArgumentNullException.ThrowIfNull(groupProfileIds);

        // The repo's own choice wins
        if (TryUse(profiles, repoProfileId, LaunchProfileOrigin.Repo, null) is { } forRepo)
        {
            return forRepo;
        }

        // Then the nearest group that chose
        foreach (var group in groupChainNearestFirst)
        {
            if (TryUse(profiles, Lookup(groupProfileIds, group), LaunchProfileOrigin.Group, group) is { } forGroup)
            {
                return forGroup;
            }
        }

        // Then the Settings default; a global choice of the implicit default is no choice at all
        var global = LaunchProfileRules.RepairReference(globalProfileId, profiles);
        if (global is not null && global != LaunchProfileRules.DefaultProfileId)
        {
            return new LaunchProfileResolution(Find(profiles, global), LaunchProfileOrigin.Global, null);
        }

        return new LaunchProfileResolution(null, LaunchProfileOrigin.ImplicitDefault, null);
    }

    /// <summary>
    ///     Resolves the launch profile for a repo's choice and the groups from a starting group up, from
    ///     the settings.
    /// </summary>
    /// <param name="settings">The settings: profiles, group choices, group hierarchy and global default.</param>
    /// <param name="repoProfileId">The repo's own choice, or <see langword="null"/> to inherit (also what
    ///     a repo or group would get without its own choice).</param>
    /// <param name="startGroup">The group to start the walk at (the repo's group, or a group's parent),
    ///     or <see langword="null"/> for none.</param>
    /// <returns>The resolution (see <see cref="Resolve(IReadOnlyList{LaunchProfile}, string?, IReadOnlyList{string}, IReadOnlyDictionary{string, string}, string?)"/>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is
    ///     <see langword="null"/>.</exception>
    public static LaunchProfileResolution Resolve(AppSettings settings, string? repoProfileId, string? startGroup)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Resolve(
            settings.LaunchProfiles ?? [],
            repoProfileId,
            GetGroupChain(settings, startGroup),
            settings.GroupLaunchProfiles ?? new Dictionary<string, string>(),
            settings.DefaultLaunchProfileId);
    }

    /// <summary>
    ///     Resolves the launch profile a repo launches with, from the settings.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="repo">The repo: its own choice and its group.</param>
    /// <returns>The resolution.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static LaunchProfileResolution Resolve(AppSettings settings, RecentRepo repo)
    {
        ArgumentNullException.ThrowIfNull(repo);

        return Resolve(settings, repo.LaunchProfileId, repo.GroupName);
    }

    /// <summary>
    ///     Gets the entries of a repo's "Default launch profile" picker: Inherit (what its groups or Settings
    ///     give), the implicit default and the profiles, the repo's choice marked.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="repo">The repo.</param>
    /// <returns>The entries (see <see cref="GetDefaultChoices"/>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IReadOnlyList<LaunchProfileChoice> GetRepoDefaultChoices(AppSettings settings, RecentRepo repo)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(repo);

        return GetDefaultChoices(
            settings.LaunchProfiles ?? [], GetLaunchSpec(settings, null), repo.LaunchProfileId,
            Resolve(settings, null, repo.GroupName));
    }

    /// <summary>
    ///     Gets the entries of a repo's Launch drop-down, the profile it launches with marked.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="repo">The repo.</param>
    /// <returns>The entries (see <see cref="GetLaunchOnceChoices"/>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IReadOnlyList<LaunchProfileChoice> GetRepoLaunchOnceChoices(AppSettings settings, RecentRepo repo)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return GetLaunchOnceChoices(settings.LaunchProfiles ?? [], GetLaunchSpec(settings, null), Resolve(settings, repo));
    }

    /// <summary>
    ///     Gets a group and each group it is inside, nearest first.
    /// </summary>
    /// <remarks>
    ///     Walks <see cref="AppSettings.GroupParents"/> ignoring letter case; a group that is not
    ///     registered is top level, and a damaged hierarchy with a cycle ends the walk where it repeats.
    /// </remarks>
    /// <param name="settings">The settings.</param>
    /// <param name="group">The group to start at; <see langword="null"/> or blank for none.</param>
    /// <returns>The chain; empty when <paramref name="group"/> names no group.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is
    ///     <see langword="null"/>.</exception>
    public static IReadOnlyList<string> GetGroupChain(AppSettings settings, string? group)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var chain = new List<string>();
        var visited = new HashSet<string>(RepoGroupName.Comparer);
        var parents = settings.GroupParents ?? new Dictionary<string, string>();
        var current = RepoGroupName.Sanitize(group);
        while (current is not null && visited.Add(current))
        {
            chain.Add(current);
            current = RepoGroupName.Sanitize(Lookup(parents, current));
        }

        return chain;
    }

    /// <summary>
    ///     Gets what a launch with a profile runs.
    /// </summary>
    /// <param name="settings">The settings, for the implicit default.</param>
    /// <param name="profile">The profile, or <see langword="null"/> for the implicit default: the agent
    ///     tool chosen in Settings, its custom command and its arguments.</param>
    /// <returns>The tool, custom command and arguments.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="settings"/> is
    ///     <see langword="null"/>.</exception>
    public static LaunchSpec GetLaunchSpec(AppSettings settings, LaunchProfile? profile)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return profile?.AgentTool is { } tool
            ? new LaunchSpec(tool, profile.CustomCommand, LaunchProfileRules.NormalizeArguments(profile.Arguments))
            : new LaunchSpec(settings.AgentTool, settings.CustomAgentCommand, settings.GetAgentToolArguments(settings.AgentTool));
    }

    /// <summary>
    ///     Gets the name the implicit default is shown with.
    /// </summary>
    /// <param name="tool">The agent tool chosen in Settings.</param>
    /// <returns>For example <c>Default (GitHub Copilot CLI)</c>.</returns>
    public static string GetImplicitDefaultLabel(AgentToolKind tool) =>
        $"{LaunchProfileRules.ReservedName} ({AgentToolCatalog.GetDisplayName(tool)})";

    /// <summary>
    ///     Gets the name a resolved profile is shown with.
    /// </summary>
    /// <param name="implicitTool">The agent tool chosen in Settings, for the implicit default.</param>
    /// <param name="profile">The profile, or <see langword="null"/> for the implicit default.</param>
    /// <returns>The profile's name, or the implicit default's label.</returns>
    public static string GetLabel(AgentToolKind implicitTool, LaunchProfile? profile) =>
        profile?.Name ?? GetImplicitDefaultLabel(implicitTool);

    /// <summary>
    ///     Describes where a resolved profile was chosen, for tooltips.
    /// </summary>
    /// <param name="resolution">The resolution.</param>
    /// <returns>For example <c>set for this repo</c>, <c>from the group Client A</c>, <c>the default
    ///     launch profile</c> or <c>from Settings</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolution"/> is
    ///     <see langword="null"/>.</exception>
    public static string DescribeOrigin(LaunchProfileResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        return resolution.Origin switch
        {
            LaunchProfileOrigin.Repo => "set for this repo",
            LaunchProfileOrigin.Group => $"from the group {resolution.Group}",
            LaunchProfileOrigin.Global => "the default launch profile",
            _ => "from Settings"
        };
    }

    /// <summary>
    ///     Describes what a launch runs, for tooltips.
    /// </summary>
    /// <param name="spec">What the launch runs.</param>
    /// <returns>The tool's friendly name and, when known, the command line, for example
    ///     <c>GitHub Copilot CLI (copilot --model m)</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="spec"/> is
    ///     <see langword="null"/>.</exception>
    public static string DescribeSpec(LaunchSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var name = AgentToolCatalog.GetDisplayName(spec.Tool);
        var command = AgentToolCatalog.GetCommand(spec.Tool, spec.CustomCommand);
        if (command is null)
        {
            return name;
        }

        return spec.Arguments is null ? $"{name} ({command})" : $"{name} ({command} {spec.Arguments})";
    }

    /// <summary>
    ///     Gets the entries of a card's Launch drop-down: the implicit default, then every profile, each
    ///     launching once without changing any stored default.
    /// </summary>
    /// <param name="profiles">The profiles, in the user's order.</param>
    /// <param name="implicitSpec">What the implicit default runs.</param>
    /// <param name="current">The card's resolved profile, which is marked current.</param>
    /// <returns>The entries; the implicit default's reference is <see cref="LaunchProfileRules.DefaultProfileId"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IReadOnlyList<LaunchProfileChoice> GetLaunchOnceChoices(
        IReadOnlyList<LaunchProfile> profiles, LaunchSpec implicitSpec, LaunchProfileResolution current)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(implicitSpec);
        ArgumentNullException.ThrowIfNull(current);

        const string Once = "Your default launch profile stays as it is.";
        var choices = new List<LaunchProfileChoice>
        {
            new(
                LaunchProfileRules.DefaultProfileId,
                GetImplicitDefaultLabel(implicitSpec.Tool),
                $"Launch once with the agent tool and arguments from Settings: {DescribeSpec(implicitSpec)}. {Once}",
                current.Profile is null)
        };
        choices.AddRange(profiles.Where(profile => profile?.AgentTool is not null).Select(profile => new LaunchProfileChoice(
            profile.Id,
            profile.Name ?? string.Empty,
            $"Launch once with {profile.Name}: {DescribeSpec(ToSpec(profile))}. {Once}",
            current.Profile is not null && string.Equals(current.Profile.Id, profile.Id, StringComparison.OrdinalIgnoreCase))));
        return choices;
    }

    /// <summary>
    ///     Gets the entries of a "Default launch profile" picker: "Inherit" (when the level can inherit),
    ///     the implicit default, then every profile, the stored choice marked current.
    /// </summary>
    /// <param name="profiles">The profiles, in the user's order.</param>
    /// <param name="implicitSpec">What the implicit default runs.</param>
    /// <param name="storedReference">The level's stored choice: a profile id,
    ///     <see cref="LaunchProfileRules.DefaultProfileId"/>, or <see langword="null"/> (inherit; for the
    ///     Settings default, the implicit default).</param>
    /// <param name="inherited">What the level gets without its own choice, for the "Inherit" entry; or
    ///     <see langword="null"/> for a level that cannot inherit (the Settings default), which then has no
    ///     such entry.</param>
    /// <returns>The entries; "Inherit" has a <see langword="null"/> reference.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profiles"/> or
    ///     <paramref name="implicitSpec"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<LaunchProfileChoice> GetDefaultChoices(
        IReadOnlyList<LaunchProfile> profiles,
        LaunchSpec implicitSpec,
        string? storedReference,
        LaunchProfileResolution? inherited)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(implicitSpec);

        // The stored choice as the entries name it: a removed profile reads as unset
        var stored = LaunchProfileRules.RepairReference(storedReference, profiles);
        if (inherited is null)
        {
            stored ??= LaunchProfileRules.DefaultProfileId;
        }

        var choices = new List<LaunchProfileChoice>();
        if (inherited is not null)
        {
            var label = GetLabel(implicitSpec.Tool, inherited.Profile);
            choices.Add(new LaunchProfileChoice(
                null,
                $"Inherit (now: {label})",
                $"Use the launch profile that applies without a choice here: {label} ({DescribeOrigin(inherited)}).",
                stored is null));
        }

        choices.Add(new LaunchProfileChoice(
            LaunchProfileRules.DefaultProfileId,
            GetImplicitDefaultLabel(implicitSpec.Tool),
            $"Use the agent tool and arguments from Settings: {DescribeSpec(implicitSpec)}.",
            stored == LaunchProfileRules.DefaultProfileId));
        choices.AddRange(profiles.Where(profile => profile?.AgentTool is not null).Select(profile => new LaunchProfileChoice(
            profile.Id,
            profile.Name ?? string.Empty,
            $"Use {profile.Name}: {DescribeSpec(ToSpec(profile))}.",
            stored is not null && string.Equals(stored, profile.Id, StringComparison.OrdinalIgnoreCase))));
        return choices;
    }

    /// <summary>
    ///     Gets what a launch with a profile runs, without the settings (the profile has its own tool).
    /// </summary>
    /// <param name="profile">A profile with a tool.</param>
    /// <returns>The profile's tool, custom command and arguments.</returns>
    private static LaunchSpec ToSpec(LaunchProfile profile) =>
        new(profile.AgentTool ?? AgentToolKind.CopilotCli, profile.CustomCommand, LaunchProfileRules.NormalizeArguments(profile.Arguments));

    /// <summary>
    ///     Turns a stored choice into a resolution when it names the implicit default or an existing profile.
    /// </summary>
    /// <param name="profiles">The profiles that exist.</param>
    /// <param name="reference">The stored choice.</param>
    /// <param name="origin">Where the choice was made.</param>
    /// <param name="group">The group whose choice it is, for <see cref="LaunchProfileOrigin.Group"/>.</param>
    /// <returns>The resolution, or <see langword="null"/> when the choice is unset or names no profile.</returns>
    private static LaunchProfileResolution? TryUse(
        IReadOnlyList<LaunchProfile> profiles, string? reference, LaunchProfileOrigin origin, string? group)
    {
        var repaired = LaunchProfileRules.RepairReference(reference, profiles);
        return repaired switch
        {
            null => null,
            LaunchProfileRules.DefaultProfileId => new LaunchProfileResolution(null, origin, group),
            _ => new LaunchProfileResolution(Find(profiles, repaired), origin, group)
        };
    }

    /// <summary>
    ///     Finds a profile by its id, ignoring letter case.
    /// </summary>
    /// <param name="profiles">The profiles.</param>
    /// <param name="id">The id.</param>
    /// <returns>The profile, or <see langword="null"/>.</returns>
    private static LaunchProfile? Find(IReadOnlyList<LaunchProfile> profiles, string id) =>
        profiles.FirstOrDefault(profile => string.Equals(profile?.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    ///     Looks a value up by key ignoring letter case, even in a dictionary built with a case-sensitive
    ///     comparer.
    /// </summary>
    /// <param name="map">The dictionary.</param>
    /// <param name="key">The key.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    private static string? Lookup(IReadOnlyDictionary<string, string> map, string key) =>
        map.TryGetValue(key, out var direct)
            ? direct
            : map.FirstOrDefault(pair => RepoGroupName.Comparer.Equals(pair.Key, key)).Value;
}
