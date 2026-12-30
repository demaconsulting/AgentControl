### AgentToolLauncher

![AgentToolLauncher Structure](AgentToolLauncherView.svg)

> **Naming note**: this unit's class name, `AgentToolLauncher`, collides with its parent
> subsystem's name. The SysML2 model disambiguates the subsystem part as
> `AgentToolLauncherSubsystem`; this document (like the reqstream unit ID prefix
> `AgentControl-AgentToolLauncher-*`) refers to the class alone.

#### Purpose

`AgentToolLauncher` composes the command line an agent tool is started with (the tool's command followed by the user's
launch profile arguments, as typed), builds the `ProcessStartInfo` needed to launch that command line
inside a detected (or user-overridden) shell, and isolates the actual process
spawn so it can be substituted in tests. Splitting `BuildProcessStartInfo` from `Launch` lets
tests assert on the constructed `ProcessStartInfo` (file name, arguments, working directory)
without ever spawning a real terminal process, per architecture.md's testability requirements.

#### Data Model

`AgentToolLauncher` holds no instance state; it is a static class.

**LoggerCategoryName**: `const string` — a fixed string logger category (rather than the
generic `ILogger<AgentToolLauncher>` pattern used by non-static classes like `GitClient`),
since C# does not permit a static class to be used as a generic type argument.

#### Key Methods

**BuildProcessStartInfo**: Builds a `ProcessStartInfo` that launches a command inside a
detected shell.

- *Parameters*: `DetectedShell shell`, `string command`, `string workingDirectory`,
  `bool keepShellOpen = true`.
- *Returns*: `ProcessStartInfo`.
- *Postconditions*: The shell arguments depend on the shell kind and on `keepShellOpen`:

  | Shell kind | `keepShellOpen` true (default) | `keepShellOpen` false |
  | --- | --- | --- |
  | `PowerShellCore`, `WindowsPowerShell` | `-NoLogo -NoExit -Command <command>` | `-NoLogo -Command <command>` |
  | `Cmd` | `/S /K "<command>"` | `/S /C "<command>"` |
  | `Posix` | `-c <command>` | `-c <command>` |

  With the shell kept open the window stays open for the user to interact with the launched
  tool (`AgentControl-AgentToolLauncher-BuildCommand`); otherwise the shell ends when the
  command does (`AgentControl-AgentToolLauncher-ShellEndsWithTool`). A POSIX shell exits after
  `-c` either way, so `keepShellOpen` does not affect it.
- *Command shell command line*: PowerShell and POSIX shells receive their arguments through `ArgumentList`, which .NET
  quotes for them correctly. cmd does not parse a command line by those rules: .NET would escape each `"` inside the
  command as `\"`, which cmd does not undo, so a quoted argument would reach the tool as `\"a b\"` and a quoted program
  path would not start. cmd therefore receives the raw command line in `ProcessStartInfo.Arguments`: `/S`, `/K` or `/C`,
  then the command inside one pair of outer quotes. With `/S` cmd removes exactly that first and last quote and runs the
  rest as written, whatever quotes the command holds (`AgentControl-AgentToolLauncher-CmdCommandLineAsTyped`).
- *Command adaptation (PowerShell only)*: when the shell kind is `PowerShellCore` or
  `WindowsPowerShell` and the command, after trimming leading whitespace, begins with a `"` or
  `'` character, the value passed to `-Command` is `&` followed by the trimmed command, with or
  without `-NoExit`. This
  is required because PowerShell treats a leading quoted string as an expression and only
  prints it; the call operator makes it invoke the quoted executable path (for example
  `& "C:\Program Files\Tool\tool.exe" --flag`). A command already beginning with `&` (call
  operator) or `.` (dot-source operator), or beginning with anything other than a quote, is
  passed through verbatim, so it is never double-prefixed. cmd (`/S /K`, `/S /C`) and POSIX (`-c`) commands
  are never modified because those shells execute a quoted path directly
  (`AgentControl-AgentToolLauncher-QuotedPathInvocation`). The adaptation is implemented by
  the private helper `ApplyPowerShellCallOperator`.

**ComposeCommandLine**: Composes the command line run in the shell from the tool's command and the user's arguments.

- *Parameters*: `string command` (must not be blank), `string? arguments`.
- *Returns*: `string` — the trimmed command when the arguments are blank; otherwise the trimmed command, one space and
  the arguments with only their leading and trailing whitespace removed (the rest is as typed, never quoted or escaped;
  `AgentControl-AgentToolLauncher-ComposeCommandLine`).
- *Design*: the arguments are user-authored and treated exactly like a custom command: never quoted or escaped, so the
  shell interprets them by its own rules (PowerShell treats `$`, backticks and `;` specially; cmd `&`, `|`, `^` and
  `%`); double quotes reach every shell unchanged (see the Command shell command line above). The result is still one
  script text for `BuildProcessStartInfo`, so the call-operator rule above applies to the whole composed text and
  `"C:\x y\tool.exe" --a` becomes `& "C:\x y\tool.exe" --a --model m`
  (`AgentControl-AgentToolLauncher-QuotedPathInvocation`). Nothing is expanded: an environment variable the arguments
  reference stays a reference. The arguments must be one line: the callers keep them on one line
  (`LaunchProfileRules.NormalizeArguments`), and arguments holding a carriage return, line feed, next line, line
  separator or paragraph separator are refused, since a line break would end the shell's command line and start another
  command (`AgentControl-AgentToolLauncher-ArgumentsOneLine`).
- *Exceptions*: `ArgumentException` for a blank command or for arguments with any of those line breaks.

**Launch**: Starts a process from a previously built `ProcessStartInfo`.

- *Parameters*: `ProcessStartInfo startInfo`, `ILogger? logger = null`.
- *Returns*: `Process` — the caller owns its lifetime (`AgentToolProcessStarter` disposes it at
  once, releasing only the handle).
- *Postconditions*: Logs the launch at `Debug` before starting and `Information` after a successful start, including the
  elapsed time and PID. The shell's file name and arguments are logged as typed (`ProcessStartInfo.Arguments` for cmd,
  the joined `ArgumentList` otherwise), through a `SecretRedactingLogger`, which removes `key=value` secrets and the
  like. AgentControl never expands an environment variable (no `Environment.ExpandEnvironmentVariables` or similar on a
  command or arguments): a secret the user references as `$env:NAME` (PowerShell), `%NAME%` (cmd) or `$NAME` (POSIX
  shells) is logged as that reference, and only the shell puts in its value after the text was logged
  (`AgentControl-AgentToolLauncher-EnvironmentNotExpanded`). Isolated from `BuildProcessStartInfo` specifically so unit
  tests can verify the constructed `ProcessStartInfo` without invoking this method, which spawns a real OS process.

#### Error Handling

`BuildProcessStartInfo` throws `ArgumentNullException` for a null `shell`,
`ArgumentException` for a null/empty/whitespace `command` or `workingDirectory`, and
`ArgumentOutOfRangeException` for an unrecognized `ShellKind` value. `Launch` throws
`ArgumentNullException` for a null `startInfo` and `InvalidOperationException` when the
process fails to start (either `Process.Start` returning `null`, or a caught `Win32Exception`,
whose `NativeErrorCode` is logged at `Error` level — captured for the same class of
intermittent-launch-failure diagnostics as `GitClient.RunGit`).

#### Dependencies

- **ShellKind**, **DetectedShell** — the shell descriptor produced by `ShellDetector`.
- **AppLogging** (`Logging` subsystem) — supplies the fallback `ILoggerFactory` when no
  `logger` is passed.
- **SecretRedactingLogger** (`PackageCredentials` subsystem) — wraps the logger so nothing secret-like reaches the
  log.
- **.NET BCL** — `System.Diagnostics.Process`/`ProcessStartInfo`, `System.Diagnostics.Stopwatch`.

#### Callers

- **RepoCardViewModel.LaunchAgentToolAsync** (started by `Launch`, after `EnsureAgentFilesSyncedBeforeLaunchAsync` has
  verified the repo's agent files against the pinned package) - resolves the launch profile and its command, calls
  `ComposeCommandLine` with the profile's arguments, then (on a worker thread) `ShellDetector.Detect` followed by
  `BuildProcessStartInfo` (passing the keep-shell-open setting in force at that moment) and hands
  the result to an `IAgentToolProcessStarter` (the `AgentToolProcessStarter` unit, which calls
  `Launch`), unless the user cancelled the launch after agent files that were needed could not
  be installed; no other outcome of that check gates the launch, and the spawn itself is unchanged.
- **AgentToolProcessStarter.Start** — the only caller of `Launch`.
