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
    Global
}

/// <summary>
///     The launch profile a repo (or group) launches with, and where it was chosen.
/// </summary>
/// <param name="Profile">The profile; always one of the user's profiles once the settings were loaded.</param>
/// <param name="Origin">Where the choice was made.</param>
/// <param name="Group">The group whose choice it is when <paramref name="Origin"/> is
///     <see cref="LaunchProfileOrigin.Group"/>; otherwise <see langword="null"/>.</param>
internal sealed record LaunchProfileResolution(LaunchProfile Profile, LaunchProfileOrigin Origin, string? Group);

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
/// <param name="ProfileId">The reference the entry stands for: a profile id, or <see langword="null"/> for
///     "Inherit".</param>
/// <param name="Label">The text shown.</param>
/// <param name="ToolTip">What choosing the entry does.</param>
/// <param name="IsCurrent">Whether the entry is the current choice (shown with a check mark).</param>
internal sealed record LaunchProfileChoice(string? ProfileId, string Label, string ToolTip, bool IsCurrent)
{
    /// <summary>
    ///     Gets the text that identifies the entry to assistive technology and to type-ahead: a combo box
    ///     exposes its selected item's text as its value, which would otherwise be the record's full
    ///     member listing.
    /// </summary>
    /// <returns><see cref="Label"/>.</returns>
    public override string ToString() => Label;
}

/// <summary>
///     Decides which launch profile a repo launches with, what that launch runs, and the entries of the
///     launch profile menus.
/// </summary>
/// <remarks>
///     The resolution order is the repo's own choice, then the choice of the nearest group it is in
///     (its group, then each group that group is inside), then the default launch profile chosen in
///     Settings. A reference to a profile that does not exist is skipped as if unset. Launch profiles are
///     the only way to choose what a launch runs: there is no implicit default, and every menu lists only
///     the user's profiles (the repo and group menus also "Inherit"). Pure, stateless and thread-safe;
///     nothing here reads a file or changes the settings.
/// </remarks>
internal static class LaunchProfileResolver
{
    /// <summary>
    ///     The sentence every Launch drop-down entry's tooltip ends with.
    /// </summary>
    private const string LaunchOnceNote = "Your default launch profile stays as it is.";

    /// <summary>
    ///     Resolves a launch profile from the choices at each level.
    /// </summary>
    /// <remarks>
    ///     Loaded settings always hold a profile and a global default that names one (see
    ///     <see cref="AppSettings.EnsureLaunchProfile"/>). As a safeguard for settings that do not (built in
    ///     memory), a global default that names no profile resolves to the first profile, and with no
    ///     profile at all to the profile a load would make (GitHub Copilot CLI, see
    ///     <see cref="LaunchProfileRules.CreateToolProfile"/>), which has no id and is in no menu.
    /// </remarks>
    /// <param name="profiles">The profiles that exist.</param>
    /// <param name="repoProfileId">The repo's own choice, or <see langword="null"/> to inherit.</param>
    /// <param name="groupChainNearestFirst">The repo's group, then each group it is inside, nearest first;
    ///     empty for a repo in no group.</param>
    /// <param name="groupProfileIds">The choice of each group, keyed by group name; looked up ignoring
    ///     letter case.</param>
    /// <param name="globalProfileId">The default launch profile chosen in Settings.</param>
    /// <returns>The first choice that names an existing profile, with where it was made; the global
    ///     default (<see cref="LaunchProfileOrigin.Global"/>) when no repo or group chose one.</returns>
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
        if (Find(profiles, repoProfileId) is { } forRepo)
        {
            return new LaunchProfileResolution(forRepo, LaunchProfileOrigin.Repo, null);
        }

        // Then the nearest group that chose
        foreach (var group in groupChainNearestFirst)
        {
            if (Find(profiles, Lookup(groupProfileIds, group)) is { } forGroup)
            {
                return new LaunchProfileResolution(forGroup, LaunchProfileOrigin.Group, group);
            }
        }

        // Then the Settings default (the first profile when it names none)
        var global = Find(profiles, globalProfileId)
            ?? profiles.FirstOrDefault(profile => profile?.AgentTool is not null)
            ?? LaunchProfileRules.CreateToolProfile(AgentToolKind.CopilotCli, null, null, null);
        return new LaunchProfileResolution(global, LaunchProfileOrigin.Global, null);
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
    ///     give), then the profiles, the repo's choice marked.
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
            settings.LaunchProfiles ?? [], repo.LaunchProfileId, Resolve(settings, null, repo.GroupName));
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

        return GetLaunchOnceChoices(settings.LaunchProfiles ?? [], Resolve(settings, repo));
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
    /// <param name="profile">The profile.</param>
    /// <returns>The profile's tool (GitHub Copilot CLI for a damaged profile without one, which the repair
    ///     never keeps), custom command and arguments.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profile"/> is
    ///     <see langword="null"/>.</exception>
    public static LaunchSpec GetLaunchSpec(LaunchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return new LaunchSpec(
            profile.AgentTool ?? AgentToolKind.CopilotCli,
            profile.CustomCommand,
            LaunchProfileRules.NormalizeArguments(profile.Arguments));
    }

    /// <summary>
    ///     Describes where a resolved profile was chosen, for tooltips.
    /// </summary>
    /// <param name="resolution">The resolution.</param>
    /// <returns>For example <c>set for this repo</c>, <c>from the group Client A</c> or <c>the default
    ///     launch profile</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolution"/> is
    ///     <see langword="null"/>.</exception>
    public static string DescribeOrigin(LaunchProfileResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        return resolution.Origin switch
        {
            LaunchProfileOrigin.Repo => "set for this repo",
            LaunchProfileOrigin.Group => $"from the group {resolution.Group}",
            _ => "the default launch profile"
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
    ///     Gets the entries of a card's Launch drop-down: every profile, each launching once without
    ///     changing any stored default.
    /// </summary>
    /// <param name="profiles">The profiles, in the user's order.</param>
    /// <param name="current">The card's resolved profile, which is marked current.</param>
    /// <returns>The entries; every entry's reference is a profile id.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static IReadOnlyList<LaunchProfileChoice> GetLaunchOnceChoices(
        IReadOnlyList<LaunchProfile> profiles, LaunchProfileResolution current)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(current);

        return
        [
            .. Usable(profiles).Select(profile => new LaunchProfileChoice(
                profile.Id,
                profile.Name ?? string.Empty,
                $"Launch once with {profile.Name}: {DescribeSpec(GetLaunchSpec(profile))}. {LaunchOnceNote}",
                IsSame(current.Profile, profile)))
        ];
    }

    /// <summary>
    ///     Gets the entries of a "Default launch profile" picker: "Inherit" (when the level can inherit),
    ///     then every profile, the stored choice marked current.
    /// </summary>
    /// <param name="profiles">The profiles, in the user's order.</param>
    /// <param name="storedReference">The level's stored choice: a profile id, or <see langword="null"/>
    ///     (inherit; for the Settings default, which cannot inherit, the first profile).</param>
    /// <param name="inherited">What the level gets without its own choice, for the "Inherit" entry; or
    ///     <see langword="null"/> for a level that cannot inherit (the Settings default), which then has no
    ///     such entry.</param>
    /// <returns>The entries; "Inherit" has a <see langword="null"/> reference.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profiles"/> is
    ///     <see langword="null"/>.</exception>
    public static IReadOnlyList<LaunchProfileChoice> GetDefaultChoices(
        IReadOnlyList<LaunchProfile> profiles,
        string? storedReference,
        LaunchProfileResolution? inherited)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        // The stored choice as the entries name it: a removed profile reads as unset, and the Settings
        // default, which cannot inherit, then names the first profile
        var usable = Usable(profiles).ToList();
        var stored = Find(usable, storedReference)?.Id;
        if (inherited is null)
        {
            stored ??= usable.FirstOrDefault()?.Id;
        }

        var choices = new List<LaunchProfileChoice>();
        if (inherited is not null)
        {
            var label = inherited.Profile.Name ?? string.Empty;
            choices.Add(new LaunchProfileChoice(
                null,
                $"Inherit (now: {label})",
                $"Use the launch profile that applies without a choice here: {label} ({DescribeOrigin(inherited)}).",
                stored is null));
        }

        choices.AddRange(usable.Select(profile => new LaunchProfileChoice(
            profile.Id,
            profile.Name ?? string.Empty,
            $"Use {profile.Name}: {DescribeSpec(GetLaunchSpec(profile))}.",
            stored is not null && string.Equals(stored, profile.Id, StringComparison.OrdinalIgnoreCase))));
        return choices;
    }

    /// <summary>
    ///     Gets the profiles a menu can offer: those with a tool and an id.
    /// </summary>
    /// <param name="profiles">The profiles.</param>
    /// <returns>The profiles in order, skipping damaged entries the repair never keeps.</returns>
    private static IEnumerable<LaunchProfile> Usable(IReadOnlyList<LaunchProfile> profiles) =>
        profiles.Where(profile => profile?.AgentTool is not null && !string.IsNullOrEmpty(profile.Id));

    /// <summary>
    ///     Tells whether two profiles are the same stored profile (the same id, ignoring letter case).
    /// </summary>
    /// <param name="first">The first profile.</param>
    /// <param name="second">The second profile.</param>
    /// <returns><see langword="true"/> when both have the same non-blank id.</returns>
    private static bool IsSame(LaunchProfile first, LaunchProfile second) =>
        !string.IsNullOrEmpty(first.Id) && string.Equals(first.Id, second.Id, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    ///     Finds the profile a stored reference names, ignoring letter case and surrounding white space.
    /// </summary>
    /// <param name="profiles">The profiles that exist.</param>
    /// <param name="reference">The stored reference; may be <see langword="null"/>.</param>
    /// <returns>The profile, or <see langword="null"/> when the reference is unset or names no profile with
    ///     a tool.</returns>
    private static LaunchProfile? Find(IReadOnlyList<LaunchProfile> profiles, string? reference)
    {
        var id = LaunchProfileRules.RepairReference(reference, profiles);
        return id is null
            ? null
            : profiles.FirstOrDefault(profile =>
                profile?.AgentTool is not null && string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));
    }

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
