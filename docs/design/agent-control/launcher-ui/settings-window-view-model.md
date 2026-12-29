### SettingsWindowViewModel

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`SettingsWindowViewModel` backs the settings window: it edits a working copy of
`AppSettings`'s user-configurable fields (the list of package sources, git executable override,
agent tool selection, custom command, shell preference) and persists them on `Save`. It edits a
copy rather than the live `AppSettings` instance so that closing the window without saving
never partially mutates the caller's settings.

#### Data Model

**Sources**: `ObservableCollection<PackageSourceItemViewModel>` — One row per configured package
source, built from `AppSettings.GetEffectiveSources` (so a previously configured single
package-source folder appears as the source named `Default`). Each row wraps a private clone of
the `PackageSourceDefinition`, so the live settings are never mutated, and exposes the alias, a
kind icon and label (from `PackageSourceIcons`), the location, the number of repos pinned to it,
and a status text (`AgentControl-SettingsWindowViewModel-SourceList`). A folder row's status is computed
in the background ("Checking", then found or missing). A server row shows the neutral status **"Online source"** (a
cloud icon, no warning or question styling) from the start:
AgentControl contacts a server only when it is needed (selecting a package, checking for upgrades, syncing at launch
or the editor's **Test connection**), never just to draw the list, since doing so could mean a network wait and a
sign-in dialog for a window that was only opened to look. The row's tooltip explains this and points
to *Edit > Test connection*. A Git source is classified by `PackageSourceItemViewModel.IsRemote`: one whose address is
an https or SSH address is remote and behaves exactly like a server row ("Online source", no folder check, the same
tooltip), while one whose address is a local path is a folder like any other and gets the folder status
(`AgentControl-SettingsWindowViewModel-GitSourceRowStatus`, `-GitSourceLocalFolderStatus`). Its icon is the Git logo and
its kind name "Git
repository" (`PackageSourceIcons`). A row also exposes `RequiresSignature` (true only for a NuGet source, folder or
server, with `RequireSignedPackages` on) and `SignatureTooltip`, which the row's "Signed only" badge shows: signed
packages are required and, when a publisher fingerprint is pinned, that only that publisher is accepted, naming the
fingerprint by its start and end only (`NuGetSourceProvider.SummarizeFingerprint`, as the repo card does)
(`AgentControl-LauncherUI-SourceSignedOnlyBadge`).

**SelectedSource**: `PackageSourceItemViewModel?` — The row the Edit and Remove commands act on.

**HasNoSources**: `bool` (derived) — `true` while the list is empty, so the window can show a
hint instead of a blank list.

**GitExecutablePath**, **CustomAgentCommand**, **ShellPreference**:
`string?` — Editable copies of the corresponding `AppSettings` fields.

**AgentTool**: `AgentToolKind` — The selected agent tool; setting it also raises a change
notification for `IsCustomAgentToolSelected`.

**IsCustomAgentToolSelected**: `bool` (derived) — `true` only when `AgentTool` is
`AgentToolKind.Custom`, driving the custom-command textbox's visibility
(`AgentControl-SettingsWindowViewModel-CustomAgentTool`).

**AvailableAgentTools**: `static IReadOnlyList<AgentToolKind>` — The fixed picker order
(`CopilotCli`, `Cursor`, `ClaudeCode`, `Custom`), per architecture.md's "Configurable agent
tool and shell" decision.

**Theme** / **AvailableThemes**: `ThemePreference` / `static IReadOnlyList<ThemePreference>` — The
Appearance choice. `AvailableThemes` lists system default, light, dark, in that order
(`AgentControl-SettingsWindowViewModel-Appearance`); `Theme` is seeded from the saved setting, the system
default when none was saved (`AgentControl-SettingsWindowViewModel-AppearanceStartsFromSaved`), and is passed to
the owner with the other settings on save (`AgentControl-SettingsWindowViewModel-AppearanceSaved`); the Settings
window shows it in a picker with friendly names, which are produced by the `LauncherUI` supporting type
`ThemePreferenceDisplayNameConverter`, not by this view model.

**KeepShellOpen**: `bool` — Whether the shell window that hosts the launched agent tool stays open after the
tool exits. Seeded from the saved setting (on when none was saved), bound to the "Keep the shell open after the
agent tool exits" checkbox, and passed to the owner with the other settings on save, so saving never resets it
(`AgentControl-SettingsWindowViewModel-KeepShellOpen`, `AgentControl-LauncherUI-KeepShellOpenOption`).

**CheckForUpdates**: `bool` — Whether AgentControl checks, in the background and at most once a day, for a newer
release. Seeded from the saved setting (on when none was saved), bound to the Updates section's "Check for new
versions of AgentControl" checkbox (a checkbox like the keep-shell-open choice), and passed to the owner on save
(`AgentControl-SettingsWindowViewModel-UpdateCheckSetting`).

**SkippedUpdateVersion** / **UpdateRemindAfter**: `string?` / `DateTimeOffset?` (private setters) — the choices made
on the release notice, seeded from the settings, passed to the owner on save unchanged, and cleared by
**ResetUpdateChoicesCommand** (`RelayCommand`, executable while `HasUpdateChoices`). A stored reminder is seeded only
while `UpdatePolicy.IsReminderActive` says it runs at the time read from the constructor's optional `TimeProvider`
(the system clock by default); one that has already ended, or ends further ahead than a reminder can be set, is seeded
as `null`, so it is not described and the next save clears it. **HasUpdateChoices** (`bool`,
derived) tells whether either is set; **UpdateChoicesText** (`string`, derived) describes them under the checkbox:
"Skipped version: X." and "Release notices paused until {date and time}." (the end of the pause in local time,
formatted by `FormatReminder` with the culture's short date and time), or "No version is skipped and no reminder is
set." A change of either notifies both derived properties and the command
(`AgentControl-SettingsWindowViewModel-UpdateChoicesReset`).

**AvailableShellPreferences**: `static IReadOnlyList<string>` — The OS-conditional
shell/terminal preset choices offered by the picker: `pwsh`, `powershell`, `cmd` on Windows, or
`bash`, `zsh`, `sh` on other platforms, per architecture.md's "Configurable agent tool and
shell" decision. Each list is prefixed with a blank (`string.Empty`) entry representing the
"auto-detect" default, matching the executables `ShellDetector` recognizes for the current OS.
The backing control is an editable `ComboBox`, so a user may still type a custom shell path not
present in this list (`AgentControl-SettingsWindowViewModel-ShellPreferencePresets`).

**ErrorMessage** / **HasError**: `string?` / `bool` — A message shown in red when a save is
refused.

Notably absent: the recent-repos list is intentionally not exposed here — it is owned
exclusively by `MainWindowViewModel` (the list is also the user's repo order, with its `HasUserRepoOrder` marker) and
is preserved by `MainWindowViewModel.ApplySettingsAsync`
when the `AppSettings` built by `SaveAsync` is applied. The recent-repos list is only read to count
the repos pinned to each source.

#### Key Methods

**Constructor**: Seeds editable properties from the current settings and starts the status
check of every source.

- *Parameters*: `AppSettings initial`, `Func<AppSettings, Task> onSave` (its task completes when the settings were
  saved, or faults when they were not), an optional folder-exists
  check (so tests need no real folders), and an optional provider factory that the editor's
  **Test connection** uses (so the application can give the test the session credentials, and
  tests can use a fake).
- *Preconditions*: `initial` and `onSave` are not null.
- *Postconditions*: Every editable property equals its corresponding field on `initial`, and
  `Sources` lists the configured sources in order
  (`AgentControl-SettingsWindowViewModel-Seed`). Each row shows a "checking" status until its
  background folder check completes; a folder that cannot be examined, or that does not exist,
  shows as missing. The checks run on worker threads, so constructing the view model never
  waits for a slow location.

**AddZipSourceCommand**, **AddNuGetFolderSourceCommand**, **AddNuGetServerSourceCommand**,
**AddGitSourceCommand**, **EditSourceCommand**: Raise
`EditorRequested` asking the window to open a `SourceEditorViewModel`, created by
`CreateEditor` (which passes the provider factory on), for a new source of the chosen kind
(the four items of the window's **Add** menu: zip-package folder, NuGet-package folder, NuGet-package
server, Git repository - one command per menu item, so another source type is one more command and one more
item) or for the
selected source; editing a source whose location is a web address opens the server editor, and editing a Git source
opens the Git editor. `AddGitSourceCommand` requests an editor in Git mode
(`AgentControl-SettingsWindowViewModel-AddGitSourceMenu`). When the editor
reports `Saved`, the resulting definition is appended to `Sources` and selected, or replaces the
edited row in place keeping its position (`AgentControl-SettingsWindowViewModel-AddSource`,
`AgentControl-SettingsWindowViewModel-EditSource`).
The editor's alias check refuses an alias already configured, ignoring case
(`AgentControl-SettingsWindowViewModel-AliasUnique`). Because the editor works on the source's
own definition, any value of that source the dialog does not show is carried through an edit
unchanged.

**RemoveSourceCommand**: Raises `RemoveRequested` for the selected source so the window can ask
for confirmation. `GetRemovalWarning` builds the confirmation text, which, when repos are
pinned to the source, states how many and that they will show a package source problem
afterwards; `RemoveSource` then removes the row.

**SaveAsync** (private, bound to `SaveCommand`, an `AsyncRelayCommand`): Builds an `AppSettings` from the current
editable properties, invokes the `onSave` callback and awaits it.

- *Parameters*: None.
- *Returns*: `Task` — completes when the settings were saved (and `Saved` raised) or the reason they were not is shown;
  it never faults for a rejected save.
- *Postconditions*: `onSave` has been invoked with a new `AppSettings` reflecting the current
  property values, whose `Sources` are clones of the current rows in order and whose legacy
  single-path field is empty; once its task completed, `Saved` has been raised
  (`AgentControl-SettingsWindowViewModel-Save`). While the task runs the window stays usable (the owner saves on a
  worker thread) and `SaveCommand` is unavailable (`AsyncRelayCommand` refuses a second run and reports
  `CanExecute` false), so a second click cannot save twice; `Saved` is not raised before the save completed, so the
  window does not close early. An exception the command catches outside the expected rejection is shown in
  `ErrorMessage` (redacted), never escaping to the UI thread.

The returned `AppSettings.RecentRepos`, `CollapsedGroups`, `GroupColors`, `GroupOrder` and `GroupParents` are left as
fresh empty collections and its `HasUserRepoOrder` marker is left at its default; callers (specifically
`MainWindowViewModel.ApplySettingsAsync`) are responsible for preserving the authoritative recent-repos list - the
user's repo order - and its marker, the collapsed sections, the group colors, the group order and the group hierarchy,
since this view model never owns or edits them. `LastUpdateCheck` is likewise left unset; the owner keeps the time of
the last release check (`AgentControl-MainWindowViewModel-UpdateChoicesKept`).

**Dispose**: Cancels the folder checks still running and releases their cancellation source;
the window calls it when it closes (`AgentControl-SettingsWindowViewModel-SourceList`).

**Agent tool arguments**: `AgentToolArguments` shows the arguments of the chosen `AgentTool` from a per-tool working
map seeded with `AppSettings.GetAgentToolArguments` for every tool, so switching the tool shows that tool's arguments
and switching back shows the first tool's as typed; every edit passes through `LaunchProfileRules.ToOneLine`, so a
pasted line break shows as a space at once; `AgentToolArgumentsHelp` is
`AgentToolCatalog.GetArgumentsHelp(AgentTool)`, both raised when the tool changes. `SaveAsync` writes every tool's
arguments through `LaunchProfileRules.RepairArgumentsMap`, one line each
(`AgentControl-SettingsWindowViewModel-AgentToolArguments`, `-AgentToolArgumentsHelp`).

**Launch profiles**: the window keeps a working copy of `AppSettings.LaunchProfiles` and, captured when it opened, how
many repos and groups chose each profile; the editor adds one for the profile selected as the Settings default when it
opens, so a default chosen in this session counts and one changed away does not. `DefaultLaunchProfileChoices`
(`LaunchProfileResolver.GetDefaultChoices` without Inherit, the implicit default named after the chosen tool) and
`SelectedDefaultLaunchProfile` back the default launch profile picker; the list is rebuilt, keeping the selection by
reference, when the tool, the custom command, the Settings tool's arguments or the profiles change, so the implicit
default's tooltip always describes what it runs. `ManageLaunchProfilesCommand` raises `LaunchProfilesEditorRequested`
with `CreateLaunchProfilesEditor()`, a `LaunchProfilesViewModel` over the working copy whose `Accepted` replaces it
(a default that named a removed profile becomes the implicit default); Cancel changes nothing. `SaveAsync` writes the
profiles through `LaunchProfileRules.RepairProfiles` and the default (`null` for the implicit default)
(`AgentControl-SettingsWindowViewModel-DefaultLaunchProfile`, `-LaunchProfilesEditor`). The group and repo defaults are
not the window's: `MainWindowViewModel.ApplySettingsAsync` keeps them.

#### Error Handling

The constructor throws `ArgumentNullException` for a null `initial` or `onSave`. `Save` checks
every source location with `PackageSourceDefinition.GetCredentialProblem` and every Git source with
`PackageSourceDefinition.GetGitSettingsProblem` (address, tag pattern, folder inside the repository and package
name; this also stops a hand-edited settings file, `AgentControl-SettingsWindowViewModel-RefuseInvalidGitSource`,
`-RefuseInvalidGitAddress`, `-RefuseInvalidGitSubfolder`, `-RefuseInvalidGitPackageName`):
a location embedding a
credential (for example a URL with user information) or a Git source with unusable settings is not
saved - `onSave` is not invoked, `Saved` is not raised, and `ErrorMessage` (shown in red in the
window, and never containing the location) explains why. Any failure persisting the resulting
`AppSettings` (e.g. `InvalidOperationException` from `SettingsStore.Save`, through the task of the `onSave`
callback) originates from the callback, not from this view model: the window stays open with the redacted reason in
`ErrorMessage` and `Saved` is not raised. A failing folder check is not an error: the row
shows the source as missing.

#### Dependencies

- **AppSettings**, **AgentToolKind** (`Settings` subsystem) — the data types this view model
  edits a working copy of.
- **PackageSourceDefinition**, **PackageSourceType** (`AgentPackageManagement` subsystem) — the
  source data type it clones and edits.
- **SourceEditorViewModel**, **PackageSourceItemViewModel**, **PackageSourceIcons** (`LauncherUI`
  subsystem) — the add/edit dialog's view model and the list row support.
- **IPackageSourceProvider** (`AgentPackageManagement` subsystem) — the type of the provider the
  optional factory creates for the connection test.
- **RelayCommand**, **AsyncRelayCommand** (`LauncherUI` subsystem, shared MVVM support) — back the commands
  (`AsyncRelayCommand` the Save command, so it is unavailable while the save runs).
- **AgentToolCatalog**, **LaunchProfileRules**, **LaunchProfileResolver** (`Settings` subsystem) — the arguments help,
  the clean-up of arguments and profiles, and the default launch profile choices.
- **LaunchProfilesViewModel** (`LauncherUI` subsystem) — the launch profile editor it creates.
- **UpdatePolicy**
  (`UpdateCheck` subsystem) — `IsReminderActive` decides whether the stored reminder is seeded and described.

#### Callers

- **MainWindow** (code-behind) — constructs `SettingsWindowViewModel` from
  `MainWindowViewModel.Settings` with `onSave` bound to `MainWindowViewModel.ApplySettingsAsync` and the
  provider factory bound to `MainWindowViewModel.CreateConnectionTestProvider`,
  when the user opens the Settings window.
- **SettingsWindow** (code-behind) — subscribes to `EditorRequested` and `RemoveRequested` to
  show the `SourceEditorWindow` and the removal confirmation.
