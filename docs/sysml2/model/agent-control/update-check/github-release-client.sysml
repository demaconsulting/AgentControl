package AgentControl_GitHubReleaseClient {
    private import AgentControl_PackageVersion::*;
    private import AgentControl_BlockingCallGuard::*;
    private import AgentControl_SecretRedactingLogger::*;
    private import SoftwareItemMetadata::*;

    part def GitHubReleaseClient {
        doc /* Asks GitHub's latest-release resource of the AgentControl repository (one anonymous HTTPS GET with a User-Agent and the GitHub JSON media type, through the system proxy, with a 15-second time limit and a 1 MiB answer limit; the address and the HTTP handler can be injected) and returns the release's version and page (LatestRelease), no usable release for a draft, a prerelease or a version with a prerelease suffix, or a failure with a reason (offline, DNS, TLS, an HTTP error status such as a 403 or 429 rate limit, a redirect (not followed), an answer over the size limit, a time-out, malformed JSON, a release page that is not an https address on github.com), never an exception except the caller's cancellation; ReleaseLookupResult and LatestRelease are its supporting value types. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/UpdateCheck/GitHubReleaseClient.cs", "src/DemaConsulting.AgentControl/UpdateCheck/ReleaseLookupResult.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/UpdateCheck/GitHubReleaseClientTests.cs");
            designFiles = ("docs/design/agent-control/update-check/github-release-client.md");
            verificationFiles = ("docs/verification/agent-control/update-check/github-release-client.md");
            requirementFiles = ("docs/reqstream/agent-control/update-check/github-release-client.yaml");
        }
    }

    // Reads the release's tag as a version with the comparison the package pins use
    dependency GitHubReleaseClient to PackageVersion;

    // Refuses to run on a thread the tests guard: resolving the proxy and the host name can block
    dependency GitHubReleaseClient to BlockingCallGuard;

    // Removes any secret from an exception message put into a failure reason (SecretRedactor.SafeMessage)
    dependency GitHubReleaseClient to SecretRedactingLogger;

    // Logs the outcome of each look-up through the Microsoft.Extensions.Logging contract
    dependency GitHubReleaseClient to OtsDependencies::LoggingAbstractions;
}
