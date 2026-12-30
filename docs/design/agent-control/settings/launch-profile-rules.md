### LaunchProfileRules

![Settings Structure](SettingsView.svg)

#### Purpose

`LaunchProfileRules` holds the rules for launch profiles: how their arguments and names are cleaned up, which profile
names can be used, how profile identifiers are made, how stored profiles and references to profiles are repaired, and
how the profile named after an agent tool is made. It is kept apart from `AppSettings` so the rules are pure and
testable without a file, and so the Settings window, the launch profile editor and the settings load apply the same
rules. Its behavior is specified by the unit requirements `AgentControl-LaunchProfileRules-ArgumentsSingleLine`,
`-ArgumentsTypedOneLine`, `-ToolProfile`, `-NameRules`, `-RepairProfiles`, `-RepairReferences` and `-NewIds`.

#### Data Model

`LaunchProfileRules` is an `internal static class` and holds no state.

**LegacyImplicitDefaultId**: `const string` — `default`, the reference that earlier development builds stored for "the
agent tool and arguments from Settings". It is never a profile's own id, so such a reference names no profile and
reads as unset (inherit).

**MaxNameLength**: `const int` — 40. **MaxIdLength**: `const int` — 64, the longest stored id that is kept.

**LaunchProfileNameProblem**: `enum` (same file) — `None`, `Empty`, `TooLong`, `Duplicate`. No name is reserved.

The supporting data type **LaunchProfile** (`Settings/LaunchProfile.cs`) holds `Id`, `Name`, `AgentTool`
(`AgentToolKind?`), `CustomCommand` and `Arguments`; see *Settings Design* for its JSON shape.

#### Key Methods

**NormalizeArguments**: Keeps arguments on one line (`AgentControl-LaunchProfileRules-ArgumentsSingleLine`).

- *Algorithm*: every control character (line breaks, tabs) and the Unicode line and paragraph separators (U+2028,
  U+2029) become a space, then the ends are trimmed; the inside is
  left as typed, because quotes and spacing are the user's own.
- *Returns*: `string?` — `null` when nothing is left.

**ToOneLine**: Makes text being typed into an arguments box one line
(`AgentControl-LaunchProfileRules-ArgumentsTypedOneLine`).

- *Algorithm*: every control character and U+2028 or U+2029 becomes a space; nothing is trimmed, so a space typed at the
  end stays while the user goes on typing. The launch profile editor passes every edit of its arguments box through it,
  so a pasted line break shows as a space at once. `NormalizeArguments` uses it before trimming.
- *Returns*: `string?` — `null` only for `null`.

**CreateToolProfile**: Makes the launch profile for an agent tool (`AgentControl-LaunchProfileRules-ToolProfile`).

- *Parameters*: `AgentToolKind tool`, `string? customCommand`, `string? arguments`, `string? id` (`null` for a
  transient profile that is never stored).
- *Returns*: a profile named after the tool's friendly name (`AgentToolCatalog.GetDisplayName`, for example
  `GitHub Copilot CLI` or `Custom command`), the custom command trimmed and kept only for `Custom`, the arguments
  cleaned up by `NormalizeArguments`. Used for the profile a settings load makes from the agent tool older versions
  stored, the one the launch profile editor and the Settings window start with when they are given none, and the
  resolver's safeguard for settings without any profile.

**ParseToolName**: Returns the `AgentToolKind` whose name equals the trimmed text ignoring letter case, or `null`
(numbers are not names) - for a profile's tool written as a name and for the keys of the per-tool arguments earlier
development builds stored (`-ToolProfile`).

**NormalizeName** / **ValidateName**: A name is cleaned up like a group name (each run of white space or control
characters becomes one space, the ends trimmed); `ValidateName` returns the first problem in the order empty, longer
than `MaxNameLength`, equal to another profile's name ignoring letter case
(`AgentControl-LaunchProfileRules-NameRules`).

**RepairProfiles**: Repairs the stored profiles (`AgentControl-LaunchProfileRules-RepairProfiles`).

- *Parameters*: `IEnumerable<LaunchProfile?>? profiles`; `Func<string> createId` (an overload uses `CreateId`).
- *Algorithm*: in stored order, a `null` entry, a profile whose tool is missing or undefined, a `Custom` profile whose
  custom command is blank (it could not launch anything; the editor refuses to save one) and a profile whose name is
  blank are dropped, so a stored reference to a dropped profile reads as unset; a name is cut to `MaxNameLength` and,
  when it repeats an earlier name, gets a ` (2)`, ` (3)`... suffix that still fits; an id that is blank, longer than
  `MaxIdLength`, equal to `LegacyImplicitDefaultId` or repeated gets a new one (a reference to a replaced blank or too
  long id then names no profile, one to a repeated id names the earlier profile that kept it); the custom command is
  trimmed and kept only for `Custom`; the arguments are cleaned up.
- *Postconditions*: new instances (the input is not changed); repairing the result changes nothing and creates no id.
  The result may be empty; `AppSettings.EnsureLaunchProfile` then makes one, so loaded settings always hold a profile.

**RepairReference**: Returns the profile's own id for a reference to an existing profile (ignoring letter case and
surrounding white space), and `null` - unset, inherit - for anything else, including `LegacyImplicitDefaultId`
(`AgentControl-LaunchProfileRules-RepairReferences`).

**CreateId**: Returns 32 lowercase hexadecimal digits of a new GUID (`AgentControl-LaunchProfileRules-NewIds`).

#### Error Handling

`RepairProfiles` throws `ArgumentNullException` for a `null` `createId`. Every other member accepts any text,
including `null`; unusable values are repaired or dropped, never raised as errors.

#### Dependencies

- **LaunchProfile** and **AgentToolKind** (same subsystem) — the data types it repairs and checks.
- **AgentToolCatalog** (same subsystem) — the friendly name a tool's profile is named after.

#### Callers

- **AppSettings** (same subsystem) — `NormalizeNulls` repairs the profiles on load and `EnsureLaunchProfile` makes the
  first profile; `RepairGroupSettings` repairs the references after every change.
- **LaunchProfile** (same subsystem) — reads a tool given by name.
- **LaunchProfileResolver** (same subsystem) — reads references; makes the safeguard profile.
- **SettingsWindowViewModel**, **LaunchProfilesViewModel**, **RepoCardViewModel** and **MainWindowViewModel**
  (`LauncherUI`) — clean up what they save, check chosen references and make a first profile.
