package AgentControl_LaunchProfileRules {
    private import SoftwareItemMetadata::*;

    part def LaunchProfileRules {
        doc /* The rules for agent tool arguments and launch profiles: arguments kept on one line, profile names cleaned up and checked (not empty, at most 40 characters, not Default, unique ignoring letter case), stable profile identifiers, and the repair of stored per-tool arguments, profiles and references to profiles, so a damaged settings file never keeps the application from starting. Pure. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Settings/LaunchProfileRules.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Settings/LaunchProfileRulesTests.cs");
            designFiles = ("docs/design/agent-control/settings/launch-profile-rules.md");
            verificationFiles = ("docs/verification/agent-control/settings/launch-profile-rules.md");
            requirementFiles = ("docs/reqstream/agent-control/settings/launch-profile-rules.yaml");
        }
    }
}
