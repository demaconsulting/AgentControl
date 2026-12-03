## LintMark Verification

This document provides the verification evidence for the `LintMark` OTS software item.

### Required Functionality

DemaConsulting.LintMark lints every Markdown file of the repository in `lint.ps1`, the CI merge gate,
and rewrites fixable formatting problems when `fix.ps1` is run locally.

### Verification Approach

LintMark is verified by its self-validation. The CI quality-checks job runs
`dotnet lintmark --validate --results artifacts/lintmark-self-validation.trx`, which exercises the
built-in test suite and records the results for ReqStream. The same job then runs `lint.ps1 -All`,
which lints every Markdown file of the repository and fails the build on any finding. CI only lints;
fixing is a local `fix.ps1` step.

### Test Scenarios

#### LintMark_CleanFileNoFindings

**Scenario**: LintMark lints a clean file.

**Expected**: No finding is reported.

**Requirement coverage**: `AgentControl-OTS-LintMark-Lint`.

#### LintMark_ViolationsReported

**Scenario**: LintMark lints a file with rule violations.

**Expected**: The violations are reported.

**Requirement coverage**: `AgentControl-OTS-LintMark-Lint`.

#### LintMark_ConfigurationHonored

**Scenario**: LintMark lints with a configuration file.

**Expected**: The settings of the configuration file are applied.

**Requirement coverage**: `AgentControl-OTS-LintMark-Lint`.

#### LintMark_FixRewritesToCanonicalForm

**Scenario**: LintMark runs in fix mode on a file with fixable problems.

**Expected**: The file is rewritten to the canonical form.

**Requirement coverage**: `AgentControl-OTS-LintMark-Fix`.
