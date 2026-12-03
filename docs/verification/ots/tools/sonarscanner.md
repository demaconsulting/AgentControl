## SonarScanner Verification

This document provides the verification evidence for the `SonarScanner` OTS software item.

### Required Functionality

dotnet-sonarscanner submits the static analysis and coverage of the CI build to SonarCloud, whose quality
gate SonarMark reports in the Code Quality document.

### Verification Approach

SonarScanner has no self-validation, so it is verified by the evidence of its CI run. After the
`dotnet dotnet-sonarscanner end` step, the CI build job runs
`dotnet fileassert --results artifacts/fileassert-sonarscanner-{os}.trx sonarscanner`, which asserts
that the scanner wrote its `report-task.txt` file with the identifier of the analysis task it submitted
to SonarCloud. The build job runs on Windows, Ubuntu, and macOS with network access to SonarCloud and a
valid `SONAR_TOKEN`.

### Test Scenarios

#### SonarScanner_AnalysisSubmitted

**Scenario**: The CI build job runs the SonarScanner `begin` and `end` steps around the build and tests.

**Expected**: The scanner uploads the analysis and records the submitted task in
`.sonarqube/**/report-task.txt` (`ceTaskId=`).

**Requirement coverage**: `AgentControl-OTS-SonarScanner-Analysis`.
