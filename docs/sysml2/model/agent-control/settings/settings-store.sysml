package AgentControl_SettingsStore {
    private import AgentControl_BlockingCallGuard::*;
    private import AgentControl_RepoGroupHierarchy::*;
    private import SoftwareItemMetadata::*;

    part def SettingsStore {
        doc /* Loads/saves application-wide settings, including the user's own repo order (with its one-time arrangement of an older file), repo groups, card colors, collapsed sections, group colors, group order and the hierarchy of nested groups (repaired on load: unknown colors and entries of groups that no repo is in and that are not part of the hierarchy are dropped; a damaged hierarchy is repaired) and the release-check choices (the switch, the time of the last check, the skipped version and the end of a reminder pause; a damaged value reads as checking on, no time, nothing skipped); resolves the default configuration directory. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/Settings/SettingsStore.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/Settings/SettingsStoreTests.cs", "test/DemaConsulting.AgentControl.Tests/Settings/SettingsStoreOrganizingTests.cs", "test/DemaConsulting.AgentControl.Tests/Settings/SettingsStoreGroupHierarchyTests.cs", "test/DemaConsulting.AgentControl.Tests/Settings/SettingsStoreRepoOrderTests.cs", "test/DemaConsulting.AgentControl.Tests/Settings/SettingsStoreLockTests.cs");
            designFiles = ("docs/design/agent-control/settings/settings-store.md");
            verificationFiles = ("docs/verification/agent-control/settings/settings-store.md");
            requirementFiles = ("docs/reqstream/agent-control/settings/settings-store.yaml");
        }
    }

    // Asks the blocking-call guard before every save, so the tests catch a settings save made on the UI thread
    dependency SettingsStore to BlockingCallGuard;

    // Repairs the stored group tree on load (through AppSettings), so the window never sees a damaged hierarchy
    dependency SettingsStore to RepoGroupHierarchy;

    // Logs through the Microsoft.Extensions.Logging contract
    dependency SettingsStore to OtsDependencies::LoggingAbstractions;
}
