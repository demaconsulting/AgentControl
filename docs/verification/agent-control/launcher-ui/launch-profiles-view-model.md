### LaunchProfilesViewModel

#### Verification Approach

`LaunchProfilesViewModel` is verified with unit tests in `LaunchProfilesViewModelTests.cs`. Each test constructs a real
editor over two profiles (with an injected id factory or reference counts where needed), edits through the item
properties, executes the commands and listens to `Accepted`, `Completed` and `RemoveRequested`; the shared rules of
`LaunchProfileRules` and `AgentToolCatalog` are real. The editor is a plain view model with no dispatcher, so no
window or synchronization context is needed. The dialog itself (`LaunchProfilesWindow`) is verified at the LauncherUI
subsystem level by `SettingsWindow_ManageLaunchProfiles_EditorAddsProfile` and
`LaunchProfilesWindow_ArgumentsHelpAndLastProfile_FollowToolAndExplainRemove`.

#### Test Environment

N/A - standard test environment (no files, windows or processes are involved).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- OK returns the edited profiles, cleaned up, with their ids; Add, Move up and Move down change the order.
- An empty or repeated name, or a custom command profile without a command, shows its problem and disables OK until
  fixed; `Default` is an ordinary name.
- An unused profile is removed at once; a used one asks first, the warning counting the places.
- The last profile cannot be removed: Remove is unavailable with a tooltip saying why, a direct removal changes
  nothing, and adding a profile makes Remove available again; an editor given no profile starts with the GitHub
  Copilot CLI profile.
- Cancel answers once and changes nothing; the help and the custom command box follow the tool.

#### Test Scenarios

**LaunchProfilesViewModel_EditAndAccept_ReturnsEditedProfiles**: The profile's edits, including arguments typed with a
line break (shown at once, and returned, as one line), come back cleaned up on OK with the ids unchanged. Covers
`AgentControl-LaunchProfilesViewModel-Edit`.

**LaunchProfilesViewModel_AddAndReorder_ChangesOrder**: A profile added and moved to the top cannot move up further; a
second one added is named "New profile (2)", lands last and cannot move down. Covers
`AgentControl-LaunchProfilesViewModel-AddAndReorder`.

**LaunchProfilesViewModel_Validation_ProblemsDisableAccept**: Covers `AgentControl-LaunchProfilesViewModel-Validation`.

**LaunchProfilesViewModel_Remove_ReferencedProfileAsksFirst**: Of three profiles, the one chosen in two places asks
first and is removed once agreed, the unused one is removed at once. Covers
`AgentControl-LaunchProfilesViewModel-RemoveWarning`.

**LaunchProfilesViewModel_Remove_LastProfile_IsKeptWithReason** and
**LaunchProfilesViewModel_Constructor_NoProfiles_StartsWithCopilotProfile**: With one profile, Remove is unavailable,
its tooltip is the reason, and both the command and a direct removal leave the profile; after Add, Remove is available,
its tooltip is the normal one and both changes were announced. An editor over no profile starts with one GitHub Copilot
CLI profile, selected, with no problem. Cover `AgentControl-LaunchProfilesViewModel-KeepLastProfile`.

**LaunchProfilesViewModel_Cancel_ChangesNothing**: Covers `AgentControl-LaunchProfilesViewModel-CancelChangesNothing`.

**LaunchProfileItemViewModel_ToolChanged_HelpAndCustomCommandFollow**: Covers
`AgentControl-LaunchProfilesViewModel-ArgumentsHelp`.
