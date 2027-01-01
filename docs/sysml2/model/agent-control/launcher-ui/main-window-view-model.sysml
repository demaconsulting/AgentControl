package AgentControl_MainWindowViewModel {
    private import AgentControl_GitClient::*;
    private import AgentControl_GlobalProgressViewModel::*;
    private import AgentControl_SettingsWriter::*;
    private import AgentControl_RepoRefreshQueue::*;
    private import AgentControl_RepoGroupHierarchy::*;
    private import AgentControl_GroupSwitchBranchViewModel::*;
    private import AgentControl_GroupOperationRunner::*;
    private import AgentControl_UpdateNoticeViewModel::*;
    private import AgentControl_LaunchProfileResolver::*;
    private import AgentControl_LaunchProfileRules::*;
    private import AgentControl_RepoCardViewModel::*;
    private import AgentControl_RepoGroupHeaderViewModel::*;
    private import AgentControl_RepoGroupName::*;
    private import AgentControl_RepoPinStore::*;
    private import AgentControl_SettingsStore::*;
    private import AgentControl_PackageVersionCache::*;
    private import AgentControl_PackageSourceRegistry::*;
    private import AgentControl_SecretRedactingLogger::*;
    private import AgentControl_BlockingCallGuard::*;
    private import SoftwareItemMetadata::*;

    part def MainWindowViewModel {
        doc /* Main-window view-model: user-ordered repo collection (stable order; move to top/up/down/bottom and drag and drop within and between sections and onto section headers; the order is saved in the user's settings), the selection of several cards in the order the list shows them (dropped, moved to a group from the menu, and removed together, each in one change), filter (which turns reordering off), user-specific repo groups (collapsible sections, nested groups listed as a tree - each group's subgroups before its own repos - and created, moved, dropped or moved from the menu into and out of each other or into a new group created in their place, the selection of several group headers (Ctrl+click, Shift+click, never together with selected cards) whose header menu moves and whose drag carries all the selected groups together in one change, sorted by name, renamed and deleted (keeping what is in them, or together with their repos and groups), a color per group shown on its header and on the tiles of its uncolored repos, and the user's own order of the groups changed from the header menu or by dragging a header), add (one or several folders, from the picker or dropped from the file manager, only Git repository roots, checked in the background off the UI thread and saved once per batch - all or nothing, a confirmed save in the background - queued after an add that is running, cancelable before it saves, with a Retry/Discard question asked again each time the save fails, and one combined summary)/remove, every other change of the list applied at once and saved in the background (a failed save reported once per failure streak, the change kept and saved later, and what is not saved yet written when the window closes), settings (saved in the background without the window waiting, then the cards are refreshed in the background, with progress), a lazy start-up (the cards are built from the settings alone and their repo state is read in the background, the cards shown first, with progress), the progress of that bulk work in the global progress strip, background upgrade checks that start once a card's state was read and share one limit of four source reads (a card such a check skips because it is busy is checked once its action ends, when the card asks for the check it is owed), the periodic (every five minutes) background re-check of every card's upgrade availability, cloning a repository (the group choices of the clone dialog; a clone made off the UI thread under progress with Cancel in the strip, one at a time (the Clone button is unavailable meanwhile), whose folder is then added through the add path, with git's reason shown when it fails), and the provider that the settings window's connection test uses (NuGet, or an interactive Git provider for a Git source). Words the confirmation of a clean of the selected cards (irreversible, so the question says what goes; the dry-run plan and the clean are the GroupOperationRunner's). Resolves the cards of a group and its subgroups (or of all selected groups) for a group's Pull all (fast-forward only), Refresh (like each card's own Refresh, each package source read once and a source's sign-in asked at most once) and Switch branch, has the GroupOperationRunner run them with progress and Cancel in the global strip - lending it the source-read scope that keeps the periodic re-check from starting and lets a Settings save clear the run's failures - and shows the summary it returns (Pull all always, Refresh and Switch branch only when a repo was skipped, failed or canceled). Creates the group branch dialog's view model over every repo of a group and its subgroups (or of all selected groups). Owns the release notice (UpdateNoticeViewModel) over the live settings, starts its background check once the window shows its data, keeps the time of the last release check across a Settings save and applies the saved release choices to the notice. Gives each section header the status summary of exactly the repos its count counts (upgrades available, committed agent files, problems - a missing folder, a package source problem, a failed last action or Git not answering), collapsed or not, recomputed when the list changes and, for changes of a repo's state, coalesced into one recompute posted to the UI thread. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.AgentControl/LauncherUI/MainWindowViewModel.cs", "src/DemaConsulting.AgentControl/LauncherUI/RangeObservableCollection.cs");
            testFiles = ("test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoGroupingTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoGroupTreeTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoGroupSortTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoGroupDeleteTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoMultiSelectTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoOrderingTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelRecheckTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelGroupStatusSummaryTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelPersistenceTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelCloneTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelCleanTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelPullAllTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelSwitchBranchAllTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RepoGroupSelectionTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelSkippedUpgradeCheckTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelLaunchProfileTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowViewModelAddExtensions.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/MainWindowResponsivenessTests.cs", "test/DemaConsulting.AgentControl.Tests/LauncherUI/RangeObservableCollectionTests.cs");
            designFiles = ("docs/design/agent-control/launcher-ui/main-window-view-model.md");
            verificationFiles = ("docs/verification/agent-control/launcher-ui/main-window-view-model.md");
            requirementFiles = ("docs/reqstream/agent-control/launcher-ui/main-window-view-model.yaml");
        }
    }

    // The add flows accept only Git repository roots, which GitClient decides
    dependency MainWindowViewModel to GitClient;

    // Adds, the cards' start-up reads and the card refresh after a settings save report their progress (and an add its Cancel) through the strip
    dependency MainWindowViewModel to GlobalProgressViewModel;

    // Every settings save goes through its background settings writer: the changes made in the window are scheduled, an add and the Settings window's values are confirmed saves, and the close's own write follows every confirmed write still running
    dependency MainWindowViewModel to SettingsWriter;

    // Owns the one repo refresh queue: the cards' start-up reads and an add's folder checks go through it, it is handed to every card, and its progress wave is shown in the strip
    dependency MainWindowViewModel to RepoRefreshQueue;

    // The group tree the list shows, the moves that keep it a tree and the order within a level are the group hierarchy's rules
    dependency MainWindowViewModel to RepoGroupHierarchy;

    // Builds the group branch dialog's view model over the cards of a group, for the window to show
    dependency MainWindowViewModel to GroupSwitchBranchViewModel;

    // Has the group operations (Clean of the selected cards, Pull all, Refresh, Switch branch) run on the cards it resolves, reads the runner's CleanPlan to word the clean confirmation, presents the summaries, and stops the runner when it is disposed
    dependency MainWindowViewModel to GroupOperationRunner;

    // Owns the release notice: creates it over the live settings and its background settings save, starts its check, applies a Settings save to it and stops it when disposed
    dependency MainWindowViewModel to UpdateNoticeViewModel;

    // Lists a group's Default launch profile choices and checks a chosen group default against the profiles that exist
    dependency MainWindowViewModel to LaunchProfileResolver;
    dependency MainWindowViewModel to LaunchProfileRules;
    dependency MainWindowViewModel to RepoCardViewModel;

    // Owns one header view-model per section of the repo list and keeps it up to date
    dependency MainWindowViewModel to RepoGroupHeaderViewModel;
    dependency MainWindowViewModel to RepoGroupName;
    dependency MainWindowViewModel to RepoPinStore;
    dependency MainWindowViewModel to SettingsStore;
    dependency MainWindowViewModel to PackageVersionCache;
    dependency MainWindowViewModel to PackageSourceRegistry;
    dependency MainWindowViewModel to SecretRedactingLogger;
    dependency MainWindowViewModel to BlockingCallGuard;

    // SecretRedactor (in the SecretRedactingLogger unit's files), PackageCredentialContext (the PackageCredentials subsystem's session credentials) and CardColorPalette (a LauncherUI supporting type) are used through the units above and have no part of their own

    // Logs through the Microsoft.Extensions.Logging contract
    dependency MainWindowViewModel to OtsDependencies::LoggingAbstractions;
}
