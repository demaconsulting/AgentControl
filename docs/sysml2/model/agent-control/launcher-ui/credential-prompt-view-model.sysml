package AgentControl_CredentialPromptViewModel {
    private import SoftwareItemMetadata::*;

    part def CredentialPromptViewModel {
        doc /* Sign-in dialog view-model: shows which server will receive the credential, collects the user name and password, offers an opt-in "Remember on this computer" choice (kept by the user's Git credential helper, disabled when none is available), and answers once with a credential and the choice, or none. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/CredentialPromptViewModel.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/CredentialPromptViewModelTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/credential-prompt-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/credential-prompt-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/credential-prompt-view-model.yaml");
        }
    }

    // Answers a NuGet.Caching credential prompt request with a NuGet credential
    dependency CredentialPromptViewModel to OtsDependencies::NuGetCaching;
}
