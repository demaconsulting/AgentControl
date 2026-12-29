package AgentControl_LaunchProfileResolver {
    private import AgentControl_LaunchProfileRules::*;
    private import AgentControl_AgentToolCatalog::*;
    private import AgentControl_RepoGroupName::*;
    private import SoftwareItemMetadata::*;

    part def LaunchProfileResolver {
        doc /* Decides the launch profile a repo launches with - its own choice, else the nearest group that chose (its group, then each group outside it), else the Settings default (the first profile when it names none); a removed profile, or the implicit default earlier development builds stored, is skipped, and there is no implicit default - what each choice runs, and the labeled entries of the Launch drop-down and the default launch profile pickers (only the user's profiles, plus Inherit for a repo or a group). Pure. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Settings/LaunchProfileResolver.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Settings/LaunchProfileResolverTests.cs");
            designFiles = ("docs/design/agent-control/settings/launch-profile-resolver.md");
            verificationFiles = ("docs/verification/agent-control/settings/launch-profile-resolver.md");
            requirementFiles = ("docs/reqstream/agent-control/settings/launch-profile-resolver.yaml");
        }
    }

    // Reads references to profiles the way the repair does (letter case, the legacy implicit default); makes the
    // GitHub Copilot CLI profile for settings that hold none
    dependency LaunchProfileResolver to LaunchProfileRules;

    // Describes what a choice runs with each tool's facts
    dependency LaunchProfileResolver to AgentToolCatalog;

    // Walks the group hierarchy with the group name rules (spelling, letter case)
    dependency LaunchProfileResolver to RepoGroupName;
}
