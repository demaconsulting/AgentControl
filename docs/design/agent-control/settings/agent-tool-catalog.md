### AgentToolCatalog

![Settings Structure](SettingsView.svg)

#### Purpose

`AgentToolCatalog` is the one place that knows the facts of each agent tool AgentControl can launch: the command that
starts it, its friendly name, the short name the Launch button shows, and the help shown as the tooltip of the
tool's Arguments box (the tool's common flags with a short example). Before it existed the well-known commands and
the Launch button's short names lived in `RepoCardViewModel` and the friendly names in
`AgentToolKindDisplayNameConverter`; keeping them beside `AgentToolKind` means a new tool, or a tool's new flag, is a
change to one file, and `AgentToolLauncher` stays tool-agnostic. The flags are a hint for the user only: AgentControl
never checks or rewrites the arguments the user types. Its behavior is specified by the unit requirements
`AgentControl-AgentToolCatalog-Commands`, `-DisplayNames`, `-ShortName` and `-ArgumentsHelp`.

#### Data Model

`AgentToolCatalog` is an `internal static class` holding constant data only.

**MaxShortNameLength**: `const int` — 10, the longest tool name spelled out in the Launch button label; a longer name
would widen the card's buttons, so the label falls back to a plain "Launch".

**ToolFacts**: `private sealed record` — one tool's facts: `Command` (`string?`, `null` for the custom tool),
`DisplayName` (`string`), `ShortName` (`string?`, `null` when it is taken from the custom command), `CommonFlags`
(`IReadOnlyList<string>`, each a flag with its values) and `Example` (`string?`).

**Tools**: `Dictionary<AgentToolKind, ToolFacts>` — the data behind every member:

- `CopilotCli`: command `copilot`, friendly name GitHub Copilot CLI, short name Copilot; flags `--model <id>`,
  `--context default|long_context`, `--reasoning-effort none|minimal|low|medium|high|xhigh|max` and `--agent <name>`.
- `Cursor`: command `cursor-agent` (the Cursor agent CLI; `cursor` starts the editor), friendly name Cursor, short name
  Cursor; flag `--model <id>`.
- `ClaudeCode`: command `claude`, friendly name Claude Code, short name Claude; flags `--model <alias or id>` (long
  context with a `[1m]` suffix, for example `opus[1m]`), `--effort low|medium|high|xhigh|max` and `--agent <name>`.
- `Custom`: the custom command, friendly name Custom command, the short name taken from the custom command; no flags.

The GitHub Copilot CLI example is `--model claude-opus-5.5 --context long_context --reasoning-effort high --agent
orchestrator`; the Claude Code example is `--model opus[1m] --effort high --agent reviewer`.

#### Key Methods

**GetCommand**: Gets the command line a tool is started with.

- *Parameters*: `AgentToolKind tool`; `string? customCommand` — used only for `Custom`.
- *Returns*: `string?` — the well-known command of a built-in tool, the trimmed custom command for `Custom`, or
  `null` when the custom command is blank or the tool is unknown (`AgentControl-AgentToolCatalog-Commands`). The
  caller (`RepoCardViewModel`) falls back to the startup test override for a blank custom command.

**GetDisplayName**: Gets the friendly name (`AgentControl-AgentToolCatalog-DisplayNames`); an unknown value returns the
enum's own name so a tool added later is still shown.

**GetShortName**: Gets the Launch button's short name.

- *Parameters*: `AgentToolKind tool`; `string? customCommand`.
- *Algorithm*: a built-in tool returns its fixed short name. For `Custom` the first token of the trimmed command is
  taken - up to the closing quote of a quoted path, otherwise up to the first space or tab; an empty quoted program
  (`"" foo`) gives no name - and reduced to the file name without folder or extension. The folder ends at the last `\`
  or `/` and the extension at the last `.`, on every platform, rather than through the `Path` methods, which split only
  at the running platform's separators.
- *Returns*: `string?` — `null` when the command is blank, the name is blank, or it is longer than
  `MaxShortNameLength` (`AgentControl-AgentToolCatalog-ShortName`).

**GetArgumentsHelp**: Gets the tooltip text of a tool's Arguments box.

- *Returns*: several lines: what the arguments are for (added after the tool's command), the common flags one per
  line, the example, and that the arguments are passed to the shell as typed. For `Custom` (or an unknown tool) the
  text says the arguments are appended to the custom command (`AgentControl-AgentToolCatalog-ArgumentsHelp`).

#### Error Handling

No member throws: an unknown `AgentToolKind` value returns a fallback (its own name, no command, no short name, the
custom-command help).

#### Dependencies

- **AgentToolKind** (enum, same subsystem) — the tools the catalog describes, and the key of its table.
- The .NET base class library (`System.IO.Path` for the program name).

#### Callers

- **LaunchProfileResolver** (same subsystem) — describes what a choice runs.
- **LaunchProfileRules** (same subsystem) — names the profile made for an agent tool after the tool.
- **AgentToolKindDisplayNameConverter** (`LauncherUI`) — delegates the friendly names of the launch profile editor's
  agent tool picker.
- **RepoCardViewModel** (`LauncherUI`) — the command to launch and the Launch button's short name.
- **LaunchProfilesViewModel** (`LauncherUI`) — the tooltip of the editor's Arguments box, following the profile's tool.
