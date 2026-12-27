# OTS Software Verification

This section provides verification evidence for all Off-The-Shelf (OTS) software items
used by the Agent Control.

## Scope

Each OTS item is verified according to its category:

- **Runtime OTS items** ship with the application and are verified by its tests
- **OTS tools** never ship and are verified by the evidence they produce in CI: their own
  self-validation results (where the tool supports `--validate`), FileAssert assertions on the
  documents and files they produce, or, for a test framework such as xUnit or FlaUI, the test run itself

Internal OTS design is out of scope; only integration and usage evidence is documented.

## Runtime OTS Items

- Avalonia (*avalonia.md*) — cross-platform UI framework
- Material.Icons.Avalonia (*material-icons.md*) — Material Design icon library
- Microsoft.Extensions.Logging.Abstractions (*logging-abstractions.md*) — logging contract
- NuGetCaching (*nuget-caching.md*) — NuGet folder-feed and server listing, authentication and package caching
  library
- Serilog (*serilog.md*) — structured-logging library

## OTS Tools

The verification evidence of the OTS tools is in `ots/tools/`:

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
