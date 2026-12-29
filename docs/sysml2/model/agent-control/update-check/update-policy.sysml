package AgentControl_UpdatePolicy {
    private import AgentControl_PackageVersion::*;
    private import AgentControl_GitHubReleaseClient::*;
    private import SoftwareItemMetadata::*;

    part def UpdatePolicy {
        doc /* Pure rules of the release notice, with the clock reading passed in: a development build (version 0.0.0 in any form) has no version to check with, a background check is due at most once a day while checking is on (or when the last check lies in the future), a release is announced only when it is a release version newer than the running one and than the skipped version and no plausible reminder pause runs, and a reminder ends one day, one week or one calendar month after it is chosen (UpdateReminderDelay). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/UpdateCheck/UpdatePolicy.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/UpdateCheck/UpdatePolicyTests.cs");
            designFiles = ("docs/design/agent-control/update-check/update-policy.md");
            verificationFiles = ("docs/verification/agent-control/update-check/update-policy.md");
            requirementFiles = ("docs/reqstream/agent-control/update-check/update-policy.yaml");
        }
    }

    // Compares the running version, the release and the skipped version with the comparison the package pins use
    dependency UpdatePolicy to PackageVersion;

    // Decides about the release the client found (its LatestRelease value)
    dependency UpdatePolicy to GitHubReleaseClient;
}
