package AgentControl_LaunchProfileRules {
    private import AgentControl_AgentToolCatalog::*;
    private import SoftwareItemMetadata::*;

    part def LaunchProfileRules {
        doc /* The rules for launch profiles: arguments kept on one line, profile names cleaned up and checked (not empty, at most 40 characters, unique ignoring letter case), stable profile identifiers, the profile named after an agent tool (made from the agent tool older settings stored, or when there is none), and the repair of stored profiles and references to profiles (the implicit default of earlier development builds reading as unset), so a damaged settings file never keeps the application from starting. Pure. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Settings/LaunchProfileRules.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Settings/LaunchProfileRulesTests.cs");
            designFiles = ("docs/design/agent-control/settings/launch-profile-rules.md");
            verificationFiles = ("docs/verification/agent-control/settings/launch-profile-rules.md");
            requirementFiles = ("docs/reqstream/agent-control/settings/launch-profile-rules.yaml");
        }
    }

    // Names the profile made for an agent tool after the tool's friendly name
    dependency LaunchProfileRules to AgentToolCatalog;
}
