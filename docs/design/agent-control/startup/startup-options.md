### StartupOptions

![Startup Structure](StartupView.svg)

#### Purpose

`StartupOptions` is an immutable representation of the fixed set of AgentControl command-line
startup arguments. AgentControl is a GUI application, so this parser intentionally supports
only the small set of flags needed for test isolation and troubleshooting, per architecture.md's
"Testability via config-dir override and stub executables" decision: a configuration directory
override so FlaUI-driven integration tests can point the app at an isolated settings folder
instead of the real `%APPDATA%\AgentControl\`, and git/agent-tool command overrides so those
same tests can substitute an arg-logging stub executable for git and the agentic CLI tool, and release-check overrides
so those tests can answer the check for a newer release from a local server and keep every other launch away from
GitHub.

#### Data Model

**ConfigDirectory**: `string?` — configuration directory override as a full path (a relative
value is resolved once, against the launch-time current directory, at parse time so later code can
never interpret it against another folder such as a target repo), or `null` to use the default
`%APPDATA%\AgentControl\`.

**GitExecutableOverride**: `string?` — git executable path override supplied for test
isolation, or `null`. Overrides only the startup-time default; the per-user `Settings`
subsystem's stored git executable path (if any) takes precedence once settings are loaded.

**AgentToolCommandOverride**: `string?` — agent tool command override supplied for test
isolation, or `null`. Same precedence rule as `GitExecutableOverride`.

**UpdateCheckUrl**: `Uri?` — the address the release check asks instead of GitHub's latest-release resource, always an
absolute http or https address, or `null` to ask GitHub.

**UpdateCheckVersion**: `string?` — the version the release check takes the running application to be (a development
build, version `0.0.0`, never checks, so the tests give a release version), never blank, or `null` for the
application's own version.

Instances are created exclusively via `Parse`; the private constructor performs no I/O.
Immutable and thread-safe once constructed.

#### Key Methods

**Parse**: Parses AgentControl's startup command-line arguments.

- *Parameters*: `string[] args`.
- *Returns*: `StartupOptions`.
- *Postconditions*: Walks the argument list, recognizing `--config-dir`, `--git-path`,
  `--agent-tool-command`, `--update-check-url` and `--update-check-version`, each consuming the value that follows it
  (`AgentControl-StartupOptions-Parse`, `AgentControl-StartupOptions-UpdateCheckOverrides`).

#### Error Handling

`Parse` throws `ArgumentNullException` for a null `args`, and `ArgumentException` when an
unsupported argument is encountered or when a recognized option is the last argument (missing
its required value), when the value of `--update-check-url` is not an absolute http or https address, or when the value
of `--update-check-version` is blank.

#### Dependencies

- **.NET BCL** — none beyond `System.Array`/`string` handling; no filesystem or process access.

#### Callers

- **Program.Main** — calls `Parse` on the raw `args` passed to `Main`, before any other startup
  step, and threads the resulting `StartupOptions` through to `SettingsStore.Load`/`GitClient`/
  `AgentToolLauncher` for configuration-directory and command overrides.
- **App** — passes `UpdateCheckUrl` to `GitHubReleaseClient` and `UpdateCheckVersion` (else `Program.Version`) to
  `MainWindowViewModel` as the running version of the release check.
- **RepoCardViewModel** — consults `GitExecutableOverride`/`AgentToolCommandOverride` as a
  first-run fallback when no per-user setting is configured.
