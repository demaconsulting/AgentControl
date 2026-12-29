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
  nothing; then the Settings default; then the implicit default.
- A choice of the implicit default stops the walk at its level; a choice of a missing profile is skipped; references
  and group names are compared ignoring letter case.
- Over the settings, the group hierarchy is walked outward and a cycle ends the walk.
- A profile launches its own tool, command and arguments; the implicit default the Settings tool with its arguments.
- The labels, origins and descriptions read as specified; the menus list the implicit default and every profile, with
  Inherit first for a repo or group, the current choice marked once.

#### Test Scenarios

**LaunchProfileResolver_Resolve_RepoChoice_Wins**: Covers `AgentControl-LaunchProfileResolver-RepoFirst`.

**LaunchProfileResolver_Resolve_NoRepoChoice_NearestGroupWins** and
**LaunchProfileResolver_Resolve_Settings_WalksTheGroupHierarchy**: The nearer group wins; an outer group applies alone;
over the settings the parent of a nested group is reached and a damaged two-group cycle is walked once. Cover
`AgentControl-LaunchProfileResolver-NearestGroup`.

**LaunchProfileResolver_Resolve_NoRepoOrGroupChoice_GlobalThenImplicitDefault**: Covers
`AgentControl-LaunchProfileResolver-GlobalThenImplicit`.

**LaunchProfileResolver_Resolve_ExplicitDefault_StopsTheWalk**: The implicit default chosen for the repo, for the
nearer group, and globally. Covers `AgentControl-LaunchProfileResolver-ExplicitDefaultStops`.

**LaunchProfileResolver_Resolve_MissingProfileAndLetterCase_SkippedAndIgnored**: Missing profiles at every level, a
case-sensitive dictionary and references in other letter cases. Covers
`AgentControl-LaunchProfileResolver-MissingProfileSkipped`.

**LaunchProfileResolver_GetLaunchSpec_ProfileOrImplicitDefault_ReturnsWhatTheLaunchRuns**: Covers
`AgentControl-LaunchProfileResolver-LaunchSpec`.

**LaunchProfileResolver_Labels_DescribeProfilesAndOrigins**: Covers `AgentControl-LaunchProfileResolver-Labels`.

**LaunchProfileResolver_GetLaunchOnceChoices_ListsDefaultAndProfilesMarkingCurrent** and
**LaunchProfileResolver_RepoHelpers_ResolveAndListChoices**: Cover
`AgentControl-LaunchProfileResolver-LaunchOnceChoices` (the latter also `-RepoFirst` and `-DefaultChoices` through the
repo helpers).

**LaunchProfileResolver_GetDefaultChoices_WithInherit_MarksStoredChoice** and
**LaunchProfileResolver_GetDefaultChoices_WithoutInherit_UnsetIsImplicitDefault**: Cover
`AgentControl-LaunchProfileResolver-DefaultChoices`.
