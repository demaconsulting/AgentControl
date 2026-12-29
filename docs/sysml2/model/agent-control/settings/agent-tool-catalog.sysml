package AgentControl_AgentToolCatalog {
    private import SoftwareItemMetadata::*;

    part def AgentToolCatalog {
        doc /* The one place of per-tool facts: for each agent tool the command that starts it (the custom command for the custom tool), its friendly name, the short name the Launch button shows (a custom command's program name), and the help of its arguments - the tool's common flags with an example, or for a custom command that the arguments follow it. Pure data; a new tool or flag is added here only. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Settings/AgentToolCatalog.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Settings/AgentToolCatalogTests.cs");
            designFiles = ("docs/design/agent-control/settings/agent-tool-catalog.md");
            verificationFiles = ("docs/verification/agent-control/settings/agent-tool-catalog.md");
            requirementFiles = ("docs/reqstream/agent-control/settings/agent-tool-catalog.yaml");
        }
    }
}
