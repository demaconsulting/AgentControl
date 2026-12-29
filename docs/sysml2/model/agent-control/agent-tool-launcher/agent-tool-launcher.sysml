package AgentControl_AgentToolLauncher {
    private import SoftwareItemMetadata::*;

    part def AgentToolLauncher {
        doc /* Composes the command line from the tool's command and the user's arguments (as typed, one script text) and builds process-start information to run it inside a detected shell, with the shell kept open after the tool exits or ended together with it. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/AgentToolLauncher/AgentToolLauncher.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/AgentToolLauncher/AgentToolLauncherTests.cs");
            designFiles = ("docs/design/agent-control/agent-tool-launcher/agent-tool-launcher.md");
            verificationFiles = ("docs/verification/agent-control/agent-tool-launcher/agent-tool-launcher.md");
            requirementFiles = ("docs/reqstream/agent-control/agent-tool-launcher/agent-tool-launcher.yaml");
        }
    }

    // Logs through the Microsoft.Extensions.Logging contract
    dependency AgentToolLauncher to OtsDependencies::LoggingAbstractions;
}
