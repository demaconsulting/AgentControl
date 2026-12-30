package AgentControl_GroupSwitchBranchViewModel {
    private import AgentControl_GroupBranchCoverage::*;
    private import AgentControl_GitClient::*;
    private import SoftwareItemMetadata::*;

    part def GroupSwitchBranchViewModel {
        doc /* View-model of a repo group's "Switch branch" dialog opened from the group header's menu: reads every repository of the group and its subgroups live through functions supplied by the repositories' cards (all at once, bounded by the shared queue, with the count read so far), optionally after fetching every remote (Fetch first, off by default, which reads again), lists the branch names with their coverage and how many repositories are on each, the ones in every repository first and a tooltip naming the repositories a partial branch lacks, names the repositories with uncommitted changes (skipped by the switch unless already on the chosen branch) and those that could not be read or fetched, lets the user filter the list and choose a branch that would switch a repository by button, Enter or double-click, asks before a branch only some repositories have, and completes exactly once with the branch name or with none; its rows (GroupBranchItemViewModel) and its repositories (GroupBranchRepo) are in the same file, and the GroupSwitchBranchWindow view is a supporting type of the LauncherUI subsystem. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/GroupSwitchBranchViewModel.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/GroupSwitchBranchViewModelTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/group-switch-branch-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/group-switch-branch-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/group-switch-branch-view-model.yaml");
        }
    }

    // Aggregates the repositories' branches and decides what a switch to the chosen branch would do by the group switch rules
    dependency GroupSwitchBranchViewModel to GroupBranchCoverage;

    // Holds the repositories' read results, whose branch lists are GitClient's GitBranchList and GitRemoteBranch
    dependency GroupSwitchBranchViewModel to GitClient;
}
