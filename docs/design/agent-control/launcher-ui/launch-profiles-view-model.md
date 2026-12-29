### LaunchProfilesViewModel

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`LaunchProfilesViewModel` is the view model of the launch profile editor, the dialog opened by the Settings window's
"Profiles..." button. It adds, names, edits, reorders and removes launch profiles on a working copy and returns the
edited list on OK; Cancel changes nothing. The Settings window keeps the result in its own working copy until Save, so
the editor never touches the settings and does no I/O. Its behavior is specified by the unit requirements
`AgentControl-LaunchProfilesViewModel-Edit`, `-AddAndReorder`, `-Validation`, `-RemoveWarning`,
`-CancelChangesNothing`, `-ArgumentsHelp` and `-KeepLastProfile`. Launch profiles are the only way to choose what a
launch runs (the Settings window has no agent tool, custom command or arguments of its own), so the editor always
keeps at least one profile.

#### Data Model

**LaunchProfileItemViewModel** (same file) — one profile: `Id` (kept so defaults still refer to it), `ReferenceCount`
(how many repos and groups chose it when the Settings window opened, plus one when it is the Settings default chosen
when the editor opened), and the editable `Name`,
`AgentTool`, `CustomCommand` and `Arguments`; derived `DisplayName` ("(no name)" while blank), `ToolName`,
`IsCustomTool` and `ArgumentsHelp` (`AgentToolCatalog.GetArgumentsHelp` of the profile's tool). `Arguments` passes every
edit through `LaunchProfileRules.ToOneLine`, so a pasted line break shows as a space at once. Every edit raises
`Edited`. `ToProfile()` returns the profile cleaned up (name and arguments through `LaunchProfileRules`, the custom
command trimmed and kept only for `Custom`).

**LaunchProfilesViewModel** — `Profiles` (`ObservableCollection<LaunchProfileItemViewModel>`), `SelectedProfile`,
`HasSelection`, `RemoveToolTip` (`RemoveToolTipText`, or `LastProfileToolTipText` - why the last profile cannot be
removed - while only one is left), `ErrorText`/`HasError`, the commands `AddCommand`, `RemoveCommand`, `MoveUpCommand`,
`MoveDownCommand`, `AcceptCommand`, `CancelCommand`, and the events `Accepted` (the edited profiles, on OK),
`Completed` (once, on OK or Cancel) and `RemoveRequested`. `AvailableAgentTools` is the tool picker's fixed order
(`CopilotCli`, `Cursor`, `ClaudeCode`, `Custom`), per architecture.md's "Configurable agent tool and shell" decision.

#### Key Methods

**Constructor**: copies the profiles that have an id and a tool, with `referenceCount(id)` for each, adds the GitHub
Copilot CLI profile (`LaunchProfileRules.CreateToolProfile`) when there is none
(`AgentControl-LaunchProfilesViewModel-KeepLastProfile`), selects the first and validates
(`AgentControl-LaunchProfilesViewModel-Edit`).

**Add**: adds "New profile" (or the first free "New profile (*n*)") running GitHub Copilot CLI with a new id at the
end and selects it; **Move** moves the selected profile by one, unavailable at the ends
(`AgentControl-LaunchProfilesViewModel-AddAndReorder`).

**Validate** (after every edit): the first problem in list order - an empty, too long or repeated name
(`LaunchProfileRules.ValidateName` against the other profiles) or a custom-command profile without a command - is
shown in `ErrorText`, and `AcceptCommand` is unavailable while there is one
(`AgentControl-LaunchProfilesViewModel-Validation`).

**RequestRemove** / **Remove** / **GetRemovalWarning**: an unused profile is removed at once; a profile with
`ReferenceCount > 0` raises `RemoveRequested`, the view confirms with the warning (how many places use it and that
they inherit instead once saved) and calls `Remove` (`AgentControl-LaunchProfilesViewModel-RemoveWarning`).
`RemoveCommand` is unavailable while only one profile is left and `Remove` refuses to remove the last one; the Remove
button's tooltip (`RemoveToolTip`, raised with the command's state whenever a profile is added or removed) says why
(`AgentControl-LaunchProfilesViewModel-KeepLastProfile`).

**Accept** / **Cancel**: each answers only once; OK raises `Accepted` with `ToProfile()` of every profile, then
`Completed`; Cancel raises only `Completed`, leaving the input unchanged
(`AgentControl-LaunchProfilesViewModel-CancelChangesNothing`). The arguments' tooltip and the custom command box
follow the selected profile's tool (`AgentControl-LaunchProfilesViewModel-ArgumentsHelp`).

#### Error Handling

The constructor throws `ArgumentNullException` for `null` profiles; `Remove` and `GetRemovalWarning` for a `null`
profile. Invalid input is shown in `ErrorText`, never thrown.

#### Dependencies

- **LaunchProfileRules** (`Settings`) — name rules, clean-up, new ids, the first profile.
- **AgentToolCatalog** (`Settings`) — friendly names and arguments help.

#### Callers

- **SettingsWindowViewModel** (same subsystem) — creates the editor over its working copy and applies `Accepted`.
- **LaunchProfilesWindow** (same subsystem, view) — binds to it, closes on `Completed`, confirms removals and treats
  closing the window or Escape as Cancel.
