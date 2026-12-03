## LintMark

This document describes the integration and usage design for the `LintMark` OTS software item.

### Purpose

LintMark (`DemaConsulting.LintMark`) lints and auto-fixes the Markdown files of the repository, so the
documentation compiled into the release documents keeps a consistent structure and formatting.

### Features Used

- Linting of Markdown files against the rules in `.lintmark.yaml`
- Auto-fix of fixable problems to the canonical form in place
- Built-in self-validation suite (`--validate --results`)

### Integration Pattern

LintMark is consumed as a dotnet tool restored from the tool manifest. `lint.ps1` runs it and fails the
lint gate on any finding; `fix.ps1` runs it in fix mode locally on the changed Markdown files, or on the
whole repository. The CI quality-checks job runs the self-validation and stores
`artifacts/lintmark-self-validation.trx` as OTS evidence.
