### LaunchProfilesViewModel

#### Verification Approach

`LaunchProfilesViewModel` is verified with unit tests in `LaunchProfilesViewModelTests.cs`. Each test constructs a real
editor over two profiles (with an injected id factory or reference counts where needed), edits through the item
properties, executes the commands and listens to `Accepted`, `Completed` and `RemoveRequested`; the shared rules of
`LaunchProfileRules` and `AgentToolCatalog` are real. The editor is a plain view model with no dispatcher, so no
window or synchronization context is needed. The dialog itself (`LaunchProfilesWindow`) is verified at the LauncherUI
subsystem level by `SettingsWindow_ManageLaunchProfiles_EditorAddsProfile`.

#### Test Environment

N/A - standard test environment (no files, windows or processes are involved).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- OK returns the edited profiles, cleaned up, with their ids; Add, Move up and Move down change the order.
- An empty, reserved or repeated name, or a custom command profile without a command, shows its problem and disables
  OK until fixed.
- An unused profile is removed at once; a used one asks first, the warning counting the places.
- Cancel answers once and changes nothing; the help and the custom command box follow the tool.

#### Test Scenarios

**LaunchProfilesViewModel_EditAndAccept_ReturnsEditedProfiles**: The profile's edits, including arguments typed with a
line break (shown at once, and returned, as one line), come back cleaned up on OK with the ids unchanged. Covers
`AgentControl-LaunchProfilesViewModel-Edit`.

**LaunchProfilesViewModel_AddAndReorder_ChangesOrder**: A profile added and moved to the top cannot move up further; a
second one added is named "New profile (2)", lands last and cannot move down. Covers
`AgentControl-LaunchProfilesViewModel-AddAndReorder`.

**LaunchProfilesViewModel_Validation_ProblemsDisableAccept**: Covers `AgentControl-LaunchProfilesViewModel-Validation`.

**LaunchProfilesViewModel_Remove_ReferencedProfileAsksFirst**: Covers
`AgentControl-LaunchProfilesViewModel-RemoveWarning`.

**LaunchProfilesViewModel_Cancel_ChangesNothing**: Covers `AgentControl-LaunchProfilesViewModel-CancelChangesNothing`.

**LaunchProfileItemViewModel_ToolChanged_HelpAndCustomCommandFollow**: Covers
`AgentControl-LaunchProfilesViewModel-ArgumentsHelp`.
