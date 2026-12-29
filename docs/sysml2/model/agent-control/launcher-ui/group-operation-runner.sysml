package AgentControl_GroupOperationRunner {
    private import AgentControl_RepoCardViewModel::*;
    private import AgentControl_GlobalProgressViewModel::*;
    private import AgentControl_PackageSourceReadRound::*;
    private import AgentControl_PackageVersionCache::*;
    private import AgentControl_SecretRedactingLogger::*;
    private import SoftwareItemMetadata::*;

    part def GroupOperationRunner {
        doc /* Runs the operations that act on many repo cards at once - the clean of the selected cards (its dry-run plan and the clean of a confirmed plan) and a group's Pull all, Refresh and Switch branch: every card's part started at once (the shared refresh queue limits the git processes), one card's failure isolated as that card's failed result, the progress ("Pulling n repositories... (k of n)") with a Cancel button named after the operation in the global progress strip, the cancellation every card is given (the strip's Cancel, the caller's token and stopping when the window closes), for Refresh and Switch branch the cached package listings dropped once and one shared source-read round over a failure memo its owner registers, and the outcomes counted into the summaries (PullAllSummary, RefreshAllSummary, SwitchBranchAllSummary) whose text lists at most ten problems. Which cards an operation acts on and how its summary is shown is its caller's. The summary, problem, clean-plan and progress-wording types are in the same file. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/GroupOperationRunner.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/GroupOperationRunnerTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/group-operation-runner.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/group-operation-runner.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/group-operation-runner.yaml");
        }
    }

    // Runs each card's part of an operation (dry run, clean, pull, refresh, switch) and reads its name for the summary
    dependency GroupOperationRunner to RepoCardViewModel;

    // Shows each operation's progress and Cancel button in the strip
    dependency GroupOperationRunner to GlobalProgressViewModel;

    // Gives the cards of a Refresh or Switch branch one shared source-read round
    dependency GroupOperationRunner to PackageSourceReadRound;

    // Drops the cached package listings once before a Refresh or Switch branch, and takes the round's SourceFailureMemo from its owner
    dependency GroupOperationRunner to PackageVersionCache;

    // Removes any secret from the reason of a card whose part threw (SecretRedactor.SafeMessage)
    dependency GroupOperationRunner to SecretRedactingLogger;
}
