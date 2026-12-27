# OTS Software Integration Design

This document provides the integration and usage design for all Off-The-Shelf (OTS) software
items used by the Agent Control.

## Scope

OTS items are third-party tools and libraries consumed by the project. This document covers the
integration pattern and usage design for each item. The internal design of OTS items is out of
scope; only how this project integrates and uses each item is documented.

## Runtime OTS Items

Runtime OTS items are linked into the application and ship with it. They are parts of the system in
`docs/sysml2/model/ots.sysml`, and each unit that uses one declares a dependency on it:

- Avalonia (*avalonia.md*) — cross-platform UI framework, used by `Program`, `LauncherUI` and its
  `DialogBehavior`, `RepoCardViewModel` and `RepoImageLocator` units
- Material.Icons.Avalonia (*material-icons.md*) — Material Design icon library, used by the `LauncherUI` views and
  `RepoCardViewModel`
- Microsoft.Extensions.Logging.Abstractions (*logging-abstractions.md*) — logging contract (`ILogger`), used by
  `Program`, `Logging` and every unit that logs (listed in its design document)
- NuGetCaching (*nuget-caching.md*) — NuGet package listing and caching library, used by
  `NuGetSourceProvider`, `GitCredentialClient`, `CredentialPromptViewModel`, `PackageCredentialCallback`,
  `SecretRedactingLogger` and `SessionCredentialStore`
- Serilog (*serilog.md*) — structured-logging library, used by `Program` and `Logging`

## OTS Tools

OTS tools build, test, package, and document the application but never ship. They are parts of the
`Toolchain` in `docs/sysml2/model/tools.sysml`, and their design documents are in `ots/tools/`:

![OTS Tools](ToolchainView.svg)

- BuildMark (*buildmark.md*) — build-notes documentation tool
- CanvasNet (*canvasnet.md*) — diagram and image rendering tool
- FileAssert (*fileassert.md*) — document assertion tool
- FlaUI (*flaui.md*) — Windows UI Automation testing library
- LintMark (*lintmark.md*) — Markdown lint and auto-fix tool
- PrintMark (*printmark.md*) — Markdown-to-PDF document compilation tool
- ReqStream (*reqstream.md*) — requirements traceability tool
- ReviewMark (*reviewmark.md*) — file review enforcement tool
- SarifMark (*sarifmark.md*) — SARIF report conversion tool
- SbomMark (*sbommark.md*) — software bill of materials (SBOM) tool for the installer
- SonarMark (*sonarmark.md*) — SonarCloud quality report tool
- SonarScanner (*sonarscanner.md*) — SonarCloud static analysis scanner
- SysML2Tools (*sysml2tools.md*) — architecture model validation and diagram rendering tool
- TextLint (*textlint.md*) — spell-checking tool
- VersionMark (*versionmark.md*) — tool-version documentation tool
- WiX Toolset (*wixtoolset.md*) — Windows MSI installer packaging tool
- xUnit (*xunit.md*) — unit-testing framework
- YamlLint (*yamllint.md*) — YAML lint and auto-fix tool

## References

N/A
