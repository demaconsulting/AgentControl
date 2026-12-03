## YamlLint

This document describes the integration and usage design for the `YamlLint` OTS software item.

### Purpose

YamlLint (`DemaConsulting.YamlLint.Tool`) lints and auto-fixes the YAML files of the repository
(workflows, requirements, review, and tool configuration). It reads `.yamllint.yaml` and runs on .NET,
so the toolchain needs no Python environment.

### Features Used

- Linting against the rules in `.yamllint.yaml` (`dotnet yamllint .`)
- Auto-fix of fixable problems in place with LF line endings (`--fix`)
- Built-in self-validation suite (`--validate --results`)

### Integration Pattern

YamlLint is consumed as a dotnet tool restored from the tool manifest. `lint.ps1` runs
`dotnet yamllint .` and fails the lint gate on any reported problem; `fix.ps1` runs
`dotnet yamllint --fix` locally on the changed YAML files, or on the whole repository. The `ignore`
globs of `.yamllint.yaml` exclude vendored and generated YAML in both cases. The CI quality-checks job
runs the self-validation and stores `artifacts/yamllint-self-validation.trx` as OTS evidence.
