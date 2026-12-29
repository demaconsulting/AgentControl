### LaunchProfileResolver

#### Verification Approach

`LaunchProfileResolver` is verified with unit tests in `LaunchProfileResolverTests.cs`. The resolver is pure, so the
tests call it with three fixed profiles and literal group chains, group choices and settings, and compare the
resulting records; the real `LaunchProfileRules`, `AgentToolCatalog` and `RepoGroupName` are used, not substituted.
How the resolution behaves across a save and a load is verified by the Settings subsystem test
`Settings_LaunchProfiles_DefaultsSurviveSessionsResolveInOrderAndFallBackWhenRemoved`.

#### Test Environment

N/A - standard test environment (no files, windows or processes are involved).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- The repo's choice wins; without it the nearest group that chose wins, an outer group applying when the nearer chose
  nothing; then the Settings default; then, when that names no profile, the first profile, and with no profile at all
  the GitHub Copilot CLI profile a load would make - never an implicit default.
- A choice of a missing profile, or of the implicit default earlier development builds stored, is skipped as if
  unset; references and group names are compared ignoring letter case.
- Over the settings, the group hierarchy is walked outward and a cycle ends the walk.
- A profile launches its own tool, command and cleaned-up arguments.
- The origins and descriptions read as specified; the menus list only the user's profiles, with Inherit first for a
  repo or group, the current choice marked once, and the Settings picker marking the first profile when nothing is
  chosen.

#### Test Scenarios

**LaunchProfileResolver_Resolve_RepoChoice_Wins**: Covers `AgentControl-LaunchProfileResolver-RepoFirst`.

**LaunchProfileResolver_Resolve_NoRepoChoice_NearestGroupWins** and
**LaunchProfileResolver_Resolve_Settings_WalksTheGroupHierarchy**: The nearer group wins; an outer group applies alone;
over the settings the parent of a nested group is reached and a damaged two-group cycle is walked once. Cover
`AgentControl-LaunchProfileResolver-NearestGroup`.

**LaunchProfileResolver_Resolve_NoRepoOrGroupChoice_GlobalThenFirstProfile**: The global default; an unset global
default (the first profile, origin global); no profile at all (a GitHub Copilot CLI profile with no id). Covers
`AgentControl-LaunchProfileResolver-GlobalThenFirstProfile`.

**LaunchProfileResolver_Resolve_LegacyImplicitDefault_ReadsAsInherit**: `default` chosen for the repo (the global
default applies), for the nearer group (the outer group applies) and globally (the first profile). Covers
`AgentControl-LaunchProfileResolver-LegacyImplicitDefaultInherits`.

**LaunchProfileResolver_Resolve_MissingProfileAndLetterCase_SkippedAndIgnored**: Missing profiles at every level, a
case-sensitive dictionary and references in other letter cases. Covers
`AgentControl-LaunchProfileResolver-MissingProfileSkipped`.

**LaunchProfileResolver_GetLaunchSpec_Profile_ReturnsWhatTheLaunchRuns**: Covers
`AgentControl-LaunchProfileResolver-LaunchSpec`.

**LaunchProfileResolver_Labels_DescribeProfilesAndOrigins**: Covers `AgentControl-LaunchProfileResolver-Labels`.

**LaunchProfileResolver_GetLaunchOnceChoices_ListsProfilesMarkingCurrent** and
**LaunchProfileResolver_RepoHelpers_ResolveAndListChoices**: Cover
`AgentControl-LaunchProfileResolver-LaunchOnceChoices` (the latter also `-RepoFirst` and `-DefaultChoices` through the
repo helpers).

**LaunchProfileResolver_GetDefaultChoices_WithInherit_MarksStoredChoice** and
**LaunchProfileResolver_GetDefaultChoices_WithoutInherit_UnsetIsFirstProfile**: Cover
`AgentControl-LaunchProfileResolver-DefaultChoices`.
