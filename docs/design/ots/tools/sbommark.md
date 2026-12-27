## SbomMark

This document describes the integration and usage design for the `SbomMark` OTS software item.

### Purpose

SbomMark (`DemaConsulting.SbomMark.MSBuild` and `DemaConsulting.SbomMark.Tool`) is chosen to give the MSI installer
its software bill of materials (SBOM): a CycloneDX 1.6 and an SPDX 2.3 document that describe the installer, the
components it contains, and the files it installs. Consumers of the release can use them to inventory the packages that
the self-contained application bundles (Avalonia, Serilog, NuGet.Caching, and their dependencies, including the .NET
runtime pack) and match them against vulnerability data. The build-time packages are listed only as components that
do not ship.

### Features Used

- Generation of the installer SBOMs after the WiX build, written next to the `.msi` and named after it
  (`AgentControl-{version}-win-x64.cdx.json` and `.spdx.json`)
- Hashing of the installed files from the administrative image of the installer (`msiexec /a`), so the hashes are
  those of the bytes that the installer installs
- The restore graph of the isolated publish (`project.assets.json`), which adds the licenses, suppliers, and
  dependencies of the bundled packages
- A decoration file that declares the license of the product, which the installer project does not declare itself
- Conformance checking (`sbommark check --profile ntia-2021`), which evaluates an SBOM against the NTIA 2021 minimum
  elements
- The dependency report (`sbommark report`), which lists the shipped and the build-time components for the Build Notes
- Built-in self-validation suite (`--validate`)

### Integration Pattern

The MSBuild extension is a build-time package reference of the installer project (`PrivateAssets="all"`), so it never
becomes part of the installer. The installer project sets `SbomMarkMsiName`, `SbomMarkMsiVersion` (the full semantic
version of the installer), `SbomMarkMsiPayloadDirectory` (the isolated publish folder, which also stands in for the
administrative image on a system that cannot make it), and `SbomMarkMsiAssetsFile` (the `project.assets.json` of the
isolated publish, for the `win-x64` runtime identifier). It sets `SbomMarkConformance` to `ntia-2021`, so that the
build evaluates the same conformance profile as the CI gate. It also sets `SbomMarkRandomIdentity` to `true` and
`SbomMarkNamespaceBaseUri` to `https://github.com/demaconsulting/AgentControl/sbom`, so that every build gives its
SBOMs a random SPDX document namespace and CycloneDX serial number under a namespace base that the project owns: the
default identity, derived from the name and version, would be shared by every rebuild of a version. The decoration
file `src/DemaConsulting.AgentControl.Msi/sbom-decoration.yaml` declares the MIT license of the product.

The `sbommark` command is also consumed as a dotnet tool restored from the tool manifest. The CI package-msi job runs
`dotnet sbommark --validate --results artifacts/sbommark-self-validation.trx` before the build. After the MSI is built
it runs `dotnet sbommark check <sbom> --profile ntia-2021` on the CycloneDX and the SPDX file, which fails the build
on any finding, and an informational `dotnet sbommark check <sbom> --profile bsi-tr-03183-2` step that never fails the
job. The job then runs `dotnet fileassert --results artifacts/fileassert-sbommark.trx sbommark`, which asserts that the
build wrote one SBOM of each format that names the bundled packages, and stores the results as OTS evidence. The job
uploads the two files with the installer, so that the release attaches them as assets. The documentation job runs
`dotnet sbommark report <sbom> --depth 1 --dependencies all --group license --build-dependencies` on the CycloneDX
file of the installer that the release publishes and includes the result in the Build Notes; its FileAssert
`build-notes` assertions check that the report lists the build-time components. Each invocation is a single process
call with no persistent state.
