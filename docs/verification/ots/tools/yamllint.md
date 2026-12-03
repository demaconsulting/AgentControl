## YamlLint Verification

This document provides the verification evidence for the `YamlLint` OTS software item.

### Required Functionality

DemaConsulting.YamlLint.Tool lints every YAML file of the repository in `lint.ps1`, the CI merge gate,
and repairs fixable formatting problems when `fix.ps1` is run locally.

### Verification Approach

YamlLint is verified by its self-validation. The CI quality-checks job runs
`dotnet yamllint --validate --results artifacts/yamllint-self-validation.trx`, which exercises the
built-in test suite and records the results for ReqStream. The same job then runs `lint.ps1 -All`,
which lints every YAML file of the repository and fails the build on any reported problem. CI only
lints; fixing is a local `fix.ps1` step.

### Test Scenarios

#### YamlLintTool_LintDetectsProblems

**Scenario**: YamlLint lints a file with rule violations.

**Expected**: The problems are reported and the tool exits 1.

**Requirement coverage**: `AgentControl-OTS-YamlLint-Lint`.

#### YamlLintTool_LintAcceptsCleanFile

**Scenario**: YamlLint lints a clean file.

**Expected**: Nothing is reported and the tool exits 0.

**Requirement coverage**: `AgentControl-OTS-YamlLint-Lint`.

#### YamlLintTool_LintHonorsConfiguration

**Scenario**: YamlLint lints a file with a configuration file that changes rule levels.

**Expected**: The rule levels of the configuration file are applied.

**Requirement coverage**: `AgentControl-OTS-YamlLint-Lint`.

#### YamlLintTool_FixRepairsProblems

**Scenario**: YamlLint runs with `--fix` on a file with fixable problems.

**Expected**: The file is repaired in place and then lints clean.

**Requirement coverage**: `AgentControl-OTS-YamlLint-Fix`.
