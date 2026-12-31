## Microsoft.Extensions.Logging.Abstractions

This document describes the integration and usage design for the
`Microsoft.Extensions.Logging.Abstractions` OTS software item.

### Purpose

Microsoft.Extensions.Logging.Abstractions provides the `ILogger`, `ILogger<T>` and `ILoggerFactory`
contract through which AgentControl's units log (`AgentControl-OTS-LoggingAbstractions-Logger`). It
ships as part of the application, so it is a part of the system in `docs/sysml2/model/ots.sysml`.

### Features Used

- `ILogger` and `ILogger<T>` with message templates, structured properties, levels and scopes
- `ILogger.IsEnabled` to guard log calls whose arguments are costly to build, so nothing is evaluated for a
  disabled level
- `ILoggerFactory` for creating category loggers
- `NullLogger` where a caller passes no logger

### Integration Pattern

Microsoft.Extensions.Logging.Abstractions is consumed as a NuGet package reference of the main project.
Units take an `ILogger` (or create one from `AppLogging.Factory`) and never reference a concrete
logging library. The `Logging` subsystem connects the contract to the Serilog file sink
(`Serilog.Extensions.Logging`), and `SecretRedactingLogger` wraps an `ILogger` so that no secret reaches
the log. Users of the library: `Program`, the `Logging` subsystem, `GitSourceProvider`,
`NuGetSourceProvider`, `AgentToolLauncher`, `GitClient`, `GitCredentialClient`, `GitRemoteClient`,
`MainWindowViewModel`, `RepoCardViewModel`, `PackageCredentialCallback`, `SecretRedactingLogger`,
`PackageContentExtractor`, `PackageZipExtractor`, `SettingsStore`, and the views of the `LauncherUI` and
`RepoSync` subsystems.
