package AgentControl_StartupOptions {
    private import AgentControl_PackageVersion::*;
    private import SoftwareItemMetadata::*;

    part def StartupOptions {
        doc /* Parses config-dir/git/agent-tool startup argument overrides and the test-only release-check overrides (the address asked, loopback only, and the running version assumed, which must be a version). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Startup/StartupOptions.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Startup/StartupOptionsTests.cs");
            designFiles = ("docs/design/agent-control/startup/startup-options.md");
            verificationFiles = ("docs/verification/agent-control/startup/startup-options.md");
            requirementFiles = ("docs/reqstream/agent-control/startup/startup-options.yaml");
        }
    }

    // Reads the running-version override the way the release check reads it
    dependency StartupOptions to PackageVersion;
}
