### ShellDetector

![AgentToolLauncher Structure](AgentToolLauncherView.svg)

#### Purpose

`ShellDetector` detects the best available shell/terminal to launch the configured agentic CLI
tool in, preferring the highest installed PowerShell. Per architecture.md's `AgentToolLauncher`
subsystem description, detection order on Windows is: highest installed PowerShell (`pwsh` on
`PATH` or well-known install locations) > Windows PowerShell 5.x > `cmd.exe`. On macOS/Linux,
the user's default shell (`$SHELL`, falling back to `/bin/sh`) is used directly since
PowerShell is not assumed to be installed there.

#### Data Model

**WellKnownPwshPaths**, **WellKnownWindowsPowerShellPaths**: `static readonly string[]` —
fixed, well-known Windows install locations for PowerShell 7+ and Windows PowerShell 5.x,
consulted only after `PATH`-based resolution fails.

**\_resolveOnPath**, **\_fileExists**, **\_getShellEnvironmentVariable**, **\_isWindows**:
constructor-injected delegates/flags for every piece of environment probing (`PATH`
resolution, file existence, environment variables, and current OS), so tests can exercise
every detection branch deterministically without depending on what is actually installed on
the test machine.

#### Key Methods

**Constructor**: Accepts optional overrides for every injected delegate, defaulting to real
`PATH`-scanning, `File.Exists`, the `$SHELL` environment variable, and
`OperatingSystem.IsWindows()` respectively.

**Detect**: Detects the shell to use.

- *Parameters*: `string? shellPreference` — the user's configured shell preference (from
  `AppSettings.ShellPreference`), or `null`/omitted for auto-detection.
- *Returns*: `DetectedShell` — the detected/resolved `ShellKind` and executable path to launch.
- *Postconditions*: When `shellPreference` is blank or all-whitespace, follows the
  auto-detection behavior below. Otherwise, a recognized keyword for the current OS
  (`pwsh`/`powershell`/`cmd` on Windows, `bash`/`zsh`/`sh` elsewhere, matched
  case-insensitively) is resolved to its installed path where possible; any other value is
  treated as a custom shell executable name/path and launched using POSIX `-c` invocation
  semantics (`AgentControl-ShellDetector-ShellPreference`). The POSIX keyword is normalized
  to lowercase before `PATH` lookup/fallback, so a differently-cased preference (e.g. `BASH`)
  still resolves/launches the lowercase executable, matching case-sensitive POSIX filesystems.
- *Auto-detection*: On Windows, follows the PowerShell 7+ → PowerShell 5.x → `cmd.exe`
  fallback chain (`AgentControl-ShellDetector-DetectWindows`); elsewhere, returns the `$SHELL`
  environment variable's value or `/bin/sh` if unset
  (`AgentControl-ShellDetector-DetectPosix`).

#### Error Handling

`Detect` never throws on a thread that may block - every branch has a guaranteed final fallback (`cmd.exe` on Windows,
`/bin/sh` on POSIX), so shell detection always produces an answer. The default `PATH`-scanning
implementation silently skips malformed `PATH` entries (e.g. containing invalid path
characters) rather than treating them as a detection failure. The one refusal is the guard: on a thread
the tests guarded (the UI thread) it throws `BlockingCallOnGuardedThreadException` before probing anything
(a test-only guard, evidence for `Quality-UiThreadRegressionGuard`, not a product requirement).

#### Dependencies

- **ShellKind**, **DetectedShell** (subsystem-level types, folded into
  `docs/design/agent-control/agent-tool-launcher.md`) — the detection result type.
- **BlockingCallGuard** (`Utilities`) — asked before the probes, a regression guard for UI-thread work.
- **.NET BCL** — `Environment.GetEnvironmentVariable`, `File.Exists`, `OperatingSystem.IsWindows`.

#### Callers

- **RepoCardViewModel.LaunchAgentToolAsync** (called from `LaunchAsync`) — holds the `ShellDetector` the card was
  given (a new one by default) and calls `Detect`, passing the `AppSettings.ShellPreference` read on the UI thread,
  immediately before building the process start info and starting the process. The call is made inside the card's
  `_backgroundWork.RunAsync` job, so it runs on a thread-pool worker and never on the UI thread (the guard refuses it
  anywhere the tests guard); the detection's PATH and file-system probes therefore never freeze the window.
