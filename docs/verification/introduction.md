# Introduction

This document provides the verification design for the Agent Control, a .NET desktop launcher
application that lets a company distribute proprietary AI-agent configuration alongside public
source repositories without committing that content to source control.

## Purpose

The purpose of this document is to describe how each requirement for the Agent Control is
verified. For every software item — system, subsystem, and unit — this document names the
verification approach, identifies the test scenarios (including boundary conditions and error
paths), describes what is mocked or stubbed, and maps each requirement to at least one named
test scenario. The document does not restate design; it explains how the design is proven correct.

## Scope

This document covers the verification design for the following software items:

**Local items:**

- **AgentControl** — system-level verification:
  - **Program** — entry point and bootstrap orchestrator (also documents Avalonia's `App`
    bootstrap responsibility, which has no dedicated unit test file)
  - **LauncherUI** subsystem
    - **MainWindowViewModel**, **RepoCardViewModel**, **SelectPackageWindowViewModel**,
      **SettingsWindowViewModel**, **SourceEditorViewModel**, **CredentialPromptViewModel**,
      **RepoImageLocator**, **RepoGroupHeaderViewModel**, **GroupNameViewModel**, **DialogBehavior**,
      **UpdateNoticeViewModel**
  - **AgentPackageManagement** subsystem
    - **PackageSource**, **PackageVersion**, **PackageVersionCache**, **PackageSourceRegistry**,
      **ZipFolderSourceProvider**, **NuGetSourceProvider**, **GitSourceProvider**,
      **GitRepositoryAddress**, **GitTagPattern**, **PackageContentIdentity**,
      **SignatureVerificationSupport**
  - **PackageCredentials** subsystem
    - **FeedOrigin**, **SessionCredentialStore**, **PackageCredentialCallback**,
      **SecretRedactingLogger**
  - **RepoSync** subsystem
    - **PackageContentExtractor**, **PackageZipExtractor**, **ReleaseNotesViewerViewModel**
  - **RepoConfig** subsystem
    - **RepoPinStore**
  - **AgentToolLauncher** subsystem
    - **ShellDetector**, **AgentToolLauncher**
  - **GitIntegration** subsystem
    - **GitClient**, **CommittedAgentFilesCache**, **GitCredentialClient**, **GitRemoteClient**
  - **Settings** subsystem
    - **SettingsStore**, **SettingsWriter**, **RepoGroupName**, **RepoGroupHierarchy**
  - **Logging** subsystem (no dedicated unit — indirect-only test coverage, disclosed below)
  - **Startup** subsystem
    - **StartupOptions**
  - **Utilities** subsystem
    - **PathHelpers** — safe path combination utilities
  - **UpdateCheck** subsystem
    - **GitHubReleaseClient**, **UpdatePolicy** — the check for a newer AgentControl release and the rules of its
      notice

**Runtime OTS items** (shipped with the application, verified by the application's tests):

- **Avalonia** — cross-platform UI framework
- **Material.Icons.Avalonia** — Material Design icon library
- **Microsoft.Extensions.Logging.Abstractions** — logging contract
- **NuGetCaching** — NuGet package listing and caching library
- **Serilog** — structured-logging library

**OTS tools** (never shipped, verified by the evidence they produce in CI):

- **BuildMark** — build-notes documentation tool
- **CanvasNet** — diagram and image rendering tool
- **FileAssert** — document assertion tool
- **FlaUI** — Windows UI Automation testing library
- **LintMark** — Markdown lint and auto-fix tool
- **PrintMark** — Markdown-to-PDF document compilation tool
- **ReqStream** — requirements traceability tool
- **ReviewMark** — file review enforcement tool
- **SarifMark** — SARIF report conversion tool
- **SbomMark** — software bill of materials (SBOM) tool for the installer
- **SonarMark** — SonarCloud quality report tool
- **SonarScanner** — SonarCloud static analysis scanner
- **SysML2Tools** — architecture model validation and diagram rendering tool
- **TextLint** — spell-checking tool
- **VersionMark** — tool-version documentation tool
- **WiX Toolset** — Windows MSI installer packaging tool
- **xUnit** — unit-testing framework
- **YamlLint** — YAML lint and auto-fix tool

The following topics are out of scope:

- Verification documents are not produced for the test projects themselves — they are the
  means of verification, not subjects of it
- Build pipeline CI configuration is excluded
- The internal implementation of OTS software items is excluded; only integration and usage
  are verified

## Folder Layout

The test folder structure mirrors the source subsystem breakdown:

```text
test/
├── DemaConsulting.AgentControl.Tests/    — unit and integration tests (xUnit v3)
│   ├── LauncherUI/
│   ├── AgentPackageManagement/
│   ├── PackageCredentials/
│   ├── RepoSync/
│   ├── RepoConfig/
│   ├── AgentToolLauncher/
│   ├── GitIntegration/
│   ├── Settings/
│   ├── Startup/
│   ├── Utilities/
│   └── UpdateCheck/
└── DemaConsulting.AgentControl.UiTests/  — FlaUI end-to-end Windows UI Automation tests
```

## Companion Artifact Structure

In-house items have corresponding artifacts in parallel directory trees:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#)

OTS items have parallel artifacts in (OTS tools use an extra `tools/` folder):

- Requirements: `docs/reqstream/ots/{ots-name}.yaml` or `docs/reqstream/ots/tools/{tool-name}.yaml` (kebab-case)
- Verification: `docs/verification/ots/{ots-name}.md` or `docs/verification/ots/tools/{tool-name}.md` (kebab-case)

Review-sets: defined in `.reviewmark.yaml`

## References

- Agent Control Software Design Document
- Agent Control releases (<https://github.com/demaconsulting/AgentControl/releases>)
