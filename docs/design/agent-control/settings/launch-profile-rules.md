### LaunchProfileRules

![Settings Structure](SettingsView.svg)

#### Purpose

`LaunchProfileRules` holds the rules for the agent tool arguments the user types and for launch profiles: how arguments
and profile names are cleaned up, which profile names can be used, how profile identifiers are made, and how stored
per-tool arguments, profiles and references to profiles are repaired. It is kept apart from `AppSettings` so the
rules are pure and testable without a file, and so the Settings window, the launch profile editor and the settings
load apply the same rules. Its behavior is specified by the unit requirements
`AgentControl-LaunchProfileRules-ArgumentsSingleLine`, `-RepairArgumentsMap`, `-NameRules`, `-RepairProfiles`,
`-RepairReferences` and `-NewIds`.

#### Data Model

`LaunchProfileRules` is an `internal static class` and holds no state.

**DefaultProfileId**: `const string` — `default`, the reference that stands for the implicit default (the agent tool and
arguments chosen in Settings) where a repo or group default names a profile. It is never a profile's own id.

**ReservedName**: `const string` — `Default`, the name the implicit default is shown with; no profile may take it.

**MaxNameLength**: `const int` — 40. **MaxIdLength**: `const int` — 64, the longest stored id that is kept.

**LaunchProfileNameProblem**: `enum` (same file) — `None`, `Empty`, `TooLong`, `Reserved`, `Duplicate`.

The supporting data type **LaunchProfile** (`Settings/LaunchProfile.cs`) holds `Id`, `Name`, `AgentTool`
(`AgentToolKind?`), `CustomCommand` and `Arguments`; see *Settings Design* for its JSON shape.

#### Key Methods

**NormalizeArguments**: Keeps arguments on one line (`AgentControl-LaunchProfileRules-ArgumentsSingleLine`).

- *Algorithm*: every control character (line breaks, tabs) becomes a space, then the ends are trimmed; the inside is
  left as typed, because quotes and spacing are the user's own.
- *Returns*: `string?` — `null` when nothing is left.

**ToOneLine**: Makes text being typed into an arguments box one line
(`AgentControl-LaunchProfileRules-ArgumentsTypedOneLine`).

- *Algorithm*: every control character becomes a space; nothing is trimmed, so a space typed at the end stays while
  the user goes on typing. The Settings window and the launch profile editor pass every edit of an arguments box through
  it, so a pasted line break shows as a space at once. `NormalizeArguments` uses it before trimming.
- *Returns*: `string?` — `null` only for `null`.

**RepairArgumentsMap**: Repairs `AppSettings.AgentToolArguments` (`AgentControl-LaunchProfileRules-RepairArgumentsMap`).

- *Returns*: a new map keyed ignoring letter case with one entry per known tool, the key being the member's declared
  name (`ParseToolName`), the value cleaned up by `NormalizeArguments`; unknown keys, numbers and blank values are
  dropped and of two keys naming the same tool the first wins. Deterministic and idempotent.

**ParseToolName**: Returns the `AgentToolKind` whose name equals the trimmed key ignoring letter case, or `null`
(numbers are not names).

**NormalizeName** / **ValidateName**: A name is cleaned up like a group name (each run of white space or control
characters becomes one space, the ends trimmed); `ValidateName` returns the first problem in the order empty, longer
than `MaxNameLength`, equal to `ReservedName`, equal to another profile's name - all ignoring letter case
(`AgentControl-LaunchProfileRules-NameRules`).

**RepairProfiles**: Repairs the stored profiles (`AgentControl-LaunchProfileRules-RepairProfiles`).

- *Parameters*: `IEnumerable<LaunchProfile?>? profiles`; `Func<string> createId` (an overload uses `CreateId`).
- *Algorithm*: in stored order, a `null` entry, a profile whose tool is missing or undefined, a `Custom` profile whose
  custom command is blank (it could not launch anything; the editor refuses to save one) and a profile whose name is
  blank are dropped, so a stored reference to a dropped profile reads as unset; a name is cut to `MaxNameLength` and,
  when it repeats an earlier name or `ReservedName`, gets a ` (2)`, ` (3)`... suffix that still fits; an id that is
  blank, longer than `MaxIdLength`, equal to `DefaultProfileId` or repeated gets a new one (a reference to a replaced
  blank or too long id then names no profile, one to a repeated id names the earlier profile that kept it); the custom
  command is trimmed and kept only for `Custom`; the arguments are cleaned up.
- *Postconditions*: new instances (the input is not changed); repairing the result changes nothing and creates no id.

**RepairReference**: Returns `DefaultProfileId` for a reference to the implicit default, the profile's own id for a
reference to an existing profile (both ignoring letter case and surrounding white space), and `null` - unset, inherit -
for anything else (`AgentControl-LaunchProfileRules-RepairReferences`).

**CreateId**: Returns 32 lowercase hexadecimal digits of a new GUID (`AgentControl-LaunchProfileRules-NewIds`).

#### Error Handling

`RepairProfiles` throws `ArgumentNullException` for a `null` `createId`. Every other member accepts any text,
including `null`; unusable values are repaired or dropped, never raised as errors.

#### Dependencies

- **LaunchProfile** and **AgentToolKind** (same subsystem) — the data types it repairs and checks.

#### Callers

- **AppSettings** (same subsystem) — `NormalizeNulls` repairs the profiles on load; `RepairGroupSettings` repairs the
  arguments map and the references after every change; `GetAgentToolArguments` cleans up the stored arguments.
- **LaunchProfile** (same subsystem) — reads a tool given by name.
- **LaunchProfileResolver** (same subsystem) — reads references.
- **SettingsWindowViewModel**, **LaunchProfilesViewModel**, **RepoCardViewModel** and **MainWindowViewModel**
  (`LauncherUI`) — clean up what they save and check chosen references.
