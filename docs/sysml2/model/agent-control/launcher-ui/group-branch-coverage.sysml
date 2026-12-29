package AgentControl_GroupBranchCoverage {
    private import AgentControl_GitClient::*;
    private import SoftwareItemMetadata::*;

    part def GroupBranchCoverage {
        doc /* The pure rules of a repo group's Switch branch (no git, no I/O, no user interface): merges the branches of the group's repositories into one row per branch name - a local branch and its remote-tracking twin are one name - with how many repositories that were read have it ("in all 12", "in 7 of 12"), how many are on it and which lack it, the branches in every repository first; decides for one repository what the switch does (already on it: nothing; uncommitted changes: skip; a local branch: switch; one remote: switch with tracking; several remotes: skip as ambiguous; otherwise skip as missing - never creating from scratch, forcing, merging or stashing); and works out the preview of a switch to one branch with its confirmation question when a repository lacks the branch. Its records RepoBranchSnapshot, GroupRepoBranches, GroupBranchRow, GroupSwitchPlan and GroupSwitchPreview are in the same file. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/GroupBranchCoverage.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/GroupBranchCoverageTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/group-branch-coverage.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/group-branch-coverage.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/group-branch-coverage.yaml");
        }
    }

    // Works on the branch lists GitClient reports (GitBranchList, GitRemoteBranch)
    dependency GroupBranchCoverage to GitClient;
}
