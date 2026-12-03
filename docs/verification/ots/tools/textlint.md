## TextLint Verification

This document provides the verification evidence for the `TextLint` OTS software item.

### Required Functionality

DemaConsulting.TextLint.Tool spell-checks the files configured in `.textlint.yaml` in `lint.ps1`, the
CI merge gate, accepting the technical terms of the configured dictionary.

### Verification Approach

TextLint is verified by its self-validation. The CI quality-checks job runs
`dotnet textlint --validate --results artifacts/textlint-self-validation.trx`, which exercises the
built-in test suite and records the results for ReqStream. The same job then runs `lint.ps1 -All`,
which spell-checks the repository and fails the build on any reported issue.

### Test Scenarios

#### TextLintTool_CheckCleanFile

**Scenario**: TextLint checks a correctly spelled file.

**Expected**: No issue is reported.

**Requirement coverage**: `AgentControl-OTS-TextLint-SpellCheck`.

#### TextLintTool_CheckMisspelling

**Scenario**: TextLint checks a file with a misspelled word.

**Expected**: The misspelled word is reported.

**Requirement coverage**: `AgentControl-OTS-TextLint-SpellCheck`.

#### TextLintTool_CheckSettingsFile

**Scenario**: TextLint runs with a settings file.

**Expected**: The settings of the file are applied.

**Requirement coverage**: `AgentControl-OTS-TextLint-SpellCheck`.

#### TextLintTool_CheckTechnicalTerms

**Scenario**: TextLint checks a file that uses words of the technical-term dictionary.

**Expected**: The dictionary words are accepted.

**Requirement coverage**: `AgentControl-OTS-TextLint-SpellCheck`.
