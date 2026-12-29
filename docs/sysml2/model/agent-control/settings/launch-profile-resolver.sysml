package AgentControl_LaunchProfileResolver {
    private import AgentControl_LaunchProfileRules::*;
    private import AgentControl_AgentToolCatalog::*;
    private import AgentControl_RepoGroupName::*;
    private import SoftwareItemMetadata::*;

    part def LaunchProfileResolver {
        doc /* Decides the launch profile a repo launches with - its own choice, else the nearest group that chose (its group, then each group outside it), else the Settings default, else the implicit default (the Settings agent tool with its arguments); a choice of the implicit default stops the search and a removed profile is skipped - what each choice runs, and the labeled entries of the Launch drop-down and the default launch profile pickers. Pure. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Settings/LaunchProfileResolver.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Settings/LaunchProfileResolverTests.cs");
            designFiles = ("docs/design/agent-control/settings/launch-profile-resolver.md");
            verificationFiles = ("docs/verification/agent-control/settings/launch-profile-resolver.md");
            requirementFiles = ("docs/reqstream/agent-control/settings/launch-profile-resolver.yaml");
        }
    }

    // Reads references to profiles the way the repair does (the implicit default, letter case)
    dependency LaunchProfileResolver to LaunchProfileRules;

    // Names the implicit default and describes what a choice runs with each tool's facts
    dependency LaunchProfileResolver to AgentToolCatalog;

    // Walks the group hierarchy with the group name rules (spelling, letter case)
    dependency LaunchProfileResolver to RepoGroupName;
}
