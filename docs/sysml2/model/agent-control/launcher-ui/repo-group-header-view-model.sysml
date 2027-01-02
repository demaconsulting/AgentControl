package AgentControl_RepoGroupHeaderViewModel {
    private import SoftwareItemMetadata::*;

    part def RepoGroupHeaderViewModel {
        doc /* Collapsible header row that starts a section of the main window's repo list (Favorites, a user group or Ungrouped): describes the section and its count and state, says where a group is in the group tree (depth, parent, indent), shows the group's color (never for Favorites or Ungrouped), offers Move up/Move down and Sort by name as its owner allows, and reports toggle, add, new-subgroup, move, sort, rename, delete and delete-with-contents requests; RepoGroupKind identifies the kind of section. Requests a pull of all the repos of the group when the user chooses Pull all, and says in its menu text how many selected groups it pulls; likewise requests a refresh of all the repos of the group when the user chooses Refresh, and says how many selected groups it refreshes. Likewise requests the group branch dialog when the user chooses Switch branch, and says how many selected groups it switches. Shows a status summary of the repos it counts - how many have an upgrade available, committed agent files or a problem - whose sentences (singular for one repo) are the chips' tooltips and are added to its accessible name, updated in place announcing only what changed (RepoGroupStatusSummary carries the three numbers). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/RepoGroupHeaderViewModel.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoGroupHeaderViewModelTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/repo-group-header-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/repo-group-header-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/repo-group-header-view-model.yaml");
        }
    }
}
