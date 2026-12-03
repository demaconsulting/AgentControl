package AgentControl_GitRemoteClient {
    private import AgentControl_BlockingCallGuard::*;
    private import SoftwareItemMetadata::*;

    part def GitRemoteClient {
        doc /* Runs git against a remote repository whose content and answers are untrusted: lists tags without a clone, fetches exactly one tag shallow, lists the entries and reads the raw blobs of named paths without a checkout, with command-scoped hardening (no hooks, only the transport of the address, no submodules or filters, no trace output), no prompts for background work, bounded time and output, fixed failure messages and classified failures; uses only legal git ref names for tags and refuses a git older than the minimum supported version. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/GitIntegration/GitRemoteClient.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/GitIntegration/GitRemoteClientTests.cs", "test/DemaConsulting.AgentControl.Tests/GitIntegration/GitRemoteClientIntegrationTests.cs", "test/DemaConsulting.AgentControl.Tests/GitIntegration/GitRemoteStub.cs");
            designFiles = ("docs/design/agent-control/git-integration/git-remote-client.md");
            verificationFiles = ("docs/verification/agent-control/git-integration/git-remote-client.md");
            requirementFiles = ("docs/reqstream/agent-control/git-integration/git-remote-client.yaml");
        }
    }

    // Starts git on a worker and asks the blocking-call guard first, so the tests catch a start made on the caller's (UI) thread
    dependency GitRemoteClient to BlockingCallGuard;

    // Logs through the Microsoft.Extensions.Logging contract
    dependency GitRemoteClient to OtsDependencies::LoggingAbstractions;
}
