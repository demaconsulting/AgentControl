### LaunchProfileRules

#### Verification Approach

`LaunchProfileRules` is verified with unit tests in `LaunchProfileRulesTests.cs`. The rules are pure, so every test
calls them directly with literal text, maps and profiles; the identifier factory of the profile repair is injected
(`createId`), so the identifiers it gives are known to the test. How the settings load applies the rules to a stored
file is verified by the `SettingsStore` unit (`SettingsStoreLaunchProfileTests.cs`).

#### Test Environment

N/A - standard test environment (no files, windows or processes are involved).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- Arguments are one line: control characters become spaces, the ends are trimmed, the inside is kept, blank is none.
- Arguments being typed are made one line without trimming: every control character becomes a space.
- Stored per-tool arguments keep one cleaned-up entry per known tool under its declared name; unknown keys, numbers and
  blank values are dropped; the first of two keys naming one tool wins; a repaired map is unchanged by a second repair.
- Profile names are cleaned up and refused when empty, over 40 characters (40 accepted), `Default`, or another
  profile's name, all ignoring letter case.
- The profile repair drops profiles without a known tool, a name or (for the custom tool) a command, numbers repeated
  and reserved names, cuts long names, replaces only unusable (blank, reserved or over 64 characters - 64 are kept) or
  repeated ids, keeps the custom command only for the custom tool, cleans up the
  arguments, leaves the input unchanged, and changes nothing (creating no id) on a repaired list.
- A reference is kept for the implicit default or an existing profile and read as unset otherwise.
- New ids are distinct and never the reserved reference.

#### Test Scenarios

**LaunchProfileRules_NormalizeArguments_TypedText_IsOneTrimmedLine**: A theory over plain, padded, multi-line, tabbed,
blank and missing arguments. Covers `AgentControl-LaunchProfileRules-ArgumentsSingleLine`.

**LaunchProfileRules_ToOneLine_TypedText_ReplacesLineBreaksWithoutTrimming**: A theory over a Windows line break, a
trailing space, a tab and a line feed, empty and missing text. Covers
`AgentControl-LaunchProfileRules-ArgumentsTypedOneLine`.

**LaunchProfileRules_RepairArgumentsMap_DamagedMap_KeepsKnownToolsOnly**,
**LaunchProfileRules_RepairArgumentsMap_RepairedMap_IsUnchanged** and
**LaunchProfileRules_ParseToolName_Key_ReturnsNamedTool**: A map with keys in other letter cases, a repeated tool, a
blank value, a number and an unknown name is repaired to the two known tools; repairing again changes nothing; keys name
tools ignoring case and white space, never by number. Cover `AgentControl-LaunchProfileRules-RepairArgumentsMap`.

**LaunchProfileRules_NormalizeName_TypedName_IsCleanedUp** and
**LaunchProfileRules_ValidateName_EachRule_ReportsProblem**: Names are cleaned up and each problem is reported. Cover
`AgentControl-LaunchProfileRules-NameRules`.

**LaunchProfileRules_RepairProfiles_DamagedProfiles_AreRepairedOrDropped** and
**LaunchProfileRules_RepairProfiles_RepairedProfiles_AreUnchanged**: Eleven stored entries (a `null`, a missing and an
undefined tool, a blank name, a repeated name and id, the reserved name and id, two custom-command profiles with a blank
and a missing command, a 64-character id and a 65-character id with a long name) are repaired to five profiles with the
expected ids, names, custom commands and arguments; the input keeps its names; a second repair with an id factory that
fails if called gives the same list. Cover `AgentControl-LaunchProfileRules-RepairProfiles`.

**LaunchProfileRules_RepairReference_Reference_KeptOnlyWhenItNamesSomething**: `DEFAULT`, an id in other letter case, a
removed id, blank and `null`. Covers `AgentControl-LaunchProfileRules-RepairReferences`.

**LaunchProfileRules_CreateId_TwoCalls_ReturnDistinctIds**: Two ids differ, neither is `default`, both fit the length
limit. Covers `AgentControl-LaunchProfileRules-NewIds`.
