## SbomMark Verification

This document provides the verification evidence for the `SbomMark` OTS software item. Requirements for this OTS
item are defined in the SbomMark OTS Software Requirements document.

### Required Functionality

SbomMark writes a CycloneDX 1.6 and an SPDX 2.3 SBOM of the MSI installer next to it after the WiX build, from the bytes
that the installer installs and the restore graph of the published application. Its `sbommark` command checks the
SBOMs against a conformance profile and writes the dependency report, including the build-time components, for the
Build Notes.

### Verification Approach

SbomMark is verified by three complementary layers of evidence. First, the CI package-msi job runs
`dotnet sbommark --validate --results artifacts/sbommark-self-validation.trx`, exercising SbomMark's built-in
self-validation suite and recording the results for ReqStream.

Second, after the MSI is built the CI package-msi job runs `dotnet sbommark check <sbom> --profile ntia-2021` on the
CycloneDX and on the SPDX file that the build wrote next to the installer. The command exits with an error on any
finding, so SBOMs that lack an NTIA 2021 minimum element fail the build. An informational step also runs
`dotnet sbommark check <sbom> --profile bsi-tr-03183-2` on both files; it reports the BSI TR-03183-2 status and never
fails the job.

Third, FileAssert checks the outputs. The CI package-msi job runs
`dotnet fileassert --results artifacts/fileassert-sbommark.trx sbommark` after the checks, which asserts that the build
wrote exactly one CycloneDX 1.6 and one SPDX 2.3 SBOM next to the installer, named after it, and that they list the
packages that the application bundles. The documentation job runs
`dotnet fileassert --results artifacts/fileassert-build-notes.trx build-notes`, which asserts that the dependency
report generated with `--build-dependencies` lists the build-time components.

### Test Scenarios

#### SbomMarkTool_GenerateBothFormats

**Scenario**: SbomMark self-validation generates the SBOMs of a package.

**Expected**: Writes both a CycloneDX and an SPDX document.

**Requirement coverage**: `AgentControl-OTS-SbomMark`.

#### SbomMarkTool_CheckPassesCleanDocument

**Scenario**: SbomMark self-validation checks an SBOM that meets the conformance profile.

**Expected**: Reports no findings and exits 0.

**Requirement coverage**: `AgentControl-OTS-SbomMark`.

#### SbomMarkTool_ReportDependencies

**Scenario**: SbomMark self-validation writes the dependency report of a package.

**Expected**: Writes the dependency report as Markdown.

**Requirement coverage**: `AgentControl-OTS-SbomMark`.

#### SbomMark_InstallerSboms

**Scenario**: After the MSI is built, FileAssert checks the SBOMs that the build wrote next to the installer.

**Expected**: The installer folder contains exactly one `AgentControl-*.cdx.json` file that names CycloneDX and the
packages Avalonia, NuGet.Caching, and Serilog, and exactly one `AgentControl-*.spdx.json` file that names SPDX-2.3 and
the product.

**Requirement coverage**: `AgentControl-OTS-SbomMark`.

#### SbomMark_ReportBuildDependencies

**Scenario**: After `sbommark report --build-dependencies`, FileAssert checks the dependency report that the Build
Notes include.

**Expected**: The report contains the Dependency Report title, the Shipped Components section, the Build-Time and
Development Dependencies section, and the build-time component `Microsoft.SourceLink.GitHub`.

**Requirement coverage**: `AgentControl-OTS-SbomMark`.
