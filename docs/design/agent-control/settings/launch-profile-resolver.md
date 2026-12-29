### LaunchProfileResolver

![Settings Structure](SettingsView.svg)

#### Purpose

`LaunchProfileResolver` decides which launch profile a repo launches with, what that launch runs, and the labeled
entries of the launch profile menus and pickers, so the cards, the menus and the launch agree. It is pure and
stateless: it reads `AppSettings` (or explicit inputs) and never changes them. Its behavior is specified by the unit
requirements `AgentControl-LaunchProfileResolver-RepoFirst`, `-NearestGroup`, `-GlobalThenImplicit`,
`-ExplicitDefaultStops`, `-MissingProfileSkipped`, `-LaunchSpec`, `-Labels`, `-LaunchOnceChoices` and
`-DefaultChoices`.

#### Data Model

`LaunchProfileResolver` is an `internal static class`. Its results are records in the same file:

- **LaunchProfileOrigin**: `enum` — `Repo`, `Group`, `Global`, `ImplicitDefault`: where a choice was made.
- **LaunchProfileResolution**(`LaunchProfile? Profile`, `LaunchProfileOrigin Origin`, `string? Group`) — `Profile` is
  `null` for the implicit default; `Group` names the group whose choice it is.
- **LaunchSpec**(`AgentToolKind Tool`, `string? CustomCommand`, `string? Arguments`) — what a launch runs.
- **LaunchProfileChoice**(`string? ProfileId`, `string Label`, `string ToolTip`, `bool IsCurrent`) — one menu entry;
  `ProfileId` is a profile id, `LaunchProfileRules.DefaultProfileId`, or `null` for "Inherit".

#### Key Methods

**Resolve** (core): `Resolve(profiles, repoProfileId, groupChainNearestFirst, groupProfileIds, globalProfileId)`.

- *Algorithm*: the first stored reference that `LaunchProfileRules.RepairReference` keeps wins, in this order: the
  repo's own (`AgentControl-LaunchProfileResolver-RepoFirst`), each group of the chain nearest first, looked up
  ignoring letter case (`-NearestGroup`), the global default (`-GlobalThenImplicit`). A reference to the implicit
  default stops the walk with `Profile = null` at that level (`-ExplicitDefaultStops`); a reference to a missing
  profile is skipped as unset (`-MissingProfileSkipped`). Nothing found gives the implicit default with origin
  `ImplicitDefault`; a global reference to the implicit default is the same as none.
- *Exceptions*: `ArgumentNullException` for a `null` list or dictionary.

**Resolve** (settings): `Resolve(AppSettings, string? repoProfileId, string? startGroup)` and `Resolve(AppSettings,
RecentRepo)` build the chain with **GetGroupChain** - the start group, then its parent from `AppSettings.GroupParents`
(looked up ignoring letter case and sanitized), and so on, a repeated group ending the walk so a damaged hierarchy
cannot loop. What a repo or group inherits is resolved with `repoProfileId = null` (from the repo's group, or the
group's parent).

**GetLaunchSpec**: A profile gives its own tool, custom command and arguments; `null` (the implicit default) gives
`AppSettings.AgentTool`, `CustomAgentCommand` and `GetAgentToolArguments(AgentTool)`
(`AgentControl-LaunchProfileResolver-LaunchSpec`).

**GetImplicitDefaultLabel** / **GetLabel** / **DescribeOrigin** / **DescribeSpec**: "Default (GitHub Copilot CLI)";
a profile's name; "set for this repo", "from the group *X*", "the default launch profile" or "from Settings"; the
tool's friendly name with the composed command line (`AgentControl-LaunchProfileResolver-Labels`).

**GetLaunchOnceChoices** / **GetRepoLaunchOnceChoices**: the implicit default (reference `default`) then every profile
in the user's order, the resolved one marked; each tooltip says the default stays as it is
(`AgentControl-LaunchProfileResolver-LaunchOnceChoices`).

**GetDefaultChoices** / **GetRepoDefaultChoices**: with an inherited resolution, "Inherit (now: *label*)" first; then
the implicit default and every profile. The stored reference is repaired first, so a removed profile marks Inherit;
without an inherited resolution (the Settings default) there is no Inherit entry and an unset choice marks the
implicit default (`AgentControl-LaunchProfileResolver-DefaultChoices`).

#### Error Handling

The public methods throw `ArgumentNullException` for `null` required arguments. Damaged stored values never throw:
they are read through `LaunchProfileRules.RepairReference` and `RepoGroupName.Sanitize`.

#### Dependencies

- **LaunchProfileRules** (same subsystem) — reading references.
- **AgentToolCatalog** (same subsystem) — labels and descriptions.
- **RepoGroupName** (same subsystem) — sanitizing and comparing group names.

#### Callers

- **RepoCardViewModel** (`LauncherUI`) — what to launch, the Launch label and tooltip, the card's menus.
- **MainWindowViewModel** (`LauncherUI`) — the group header's "Default launch profile" choices.
- **SettingsWindowViewModel** (`LauncherUI`) — the default launch profile picker.
