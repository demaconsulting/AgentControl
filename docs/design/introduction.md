# Introduction

This document provides the detailed design for the Agent Control, a .NET desktop launcher
application that lets a company distribute proprietary AI-agent configuration alongside
public source repositories without committing that content to source control. It covers
local software items (systems, subsystems, and units) and the OTS software items they
consume.

## Purpose

The purpose of this document is to describe the internal design of each software unit that
comprises the Agent Control. It captures data models, algorithms, key methods, and
inter-unit interactions at a level of detail sufficient for formal code review, compliance
verification, and future maintenance. A reviewer should be able to understand how each item
satisfies its requirements without reading source code. The document does not restate
requirements; it explains how they are realized.

## Scope

Local items:

- **AgentControl**: system, subsystem, and unit design for all local components.

Runtime OTS items (shipped with the application):

- **Avalonia**: integration and usage design.
- **Material.Icons.Avalonia**: integration and usage design.
- **Microsoft.Extensions.Logging.Abstractions**: integration and usage design.
- **NuGetCaching**: integration and usage design.
- **Serilog**: integration and usage design.

OTS tools (build, test, packaging, and documentation tooling that never ships):

- **BuildMark**, **CanvasNet**, **FileAssert**, **FlaUI**, **LintMark**, **PrintMark**, **ReqStream**, **ReviewMark**,
  **SarifMark**, **SbomMark**, **SonarMark**, **SonarScanner**, **SysML2Tools**, **TextLint**, **VersionMark**,
  **WiX Toolset**, **xUnit**, and **YamlLint**: integration and usage design.

The following topics are out of scope:

- Design documents are not produced for the test projects or build pipeline CI configuration
- The internal design of OTS software items is excluded; only integration and usage design is documented

## Software Structure

The software structure is modeled in SysML2 under `docs/sysml2/` and rendered to the diagram below by SysML2Tools as
part of the build pipeline. AI agents should query the SysML2 model directly (see the `sysml2tools-query` skill) rather
than parsing this diagram or the prose elsewhere in this document. The runtime OTS items that ship inside the
application (Avalonia, Material.Icons.Avalonia, Microsoft.Extensions.Logging.Abstractions, NuGetCaching, and Serilog)
are parts of the system, defined in `docs/sysml2/model/ots.sysml`, and each unit that uses one declares a dependency on
it; the OTS tools are parts of the separate `Toolchain` in `docs/sysml2/model/tools.sysml`, never of the system (see
`docs/design/ots.md`). The system has twelve subsystems: `LauncherUI`, `AgentPackageManagement`, `PackageCredentials`
(credentials for package servers), `RepoSync`, `RepoConfig`, `AgentToolLauncher`, `GitIntegration`, `Settings`,
`Logging`, `Startup`, `Utilities` and `UpdateCheck` (the check for a newer AgentControl release), plus the top-level
`Program` unit. `UpdateCheck` is a subsystem of its own because no other fits: it is AgentControl's only outbound
interface besides the package sources and the git remotes of the user's repositories (GitHub's REST API), and the
package subsystem's registry, cache and credentials must never see the application's own updates; its
`GitHubReleaseClient` asks GitHub anonymously for the latest release and `UpdatePolicy` holds the pure rules of when to
check and what to announce, while `UpdateNoticeViewModel` (in `LauncherUI`) shows the notice under the app bar, carries
out its choices and answers the About window's "Check for updates". Of the units, `GitCredentialClient` (in
`GitIntegration`) and `SignatureVerificationSupport` (in `AgentPackageManagement`) belong to the package-authenticity
and saved-sign-in features, and `PackageContentIdentity` (in `AgentPackageManagement`) to the package-content-integrity
feature. `GitSourceProvider`, `GitRepositoryAddress` and `GitTagPattern` (in `AgentPackageManagement`) and
`GitRemoteClient` (in `GitIntegration`) belong to the Git repository source feature. `RepoGroupName` (in `Settings`) is
the unit holding the rules for the names of the user's repo groups, `RepoGroupHierarchy` (in `Settings`) the unit
holding the rules for how those groups nest (which group is inside which, the order within a level, which moves keep the
tree a tree and how a stored tree is repaired), `AgentToolCatalog`, `LaunchProfileRules` and `LaunchProfileResolver` (in
`Settings`) belong to the launch-profile feature, the only way to choose what a launch runs - the one place of each
agent tool's facts (command, names, the help of its arguments), the rules and repair of launch profiles (including the
profile made from the agent tool older settings stored), and the decision which profile a repo launches with (its own,
its nearest group's, else the Settings default) - with `LaunchProfilesViewModel` (in `LauncherUI`, with its
`LaunchProfilesWindow` view, a
supporting type) the view model of the launch profile editor opened from Settings, and `RepoImageLocator`,
`RepoGroupHeaderViewModel`, `GroupNameViewModel` and `DialogBehavior` (in `LauncherUI`) belong to the repo-picture,
repo-group and dialog features; `SwitchBranchViewModel` (in `LauncherUI`, with its `SwitchBranchWindow` view, a
supporting type) is the view model of the dialog in which the user chooses the branch a repo card is switched to;
`GroupSwitchBranchViewModel` (in `LauncherUI`, with its `GroupSwitchBranchWindow` view, a supporting type) is the view
model of the dialog in which the user chooses the branch every repo of a group is switched to, reading each repo's
branches live, and `GroupBranchCoverage` (in `LauncherUI`) holds the pure rules of that group switch - which branch
names the group's repos share and how far, and what the switch does with each repo; `CloneRepositoryViewModel` (in
`LauncherUI`, with its `CloneRepositoryWindow` view, a supporting type) is the view model of the dialog in which the
user enters the address, folder and group of a repository to clone; `GlobalProgressViewModel` (in `LauncherUI`) backs
the progress strip under the app bar that shows bulk work (adding repositories, cloning a repository, refreshing the
cards at start-up and after Settings are saved, and a group's Pull all, Refresh and Switch branch); `RepoRefreshQueue`
(in `LauncherUI`) is the one queue every lazy read of a repo's state goes through, two at a time; `GroupOperationRunner`
(in `LauncherUI`) runs the operations that act on many repo cards at once - the clean of the selected cards and a
group's Pull all, Refresh and Switch branch - with their progress and Cancel in the strip, their shared reading of the
package sources and their summaries, while `MainWindowViewModel` decides which cards they act on;
`PackageSourceReadRound` (in `AgentPackageManagement`) is what the reads of one such operation share so that each
package source is read once and a source's sign-in is asked for at most once; `SettingsWriter` (in `Settings`) writes
the settings in the background, so the window never waits for the settings file; `BlockingCallGuard` (in `Utilities`)
lets the tests refuse a git or disk call made on the UI thread; `BackgroundPackageSourceProvider` is a documented
supporting type of the `PackageSourceRegistry` unit (in `AgentPackageManagement`), not a unit: the registry wraps every
built-in package source in it so that listing and acquiring a package, and hashing what was delivered, run on the thread
pool; `PathEllipsisText`, `ColorPalettePanel` (the shared content of the card and group color pop-ups),
`LaunchProfileMenus` (fills the card's Launch drop-down and the card's and group header's Default launch profile menus),
`ThemePreferenceDisplayNameConverter`, `GroupIndentConverter` (turns a nesting depth into the indentation of a header or
card), `RepoListBox` (the repo list control that keeps a multi-selection while a selected card is pressed to start a
drag) and `BackgroundWorkRunner` (the seam that runs file-system and git reads off the UI thread; the only way a repo
card starts blocking work) are documented supporting types of `LauncherUI`, not units; so are `UiTaskRunner` (the one
exception boundary of the windows' asynchronous event handlers), `RangeObservableCollection` (a collection whose range
changes raise one notification, behind the repo lists) and `RepoImageLoadLimiter` (the shared bound on the repo
pictures looked up at once, documented with `RepoImageLocator`); `PackageSourceProviderFactory` (in
`AgentPackageManagement`) builds the package source providers and registries from one place and is a supporting type of
the `PackageSourceRegistry` unit.

![Software Structure](SoftwareStructureView.svg)

The diagram below complements the structure view by showing how the parts work together at run time: the developer
picks a repo in LauncherUI, which acquires the pinned agent package from its package source, extracts its agent folders
into the repo, records the pin in `.agentcontrol.json`, and launches the agentic CLI tool in that repo, with
`GitIntegration` running the user's own git executable.

![AgentControl architecture: the developer launches from LauncherUI, which orchestrates AgentPackageManagement (package
sources), RepoSync (agent folders in the developer's repo), RepoConfig (the .agentcontrol.json pin file),
AgentToolLauncher (the agentic CLI tool), PackageCredentials, GitIntegration (the git executable) and UpdateCheck (the
GitHub REST API's latest AgentControl release), supported by Settings, Logging, Startup and Utilities](architecture.svg)

## Folder Layout

- **src/** - source files and projects
  - **DemaConsulting.AgentControl/** - main Avalonia desktop application source
    - **LauncherUI/** - main window, repo cards, package-selection, settings, package-source editor (including the
      signature options and "Forget saved sign-in") and sign-in windows; the user's groups - nested as a tree, with
      their colors, order (header menu, drag and drop), sorting by name and the two ways to delete one - and the
      selection of several repo cards to move or remove together, adding several repos at once (multi-select picker and
      folders dropped from the file manager, checked in the background, with progress and Cancel in the global progress
      strip under the app bar, `GlobalProgressViewModel`, and a Retry/Discard question when the add cannot be saved),
      the shared repo refresh queue (`RepoRefreshQueue`), the runner of the operations on many cards
      (`GroupOperationRunner`), the background-work seam (`BackgroundWorkRunner`), the branch
      dialog of a card (`SwitchBranchViewModel`, `SwitchBranchWindow`), the branch dialog of a group and the rules of a
      group's switch (`GroupSwitchBranchViewModel`, `GroupSwitchBranchWindow`, `GroupBranchCoverage`), the clone dialog
      of the app bar
      (`CloneRepositoryViewModel`, `CloneRepositoryWindow`), the release notice under the progress strip
      (`UpdateNoticeViewModel`), the launch profile editor (`LaunchProfilesViewModel`, `LaunchProfilesWindow`) with
      the card's split Launch button and the Default launch profile menus (`LaunchProfileMenus`) and the
      About window with its banner and its "Check for updates"
    - **AgentPackageManagement/** - package source model, source providers (zip folder, NuGet
      folder and server, Git repository) and registry (which wraps each built-in provider in
      `BackgroundPackageSourceProvider`, so its work runs off the UI thread), package discovery, version comparison and
      caching, the shared source-read round of an operation over many repos (`PackageSourceReadRound`),
      the content identity of a delivered package, and the platform
      check for package-signature verification
    - **PackageCredentials/** - credentials for package servers: server origin, in-memory session
      store, per-operation credential callback, the contract of the user's own credential store,
      and log redaction
    - **RepoSync/** - package extraction (zip, unpacked NuGet package folder or a Git package's layout folder) and
      release-notes viewing
    - **RepoConfig/** - per-repo pin file persistence (package, version and the content identity of the files; no
      package source and no Git commit)
    - **AgentToolLauncher/** - shell detection, composing the agent tool's command line from its command and the user's
      arguments, and agent-tool process launching
    - **GitIntegration/** - git status/pull/branch queries, fetching, switching branches and cloning a repository, the
      repository-root check, the user's Git credential helper
      (saved package-feed sign-ins) and hardened git against remote repositories (the Git package source)
    - **Settings/** - application-wide settings persistence (including the package sources, the user's repo
      groups and their hierarchy, card colors, group colors, group order and theme, and the release-check choices -
      whether to check, the time of the last check, the skipped version and the end of a reminder; `SettingsStore`,
      which repairs
      unusable stored values on load - an unknown card color reads as automatic, unknown or stale group colors and
      positions are dropped, and a damaged group hierarchy is repaired), the `SettingsWriter` unit, which writes the
      settings in the background, the `RepoGroupName` unit, the rules for the names of the user's repo groups, and the
      `RepoGroupHierarchy` unit, the rules for how those groups nest; the launch profiles: the
      `LaunchProfile` data type, the `AgentToolCatalog` unit (each agent tool's command, names and arguments help),
      the `LaunchProfileRules` unit (rules and repair of profiles) and the `LaunchProfileResolver` unit
      (which profile a repo launches with)
    - **Logging/** - diagnostic file logging setup
    - **Startup/** - startup-argument parsing
    - **Utilities/** - shared utilities subsystem (safe path combination, the test-enabled blocking-call guard)
    - **UpdateCheck/** - the check for a newer AgentControl release: the anonymous GitHub latest-release client
      (`GitHubReleaseClient`, with its result types) and the rules of the notice (`UpdatePolicy`)
  - **DemaConsulting.AgentControl.Msi/** - WiX Toolset MSI installer project
- **test/** - test projects
  - **DemaConsulting.AgentControl.Tests/** - unit, subsystem and headless-window tests, plus test support
    (an in-process NuGet V3 mock feed, a real signed-package fixture, stub and real git credential
    helpers, a stub git for the remote client and a real-repository fixture for the Git source,
    fake credential prompt and remembered-credential store, list logger, a fake HTTP handler for the release client)
  - **DemaConsulting.AgentControl.UiTests/** - FlaUI end-to-end UI test project (with an in-process stand-in for
    GitHub's latest-release resource, so no test contacts GitHub)

## Document Conventions

Throughout this document:

- Class names, method names, property names, and file names appear in `monospace` font.
- The word **shall** denotes a design constraint that the implementation must satisfy.
- Section headings within each unit chapter follow a consistent structure: overview, data model,
  methods/algorithms, and interactions with other units.
- Text tables are used in preference to diagrams, which may not render in all PDF viewers.

## Companion Artifact Structure

Local software items have corresponding artifacts in parallel directory trees:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#)

OTS items have integration/usage design documentation parallel to system folders; OTS tools use an extra `tools/`
folder:

- Requirements: `docs/reqstream/ots/{ots-name}.yaml` (tools: `docs/reqstream/ots/tools/{tool-name}.yaml`)
- Design: `docs/design/ots/{ots-name}.md` (tools: `docs/design/ots/tools/{tool-name}.md`)
- Verification: `docs/verification/ots/{ots-name}.md` (tools: `docs/verification/ots/tools/{tool-name}.md`)

Review-sets: defined in `.reviewmark.yaml`

## References

- Agent Control User Guide
- Agent Control Repository (<https://github.com/demaconsulting/AgentControl>)
