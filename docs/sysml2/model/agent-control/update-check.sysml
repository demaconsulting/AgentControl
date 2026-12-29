package AgentControl_UpdateCheckSubsystem {
    public import AgentControl_GitHubReleaseClient::*;
    public import AgentControl_UpdatePolicy::*;
    private import SoftwareItemMetadata::*;

    part def UpdateCheckSubsystem {
        doc /* Finds out whether a newer AgentControl release is published and decides whether to announce it: GitHubReleaseClient asks GitHub's latest-release resource of the AgentControl repository anonymously (AgentControl's only outbound call besides the package sources and the git remotes of the user's repositories) and returns every outcome as a result, and UpdatePolicy holds the pure rules of the notice (development builds never check, at most one background check a day, only a newer release version that is not skipped is announced, and a reminder pauses every notice until its time). The notice itself is LauncherUI's UpdateNoticeViewModel. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.AgentControl.Tests/UpdateCheck/UpdateCheckSubsystemTests.cs");
            designFiles = ("docs/design/agent-control/update-check.md");
            verificationFiles = ("docs/verification/agent-control/update-check.md");
            requirementFiles = ("docs/reqstream/agent-control/update-check.yaml");
        }

        part gitHubReleaseClient : GitHubReleaseClient;
        part updatePolicy : UpdatePolicy;
    }
}
