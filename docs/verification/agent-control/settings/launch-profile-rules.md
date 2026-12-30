### LaunchProfileRules

#### Verification Approach

`LaunchProfileRules` is verified with unit tests in `LaunchProfileRulesTests.cs`. The rules are pure, so every test
calls them directly with literal text and profiles; the identifier factory of the profile repair is injected
(`createId`), so the identifiers it gives are known to the test. How the settings load applies the rules to a stored
file is verified by the `SettingsStore` unit (`SettingsStoreLaunchProfileTests.cs`).

#### Test Environment

N/A - standard test environment (no files, windows or processes are involved).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- Arguments are one line: control characters become spaces, the ends are trimmed, the inside is kept, blank is none.
- Arguments being typed are made one line without trimming: every control character becomes a space.
- The profile made for an agent tool is named after the tool's friendly name, keeps a trimmed custom command only for
  the custom tool and cleans up its arguments; a stored tool name is read ignoring case and white space, never by
  number.
- Profile names are cleaned up and refused when empty, over 40 characters (40 accepted) or another profile's name,
  ignoring letter case; `Default` is an ordinary name.
- The profile repair drops profiles without a known tool, a name or (for the custom tool) a command, numbers repeated
  names, cuts long names, replaces only unusable (blank, the legacy `default` reference or over 64 characters - 64 are
  kept) or repeated ids, keeps the custom command only for the custom tool, cleans up the
  arguments, leaves the input unchanged, and changes nothing (creating no id) on a repaired list.
- A reference is kept for an existing profile and read as unset otherwise, including `default`.
- New ids are distinct and never the legacy `default` reference.

#### Test Scenarios

**LaunchProfileRules_NormalizeArguments_TypedText_IsOneTrimmedLine**: A theory over plain, padded, multi-line, tabbed,
blank and missing arguments. Covers `AgentControl-LaunchProfileRules-ArgumentsSingleLine`.

**LaunchProfileRules_ToOneLine_TypedText_ReplacesLineBreaksWithoutTrimming**: A theory over a Windows line break, a
trailing space, a tab and a line feed, the Unicode line separator, paragraph separator and next line characters, empty
and missing text. Covers `AgentControl-LaunchProfileRules-ArgumentsTypedOneLine`.

**LaunchProfileRules_CreateToolProfile_Tool_IsNamedAfterTool** and
**LaunchProfileRules_ParseToolName_Key_ReturnsNamedTool**: A GitHub Copilot CLI profile (a custom command given and
dropped, arguments over two lines cleaned up) and a custom-command profile (the command trimmed); names read ignoring
case and white space, never by number. Cover `AgentControl-LaunchProfileRules-ToolProfile`.

**LaunchProfileRules_NormalizeName_TypedName_IsCleanedUp** and
**LaunchProfileRules_ValidateName_EachRule_ReportsProblem**: Names are cleaned up and each problem is reported. Cover
`AgentControl-LaunchProfileRules-NameRules`.

**LaunchProfileRules_RepairProfiles_DamagedProfiles_AreRepairedOrDropped** and
**LaunchProfileRules_RepairProfiles_RepairedProfiles_AreUnchanged**: Eleven stored entries (a `null`, a missing and an
undefined tool, a blank name, a repeated name and id, the name `Default` (kept) and the legacy `default` id (replaced),
two custom-command profiles with a blank
and a missing command, a 64-character id and a 65-character id with a long name) are repaired to five profiles with the
expected ids, names, custom commands and arguments; the input keeps its names; a second repair with an id factory that
fails if called gives the same list. Cover `AgentControl-LaunchProfileRules-RepairProfiles`.

**LaunchProfileRules_RepairReference_Reference_KeptOnlyWhenItNamesSomething**: `DEFAULT` (unset), an id in other letter
case, a removed id, blank and `null`. Covers `AgentControl-LaunchProfileRules-RepairReferences`.

**LaunchProfileRules_CreateId_TwoCalls_ReturnDistinctIds**: Two ids differ, neither is `default`, both fit the length
limit. Covers `AgentControl-LaunchProfileRules-NewIds`.
