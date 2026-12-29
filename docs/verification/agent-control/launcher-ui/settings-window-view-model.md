### SettingsWindowViewModel

#### Verification Approach

`SettingsWindowViewModel` is verified with unit tests defined in
`SettingsWindowViewModelTests.cs`. No Avalonia `Window` is constructed; tests exercise the
view-model class directly against real `AppSettings` values and an injected folder-exists check
(so no real folders are needed and a check can be made slow or failing on purpose). The server-source
behavior is in `SettingsWindowServerSourceTests.cs`, which also drives the headless Settings and editor
windows; the provider factory that the editor's connection test uses is replaced by a fake there. The Git-source
behavior (the Add menu's fourth item, the row of a Git source, the removal warning and the refusal of unusable Git
settings) is in `SettingsWindowGitSourceTests.cs`, with a folder check that records what it is asked so a remote
repository can be shown never to be asked about. The window is exercised by the headless Avalonia tests in
`DialogWindowTests.cs` and, end to end with the
editor dialogs, by the FlaUI tests.

#### Test Environment

N/A - standard test environment.

#### Acceptance Criteria

- All unit tests pass with zero failures.
- Editable properties and the source list are seeded from the current application settings on
  construction, and a null initial settings value is rejected.
- The custom-agent-tool indicator reflects only whether the selected tool is a well-known
  built-in tool.
- Saving invokes the owner's callback with the current values, including the edited source list,
  and raises `Saved`.
- `AvailableShellPreferences` is non-empty, has no duplicate entries, starts with a blank
  auto-detect entry, and contains the expected OS-appropriate preset names.
- A source location that embeds a credential is refused with a message that does not repeat it,
  and nothing is saved.
- The source list shows each source and a folder status without blocking the caller; a folder
  that cannot be examined shows as missing and pending checks are abandoned on dispose; a server source is
  shown as an "Online source" without any check.
- A NuGet server source can be added and edited through the server editor.
- A Git repository source can be added through the Git editor, is listed with the Git icon and kind name, as an
  "Online source" (without any folder check) when its address is remote and with its folder status when it is a local
  path, is
  saved with its address, tag pattern, folder and package name, and a Git source with unusable settings is refused on
  save with a message.
- Add, edit and remove change the list as documented, and a removal's warning names the repos that get their
  agent package from the source and says that those repos use another configured source delivering the identical
  files, or show a package source problem if there is none.
- A new source's alias must differ from every configured alias, ignoring case.
- The theme choices are system default, light and dark in that order; the theme starts from the saved choice, the
  system default when none was saved; and the chosen theme reaches the owner's save callback with the other settings.

#### Test Scenarios

**SettingsWindowViewModel_Seed_SeedsFromSettingsAndRejectsNull**: The constructor seeds every
editable property from a fully-populated initial `AppSettings`, and rejects a null initial
settings value with `ArgumentNullException`. This scenario is tested by
`SettingsWindowViewModel_Constructor_SeedsPropertiesFromInitialSettings` and
`SettingsWindowViewModel_Constructor_NullInitial_ThrowsArgumentNullException`, covering
`AgentControl-SettingsWindowViewModel-Seed`.

**SettingsWindowViewModel_CustomAgentTool_ReflectsWellKnownVsCustomSelection**:
`IsCustomAgentToolSelected` is false for a well-known built-in tool, and setting `AgentTool` to
`Custom` toggles it to true. This scenario is tested by
`SettingsWindowViewModel_IsCustomAgentToolSelected_WellKnownTool_ReturnsFalse` and
`SettingsWindowViewModel_AgentTool_SetToCustom_TogglesIsCustomAgentToolSelected`, covering
`AgentControl-SettingsWindowViewModel-CustomAgentTool`.

**SettingsWindowViewModel_Save_InvokesCallbackAndRaisesSaved**: `SaveCommand` invokes the
`onSave` callback with the current property values and raises `Saved`; a location holding a URL
with user information and a sentinel password does not invoke the callback or raise `Saved`,
sets `HasError`, and the message does not contain the password; when the callback throws
`InvalidOperationException` the window stays open with `HasError` set and `Saved` is not raised. This scenario is
tested by
`SettingsWindowViewModel_SaveCommand_Execute_InvokesOnSaveWithCurrentValuesAndRaisesSaved`,
`SettingsWindowViewModel_Save_SourceLocationWithEmbeddedCredential_IsRefusedWithErrorMessage` and
`SettingsWindowViewModel_SaveCommand_OnSaveThrowsInvalidOperation_ShowsErrorAndDoesNotRaiseSaved`,
covering `AgentControl-SettingsWindowViewModel-Save`.

**SettingsWindowViewModel_Save_WhileSaving_SaveDisabledAndSavedRaisedAfter**: With an `onSave` callback whose task the
test completes, Save is started and clicked a second time while the task runs: the callback was called once, Save is
unavailable (`CanExecute` false) and `Saved` has not been raised; once the task completes, `Saved` is raised and Save is
available again. This scenario is tested by `SettingsWindowViewModel_Save_WhileSaving_SaveDisabledAndSavedRaisedAfter`,
covering `AgentControl-SettingsWindowViewModel-Save`.

**SettingsWindowViewModel_ShellPreferencePresets_NonEmptyBlankFirstNoDuplicatesAndOsAppropriate**:
`AvailableShellPreferences` is checked for being non-empty with a blank first entry, for having
no duplicate entries, and for matching the expected preset names for the OS the test runs on
(`pwsh`/`powershell`/`cmd` on Windows, `bash`/`zsh`/`sh` elsewhere). This scenario is tested by
`SettingsWindowViewModel_AvailableShellPreferences_IsNonEmptyWithBlankFirstEntry`,
`SettingsWindowViewModel_AvailableShellPreferences_NoDuplicateEntries`, and
`SettingsWindowViewModel_AvailableShellPreferences_CurrentOs_ContainsExpectedPresets`, covering
`AgentControl-SettingsWindowViewModel-ShellPreferencePresets`.

**SettingsWindowViewModel_SourceList_ListsSourcesAndChecksFoldersWithoutBlocking**: The configured
sources are listed in order, an empty configuration reports no sources, a slow folder check shows
a "checking" state and then its result while the constructor returns immediately, a missing or
failing check shows as missing, disposing cancels pending checks, and a saved server source is listed as
"Online source" - a neutral status with the cloud icon - without the folder check ever running for it. This
scenario is tested by
`SettingsWindowViewModel_Constructor_ListsConfiguredSourcesInOrder`,
`SettingsWindowViewModel_Constructor_NoSources_ReportsHasNoSources`,
`SettingsWindowViewModel_Constructor_FolderCheckSlow_ShowsCheckingThenResultWithoutBlocking`,
`SettingsWindowViewModel_FolderCheck_MissingOrFailing_ShowsMissing`,
`SettingsWindowViewModel_Dispose_CancelsPendingFolderChecks`, and
`SettingsWindowViewModel_SaveServerSource_ListsItAsOnlineSourceAndPersistsIt`, covering
`AgentControl-SettingsWindowViewModel-SourceList`.

**SettingsWindowViewModel_AddSource_AddsEachKindOfSource**: The add commands
request an editor for each source kind (including the NuGet server, whose editor is in server mode), and
saving an editor adds and selects a zip or NuGet source, keeping the NuGet package identifiers. This scenario is
tested by
`SettingsWindowViewModel_AddCommands_RaiseEditorRequestedForNewSourceOfEachKind`,
`SettingsWindowViewModel_AddZipSource_EditorSaved_AddsAndSelectsSource`,
`SettingsWindowViewModel_AddNuGetFolderSource_EditorSaved_KeepsPackageIds` and
`SettingsWindowViewModel_AddNuGetServerSourceCommand_RequestsServerEditor`, covering
`AgentControl-SettingsWindowViewModel-AddSource`.

**SettingsWindowViewModel_AddGitSource_RequestsTheGitEditorAndListsTheSourceAsOnlineSource**: The Git add command
requests an editor in Git mode for a new source (titled "Add Git Repository"); saving that editor with an https address,
a tag pattern, a folder and a package name lists the source with the Git icon and the kind name "Git repository", as
"Online source" - the folder check is never asked about it - and saving the settings passes the source to the owner with
its address, tag pattern, folder and package name; a Git source on a local path gets the folder status instead (found
or not found). Removing a Git source warns, like any source, by name and by how many repos get their agent package
from it, and
saving settings that hold a Git source whose tag pattern has no version placeholder, whose address embeds a credential,
whose folder inside the repository leaves the repository or whose package name has characters a name may not have (as
a hand-edited settings file could) is refused, one test per field: the owner's callback is not invoked, the window does
not report saved and the explanation is shown, without repeating the address, the folder or the name that was
rejected.
This scenario is tested by
`SettingsWindowViewModel_AddGitSourceCommand_RequestsGitEditor`,
`SettingsWindowViewModel_SaveGitSource_ListsItAsOnlineSourceAndPersistsIt`,
`SettingsWindowViewModel_SaveGitSource_PersistsAddressPatternFolderAndPackageName`,
`SettingsWindowViewModel_GitSourceWithLocalPath_ShowsFolderStatus`,
`SettingsWindowViewModel_RemoveGitSource_WarnsAboutPinnedRepos`,
`SettingsWindowViewModel_Save_GitSourceWithBadTagPattern_IsRefusedWithErrorMessage`,
`SettingsWindowViewModel_Save_GitSourceWithBadAddress_IsRefusedWithErrorMessage`,
`SettingsWindowViewModel_Save_GitSourceWithBadSubfolder_IsRefusedWithErrorMessage` and
`SettingsWindowViewModel_Save_GitSourceWithBadPackageName_IsRefusedWithErrorMessage`, covering
`AgentControl-SettingsWindowViewModel-AddGitSourceMenu`, `-GitSourceRowStatus`, `-GitSourceLocalFolderStatus`,
`-GitSourcePersisted`, `-RefuseInvalidGitSource` (tag pattern), `-RefuseInvalidGitAddress`,
`-RefuseInvalidGitSubfolder`, `-RefuseInvalidGitPackageName` and, for the
removal warning, `-RemoveSource` (each prefixed `AgentControl-SettingsWindowViewModel`). The window's menu item for
Git (the fourth item, with the Git icon) is shown by `SettingsWindow_AddGitSourceButton_IsInTheAddMenuAndOpensGitEditor`
in the same test file, cited by the `LauncherUI` subsystem requirement `AgentControl-LauncherUI-AddSourceMenu`.

**SettingsWindowViewModel_EditSource_ReplacesTheSourceInPlace**: An edit replaces the source in place keeping its
alias, and editing a listed server opens the server editor whose connection test goes through the supplied provider
factory. This scenario is tested by
`SettingsWindowViewModel_EditSource_EditorSaved_ReplacesSourceInPlaceKeepingAlias` and
`SettingsWindowViewModel_EditServerSource_OpensServerEditorThatTestsThroughTheFactory`, covering
`AgentControl-SettingsWindowViewModel-EditSource`.

**SettingsWindowViewModel_RemoveSource_WarnsAboutDependentReposBeforeRemoval**: The remove command requests a removal
for the selected source, and a removal's warning counts the repos that get their agent package from the source
("1 repo gets its agent package from 'X'. Without it those repos use another configured source that delivers the
identical files; if there is none they will show a "Package source problem"."), or says in general that repos that
get their package from the source will use another configured source, before the source is removed. This scenario
is tested by
`SettingsWindowViewModel_RemoveSourceCommand_RaisesRemoveRequestedForSelectedSource` and
`SettingsWindowViewModel_RemoveSource_WarnsAboutPinnedReposAndRemoves`, covering
`AgentControl-SettingsWindowViewModel-RemoveSource`.

**SettingsWindowViewModel_Save_WritesTheResultingSourcesInOrder**: After additions, an edit and a removal, the
saved settings hold the resulting list in order. This scenario is tested by
`SettingsWindowViewModel_Save_AfterAddEditRemove_WritesResultingSourcesInOrder`, covering
`AgentControl-SettingsWindowViewModel-SaveResultingSources`.

**SettingsWindowViewModel_AliasUnique_DuplicateIgnoringCaseCannotBeSaved**: An editor created for a
new source cannot be saved with an alias already configured under a different letter case. This
scenario is tested by
`SettingsWindowViewModel_AddSource_AliasAlreadyConfiguredIgnoringCase_EditorCannotSave`, covering
`AgentControl-SettingsWindowViewModel-AliasUnique`.

**SettingsWindowViewModel_Appearance_OffersSystemLightAndDarkInOrder**: A view model built from settings without a
theme offers system default, light and dark in that order. This scenario is tested by
`SettingsWindowViewModel_Theme_DefaultsToSystemAndIsSavedWithSettings`, covering
`AgentControl-SettingsWindowViewModel-Appearance`.

**SettingsWindowViewModel_Appearance_StartsFromSavedTheme**: A view model built from settings without a theme starts
at the system default, and one built from settings that saved the light theme starts at light. This scenario is
tested by `SettingsWindowViewModel_Theme_DefaultsToSystemAndIsSavedWithSettings`, covering
`AgentControl-SettingsWindowViewModel-AppearanceStartsFromSaved`.

**SettingsWindowViewModel_Appearance_ChosenThemeIsSaved**: After the dark theme is chosen and saved, the owner's
save callback receives settings whose theme is dark. This scenario is tested by
`SettingsWindowViewModel_Theme_DefaultsToSystemAndIsSavedWithSettings`, covering
`AgentControl-SettingsWindowViewModel-AppearanceSaved`.

**SettingsWindowViewModel_KeepShellOpen_StartsFromSavedAndIsSavedWithSettings**: A view model built from settings
without a saved choice starts with keep-shell-open on; clearing it and saving gives the owner's save callback settings
whose choice is off; a view model built from settings whose choice is off starts off; and saving without touching the
choice keeps it on (the property is copied into the saved settings, so saving never resets it). This scenario is tested
by `SettingsWindowViewModel_KeepShellOpen_DefaultsToOnAndIsSavedWithSettings`, covering
`AgentControl-SettingsWindowViewModel-KeepShellOpen`.

The picker's friendly theme names belong to the supporting type `ThemePreferenceDisplayNameConverter` and are
checked by `ThemePreferenceDisplayNameConverterTests` at the `LauncherUI` subsystem level.

**SettingsWindowViewModel_UpdateCheckSetting_SeededAndSaved**: A view model without a saved choice starts with
**Check for new versions of AgentControl** on, one built from settings with it off starts off, and turning it off and
saving passes it off to the owner (`SettingsWindowViewModel_CheckForUpdates_SeededDefaultsToOnAndSaved`), covering
`AgentControl-SettingsWindowViewModel-UpdateCheckSetting`.

**SettingsWindowViewModel_UpdateChoices_ShownKeptAndReset**: Over settings with version 1.3.0 skipped and a reminder
three weeks ahead of a fake clock, the description reads "Skipped version: 1.3.0. Release notices paused until {local
date and time}."; a save passes both unchanged; Reset is executable, clears both, and the next save passes neither;
afterwards Reset is no longer executable and the description reads "No version is skipped and no reminder is set."
(`SettingsWindowViewModel_UpdateChoices_ShownAndResetClearsThemOnSave`), covering
`AgentControl-SettingsWindowViewModel-UpdateChoicesReset`.

**SettingsWindowViewModel_UpdateChoices_EndedOrImplausibleReminder**: Over settings whose only choice is a reminder
that ended a day before the fake clock, or one a year ahead of it, the description reads "No version is skipped and no
reminder is set.", Reset is not executable and a save passes no reminder
(`SettingsWindowViewModel_UpdateChoices_EndedOrImplausibleReminder_NotShownAndClearedOnSave`), covering
`AgentControl-SettingsWindowViewModel-UpdateChoicesReset`.

**SettingsWindowViewModel_AgentToolArguments_SwitchingTools_RemembersArgumentsPerTool**: Arguments typed for one tool,
the stored arguments of another, switching back and forth, then Save: a typed line break shows as a space at once,
nothing carries over and both tools' arguments are saved on one line. Covers
`AgentControl-SettingsWindowViewModel-AgentToolArguments`.

**SettingsWindowViewModel_AgentToolArgumentsHelp_ToolChanged_FollowsTool**: Covers
`AgentControl-SettingsWindowViewModel-AgentToolArgumentsHelp`.

**SettingsWindowViewModel_DefaultLaunchProfile_ListedSelectedAndSaved**: The picker lists the implicit default named
after the tool (renamed when the tool changes, keeping the selection) and the profile, starts on the stored default,
and saves it, the implicit default as none. Covers `AgentControl-SettingsWindowViewModel-DefaultLaunchProfile`.

**SettingsWindowViewModel_DefaultLaunchProfileChoices_ArgumentsOrCommandEdited_Rebuilt**: Typing arguments for the
Settings tool, then choosing the custom tool and typing a command, updates the implicit default's tooltip each time,
while the chosen profile stays selected. Covers `AgentControl-SettingsWindowViewModel-DefaultLaunchProfile`.

**SettingsWindowViewModel_LaunchProfilesEditor_AppliedOnOkIgnoredOnCancel**: The editor opened by the command counts
the places a profile is used (a repo in other letter case and the Settings default); Cancel changes nothing; OK after
removing the default profile updates the list and resets the default to the implicit default, and Save writes the
remaining profile. Covers `AgentControl-SettingsWindowViewModel-LaunchProfilesEditor`.

**SettingsWindowViewModel_CreateLaunchProfilesEditor_DefaultChosenInSession_CountsForWarning**: After the Settings
default is changed from one profile to another, the editor counts the newly chosen profile once and the previous one not
at all. Covers `AgentControl-SettingsWindowViewModel-LaunchProfilesEditor`.
