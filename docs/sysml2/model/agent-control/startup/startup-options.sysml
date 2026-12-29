package AgentControl_StartupOptions {
    private import SoftwareItemMetadata::*;

    part def StartupOptions {
        doc /* Parses config-dir/git/agent-tool startup argument overrides and the test-only release-check overrides (the address asked and the running version assumed). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Startup/StartupOptions.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Startup/StartupOptionsTests.cs");
            designFiles = ("docs/design/agent-control/startup/startup-options.md");
            verificationFiles = ("docs/verification/agent-control/startup/startup-options.md");
            requirementFiles = ("docs/reqstream/agent-control/startup/startup-options.yaml");
        }
    }
}
