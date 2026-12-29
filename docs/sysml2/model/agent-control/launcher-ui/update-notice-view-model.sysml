package AgentControl_UpdateNoticeViewModel {
    private import AgentControl_UpdatePolicy::*;
    private import AgentControl_GitHubReleaseClient::*;
    private import AgentControl_PackageVersion::*;
    private import SoftwareItemMetadata::*;

    part def UpdateNoticeViewModel {
        doc /* Release notice under the main window's app bar and the About window's Check for updates: once started it waits a short start-up delay, then - only when a check is due - asks the release look-up on the thread pool and applies the result on the UI thread, recording the time of every completed check and showing "AgentControl X.Y.Z is available" for a release the policy announces (a failure is only logged); its choices change the settings through the owner's commit callback - View release opens the release page in the user's browser, Remind me in 1 day, 1 week or 1 month, Skip this version, Don't check for updates - and the About window's check asks whatever the stored choices say and reports up to date, a newer version with View release, or could not check and why. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/UpdateNoticeViewModel.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/UpdateNoticeViewModelTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/update-notice-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/update-notice-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/update-notice-view-model.yaml");
        }
    }

    // Which builds check, when a check is due, whether a release is announced and when a reminder ends
    dependency UpdateNoticeViewModel to UpdatePolicy;

    // The look-up it is given returns the client's results (ReleaseLookupResult, LatestRelease)
    dependency UpdateNoticeViewModel to GitHubReleaseClient;

    // Holds the running version releases are compared with (from UpdatePolicy.GetCheckableVersion)
    dependency UpdateNoticeViewModel to PackageVersion;

    // Logs what the checks did through the Microsoft.Extensions.Logging contract
    dependency UpdateNoticeViewModel to OtsDependencies::LoggingAbstractions;
}
