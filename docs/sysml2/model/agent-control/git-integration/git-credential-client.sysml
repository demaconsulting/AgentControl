package AgentControl_GitCredentialClient {
    private import AgentControl_BlockingCallGuard::*;
    private import SoftwareItemMetadata::*;

    part def GitCredentialClient {
        doc /* Keeps, finds and removes a package feed's sign-in in the user's own Git credential helper by running the user's git executable (credential fill, approve and reject); never interactive, time-bounded, never logs a secret, and implements the PackageCredentials subsystem's IRememberedCredentialStore so AgentControl never stores a secret itself. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/GitIntegration/GitCredentialClient.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/GitIntegration/GitCredentialClientTests.cs", "test/DemaConsulting.AgentControl.Tests/GitIntegration/GitCredentialClientIntegrationTests.cs", "test/DemaConsulting.AgentControl.Tests/GitIntegration/GitCredentialStub.cs");
            designFiles = ("docs/design/agent-control/git-integration/git-credential-client.md");
            verificationFiles = ("docs/verification/agent-control/git-integration/git-credential-client.md");
            requirementFiles = ("docs/reqstream/agent-control/git-integration/git-credential-client.yaml");
        }
    }

    // Starts git on a worker and asks the blocking-call guard first, so the tests catch a start made on the caller's (UI) thread
    dependency GitCredentialClient to BlockingCallGuard;

    // Returns the saved sign-in as a NuGet.Caching credential
    dependency GitCredentialClient to OtsDependencies::NuGetCaching;

    // Logs through the Microsoft.Extensions.Logging contract
    dependency GitCredentialClient to OtsDependencies::LoggingAbstractions;
}
