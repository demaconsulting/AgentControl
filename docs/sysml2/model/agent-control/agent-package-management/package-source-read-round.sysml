package AgentControl_PackageSourceReadRound {
    private import AgentControl_PackageVersionCache::*;
    private import SoftwareItemMetadata::*;

    part def PackageSourceReadRound {
        doc /* What the reads of one operation over many repos (a group's Refresh or Switch branch) share so that each package source is read once for the whole operation: the reads take turns, one at a time, so the first read of a package fills the version cache and the others are answered from it; the operation's failure memo is replayed to the reads that follow; and a sign-in canceled or rejected on a source is given to the reads of every other package of that source, so the user is asked at most once per source, until the memo is cleared. Knows nothing of repo cards or windows. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/AgentPackageManagement/PackageSourceReadRound.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/AgentPackageManagement/PackageSourceReadRoundTests.cs");
            designFiles = ("docs/design/agent-control/agent-package-management/package-source-read-round.md");
            verificationFiles = ("docs/verification/agent-control/agent-package-management/package-source-read-round.md");
            requirementFiles = ("docs/reqstream/agent-control/agent-package-management/package-source-read-round.yaml");
        }
    }

    // Records in and reads from the round's SourceFailureMemo, the per-round failure memo of the version cache
    dependency PackageSourceReadRound to PackageVersionCache;
}
