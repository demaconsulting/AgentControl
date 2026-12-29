package AgentControl_SettingsWindowViewModel {
    private import AgentControl_UpdatePolicy::*;
    private import AgentControl_LaunchProfilesViewModel::*;
    private import AgentControl_LaunchProfileResolver::*;
    private import AgentControl_LaunchProfileRules::*;
    private import AgentControl_AgentToolCatalog::*;
    private import SoftwareItemMetadata::*;

    part def SettingsWindowViewModel {
        doc /* Settings dialog view-model: package sources list (zip folder, NuGet folder, NuGet server and Git repository, with the Add menu commands and the refusal of unusable Git settings), git override, agent tool with the arguments of each tool (the tooltip lists the chosen tool's common flags), the default launch profile with the Profiles... editor, shell preference, keep-shell-open choice, and the Updates section (the release-check switch, the skipped version and the end of a reminder pause while it still runs, with Reset). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/SettingsWindowViewModel.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/SettingsWindowViewModelTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/SettingsWindowServerSourceTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/SettingsWindowGitSourceTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/settings-window-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/settings-window-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/settings-window-view-model.yaml");
        }
    }

    // Describes the stored reminder only while it runs (UpdatePolicy.IsReminderActive)
    dependency SettingsWindowViewModel to UpdatePolicy;

    // Opens the launch profile editor on its working copy of the profiles
    dependency SettingsWindowViewModel to LaunchProfilesViewModel;

    // Lists the default launch profile choices, named after the chosen agent tool
    dependency SettingsWindowViewModel to LaunchProfileResolver;

    // Cleans up the arguments and the profiles it saves
    dependency SettingsWindowViewModel to LaunchProfileRules;

    // Shows the help of the chosen tool's arguments
    dependency SettingsWindowViewModel to AgentToolCatalog;
}
