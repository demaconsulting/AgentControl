### SettingsStore

![Settings Structure](SettingsView.svg)

#### Purpose

`SettingsStore` reads and writes `AppSettings` as JSON under a configurable directory,
defaulting to `%APPDATA%\AgentControl\`. The configuration directory is always caller-supplied
rather than read from process-wide state, so that `StartupOptions.ConfigDirectory` (the FlaUI
test-isolation override) can redirect settings I/O to a temporary folder without any
global/static mutable state.

#### Data Model

`SettingsStore` holds no instance state; it is a static class.

**SettingsFileName**: `const string` — `settings.json`, within the configuration directory.

**JsonOptions**: `static readonly JsonSerializerOptions` — shared `WriteIndented = true`
options used by both `Load` and `Save`.

**Replace retry policy**: `ReplaceMaxAttempts` (`8`, the first try plus seven retries),
`ReplaceInitialDelay` (`20 ms`) and `ReplaceMaxDelay` (`200 ms`). A hold by another process (virus scanner, search
indexer, sync client) normally lasts well under a second, so eight attempts cover it. The wait doubles from 20 ms and
is capped at 200 ms (20, 40, 80, 160, 200, 200, 200 ms), at most 900 ms in all, so a lock that never clears still
surfaces as a failure within about a second. The window's saves run on a worker thread (see the *SettingsWriter*
design), so the waits never freeze it.

#### Key Methods

**GetDefaultConfigDirectory**: Gets the default configuration directory.

- *Parameters*: None.
- *Returns*: `string` — `%APPDATA%\AgentControl\` on Windows (the platform-appropriate
  equivalent elsewhere), per architecture.md's data-storage decision
  (`AgentControl-SettingsStore-DefaultDirectory`).

**Load**: Loads `AppSettings` from a configuration directory, migrating a legacy
single package-folder path to a `Default` zip source when no sources are configured
(`AgentControl-SettingsStore-LegacySourceMigration`); a configured source list wins over a legacy
path.

- *Parameters*: `string? configDirectory = null` (defaults to `GetDefaultConfigDirectory`) and the two optional test
  seams of `Save` (`Action<string,string>? replaceFile`, `Action<TimeSpan>? delay`), which `Load` only passes on to the
  write-back of the seeded repo order.
- *Returns*: `AppSettings`, with the repo list in the user's order.
- *Postconditions*: Returns a fresh default `AppSettings` instance (holding the GitHub Copilot CLI launch profile as the
  global default, see below) if no settings file exists yet — first run is
  expected, not an error (`AgentControl-SettingsStore-Load`). An explicit JSON `null` for the source list, the
  recent-repos list or a source's package IDs (which bypasses the property initializers) is normalized to an empty
  collection by `AppSettings.NormalizeNulls` before migration runs, so it can never crash migration, startup or a source
  provider. A missing `Theme` value loads as `ThemePreference.System`
  (`AgentControl-SettingsStore-ThemeDefaultsToSystem`), and an unknown or invalid one does too instead of failing the
  load (`AgentControl-SettingsStore-ThemeInvalidReadsAsSystem`); `Save` writes the theme by name and `Load` reads it
  back (`AgentControl-SettingsStore-Theme`). A missing `KeepShellOpen` value loads as `true`
  (`AgentControl-SettingsStore-KeepShellOpenDefaultsToOn`), and a null or non-boolean one does too instead of failing
  the load (`AgentControl-SettingsStore-KeepShellOpenInvalidReadsAsOn`); `Save` writes it as a boolean and `Load` reads
  it back (`AgentControl-SettingsStore-KeepShellOpen`). The release-check values (`CheckForUpdates`, `LastUpdateCheck`,
  `SkippedUpdateVersion`, `UpdateRemindAfter`) are saved and read back unchanged
  (`AgentControl-SettingsStore-UpdateCheckChoices`); a file without them loads with checking on and no time, skipped
  version or reminder, and `Save` writes only the switch and the values that are set
  (`AgentControl-SettingsStore-UpdateCheckDefaults`); a switch that is not a boolean reads as on, a time that is not an
  ISO 8601 date and time as none, and a skipped version that is not a string or not a release version as none (one that
  is keeps its canonical spelling), without failing the load (`AgentControl-SettingsStore-UpdateCheckInvalidRepaired`;
  see the *Settings* design). A repo's `GroupName` and `CardColor` and the `CollapsedGroups`
  list are written to the settings file only and read back (`AgentControl-SettingsStore-RepoOrganization`); `Save` omits
  a group or color that is `null` (`AgentControl-SettingsStore-RepoOrganizationOmitsUnset`). They are read tolerantly: a
  file without them loads as no group, the automatic color and an empty list
  (`AgentControl-SettingsStore-RepoOrganizationDefaults`), a group or color that is null or of the wrong type reads as
  `null` and the values after it are still read (`AgentControl-SettingsStore-InvalidGroupOrColorReadsAsNone`), and a
  collapsed list that is not an array of strings reads as empty while a damaged array keeps its clean, distinct string
  entries (`AgentControl-SettingsStore-InvalidCollapsedGroupsRepaired`). `AppSettings.NormalizeNulls` (run by `Load`)
  then repairs what was read: every group name goes through the `RepoGroupName` rules - the store only applies them, the
  rules are the `RepoGroupName` unit's (`AgentControl-SettingsStore-GroupNamesRepaired`) - and a card color name that is
  not one of the known colors (`RecentRepo.CardColorNames`) is read as `null`, the automatic color, so a later `Save`
  does not write it back, while a known name in any letter case or with surrounding white space is kept in its canonical
  spelling (`RecentRepo.NormalizeCardColor`) (`AgentControl-SettingsStore-UnknownCardColorIsAutomatic`). Last, once the
  legacy source is migrated, `AppSettings.EnsureRepoOrder` seeds the repo order: the order of `RecentRepos` is the
  user's display order and `AppSettings.HasUserRepoOrder` (written as a boolean named `HasUserRepoOrder`) says that it
  already is. A file without the marker - written before the order existed - has its repo list arranged exactly once,
  favorites first and then most recently launched (a repo never launched last), and loads with the marker set; a file
  with the marker keeps its repo sequence as it is, whatever the launch times. The arrangement is written back at once
  (`Save`, through `PersistSeededRepoOrder`) so that it really happens only once: the next load finds the marker and
  does not seed again from launch times that have changed since. A failed write-back (for example an unwritable file)
  never fails the load: it is logged as a warning, the in-memory order is used, and the file stays unmarked so the next
  load tries again. `Save` writes the list in its sequence and the marker, and `Load` reads both back, so the sequence
  round-trips (`AgentControl-SettingsStore-RepoOrder`, `-RepoOrderLegacySeed`). A marker that is null or not a boolean
  reads as not set, without failing the load, so the one-time arrangement runs
  (`AgentControl-SettingsStore-RepoOrderMarkerRepaired`). A first run, which has no file, returns a default
  `AppSettings` with an empty list and no marker; the main window's view model seeds it. `AppSettings.GroupColors`
  (group name to palette color name) and `AppSettings.GroupOrder` (group names, first to last) are always written and
  read back (`AgentControl-SettingsStore-GroupColorsAndOrder`); a file without them loads with no group colors and no
  stored order (`AgentControl-SettingsStore-GroupColorsAndOrderDefaults`). They are read tolerantly - a value of the
  wrong type reads as empty and an entry that is not a string is skipped - and `AppSettings.RepairGroupSettings` (run at
  the end of the group-name repair of `NormalizeNulls`) drops unusable or reserved names, colors the palette does not
  know and case duplicates (the first wins, respelled as the group is spelled on its repos), so a later `Save` does not
  write them back (`AgentControl-SettingsStore-InvalidGroupColorsAndOrderRepaired`), and drops the color and position
  of a group that no repo is in and that is not part of the group hierarchy
  (`AgentControl-SettingsStore-StaleGroupSettingsDropped`). `AppSettings.GroupParents` (child group to parent group, the
  empty string for a top-level group) is always written and read back (`AgentControl-SettingsStore-GroupParents`); a
  file without it loads as no hierarchy, every group top level (`-GroupParentsDefaults`). It is read as tolerantly as
  the group colors and repaired by the same `RepairGroupSettings` through `RepoGroupHierarchy.RepairParents`: unusable
  names are dropped, an unknown, self or built-in-section parent means top level, a cycle is cut, and the groups are
  spelled as they are (`-InvalidGroupParentsRepaired`); a group in the hierarchy survives the load with no repo in it
  (`-RegisteredGroupKept`). The rules are described in
  the *Settings* subsystem design. `LaunchProfiles` (in their order), `DefaultLaunchProfileId` (the Settings level),
  `GroupLaunchProfiles` (the group level) and each repo's `LaunchProfileId` (the repo level) are read back
  (`AgentControl-SettingsStore-LaunchProfiles`). Damaged values load without failing: entries that are not objects are
  skipped, members of the wrong type read as none, a tool given by number or name is accepted, and `NormalizeNulls` runs
  `LaunchProfileRules.RepairProfiles` (dropping a profile with no known tool, no name or, for a custom command, no
  command, and giving a usable unique id) and then `RepairGroupSettings`, which forgets every repo and group default
  that names a dropped or missing profile or a group that does not exist and points a global default that names no
  profile at the first profile (`-LaunchProfilesRepaired`). Settings that hold no usable profile - every file written
  before launch profiles existed, by a released version or an earlier development build, and a file whose profiles
  were all dropped - get one from `AppSettings.EnsureLaunchProfile`, made from the agent tool (`AgentTool`, a number or
  a name), its custom command (`CustomAgentCommand`) and that tool's entry in the per-tool arguments
  (`AgentToolArguments`) the file still holds, named after the tool and chosen as the global default; a missing,
  unknown or damaged tool, or a custom tool without a command, gives GitHub Copilot CLI. Those three values are read
  only for this and are never written again (`AppSettings.CreatePersistedCopy` leaves them out), and a reference to
  `default` - the implicit default of earlier development builds - inherits
  (`-LaunchProfileMigration`). A first run (no settings file) also starts with the GitHub Copilot CLI profile, so
  loaded settings always hold at least one profile and a global default that names one (`-AlwaysAProfile`). Like the
  other load repairs the migration lives in the loaded settings and is written by the next save (or by the one-time
  repo-order write-back); until then each load makes it again, with a new id, from the values still in the file.

**Save**: Saves `AppSettings` to a configuration directory, creating the directory if needed.

- *Parameters*: `AppSettings settings`, `string? configDirectory = null`, and two optional test seams (`Action<string,
  string>? replaceFile`, which moves the temporary file over the settings file, and `Action<TimeSpan>? delay`, which
  waits between attempts; `null` selects `File.Move(..., overwrite: true)` and `Thread.Sleep`). `Load` takes the same
  two seams and passes them to the write-back of the seeded repo order.
- *Returns*: `void`.
- *Postconditions*: The settings file at the configuration directory reflects `settings`
  (`AgentControl-SettingsStore-Save`) with the effective package sources in `Sources` and no legacy `PackageSourcePath`,
  serialized from a persisted copy so the caller's instance is not changed
  (`AgentControl-SettingsStore-SourcesRoundTrip`). The JSON is written to a uniquely named temporary file in the same
  directory and moved over the settings file, so a failure never leaves a truncated or partial file, and a leftover
  temporary file is removed (`AgentControl-SettingsStore-AtomicSave`). The launch profiles and the group defaults are
  always written; the Settings default and a repo's `LaunchProfileId` are written only when they are set, so an unset
  choice leaves no member, and the agent tool values older versions stored are never written (`-LaunchProfiles`,
  `-LaunchProfileMigration`). The
  move over the settings file is retried (per the replace retry policy above) while it fails with a failure another
  process's brief hold causes: an `UnauthorizedAccessException` (what Windows reports for a destination that is open
  without delete sharing or pending deletion) or an `IOException` whose Win32 error is a sharing violation (32) or a
  lock violation (33). Any other failure - a missing directory, a full disk, any other I/O error - is not retried, and a
  lock that is still there after the last attempt fails like any other failure, so a briefly locked file never shows as
  a failed save while a real failure still does (`AgentControl-SettingsStore-LockedFileTolerance`). The write-back of
  the seeded repo order made by `Load` goes through `Save` and so has the same tolerance. Because the model has no
  secret-bearing member, nothing secret is written, and before anything is written every effective source is checked
  with `PackageSourceDefinition.GetCredentialProblem`: a location with URL user information (or a server URL with a
  query string or fragment) makes `Save` throw `InvalidOperationException` without creating or changing any file and
  without repeating the location in the message (`AgentControl-SettingsStore-NoSecretsPersisted`).
- *Guard*: `Save` writes the disk and can wait for a locked file, so it must never run on the UI thread. Its first
  step (after the null check) is `BlockingCallGuard.ThrowIfGuarded("settings save")`: on a thread a test has guarded
  (the headless UI thread, or a guard scope) the call is recorded and refused with
  `BlockingCallOnGuardedThreadException` before anything is written; on any other thread it costs two thread-local
  reads (`AgentControl-SettingsStore-RefusesGuardedThread`). The body is the private `SaveCore`, which the write-back
  of the seeded repo order in `Load` calls directly: `Load` itself runs once, before the window exists, and is one of
  the justified synchronous reads at startup, so its one-time write is part of it rather than a separate guarded call.

**Git sources**: A Git source is saved and loaded like any other source, as one entry of `Sources` with these fields:
`Type` (written by name, `Git`), `Location` (the repository address), `TagPattern`, an optional `Subfolder` and
`PackageIds` with **exactly one** package id (the name of the one package the repository delivers). The fields
round-trip unchanged. The definition of each field and the rules for it belong to `PackageSourceDefinition` (see the
*AgentPackageManagement* design, *Source model*). `Save` refuses a source whose address embeds a credential (the
type-aware `GetCredentialProblem`: user information on an https address, a password in an ssh address, a query or
fragment; an ssh user name is allowed) before anything is written, with a message that does not repeat the address
(`AgentControl-SettingsStore-GitSourceRoundTrip`). `Load` reads the fields as they are: it neither repairs nor rejects
a Git source, so a hand-edited source with, for example, two package ids is loaded unchanged and is stopped later,
where the user edits it (the source editor and the Settings window validate every field before a save) and when a
provider is created for it.

#### Error Handling

`Load` throws `InvalidOperationException` when the settings file exists but cannot be read or
contains invalid JSON (wrapping `IOException`/`UnauthorizedAccessException`/`JsonException`); a failure to write back
the seeded repo order is logged and does not throw.
`Save` throws `ArgumentNullException` for a null `settings` and `InvalidOperationException`
when the configuration directory cannot be created or the file cannot be written, including when a lock on the
settings file outlasts the retries; the temporary file is removed in every failure case. On a guarded thread it throws
`BlockingCallOnGuardedThreadException` (deliberately not an `InvalidOperationException`, so no caller mistakes the
programming error for a failed save) and writes nothing.

#### Dependencies

- **AppSettings** (data type, same subsystem) — the data type read/written, including its
  legacy-migration and persisted-copy members and the repair of the group colors and group order.
- **RecentRepo** (same subsystem) — the per-repo group and card-color values, and the list of known card colors.
- **RepoGroupName** (same subsystem, its own unit) — the rules that repair stored group names.
- **RepoGroupHierarchy** (same subsystem, its own unit) — repairs the stored group tree on load (through
  `AppSettings.RepairGroupSettings`); `SettingsStore` itself only reads and writes the values.
- **LaunchProfileRules** (same subsystem, its own unit) — repairs the launch profiles and the references to them on load
  and makes the first profile (through `AppSettings.NormalizeNulls`, `AppSettings.EnsureLaunchProfile` and
  `AppSettings.RepairGroupSettings`); the `LaunchProfile` data type reads damaged entries tolerantly
  (`AgentControl-SettingsStore-LaunchProfiles`, `-LaunchProfilesRepaired`, `-LaunchProfileMigration`,
  `-AlwaysAProfile`).
- **PackageSourceDefinition**
  (`AgentPackageManagement` subsystem) — the source data type held in `AppSettings.Sources`.
- **PackageVersion** (`AgentPackageManagement` subsystem) — reads and normalizes the skipped release version of the
  release-check values (`AppSettings`'s repair of a stored value that is not a release version).
- **.NET BCL** — `System.Text.Json`, `Environment.GetFolderPath`, `File.Move`, `Thread.Sleep` (the defaults of the
  replace and delay seams).
- **AppLogging** (`Logging` subsystem) — the logger factory used to log a seeded repo order that could not be saved.
- **BlockingCallGuard** (`Utilities` subsystem) — asked before every `Save`, so the tests catch a save on the UI thread.

#### Callers

- **Program**/**App** — calls `Load` at startup to obtain the initial `AppSettings`, before the window exists.
- **SettingsWriter** (same subsystem) — through the save delegate `MainWindowViewModel` gives it, calls `Save` on a
  worker thread for every settings change of the window (favorite, group, color, order, collapse, launch timestamp,
  removal, an add, or an explicit Settings-window save).
