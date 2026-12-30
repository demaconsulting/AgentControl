### LaunchProfileResolver

![Settings Structure](SettingsView.svg)

#### Purpose

`LaunchProfileResolver` decides which launch profile a repo launches with, what that launch runs, and the labeled
entries of the launch profile menus and pickers, so the cards, the menus and the launch agree. It is pure and
stateless: it reads `AppSettings` (or explicit inputs) and never changes them. Launch profiles are the only way to
choose what a launch runs, so there is no implicit default: every resolution is a profile and every menu lists only
the user's profiles (the repo and group menus also "Inherit"). Its behavior is specified by the unit requirements
`AgentControl-LaunchProfileResolver-RepoFirst`, `-NearestGroup`, `-GlobalThenFirstProfile`,
`-LegacyImplicitDefaultInherits`, `-MissingProfileSkipped`, `-LaunchSpec`, `-Labels`, `-LaunchOnceChoices` and
`-DefaultChoices`.

#### Data Model

`LaunchProfileResolver` is an `internal static class`. Its results are records in the same file:

- **LaunchProfileOrigin**: `enum` — `Repo`, `Group`, `Global`: where a choice was made.
- **LaunchProfileResolution**(`LaunchProfile Profile`, `LaunchProfileOrigin Origin`, `string? Group`) — `Profile` is
  never `null`; `Group` names the group whose choice it is.
- **LaunchSpec**(`AgentToolKind Tool`, `string? CustomCommand`, `string? Arguments`) — what a launch runs.
- **LaunchProfileChoice**(`string? ProfileId`, `string Label`, `string ToolTip`, `bool IsCurrent`) — one menu entry;
  `ProfileId` is a profile id, or `null` for "Inherit".

#### Key Methods

**Resolve** (core): `Resolve(profiles, repoProfileId, groupChainNearestFirst, groupProfileIds, globalProfileId)`.

- *Algorithm*: the first stored reference that names an existing profile (through
  `LaunchProfileRules.RepairReference`) wins, in this order: the repo's own
  (`AgentControl-LaunchProfileResolver-RepoFirst`), each group of the chain nearest first, looked up ignoring letter
  case (`-NearestGroup`), the global default (`-GlobalThenFirstProfile`). A reference to a missing profile is skipped
  as unset (`-MissingProfileSkipped`), and so is `default`, the implicit default that earlier development builds stored
  (`-LegacyImplicitDefaultInherits`). When the global default names no profile the first profile is used (origin
  `Global`); loaded settings always hold a profile and a global default that names one (see `AppSettings`), so this is
  a safeguard. Settings that hold no profile at all (built in memory, never loaded) resolve to a transient GitHub
  Copilot CLI profile made by `LaunchProfileRules.CreateToolProfile` - the one a load would make - which has no id and
  is in no menu.
- *Exceptions*: `ArgumentNullException` for a `null` list or dictionary.

**Resolve** (settings): `Resolve(AppSettings, string? repoProfileId, string? startGroup)` and `Resolve(AppSettings,
RecentRepo)` build the chain with **GetGroupChain** - the start group, then its parent from `AppSettings.GroupParents`
(looked up ignoring letter case and sanitized), and so on, a repeated group ending the walk so a damaged hierarchy
cannot loop. What a repo or group inherits is resolved with `repoProfileId = null` (from the repo's group, or the
group's parent).

**GetLaunchSpec**: A profile gives its own tool, custom command and cleaned-up arguments
(`AgentControl-LaunchProfileResolver-LaunchSpec`).

**DescribeOrigin** / **DescribeSpec**: "set for this repo", "from the group *X*" or "the default launch profile"; the
tool's friendly name with the composed command line (`AgentControl-LaunchProfileResolver-Labels`). A profile is shown
by its name.

**GetLaunchOnceChoices** / **GetRepoLaunchOnceChoices**: every profile in the user's order, the resolved one marked;
each tooltip says the default stays as it is (`AgentControl-LaunchProfileResolver-LaunchOnceChoices`).

**GetDefaultChoices** / **GetRepoDefaultChoices**: with an inherited resolution, "Inherit (now: *name*)" first; then
every profile. The stored reference is repaired first, so a removed profile marks Inherit; without an inherited
resolution (the Settings default) there is no Inherit entry and a choice that names no profile marks the first
profile (`AgentControl-LaunchProfileResolver-DefaultChoices`).

#### Error Handling

The public methods throw `ArgumentNullException` for `null` required arguments. Damaged stored values never throw:
they are read through `LaunchProfileRules.RepairReference` and `RepoGroupName.Sanitize`.

#### Dependencies

- **AppSettings**, **RecentRepo**, **LaunchProfile** (data types, same subsystem) — the settings, the repo and the
  profiles it resolves against and describes; `LaunchProfile` is also what `GetLaunchSpec` reads.
- **LaunchProfileRules** (same subsystem) — reading references.
- **AgentToolCatalog** (same subsystem) — labels and descriptions.
- **RepoGroupName** (same subsystem) — sanitizing and comparing group names.

#### Callers

- **RepoCardViewModel** (`LauncherUI`) — what to launch, the Launch label and tooltip, the card's menus.
- **MainWindowViewModel** (`LauncherUI`) — the group header's "Default launch profile" choices.
- **SettingsWindowViewModel** (`LauncherUI`) — the default launch profile picker.
