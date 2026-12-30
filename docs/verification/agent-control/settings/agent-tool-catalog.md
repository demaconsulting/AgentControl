### AgentToolCatalog

#### Verification Approach

`AgentToolCatalog` is verified with unit tests in `AgentToolCatalogTests.cs`. The class is pure constant data with no
dependencies, so every test calls its methods directly with literal tools and commands and compares the results;
nothing is mocked and no file, window or process is involved. That every tool has all its facts, as the launch profile
editor and the launch use them together, is also verified by the Settings subsystem test
`Settings_AgentToolFacts_EveryToolHasCommandNamesAndArgumentsHelp`.

#### Test Environment

N/A - standard test environment (no files, windows or processes are involved).

#### Acceptance Criteria

- All unit tests pass with zero failures.
- The built-in tools start with `copilot`, `cursor-agent` and `claude` whatever the custom command says; the custom tool
  starts with its trimmed custom command, and a blank custom command or an unknown tool has no command.
- Every tool has its friendly name, and an unknown tool shows its own name.
- The short names are Copilot, Cursor and Claude; a custom command gives its program's name without quotes, folder or
  extension, and none when blank or longer than 10 characters.
- The help lists each built-in tool's common flags (GitHub Copilot CLI with its example, Claude Code with the `[1m]`
  long-context suffix, Cursor with `--model` only) and, for a custom command, that the arguments are appended to it.

#### Test Scenarios

**AgentToolCatalog_GetCommand_BuiltInTool_ReturnsWellKnownCommand**: A theory over the three built-in tools with a
custom command present; each returns its published command. Covers `AgentControl-AgentToolCatalog-Commands`.

**AgentToolCatalog_GetCommand_CustomOrUnknown_ReturnsCustomCommandOrNull**: A padded custom command is trimmed; a
blank or missing custom command and an undefined tool value give no command. Covers
`AgentControl-AgentToolCatalog-Commands`.

**AgentToolCatalog_GetDisplayName_EveryTool_ReturnsFriendlyName**: The four friendly names, and an undefined value
shown as its number. Covers `AgentControl-AgentToolCatalog-DisplayNames`.

**AgentToolCatalog_GetShortName_Tool_ReturnsLabelName**: A theory over the built-in tools and custom commands: a plain
program, a quoted Windows path with spaces, a Windows path with an extension, a quoted and a plain POSIX path (on every
platform), a program followed by a tab, an empty or blank quoted program, an unterminated quote, a name over 10
characters, a blank and a missing command; `AgentToolCatalog_GetShortName_UndefinedTool_ReturnsNull` checks that a tool
value the catalog does not know has no short name, whatever the custom command says.
Covers `AgentControl-AgentToolCatalog-ShortName`.

**AgentToolCatalog_GetArgumentsHelp_CopilotCli_ListsFlagsAndExample**,
**AgentToolCatalog_GetArgumentsHelp_ClaudeCode_ListsFlagsAndLongContextSuffix**,
**AgentToolCatalog_GetArgumentsHelp_Cursor_ListsModelFlagOnly** and
**AgentToolCatalog_GetArgumentsHelp_Custom_SaysArgumentsAreAppendedToCustomCommand**: The help of each tool contains
its flags with their values (and, for GitHub Copilot CLI, the example), Cursor's contains no other tool's flags, and
the custom command's says the arguments are appended to it; a tool value the catalog does not know
(`AgentToolCatalog_GetArgumentsHelp_UndefinedTool_ReturnsCustomCommandHelp`) gets the custom command's help. Cover
`AgentControl-AgentToolCatalog-ArgumentsHelp`.
