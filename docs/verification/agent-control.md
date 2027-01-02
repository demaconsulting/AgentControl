# AgentControl

## Verification Approach

System-level verification uses end-to-end integration tests defined in the
`DemaConsulting.AgentControl.UiTests` project. Each test launches the real, published
AgentControl executable and drives it through Windows UI Automation using FlaUI, exactly as a
developer would: it locates controls by their `AutomationId`, invokes commands (button clicks,
menu items, text entry), and asserts on observable window/control state and on the arguments
passed to stub git/agent-tool executables. Tests treat the application as a black box; no
internal implementation details are assumed. `StartupOptions`' configuration-directory and
git/agent-tool command overrides isolate each test from a real `%APPDATA%\AgentControl\`
folder and from any real git installation or agentic CLI tool, per architecture.md's
testability strategy (`AgentControl-System-TestIsolation`).

One system-level requirement has no dedicated FlaUI end-to-end scenario and is verified one
level down instead, with the limitation disclosed rather than a fabricated end-to-end claim:

- `AgentControl-System-DiagnosticLogging` — no test directly inspects the diagnostic log
  file's contents; the only test-suite touch point is indirect, via `TestLoggingFixture.cs`
  (see the `Logging` subsystem verification design for the full disclosure).

`AgentControl-System-ResponsiveOperations` states only what UI automation can observe: a background upgrade
check never opens a sign-in dialog. That the window stays responsive, shows progress and can cancel is verified one
level down, with deliberately slow and failing package sources, because a frozen UI thread is not observable through
UI automation without an artificially slow share; those behaviors are specified by the `LauncherUI` requirements and
are not claimed as system-level behavior.

Eight groups of system requirements state only what the end-to-end tests can observe; the rest of what the
corresponding `LauncherUI` and `Settings` requirements say is verified one level down, and is not claimed here:

- Modal dialogs and keyboard (`AgentControl-System-DialogModal`, `AgentControl-System-DialogKeyboard`): the real
  mouse and keyboard are used (`ModalDialogTests.cs`), because a UI Automation call can act on a window that a real
  user could not. The requirements name the dialogs that are exercised - Settings and About for modality, and the
  Select Package dialog besides them for the keyboard - and the other dialogs are verified in the headless window
  tests of the `LauncherUI` subsystem. The keyboard focus ring is invisible to UI Automation, so it is not asserted
  end to end at all: it is verified (as the focus-visible state of the focused control) by the headless dialog tests
  and by the `DialogBehavior` unit tests.
- Legibility (`AgentControl-System-WindowsLegible`): every window of the application is opened in both themes
  (`WindowAppearanceTests.cs`) and, from the pixels of a screenshot, the backdrop of the window must have the
  brightness of the theme and one text of the window must contrast with it by at least 4.5:1. The contrast of every
  state of every control is not measured, and the focus ring is not asserted; the contrast of the theme's text and
  graphic colors is verified in the `LauncherUI` subsystem tests.
- Groups, card colors and favorites (`AgentControl-System-RepoGroups` and the requirements next to it,
  `AgentControl-System-CardColor` and its two companions, `AgentControl-System-GroupColor`,
  `AgentControl-System-GroupReorder`, `AgentControl-System-NestedGroups`, `AgentControl-System-GroupSortByName`,
  `AgentControl-System-GroupDelete`, `AgentControl-System-RepoMultiSelect`,
  `AgentControl-System-RepoMultiSelectActions` and `AgentControl-System-GroupMultiSelect`): the scenarios below name
  what is exercised. Removing a group from its
  header (both ways) is exercised end to end; renaming a group from its header and the keeping of the keyboard focus
  on the star are not, and are verified in the headless window tests of the `LauncherUI` subsystem. For a group color
  the header accent, the stored color and the accent after a restart are shown end to end; that the tiles of the
  group's repos follow it is verified in the headless window tests, because a tile's automatic color may happen to
  equal the chosen one. That a selected card is marked in a way that does not depend on color alone
  (`AgentControl-LauncherUI-RepoMultiSelectHighlight`, a child of `AgentControl-System-RepoMultiSelect`) is verified
  only in the `LauncherUI` subsystem tests; the same holds for a selected group header
  (`AgentControl-LauncherUI-GroupMultiSelectHighlight`, a child of `AgentControl-System-GroupMultiSelect`).
- About (`AgentControl-System-About`): the banner's name and tagline are shown end to end; the logo is hidden from UI
  Automation as decorative and is verified in the headless window tests of the `LauncherUI` subsystem.
- A change that cannot be saved (`AgentControl-System-ListChangesKept`): a failing save cannot be provoked through
  the published application, so only the keeping of the changes is shown end to end; the refusal and the message are
  verified in the `LauncherUI` subsystem and unit tests.
- Adding repos (`AgentControl-System-AddSeveralRepos`, `AgentControl-System-AddGitReposOnly`): the folders are chosen
  in the operating system's own folder picker (`AddRepoTests.cs`), driven through UI Automation. The picker's address
  bar is reached with Alt+D, and the path is typed with the real keyboard. Several folders are selected in its list,
  and a single folder is typed into its folder box. A drop from the file manager has its drag source in another
  process, so it can't be driven dependably and is verified in the headless window tests of the `LauncherUI`
  subsystem. That a linked worktree (whose `.git` is a file) counts as a repository root is verified with the real git
  in the `GitIntegration` subsystem tests.
- Responsive repo-list work (`AgentControl-System-ResponsiveRepoListWork`): end to end, several repositories chosen in
  the folder picker are added and the progress strip is gone afterwards (`AddRepoTests.cs`), and closing the real
  application right after a change - a section collapsed, without waiting for the settings file to show it - ends the
  process only after the close has written the change, so a restart against the same settings shows the section still
  collapsed (`MainWindow_CloseRightAfterCollapsingASection_WritesTheChangeBeforeTheProcessEnds` in
  `RepoGroupsAndColorsTests.cs`, driven through the window's own close). That the window stays usable while the
  folders are checked, the strip's text and Cancel, the queue, the Retry/Discard question, the held close with a slow
  settings write, the operating-system shutdown, the
  background refresh after Settings are saved and the background working-tree check need the background reads held at
  a gate and a save that fails on demand, which the published application cannot be made to do; they are verified in
  the headless window tests and unit tests of the `LauncherUI` subsystem, and concurrent git queries in the
  `GitIntegration` subsystem tests.
- Launch profile migration (`AgentControl-System-LaunchProfileMigration`): end to end, settings in the released
  version's format holding a custom command launch that command, and Settings offers the migrated "Custom command"
  profile as the chosen default (`LaunchProfileTests.cs`). That the migration happens only once, that the stored agent
  tool values are never written again, and the migration of the other tools and of damaged values need the settings
  file loaded, saved and inspected again, and are verified in the `Settings` subsystem and `SettingsStore` unit tests.

`AgentControl-System-AgentsMdOfferBeforeReleaseNotes` is verified end to end by
`MainWindow_UpgradeWithAgentsMdOfferInRealUi_ShowsQuestionFirstThenReleaseNotes` in `AgentsMdTemplateOfferTests.cs`; the
headless window test of the `LauncherUI` subsystem has the same name, so the trace matrix cannot tell the two apart
by name - the `windows@` link of the system requirement is satisfied by either run on Windows, and the end-to-end
test is the one this scenario describes.

The credential system requirements (`AgentControl-System-CredentialSafety`,
`AgentControl-System-CredentialSessionScope`, `AgentControl-System-SavedSignInLifecycle` and
`AgentControl-System-CredentialOriginScope`) are verified end to end in `NuGetServerSourceTests.cs` and
`RememberedSignInTests.cs`. `NuGetServerSourceTests.cs` runs
the published application against an in-process mock NuGet V3 server (the same `MockNuGetFeed` the unit tests
use, linked into the UI test project; plain HTTP, so the source ticks "Allow insecure HTTP", and each launch of the
application gets a private `NUGET_HTTP_CACHE_PATH` so a reused port is never answered from an earlier run's
cache). It drives the
Add NuGet-Package Server dialog, the sign-in dialog and Select Package with the real NuGet client, then
searches every file the application wrote - the settings, the repo's pin and the configuration directory's
log and text files - and every file in the target repo for the password the test typed.

`RememberedSignInTests.cs` covers the opt-in to remember a sign-in, with the arg-logger stub standing in for git and
emulating the user's credential helper:
when the environment variable `ARGLOGGER_CREDENTIAL_STORE` names a file, the stub answers the helper question and the
`git credential fill|approve|reject` invocations from that file, which lives outside every folder the application
writes to, so a test can show that the sign-in is kept only by "the helper" and can never touch the developer's real
credential store. It also starts two mock servers on different origins to show that a credential typed for one is
never sent to the other. The details that are not observable end to end are verified at the subsystem and unit
levels: through the credential logic with a fake credential store (a later session finds the saved sign-in without
asking, a wrong password is never saved), through the real `git credential` protocol
against a throw-away helper in a temporary folder, and through a stub git that records exactly what is sent, in what
environment and within what time limit.

The Git source scenarios (`GitSourceTests.cs`, `GitSourceSafetyTests.cs` and `GitSignInTests.cs`,
with `GitFixtureRepository.cs`
and `GitHttpsServer.cs`) are the exception to the stub git: each builds a real local bare Git repository in a temporary
folder, runs the application with the real `git` (isolated from the developer's global and system configuration and
credential helpers, so no credential store is touched) and is skipped when git is not installed - or failed instead
when the environment variable `CI` is set, so that a pipeline can never pass with this evidence silently missing. No
network is used beyond loopback. The sign-in scenarios use a private Git server of the test on a loopback port (TLS
with a throw-away certificate, 401 without credentials) and a test credential helper that behaves like Git Credential
Manager in an isolated git configuration; they show, with the real application and the real git, that background work
never prompts and that work the user started may. What is not exercised end to end is named in the scenarios: an SSH
address, and Git Credential Manager's own dialog - whether it can be shown from a hidden-console process - which is
left to a manual check on a machine with a private https repository.

The branch and clone scenarios (`BranchAndCloneTests.cs`) build on the same fixture: the switch and clone scenarios
run the application with the real `git` against a repository cloned from a real local bare repository (and, for the
password-in-address scenario, against the private Git server of the test), isolated and
skipped or failed exactly like the Git source scenarios; the clone-safety scenario for a refused address and the
cancel scenario need no real git, because they run with the arg-logger stub (the cancel scenario holds its commands
with the hold file). No network is used beyond loopback.
`AgentControl-System-PackageAuthenticity` is stated as far as one end-to-end scenario in `MultipleSourcesTests.cs`
can show it: the published application runs against a real NuGet folder feed that holds an unsigned newer package,
with the source configured to require signed packages, and the upgrade is refused with a message that says the
package is not validly signed and names the source, leaving the repo's files and pin unchanged. Producing a validly
signed package needs a real signing certificate, so acceptance of a valid signature, the publisher pin and the
independence from the user's own NuGet trust settings are not system-level claims; they are specified and verified at
the subsystem and unit levels, against a real signed package downloaded
from nuget.org (skipped only where nuget.org cannot be reached or the machine lacks the trust roots it needs), as
disclosed in the `AgentPackageManagement` verification design; the platform that cannot verify signatures is simulated
there.

## Test Environment

End-to-end tests in `DemaConsulting.AgentControl.UiTests` run only on Windows (tagged
`windows@` in the requirements trace matrix) against the real, published AgentControl
executable, since FlaUI drives Windows UI Automation and Avalonia's classic desktop lifetime
is only distributed as a Windows MSI for v1 (`AgentControl-Platform-Windows`). Each test uses
an isolated temporary configuration directory (via `--config-dir`) and stub git/agent-tool
executables (via `--git-path`/`--agent-tool-command`, built with
`DemaConsulting.AgentControl.ArgLoggerStub`) so no test depends on, or mutates, a real git
installation, a real agentic CLI tool, or a developer's actual `%APPDATA%\AgentControl\`
folder (the Git source tests use the real `git` against a local repository, as described above, which needs git on the
machine; the Git source tests are failed instead of skipped when the environment variable `CI` is set and git is
absent). Unit tests that back
the disclosed exceptions above run on .NET 10 on any
supported platform with no additional environment setup
(`AgentControl-Platform-Net10`). The server-source end-to-end test also needs loopback networking: it starts
the in-process mock feed (Kestrel, hosted by the ASP.NET Core shared framework that the test project references)
on a fresh port; the Git sign-in tests likewise start the private Git server (Kestrel with TLS on a fresh loopback
port, and the real `git upload-pack`). The add-repo tests use the Windows folder picker (the Common Item Dialog), so,
like the modal-dialog tests, they send real keyboard input. They need the desktop, and the picker may remember the
test's temporary folder as its last location for `AgentControl.exe`. No test contacts GitHub: every launch passes
`--update-check-url` with a closed port on the loopback address (the discard port), so the release check of a build with
a real version (the release pipeline's) fails at once and is only logged; the release-notice test instead starts
`MockReleaseServer` (Kestrel on a fresh loopback port, answering the latest-release resource with release 9.9.9) and
passes `--update-check-version 1.0.0`, because a development build never checks. That test waits up to 45 seconds for
the notice (the check starts ten seconds after start-up) and never clicks View release, so no browser is opened.

## Acceptance Criteria

- All end-to-end tests in `DemaConsulting.AgentControl.UiTests` pass with zero failures on
  Windows.
- All unit tests in `DemaConsulting.AgentControl.Tests` pass with zero failures.
- The main window becomes visible and locatable by its expected `AutomationId` on launch.
- Every user-facing action (add/remove repo, search/sort, launch, pull, select package,
  upgrade, settings, about) produces its documented observable outcome when driven through
  the real UI.
- No test depends on a real git installation, a real agentic CLI tool, or the developer's
  actual settings/log folders; the Git source end-to-end tests are the one exception for git (a throw-away local
  repository, skipped when git is absent and failed when it is absent in CI) and still never touch the developer's
  settings or credentials; their only network is loopback.
- A package from a Git repository is applied only as a package layout: a hostile user configuration (a hook and a filter
  program that plain git runs) runs nothing and the delivered bytes are those of the commit, a tag whose layout holds a
  link, a submodule or names that collide on a case-insensitive file system is refused with an explanation and writes
  nothing, an address that names a program to run or carries a credential is refused by the editor, and nothing of the
  repository besides its layout reaches the repo.
- A Git repository that needs a sign-in is never prompted for by a background check (the card shows "Sign-in needed",
  the user's helper was asked but could not prompt, the server saw no credential) and may be prompted for by work the
  user starts (Refresh on the card, Test connection in the editor).
- A NuGet server that needs a sign-in is never prompted for by the background check (the card shows a red
  "Sign-in needed" chip), and clicking that chip asks for the sign-in, after which the chip is gone and the newer
  version is offered.
- A package's content identity (a SHA-256 over its agent files, the same for every kind of source) is recorded in the
  pin for a zip, a NuGet-package and a Git source; a republished zip or NuGet package of the pinned version is not
  synced at launch.
- Several package sources can be configured and carried forward from the legacy setting, a NuGet
  folder source supplies packages applied like zip packages, a NuGet server source can be added with a
  typed sign-in and supplies packages the same way, and a repo pin names no source: it is resolved against the user's
  configured sources, the first of them (in Settings order) that offers the version and delivers files with the
  identical identity supplying it, which the card then shows without reporting a problem; a repo whose pinned version
  no configured source offers shows the problem.
- No credential typed during an end-to-end run is found in any file the application wrote; a sign-in the user chose
  to remember is found only in the user's own (emulated) credential helper, is used again without a dialog and is
  removed by "Forget saved sign-in".
- A repo can be favorited and unfavorited through the real UI (moving between sections), a missing repo can be
  re-checked from its menu, a pinned package that is up to date shows its check mark, and a click on the card's
  upgrade chip runs the upgrade with all four managed folders synced.
- While the Settings or About dialog is open, the main window behind it is disabled and neither a real mouse click
  nor real key presses reach it, Tab and Shift+Tab stay inside the dialog, and the main window is usable again when
  the dialog closes; the Select Package dialog starts with the keyboard focus inside, keeps Tab inside and is canceled
  by Escape.
- Every window is legible in both themes (the backdrop has the theme's brightness and the text contrasts by at
  least 4.5:1), a theme saved by an earlier session is in effect when the application starts, and choosing a theme
  in Settings re-themes the running application without a restart.
- A repo can be moved into a new group, into an existing group and out of its group through the real UI; the
  groups show as sections - favorites first, then the groups in the user's order (alphabetically until the user orders
  them), then the repos in no group, and no
  sections while no repo is in a group; a collapsed section is still collapsed after a restart; the filter finds a
  repo inside a collapsed group; groups and card colors are stored only in the user's settings (the repository stays
  untouched), and a chosen card color leaves the card's status unchanged.
- A group's color chosen from its header menu shows as an accent on its header, named for assistive technology, is
  stored by group name only in the user's settings, is still shown after a restart (as is a card color), and None
  takes it away; a group moved down from its header menu or
  dragged with the real mouse below another group's header is listed after it, without being collapsed, and the order
  is stored in the user's settings and is still there after a restart.
- Several folders chosen at once in the folder picker are added, with one message that says how many were added and
  names the folder that was not added and why. A folder that is not the top folder of a Git repository (a plain
  folder, a subfolder of a repository) is refused with a message. A listed folder without `.git` stays listed.
  Folders dropped from the file manager are verified one level down, as disclosed in the Verification Approach.
- Launching a repo leaves its card where it is; the card menu's Reorder items and a real mouse drag reorder the cards
  and a drag onto a group's header moves a card into the group; the order is stored only in the user's settings and is
  still there after a restart.
- The AGENTS.md question of an upgrade is shown before its release notes.
- A source that requires signed packages is refused an unsigned package end to end and the repo is left unchanged;
  a valid signature, the publisher pin and the platform fail-closed behavior are proven at the subsystem and unit
  levels.
- A group header's Refresh reads the package source again for the group's repos, so a version published after the
  launch-time check is offered on the card at once, and a refresh where every repo was refreshed shows no summary.
- A group header's Switch branch, for a branch two of three repos know, asks before skipping the third, switches the
  two (creating the local branch from the remote one), leaves the third on its branch with a skipped badge naming the
  reason, and shows a summary.
- A collapsed group whose repos include one with a newer package version and one whose folder is missing says so on its
  header in the real application: an upgrade chip and a problem chip named with their sentences, and the same sentences
  in the header's accessible name.
- A group header's status summary follows a repo's state while the window is open: a package version published after
  launch and found by the group's Refresh brings the upgrade chip and its sentence in the header's accessible name.

## Test Scenarios

**AgentControl_RecentRepos_MainWindowLaunch_DisplaysRepoCards**: The published application is
launched with a pre-seeded settings file containing recent repos; the main window becomes
visible and locatable by its expected `AutomationId`, confirming the recent-repos list (with
each card's name, path, pin, branch, and status badges) is displayed on startup; a card pinned
to a package with a newer version available shows the package chip (name, version and source)
and the upgrade chip. This scenario
is tested by `windows@MainWindow_Launch_WindowVisibleWithExpectedAutomationId` and
`windows@RepoCard_PinnedRepoWithNewerVersion_ShowsPackageAndUpgradeChips`, covering
`AgentControl-System-RecentRepos`.

**AgentControl_AddRemoveRepo_RemoveMenuItem_RequiresConfirmation**: The remove menu item is
clicked on a repo card, then the confirmation dialog is declined and later accepted in
separate runs; declining leaves the card in place, and confirming removes it, proving removal
is gated on user confirmation. This scenario is tested by
`windows@RemoveMenuItem_ClickThenConfirm_RemovesCard_DecliningLeavesItInPlace`, covering
`AgentControl-System-AddRemoveRepo`.

**AgentControl_AddSeveralRepos_FolderPickerAddsSeveralWithOneMessage**: In the published application the app bar's
Add opens the operating system's folder picker. In it, a folder holding two Git repositories and a plain folder is
opened, and all three are selected. The two repositories are added as cards, and one message says "Added 2 of 3
folders." and names the plain folder as not the top folder of a Git repository. Nothing is written into the plain
folder. This scenario is tested by
`windows@AddRepoButton_FolderPickerWithTwoReposAndAPlainFolder_AddsTheReposAndSummarizesTheRest`, covering
`AgentControl-System-AddSeveralRepos`. Folders dropped from the file manager, the other drop targets and the summary's
other lines are verified in the `LauncherUI` subsystem (see the Verification Approach).

**AgentControl_ResponsiveRepoListWork_SeveralReposAddedInTheBackground**: In the published application, started over
one listed repo, the app bar's Add opens the operating system's folder picker, a folder holding three Git
repositories is opened and all three are selected. All three are added as cards (alongside the listed repo) and
stored in the settings file; the progress strip's bar (`GlobalProgressBar`) is gone once they are listed (the strip is
shown only while work runs); no message is shown, because every folder was added; and the main window accepts input
again. This scenario is tested by
`windows@AddRepoButton_FolderPickerWithSeveralRepos_AddsThemAndRemovesTheProgressStrip`, covering
`AgentControl-System-ResponsiveRepoListWork`. The window staying usable while the folders are checked, the progress
counts, Cancel, the queued add, the Retry/Discard question, the background card refresh after a settings save and the
background working-tree check are verified at the `LauncherUI` subsystem and unit levels, and concurrent git queries
at the `GitIntegration` subsystem level (see the Verification Approach).

**AgentControl_AddGitReposOnly_OnlyTheTopFolderOfAGitRepositoryIsAdded**: The repo seeded in the settings has no
`.git` and is listed when the application starts. A subfolder of a Git repository chosen in the folder picker is not
added; a message says it is not the top folder of a Git repository, and the seeded repo is still listed and stored. In
the multi-folder scenario the two folders with a `.git` folder are added and the plain folder is not. These scenarios
are tested by `windows@AddRepoButton_FolderPickerWithASubfolderOfARepo_RefusesItAndKeepsTheListedFolderWithoutGit` and
`windows@AddRepoButton_FolderPickerWithTwoReposAndAPlainFolder_AddsTheReposAndSummarizesTheRest`, covering
`AgentControl-System-AddGitReposOnly`. A linked worktree is verified with the real git in the `GitIntegration`
subsystem tests.

**AgentControl_SearchFilter_FilterTextBox_HidesAndRestoresCards**: Non-matching text is typed
into the filter text box, hiding a repo card, and then the filter is cleared, restoring it;
confirms the repo list is searchable and returns to its full list once the filter is removed. This
scenario is tested by
`windows@FilterTextBox_TypingNonMatchingText_HidesRepoCard_ClearingRestoresIt`, covering
`AgentControl-System-SearchFilter`.

**AgentControl_RepoOrder_LaunchingARepo_KeepsTheCardWhereItIs**: The published application is started over three repos
in the user's stored order, with launch times that the earlier "most recently launched first" order would have used;
Launch is clicked on the last card and the stubbed agent tool records its invocation. The cards are in the same order
afterwards, in the window and in the settings file. This scenario is tested by
`windows@RepoList_LaunchingARepo_KeepsTheCardWhereItIs`, covering `AgentControl-System-RepoOrder`. That a repo added
goes to the bottom of its section and that favorites stay first are verified at the `LauncherUI` subsystem and unit
levels.

**AgentControl_RepoReorder_MenuAndDrag_ReorderAndMoveIntoGroups**: In the published application the "Move down" item of
the Reorder submenu in the first card's menu swaps it with the second card (its "Move up" item is disabled) and the
order is written to the
settings file only (the repository stays empty); a real mouse drag of the first card (pressed on its status bar, moved
in steps) onto the lower half of the last card puts it last; and a real mouse drag of a card onto a group's header
puts it in
that group. This scenario is tested by `windows@CardMenu_MoveDown_ReordersCardAndStoresOrderInSettings`,
`windows@RepoList_DragCardBelowAnother_ReordersAndKeepsOrderAfterRestart` and
`windows@RepoList_DragCardOntoGroupHeader_MovesItIntoTheGroup`, covering `AgentControl-System-RepoReorder`. The drop
cases, the insertion line, the contrast of its colors, the filter turning reordering off and the auto-scroll while a
drag is held near the list's edges (`AgentControl-LauncherUI-DragAutoScroll`) are verified at the
`LauncherUI` subsystem and unit levels, where the drop events are raised on a headless window.

**AgentControl_RepoReorder_DragHeldStillAtListEdge_ScrollsAndDropsOutOfTheFirstView**: In the published application,
with more repos than the window shows and every card read, the first card is dragged with the real mouse to just
above the list's bottom edge and the pointer is held perfectly still there for three seconds before the button is
released: the card is stored after every card that was in view when the drag started. In another run the list is
first scrolled to its end with the mouse wheel, and the last card is held still just below the list's top edge: it is
stored before every card that was in view. While the pointer is held still the operating system's drag loop reports no
movement, so only the application's own auto-scroll timer, which keeps firing during that loop, can bring those places
into view. These scenarios are tested by
`windows@RepoList_DragCardHeldStillAtBottomEdge_ScrollsAndDropsBeyondTheFirstView` and
`windows@RepoList_DragCardHeldStillAtTopEdge_ScrollsUpAndDropsBeforeTheFirstView`, covering
`AgentControl-System-RepoReorder`.

**AgentControl_RepoOrderRemembered_RestartKeepsTheOrder**: After a real mouse drag has reordered the cards, the
application is closed and started again over the same settings; the cards are in the dragged order, and the settings
file holds the repos in that order. This scenario is tested by
`windows@RepoList_DragCardBelowAnother_ReordersAndKeepsOrderAfterRestart`, covering
`AgentControl-System-RepoOrderRemembered`; that settings without a stored order are arranged once the way earlier
versions displayed them is verified at the `Settings` subsystem and unit levels.

**AgentControl_Launch_LaunchButton_InvokesConfiguredAgentToolInWorkingDirectory**: The Launch
button is clicked on a repo card whose agent files are already synced; the configured
(stubbed) agent-tool executable is invoked with the repo's working directory as its argument,
proving launch proceeds once the agent files were verified. This scenario is tested by
`windows@LaunchButton_Click_InvokesConfiguredAgentToolInRepoWorkingDirectory`, covering
`AgentControl-System-Launch`. The other ways a launch can go are the next scenario.

**AgentControl_VerifyAgentFiles_KeepOrUpdateAndLaunchAnywayOrCancel**: In the published application a repo is
pinned (with the identity of the package, which is applied through the real Select Package flow so that the pin is what
the application writes) to a package from a zip folder, and the stubbed agent tool records its invocation. Four runs:
(1) the files match the pin - Launch invokes the agent tool at once with no dialog
(`windows@LaunchButton_Click_AgentFilesMatchPin_LaunchesWithoutPrompt`); (2) some files were changed or deleted -
Launch shows the question with the buttons "Update from package" and "Keep current files"; choosing "Keep current
files" leaves every file as it was and invokes the agent tool
(`windows@LaunchButton_Click_AgentFilesDiffer_KeepChosen_LaunchesWithFilesUntouched`); (3) the same difference, but
"Update from package" is chosen - the files then equal the package's and the agent tool is invoked
(`windows@LaunchButton_Click_AgentFilesDiffer_UpdateChosen_ReplacesFilesAndLaunches`); (4) the repo has no agent files
and the package source is unreachable - Launch shows the reason with the buttons "Launch anyway" and "Cancel";
choosing "Cancel" invokes nothing (`windows@LaunchButton_Click_RestoreFails_CancelChosen_DoesNotLaunch`). This scenario
is tested by those four tests, covering `AgentControl-System-VerifyAgentFiles`. That nothing is downloaded when the
files match, that the file comparison is byte for byte, and the defaults and Escape of the dialogs are verified one
level down (see the `LauncherUI` verification design), because the end-to-end tests cannot observe a package access
that did not happen.

**AgentControl_Pull_PullMenuItem_InvokesConfiguredGitExecutableWithPullArgument**: Git Pull is
chosen in the "..." menu of a repo card with a clean working tree; the configured (stubbed) git
executable is invoked with the `pull` argument, proving the pull action is wired to the
configured git executable and gated on a clean working tree. This scenario is tested by
`windows@PullMenuItem_Click_InvokesConfiguredGitExecutableWithPullArgument`, covering
`AgentControl-System-Pull`.

**AgentControl_SwitchBranch_ChooseOtherBranch_BranchChipFollowsAndBlockedSwitchShowsGitsReason**: In the published
application, started over the real git against a repository cloned from a local bare repository (on `main`, with a local
branch `feature` and a branch `from-remote` that exists only on the remote), the card's "..." menu item
**Switch branch...** opens the dialog; typing `from-remote` in its filter selects the only branch left to choose and
Switch makes it the current branch: the repository really is on a new local branch `from-remote` with that branch's
file content, the branch chip reads `from-remote` and the card says "Switched to branch 'from-remote'.". With the
file then changed locally in a way the other branch would overwrite, switching to `main` is refused: a message
quotes git's reason ("would be overwritten") and says "Nothing was changed.", and afterwards the repository is
still on `from-remote` with the local change intact. A second scenario starts from a clone whose `main` pins
`contoso-agents` 1.0.0 and whose local branch `other` pins 2.0.0, with an untracked file and an edit of a file that both
branches share: the package chip reads 1.0.0 and the card shows the uncommitted-changes warning; switching to `other`
makes the branch chip read `other` and the package chip read 2.0.0, both files are intact with the same content on
disk, and the warning is still shown. These scenarios are tested by
`windows@SwitchBranchMenuItem_ChooseOtherBranch_ChangesBranchChipAndBlockedSwitchShowsGitsReason` and
`windows@SwitchBranchMenuItem_BranchWithOtherPin_ChangesPackageChipAndKeepsUnrelatedChanges`, covering
`AgentControl-System-SwitchBranch`; the dialog's rules, the card's refusal handling and what git guarantees about
other kinds of changes are verified one level down (`SwitchBranchViewModel`, `RepoCardViewModel`, `GitClient`), because
the end-to-end tests cannot observe git's guarantees beyond what they check on disk.

**AgentControl_CloneRepository_CloneFromLocalBareRepoIntoGroup_AddsTheCardAndRemovesTheProgressStrip**: In the
published application, started over the real git with one repo in the group `Work`, the app bar's **Clone repository**
button opens the dialog; the address of a local bare repository (never the network), the parent folder, a folder
name and the group `Work` are entered and Clone is pressed. The card named after the folder appears, the progress strip
and the dialog are gone, the destination is a working clone on `main` with the repository's files, the header
`Work` counts two repos and the settings file stores the new repo with the group `Work`. This scenario is tested by
`windows@CloneRepoButton_CloneFromLocalBareRepoIntoGroup_AddsTheCardAndRemovesTheProgressStrip`, covering
`AgentControl-System-CloneRepository`.

**AgentControl_CloneRepository_CancelWhileCloning_StopsTheCloneAndLeavesNothingBehind**: In the published application,
with the arg-logger stub standing in for git and holding every command (its hold file), a clone is started from the
dialog into a parent folder that holds a file of the user's and a folder named like a clone's working folder but not
made by the clone. The progress strip reads `Cloning canceled-clone...` with a Cancel button named `Cancel cloning
repository`, and the app bar's Clone button is disabled. Pressing Cancel removes the strip and enables the Clone button
again; the parent folder holds exactly the user's two entries with their content (no hidden working folder, no
destination), no message appeared and the list still holds only the original card. This scenario is tested by
`windows@GlobalProgressCancelButton_WhileCloning_StopsTheCloneAndLeavesNothingBehind`, covering
`AgentControl-System-CloneRepository` (progress that can be canceled) and `AgentControl-System-CloneSafety` (only the
clone's own folder is removed). That the Clone button's tooltip gives the reason, that a second clone request is
refused, that a failed clone removes its folder, and that closing the window waits for the cleanup, are verified one
level down (`MainWindowViewModel`, `MainWindow` headless, `GitClient`): the tooltip text is not exposed through UI
Automation, so the end-to-end scenario shows only that the button is disabled.

**AgentControl_CloneSafety_UrlThatLooksLikeAnOption_IsRefusedAndRunsNoGit**: In the published application, with the
arg-logger stub standing in for git, the Clone dialog is given `--upload-pack="echo ran > marker"` and then
`ext::sh -c "echo ran > marker"`: each is refused with a message under the fields and the Clone button stays disabled.
After the dialog is closed the stub recorded no `clone`, the marker file the addresses would have written does not
exist and the list is unchanged. This scenario is tested by
`windows@CloneRepoButton_UrlThatLooksLikeAnOption_IsRefusedAndRunsNoGit`, covering `AgentControl-System-CloneSafety`.

**AgentControl_CloneSafety_PasswordInAddress_IsNeverWrittenToApplicationFiles**: In the published application, started
over the real git against the private Git server of the test (loopback, throw-away certificate, sign-in required), a
clone whose address is `https://agent:<password>@127.0.0.1:<port>/agents.git` is made into a folder outside the
application's folders. The card of the clone appears, no message is shown, the destination is a working clone and the
server answered signed-in requests. After the application is closed, no file under the test's root folder (the
settings, the logs, the pin files) contains the password. Git itself keeps the address, password included, in the new
folder's `.git/config`; that is git's behavior, which is why the user guide advises not to put a password in the
address, and it is the reason the clone is made outside the folders that are searched. This scenario is tested by
`windows@CloneRepoButton_CloneWithPasswordInAddress_NeverWritesThePasswordToApplicationFiles`, covering
`AgentControl-System-CloneSafety` and, for what the application writes, `AgentControl-System-CredentialSafety`; that no
log message can carry the password in any form is verified one level down (`GitClient`, `GitIntegration`).

**AgentControl_SelectPackage_SelectPackageMenuItem_AppliesChosenPackageAndSyncsFolders**: The
Select Package menu item is clicked on an unpinned repo card, a package name/version is chosen
and confirmed; the repo's pin is set and its managed agent-file folders are synced to match,
proving the initial-pin selection flow works end-to-end. A second scenario chooses the NuGet
folder source in the dialog, selects its package and version, and confirms that the card then
shows the package chip naming that source. These scenarios are
tested by
`windows@SelectPackageMenuItem_Click_AppliesChosenPackageAndSyncsManagedFolders` and
`windows@SelectPackage_FromNuGetFolderSource_PinsThePackageAndCardShowsPackageChip`, covering
`AgentControl-System-SelectPackage`.

**AgentControl_ConvertCommittedAgentFiles_AsksFirstAndStopsGitTrackingOnlyWhenConfirmed**: The user applies a
package to a repo whose agent folders are committed to git. A modal question appears before anything is downloaded or
changed, while the card is busy; answering No leaves git, the files and the pin as they were; applying again and
answering Yes stops git tracking the folders, applies the package, writes the pin, clears the committed-files badge and
tells the user to commit the change. The evidence is the headless test of the real main window and card over a real
git repository, `MainWindow_ApplyingToRepoWithTrackedAgentFolders_AsksFirstAndConvertsOnlyWhenConfirmed`, which is not
a UI-automation test (the other system scenarios above are) and so carries no `windows@` filter; it covers
`AgentControl-System-ConvertCommittedAgentFiles`.

**AgentControl_ServerSignIn_SelectPackageFromServer_AsksForSignInOnce**: A NuGet server source that needs
credentials is added; the user starts an operation on it (testing the connection, then selecting a package) and the
sign-in dialog opens, naming the server's origin and saying the credential is used for this session only. After
signing in, the operation continues, and selecting a package from the server asks for no second sign-in; the
pin then holds no source and the card chip shows the alias of the server source that supplies it. A repo pinned to
a server that needs a sign-in shows the red "Sign-in needed" chip after the background check; clicking the chip
opens the sign-in dialog, and once the user has signed in the chip is gone and the newer version is offered. When the
user instead cancels the dialog the chip opened, the dialog closes, the card's status is "Needs attention" (not
"Update check failed"), the "Sign-in needed" chip is still there, and clicking it again opens the dialog again. This
scenario is tested by
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword`,
`windows@RepoCard_PinnedToServerNeedingSignIn_ClickingSignInNeededChipSignsIn` and
`windows@RepoCard_PinnedToServerNeedingSignIn_CancelingSignInKeepsSignInNeededChip`, covering
`AgentControl-System-ServerSignIn`.

**AgentControl_Upgrade_UpgradeMenuItem_SyncsManagedFoldersAndShowsReleaseNotes**: The Upgrade
menu item is clicked on a repo card pinned to an older version than what is available at the
package source; the managed folders are synced to the newer version, the pin file is updated,
and the release-notes dialog is shown, proving both the upgrade sync flow and the pin
persistence it depends on. This scenario is tested by
`windows@UpgradeMenuItem_Click_SyncsManagedFoldersAndShowsReleaseNotes`, covering
`AgentControl-System-Upgrade` and `AgentControl-System-PinFile`.

**AgentControl_AgentsMdTemplate_ApplySelectedPackage_OffersWritesAndRemembersDecline**: A
dedicated FlaUI end-to-end scenario drives the AGENTS.md template offer's modal
`ConfirmationWindow` dialog end-to-end (accept writes the template verbatim to the repo root;
decline neither writes the file nor re-prompts on a later sync, even after a fresh app
session), exercising the real `MainWindow` event subscription/dialog-routing wiring. The
`RepoCardViewModel` unit tests verify the same behavior in isolation and carry the unit requirements. This
scenario is tested by `windows@AgentsMdTemplateOffer_Accept_WritesTemplateToRepoRoot` and
`windows@AgentsMdTemplateOffer_Decline_DoesNotWriteFileAndDoesNotReprompt`, covering
`AgentControl-System-AgentsMdTemplate`.

**AgentControl_AgentsMdOfferBeforeReleaseNotes_QuestionComesFirstThenReleaseNotes**: An upgrade of a repo with no
`AGENTS.md`, whose newer package offers a template, is run in the real application: while the question is open no
release-notes window exists, and the release-notes window appears only after the question is answered. This scenario
is tested by `windows@MainWindow_UpgradeWithAgentsMdOfferInRealUi_ShowsQuestionFirstThenReleaseNotes`, covering
`AgentControl-System-AgentsMdOfferBeforeReleaseNotes`.

**AgentControl_Settings_SourceDialogs_AddSourcesAndPersistPreferences**: The Settings window is opened, a zip-package
folder source is added through the add dialog and appears in the sources list, and a NuGet-package folder source is
added through its dialog, which cannot be saved until a package ID is listed; after saving, the settings file in the
isolated configuration directory holds both sources. `SettingsWindowViewModel`'s `SaveCommand` is also executed with
edited git/agent-tool overrides and shell preference, proving the edited preferences are captured and communicated for
persistence (this part is verified only by the view-model's own unit test, a disclosed granularity limitation). The Add
NuGet-Package Server dialog is also exercised: plain `http` is refused until "Allow insecure HTTP" is ticked, and after
saving the source is listed as an "Online source" and persisted with its insecure-HTTP choice. The tooltip that shows
the whole location of a source in the editor is not exercised end to end; it is verified in the `LauncherUI` subsystem
tests. This scenario is tested by `windows@SettingsWindow_AddZipPackageFolderViaDialog_ListsSourceAndPersistsIt`,
`windows@SettingsWindow_AddNuGetPackageFolderViaDialog_RequiresPackageIdAndPersistsIt`,
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword` and
`SettingsWindowViewModel_SaveCommand_Execute_InvokesOnSaveWithCurrentValuesAndRaisesSaved`, covering
`AgentControl-System-Settings`.

**AgentControl_ConnectionTest_ServerSource_ReportsResultInWords**: In the Add NuGet-Package Server dialog,
**Test connection** against the mock server opens the sign-in dialog and, once the user has signed in, reports
"Connection OK"; the same test is run again with the remember option ticked. This scenario is tested by
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword` and
`windows@SettingsWindow_SignInWithRememberTicked_SavedOnlyByTheUsersCredentialHelper`, covering
`AgentControl-System-ConnectionTest`.

**AgentControl_ResponsiveOperations_BackgroundCheckOfServerNeedingSignIn_NeverPrompts**: A repo pinned to a NuGet server
that needs a sign-in is shown when the application starts; the background upgrade check does not open the sign-in
dialog, and the card shows a red "Sign-in needed" chip instead (clicking it is covered by the server sign-in
scenario above). Window
responsiveness, progress and cancellation are verified one level down (see the Verification Approach). This scenario is
tested by `windows@RepoCard_PinnedToServerNeedingSignIn_BackgroundCheckNeverOpensSignInDialog`, covering
`AgentControl-System-ResponsiveOperations`.

**AgentControl_DiagnosticLogging_AnyPassingTest_ConfirmsSerilogInitializedWithoutThrowing**:
Per the `Logging` subsystem's test-evidence disclosure, no test directly inspects the
diagnostic log file's contents. Any passing test in the `DemaConsulting.AgentControl.Tests`
assembly is indirect evidence that `LoggingSetup.Initialize` (called once by
`TestLoggingFixture` before any test runs) completed without throwing. This scenario is tested
by `GitClient_IsWorkingTreeClean_CleanRepo_ReturnsTrue` (one such passing test), covering
`AgentControl-System-DiagnosticLogging`.

**AgentControl_About_AboutButton_OpensAboutWindowShowingVersionAndCopyright**: The About
button is clicked; the About window opens showing its banner (`AboutBanner`) with the application name
(`AboutBannerTitleText`) and its tagline (`AboutBannerTaglineText`), the application version, the copyright notice,
the license summary and a non-empty dependency list. This scenario is tested by
`windows@AboutButton_Click_OpensAboutWindowShowingVersionAndCopyright`, covering
`AgentControl-System-About` and `AgentControl-Program-Version`. The banner's logo (hidden from UI Automation as
decorative), its legibility in both themes and the layout with one scrolling region are verified in the headless
window tests of the `LauncherUI` subsystem. That the dialog is modal is the
`AgentControl_DialogModal_SettingsAndAboutDisableTheMainWindowUntilTheyClose` scenario.

**AgentControl_AboutVersionRow_VersionIsLabeledAndWithoutBuildMetadata**: In the same run the version is one short,
labeled "Version" value: it contains no build metadata (no `+`) and does not repeat the product name. This scenario is
tested by `windows@AboutButton_Click_OpensAboutWindowShowingVersionAndCopyright`, covering
`AgentControl-System-AboutVersionRow`. That the full build version is the tooltip of the value is verified in the
headless window tests of the `LauncherUI` subsystem.

**AgentControl_TestIsolation_StartupOptions_CapturesConfigDirOverride**: The `--config-dir` startup argument is parsed;
the resulting `StartupOptions.ConfigDirectory` captures the supplied path, proving the override needed for hermetic,
isolated end-to-end testing is correctly parsed. This scenario is tested by
`StartupOptions_Parse_ConfigDirArgument_CapturesValue`. The release-check overrides are exercised end to end by
`windows@UpdateCheck_NewerReleasePublished_ShowsNoticeReportsItInAboutAndTurnsOffFromNotice`: the published application,
launched with an isolated configuration folder, `--update-check-version 1.0.0` and `--update-check-url` pointing at a
local stand-in for GitHub's latest-release resource, takes itself to be release 1.0.0 and asks only the stand-in, which
records both of its requests, so the run never contacts GitHub (every other UI test launch points the address at a
closed loopback port). Both cover `AgentControl-System-TestIsolation`.

**AgentControl_UpdateCheck_NewerReleasePublished_NoticeAboutAndTurnOff**: The application, told it is release 1.0.0 and
pointed at the local stand-in for GitHub's latest-release resource (release 9.9.9), shows "AgentControl 9.9.9 is
available" under the app bar shortly after start-up with View release, Remind me in, Skip this version and Don't check
for updates; About's **Check for updates** reports "AgentControl 9.9.9 is available." with View release, the stand-in
having been asked twice (the background check and the manual one); and **Don't check for updates** hides the notice and
writes `"CheckForUpdates": false` to the settings file. This scenario is tested by
`windows@UpdateCheck_NewerReleasePublished_ShowsNoticeReportsItInAboutAndTurnsOffFromNotice`, covering
`AgentControl-System-UpdateNotification`, `AgentControl-System-UpdateCheckOnDemand` and
`AgentControl-System-UpdateCheckSetting`. That the Settings window shows the skipped version and the reminder with
Reset, that failures stay silent and that a check is made at most once a day is verified at the `LauncherUI`,
`UpdateCheck` and `Settings` subsystem levels.

**AgentControl_Startup_MainWindowLaunch_LoadsSettingsAndShowsRecentRepos**: The published
application is launched; the main window becomes visible showing the loaded settings' recent
repos, proving settings are loaded and the recent-repos window is displayed on launch. This
scenario is tested by `windows@MainWindow_Launch_WindowVisibleWithExpectedAutomationId`,
covering `AgentControl-System-Startup`.

**AgentControl_UiFramework_MainWindowLaunch_RendersViaAvalonia**: The published application
(built on Avalonia) is launched; the main window and its controls render and are locatable by
`AutomationId`, proving the cross-platform UI framework renders the interface correctly. This
scenario is tested by `windows@MainWindow_Launch_WindowVisibleWithExpectedAutomationId`,
covering `AgentControl-System-UiFramework`.

**AgentControl_PlatformWindows_MainWindowLaunch_RunsAsNativeWindowsApplication**: The
published application is launched on Windows and its main window is located by `AutomationId`
through Windows UI Automation, proving the tool runs as a native Windows desktop application
exposing UI Automation identifiers. This scenario is tested by
`windows@MainWindow_Launch_WindowVisibleWithExpectedAutomationId`, covering
`AgentControl-Platform-Windows`.

**AgentControl_PlatformNet10_Version_ReturnsNonEmptyString**: `Program.Version` is read on
the .NET 10 runtime; a non-empty, non-null version string is returned, proving the tool runs
correctly on .NET 10. This scenario is tested by `Program_Version_ReturnsNonEmptyString`,
covering `AgentControl-Platform-Net10`.

**AgentControl_MultipleSources_ZipAndNuGetSourcesSideBySide**: The published application is run with a zip
source and a NuGet folder source configured side by side, sources of both kinds are added through the Settings
dialogs, and a package is selected from the NuGet sources, proving the tool supports several configured sources.
This scenario is tested by
`windows@UpgradeMenuItem_Click_NuGetFolderSourceOffersNewestVersion_UpgradesFromThatSource`,
`windows@SettingsWindow_AddZipPackageFolderViaDialog_ListsSourceAndPersistsIt`,
`windows@SettingsWindow_AddNuGetPackageFolderViaDialog_RequiresPackageIdAndPersistsIt`,
`windows@SelectPackage_FromNuGetFolderSource_PinsThePackageAndCardShowsPackageChip` and
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword`, covering
`AgentControl-System-MultipleSources`.

**AgentControl_SourcesPersisted_AddedSourcesAreInTheSavedSettings**: A zip-package folder source and a
NuGet-package folder source are added through the Settings dialogs and the Settings window is saved; the settings
file in the isolated configuration directory then holds both sources. This scenario is tested by
`windows@SettingsWindow_AddZipPackageFolderViaDialog_ListsSourceAndPersistsIt` and
`windows@SettingsWindow_AddNuGetPackageFolderViaDialog_RequiresPackageIdAndPersistsIt`, covering
`AgentControl-System-SourcesPersisted`.

**AgentControl_LegacySourceMigration_SingleFolderSettings_BecomeTheDefaultSource**: The end-to-end tests that
seed the older single package-source folder setting (no source list) select a package from that folder and upgrade
from it, which works only when the folder was carried forward as the zip source named `Default`. This scenario is
tested by `windows@SelectPackageMenuItem_Click_AppliesChosenPackageAndSyncsManagedFolders` and
`windows@UpgradeMenuItem_Click_SyncsManagedFoldersAndShowsReleaseNotes`, covering
`AgentControl-System-LegacySourceMigration`.

**AgentControl_NuGetSources_FolderFeedAndServer_AppliesPackageLikeAZipPackage**: A repo is
given a package chosen from a real NuGet folder feed; the managed folders, release notes, and pin
are produced as for a zip package. The published application is run against a real NuGet folder feed and upgrades
a pinned repo from it, and against an in-process NuGet server from which it applies a package. This scenario is
tested by
`windows@UpgradeMenuItem_Click_NuGetFolderSourceOffersNewestVersion_UpgradesFromThatSource`,
`windows@SelectPackage_FromNuGetFolderSource_PinsThePackageAndCardShowsPackageChip` and
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword`, covering
`AgentControl-System-NuGetSources`.

**AgentControl_NuGetTransportSecurity_PlainHttpRefusedUntilAllowed**: In the Add NuGet-Package Server dialog a
plain `http` address is refused with a message until "Allow insecure HTTP" is ticked for that source. This scenario
is tested by
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword`, covering
`AgentControl-System-NuGetTransportSecurity`.

**AgentControl_NuGetRepoConfigUntouched_RepoNuGetConfigIsNeitherUsedNorChanged**: A repo that carries its own
`nuget.config` - pointing at an unreachable source and redirecting the package folder to a folder inside the repo -
is upgraded from its configured NuGet folder source; the upgrade succeeds, the `nuget.config` is byte for byte as it
was, the redirected folder was never created and no other NuGet configuration file appeared. This scenario is
tested by `windows@UpgradeMenuItem_Click_PinnedToNuGetFolderSource_UpgradesFromThatSourceOnly`, covering
`AgentControl-System-NuGetRepoConfigUntouched`.

**AgentControl_CredentialSafety_TypedPasswordIsNeverWritten**: In the first end-to-end scenario described under
Verification Approach, a password typed in the sign-in dialog is used for the connection test and again, without a
second dialog, for Select Package, and is then absent from the settings file, the repo's pin file, every log and
text file in the configuration directory and every file in the target repo. In the remember scenario, ticking
"Remember on this computer" results in the sign-in being handed to the emulated helper and still being found in
nothing AgentControl wrote. What no log line may contain in every form an address, header or exception can take,
including an exception that reaches the process-wide handlers or escapes startup, is verified at the subsystem and
unit levels and covers the child requirements. This scenario is tested by
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword`,
`windows@SettingsWindow_SignInWithRememberTicked_SavedOnlyByTheUsersCredentialHelper` and
`windows@CloneRepoButton_CloneWithPasswordInAddress_NeverWritesThePasswordToApplicationFiles` (a password in the
address of a clone, described under the clone scenarios), covering
`AgentControl-System-CredentialSafety`. Residual risk, stated plainly: the tests prove what AgentControl
supplies; the NuGet client, once a server has authenticated, answers 401 challenges from other hosts that
the server's index advertises with the same credential, which is why users must only add servers they trust.

**AgentControl_CredentialSessionScope_SessionOnlyUnlessRememberedInTheUsersHelper**: The sign-in dialog shows the
server's origin and "Used for this session only - AgentControl does not save it."; a typed sign-in is reused within
the session without a second dialog. Ticking "Remember on this computer" (which then explains that the user's Git
credential helper keeps it) hands the sign-in to the emulated helper and to nothing else, and with no helper the
remember option is shown disabled and "Forget saved sign-in" is unavailable. This scenario is tested by
`windows@SettingsWindow_AddNuGetServerWithSignIn_SelectPackagePinsServerSourceAndStoresNoPassword`,
`windows@SettingsWindow_SignInWithRememberTicked_SavedOnlyByTheUsersCredentialHelper` and
`windows@SettingsWindow_NoCredentialHelper_RememberAndForgetAreUnavailable`, covering
`AgentControl-System-CredentialSessionScope`.

**AgentControl_SavedSignInLifecycle_UsedWithoutAskingAndRemovedWhenRejectedOrForgotten**: A sign-in the helper
already holds connects without any sign-in dialog; "Forget saved sign-in" asks for confirmation naming the server,
leaves the sign-in alone when declined and removes it from the helper when confirmed, saying so; and a saved
sign-in that the server refuses is removed from the helper. This scenario is tested by
`windows@SettingsWindow_SavedSignIn_UsedWithoutDialogAndForgottenOnRequest` and
`windows@SettingsWindow_SavedSignInRejectedByServer_IsRemovedFromTheUsersHelper`, covering
`AgentControl-System-SavedSignInLifecycle`.

**AgentControl_CredentialOriginScope_SignInIsNeverOfferedToAnotherServer**: Two mock servers on different origins
both need a sign-in. After signing in to the first, the user adds and tests the second: the second server gets its
own sign-in dialog naming its own origin, and the credential for the first server is found in the requests the
first server received and in none of the requests the second received. This scenario is tested by
`windows@SettingsWindow_SignInToOneServer_IsNeverOfferedToAnotherServer`, covering
`AgentControl-System-CredentialOriginScope`.

**AgentControl_PackageAuthenticity_SignatureRequirementRefusesUnsignedPackages**: A repo pinned to a NuGet folder
source that requires signed packages is offered the newer, unsigned package (listing does not look at signatures); the
Upgrade action is refused with a message that says the package is not validly signed and names the source, and nothing
is extracted and the pin is unchanged; the package chip also shows that the source requires signatures. The rest of
the signature rules - acceptance of a
valid signature with no pin and with the author's certificate pinned, refusal when another publisher is pinned, the
user's own NuGet trusted-signer settings being unable to widen or narrow the pin, the re-check of a package cached
before the requirement was turned on, and the refusal to list or supply on a platform that cannot verify
signatures - needs a real signed package or a different platform, is specified by the child requirements and is
verified at the subsystem and unit levels only; it is not claimed as system-level evidence. This scenario is
tested by
`windows@UpgradeMenuItem_Click_NuGetSourceRequiresSignaturesAndPackageUnsigned_IsRefusedAndRepoUnchanged`, covering
`AgentControl-System-PackageAuthenticity`.

**AgentControl_PinNamesNoSource_OnlyPackageVersionAndIdentityAreRecorded**: A pin never names a package source: the pin
file written after choosing a package from a NuGet-package folder source, and from a Git source, holds the package,
the version and the files identity and no `Source` or `SourceRevision` property, while the card shows the package chip
with the source that supplies it (kept in the user's own settings). A repo whose pin was recorded without any identity
of its files (an older pin) is still served from the configured source (here `Default`) and is never refused. The
published application shows both behaviors: Upgrade from a NuGet folder source, which offers a newer version than
the zip source does for the package name, upgrades from that source and writes a pin without a source, and a repo with
a pin that no configured source offers shows a package source problem together with the upgrade to the newer version
a source does offer, and keeps its pin file unchanged. This scenario is tested by
`windows@SelectPackage_FromNuGetFolderSource_PinsThePackageAndCardShowsPackageChip`,
`windows@SelectPackage_FromGitSource_PinsPackageAndFilesIdentityAndCardShowsGitSourceChip`,
`windows@UpgradeMenuItem_Click_NuGetFolderSourceOffersNewestVersion_UpgradesFromThatSource`,
`windows@UpgradeMenuItem_Click_SyncsManagedFoldersAndShowsReleaseNotes` and
`windows@RepoCard_NoConfiguredSourceOffersPinnedVersion_ShowsSourceProblemAndStillOffersNewerVersion`, covering
`AgentControl-System-PinNamesNoSource`, `AgentControl-System-LegacyPinSourceHint`,
`AgentControl-System-NoSourceOffersProblem` and `AgentControl-System-UpgradeAcrossSources`.

**AgentControl_PortablePin_AnotherSourceWithTheIdenticalFilesSuppliesThePackage**: A repo whose committed pin was made
from a source this machine does not have, while a configured source - of the same or another kind - delivers the
identical files, shows its package on the card with the supplying source named instead of a package source problem, and
the pin file is left as it was; for such a repo the upgrade chip is offered for the newest version of the configured
sources and the same files are restored on a fresh clone from the verified source only; a source whose files differ is
never used. The published application is not run for this scenario (it needs two differently named configurations of
one repo, which the FlaUI fixtures do not model, and the application is not started during this change); it is
verified end to end through the real main window, headless, with real zip sources and a pin written by a real apply:
`MainWindow_PinNamesNoSourceAndIdenticalFilesElsewhere_ChipNamesSupplierAndShowsNoProblem` and
`MainWindow_PinNamesNoSource_UpgradeChipOffersNewestVersionFromConfiguredSource`, covering
`AgentControl-System-PortablePin` and `AgentControl-System-UpgradeAcrossSources`. The rules (the order of the sources,
the identical-files check, the hints for a pin without an identity, the unchanged pin) are verified at the unit and
subsystem levels (see the `LauncherUI` and `RepoCardViewModel` verification designs).

**AgentControl_PackageContentIntegrity_IdentityIsRecordedForEveryKindOfSource**: In the published application,
selecting a package for a never-pinned repo writes a pin (schema version 4) whose content identity names what was
applied, computed independently by the test: for a zip source, for a NuGet-package folder source and for a Git source
the `files-sha256:` identity of the agent files the package delivers (the same value whatever the container). The pin
holds nothing else about the source (the Git run is
`SelectPackage_FromGitSource_PinsPackageAndFilesIdentityAndCardShowsGitSourceChip`, described with the Git
scenarios below). This scenario is tested by `windows@SelectPackageMenuItem_Click_RecordsFilesIdentityInPinFile`,
`windows@SelectPackage_FromNuGetFolderSource_RecordsFilesIdentityInPinFile` and
`windows@SelectPackage_FromGitSource_PinsPackageAndFilesIdentityAndCardShowsGitSourceChip`, covering
`AgentControl-System-PackageContentIntegrity` and `AgentControl-System-PinFile`. For a NuGet package the identity
describes the copy held on this machine (see the NuGet source unit verification), so a republish in the feed of a
version already held is not noticed until that copy is cleared; the NuGet scenario of the next paragraph republishes
a version the application has not held yet.

**AgentControl_ChangedContentRefusedAtLaunch_RepublishedPackageIsExplainedAndNothingIsSynced**: In the published
application a repo is pinned to 1.0.0 with the identity of the original package, its managed folders are missing, and
the 1.0.0 package has since been republished with other content - in a zip folder in the first run, in a NuGet-package
folder in the second. Clicking Launch shows a question that explains that the agent files were not synced because the
package now contains different files than the copy the repo was set up with and offers "Launch anyway" and "Cancel";
the test chooses "Launch anyway". No managed folder is created, the pin file is byte for byte unchanged, and the
launch goes on: the configured agent tool is still invoked in the repo's working directory. The refusal
of an Upgrade of a republished version is a rule of the repo card, specified by the
child requirements and verified at the subsystem and unit levels; the application offers an Upgrade only for a newer
version than the one pinned, so there is no end-to-end path to it and it is not claimed as system-level evidence. This
scenario is tested by `windows@LaunchButton_Click_PinnedVersionRepublished_ExplainsAndSyncsNothing` and
`windows@LaunchButton_Click_NuGetPinnedVersionRepublished_ExplainsAndSyncsNothing`, covering
`AgentControl-System-ChangedContentRefusedAtLaunch`.

**AgentControl_IdentityAdoptedOnUpgrade_PinWithoutIdentityRecordsOneWithoutWarning**: A repo whose pin has no identity
(as written before identities existed) is upgraded from 1.0.0 to 1.1.0 with the upgrade chip: the release notes open,
no message is shown, and the pin now holds the files identity of the 1.1.0 package. This scenario is tested by
`windows@UpgradeChip_Click_PinWithoutIdentity_AdoptsIdentityOfNewVersionWithoutWarning`, covering
`AgentControl-System-IdentityAdoptedOnUpgrade`.

**AgentControl_ChangedContentAcceptedDeliberately_ChangePackageOnAPinnedRepoAsksFirst**: A pinned repo's card menu
offers "Change package...", which opens the Select Package dialog on the source, package and version that supply the
repo's files (run against a real local bare Git repository, git isolated from the user's configuration and credential
helpers, no network, in the published application). Choosing the version a repo already uses when its content has
changed (a republished package, or a Git tag moved to a commit with other files) shows the plain-language question
that the package now contains different files, changes nothing when declined and applies the new content, recording
its new identity, only when the user confirms; a changed version is never applied by a background check, an Upgrade
or the restore at launch, and no "Tag moved" state exists. This scenario is tested by
`windows@ChangePackageMenuItem_OnPinnedGitRepo_OpensDialogOnTheSupplyingSourcePackageAndVersion` (the dialog in the
published application) and `MainWindow_SelectingRepublishedPinnedVersion_AsksFirstAndAppliesOnlyWhenConfirmed` (the
question and its answers through the real main window, headless), covering
`AgentControl-System-ChangedContentAcceptedDeliberately`. The confirmation for a republished zip and for a Git tag is
covered at the subsystem and unit levels.

**AgentControl_UpgradeFromChip_ClickStartsTheUpgrade**: On a repo pinned to 1.0.0 with 1.1.0 at the source, the
real application shows the upgrade chip as a button (invocable through UI Automation); invoking it runs the same
flow as the card menu's Upgrade item - the release notes window opens and the four managed folders are on disk.
This scenario is tested by `windows@UpgradeChip_Click_SyncsManagedFoldersAndShowsReleaseNotes`, covering
`AgentControl-System-UpgradeFromChip`.

**AgentControl_Appearance_ChoosingLightThenDarkReThemesWithoutRestart**: In the real application, Settings'
Appearance picker is set to Light and saved, and the main window's app bar background (measured from the pixels of
a screenshot of the window) turns light without a restart and the file holds `"Theme": "Light"`; then Dark is
chosen and saved and the app bar turns dark. The test never changes the operating-system theme (it chooses
explicit themes, not the system default). This scenario is tested by
`windows@SettingsWindow_ChooseLightThenDark_ReThemesMainWindowWithoutRestart`, covering
`AgentControl-System-Appearance`. A second scenario shows that Settings has an Appearance heading with the Theme
picker under it, above the Tools heading and the git setting, tested by
`windows@SettingsWindow_AppearanceIsItsOwnSectionAboveTools`, also covering `AgentControl-System-Appearance`.

**AgentControl_KeepShellOpen_SettingIsOfferedSavedAndGovernsTheLaunchedShell**: In the real application, a settings
file without the `KeepShellOpen` value (as an older version wrote it) shows Settings' "Keep the shell open after the
agent tool exits" checkbox checked (the default is on); clearing it and saving writes `"KeepShellOpen": false` to the
file, and checking it again and saving writes `true`. A launch with the choice cleared runs the arg-logger stub as the
agent tool in a shell that ends together with it: the stub records its invocation and then no process launched by the
test context is left running. These scenarios are tested by
`windows@SettingsWindow_KeepShellOpenCheckBox_DefaultsOnClearedAndSavedIsPersisted` and
`windows@LaunchButton_Click_KeepShellOpenOff_ShellEndsWhenAgentToolExits`, covering
`AgentControl-System-KeepShellOpen`. The opposite case, a shell that stays open, is not run end to end because a test
cannot leave an interactive shell window running on the machine it runs on; the arguments that keep the shell open
are verified by the `AgentToolLauncher` unit and subsystem tests, and a launch through the card with the setting on
by the `RepoCardViewModel` tests, none of which start a process. Every other end-to-end test writes the setting as
cleared (`TestSettingsWriter`), so the shell it launches ends by itself and no console window outlives a test; the
end-to-end cleanup of a launched shell is only a short safety net for a shell that is still running after a failure.

**AgentControl_RepoGroups_MoveToNewExistingAndOutOfGroup**: In the real application a repo is moved to a new group
through the card's "..." menu (Move to group, then New group...), a name is typed into the prompt and confirmed,
and a header named after the group, counting one repo and expanded, appears with the repo under it. In a second
run a repo is moved to an existing group through the same submenu: that section now counts both repos and the
section the repo left is gone. In a third run "Remove from group" takes the only grouped repo out of its group
and the list is flat again, without any header. Renaming and removing a group from its header is not exercised
end to end (see the Verification Approach). This scenario is tested by
`windows@CardMenu_MoveToNewGroup_ShowsGroupHeaderAndStoresInSettingsOnly`,
`windows@CardMenu_MoveToExistingGroup_JoinsThatSectionAndStoresInSettingsOnly` and
`windows@CardMenu_RemoveFromGroup_ReturnsRepoToUngroupedAndRemovesTheHeader`, covering
`AgentControl-System-RepoGroups`.

**AgentControl_RepoGroupSections_FavoritesThenGroupsInTheUsersOrderThenUngrouped**: With one favorite, repos in two
groups and one repo in no group, the real application lists the sections in the order Favorites, then the groups
alphabetically (no group order has been stored yet), then the repos in no group, with each repo under its section (a
favorite only under Favorites); after the last repo has been taken out of its group no section header is left; and,
with the groups Alpha and Beta and a repo in no group, choosing Move down in the Alpha header's menu lists Beta, then
Alpha, then Ungrouped - the user's own order - also after a restart. This scenario is tested by
`windows@RepoList_FavoritesAndGroups_SectionsAreFavoritesThenGroupsAlphabeticallyThenUngrouped`,
`windows@CardMenu_RemoveFromGroup_ReturnsRepoToUngroupedAndRemovesTheHeader` and
`windows@GroupHeaderMenu_MoveDown_ReordersGroupsAndKeepsOrderAfterRestart`, covering
`AgentControl-System-RepoGroupSections`.

**AgentControl_RepoGroupCollapseRemembered_CollapsedSectionStaysCollapsedAfterRestart**: Clicking a section header
in the real application collapses the section (its repos leave the list) and stores the choice; after the
application is closed and started again the section is still collapsed, and clicking the header expands it. This
scenario is tested by `windows@GroupHeaderToggleButton_Click_CollapsesSectionAndRemembersItAfterRestart`, covering
`AgentControl-System-RepoGroupCollapseRemembered`.

**AgentControl_RepoGroupFilter_FilterFindsRepoInCollapsedGroup**: Settings put the seeded repo in a group that is
remembered as collapsed: its header is shown collapsed and only the other repo is listed; typing the seeded repo's
path in the filter box lists that repo (the filter expands the group) and nothing else, and clearing the filter
collapses the group again. This scenario is tested by
`windows@FilterTextBox_RepoInCollapsedGroup_IsFoundByFilterAndHiddenAgainAfterwards`, covering
`AgentControl-System-RepoGroupFilter`.

**AgentControl_RepoGroupStatusSummary_CollapsedGroupShowsWhatNeedsAttention**: Settings put the seeded repo, pinned to
`1.0.0` of a package whose `1.1.0` is published at the configured source, and a repo whose folder does not exist into a
group that is remembered as collapsed; once the background upgrade check has run, the group's header is named `Work, 2
repos, collapsed, 1 repo has an upgrade available, 1 repo has a problem`, no repo is listed, the upgrade and problem
chips are found by automation id with the sentences `1 repo has an upgrade available` and `1 repo has a problem` as
their names (the same text as their tooltips), and no committed agent files chip is shown. Committed agent files are not
exercised end to end (the UI tests run git through the argument-logging stub); they are verified at the unit level. This
scenario is tested by `windows@GroupHeader_CollapsedGroupNeedingAttention_ShowsStatusSummaryChips`, covering
`AgentControl-System-RepoGroupStatusSummary`.

**AgentControl_RepoGroupStatusSummaryCurrent_SummaryFollowsRepoStateWhileOpen**: The seeded repo, in the expanded group
`Work`, is pinned to `1.0.0`, the only version published at the configured source; once the repos were read, the
header is named `Work, 1 repo, expanded` and no upgrade chip is shown. Version `1.1.0` is then published and the group
is refreshed through Refresh in the header's `...` menu; the header's name becomes `Work, 1 repo, expanded, 1 repo has
an upgrade available` and the upgrade chip is found by automation id with that sentence as its name. This scenario is
tested by `windows@GroupHeader_VersionPublishedWhileOpen_StatusSummaryShowsUpgrade`, covering
`AgentControl-System-RepoGroupStatusSummaryCurrent`.

**AgentControl_RepoGroupsSettingsOnly_GroupIsStoredInSettingsAndNeverInTheRepo**: After a repo is moved to a new
group, and in another run to an existing group, the group is found in the settings file and the repository folder
stays empty (nothing is written to the repository). This scenario is tested by
`windows@CardMenu_MoveToNewGroup_ShowsGroupHeaderAndStoresInSettingsOnly` and
`windows@CardMenu_MoveToExistingGroup_JoinsThatSectionAndStoresInSettingsOnly`, covering
`AgentControl-System-RepoGroupsSettingsOnly`.

**AgentControl_GroupColor_HeaderMenuColorsTheHeaderAndStoresInSettingsOnly**: In the real application, "Group
color..." in a user group's header menu opens the group palette; choosing a swatch shows the accent on the group's
header, named for assistive technology, and stores the color under the group's name in the settings file only. A
card color chosen from the first card's palette is stored in the settings file too, and the repository stays empty.
After the application is closed and started again the accent is still shown and the card's palette still names the
card's own color ("Card color: Red"), and "None" takes the group's color away again. This scenario is tested by
`windows@GroupHeaderMenu_GroupColor_ColorsHeaderStoresInSettingsOnlyAndKeepsItAfterRestart`, covering
`AgentControl-System-GroupColor`.
That the tiles of the group's repos without a color of their own take the group's color, that the accent is legible in
both themes and that the color follows a rename and is forgotten with the group are verified in the `LauncherUI`
subsystem (see the Verification Approach).

**AgentControl_GroupReorder_MenuAndDragReorderGroupsAndOrderSurvivesRestart**: With the test repo in the group Alpha, a
second repo in the group Beta and a third in no group, choosing "Move down" in the Alpha header's menu lists Alpha
after Beta, stores the order of the groups in the settings file, and the order is the same after the application is
closed and started again. In another run the Alpha header is dragged with the real mouse and dropped on the lower half
of the Beta header: Alpha is listed after Beta and is not collapsed by the drag. These scenarios are tested by
`windows@GroupHeaderMenu_MoveDown_ReordersGroupsAndKeepsOrderAfterRestart` and
`windows@RepoList_DragGroupHeaderBelowAnother_ReordersGroups`, covering `AgentControl-System-GroupReorder`. That
Favorites and Ungrouped keep their places and that reordering is off while the filter has text are verified in the
headless window tests of the `LauncherUI` subsystem.

**AgentControl_GroupReorder_DragHeaderHeldStillAtBottomEdge_ScrollsAndDropsBeyondTheFirstView**: In the published
application, with more collapsed groups than the window shows, the first group's header is dragged with the real mouse
to just above the list's bottom edge and the pointer is held perfectly still there for three seconds before the button
is released: the group is stored after every group whose header was in view when the drag started, and it is still
collapsed. The pointer is held in the list's bottom auto-scroll zone while the rows move under it, so the drop is never
a nest, whichever part of whichever header it ends over (the zone splits a header in halves). This scenario is tested by
`windows@RepoList_DragGroupHeaderHeldStillAtBottomEdge_ScrollsAndDropsBeyondTheFirstView`, covering
`AgentControl-System-GroupReorder`.

**AgentControl_NestedGroups_NewSubgroupListsGroupInsideParentAndKeepsTreeAfterRestart**: With the test repo in the
group Work and a second repo in no group, choosing "New subgroup..." in the Work header's menu opens the name prompt;
typing `Phase 1` and confirming lists a group `Phase 1` with no repos inside Work (its header says
`Phase 1, 0 repos, expanded, inside Work`), the hierarchy is found in the settings file and nothing is written into the
repository. After the application is closed and started again the same tree is listed. This scenario is tested by
`windows@GroupHeaderMenu_NewSubgroup_ListsGroupInsideParentStoresHierarchyInSettingsOnlyAndKeepsItAfterRestart`,
covering `AgentControl-System-NestedGroups`.

**AgentControl_NestedGroups_MoveIntoGroupAndMoveToTopLevelNestAndUnnestAndKeepTreeAfterRestart**: With the test repo in
the group Work and a second repo in the group Play (listed Play, then Work), choosing "Move into group" and then `Play`
in the Work header's menu lists Work inside Play (`Play, 2 repos, expanded` and
`Work, 1 repo, expanded, inside Play`), the settings file names Work as inside Play and nothing is written into the
repository. After the application is closed and started again the same tree is listed; choosing "Move into group" and
then "Move to top level" in the nested Work header's menu lists both groups at the top level again and the settings no
longer name Work as inside Play. This scenario is tested by
`windows@GroupHeaderMenu_MoveIntoGroupAndMoveToTopLevel_NestsItThenMovesItBackAndKeepsTreeAfterRestart`, covering
`AgentControl-System-NestedGroups`.

**AgentControl_NestedGroups_MoveIntoNewGroupWrapsGroupAndOtherGroupJoinsItAndKeepsTreeAfterRestart**: With the same two
groups, choosing "Move into group" and then "New group..." in the Work header's menu opens the name prompt; typing
`DEMA` and confirming lists the group `DEMA` where Work was, with Work inside it (`Play, 1 repo, expanded`,
`DEMA, 1 repo, expanded`, `Work, 1 repo, expanded, inside DEMA`). Choosing "Move into group" and then `DEMA` in the
Play header's menu puts Play inside DEMA as well (`DEMA, 2 repos, expanded`), the settings file names both Work and
Play as inside DEMA and nothing is written into the repository. After the application is closed and started again the
same tree is listed. This scenario is tested by
`windows@GroupHeaderMenu_MoveIntoNewGroup_WrapsGroupInNewGroupInItsPlaceThenOtherGroupJoinsItAndKeepsTreeAfterRestart`,
covering `AgentControl-System-NestedGroups`.

**AgentControl_GroupMultiSelect_ShiftClickRangeAndCardClickSelectHeadersOnlyThenCardClickClearsThem**: With three
top-level groups, GroupA, GroupB and GroupC, each holding one repo, Ctrl+click on the GroupA header and Shift+click on
the GroupC header select the three headers (none of the repos between them, no group collapsed); a plain click on a
repo card then selects that card alone and no header stays selected. This scenario is tested by
`windows@GroupHeaders_ShiftClickRangeAndCardClick_SelectHeadersOnlyThenCardClickClearsThem`, covering
`AgentControl-System-GroupMultiSelect`.

**AgentControl_GroupMultiSelect_CtrlClickTwoThenMoveIntoNewGroupPutsBothUnderTheNewGroupInDisplayOrderAndKeepsTreeAfterRestart**:
With the groups Play and Work, Ctrl+click on the Work header and then on the Play header selects both (listed in list
order, neither collapsed). Choosing "Move into group" in the Work header's menu - its text reads "Move 2 selected groups
into group" - and then "New group..." opens the name prompt; typing `DEMA` and confirming lists the group `DEMA` where
Play, the first of the two, was, with Play and Work inside it (`DEMA, 2 repos, expanded`,
`Play, 1 repo, expanded, inside DEMA`, `Work, 1 repo, expanded, inside DEMA`). The settings file names both as inside
DEMA and nothing is written into the repository. After the application is closed and started again the same tree is
listed. This scenario is tested by
`windows@GroupHeaders_CtrlClickTwoThenMoveIntoNewGroup_PutsBothUnderTheNewGroupInDisplayOrderAndKeepsTreeAfterRestart`,
covering `AgentControl-System-GroupMultiSelect`. That the selected headers are drawn in both themes and exposed to
assistive technology, that the targets and "Move to top level" are valid for every selected group, that a selected
group inside another moves with it and that a drag of a selected header carries all of them are verified in the
headless window tests of the LauncherUI subsystem.

**AgentControl_NestedGroups_DragGroupHeaderOntoMiddleOfAnotherNestsIt**: With the same two groups, the Work header is
dragged with the real mouse and dropped on the middle of the Play header: Work is listed inside Play and the settings
file names Work as inside Play. This scenario is tested by
`windows@RepoList_DragGroupHeaderOntoMiddleOfAnother_NestsItInside`, covering `AgentControl-System-NestedGroups`. That
the headers are indented by depth, that the other two zones of a header (above and below) reorder and un-nest a
dragged group, that collapsing a nested group hides what is inside it, that moving a group among its siblings keeps
the others in place and that a drop onto a group inside the dragged group is refused are verified in the headless
window tests of the `LauncherUI` subsystem.

**AgentControl_RepoMultiSelect_SelectSeveralCardsAndDeleteRemovesOnlyTheSelectedRepos**: With three repos in no group,
the repo list reports through UI Automation that several items can be selected. Selecting the first repo and adding the
third to the selection marks exactly those two items as selected and the second as not. Pressing the Delete key asks one
question that says two repos go; answering No changes nothing (three cards are still listed), and after pressing Delete
again and answering Yes only the second repo is listed, the settings file no longer names the first, and the folders of
the two removed repos are still on disk. This scenario is tested by
`windows@RepoList_SelectSeveralCardsAndPressDelete_ConfirmsOnceAndRemovesOnlyTheSelectedRepos`, covering
`AgentControl-System-RepoMultiSelect` and `AgentControl-System-RepoMultiSelectActions` (the removal).

**AgentControl_RepoMultiSelect_CtrlClickShiftClickAndCtrlASelectCardsInListOrderNeverHeadersOrHiddenCards**: With two
repos in the group Work, one in no group and one in the collapsed group Hidden (the list shows the headers Hidden,
Work and Ungrouped and three cards), the real mouse and keyboard are used on the window: a click selects only the
clicked card, Ctrl+click on a second card adds it (the card between them stays unselected), Ctrl+click on the first
card takes it out again, and a click followed by Shift+click on a card in another group selects the whole range of
cards in list order, the "Ungrouped" header between them not selected. After a click on the middle card, Ctrl+A selects
every shown card and no header, and Delete asks a question that says three repos go - not four, as the card in the
collapsed group is not shown - which is answered No. This scenario is tested by
`windows@RepoList_CtrlClickShiftClickAndCtrlA_SelectCardsInListOrderNeverHeadersOrHiddenCards`, covering
`AgentControl-System-RepoMultiSelect`.

**AgentControl_RepoMultiSelectActions_CardMenuRemovesAndMovesTheWholeSelection**: With three repos in no group, the
first and the third selected through UI Automation, the "..." menu of the first card offers "Remove 2 selected repos
from list"; choosing it asks one question that says two repos go and that nothing on disk is deleted, answering No
changes nothing (the same two cards are still selected), and choosing it again and answering Yes lists only the second
repo, the settings file no longer names the other two, and their folders are still on disk. In another run with a repo
in the group Work and two repos in no group (both selected), the menu offers "Move 2 selected repos to group";
choosing it and then `Work` lists a Work group of three repos, nothing ungrouped, the two moved cards still selected,
the group stored for all three repos in the settings file, and nothing written into a repository. These scenarios are
tested by `windows@CardMenu_RemoveOnSelectedCard_RemovesTheWholeSelectionAfterOneConfirmation` and
`windows@CardMenu_MoveToGroupOnSelectedCard_MovesAllSelectedCardsAndStoresInSettings`, covering
`AgentControl-System-RepoMultiSelectActions`.

**AgentControl_RepoMultiSelectActions_DragSelectedCardMovesAllSelectedCardsOntoTheGroupHeader**: With a repo in the
group Work and two repos in no group (both selected), one of the two selected cards is dragged with the real mouse and
dropped on the Work header: Work holds all three repos, nothing is left ungrouped and the group is stored for all
three. This scenario is tested by `windows@RepoList_DragSelectedCard_MovesAllSelectedCardsOntoTheGroupHeader`, covering
`AgentControl-System-RepoMultiSelectActions`. Dropping a selection between cards or on the Favorites section, and the
look of a selected card, are verified in the headless window tests of the `LauncherUI` subsystem.

**AgentControl_GroupSortByName_MenuSortsRepoCardsAndKeepsOrderAfterRestart**: With three repos in the group Work stored
in the order Charlie, Alpha, Bravo, choosing "Sort by name" in the Work header's menu lists the cards as Alpha, Bravo,
Charlie. After the application is closed and started again the cards are listed in that order. This scenario is tested
by `windows@GroupHeaderMenu_SortByName_ListsRepoCardsInNameOrderAndKeepsItAfterRestart`, covering
`AgentControl-System-GroupSortByName`. That only the group's own repos are sorted, how names are compared and when the
item is unavailable are verified in the unit tests of `MainWindowViewModel` and the headless window tests of the
`LauncherUI` subsystem.

**AgentControl_GroupDelete_KeepContentsAndWithContentsAfterConfirmation**: With two repos in the group Work and a third
in no group (listed Alpha, Bravo, elsewhere), choosing "Delete group, keep contents" in the Work header's menu asks a
question that says the two repos stay in the list, ungrouped, and that nothing on disk or in any repository is changed;
answering No changes nothing (the Work header with two repos is still listed and the settings still name the group for
both repos), and confirming lists no group header and all three repos by name, the ungrouped repo first and the group's
two repos after it, and the settings no longer name the group. In another run with the groups Outer, Work inside it
and Sub inside Work, one repo in each, deleting Work keeping its contents (the question says one subgroup moves) lists
Outer with its three repos and Sub inside Outer, no Work any more, and the settings keep Sub inside Outer and no longer
name Work. With the first settings, choosing "Delete group and its contents" asks a question that says two repos go and
that nothing on disk or in any repository is deleted; answering No changes nothing, and confirming lists only the
third repo, the settings file no longer names the group, and the two repo folders are still on disk. These scenarios
are tested by `windows@GroupHeaderMenu_DeleteGroupKeepContents_RemovesTheHeaderAndKeepsAllRepos`,
`windows@GroupHeaderMenu_DeleteNestedGroupKeepContents_RepoStaysInParentAndSubgroupMovesToParent` and
`windows@GroupHeaderMenu_DeleteGroupAndItsContents_RemovesGroupAndReposFromTheListAndKeepsFoldersOnDisk`, covering
`AgentControl-System-GroupDelete`. That favorites are handled, where a subgroup lands among the siblings of the
deleted group, and the other wordings of the confirmations are verified in the unit tests of `MainWindowViewModel` and
`RepoGroupHierarchy` and the headless window tests of the `LauncherUI` subsystem.

**AgentControl_ListChangesKept_FavoriteCollapseColorsAndGroupOrderAreKept**: The favorite star, a section's
collapse, a card color, a group color and the order of the groups are each changed in the real application and found
in the settings file. The collapse, the card color, the group color and the group order are also still there after a
restart. That a change which cannot be saved changes nothing and is reported is verified in the `LauncherUI`
subsystem and unit tests, because a failing save cannot be provoked through the published application. This scenario
is tested by `windows@FavoriteToggleButton_ToggledOnThenOff_MovesRepoBetweenSectionsAndStoresChoice`,
`windows@GroupHeaderToggleButton_Click_CollapsesSectionAndRemembersItAfterRestart`,
`windows@CardMenu_CardColor_ChooseSwatchStoresColorInSettingsOnly`,
`windows@GroupHeaderMenu_GroupColor_ColorsHeaderStoresInSettingsOnlyAndKeepsItAfterRestart` and
`windows@GroupHeaderMenu_MoveDown_ReordersGroupsAndKeepsOrderAfterRestart`, covering
`AgentControl-System-ListChangesKept`.

**AgentControl_Favorites_ToggleStarMovesRepoBetweenSections**: In the real application, with one repo in a
group and one in none, the first card's star (accessible name "Favorite") is toggled on: a Favorites section
holding one repo appears, the star reports "on" and the settings file holds `"IsFavorite": true`; toggling it off
removes the Favorites section, the star reports "off" and the file no longer has the favorite. This scenario is
tested by `windows@FavoriteToggleButton_ToggledOnThenOff_MovesRepoBetweenSectionsAndStoresChoice`, covering
`AgentControl-System-Favorites`. (Real pointer and key input on the star are tested in the headless window, see the
LauncherUI verification.)

**AgentControl_MissingRepoRecheck_CheckAgainFindsTheFolder**: In the real application a repo whose folder does not
exist shows the "Folder missing" badge, its card menu offers "Check again" enabled, and after the folder is
created, choosing it clears the badge. This scenario is tested by
`windows@RefreshMenuItem_MissingFolder_IsEnabledAsCheckAgain_AndFindsFolderOnceBack`, covering
`AgentControl-System-MissingRepoRecheck`.

**AgentControl_DialogKeyboard_KeyboardStaysInsideTheDialog**: In the real application, with the Settings window
and then the About window open over the main window, a real mouse click on a main-window button opens nothing,
typed keys do not change the main window's filter box, and Tab and Shift+Tab go all the way round without the
keyboard focus leaving the dialog; the Select Package dialog opened from a repo card starts with the keyboard focus
on its first control, keeps Tab and Shift+Tab inside, and is canceled by Escape (pinning nothing) with the focus
handed back to the main window. This scenario is tested by
`windows@SettingsWindow_Opened_ClicksAndKeysOnMainWindowDoNotReachIt`,
`windows@AboutWindow_Opened_ClicksAndKeysOnMainWindowDoNotReachIt` and
`windows@SelectPackageWindow_Opened_FocusStartsInsideTabCyclesAndEscapeCancels`, covering
`AgentControl-System-DialogKeyboard`. The focus ring is not claimed end to end (see the Verification Approach).

**AgentControl_DialogModal_SettingsAndAboutDisableTheMainWindowUntilTheyClose**: In the real application, while the
Settings window is open the operating system has disabled the main window behind it (read from the main window's own
window handle) and saving enables it again; while About is open the main window is disabled and About itself is
enabled, and closing About enables the main window again and hands it the focus; and with either dialog open a real
click on the main window does not reach it. This scenario is tested by
`windows@SettingsWindow_Opened_MainWindowBehindItIsDisabledUntilItCloses`,
`windows@SettingsWindow_Opened_ClicksAndKeysOnMainWindowDoNotReachIt`,
`windows@AboutWindow_Opened_MainWindowIsDisabledUntilItCloses_AndRegainsFocus` and
`windows@AboutWindow_Opened_ClicksAndKeysOnMainWindowDoNotReachIt`, covering `AgentControl-System-DialogModal`.
The other dialogs are verified in the headless windows of the `LauncherUI` subsystem.

**AgentControl_UpToDateCue_CheckMarkOnlyWhenPinnedPackageIsNewest**: In the real application a repo pinned to the
only version of a package shows the "Agent files are up to date" check mark in its package chip; with a newer version
at the source the upgrade badge appears and the check mark does not. This scenario is tested by
`windows@UpToDateCue_ShownOnlyForPinnedPackageThatIsUpToDate`, covering `AgentControl-System-RecentRepos`.

**AgentControl_CardColor_PaletteOffersEveryColorAndAutomaticClearsTheChoice**: In the real application the card's
"..." menu item "Card color..." opens the palette pop-up, which offers a swatch for every palette color, each by its
name, and Automatic; invoking the Teal swatch stores `"CardColor": "Teal"` in the settings file, and choosing
Automatic clears the stored choice again. This scenario is tested by
`windows@CardMenu_CardColor_ChooseSwatchStoresColorInSettingsOnly` and
`windows@CardMenu_CardColor_PaletteOffersEveryColorAndAutomaticClearsTheChoice`, covering
`AgentControl-System-CardColor`. The legibility of the letters on every palette color is verified in the
`LauncherUI` subsystem tests.

**AgentControl_CardColorKeepsStatus_StatusAccentIsUnchangedByTheChosenColor**: In both card-color scenarios the
card's status accent bar keeps its accessible status text before and after the color is chosen and after Automatic is
chosen. This scenario is tested by `windows@CardMenu_CardColor_ChooseSwatchStoresColorInSettingsOnly` and
`windows@CardMenu_CardColor_PaletteOffersEveryColorAndAutomaticClearsTheChoice`, covering
`AgentControl-System-CardColorKeepsStatus`.

**AgentControl_CardColorSettingsOnly_ColorIsStoredInSettingsAndNeverInTheRepo**: After the Teal swatch is invoked the
color is found in the settings file and the repository folder stays empty. This scenario is tested by
`windows@CardMenu_CardColor_ChooseSwatchStoresColorInSettingsOnly`, covering
`AgentControl-System-CardColorSettingsOnly`.

**AgentControl_AddSourceMenu_OffersTheSourceTypesWithIconAndDescription**: In the real application the Settings
window's one Add button opens a menu with the zip-package folder, NuGet-package folder and NuGet-package server
types, each with an icon and a description, and a Git repository item that titles itself "Git repository", carries
the Git icon (the test finds its AutomationId `AddGitSourceButton` and its title in the UI Automation tree; the
icon is a drawn glyph that is not read back) and, when invoked, opens the source editor in Git mode, with the
defaults of that editor in place. This scenario is tested by
`windows@SettingsWindow_AddMenu_OffersAllFourSourceTypesWithIconAndDescription` (all four types, with their icons and
descriptions, and the empty-list text naming them) and
`windows@SettingsWindow_AddGitRepositoryViaDialog_TestsConnectionListsTagsAndPersistsIt` (the Git item and its
editor), covering `AgentControl-System-AddSourceMenu`.

**AgentControl_AppearanceAtStartup_SavedThemeIsInEffectFromTheFirstWindow**: The application is launched with Light,
and in another run Dark, already saved in its settings: the main window's app bar has the theme's brightness before
anything is changed, Settings offers the saved theme as the current choice, and the start did not overwrite the
saved choice. The operating-system theme is never changed. This scenario is tested by
`windows@MainWindow_LaunchWithPersistedLightTheme_AppliesLightFromStartup` and
`windows@MainWindow_LaunchWithPersistedDarkTheme_AppliesDarkFromStartup`, covering
`AgentControl-System-AppearanceAtStartup` (and the `Program` unit requirement
`AgentControl-Program-StartupTheme`).

**AgentControl_WindowsLegible_EveryWindowIsLegibleInBothThemes**: With the theme seeded in the settings file, each
window of the application is opened in the real application - the main window, Settings, the source editor, About,
the group-name prompt, the confirmation, the message box, the package picker, the release notes window and the
sign-in prompt - and the pixels of a screenshot show that the backdrop behind a text of the window has the
brightness of the theme (light in the light theme, dark in the dark theme) and that the text contrasts with it by at
least 4.5:1. The contrast of every control state and the keyboard focus ring are not measured. This scenario is
tested by `windows@MainSettingsSourceEditorAndAbout_LightTheme_RenderLegibly`,
`windows@MainSettingsSourceEditorAndAbout_DarkTheme_RenderLegibly`,
`windows@GroupNameConfirmationAndMessageBox_LightTheme_RenderLegibly`,
`windows@GroupNameConfirmationAndMessageBox_DarkTheme_RenderLegibly`,
`windows@SelectPackageAndReleaseNotes_LightTheme_RenderLegibly`,
`windows@SelectPackageAndReleaseNotes_DarkTheme_RenderLegibly`,
`windows@CredentialPrompt_LightTheme_RendersLegibly` and `windows@CredentialPrompt_DarkTheme_RendersLegibly`,
covering `AgentControl-System-WindowsLegible`. The 3:1 contrast of the status bars and the favorite star, which its
child requirement adds, is verified in the `LauncherUI` subsystem tests only.

**AgentControl_GitSources_AddedInSettingsAndChosenInSelectPackage**: In the published application, against a real local
bare Git repository whose tags include `release/1.0.0` and `release/1.1.0` and two that are not versions (git isolated
from the user's configuration and credential helpers, no network): the Add menu's Git repository item opens the editor
in Git mode with the tag pattern `v{version}` in place; with an alias, the repository path and the pattern
`release/{version}` entered, Test connection reports "Connection OK" with the newest version, the summary "2 of 4 tags
match the pattern." and a list holding the two version tags (and not the others); Save and then Save in Settings write
a source of type `Git` with the address, the pattern and the package name (the alias) to the settings file. In a second
run a pattern whose capitalization differs ("Release/{version}") gives "No matching tags" with a hint that names a real
tag (`release/1.0.0`) and says the fixed parts are case-sensitive, no preview list is shown, and correcting the pattern
makes the same test succeed. In a third run, with the Git source preconfigured, a never-pinned repo is offered Select
Package... (and not Change package...); choosing the package and version 1.0.0 applies the tag's files,
opens its release
notes and writes a pin holding the package, version and the files identity (no source and no commit), and the
card shows the package and version, the alias and (as drawn ink beside the alias - the icon itself is decorative and
not in the UI Automation tree) the Git icon. This scenario is tested by
`windows@SettingsWindow_AddGitRepositoryViaDialog_TestsConnectionListsTagsAndPersistsIt`,
`windows@SettingsWindow_AddGitRepositoryWithWrongCasePattern_ShowsNoMatchingTagsThenSucceedsWhenFixed` and
`windows@SelectPackage_FromGitSource_PinsPackageAndFilesIdentityAndCardShowsGitSourceChip`, covering
`AgentControl-System-GitSources`, `AgentControl-System-GitSourceSetup` (the first two),
`AgentControl-System-GitSourceSelection` and `AgentControl-System-GitSourcePresentation` (the third). The tag that the
card shows in its tooltip is not read back end to end - the tooltip is not reliably
reachable through UI Automation - so `AgentControl-System-GitSourcePresentation` states only the Git origin (the icon
and the alias), and the tooltip is verified in the `LauncherUI` subsystem and unit tests.

**AgentControl_GitSourceSettings_AddressPatternAndSubfolderAreKeptAndNeverHoldACredential**: In the published
application the source added through the Settings dialogs is persisted with its address, tag pattern and package name
(the first scenario above), and an address that carries a password (`https://user:...@host/...`) is refused in the
Git source editor with an error that does not repeat the secret and the source cannot be saved; after leaving the
editor and saving the settings, the secret is in no file the application wrote. This scenario is tested by
`windows@SettingsWindow_AddGitRepositoryViaDialog_TestsConnectionListsTagsAndPersistsIt` and
`windows@SettingsWindow_AddGitRepositoryWithCredentialInAddress_IsRefusedAndNothingIsSaved`, covering
`AgentControl-System-GitSourceSettings`.

**AgentControl_GitSourceSafety_HostileRepositoryAndHostileUserConfigurationRunAndEscapeNothing**: The tests of
`GitSourceSafetyTests.cs` run the published application with the real git against a real local bare Git repository
(built by `GitFixtureRepository.cs`, isolated from the developer's global and system configuration and credential
helpers, no network), through the same windows a user uses. They cover the following requirements.

- `AgentControl-System-GitSourceSafety` (no code from the repository, the remote or the user's configuration): the
  user's global git configuration is replaced by one that would run a post-checkout hook for every new repository (a
  template directory and a global hooks path) and a `pwn` filter program for every file whose attributes select it
  (and asks for line-ending conversion); a control first shows that a plain `git checkout` of the package's tag under
  that configuration really runs both, and the test is skipped when it cannot be shown. Choosing the package in Select
  Package then applies it normally, neither the hook nor the filter ran (the markers they would write do not exist) and
  the delivered files hold exactly the bytes of the commit - carriage returns and an identifier the attributes would
  have expanded are untouched. A tag whose layout holds a submodule is refused (below). This part is tested by
  `windows@SelectPackage_FromGitRepositoryUnderHostileUserConfiguration_RunsNoCodeAndAppliesRawBytes` and
  `windows@SelectPackage_FromGitRepositoryWithSubmoduleInLayout_IsRefusedAndWritesNothing`.
- `AgentControl-System-GitSourceTransport`: an address that asks git to run a program (`ext::sh -c "..."`) is refused
  by the Git source editor - the error is shown, the source cannot be saved - and the program is never run (its marker
  file does not exist). Git's own refusal of a transport other than the one of the address is verified in the
  `GitIntegration` subsystem tests. This part is tested by
  `windows@SettingsWindow_AddGitRepositoryWithRemoteHelperAddress_IsRefusedAndRunsNothing`.
- `AgentControl-System-GitSourceLayoutOnly`: the repository of the first bullet also holds a `README.md` and a `docs`
  folder; after the package is applied the repo holds neither, nor a `.git` folder - only the package layout. This part
  is tested by `windows@SelectPackage_FromGitRepositoryUnderHostileUserConfiguration_RunsNoCodeAndAppliesRawBytes` and
  `windows@SelectPackage_FromGitSource_PinsPackageAndFilesIdentityAndCardShowsGitSourceChip`.
- `AgentControl-System-GitSourceRefusesLinks` and `AgentControl-System-GitSourceRefusesCollisions`: a tag whose layout
  holds a symbolic link in a managed folder (staged without creating a link on disk, which needs no privilege), a
  submodule, or two files whose names differ only in letter case is chosen in Select Package; a message explains that
  the package holds "a symbolic link", "a submodule" or names that "differ only in letter case", the repo gets no
  files, no pin and no release notes, nothing of the tag (no folder named by its commit, no temporary folder) is left in
  the application's cache, and nothing is written outside the repo and the configuration folder. This part is tested by
  `windows@SelectPackage_FromGitRepositoryWithLinkInLayout_IsRefusedAndWritesNothing`,
  `windows@SelectPackage_FromGitRepositoryWithSubmoduleInLayout_IsRefusedAndWritesNothing` and
  `windows@SelectPackage_FromGitRepositoryWithCaseCollidingNames_IsRefusedAndWritesNothing`.

**AgentControl_GitSignIn_ThroughAPrivateGitServerAndTheUsersOwnHelper**: The tests of `GitSignInTests.cs` run the
published application with the real git against a private Git server of the test (`GitHttpsServer.cs`, shared with the
`GitIntegration` subsystem tests: Kestrel on a loopback port, TLS with a throw-away self-signed certificate, the smart
HTTP protocol served by the real `git upload-pack`, and a 401 for every request without the right HTTP Basic
credentials). The user's own sign-in is replaced by a credential helper in an isolated global git configuration
(certificate checks off there, because the certificate is self-signed) that behaves like Git Credential Manager: it
supplies the credential only when it may show its sign-in UI, that is when `GCM_INTERACTIVE` is not `never`, and it
logs `asked` when it was asked and could not prompt and `prompted` when it supplied the credential. The tests assert on
that log, on what the server received and on what the card and the editor show; no real credential store and no
network are involved. This part is the only evidence of sign-in behavior against a server that really asks for one.
Git Credential Manager's own dialog (whether it can be shown from a hidden-console process) is not exercised: that is
a manual check on a machine with a private https repository.

- `AgentControl-System-GitSignInBackgroundNeverPrompts`: a repo whose package a Git source at the private server
  supplies (the card remembers that source); the
  application's background check at start-up asks git, git asks the helper, which may not prompt (`asked`, never
  `prompted`), the server receives only anonymous requests and no signed-in one, the card shows the red "Sign-in
  needed" chip, and no sign-in dialog opens. This part is tested by
  `windows@RepoCard_PinnedToPrivateGitRepository_BackgroundCheckNeverPromptsAndReportsSignInNeeded`.
- `AgentControl-System-GitSignIn`: on that card the user chooses Refresh (work the user started): the helper is now
  allowed to prompt and supplies the credential (`prompted`), the server receives a signed-in request, the "Sign-in
  needed" chip goes away, the check completes (the newer version is offered) and the password is in no file the
  application wrote; and in the Git source editor, Test connection to the private repository lets the helper prompt,
  reports "Connection OK" and shows the summary "2 of 4 tags match the pattern.". Select Package and Change package
  start user-started work in the same way and are verified at the `LauncherUI` subsystem and unit levels (the card
  hands the same user-started options to every one of them). This part is tested by
  `windows@RepoCard_PrivateGitRepositoryNeedingSignIn_RefreshMayPromptAndThenSignsIn` and
  `windows@SettingsWindow_TestConnectionToPrivateGitRepository_MaySignInAndListsTheTags`.

**AgentControl_CleanRepo_CardMenuAsksFirstThenRemovesUntrackedAndIgnoredFilesOnly**: In the published application with
the real git, a clone has an uncommitted change to a tracked file, an untracked file and an ignored folder. The card
menu's Clean... shows a confirmation that says it cannot be undone and lists the untracked file and the ignored folder;
No removes nothing; Clean... again and Yes remove the untracked file and the ignored folder, the tracked file keeps its
uncommitted change and the card shows no error badge. This scenario is tested by
`windows@CleanMenuItem_ConfirmationThenRemovesUntrackedAndIgnoredFilesOnly`, covering `AgentControl-System-CleanRepo`.
The dry run's details (nested repositories, a repo whose dry run failed) and the clean of several selected cards are
verified at the `GitIntegration` and `LauncherUI` subsystem and unit levels.

**AgentControl_PullAllGroup_PullsTheRepoThatIsBehindAndSkipsTheOneWithUncommittedChanges**: In the published application
with the real git, two clones of a local bare repository are in the group "Work", the remote then receives a commit, and
the second clone has an untracked file. The group header's menu > Pull all ends with a summary that says "Pulled 1",
"skipped 1" and "Uncommitted changes."; the first clone has the pushed commit, the second keeps its untracked file and
does not have the commit, and exactly one card shows a skipped badge named "Skipped: Uncommitted changes." and none an
error badge. This scenario is tested by `windows@GroupPullAllMenuItem_PullsBehindRepoAndSkipsDirtyRepoWithReasonBadge`,
covering `AgentControl-System-PullAllGroup` and, for the skipped badge named with its reason,
`AgentControl-System-RepoCardStatusBadges`. The other skip reasons, Cancel and the busy and failed badges (with the
fixed card height) are verified at the `LauncherUI` subsystem and unit levels.

**AgentControl_RefreshAllGroup_VersionPublishedAfterLaunchIsOffered**: In the published application, a repo in the group
"Work" is pinned to version 1.0.0 of a package from a local zip folder, the only version there at launch; once the cards
were read, version 1.1.0 is published to the folder, and the group header's menu > Refresh is chosen. The card's upgrade
chip then shows "1.1.0" - the listing cached at launch (kept for five minutes) was not reused - the card shows no error
badge, and no summary dialog opens because every repo was refreshed. This scenario is tested by
`windows@GroupRefreshMenuItem_VersionPublishedAfterLaunch_ShowsUpgradeChip`, covering
`AgentControl-System-RefreshAllGroup` and `AgentControl-System-FreshPackageListings` (a version published while the
application is open is offered after a refresh; the listing's expiry, the periodic re-check and the fresh read of Select
Package are verified at the `AgentPackageManagement` and `LauncherUI` levels). That each source is read once for the
whole group, the skipped, failed and canceled repos and the summary are verified at the `LauncherUI` subsystem and unit
levels.

**AgentControl_SwitchBranchGroup_SwitchesTheReposThatHaveTheBranch**: In the published application with the real git,
four clones of a local bare repository are in the group "Work"; the third is cloned before a branch `feature` is pushed,
so it does not know it, while the others know it (as `origin/feature`) and the fourth has an untracked file. Choosing
the group header's menu > Switch branch..., typing `feature` in the dialog's filter and Switch asks "Switch 2
repositories to 'feature' and skip 2?" naming the third and "1 has uncommitted changes: fourth."; after Switch in that
question the summary says "Switched 2 to 'feature'", "skipped 2", "No branch 'feature' in this repository." and
"Uncommitted changes."; git then reports the first two clones on `feature` (with its file) and the third and the fourth
on `main`, the fourth with its untracked file untouched and without the branch's file, exactly two cards show a skipped
badge, named "Skipped: No branch 'feature' in this repository." and "Skipped: Uncommitted changes.", and no card shows
an error. This scenario is tested by
`windows@GroupSwitchBranchMenuItem_BranchOnlySomeReposHave_AsksThenSwitchesThemAndSkipsTheRest`, covering
`AgentControl-System-SwitchBranchGroup`. The fetch, the remaining skip reasons, Cancel and the single reading of the
package sources are verified at the `GitIntegration` and `LauncherUI` subsystem and unit levels.

**AgentControl_AgentToolArgumentsAndLaunchProfiles_LaunchWithTheChosenProfileStoredInSettingsOnly**: Launch profiles,
the only way to choose what a launch runs, are verified end to end in two ways. In the published application, the
settings every UI test seeds hold a custom-command launch profile running the arg-logger stub as the default, and a
second launch profile "Review" running the stub with the marker argument `--profile-marker`; choosing it in the card's
Launch drop-down (`LaunchProfileMenuButton`, entry `LaunchWithProfileItem` "Review") starts the stub with both its own
and the profile's argument, the shell ends with it, and the settings file gains no per-repo launch profile. This part is
tested by `windows@LaunchProfileMenuButton_ChooseProfile_LaunchesOnceWithItsArgumentsAndKeepsDefault`, covering
`AgentControl-System-LaunchOnceWithProfile`, `AgentControl-System-AgentToolArguments` and
`AgentControl-System-LaunchProfilesSettingsOnly`. The remaining behaviors are verified on the real windows under the
headless platform, with a recording process starter: Settings offers only the default launch profile picker (the
profiles, no agent tool, custom command or arguments of its own) beside "Profiles..."
(`SettingsWindow_ToolsRows_LaunchProfileRowOnly`, covering `AgentControl-System-LaunchProfiles`); the editor's
Arguments box shows the help of the profile's tool, following the tool, and the last profile cannot be removed, the
Remove button saying why (`LaunchProfilesWindow_ArgumentsHelpAndLastProfile_FollowToolAndExplainRemove`, covering
`AgentControl-System-AgentToolArgumentsHelp` and `AgentControl-System-AtLeastOneLaunchProfile`); the Launch button
launches the default profile's tool with its arguments (`MainWindow_LaunchButton_AppendsArgumentsOfDefaultProfile`,
covering `AgentControl-System-AgentToolArguments`); the "Profiles..." editor of settings that held no profile starts
with the GitHub Copilot CLI profile and adds a profile that the default picker then offers beside it
(`SettingsWindow_ManageLaunchProfiles_EditorAddsProfile`, covering `AgentControl-System-LaunchProfiles` and
`AgentControl-System-AtLeastOneLaunchProfile`); the card's and the group header's "Default launch profile" menus list
Inherit and then only the profiles and set the repo's and the group's default, which the Launch button then uses and
names, with nothing written into the repository (`MainWindow_CardDefaultLaunchProfileMenu_SetsRepoDefault`,
`MainWindow_GroupDefaultLaunchProfileMenu_SetsGroupDefault`, covering `AgentControl-System-DefaultLaunchProfile` and
`AgentControl-System-LaunchProfilesSettingsOnly`); and the drop-down lists only the profiles and launches once without
changing the default (`MainWindow_LaunchProfileMenu_ChoiceLaunchesOnceAndKeepsDefault`, covering
`AgentControl-System-LaunchOnceWithProfile`). The first-run migration - settings written before launch profiles
existed becoming one profile named after the stored tool, chosen as the default, once - is exercised end to end in the
published application: a `settings.json` in the released version's format (`AgentTool` as the number `3`, the custom
tool, and `CustomAgentCommand` running the arg-logger stub with its marker argument, with no `LaunchProfiles` or
`DefaultLaunchProfileId`) is seeded, the card's Launch button starts the stub with exactly its marker argument, and the
Settings default launch profile picker (`DefaultLaunchProfileComboBox`) offers one profile, "Custom command", as the
choice. This is tested by
`windows@ReleasedFormatSettings_LaunchAndOpenSettings_RunsCustomCommandAndPickerShowsMigratedProfile`; that the
migration happens once and the stored agent tool values are not written again is verified by the `Settings` subsystem
test `Settings_LaunchProfileMigration_LegacyAgentToolBecomesOneProfileOnce`. Both cover
`AgentControl-System-LaunchProfileMigration`. The resolution order (repo, nearest group, Settings default) and the
repair of removed profiles are verified at the `Settings` subsystem and unit levels. **Known gap:** no FlaUI test edits,
reorders or removes profiles in the published application, or sets the Settings-level default and then removes that
profile; those behaviors, and `AgentControl-System-AtLeastOneLaunchProfile`, are evidenced only by the headless window
tests above and by the `LauncherUI` and `Settings` unit tests, which drive the same view models and windows with a
recording process starter.
