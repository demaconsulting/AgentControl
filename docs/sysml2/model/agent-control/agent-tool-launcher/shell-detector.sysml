package AgentControl_ShellDetector {
    private import AgentControl_BlockingCallGuard::*;
    private import SoftwareItemMetadata::*;

    part def ShellDetector {
        doc /* Chooses the shell/terminal to launch the agent tool through, per platform. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/AgentToolLauncher/ShellDetector.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/AgentToolLauncher/ShellDetectorTests.cs");
            designFiles = ("docs/design/agent-control/agent-tool-launcher/shell-detector.md");
            verificationFiles = ("docs/verification/agent-control/agent-tool-launcher/shell-detector.md");
            requirementFiles = ("docs/reqstream/agent-control/agent-tool-launcher/shell-detector.yaml");
        }
    }

    // Asks before probing the shell, so a test refuses the detection on the UI thread
    dependency ShellDetector to BlockingCallGuard;
}
