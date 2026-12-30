package AgentControl_RepoCardViewModel {
    private import AgentControl_RepoRefreshQueue::*;
    private import AgentControl_GroupBranchCoverage::*;
    private import AgentControl_PackageSourceReadRound::*;
    private import AgentControl_LaunchProfileResolver::*;
    private import AgentControl_LaunchProfileRules::*;
    private import AgentControl_AgentToolCatalog::*;
    private import AgentControl_RepoGroupName::*;
    private import AgentControl_RepoImageLocator::*;
    private import AgentControl_RepoPinStore::*;
    private import AgentControl_PackageContentIdentity::*;
    private import AgentControl_PackageSourceRegistry::*;
    private import AgentControl_PackageVersionCache::*;
    private import AgentControl_PackageContentExtractor::*;
    private import AgentControl_PackageZipExtractor::*;
    private import AgentControl_GitIgnoreEnsurer::*;
    private import AgentControl_PathHelpers::*;
    private import AgentControl_GitClient::*;
    private import AgentControl_CommittedAgentFilesCache::*;
    private import AgentControl_BlockingCallGuard::*;
    private import AgentControl_ShellDetector::*;
    private import AgentControl_AgentToolLauncher::*;
    private import AgentControl_AgentToolProcessStarter::*;
    private import SoftwareItemMetadata::*;

    part def RepoCardViewModel {
        doc /* Per-repo card view-model: pin/git status (the cheap refresh of pin, branch and committed agent folders and the working-tree check run in the background through the shared queue, reading the disk and git off the UI thread and applying only the newest answer; until its state was first read the card shows a Refreshing status and its git-derived facts as not known yet, a card not yet checked shows its Git status as not checked rather than dirty, Refresh and the refresh after a pull are queued ahead of background reads, and Launch, Pull, Upgrade and Select Package wait for the card's pending read and act on what it found), badges, launch (the agent tool is started through an injected process starter and shell detector, with the shell kept open or not according to the keep-shell-open setting in force at the launch)/pull/upgrade/select-package/change-package/favorite/remove actions, the check of the agent files before a launch (a repo with no agent files gets the pinned package silently, files that match the pin's recorded identity launch with no package access, files that differ raise a keep-or-update question that defaults to keeping them, and agent files that were needed but cannot be installed raise a launch-anyway-or-cancel question that defaults to cancel), the signature shield for the source that supplies the package when it requires signed packages, the refuse/confirm/adopt policy for a package version republished with different files (the confirmation is reached through Change package), the portable pin (the pin names no source: the user's own configured sources are asked which offer the pinned package and version, the first whose files have the recorded identity supplies it - whatever its alias or kind - and is named on the package chip, a newer version is still offered when none does, and a pin without a recorded identity is never refused), the Git source presentation (icon and tag, the git-too-old problem, a Refresh that re-reads every source so new versions and tags appear), the setup of Git package sources (user-started work may prompt, background work never), and the confirmation and conversion that takes committed agent folders out of git before a package is applied, and the user-specific group and card color (the tile takes the card's own color, else its group's color, else the automatic color); the disk, hashing and process work of its actions (pin reads and writes, package identities, the .gitignore and release notes of an apply, the AGENTS.md check and answer, the shell detection and process start of a launch) runs off the UI thread through an injected background-work runner, and the "Remove from list" and "Move to group" items that say how many selected repos they act on when the card is one of several selected cards, and the switch of the repo to another branch (a request for the branch dialog, then the switch on a worker thread without ever forcing it, after which the card is refreshed in full so the branch and the pin of the new branch show, and a refusal by git shown in git's words with nothing changed). Shows what the card is doing and what went wrong as badge state (a busy badge with the text of what runs, an error badge whose detail is the whole redacted message, a skipped badge with the reason; the card draws no status text and its height never changes); its Clean command (menu text counts the selection) with a dry run and a clean as operations of the card through the shared queue, and its fast-forward-only pull for a group's Pull all, a skipped repo not being an error, and its refresh as part of a group's Refresh, sharing with the group's other cards one reading of each package source and a sign-in failure per source. For a group's Switch branch it reads its repo's branches and working tree live through the shared queue (optionally after a fetch) for the group branch dialog, and switches its repo as its part of the group's switch, deciding on a live read with the GroupBranchCoverage rules, skipping a repo with uncommitted changes, without the branch or with it on several remotes, never forcing, and refreshing after a switch in the group's round. When a background upgrade check skips the card because it is busy, the card owes a check: once the operation ends, however it ended, it asks its owner for that check unless it shows the result of a check started after the skip. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/RepoCardViewModel.cs", "src/DemaConsulting.AgentControl/LauncherUI/RepoCardStatus.cs", "src/DemaConsulting.AgentControl/LauncherUI/CardColorPalette.cs", "src/DemaConsulting.AgentControl/LauncherUI/CommittedFilesConversionRequest.cs", "src/DemaConsulting.AgentControl/LauncherUI/AgentFilesChoiceRequest.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardViewModelTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardServerSourceTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardSignatureTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardImageTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardColorTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardContentIdentityTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardGitSourceTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardGitAwarenessTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardPortablePinTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardCommittedFilesTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardLaunchVerificationTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardSwitchBranchTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardBadgeTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardCleanTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardPullFastForwardTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardOwedUpgradeCheckTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardLaunchProfileTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoCardBackgroundWorkTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/repo-card-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/repo-card-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/repo-card-view-model.yaml");
        }
    }

    // Every lazy read of the card's state (cheap facts, working tree) goes through the shared queue, two at a time across all cards; an action promotes the card's pending reads and awaits them
    dependency RepoCardViewModel to RepoRefreshQueue;

    // Its part of a group's Switch branch decides what to do with its repo by the group switch rules
    dependency RepoCardViewModel to GroupBranchCoverage;

    // Its part of a group's Refresh or Switch branch takes its upgrade check's turn in the round the group operation gives it
    dependency RepoCardViewModel to PackageSourceReadRound;

    // Launches with the launch profile resolved for the repo (or one chosen once), names it in the Launch tooltip and lists the Launch drop-down and Default launch profile choices
    dependency RepoCardViewModel to LaunchProfileResolver;

    // Checks a chosen default against the profiles that exist
    dependency RepoCardViewModel to LaunchProfileRules;

    // Gets the command and the Launch button's short name of the tool the profile runs
    dependency RepoCardViewModel to AgentToolCatalog;

    // Cleans up, validates and compares the names of the groups a repo is moved into
    dependency RepoCardViewModel to RepoGroupName;

    // Finds and decodes the repo's picture (through the shared limiter of loads) and reads and writes the pin of the repo
    dependency RepoCardViewModel to RepoImageLocator;
    dependency RepoCardViewModel to RepoPinStore;

    // Compares the identity of the files a source delivered, or of the files installed, with the pin's recorded identity
    dependency RepoCardViewModel to PackageContentIdentity;

    // Discovers, acquires and checks packages across the configured sources, built by the factory in the same unit and kept in the version cache
    dependency RepoCardViewModel to PackageSourceRegistry;
    dependency RepoCardViewModel to PackageVersionCache;

    // Applies a package to the repo, ensures the .gitignore covers the managed folders and combines paths safely
    dependency RepoCardViewModel to PackageContentExtractor;
    dependency RepoCardViewModel to PackageZipExtractor;
    dependency RepoCardViewModel to GitIgnoreEnsurer;
    dependency RepoCardViewModel to PathHelpers;

    // Reads the git state of the repo off the UI thread and converts committed agent folders out of git
    dependency RepoCardViewModel to GitClient;
    dependency RepoCardViewModel to CommittedAgentFilesCache;

    // Detects the shell and starts the agent tool of a launch
    dependency RepoCardViewModel to ShellDetector;
    dependency RepoCardViewModel to AgentToolLauncher;
    dependency RepoCardViewModel to AgentToolProcessStarter;

    // Asked indirectly through the units above so a test refuses their blocking work on the UI thread
    dependency RepoCardViewModel to BlockingCallGuard;

    // Holds the decoded repo picture as an Avalonia bitmap
    dependency RepoCardViewModel to OtsDependencies::Avalonia;

    // Chooses the Material icon kind of the package source chip and logs its actions through the logging contract
    dependency RepoCardViewModel to OtsDependencies::MaterialIcons;
    dependency RepoCardViewModel to OtsDependencies::LoggingAbstractions;
}
