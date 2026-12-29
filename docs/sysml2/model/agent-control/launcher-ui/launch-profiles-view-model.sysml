package AgentControl_LaunchProfilesViewModel {
    private import AgentControl_LaunchProfileRules::*;
    private import AgentControl_AgentToolCatalog::*;
    private import SoftwareItemMetadata::*;

    part def LaunchProfilesViewModel {
        doc /* Launch profile editor view-model, opened from the Settings window - launch profiles are the only way to choose what a launch runs: adds, names, edits (agent tool, custom command, arguments with the tool's help), reorders and removes launch profiles on a working copy, never removes the last profile (Remove unavailable with a tooltip saying why) and starts with the GitHub Copilot CLI profile when given none, shows the first problem and keeps OK unavailable until there is none, asks before removing a profile that is in use, and returns the edited profiles on OK (Cancel changes nothing). No I/O. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/LaunchProfilesViewModel.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/LaunchProfilesViewModelTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/launch-profiles-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/launch-profiles-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/launch-profiles-view-model.yaml");
        }
    }

    // Checks profile names, cleans up names and arguments with the shared rules, and makes the first profile
    dependency LaunchProfilesViewModel to LaunchProfileRules;

    // Shows each tool's friendly name and the help of its arguments
    dependency LaunchProfilesViewModel to AgentToolCatalog;
}
