### RepoCardViewModel

![LauncherUI Structure](LauncherUIView.svg)

#### Purpose

`RepoCardViewModel` backs a single card in the main window's recent-repos list: it tracks the repo's pin, git status,
and upgrade availability, and drives Launch/Pull/Switch-branch/Upgrade/Select-Package/Favorite/Remove actions for that
repo. All business logic (upgrade detection, launch orchestration, pull-eligibility checks) is implemented here or
delegated to `GitClient`, `PackageSourceRegistry`, `PackageContentExtractor`, `RepoPinStore`, and `AgentToolLauncher`
rather than in any view code-behind, so this class is fully unit-testable without an Avalonia window, and every change
to the user's own settings entry (favorite, group, card color, launch time) is made through the owner (see *Changes go
through the owner* below). A repo's pin names no package source (sources and their aliases are each user's own
configuration), so every package-source operation is resolved from the user's own configured sources: they are asked
which offer the pinned package and version, and the one whose files have the identity the pin recorded supplies them
(see *Portable pins* below; `AgentControl-RepoCardViewModel-SourceAwareness`), and the card shows whether the source
that supplies the package requires signed packages (`AgentControl-RepoCardViewModel-SignatureIndicator`).

#### Data Model

**RepoPath**: `string` (derived from the shared `RecentRepo`) — Fixed for the card's lifetime.

**RepoName**: `string` (derived) — The repo's leaf folder name, used as the card's title
(`AgentControl-RepoCardViewModel-DisplayInfo`).

**IsMissing**: `bool` — `true` when the repo path no longer exists on disk; when `true`, every
other check/action short-circuits to its "unavailable" default rather than attempting a git/
filesystem operation against a nonexistent path (`AgentControl-RepoCardViewModel-MissingRepo`). The refresh
command is deliberately *not* disabled for a missing repo: it is the only in-app way to re-check once the folder
(a remounted drive, a restored clone) is back, so **RefreshMenuText** reads "Check again" and **RefreshTooltip**
"Check whether the folder is available again" while `IsMissing`, and "Refresh" / "Re-check this repo's branch,
chips, and upgrade status" otherwise; the other commands stay disabled
(`AgentControl-RepoCardViewModel-MissingRepoRecheck`). A refresh that finds the folder again clears `IsMissing`
and the actions become available again (`AgentControl-RepoCardViewModel-MissingRepoCleared`).

**IsFavorite**, **LastLaunchedUtc**, **PinnedPackageName**, **PinnedPackageVersion**, **SupplyingSource**: mirror the
corresponding fields on the shared `RecentRepo`/pin file (`AgentControl-RepoCardViewModel-Favorite`,
`AgentControl-RepoCardViewModel-DisplayInfo`). `IsFavorite` decides the section the card is listed in (Favorites, the
first one); `LastLaunchedUtc` only records when the repo was last launched - it no longer orders the list, which is in
the user's own order, but it still feeds the one-time seed of that order for an older settings file
(`AppSettings.EnsureRepoOrder`). `IsFavorite` is the *only* owner of the favorite state: the card's star is a
`ToggleButton` whose `IsChecked` binds to it two-way and the card has no favorite command. (An earlier design also bound
a command that toggled the property, so one click flipped the state twice - the toggle itself, then the command - and a
repo could neither be favorited nor unfavorited.) Setting it changes the shared record and raises `FavoriteChanged`
exactly once per change, but only after the owner saved the change (see *Changes go through the owner* below); the
owning `MainWindowViewModel` re-sections the list. `SupplyingSource` is the alias of the configured source that is known
to supply the pinned files on this machine, or `null`: a per-user cache kept in the user's settings
(`RecentRepo.PinnedSource`, a historical name), never in the pin file, because the pin names no source. It is set
whenever a source is resolved (the background check, the restore before launch) or a package is applied, cleared when
that source is no longer configured or when no source offers the package, and is where Select Package and Change package
start. The card also keeps, read from the pin by the background cheap read and after an apply (`ApplyPin`), the pin's
`ContentIdentity` (what a source's files are verified against) and `_pinLegacySource`, the `Source` an older version
recorded in the file (`RepoPin.LegacySource`: a read-time hint, never written back).

**Changes go through the owner** (`AgentControl-RepoCardViewModel-ChangeSavedBeforeApplied`): the constructor takes
an optional `commitChange` callback, `Func<RecentRepo, Action<RecentRepo>, bool>`. The card never assigns to its
`RecentRepo` directly: the private `CommitChange` hands the owner the entry and the assignment to make, and the
owner (`MainWindowViewModel.CommitRepoChange`) applies it to the live entry at once and has it saved in the background
(see the `MainWindowViewModel` design, *Background saving*), returning `true`; a failed background write is reported by
the owner and leaves the change in effect. The card then raises its change event and updates its derived properties
only when the callback returned `true`. An owner may refuse a change (return `false`); nothing changed then:
`IsFavorite` keeps its value (and raises `PropertyChanged` for it so the two-way bound star shows the real state
again), `MoveToGroup` and `SetCardColor` return `false`, and a launch is simply not stamped (`RecordLaunched` raises
no `LaunchRecorded`). Without a callback (a card built outside the main window, as in tests) the change is applied to
the entry directly. The assignments must be plain assignments of fixed values, because an owner may run them on a copy
of the entry as well.

**Launch seam**: the constructor also takes two optional parameters, `processStarter`
(`IAgentToolProcessStarter`) and `shellDetector` (`ShellDetector`), which default to the real
`AgentToolProcessStarter` and a real `ShellDetector`; `MainWindowViewModel` hands its own (also optional, `null`
meaning the real ones) to every card it creates. They exist so tests can capture a launch without starting a shell
(`AgentControl-RepoCardViewModel-KeepShellOpen`).

**Action work off the UI thread** (`AgentControl-RepoCardViewModel-ActionIoInBackground`): **_backgroundWork**
(`IBackgroundWorkRunner`, from the optional constructor parameter `backgroundWork`; `null` means
`ThreadPoolBackgroundWorkRunner.Instance`, and `MainWindowViewModel` passes its own) runs the disk, hashing and process
work of the card's actions: the pin reads of the launch check, the restore and the apply (`LoadPinForComparisonAsync`,
`LoadExistingPinForApply`), the folder check of an older pin before a launch, the content identity of an acquired
package (read on the worker after every `AcquireAsync` of the card - free when the registry's decorator already computed
it, the hash itself when a provider computes it lazily), the `.gitignore`/pin/release-notes step of an apply
(`WriteAppliedPackage`), the AGENTS.md offer check (`FindAgentsMdTemplateToOffer`), the AGENTS.md answer
(`WriteAgentsMdTemplate` and the decline's pin write), and the shell detection and process start of a launch. Each step
is a static method or a closure over values read on the UI thread first (the repo path, the settings, the pinned
package) that touches no view-model state and returns an immutable result; the outcome is applied on the UI thread after
the `await`. Tests pass a gated runner to prove that nothing is applied while the work is held and that the calling
thread made no blocking call. The runner is the card's only execution seam: the extraction, the pull, the git tracking
steps (`GetTrackedAgentFolders`, `UntrackAgentFolders`, `RestoreAgentFolderTracking`), the branch switch of a group,
`HasInstalledFiles`, the installed-files hash and the picture's lookup and decode all run through it too, so a test (and
the shutdown) controls every piece of work the same way. Work that must not be abandoned once the user started it (the
extraction, a pull, a branch switch, the removal of agent folders from git's index) passes `CancellationToken.None`,
which makes it uninterruptible after it was handed over while it stays held, counted and controlled by the runner; work
that the operation's cancellation may stop before it starts (`HasInstalledFiles`, the installed-files hash) passes the
operation's token (`AgentControl-RepoCardViewModel-BlockingWorkOffUiThread`).

**Refresh queue**: the optional constructor parameter `refreshQueue` (`RepoRefreshQueue`, see its own design) is the
queue every read of the card's repo state goes through - its cheap facts and its `git status` - so that across all cards
at most two reads run at once. `MainWindowViewModel` hands its one shared queue to every card; a card created without
one (`null`, as in tests) creates a private queue over the optional `backgroundWork` runner (`IBackgroundWorkRunner`,
the `BackgroundWorkRunner` supporting type; `null` means `ThreadPoolBackgroundWorkRunner.Instance`) and shuts it down
when it is retired (**_ownsRefreshQueue**); tests pass a gated runner that holds each read until released.
**_retiredCancellation** (and its token **_retiredToken**) is signaled by `Retire`, so the card's reads that still wait
in the queue are given up and take no slot. **_refreshesInFlight** (`int`, changed with `Interlocked`) counts the card's
reads that wait in the queue or run; it backs **IsRefreshing** (`bool`, raises `PropertyChanged` when it turns on or
off, `AgentControl-RepoCardViewModel-RefreshingState`). **RefreshStateTask**, **CheapRefreshTask** and
**GitStatusRefreshTask** (`Task`, internal) are the latest combined, cheap-facts and working-tree reads, for callers
(tests) that wait for the card to settle; they never fault. **_gitTimeouts** (`GitClientTimeouts?`, the optional
constructor parameter `gitTimeouts`, `null` meaning `GitClientTimeouts.Default`) are the time limits of every
`GitClient` the card creates (`CreateGitClient`). **_cheapFactsGitProblem** and **_workingTreeGitProblem** (`string?`)
are the timeouts found by the latest applied cheap-facts read and working-tree check. **_shownGitProblem** (`string?`)
is the git timeout the card shows, recomputed by `UpdateShownGitProblem` whenever either is recorded or cleared: the
cheap facts' timeout when there is one (the branch, `HEAD` and committed folders are then unknown, more of the card than
the working tree alone), else the working tree's, else none. The two reads land in either order, so an answer to one
never clears the other's problem, and once one clears the card shows the one still standing. `StatusMessage` is set to
the shown problem when a read has just reported one, replaced or removed when it still says the problem shown before,
and otherwise left alone; `ShowErrorBadge`, `ErrorDetail` and `ErrorBadgeAccessibleName` are raised only when the shown
problem changed (`AgentControl-RepoCardViewModel-GitTimeoutShown`). **_cheapRefreshGeneration** and
**_gitStatusGeneration** (`int`) are the numbers handed to the most recent cheap-facts and working-tree request: every
synchronous refresh, every pin applied after an apply, every direct `RefreshGitStatus`, every read queued through the
refresh queue, `ApplyCheapFacts`, a missing repo (for the Git status) and `Retire` take the next number.
**_appliedCheapGeneration** and **_appliedGitStatusGeneration** (`int`) are the numbers of the newest cheap facts and
working-tree answer applied. A background read applies its answer only when its own number is higher than the applied
one, then records it, so an older, slower read never overwrites what a newer one found, while a newer request that was
given up (a canceled Refresh) applies nothing and so never voids an older read: the card still leaves "Refreshing" when
the older read lands. A direct apply (the synchronous refresh, a pin applied after an apply, `RefreshGitStatus`, a
missing repo, `Retire`) takes a new number and records it as applied at once, so it supersedes every read in flight.
Requesters that joined one queued read get the same answer; the first to apply records its number and the other applies
the same facts again only when its number is higher (harmless: the facts are identical). **CheapRefreshTask** and
**GitStatusRefreshTask** (internal `Task`, never faulting) are the most recent background reads, so callers (tests) can
wait for a card to settle, as with `RepoImageRefreshTask`.

**RepoCheapFacts** (immutable `record`, in `RepoCardViewModel.cs`: `IsMissing`, `Pin`, `PinLoadError`,
`CurrentBranch`, `HeadHash`, `HasCommittedAgentFiles`, `GitQueryFailed`): what a cheap refresh learns from the disk and
git about a repo, handed from a worker thread to the UI thread without locking. A missing folder has every other value
at its default; a pin file that cannot be read is `PinLoadError`; git that cannot answer is `GitQueryFailed`.

**SourceProblem** / **HasSourceProblem**: `string?`/`bool` — the card's error state for a pin whose
package cannot be obtained: no configured source offers the pinned package and version (or none is configured), or
sources offer it but none delivers the files the pin recorded, or a source configuration that is
itself invalid (for example a duplicated alias; "The package sources are not configured correctly: ..."), which is a
problem and never "up to date" (`AgentControl-RepoCardViewModel-InvalidSourceConfigurationIsProblem`). The texts are
"No configured source offers {package} {version}. Add a source that delivers it in Settings, or use Change package...
to select the package from a configured source." and "No configured source delivers {package} {version} with the files
this repo was set up with: it now contains different files than the copy this repo was set up with, although the
version number is the same. The package may have been republished." (neither shows a hash;
`AgentControl-RepoCardViewModel-UnresolvedPinExplained`). When set, no
source whose files are not verified is ever used
(`AgentControl-RepoCardViewModel-SourceAwareness`), but a newer version that a source offers is still offered as an
upgrade - the way out of the problem - and the message then ends " Upgrade to X to move to a version a configured
source offers."; the main window shows the problem as a warning badge
on the card, with the reason as its tooltip. Set by the cheap refresh and by the upgrade check; cleared when
the pin or settings no longer have the problem. It is *not* set when a source supplies the files: the chip then
names that source (see *Portable pins* below). A source that failed to read while nothing offers the pinned version
is not "no source offers it": the check is then reported as failed ("Update check failed", or the sign-in hint).

**HasRepoState** (`bool`, backing field **_hasRepoState**, raises `PropertyChanged` and the status and branch-chip
notifications): whether the card's cheap facts were applied at least once (`ApplyCheapFacts`, so a queued read, the
synchronous `RefreshCheap` or the facts an add read). A card is created from its settings entry alone, so until then it
does not know whether its folder exists, which branch is checked out or whether agent folders are committed, and shows
them as not known yet; it never turns back to `false` (`AgentControl-RepoCardViewModel-RefreshingState`).

**CurrentBranch**, **HasCommittedAgentFiles**: `string?`/`bool` — Resolved via `GitClient`,
with the committed-files result consulting the per-card `CommittedAgentFilesCache`
(`AgentControl-RepoCardViewModel-CommittedFilesBadge`); both stay `null`/`false` until the first read. The branch chip
binds to **ShowBranchChip** (`HasBranch || !HasRepoState`), **BranchChipText** (`CurrentBranch`, or `...` before the
first read), **IsBranchUnknown** (`!HasRepoState`, the chip's dimming `unknown` class) and **BranchTooltip** ("Current
git branch: {branch}", or "Reading the current Git branch..."), so a branch that is only not known yet never reads as
"no branch". **ShowNoPackageChip** is `IsPackageSelectionNeeded && !IsMissing && HasRepoState`: a pin that is only not
read yet is never shown as missing. The badge is advisory for Launch (which skips the
sync and changes nothing); Select Package, Change package and Upgrade offer to convert such a repo instead (see
*Converting committed agent files* under `ApplyPackageAndShowReleaseNotesAsync`).

**IsUpgradeAvailable**, **LatestAvailableVersion**: `bool`/`string?` — Resolved via the shared
`PackageVersionCache` across all configured sources: the newest version of the pinned package any of them offers
(`AgentControl-RepoCardViewModel-UpgradeBadge`).
**IsCheckingUpgrade** and **IsUpgradeStatusUnknown** ("checking" and "check failed") belong to the upgrade check
that is current: a private generation counter, `_upgradeCheckGeneration`, is incremented by every check that starts and
by `InvalidateUpgradeCheck`, and a check publishes its answer, or its failure, only while its own number is still the
current one (`AgentControl-RepoCardViewModel-StaleUpgradeCheckDiscarded`). Because that counter also moves when a result
is merely dropped (`InvalidateUpgradeCheck`, `Retire`), a separate count, `_upgradeChecksPublished`, is incremented only
when a check puts its result on the card (missing folder, no pin or no source decided by `EvaluatePinnedSource`, an
answer, or a failure); a canceled or superseded check does not count. It tells the operation runner whether a check
finished during an operation (see *Owed upgrade check* under **RunOperationForOutcomeAsync**).

**CanPull**: `bool` — Reflects working-tree cleanliness, refreshed lazily
(`AgentControl-RepoCardViewModel-PullGating`).

**GitStatusUnavailable**: `bool` — Set when the most recent working-tree status check could
not be completed (e.g. not a git repository, git could not be started), as opposed to a
successful check that found uncommitted changes. Both disable `CanPull`, but are distinguished
so the "Dirty working tree" badge/tooltip aren't shown for a status that simply couldn't be
determined (`AgentControl-RepoCardViewModel-PullDisabledExplanation`).

**GitStatusChecked**: `bool` — Set once a working-tree check (`RefreshGitStatus` or a background check) has completed
and been applied at least once for this card (successfully or not). Defaults to `false`, so a card constructed but not
yet refreshed (the working-tree check is lazy/deferred by design, and a background check that has not answered yet
leaves it unchanged) is never misreported as having a
confirmed dirty working tree before its first status check actually runs
(`AgentControl-RepoCardViewModel-PullDisabledExplanation`, `-GitStatusInBackground`).

**IsWorkingTreeDirty**: `bool` (derived) — `GitStatusChecked && !CanPull && !IsMissing &&
!GitStatusUnavailable`; drives the card's "Dirty working tree" badge. Deliberately excludes
`IsMissing` repos, which already get their own dedicated "Missing" badge instead,
`GitStatusUnavailable` repos, since a failed status check is not the same as a confirmed dirty
working tree, and any repo for which `GitStatusChecked` is still `false`
(`AgentControl-RepoCardViewModel-PullDisabledExplanation`).

**PullTooltip**: `string` (derived) — The tooltip text of the Git Pull action, explaining why
Pull is currently disabled (missing repo, not yet checked, an undeterminable git status, or
dirty working tree) instead of leaving the action to silently disable with no
explanation; when Pull is enabled, returns the original neutral "Pull the latest commits for
this repo" text (`AgentControl-RepoCardViewModel-PullDisabledExplanation`). The Git Pull item of the card's
"..." menu is always present (never hidden via `IsVisible`), consistent with the
"stay visible, disable, explain" pattern already used for Launch/Upgrade/Select-Package when
the repo is missing. `MainWindow.axaml` sets `ToolTip.ShowOnDisabled="True"` on the item
so this explanatory text remains reachable while the item is disabled via
`PullCommand`'s `CanExecute` - Avalonia suppresses tooltips on disabled controls by default,
which would otherwise hide the explanation precisely when it is most needed. The item is the first entry of the
menu's "Repository" group and keeps its icon and the `PullButton` AutomationId.

**IsPackageSelectionNeeded**: `bool` (derived) — `PinnedPackageName is null`.

**Status** / **StatusText** / **StatusTooltip** / **LastActionFailed** (`AgentControl-RepoCardViewModel-StatusAccent`,
`-StatusWords`, `-StatusProblemCleared`):
`Status` is the card's overall `RepoCardStatus`, which the view shows as the colored accent bar on the card's
left edge. Before the first read of its repo state (`!HasRepoState`) it is `Refreshing` (grey; "Refreshing", tooltip
"Refreshing: reading this repo's folder, pin file and Git state..."): nothing it would rank on is known yet. After
that a problem outranks everything - the folder is missing (`IsMissing`), the pinned package cannot be obtained
from any configured source or the source needs a sign-in (`HasSourceProblem`), or the last action failed
(`LastActionFailed`) - then
`UpgradeAvailable` (`IsUpgradeAvailable`), then `NoPackage` (`IsPackageSelectionNeeded`), then `Checking` (a
package is pinned but the upgrade check is still running, so the card never claims "up to date" early), then
`Unknown` (`IsUpgradeStatusUnknown`: the last upgrade check failed because the package source could not be read,
so nothing established that the card is current; kept until a later check succeeds), and otherwise `UpToDate`.
**ShowUpToDateCue** (`HasPinnedPackage && Status == UpToDate`,
`AgentControl-RepoCardViewModel-UpToDateCue`) tells the card to draw a small check mark - with the tooltip and
accessible name "Agent files are up to date" - inside its package chip, so a healthy card says so in words
without an extra chip or row; it is hidden for every other status so it never contradicts the rest of the card.
**RepoPathParent** and **RepoPathLeaf** (`AgentControl-RepoCardViewModel-RepoPathKeepsFolderName`) split `RepoPath` at
its last separator (the leaf keeps its separator, a
trailing separator is ignored, and a path without a separator is all leaf): the card's `PathEllipsisText` shortens the
parent with an end ellipsis first and the leaf with a middle ellipsis only when it still does not fit, which keeps
the start and the end of the folder name visible.
Green, amber, red and grey are only the view's rendering of that value: `StatusText` says
it in words ("Up to date", "Upgrade available", "Needs attention", "No agent package", "Checking for updates",
"Update check failed")
and is the bar's accessible name, and `StatusTooltip` adds the reason (for a problem, the missing folder, the
source problem or "the last action failed"). `LastActionFailed` is set whenever the card raises `ErrorOccurred`
(the constructor subscribes to its own event, so no call site needs bookkeeping) and when a Git Pull ends with
git's refusal, and is cleared when the next operation starts (`RunOperationAsync`). **HasAgentFileActions**
(`IsPackageSelectionNeeded || IsUpgradeAvailable || HasPinnedPackage`) lets the card menu hide its "Agent files"
group when it has nothing to offer: "Select Package...", "Change package..." or "Upgrade to ...".

**Avatar tile** (`AgentControl-RepoCardViewModel-AvatarTile`, `-AvatarFolderGlyph`, `-AvatarColorStable`):
**AvatarInitials** are the capital first letters
of the first two words of `RepoName` (words are runs of letters and digits, so `alpha-service` gives `AS`), or
one letter for a one-word name, and **HasAvatarInitials** is `false` when the name has none (the view then shows
a folder glyph). **AvatarColorIndex** (and **AvatarStyleClass**, `avatar0` ... `avatar9`) picks one of
`AvatarPaletteSize` palette entries: the color the user chose for this card (**CardColorName**) when there is one,
otherwise the color of its group (**GroupColorName**) when the group has one, otherwise a
32-bit FNV-1a hash of the repo path compared without regard to case or
a trailing separator; `string.GetHashCode` is deliberately not used because it is randomized per process, which
would change a repo's color on every launch. The view model carries no color: the style class selects theme-aware
`AvatarBackgroundN`/`AvatarForegroundN` resources (letter color chosen for contrast) from `AppStyles.axaml`.

**Group and card color** (user-specific; stored only on the repo's `RecentRepo` in the per-user settings, never in the
repository or its pin file). **Depth** (set by `MainWindowViewModel` each time it builds the list) is how many groups
the group that lists the card is inside, and **IndentWidth** the indent that depth gives, the same as the header's
(`RepoGroupHeaderViewModel.GetIndentWidth`), so a card lines up with its group's header; a card in a group nested
deeper than 8 levels is drawn as deep as level 8, like the header
(`AgentControl-RepoCardViewModel-GroupDepthIndent`). **SelectionSize** is how many cards are selected together with this
one (0 when it is not selected), set by `MainWindowViewModel` through `UpdateSelection`, and **RemoveMenuText** /
**RemoveMenuTooltip** are the text and tooltip of the card menu's "Remove from list" item: the plain wording
(`Remove from list`) unless the card is one of several selected cards, when they say
`Remove {n} selected repos from list`, because the item then acts on all of them
(`AgentControl-RepoCardViewModel-RemoveMenuText`); **MoveToGroupMenuText** / **MoveToGroupMenuTooltip** are the text and
tooltip of the card menu's "Move to group" item in the same way (`Move to group`, or `Move {n} selected repos to group`
for one of several selected cards), because the item - and the "New group..." and "Remove from group" entries of its
submenu, which the window builds for the selection - then acts on all of them
(`AgentControl-RepoCardViewModel-MoveToGroupMenuText`); **RaiseOrganizationChanged** refreshes the favorite flag and the
group properties after the owner changed them for several cards at once. **GroupName** reads the stored name through
`RepoGroupName.Sanitize` (a blank, overlong or reserved stored value yields a valid name or none), **HasGroup** is
`GroupName is not null`, and **ShowGroupChip** (`IsFavorite && HasGroup`,
`AgentControl-RepoCardViewModel-GroupChipForFavorites`) tells the card to show its group as a chip - needed only for a
favorite, because a favorite is listed under Favorites instead of under its group. **MoveToGroup(name)** moves the repo
into a group or, with `null`/blank, out of every group: the name is cleaned up, refused (returns `false`, nothing
changes) when `RepoGroupName.Validate` fails (too long, or *Favorites*/*Ungrouped*), and given the spelling of an
existing group that matches ignoring letter case (`GetExistingGroupNames()`, from the groups that exist in the live
settings - those of all repos and the registered ones, `AppSettings.GetGroupNames`,
`AgentControl-RepoCardViewModel-GroupNameRules`, `-GroupList`); a real change is made through the owner (see *Changes go
through the owner*) and, once saved, raises `GroupChanged` for `MainWindowViewModel` to re-section
(`AgentControl-RepoCardViewModel-MoveToGroup`). **NewGroupCommand** raises `NewGroupRequested` (the view shows the name
prompt and calls `MoveToGroup`; `-NewGroupPrompt`); **RemoveFromGroupCommand** (available while `HasGroup`) calls
`MoveToGroup(null)`. **CardColorName** is the palette color's name read through `CardColorPalette.Find` - a missing,
blank or unknown stored name gives `null`, the automatic color (**HasCustomCardColor**, **IsCardColorAutomatic**,
`-CardColorStoredFallback`) - and **SetCardColor(name)** stores a palette name (letter case ignored; refused with
`false` when not in the palette, `-CardColorUnknownRefused`) or `null` for Automatic, through the owner, then raises
`CardColorChanged` and changes `AvatarColorIndex`/`AvatarStyleClass` (`-CardColor`, `-CardColorRecorded`). Only the tile
changes: **Status**, the accent bar and every chip are independent of the color
(`AgentControl-RepoCardViewModel-CardColorKeepsStatus`). `CardColorPalette` is a small static helper of this unit: ten
named entries (Blue, Violet, Magenta, Green, Amber, Teal, Orange, Indigo, Red, Lime) whose position is the index of the
theme-aware `AvatarBackgroundN`/`AvatarForegroundN` resources, so a chosen color is the same palette the automatic
colors come from. Where the repo shows its own picture the tile keeps its light backing (so a logo drawn for a white
page stays legible) and a chosen color is drawn as a 3 px ring around the picture (the `customColor` class); with no
picture the color fills the tile and the letters use the entry's foreground resource.

**Group color on the tile** (`AgentControl-RepoCardViewModel-GroupColorFallback`). **GroupColorName** is the color the
user chose for the repo's group, read from the live settings on every access through `AppSettings.FindGroupColor`
(letter case ignored, an unknown color is none), or `null` when the repo is in no group or the group has no color. The
precedence of the tile's color is therefore: the card's own color, then the group's color, then the automatic color
from the path. A favorite keeps its group's color: starring a repo lists it under Favorites but does not repaint its
tile, and its group chip tells where the color comes from. `IsCardColorAutomatic` keeps meaning "no color of its own"
(the palette's Automatic entry), and `HasCustomCardColor` keeps meaning "a color of its own"; the new
**IsTileColorChosen** (`HasCustomCardColor || GroupColorName is not null`) is what the view binds the `customColor`
ring of a repo picture to, so a color chosen for the group is visible on a picture tile too. **CardColorHeading** names
the color in effect in words: `Card color: Teal` for a color of its own, `Card color: Automatic (group color Teal)` when
the tile follows the group's color, or `Card color: Automatic`. The card does not hear of a group color being chosen:
the owner calls **RaiseGroupPropertiesChanged** on the cards after a group change (a move into or out of a group, a
rename, a removal or a group color), which raises the change notifications of the group members and of
`GroupColorName`, `IsTileColorChosen`, `CardColorHeading`, `AvatarColorIndex` and `AvatarStyleClass`; `SetCardColor`
additionally raises `IsTileColorChosen`.

**Repo picture** (`AgentControl-RepoCardViewModel-RepoPicture`): **RepoImage** (`Bitmap?`), **HasRepoImage**,
**ShowAvatarInitials** and **ShowAvatarFolderGlyph** tell the tile what to show. Applying the cheap facts starts
`RefreshRepoImageAsync` (never for a missing folder, which just clears the picture,
`AgentControl-RepoCardViewModel-RepoPictureFallback`); it asks the shared **_imageLimiter** (`RepoImageLoadLimiter`, the
constructor's optional `imageLimiter`; `MainWindowViewModel` hands one limiter of two to every card, a card on its own
creates its own) for a slot - waiting asynchronously, giving the wait up when the card is retired or the window closes,
and not starting at all when a newer refresh superseded it meanwhile - so adding many repos queues the pictures instead
of starting a thread-pool job per card (`AgentControl-RepoCardViewModel-ImageLoadingBounded`); with the slot, on a
worker thread (through `_backgroundWork`) it asks `RepoImageLocator` for the repo's picture, and decodes it with
`RepoImageLocator.Decode` unless it is the same file (path, last-write time and size) as the one already decoded - a
failed decode is remembered the same way (`-RepoPictureNotDecodedAgain`) - and then publishes the bitmap on the caller's
context, so the UI thread never touches the disk or the decoder and repeated refreshes cost one probe of the repo root.
A newer refresh supersedes an older one (a generation counter, `_imageGeneration`, taken when the refresh starts and
also advanced by a missing folder and by `Retire`), and any exception from the locator, the decoder or an injected
decoder - of whatever type - means "no picture", so the background task never faults (`-RepoPictureFailureIsolated`).
Only the latest refresh may clear the picture on such a failure: an older refresh failing after a newer one published
leaves the newer picture alone. Which file is acceptable, and how it is checked (the repo root, links, PNG header
limits, handle verification), is the `RepoImageLocator` unit's design; this view model relies on it to return only a
bounded, scaled bitmap and treats its result as untrusted-derived display data. The view letterboxes the picture
(`Stretch="Uniform"`) on a light backing inside the same tile.

**Bitmap ownership** (`AgentControl-RepoCardViewModel-RepoPictureReleased`): the card owns the bitmap it publishes in
`RepoImage`. When the property is replaced or cleared, the superseded bitmap is disposed right after the change was
announced (`PropertyChanged` for `RepoImage`, `HasRepoImage` and the tile properties), by which time the bound tile no
longer references it. A bitmap that a refresh decoded but that a newer refresh overtook is never published, so the
refresh that decoded it disposes it. `Retire` clears the property, which disposes the bitmap that was shown.
Consumers must not keep the value beyond the moment they read it.

**Source access and asynchronous operations.** The card builds a `PackageSourceRegistry` from the
current settings' effective sources for each operation (`CreateSourceRegistry`) and awaits the
asynchronous providers, so reading a source, extracting a package and pulling never run on the UI
thread. `LaunchCommand`, `PullCommand`, `UpgradeCommand` and `RefreshCommand` are
`AsyncRelayCommand` instances: a second request while one runs is ignored
(`AgentControl-RepoCardViewModel-OneOperationAtATime`), and while one runs
**IsBusy** is set, **BusyMessage** says what is happening (`AgentControl-RepoCardViewModel-OperationBusyState`)
and **CanCancelOperation** lets
`CancelOperationCommand` cancel it (`AgentControl-RepoCardViewModel-CancelOperation`); package reads and
applies do not block the caller (`AgentControl-RepoCardViewModel-ResponsiveOperations`).
Canceling is not an error and leaves the repo's pin unchanged. NuGet sources keep their private
caches under a `nuget` folder inside the startup configuration-directory override when one is
supplied (so automated tests never touch the user profile), otherwise in the per-user default.
`CreateSourceRegistry(allowPrompt)` also hands NuGet server sources the application's
`PackageCredentialContext`: with `allowPrompt` true (a read the user started) the sign-in dialog may
open, with false (background work) the registry gets `WithoutPrompt()`, a context that shares the
session credentials and the user's saved sign-in (read without any dialog) but can never ask.

**Chip properties**: the view binds the card's chips to derived properties
(`AgentControl-RepoCardViewModel-DisplayInfo`, `AgentControl-RepoCardViewModel-UpgradeBadge`):

- *Package chip* — `HasPackageChip`, `PackageChipText` (package name and version),
  `PackageChipTooltip` (names the package, version, source alias and source kind of the source that currently
  supplies the files: "Agent files: pkg ver from source 'alias' (git repository), tag v1.0.0." - the tag part only
  for a Git source, `PinnedTagName`, the source's tag pattern applied to the pinned version; with no known supplier
  only "Agent files: pkg ver.";
  `AgentControl-RepoCardViewModel-GitSourceAwareness`, `-GitSourceTooltip`), the source kind's icon from
  `PackageSourceIcons` (a server
  source has its own network-server icon, distinct from the zip-folder and NuGet-folder icons, and a Git source
  the Git logo), and
  `PinnedSourceLabel`, the alias of the source that currently supplies the files (`SupplyingSource`) shown as muted
  text beside the icon so the source is recognizable at a glance without hovering
  (`AgentControl-RepoCardViewModel-ShowSupplyingSource`). The icon and the label are hidden when no source is known
  (`HasSupplyingSource` is `false`), and the whole chip for a missing repo or when nothing is pinned.
- *Signature shield* — `RequiresSignature` is `true` only when the source that supplies the package is a **NuGet**
  source whose
  definition requires signed packages (not for a zip source, a source that is not configured, or a source without
  the requirement), and `SignatureTooltip` says "Signature required (any trusted signer)" or, when the source pins a
  publisher, "Signature required (signer pinned: A3AF7AF1…7641)" naming only the start and end of the fingerprint
  (`NuGetSourceProvider.SummarizeFingerprint`). The main window shows a small shield icon inside the package chip
  while `RequiresSignature` holds, and exposes it to assistive technology under the same text, so the requirement is
  not conveyed by an icon alone. Both properties are derived from the definition of the source that supplies the
  files, so they are
  raised again whenever the card refreshes after the source changed
  (`AgentControl-RepoCardViewModel-SignatureIndicator`).
- *No-package chip* — `HasNoPackageChip` and its tooltip, shown instead of the package chip for a
  present repo with no pin; clicking it opens Select Package.
- *Upgrade chip* — `IsUpgradeAvailable`, `UpgradeChipText` (the version an upgrade would move to)
  and `UpgradeTooltip` ("Upgrade the agent files to x.y.z (pinned: a.b.c). Same as the "..." menu >
  Upgrade.", `AgentControl-RepoCardViewModel-UpgradeChipTooltip`); the chip is a button bound to `UpgradeCommand`, the
  same command as the menu's Upgrade item, so it has the same guards (only while an upgrade is available and no
  operation is running, `-UpgradeChipAvailability`) and the same
  confirmations (`AgentControl-RepoCardViewModel-UpgradeFromChip`); `IsCheckingUpgrade` shows that the
  background check is still running. It is bound to `IsUpgradeAvailable` alone, so it stays reachable beside the red
  source-problem chip when a newer version is offered.
- *Branch chip* — the branch name with a tooltip.
- *Status chips* — uncommitted changes, committed agent files, folder missing and package source
  problem (whose tooltip is the actual problem), each color-coded amber or red
  (`AgentControl-LauncherUI-StatusBadges`).
- *Sign-in-needed chip* — a missing sign-in (`SourceNeedsSignIn`) is shown as its own red chip, a button bound to
  `RefreshCommand`, while every other source problem shows the plain tooltip-only chip (`ShowSourceProblemChip`, a
  source problem that is not a missing sign-in); the two are mutually exclusive, both read their text from
  `SourceProblemChipText` and their tooltip from `SourceProblem`. The `SourceProblem` setter raises
  `HasSourceProblem`, `SourceNeedsSignIn`, `ShowSourceProblemChip` and `SourceProblemChipText`, and
  `SetSourceProblem` raises the last three again when only the kind of problem changed
  (`AgentControl-RepoCardViewModel-SignInNeededChip`).
- *Launch label* — `LaunchButtonText` is "Launch" followed by the short display name of the
  agent tool of the repo's launch profile, or plain "Launch" when the name is unknown or longer than ten characters
  (`AgentControl-RepoCardViewModel-LaunchLabel`).

**AgentFilesChoiceRequested**: `EventHandler<AgentFilesChoiceRequest>?` — raised when the pre-launch check has a
two-choice question for the user (keep or update files that differ from the pin; launch anyway or cancel after a failed
restore). `AgentFilesChoiceRequest` (own file, `AgentFilesChoiceRequest.cs`, modeled on
`CommittedFilesConversionRequest`) carries the finished `Message`, the `ConfirmText` of the non-default action, the
`DeclineText` of the safe default, and `Answer`, a `Task<bool>` completed by `Respond(bool)`: `true` confirms the
non-default action, `false` is the safe side, also for Escape, closing the window and a question that could not be
shown. The first answer wins, and the task runs its continuations asynchronously so answering from the dialog never
runs the card's operation inside the dialog's close handling. The card awaits `Answer` (without blocking a thread)
while it stays busy, so no second action starts while the question is open; canceling the card's operation cancels the
wait. The same file declares the internal `AgentFilesSyncOutcome` enumeration that
`EnsureAgentFilesSyncedBeforeLaunchAsync` returns. With no subscriber, nobody can be asked (see *Key Methods*).

**_logger**: `ILogger<RepoCardViewModel>` (private, via `AppLogging.Factory.CreateLogger<RepoCardViewModel>()`)
— Used to log the real work this view model performs (launch, pull, upgrade/apply-package,
AGENTS.md accept/decline), mirroring the logging convention already established by `GitClient`
and `AgentToolLauncher`. Every call site is guarded by `_logger.IsEnabled(...)`.

**LaunchCommand, PullCommand, UpgradeCommand, RefreshCommand**: `AsyncRelayCommand`;
**SelectPackageCommand, RemoveCommand, CancelOperationCommand, NewGroupCommand,
RemoveFromGroupCommand**:
`RelayCommand` — see Interfaces in `docs/design/agent-control/launcher-ui.md`.

#### Key Methods

**RefreshCheap**: Runs every cheap per-repo check (missing-repo, pin, the source problem of a pin when no source is
configured at all, branch, committed-files badge via `HEAD`-hash cache). It is synchronous (it runs git on the calling
thread) and never reads a package source; the application never calls it - start-up, Refresh, adds and Settings go
through the shared refresh queue (`RefreshRepoStateAsync`) - and it remains for callers that are off the UI thread
(tests). Upgrade availability is determined separately by `RefreshUpgradeStatusAsync`. It is
`ApplyCheapFacts(ReadCheapFacts(...))` with the card's own committed-files cache. A retired card returns at once.
Otherwise it first calls `InvalidateUpgradeCheck`, which advances `_upgradeCheckGeneration` so an upgrade check still in
flight never publishes its answer over what this refresh finds, and resets "checking" and "check failed"
(`AgentControl-RepoCardViewModel-StaleUpgradeCheckDiscarded`, `-UpgradeStateResetOnRefresh`); the caller starts a new
check when one is wanted. When the pin it reads (name, version or identity) differs from the one before, it also drops
`IsUpgradeAvailable` and `LatestAvailableVersion`, which described the old pin, and when the repo has become missing it
clears the upgrade state, so a late answer cannot revive it. Deliberately excludes the working-tree dirty check, which
is not cacheable and is deferred/lazy per architecture.md's repo-fact caching strategy
(`AgentControl-RepoCardViewModel-CommittedFilesBadge`). When the repo is found to be missing, also invalidates
`GitStatusChecked`/`GitStatusUnavailable` (not just `CanPull`), since a cached Git-status result from before the repo
disappeared is no longer trustworthy once it reappears; this method itself never re-checks Git status on a
missing-to-present transition (that would duplicate the check already performed by `RefreshCommand`/`Refresh`'s
subsequent working-tree check), so a caller that refreshes an already-realized card's cheap facts alone (see
`MainWindowViewModel.ApplySettingsAsync`) must request a working-tree check itself afterward (`RefreshRepoStateAsync`
with `workingTree`) to get an immediate fresh check instead of leaving the card in a "not yet checked" state until its
next manual refresh (`AgentControl-RepoCardViewModel-PullDisabledExplanation`). The missing-repo path also takes the
next `_gitStatusGeneration` and records it as applied, so a working-tree check still running is ignored.

**ReadCheapFacts** (internal, static): Reads, on any thread, what a cheap refresh needs about a repo: whether the
folder exists, the pin file (`RepoPinStore.Load`; a failure becomes `PinLoadError`), the branch, the `HEAD` hash and
whether managed agent folders are committed (consulting and filling the given `CommittedAgentFilesCache`, which is
safe for concurrent use, or always asking git when none is given - a folder being added that has no card yet); a git
failure becomes `GitQueryFailed`, and a git that did not answer within its limit (`GitCommandTimeoutException`) also
sets `GitProblem` to "Git did not answer within {n} seconds and was stopped; the repo's Git state is unknown. Use
Refresh to try again.". Touches no view-model state, so the refresh queue runs it on worker threads, for cards and for
folders being added.

- *Parameters*: `string repoPath`, `GitClient git` (the executable and time limits), `CommittedAgentFilesCache? cache`,
  `CancellationToken cancellationToken` (the queue's shutdown; stops a running git).
- *Returns*: `RepoCheapFacts`; never throws for an unreadable pin or a failing or hung git; throws
  `OperationCanceledException` when canceled.

**ApplyCheapFacts** (internal): Applies `RepoCheapFacts` to the card on the UI thread - the former body of
`RefreshCheap`, split into `ApplyPin` (pin fields, or clearing them with "Failed to read pin file: ..." in
`StatusMessage`), `ApplyBranchFacts` (branch and committed-files badge, remembering the answer in the per-card cache
under its `HEAD`), `EvaluatePinnedSource`, the package chip and the background picture refresh. It takes the next
`_cheapRefreshGeneration` and records it as `_appliedCheapGeneration` (these facts are now the newest applied, so a
background read still in flight is dropped when it lands), and calls `InvalidateUpgradeCheck`; a queued read applies
through the private `ApplyNumberedCheapFacts`, which records the read's own number instead; the facts' `GitProblem` (or
its absence) is recorded as the cheap facts' git problem and the shown one recomputed (`ShowGitProblem`, see
`_shownGitProblem`; a status
message of anything else, such as an action's outcome, is left alone); a retired card is left as it is; `null` throws
`ArgumentNullException`. Also called by `MainWindowViewModel` for a card it creates from the
facts read while the repo was added.

**RefreshRepoStateAsync** (internal): Re-reads the card's repo state - its cheap facts, its working tree, or both -
through the shared refresh queue, off the UI thread, and applies what was found on the caller's (UI) thread
(`AgentControl-RepoCardViewModel-CheapRefreshInBackground`, `-GitStatusInBackground`, `-RefreshingState`,
`-GitTimeoutShown`).

- *Parameters*: `RepoRefreshPriority priority`, `bool cheapFacts`, `bool workingTree`, `bool reportsProgress = false`
  (the cheap-facts read counts in the queue's progress wave), `CancellationToken cancellationToken = default` (gives up
  the reads that have not started).
- *Returns*: `Task` (also `RefreshStateTask`; the cheap-facts part is `CheapRefreshTask`, the working-tree part
  `GitStatusRefreshTask`) completing when every requested read was applied, dropped or given up; never faults.
- *Algorithm*: for each kind, on the UI thread - a retired card does nothing, and a missing repo's working-tree check
  only sets `CanPull` to `false` - the card advances the kind's generation, captures the path, a `GitClient`
  (`CreateGitClient`) and the cache, counts the read in `_refreshesInFlight` and queues it (key: the repo path and
  `CheapFacts` or `WorkingTree`; requester token linked from the caller's and the retirement token). A read of the same
  kind already waiting for this repo is joined. When the read ends, the count drops; the answer is dropped when it was
  given up, the card was retired or the answer of a newer request of the same kind has already been applied (its
  number is not higher than the applied one: a newer read through the queue that finished first, or a synchronous
  refresh or direct pin or branch re-read), otherwise its number is recorded as applied and it is applied
  (`ApplyNumberedCheapFacts` or `ApplyGitStatus`; a `gitFactsOnly` read records its number too, so an older full read
  cannot put back the state from before the untrack). A newer request that was given up applies nothing and so never
  voids an older read: for one repo and kind the queue starts reads in request order (a waiting read is joined, a
  running one is never overtaken by itself), so the newest applied answer wins. The card keeps showing its previous
  state until then.
- *Callers*: `MainWindowViewModel`'s start-up reads and card refresh after a settings save (`Background`, counted), a
  re-added repo whose facts were not read (`Visible`), `MainWindow` when a card's row is first attached (`Visible`,
  working tree), the card's own Refresh and Pull (`UserAction`) and `EnsureCurrentRepoStateAsync`.

**EnsureCurrentRepoStateAsync** (internal): The promote-and-await step of Launch, Pull, Upgrade and Select Package
(`AgentControl-RepoCardViewModel-PromoteAndAwait`). It promotes the card's waiting reads to `UserAction`
(`PrioritizeRepoState`), queues a cheap-facts read at `UserAction` when the state was never read and nothing is pending
(the first read was given up), and awaits `WhenRepoStateSettledAsync` (with the operation's token: canceling stops
the wait, not the reads). A card whose state is known and has nothing pending returns at once, so an action adds no
git round trip of its own.

**RunOperationAsync** / **RunOperationForOutcomeAsync** (private): Run an operation of the card while holding `IsBusy`
(cancelable through `CancelOperationCommand` when asked), clearing `LastActionFailed`, `SkipReason` and a shown git
problem first, and - given a state check - awaiting `EnsureCurrentRepoStateAsync` and `DescribeStateRefusal` before the
operation runs. `RunOperationForOutcomeAsync<T>` returns an explicit `CardOperationOutcome<T>(End, Result, Reason)`:
`NotStarted` (another operation holds the card; nothing changed), `Refused` with the reason (also shown as the status),
`Canceled` (an `OperationCanceledException` reached the runner; the status is "The operation was canceled.") or
`Completed` with the operation's own result. An unexpected exception is not an outcome: it propagates after the card was
released, because each caller has its own policy for it. `RunOperationAsync`, used by the card's own actions, is the
same runner with the outcome discarded, since those actions report only through the card's state. The group actions'
card methods (`PullFastForwardOnlyAsync`, `RefreshAsPartOfGroupAsync`, `SwitchBranchAsPartOfGroupAsync`) map the outcome
directly to their result records, so no result depends on the card's status text.

- *Owed upgrade check*: `MarkUpgradeCheckOwed` (internal, UI thread) is called by `MainWindowViewModel`'s background
  upgrade check when it skips the card because `IsBusy` is set; it records `_upgradeCheckOwed` and the current
  `_upgradeCheckGeneration` as `_generationWhenOwed` (a later skip during the same operation records again) and does
  nothing for a card that is not busy. A check that puts its result on the card records its own generation in
  `_publishedCheckGeneration`; `InvalidateUpgradeCheck` resets it to 0, because a result the card's new repo state
  voided settles nothing. The runner's `finally`, after `IsBusy` returns to `false`, calls `SettleOwedUpgradeCheck`:
  when a check is owed it clears the mark and, unless the card was retired or `_publishedCheckGeneration` is higher than
  `_generationWhenOwed` (the card shows the result of a check started after the skip - one started before it may have
  read the sources before the skipped check would have, so it does not count), raises `UpgradeCheckOwed` so the owner
  checks the card in the background (`AgentControl-RepoCardViewModel-OwedUpgradeCheck`,
  `AgentControl-MainWindowViewModel-SkippedUpgradeCheckResumed`). The event is raised inside a `try`: a handler that
  throws is logged and never replaces how the operation ended. `RunOperationAsync` is internal so the unit tests can run
  an operation whose end they control. Every card operation - Launch, Clean, Refresh, Pull, Upgrade, Select Package,
  Switch branch and the group actions' card methods - ends in that `finally`, so an operation that ends without a check
  of its own (refused, canceled, failed, or with nothing to change) still leaves the card with its upgrade state.
  `NotStarted` returns before the `try`, so a skip while another operation holds the card is settled by that operation's
  `finally`.

**WhenRepoStateSettledAsync** / **WhenCheapFactsSettledAsync** (internal): Await, without promoting, until no
cheap-facts and working-tree read (or no cheap-facts read) of the card waits or runs, looping while newer reads start;
never fault. `MainWindowViewModel`'s upgrade checks wait for `WhenCheapFactsSettledAsync` before taking a slot, because
applying cheap facts makes a check in flight irrelevant; `MainWindowViewModel.WhenRepoStateSettledAsync` (a test seam)
waits for every card's `WhenRepoStateSettledAsync`.

**RefreshGitStateAfterUntrackAsync** (private): After the apply took agent folders out of git's index, drops the
cached committed-files answer and re-reads, through the queue at `UserAction`, the cheap facts - applying only git's
answers (branch and committed agent folders, `gitFactsOnly`), not the pin or the upgrade state the apply manages
itself - and the working tree, while the card is still busy (`AgentControl-RepoCardViewModel-PostPullRefreshQueued`).

**PrioritizeRepoState** (internal): Raises the priority of the card's cheap-facts and working-tree reads that still
wait in the queue (`RepoRefreshQueue.Promote`); `MainWindow` calls it with `Visible` when the card is first shown.

**RefreshCheapInBackgroundAsync** (internal): `RefreshRepoStateAsync(Background, cheapFacts: true, workingTree: false,
cancellationToken)`; also `CheapRefreshTask`. The application now calls `RefreshRepoStateAsync` directly (with the
priority it needs); the wrapper remains for tests.

**Retire** (internal): Stops the card for good because its repo was removed from the recent-repos list; called by
`MainWindowViewModel.RemoveRepo` once the removal was saved (an add creates a card only after its save succeeded, so it
never has one to retire). It marks the card retired, advances `_upgradeCheckGeneration` and `_imageGeneration`, and
takes the next `_cheapRefreshGeneration` and `_gitStatusGeneration`, recording them as applied, so results still on
their way (including background cheap reads and working-tree checks) are dropped, clears "checking", cancels the running
operation (`CancelOperation`; the operation ends canceled, which is never reported as an error), signals
`_retiredCancellation` so its reads still waiting in the refresh queue are given up (and shuts down a private queue,
stopping its running git), sets every event of the card (`ErrorOccurred`, `ReleaseNotesReady`,
`AgentsMdTemplateOfferRequested`, `FavoriteChanged`, `GroupChanged`, `CardColorChanged`, `LaunchRecorded`,
`NewGroupRequested`, `RemoveRequested`, `UpgradeCheckOwed`, `SelectPackageRequested`, `SwitchBranchRequested`,
`ContentChangeConfirmationRequested`, `CommittedFilesConversionRequested`, `AgentFilesChoiceRequested`) to `null` so
that nothing it still does can show an error box, release notes or a prompt, and clears the picture, which disposes it
(`AgentControl-RepoCardViewModel-RetiredCardReportsNothing`, `-RetireCancelsRunningWork`). A retired card ignores
`RefreshCheap` and `RefreshUpgradeStatusAsync` (`-RetiredCardChecksNothing`), is never reused, and `Retire` is
idempotent; adding the repo again creates a new card.

**RefreshDirtyStatus**: Re-checks working-tree cleanliness via `GitClient`, updating `CanPull`,
`GitStatusUnavailable`, and `GitStatusChecked`, synchronously (`ReadWorkingTreeClean` then `ApplyGitStatus`). Not
called by `RefreshCheap` or the constructor — computed lazily instead. The window no longer uses this synchronous
form; it takes the next `_gitStatusGeneration` and records it as applied, so it supersedes a background check
still running.

**RefreshDirtyStatusInBackgroundAsync** (internal):
`RefreshRepoStateAsync(Background, cheapFacts: false, workingTree: true)`; also `GitStatusRefreshTask`. The private
static `ReadWorkingTreeClean` runs `GitClient.IsWorkingTreeClean` on a worker thread and returns a `WorkingTreeAnswer`
(`Clean`: `true` clean, `false` uncommitted changes, `null` when git could not tell; `GitProblem` for a git that hung);
`ApplyGitStatus` sets `CanPull`, `GitStatusUnavailable` and `GitStatusChecked` and records the working tree's git
problem (or its absence), recomputing the shown one (see `_shownGitProblem`). Until then the card keeps its previous
state, and a card never checked shows its Git status as not checked yet, never as dirty. The application now calls
`RefreshRepoStateAsync` directly (with the priority it needs); the wrapper remains for tests.

**Refresh** / **RefreshAsync**: The full refresh behind `RefreshCommand` (the menu's Refresh and the "Sign-in needed"
chip), under the busy guard (`AgentControl-RepoCardViewModel-RefreshQueuedAtUserAction`). The private refresh core
(`RefreshCoreAsync`, also run by `Pull` inside its own busy operation) first reads the repo state through the queue at
`UserAction` (`RefreshRepoStateForUserAsync`: cheap facts and working tree together, joined with any read of the card
that already waits; for a missing folder the cheap facts first and then, when the folder is back, the working tree),
so no git runs on the UI thread and the card shows `IsRefreshing`; then, unless canceled or retired, the upgrade check
with `allowPrompt: true` and `relistSources: true`. The order changed from "cheap facts, upgrade check, working tree"
to "repo state, then upgrade check"; what the card ends up showing is the same.

**RefreshUpgradeStatusAsync**: Checks, in the background, which configured source supplies the pinned package and
whether any configured source offers a newer version than the pinned one, using the shared cache (see *Portable
pins*): the configured sources are asked, in Settings order, which offer the pinned package and version
(`PackageVersionCache.GetVersionsAcrossSourcesAsync`, with a callback that records the failures; the failure the card
reports is the first refusal of access (HTTP 403) when a source gave one, otherwise the first failure, whether some
sources or every source failed), and
the supplier and any problem are settled as described there; the newest version across all the sources that offer the
package decides whether an upgrade is offered (`IsNewerVersionAvailableAcrossSourcesAsync`; a tie keeps Settings
order). A retired card returns
at once. Each check takes a new
generation number when it starts, and a check started later supersedes one
still waiting (`AgentControl-RepoCardViewModel-SupersededUpgradeCheck`), so a result for settings that have
since changed is discarded; a source configuration that is invalid is shown as a problem
(`-InvalidSourceConfigurationIsProblem`) and cancellation leaves
the previous state in place (`AgentControl-RepoCardViewModel-CancelOperation`). Its
`allowPrompt` parameter defaults to `false`, which is what the background check at start-up, the periodic re-check every
five minutes, after a
repo is added and after settings change uses: it reads a server through the remembered session
credentials and **never opens the sign-in dialog**. A server that then answers that it needs a sign-in
(`PackageSourceFailureKind.AuthenticationFailed`) sets `SourceProblem` to the provider's secret-free sign-in-needed
words (`PackageSourceAccessException.SignInNeededMessage`, else its message) followed by *Click "Sign-in needed" (or
use the card's "..." menu > Refresh) to sign in* (`DescribeSignInNeeded`), so the card says what to
do instead of interrupting the user. The card's **Refresh** command runs the same check with `allowPrompt` true - it
is also the command of the clickable "Sign-in needed" chip, so the chip and the menu item run the same check, may
open the dialog and clear the sign-in-needed state once it succeeds
(`AgentControl-RepoCardViewModel-SignInNeededChip`). When the user cancels or closes that dialog
(`PackageSourceFailureKind.SignInCanceled`) or the server rejects the sign-in typed (`AuthenticationFailed` again),
the source still needs a sign-in, so the check sets the same sign-in-needed problem, through the same
`DescribeSignInNeeded`: the NuGet provider gives both failures the sign-in-needed words of a read that could not ask,
so the chip and its tooltip are exactly those of the background check and the card is not "Update check failed".
The user can click the chip again at once; nothing asks again by itself, because every automatic check passes
`allowPrompt` false. Every other failure of that check (unreachable, timed out, not found, any other error) is still
"Update check failed". A check that is given no round's `SourceFailureMemo` (one the user started) creates one of its
own for its length and passes it to both listings of the check (`FindOfferingSourcesAsync` and
`IsNewerVersionAvailableAcrossSourcesAsync`), so a source whose sign-in was canceled or rejected is read - and the user
asked - only once even when another source offers the pinned version and the check goes on to look for a newer one
(`AgentControl-RepoCardViewModel-SignInNotGivenStillNeeded`). The sign-in time-out (`TimedOut`) is not treated as a
missing sign-in, because the same kind also reports network and Git time-outs. The
Select Package and Upgrade actions the user chooses use a source registry that may open the dialog
(`AgentControl-RepoCardViewModel-BackgroundChecksNeverPrompt`). A server that answers 403
(`PackageSourceFailureKind.AccessDenied`: signed in, no permission to read the feed) sets `SourceProblem` to the
provider's message (which carries the server's reason) whether or not the check may prompt, with no sign-in offer and
`SourceNeedsSignIn` false, because signing in cannot help
(`AgentControl-RepoCardViewModel-AccessDeniedShown`). The same holds when the 403 is read while a candidate's files
are acquired to verify the pin (`FindVerifiedSourceAsync`, below): the other candidates are still tried, but when none
verifies the first refusal is rethrown (a refusal while a source was listed counts too), so the check reports it and
the launch warning carries the reason.
A source that cannot be read is skipped, so one
unreachable share never hides what the others offer; but when nothing offers the pinned version and a source
failed, nothing is known ("no source offers it" would be a false statement), so the check fails like any other read
failure ("Update check failed", or the sign-in hint above) instead of showing the "no source offers" problem. A pin
whose version does not parse as a version is left to the normal result: "not listed" says nothing about it.

The tag of the pinned version is not stored in the pin: for the tooltip it is derived from the supplying Git
source's tag pattern as configured now (`PinnedTagName`). There is no moved-tag state: the card neither compares
commits nor shows a warning for a tag that moved. The only thing to prove is that the delivered files were not
tampered with, and the files identity does that for every kind of source, so a moved tag or a republished package that
delivers different files is caught where the files would be applied (the restore before launch and Upgrade refuse
them, Change package asks) and one that delivers identical files is irrelevant.

The `PackageVersionCache` answers the background check, which is cheap, from a listing it read less than five
minutes ago (older entries are read again). A package published after the listing - a new NuGet version, a zip added to
a folder, a pushed tag - is only visible in a fresh listing, so the optional
`relistSources` parameter (true for the
**Refresh** command and for the refresh after a pull) discards the cached entries of *every configured source* -
`PackageVersionCache.Invalidate(sourceAlias)`, which also stops a read already in flight from putting an
older answer back - before the check, so that newly published versions show up at once
(`AgentControl-RepoCardViewModel-RefreshRelistsSources`).
A `GitRemoteException` of
kind `GitTooOld` found by the check
becomes a source problem with the exception's secret-free message and no sign-in hint
(`AgentControl-RepoCardViewModel-GitTooOldProblem`, `-GitTooOldNoUpgrade`).

**Launch**: Launches the configured agentic CLI tool in the repo's working directory.

- *Parameters*: None (bound to `LaunchCommand`).
- *Returns*: `void`.
- *Postconditions*: On success, `StatusMessage` is set and the launch time is recorded through the owner
  (`RecordLaunched`: the stamp goes through the owner, which applies it and saves it in the background, then
  `LastLaunchedUtc` is set and `LaunchRecorded` raised - the stamp only records the launch, the main view-model
  does not listen and the card never moves; when the owner refuses it the stamp is not recorded and the process was
  launched all the same,
  `AgentControl-RepoCardViewModel-Launch`, `-ChangeSavedBeforeApplied`); on failure, `ErrorOccurred` is raised.

Inside the card's cancelable busy operation ("Preparing agent files..."), first waits for the card's repo state that
is queued or being read (`EnsureCurrentRepoStateAsync` through `RunOperationAsync`, so the committed-files decision and
the pin are current; a folder that turned out missing launches nothing and says "This repo's folder could not be
found; nothing was done."), then calls `EnsureAgentFilesSyncedBeforeLaunchAsync`, then resolves the shell/agent command
and starts the process (through the injected
`IAgentToolProcessStarter`) unless the outcome is `LaunchCanceled`. `LaunchAgentToolAsync` reads the settings and
resolves the command on the UI thread, then detects the shell, builds the start information and starts the process
in one `_backgroundWork` step (a `PATH` probe and a process start, neither of which may freeze the window); a
failure of that step is reported, and the launch recorded, back on the UI thread
(`AgentControl-RepoCardViewModel-ActionIoInBackground`). The shell is detected by the injected
`ShellDetector`; the keep-shell-open setting is read from the live settings at that moment and passed to
`BuildProcessStartInfo`, so a change applies from the next launch (`AgentControl-RepoCardViewModel-KeepShellOpen`).
The starter and the detector are optional constructor parameters that default to the real ones, which is what the
application uses; tests pass a recording starter and a deterministic detector so no process is ever started. The
agent-package state never gates the launch - a missing pin, committed agent files, a user who keeps files that differ,
a user who cannot be asked, and the user canceling the wait for the check ("Agent file sync was canceled; launching
anyway.") all launch. There is exactly one exception, decided by the user: agent files that were needed could not be
installed and the user answered Cancel to "Launch anyway?". Then nothing is launched, no launch is recorded and
`StatusMessage` says "Launch canceled; the agent files were not restored."
(`AgentControl-RepoCardViewModel-OfferLaunchAnywayOnRestoreFailure`). This amends the earlier rule that launching is
never blocked by agent-package sync state; see the *Verify installed agent files before launch* decision in
architecture.md.

**EnsureAgentFilesSyncedBeforeLaunchAsync** (internal): Verifies, before `Launch` spawns the process, that the agent
files physically in the repo's four managed agent folders are the ones the pinned package delivers, and repairs
them or asks when they are not.

- *Parameters*: `CancellationToken` — cancels hashing the installed files, reading the sources and waiting for an
  answer; once the copy into the repo has started it is not interrupted, so a repo is never left half extracted.
- *Returns*: `Task<AgentFilesSyncOutcome>` — `Skipped` (committed files, no pin, or an older pin whose folders all
  exist), `InSync`, `Restored`, `Updated`, `KeptCurrentFiles`, `FailedLaunchAnyway` or `LaunchCanceled`; only
  `LaunchCanceled` stops `Launch`.
- *Preconditions*: none beyond a constructed card; the folder existence of the repo is checked by the commands'
  `CanExecute`.
- *Postconditions*: the checks run in this order and the first that applies wins
  (`AgentControl-RepoCardViewModel-EnsureSyncedBeforeLaunch`):

  1. `HasCommittedAgentFiles`: the managed folders are never touched (no delete, no extract) and `StatusMessage` notes
     the skip. Outcome `Skipped`.
  2. No pin (`PinnedPackageName` is `null`): an acceptable state, not an error; `StatusMessage` notes that launch
     proceeds without managed agent files. Outcome `Skipped`.
  3. `PackageContentExtractor.HasInstalledFiles` is `false` (the folders are absent, empty or hold only empty
     folders): silent restore of the pinned package (below), because nothing can be lost. Outcome `Restored`, or a
     failure (below).
  4. The pin records no files identity (an older pin, or a legacy `sha256:` identity; the pin is read on a worker):
     there is nothing to compare. When all four folders exist (`PackageZipExtractor.AllManagedFoldersExist`, asked on a
     worker) the launch proceeds with no package
     access and `StatusMessage` says the files cannot be verified (`Skipped`); when a folder is missing the package is
     restored silently (`Restored`, or a failure).
  5. The pin records a files identity: `PackageContentIdentity.ComputeInstalledFilesIdentity` hashes the managed
     folders on a worker thread and the result is compared with the pin's identity. Equal: launch with no prompt and
     **no access to any package source** (no source registry is even built). Outcome `InSync`.
  6. The identities differ (a file missing, changed or extra) or the installed files cannot be read (a link, an I/O
     failure, a case collision): the Keep/Update question below, asked on every launch. Outcome `KeptCurrentFiles`,
     `Updated`, or a failure.

  Check 3 comes before check 4 so that an empty or absent set of folders is repaired for every pin; check 4 exists
  because without an identity the files can only be compared with a package, and obtaining the package costs a source
  listing or a download on every launch (`AgentControl-RepoCardViewModel-PinWithoutIdentityKeepsFolderCheck`). Choosing
  the package again with Select Package, Change package or Upgrade records an identity and turns the full check on; a
  launch never writes the pin. Folder existence is no longer the "in sync" test, because a repo whose folders existed
  but held only part of the files (an interrupted extraction has no rollback) looked synced and was launched forever
  without a repair (`AgentControl-RepoCardViewModel-VerifyFilesAgainstPinIdentity`). The hash covers exactly the files
  `PackageContentExtractor.Extract` writes, as raw bytes, with the same path rules as the pin's identity, so an
  untouched extraction of a zip, NuGet or Git package equals the recorded identity by construction and the repo's own
  `AGENTS.md`, other `.github` content and empty folders take no part. `HasInstalledFiles` and the hash run through the
  background work runner, so the window stays responsive, and the hash observes the operation's cancellation
  (`AgentControl-RepoCardViewModel-VerifyOffUiThread`, `AgentControl-RepoCardViewModel-NoPackageAccessWhenInSync`).
- *Keep/Update question* (`AskKeepOrUpdateAsync`): raises `AgentFilesChoiceRequested` with an
  `AgentFilesChoiceRequest` whose message names the repo, the pinned package and version, says that files may be
  missing, changed or added (for example because the user is trying out new agent files), says why when the
  files could not be read, and explains both choices; the confirm button reads "Update from package" and the decline
  button "Keep current files", which is the default and what Escape and closing the window answer. The question is
  asked again on every launch while the difference persists - nothing is remembered, because remembering would let the
  original defect hide again. *Keep*: `StatusMessage` "Agent files differ from the pinned package; keeping your
  current files." and `KeptCurrentFiles`. With no subscriber (a host that cannot ask) the files are kept the same way
  and no package is touched. *Update*: the restore below, then `StatusMessage` "Agent files updated from {package}
  {version}." and `Updated`
  (`AgentControl-RepoCardViewModel-AskKeepOrUpdateOnMismatch`).
- *Restore* (`RestorePinnedFilesAsync`): asks the configured sources which offer the *currently pinned* package and
  version (never the latest; `GetVersionsAcrossSourcesAsync` over all sources, the card's last supplier tried first,
  otherwise Settings order), deletes and re-extracts it directly via `PackageContentExtractor.Extract` over the reader
  the chosen provider returns, without displaying release notes but still calling `MaybeOfferAgentsMdTemplateAsync`.
  Existing caches are reused; nothing is forced to download again, and a package is obtained only on this path. It
  returns a `RestoreResult` (succeeded, or a plain-language reason plus the passive sentence below). The source is
  chosen by the identity the pin recorded (see *Portable pins*): with a files identity, the candidates are acquired in
  that order and the first whose
  files' identity equals the pin's wins - a package name and version is never enough. When no configured source offers
  the version (or none is configured) nothing is extracted and the reason says "No configured source offers {package}
  {version}. ..."
  (`AgentControl-RepoCardViewModel-UnresolvedPinExplained`). When some offer it but none delivers the recorded files,
  the version the repo is pinned to now delivers different files: nothing is extracted, a warning is logged and
  the reason says in plain language that no configured source delivers the package with the files this repo was
  set up with, that it now contains different files than the copy this repo was set up with although the version
  number is the same, that the package may have been republished, and the advice to ask the maintainer for a new
  version or - if the files are trusted - to accept them with the card menu's "Change package..."; the pin is
  untouched (`AgentControl-RepoCardViewModel-RefuseChangedContent`). That refusal is one of the failure reasons. A pin
  that recorded no identity of its files (an older pin; nothing to verify) is restored without any
  warning and is never refused: it uses the source the card was last supplied from if that source offers the version,
  otherwise the source the older file named (`RepoPin.LegacySource`, a hint read from the file; "Default" for a pin
  written before sources existed) if it offers it, otherwise the first source that offers it. The
  restore **never writes the pin**, whatever the outcome - it records no source in the pin at all - because
  recording an identity here would change a file under version control every time the tool is launched, so such a pin
  adopts an identity only at the next Select Package, Change package or Upgrade
  (`AgentControl-RepoCardViewModel-LaunchSyncNeverWritesPin`, `AgentControl-RepoCardViewModel-AdoptMissingIdentity`).
  After a successful restore the card remembers the source it
  used as its supplier, in the user's own settings. The restore includes the AGENTS.md template offer it may
  raise: the card remembers that the open offer came from the restore, and a decline of such an offer is not
  persisted (the offer can only return when a later restore happens), whereas declining the offer raised by an
  explicit apply is recorded in the pin as before.
- *Restore failure* (`RestoreOrAskAsync`): a restore that fails - no source is configured, none offers the version, a
  source cannot be read, none delivers the recorded files, or the copy fails (`InvalidOperationException`,
  `DirectoryNotFoundException`, `IOException` and `UnauthorizedAccessException` are all caught; the last two used to
  escape and surface as "The operation failed") - raises `AgentFilesChoiceRequested` with the plain-language
  reason followed by a sentence: after a restore (`updateInstalledFiles` false) that the agent tool would start without
  (all of) the files; after a chosen update (`updateInstalledFiles` true) that the files could not be updated, that the
  files in the repo may be partially updated or incomplete (the update may already have deleted the managed folders and
  extracted only part of the package) and that launching anyway starts the tool with the files as they are now. Both end
  with "Launch anyway?". The confirm button reads "Launch anyway"
  (`FailedLaunchAnyway`) and the decline button "Cancel", the default and the answer of Escape (`LaunchCanceled`).
  With no subscriber nobody can be asked, so the failure is reported passively through `ErrorOccurred` - the reason
  followed by the old sentence ("Launching without syncing agent files.", "Launching without them." plus the advice,
  or "Launching anyway.") - and `FailedLaunchAnyway` is returned, so a host that cannot ask is never blocked
  (`AgentControl-RepoCardViewModel-OfferLaunchAnywayOnRestoreFailure`).
- *Logging*: information for in-sync, kept, updated and restored (repo name and the short `Describe` form of the
  identities, never a full hash and never a secret), warning for a mismatch and for a restore failure.
- Marked `internal` rather than `private` so it can be unit-tested directly, separated from
  `Launch`'s process-spawning side effect, mirroring `AgentToolLauncher.BuildProcessStartInfo`'s
  own precedent.

**Pull**: Runs `git pull` in the repo, then refreshes the whole card the way `RefreshAsync` does
(`AgentControl-RepoCardViewModel-Pull`). Reports success/failure via `StatusMessage`, never throwing for a failed pull.
A pull can change the pin file, the branch, which agent files are committed and the working tree, so after every
completed pull - a refused one too, because a merge that stopped on a conflict has already changed the working tree and
may have written conflict markers into the pin file - it runs the shared private refresh core (the repo state through
the queue at `UserAction`, then the upgrade check with `allowPrompt: true` and `relistSources: true`, the very sequence
behind `RefreshAsync`; `AgentControl-RepoCardViewModel-PostPullRefreshQueued`). Before the pull, the card waits for its
repo state that is queued or being read (`EnsureCurrentRepoStateAsync`) and pulls only when a working tree that was
checked is still clean ("Pull is not available: the working tree has uncommitted changes or its Git status could not be
read." otherwise, `-PromoteAndAwait`). The core runs inside the pull's own busy operation and does not take `IsBusy`
again, so there is no nested operation to be refused. The user explicitly acted, so, like Refresh, the check may ask for
a sign-in and reads every source again. The refresh token is the operation's token (the pull itself is never interrupted
and has no Cancel button; only `Retire` or the caller's token can cancel the refresh part). A pull that has completed
cannot be undone, so canceling the refresh part never loses its outcome: the cancellation is caught inside the pull
operation (it does not reach the generic "The operation was canceled." handling), the pull's `StatusMessage` and
`LastActionFailed` are kept, the working-tree status is still read through the queue at `UserAction` (cheap, and the
most direct effect of a pull) unless the card was retired - a retired card checks nothing - and the upgrade state stays
as it was, as for a canceled Refresh. The refresh must not replace the pull's outcome: `StatusMessage` and
`LastActionFailed` keep the pull's result, and the only status text the refresh can set - a failure to read the pin file
the pull just changed - is appended after it. A pull that could not be started at all (`InvalidOperationException` from
`GitClient.Pull`) is reported through `ErrorOccurred` and refreshes nothing.

**Upgrade**: Finds the newest version of the pinned package across all configured sources that offer it (a tie keeps
Settings order), then
applies it from the source that offers it via `ApplyPackageAndShowReleaseNotesAsync`
(`AgentControl-RepoCardViewModel-Upgrade`, `-UpgradeAcrossSources`). It first waits for the card's repo state that is
queued or being read (`EnsureCurrentRepoStateAsync`); when that read found another pin than the card showed when the
user clicked, nothing is upgraded and the card says "The pinned package changed; check for an upgrade again."
(`-PromoteAndAwait`). A package no source offers, or a failing source, is
reported through `ErrorOccurred`; an upgrade to the very version the repo is pinned to whose files differ from the
recorded identity is refused (see `ApplyPackageAndShowReleaseNotesAsync`).

**ApplySelectedPackageAsync**: Waits for the card's repo state that is queued or being read (or reads a state that
was never read, `EnsureCurrentRepoStateAsync`; a missing folder stops it, `-PromoteAndAwait`), then resolves the exact
user-selected package at the chosen source and applies it via `ApplyPackageAndShowReleaseNotesAsync`.

- *Parameters*: `PackageReference selection` (source alias, package name, version), a
  cancellation token and `acceptContentChange` (default `false`).
- *Postconditions*: On success, the pin and release notes are updated exactly as `Upgrade`
  (`AgentControl-RepoCardViewModel-ApplySelectedPackage`), the pin recording only the selection's package name,
  version and files identity - the source it was selected from is remembered as the card's supplier in the user's
  own settings, never in the pin;
  on a version no longer available at the source, raises `ErrorOccurred` without mutating the
  existing pin; cancellation leaves the pin unchanged. When the selection is the version the repo is pinned to
  and its content differs from the recorded identity (whichever source it comes from), nothing is changed and
  `ContentChangeConfirmationRequested` is raised with the selection and a plain-language question (the safe answer,
  No, is the default); the view layer
  calls this method again with `acceptContentChange: true` if the user agrees
  (`AgentControl-RepoCardViewModel-ConfirmChangedContent`, `-ApplyConfirmedContent`). With no subscriber there is nobody
  to ask, so the change is refused with `ErrorOccurred` instead (`-RefuseChangeWithoutAsking`).

**ApplyPackageAndShowReleaseNotesAsync** (private): Shared extract-and-pin sequence reused by `Upgrade` and
`ApplySelectedPackageAsync`: first loads the repo's existing pin (a newer-schema pin aborts here with its actionable
message while the repo is still untouched; a corrupt one is tolerated and replaced), then - before anything is
acquired - asks git which managed folders are tracked and, if any are, asks the user (see **Converting committed agent
files** below), acquires the package from its provider, compares the acquired content's identity with the pin's when the
pin is for this very package version, from any source (`ContentChangedSincePinned`; the files identity does not depend
on the source, so the same version from another source is compared too; a different version, a pin without an identity
and a reader without one are never a change) and, on a change, applies the requested `ContentChangeHandling` before
anything is touched - `Refuse` (Upgrade: log a warning, `ErrorOccurred` saying the package may have been republished,
that nothing was changed and that "Change package..." accepts it, without a hash or any advice to edit the pin file;
`AgentControl-RepoCardViewModel-RefuseChangedContent`, `-RefuseChangedContentMessage`), `Ask` (Select Package / Change
package: raise `ContentChangeConfirmationRequested`, return) or `Accept` (the user already confirmed: log and continue);
then, for a repo whose managed folders are tracked and whose conversion the user confirmed, stops git tracking them
immediately before it extracts the package (blind-delete-and-replace), updates the loaded pin in place with the
package's name, version and content identity (replacing whatever was recorded before, including nothing or an older kind
of identity, `AgentControl-RepoCardViewModel-RecordContentIdentity`), and then, in one worker step
(`WriteAppliedPackage`), proactively ensures the repo's `.gitignore` covers the four managed agent folders
(`GitIgnoreEnsurer.Ensure`; a failure is carried back and reported as a non-blocking `ErrorOccurred`, never aborting the
steps that follow), saves the pin (so `AgentsMdTemplateDeclined` and any unknown fields are preserved; a `Source` or
`SourceRevision` an older file carried is dropped by the save), reads the release notes and reads the pin back; a
failure to save the pin or to read the release notes is carried back and rethrown on the UI thread, after the
`.gitignore` warning. Back on the UI thread it applies the pin read back (`ApplyPin`, after taking the next cheap-read
generation and recording it as applied, so an older background read cannot overwrite it), makes the applied source the
card's supplier, refreshes the upgrade status, calls `MaybeOfferAgentsMdTemplateAsync` and finally raises
`ReleaseNotesReady` with the new package's release notes. The offer is raised *before* the release notes so the view can
show the modal question at once and hold the release notes back until it is answered
(`MainWindow.ShowReleaseNotesAsync`): the notes window then opens in front as the completion of the upgrade instead of
being covered by, or lost behind, the question (`AgentControl-RepoCardViewModel-AgentsMdOfferBeforeReleaseNotes`). The
acquired package reader stays open until the sequence ends.

**Converting committed agent files** (inside `ApplyPackageAndShowReleaseNotesAsync`): Putting a repo under
package management is impossible while git tracks its managed folders, because `.gitignore` has no effect on tracked
files - the package's files would be invisible to git while the old ones showed as modified or deleted, and a commit
of everything would record a broken mix. The sequence therefore converts such a repo, deliberately:

1. *Fresh check* (`FindTrackedAgentFoldersAsync`): on a worker thread, `GitClient.GetTrackedAgentFolders` asks git
   which of the four folders have tracked files, right now. The cached `HasCommittedAgentFiles` badge is never
   consulted, because it is keyed by the `HEAD` commit and does not notice files staged since. A git that cannot
   answer (not installed, not a repository) counts as "nothing tracked", exactly as the badge treats it, and the
   apply continues as before (`AgentControl-RepoCardViewModel-CheckTrackedFoldersFresh`,
   `-NoConvertWhenNotTracked`).
2. *Ask before anything is acquired* (`ConfirmCommittedFilesConversionAsync`): when folders are tracked, the card
   raises `CommittedFilesConversionRequested` with a `CommittedFilesConversionRequest` whose message names the repo,
   the tracked folders and the package, says AgentControl will stop tracking the folders in git (the files stay on
   disk until the package replaces them), add them to `.gitignore` and apply the package, and that the result is to
   be committed afterwards. The request is answered in place: the operation awaits `request.Answer` while it holds
   the card busy (`IsBusy`), so the card's other actions stay disabled and the operation stays serialized - unlike
   the content-change question, which ends the operation and re-enters it with `acceptContentChange`. With no
   subscriber nobody can be asked, so `ErrorOccurred` explains that confirmation is needed and nothing is changed
   (`-ConfirmBeforeConverting`, `-NeverConvertWithoutAsking`). The question is asked once the existing pin is read
   and before the package is acquired, so declining costs nothing.
3. *Declined*: the method returns having acquired nothing and changed nothing - no git change, no file, no
   `.gitignore`, no pin - and `StatusMessage` says the action was canceled and nothing was changed
   (`-DeclineConvertChangesNothing`).
4. *Agreed*: the package is acquired and passes the content-identity checks as before. A republished version asks its
   own question and ends the apply, so nothing has been untracked at that point; the user's confirmation of the
   changed content re-enters the apply, which asks about the conversion again, because the conversion is only
   confirmed for the apply that carries it out. Immediately before extraction `UntrackAgentFoldersAsync` calls
   `GitClient.UntrackAgentFolders` for exactly the tracked folders (`git rm -r --cached`, index only), so a package
   that could not be fetched or was refused leaves git as it was (`-ConvertTrackedFolders`). A failure is rethrown as
   an `InvalidOperationException` saying AgentControl could not stop git tracking the folders and nothing was
   changed, with git's message; the outer handler reports it through `ErrorOccurred`, and the apply stops before
   any file is replaced, `.gitignore` or the pin is written (`-StopWhenUntrackFails`). If the extraction then fails
   (for example the extractor refuses the package's layout), `RestoreAgentFolderTrackingAsync` puts the folders back
   into git's index with `GitClient.RestoreAgentFolderTracking` (best effort, logged on failure) before the error is
   reported, so a failed apply never leaves the folders' removal staged and no pin is written
   (`-RestoreTrackingWhenApplyFails`).
5. *Afterwards*: the extraction, the `.gitignore`, the pin write and the release notes run as always. Because git's
   index changed, a `finally` clause on every way out of the apply awaits `RefreshGitStateAfterUntrackAsync`: it
   invalidates the card's `CommittedAgentFilesCache` entry and re-reads, through the queue at `UserAction` while the
   card is still busy, git's answers about the branch and the committed agent folders (so the "Committed agent files"
   chip clears - `git ls-files` reads the index) and the working tree (so the "Uncommitted changes" chip shows,
   expectedly). On success `StatusMessage` is the usual success message followed by a sentence saying the agent folders
   are no longer tracked by git and that committing the change (the deletions, `.gitignore` and `.agentcontrol.json`)
   finishes it (`-ConvertedRepoStatus`).

Launch behavior is unchanged: `EnsureAgentFilesSyncedBeforeLaunchAsync` still skips the sync for a repo whose badge
shows committed agent files and never converts anything.

**MaybeOfferAgentsMdTemplateAsync** (private): Decides whether to offer the package's optional
root-level `AGENTS.md` template, called immediately after every successful extraction in both
`ApplyPackageAndShowReleaseNotesAsync` and `RestorePinnedFilesAsync` (the restore or update before launch) —
never as an independent, standing per-launch poll.

- *Parameters*: `IPackageContentReader reader` — the package just successfully extracted; `fromLaunchResync`.
- *Returns*: `Task`, completed once the offer was raised or found not to apply.
- *Postconditions*: On a worker (`FindAgentsMdTemplateToOffer`), finds nothing to offer if the repo already has a
  root-level `AGENTS.md` file, or if the repo's pin records a prior decline (`AgentsMdTemplateDeclined == true`), or if
  the package has no root-level `AGENTS.md`; otherwise reads the template via
  `PackageContentExtractor.ReadAgentsMdTemplate`. Back on the UI thread it raises `AgentsMdTemplateOfferRequested` with
  its content (`AgentControl-RepoCardViewModel-AgentsMdTemplateOffer`, `-ActionIoInBackground`).
- A failure of the check (e.g. a transient read error) is reported through `ErrorOccurred` and never aborts the pin
  write, release-notes display, or launch that precede/follow it.

**AcceptAgentsMdTemplateAsync**: Writes the user-accepted `AGENTS.md` template to the repo root,
called by the view layer after the user answers "Yes" to the `AgentsMdTemplateOfferRequested`
prompt.

- *Parameters*: `string templateContent`.
- *Returns*: `Task`, completed once the outcome is shown.
- *Postconditions*: On a worker (`WriteAgentsMdTemplate`), writes `templateContent` verbatim to `AGENTS.md` at the
  repo root via a create-new (never-overwrite) file write, never into any of the four managed folders
  (`AgentControl-RepoCardViewModel-AcceptAgentsMdTemplate`, `-ActionIoInBackground`). Race-safe against the gap
  between `MaybeOfferAgentsMdTemplateAsync`'s existence check and this write: opening the file with
  `FileMode.CreateNew` is isolated into its own try/catch, separate from the subsequent write,
  so that only a failure to *create* the file (because it already exists) is ever reported as
  the non-destructive "AGENTS.md already exists" outcome; a failure during the write/flush step
  that follows a successful create is always reported via `ErrorOccurred` as a genuine error,
  never misclassified as a pre-existing file. The worker returns the outcome (`AgentsMdWriteOutcome`) and the
  exception behind it; the status, the error and the log line (`Information` on success or the non-destructive
  outcome, `Error` on a genuine failure) are applied on the UI thread.

**DeclineAgentsMdTemplateAsync**: Persists the user's decision not to adopt the template, called by
the view layer after the user answers "No".

- *Parameters*: None.
- *Returns*: `Task`, completed once the decline was recorded (or not needed) or the failure reported.
- *Postconditions*: Does nothing for an offer raised by the launch re-sync (which never writes the pin). Otherwise,
  on a worker, loads the repo's existing pin (or constructs a minimal one from the card's current
  `PinnedPackageName`/`PinnedPackageVersion`, read on the UI thread first, if none exists yet), sets
  `AgentsMdTemplateDeclined = true`, and saves it via `RepoPinStore.Save`
  (`AgentControl-RepoCardViewModel-DeclineAgentsMdTemplate`, `-ActionIoInBackground`). Never writes an `AGENTS.md`
  file. This flag is never reset back to `false` by any code path in this class, per the feature's
  explicit scope — on failure, raises `ErrorOccurred` rather than throwing.

**SwitchBranch request** (bound to `SwitchBranchCommand`, a `RelayCommand`, executable while `!IsMissing && !IsBusy &&
HasRepoState`; its `CanExecuteChanged` is raised wherever those change): raises `SwitchBranchRequested` for the view
layer to show the branch dialog and does nothing else - never reads git or the disk
(`AgentControl-RepoCardViewModel-SwitchBranchRequest`). `SwitchBranchRequested` is cleared by `Retire` like the other
requests.

**Status badges** (`ShowBusyBadge`, `BusyBadgeText`, `ShowErrorBadge`, `ErrorDetail`, `ErrorBadgeAccessibleName`,
`SkipReason`, `ShowSkippedBadge`, `SkippedBadgeTooltip`, `SkippedBadgeAccessibleName`): the card draws no status line,
so these derived properties are everything the view shows of what the card is doing. `ShowBusyBadge` is
`IsBusy || IsRefreshing || IsCheckingUpgrade` and `BusyBadgeText` the operation's text (`BusyMessage`), else
"Refreshing...", else "Checking for updates..."; their setters raise both. `ShowErrorBadge` is `LastActionFailed` or a
git problem (`_shownGitProblem`, git did not answer in time); `ErrorDetail` is the redacted text of the last
`ErrorOccurred`, else the redacted `StatusMessage` (a failed pull, a failed clean), else the git problem, and `null`
when there is no failure; `ErrorBadgeAccessibleName` is `Failed: ` and the detail. `SkipReason` is set by
`MarkSkipped(reason)` (which also sets `StatusMessage` to `Skipped: {reason}`) and is not an error: `LastActionFailed`
stays `false` and `Status` is unchanged. `RunOperationAsync` clears `LastActionFailed` (which clears the stored error)
and `SkipReason` when the next operation starts, so an old problem never outlives the next try
(`AgentControl-RepoCardViewModel-StatusBadges`). `StatusMessage` is still set as before and still raised through
`HasStatusMessage`, but the window does not draw it.

**Clean request** (bound to `CleanCommand`, a `RelayCommand`, executable while `!IsMissing && !IsBusy && HasRepoState`,
like the switch-branch request): raises `CleanRequested` and does nothing else. `CleanMenuText` ("Clean..." or "Clean
{n} selected repos...") and `CleanMenuTooltip` follow `SelectionSize` (`AgentControl-RepoCardViewModel-CleanRequest`).

**PreviewCleanAsync** (internal, `CancellationToken`): Asks what a clean would remove. Returns
`CleanPreviewResult(Kind, Preview)` with `Kind` `Busy` when the card is busy (nothing started), `NotRun` when the
operation did not run (a missing folder, a retired card, the user canceled), `Failed` or `Ready`. It is an operation of
the card (`RunOperationAsync("Checking what Clean would remove...", cancelable: true, ..., NoFurtherStateCheck)`), and
the dry run is a `CleanPreview` job of the shared queue (`RunJobThroughQueueAsync`, below). A dry run git refuses, a
timeout, git that cannot be started or a folder that is not a repository root (`ArgumentException`) marks the card as
failed through `FailQuietly` (the redacted text becomes `StatusMessage` and `LastActionFailed` is set - no
`ErrorOccurred`, so no message box) and gives `Failed`; an empty list sets `StatusMessage` to "Nothing to clean."
(`AgentControl-RepoCardViewModel-CleanPreview`).

**CleanAsync** (internal, `CancellationToken`): Removes the repo's untracked and git-ignored files as an operation of
the card (`"Cleaning..."`, not cancelable, `NoFurtherStateCheck`); `GitClient.Clean` is a `Clean` job of the queue. The
outcome is `Cleaned.` or `Clean failed: {git's reason}` (`LastActionFailed`), and in both cases the card is refreshed in
full (`RefreshKeepingOutcomeAsync`, the refresh `PullCoreAsync` also uses: it restores the outcome as the status after
the refresh, absorbs a canceled refresh by reading the working tree anyway, and appends a pin-file read failure),
because a clean that stopped part-way has still removed things. A timeout reads the card again and marks it failed; git
that cannot be started or a folder that is not a repository root is a failed card too
(`AgentControl-RepoCardViewModel-Clean`).

**PullFastForwardOnlyAsync** (internal, `CancellationToken`): The card's part of a group's Pull all; returns
`PullAllCardResult(Kind, Reason)` with `Pulled`, `UpToDate`, `Skipped`, `Failed` or `Canceled`, and never throws. A busy
card is skipped at once with "Busy with another operation." (clearing a failure it was showing, as starting an operation
does, so the Failed and Skipped badges never show together) and nothing starts. Otherwise it is an operation of the card
(`"Pulling..."`, cancelable, `NoFurtherStateCheck`, so the busy badge shows from the moment it starts, also while the
pull waits in the queue), and `GitClient.PullFastForwardOnly` is a `PullFastForward` job of the queue. `Pulled` runs
`RefreshKeepingOutcomeAsync` (the same full refresh as after a Pull); every other outcome first re-reads the working
tree (a `WorkingTree` read through the queue at user-action priority), because git has just looked at it and the card's
own view may be out of date - the files can have changed on disk since the card last read them, and a stale
"Uncommitted changes" badge would otherwise stay beside the new skipped badge; `UpToDate` sets the status; a skip calls
`MarkSkipped` (skipped badge with the reason, not an error); a failed outcome, a timeout or git that cannot be started
is `FailPull` (error badge). An operation that did not run is reported from the runner's explicit outcome
(`RunOperationForOutcomeAsync`, below), never from the card's status text: `Canceled` is `Canceled`, `Refused` (a
missing folder, a removed card) is a skip with the refusal's reason, and `NotStarted` (another operation holds the
card) is the busy skip (`AgentControl-RepoCardViewModel-PullFastForwardOnly`). The busy skip is shared with
`RefreshAsPartOfGroupAsync` and `SwitchBranchAsPartOfGroupAsync` through `SkipBecauseBusy` (the `BusyReason` constant).

**RefreshAsPartOfGroupAsync** (internal, `PackageSourceReadRound`, `CancellationToken`): The card's part of a group's
Refresh; returns `RefreshAllCardResult(Kind, Reason)` with `Refreshed`, `Skipped`, `Failed` or `Canceled`, and never
throws (a null round is an `ArgumentNullException`, a programming error). A busy card is skipped at once through
`SkipBecauseBusy` and reads nothing. Otherwise it is an operation of the card (`"Refreshing..."`, cancelable, no state
check - the same as `RefreshAsync`) running `RefreshCoreAsync(round, token)`: the same repo-state read as the card's own
Refresh (`RefreshRepoStateForUserAsync`, through the queue at `UserAction` priority), then, instead of
`RefreshUpgradeStatusAsync(relistSources: true)`, the check
`RefreshUpgradeStatusAsync(allowPrompt: true, failureMemo: round.Failures)` inside `round.RunInSourceTurnAsync`, so the
round's cards read the package sources one after the other and are answered from the listing the first card of the
package read (the round's owner invalidated the cache once), and a sign-in failure an earlier card met on a source is
given to this card's package too. The operation's body returns what the refresh found once it ran to its end
(`DescribeGroupRefreshResult`: with `ShowErrorBadge` - git did not answer a read in time, which the never-faulting reads
record as the card's git problem - `Failed` with `ErrorDetail`; otherwise `Refreshed`), and the runner's outcome tells
the rest directly: `Canceled` is `Canceled` (the runner also shows the status "The operation was canceled."; the source
was not read when the cancel came before the check), and `NotStarted` is the busy skip. Source problems stay on the
source-problem chip, as after the card's own Refresh, and are not failures. An exception that escapes the operation is
logged and becomes `FailQuietly("Refresh failed: ...")` - the error badge, no message box, since the group's summary
reports it - and a `Failed` result (`AgentControl-RepoCardViewModel-RefreshAsPartOfGroup`). `RefreshCoreAsync(token)` is
`RefreshCoreAsync(null, token)`, so `RefreshAsync` and the refresh after a pull are unchanged.

**The group's source-read round** (`PackageSourceReadRound`, an explicit dependency for the operation): What the cards
of one group action that reads package sources - a group's Refresh or a group's Switch branch - share is a
`PackageSourceReadRound` (a unit of the `AgentPackageManagement` subsystem, see its own design), created and owned for
the action by the `GroupOperationRunner` and handed to each card's `RefreshAsPartOfGroupAsync` or
`SwitchBranchAsPartOfGroupAsync`. The card only uses it: `RefreshCoreAsync` runs its upgrade check through
`round.RunInSourceTurnAsync`, passing its `PinnedPackageName`, the aliases of `GetEffectiveSources()` and the check with
`failureMemo: round.Failures`. The turns, the memo replay and the per-source sign-in failures are the round's.
`RefreshAllCardKind` / `RefreshAllCardResult` are the result types, next to `PullAllCardKind` / `PullAllCardResult`.
`RefreshKeepingOutcomeAsync` takes an optional round too, which it passes to `RefreshCoreAsync`, so the refresh after a
group's switch reads the sources in the group's round while a pull or a clean still relists on its own.

**ReadBranchesForGroupAsync** (internal, `fetchFirst`, `CancellationToken`): The read a group's Switch branch dialog
makes of this repo (`AgentControl-RepoCardViewModel-ReadBranchesForGroup`); returns a `RepoBranchSnapshot`. It refuses a
missing folder with `InvalidOperationException`; otherwise it builds the card's `GitClient` on the UI thread and runs,
through `RunJobThroughQueueAsync` at `UserAction` priority, first - when `fetchFirst` - a `RepoRefreshKind.Fetch` job
(`GitClient.Fetch`), whose failure, time-out or start failure becomes the snapshot's `FetchProblem` ("Fetch failed:
...", logged as a warning) rather than an exception, then one `RepoRefreshKind.BranchListing` job that reads
`GetBranches` and `IsWorkingTreeClean`, so the two answers describe the same moment. Each job gets a token linked from
the queue's and the caller's (`RunWithLinkedCancellation`), so closing the dialog kills a running fetch or read; a job
given up while it waits starts no git. The card is not held busy and nothing is cached: every call reads git again.

**SwitchBranchAsPartOfGroupAsync** (internal, `branchName`, `PackageSourceReadRound`, `CancellationToken`): The card's
part of a group's Switch branch (`AgentControl-RepoCardViewModel-SwitchBranchAsPartOfGroup`,
`-SwitchBranchAsPartOfGroupFailures` and `-SwitchBranchAsPartOfGroupCancel`); returns
`SwitchBranchAllCardResult(Kind, Reason)` with `Switched`, `AlreadyOn`, `Skipped`, `Failed` or `Canceled`, and never
throws for a failure. A busy card is skipped through `SkipBecauseBusy` (the runner's `NotStarted`) and starts no git.
Otherwise it is an operation of the card ("Switching to {branch}...", cancelable, `NoFurtherStateCheck`) through
`RunOperationForOutcomeAsync`, whose outcome is mapped directly: `Completed` is the switch's own result, `Canceled`
(canceled while the card waited for its pending state reads) is `Canceled`, and `Refused` (a missing folder, a removed
card) is a skip with the refusal's reason. The operation runs `SwitchBranchAsPartOfGroupCoreAsync`, the group's thin
wrapper around the shared switch execution (`ExecuteSwitchAsync`, see **Switch execution** below): its job
(`RunGroupSwitchJobThroughQueueAsync`) is one `RepoRefreshKind.SwitchBranch` job at `Visible` priority
(`RunGroupSwitchJob`) that reads `GetBranches` and `IsWorkingTreeClean` again, decides with
`GroupBranchCoverage.PlanSwitch`, and only for `SwitchLocal`/`SwitchRemote` runs `GitClient.SwitchBranch` (with
`CancellationToken.None`, so a started switch is never interrupted). The job runs with a token linked from the queue's
shutdown and the operation's token (`RunWithLinkedCancellation`), so Cancel stops the live read, and the job checks that
token once more immediately before it asks git to switch: a group's switch canceled while the job waits, while it reads
or between the read and the switch switches nothing and ends `Canceled`; once git has been asked to switch, Cancel no
longer reaches it. A read that fails or times out inside the job is returned as the job's problem, nothing changed, and
a branch name the git client refuses (`ArgumentException`) is the problem "Could not switch to 'x': the branch name is
not valid. Nothing was changed.". The wrapper maps the execution's outcome, every problem on the error badge only (no
`ErrorOccurred`, since the group's summary reports it): `NotAttempted` goes to `DescribeGroupSwitchNotAttempted` -
`AlreadyOn` sets the status "Already on 'x'." only; a skip plan is `MarkSkipped` with the plan's reason ("Uncommitted
changes.", "No branch 'x' in this repository.", "'x' is on several remotes (...); switch this repository from its
card."), and a job problem is `FailSwitch` with the problem; a refusal or a time-out is `FailSwitch` with the
execution's message (the error badge through `FailQuietly`); git that cannot be started for the switch itself is
`FailSwitch(DescribeJobFailure("Switch", ...))`; a switch that was made is `Switched` with "Switched to branch 'x'.",
after the execution's refresh in the group's round, so the branch chip, the pin of the new branch and the launch that
follows that pin are current (`AgentControl-RepoCardViewModel-SwitchBranchFollowsPin`); a job given up before git was
asked to switch is `Canceled` with the status "Switch canceled.". Every text of git that reaches the badge, the result
or the log (a refusal, a fetch or read problem) is redacted (`FirstNonBlank`, `DescribeJobFailure`), because git's
output can carry a credential. `SwitchBranchAllCardKind` / `SwitchBranchAllCardResult` are the result types, next to
`RefreshAllCardKind`.

**RunJobThroughQueueAsync** (private): Runs one git job of the card through the shared `RepoRefreshQueue` without
`IsRefreshing` (these jobs show the operation's own busy text instead). The queue lets a requester leave a job that
already runs, which would throw although git goes on and changes the repo; so a job that has started keeps its own
outcome as the answer (`finished`), and a job that was handed to the background but whose requester gave up before git
started does not start git (`giveUpToken.ThrowIfCancellationRequested()` first in the job). A retired card gives up its
jobs. It relies on the queue never joining two job requests (`AgentControl-RepoRefreshQueue-MaintenanceJobs`): each
request's own delegate is the one that runs, so its `started` and `finished` describe its own job.

**CreateSwitchBranchViewModel** (internal): Builds the
`SwitchBranchViewModel` of the dialog for this repo: the repo's name, a function that reads the branches with this
card's `GitClient` (`GetBranches`, so the git executable and time limits are the card's) and the card's
`IBackgroundWorkRunner`, so the read runs off the UI thread when the dialog loads and the window never builds a git
client (`AgentControl-RepoCardViewModel-SwitchBranchInBackground`).

**SwitchBranchAsync** (public, `BranchChoice`, `CancellationToken`): Switches the repo to the chosen branch as an
operation of the card: `RunOperationAsync("Switching to {name}...", cancelable: false, ..., NoFurtherStateCheck)`, so it
holds `IsBusy`, waits for the card's pending state reads first and does nothing for a missing folder, and an unexpected
failure is reported through `ReportUnexpectedFailure` rather than thrown into the window's fire-and-forget handler. When
the card is already busy (the dialog was answered and then another operation started) the switch is not started and
`StatusMessage` says *Another operation is running on this card; switching to 'x' was not started.*
(`AgentControl-RepoCardViewModel-SwitchBranch`). The core (`SwitchBranchCoreAsync`) is the card's thin wrapper around
the shared switch execution (`ExecuteSwitchAsync`, below) and mirrors `PullCoreAsync`: (1) its job runs
`GitClient.SwitchBranch(path, choice.FullName, choice.IsRemote)` on a worker thread (through the background work runner,
uninterruptible once handed over; `git switch` never forced, `--track` for a remote branch; the path is read on the UI
thread before the worker starts), always attempting the switch the user chose
(`AgentControl-RepoCardViewModel-SwitchBranch`, `-SwitchBranchInBackground`); (2) when git **refused**, nothing was
changed: the execution's text `Could not switch to 'x': {git's message, credentials removed} Nothing was changed.`
becomes the `StatusMessage` and is raised through `ErrorOccurred` (which marks the card as failed and shows the message
box), and no refresh runs (`AgentControl-RepoCardViewModel-SwitchBranchRefused`); (3) when it **succeeded**, the
execution's refresh shows the new branch (`AgentControl-RepoCardViewModel-SwitchBranchFollowsPin`); (4) when git did not
finish within the switch limit, the execution has read the card again and the wrapper sets the `StatusMessage` to its
*Switching to 'x' did not finish within N minutes and was stopped; the result is unknown. The card shows what is on disk
now.* and raises the same text through `ErrorOccurred` - after the re-read, so the card stays marked as failed
(`AgentControl-RepoCardViewModel-SwitchBranchTimeoutRefreshes`); a lock file such as `.git/index.lock` may be left
behind and must be removed by the user once no git runs; (5) git that cannot be started is reported through
`ErrorOccurred` as `Failed to switch branch: ...`, with credentials removed, without a refresh
(`AgentControl-RepoCardViewModel-SwitchBranchGitCannotBeStarted`).

**Switch execution** (`ExecuteSwitchAsync`, private, `SwitchRequest`, `CancellationToken`): The one switch path shared
by the card's own switch and its part of a group's switch. A `SwitchRequest(Name, LoggedName, RunJob, Round)` carries
only what genuinely differs - the branch's user-facing and logged names, how git is asked (`RunJob`, returning a
`SwitchJobResult(Switch, Plan, Problem)`: the card's own switch always asks git, a group's job first decides on a live
read and may not) and the round the refresh after a switch reads the package sources in (`null` for the card alone,
which lists every source again). It runs the job and returns a `SwitchExecution(End, Message, Job, Failure)` for the
caller to report by its own policy (the card's wrapper: status and message box; the group's wrapper: error badge only):
`Canceled` when the job was given up before git was asked to switch; `TimedOut` when git did not finish within the
switch limit (`GitCommandTimeoutException`; the switch was stopped part-way, so unless the card was retired the branch
and working tree are read again through `RefreshRepoStateAsync` at user-action priority, and the message is
`DescribeSwitchTimeout`); `CouldNotStart` with the `InvalidOperationException` when git could not be started;
`NotAttempted` with the job's result when git was not asked to switch; `Refused` when git refused and changed nothing
(no refresh; the message is `Could not switch to 'x': {git's words, credentials removed} Nothing was changed.`, falling
back to the exit code); and `Switched` with `Switched to branch 'x'.` after
`RefreshKeepingOutcomeAsync(..., cheapFacts: true, token, Round)` - the same full refresh as a Refresh (the repo state
through the shared queue at user-action priority: branch, pin file, `HEAD`, committed agent files, working tree; then
the upgrade check, which may ask for a sign-in), so the branch chip, the pin chip (a branch can pin another package
version; the launch re-sync reads the pin at launch, so it follows) and the badges show the new branch; a refresh that
is canceled (the card was retired, or the caller gave up) does not turn the outcome into "The operation was canceled.":
the branch and working tree are still read, except for a retired card, and the refresh never replaces the switch's
status message (a failure to read the new branch's pin file is appended to it). Each outcome is logged (start by the
wrapper; time-out, start failure, refusal and success here).

**SelectPackage** (private, bound to `SelectPackageCommand`): Validates at least one package source is configured,
then raises
`SelectPackageRequested` (a plain event) for the view layer to show the dialog, which starts on
the source that supplies the repo's files (`SupplyingSource`) when one is known
(`AgentControl-RepoCardViewModel-SelectPackage`). The command is executable for any repo that is present and idle,
whether or not it has a pin: for an unpinned repo it is "Select Package...", for a pinned one "Change package..."
(`AgentControl-RepoCardViewModel-ChangePackage`, `-ChangePackageRequest`). Raising the event never reads or writes the
pin; the view layer
passes the supplying source (if any) and the pinned package and version to the dialog so it opens on them, and the
confirmed choice comes back
through `ApplySelectedPackageAsync`, where choosing the pinned version again is the explicit way to accept changed
content (`ConfirmChangedContent`; the content differs when the version now delivers other files, for a Git source for
example because its tag was moved).

**EvaluatePinnedSource** (private): Part of the cheap refresh. It clears the source problem and decides what can be
settled without reading a source: a repo with no pin has no upgrade and no supplier; a remembered supplier that is no
longer configured is forgotten; when no source is configured at all, or the source configuration is invalid,
`SourceProblem` is set at once with the explanation ("No configured source offers {package} {version}. ..." or "The
package sources are not configured correctly: ...") and no upgrade is offered
(`AgentControl-RepoCardViewModel-InvalidSourceConfigurationIsProblem`, `-UnresolvedPinExplained`). Otherwise the
asynchronous check has to ask the sources. An unreachable or failing source is
reported by the background upgrade check as "check failed".

**Portable pins** (`AgentControl-System-PortablePin`, `AgentControl-System-SourcePinIntegrity`). A pin records only the
package, the version and the files identity: aliases and kinds of source are each user's own configuration, and a
teammate may use any alias and any kind of source for the same files, which are matched by content. Resolution is
purely local, from the user's own Settings, wherever the pinned package is acquired or checked:

1. *Which sources offer it.* The configured sources are asked, in Settings order, through
   `PackageVersionCache.GetVersionsAcrossSourcesAsync` (no source is excluded and none is read twice within the
   cache's five minutes; a
   source that cannot be read is skipped and its failure recorded), and only the sources that list the pinned package
   and version are candidates (`FindOfferingSourcesAsync`, which also returns the first listing failure that was a
   refusal of access, used in 2).
2. *Launch re-sync, pin with a files identity* (`FindVerifiedSourceAsync`). The candidates are *acquired* - the card's
   last supplier first, otherwise Settings order - and the first whose reader's `ContentIdentity` compares `Same` with
   the pin's wins and is extracted. A candidate that delivers other files is disposed and passed over; one that fails
   to acquire is skipped, except that a refusal of access (`PackageSourceFailureKind.AccessDenied`, HTTP 403) is
   remembered - whether the source refused while it was *listed* (then it is no candidate; the refusal is passed in from
   step 1) or while its files were acquired: when no candidate matches, the first such refusal is thrown
   (`ExceptionDispatchInfo`) instead of the
   "no matching files" result, because the source that refused may be the one that has the files; the launch warning
   then reads "Failed to sync agent files: {the access-denied message with the server's reason} Launching anyway." When
   none offers the version, the launch warning is "No configured source offers {package}
   {version}. ..."; when some offer it but none matches, the files are refused ("No configured source delivers
   {package} {version} with the files this repo was set up with: ...") and nothing is extracted, the pin is untouched
   and launch continues without the files.
3. *Launch re-sync, pin without a files identity* (an older pin). There is nothing to verify: the last supplier is used
   if it offers the version, else the legacy `Source` hint read from the file (`RepoPin.LegacySource`; "Default" for a
   schema 1 pin) if it offers it, else the first offering source (`ChooseUnverifiedOffer`). It is never refused. Launch
   never writes the pin.
4. *Status and upgrade check, pin with a files identity.* The remembered supplier is accepted as it is while it still
   offers the version (the files are checked whenever they are applied); otherwise the offering sources are verified by
   acquisition as in 2, and the first match becomes the supplier. When none matches the card shows the red "Package
   source problem" with the "No configured source delivers ..." text; when none offers the version, with "No configured
   source offers {package} {version}. Add a source that delivers it in Settings, or use Change package... to select the
   package from a configured source." (a version that does not parse as a version is not judged this way). A pin
   without a files identity takes the supplier as in 3.
5. *Upgrade.* The newest version across all configured sources that offer the package wins, a tie keeping Settings
   order (`IsNewerVersionAvailableAcrossSourcesAsync`), and `UpgradeCoreAsync` upgrades from the source that offers it.
   The upgrade is user-initiated, so it first invalidates the cached listing of every configured source and lists them
   afresh (like Refresh): a version published since the last background check is the one it applies.
   With a problem a newer version is *still* offered as an upgrade - upgrading is the natural way out - and the
   problem message then gets " Upgrade to X to move to a version a configured source offers.". The red status outranks
   the amber upgrade state in `Status` and the accent bar (Problem), but the upgrade chip and the menu's Upgrade item
   are bound to `IsUpgradeAvailable` alone, so both stay reachable while the problem chip is shown
   (`AgentControl-RepoCardViewModel-UnresolvedPinExplained`, `-UpgradeAcrossSources`).

The supplier is never written into the pin: the card remembers it as `SupplyingSource` (`RecentRepo.PinnedSource` in
the user's `settings.json`, a per-user cache that saves re-reading every source on each check), and
`PinnedSourceLabel`, the icon, the signature shield and the tooltip describe that source
(`-ShowSupplyingSource`). Select Package, Change package and Upgrade record only the name, version and identity in the
pin and, after applying, make the applied source the supplier; the restore at launch records the source it used the
same way. The "content changed" confirmation and refusal compare package, version and identity regardless of source.
Removing a source in Settings warns that N repo(s) get their agent package from it and will use another configured
source delivering the identical files, or show a "Package source problem" if there is none. Credentials are
unchanged: the background check uses a registry that never prompts, so a candidate that needs a sign-in is simply one
that cannot be verified; the launch restore is user-initiated and may prompt.

*Refresh and the sources.* Because a package can be published at any time, the card's Refresh invalidates the cache of
every configured source (`relistSources`), Git, NuGet and zip folder alike, so that new versions show up at once; the
background check (the launch-time one and the periodic re-check of `MainWindowViewModel`) never sets it. It is not
used to
detect a moved tag: a moved tag that delivers different files is caught by the identity check when the files are
applied, and one that delivers identical files is irrelevant.

**CreateSourceRegistry**: Besides the credential context, the registry is given the Git options: the git executable
(the setting, else the `--git-path` override, else `git`), the cache root (`GetGitCacheRoot`: a `git-cache`
folder inside the
`--config-dir` when one was given, so automated tests never touch the real profile) and `Interactive = allowPrompt`.
Work the user started (Select Package, Upgrade) is therefore interactive; the background upgrade check and the restore
before launch are not, and a missing Git sign-in there is a source authentication failure, which the card already
presents as "sign-in needed" (`AgentControl-RepoCardViewModel-GitSourceOptions`, `-GitSourcePrompts`,
`-GitSourceCacheRoot`, `AgentControl-LauncherUI-GitSourceSetup`).

**Launch profiles**: `LaunchButtonText` and `LaunchTooltip` resolve the repo's launch profile with
`LaunchProfileResolver.Resolve(settings, recentRepo)` and take the short name of the tool it runs from
`AgentToolCatalog`; the tooltip names the profile and where it was chosen ("set for this repo", "from the group *X*",
"the default launch profile"); every repo launches with a launch profile, there being no implicit default.
`LaunchAsync` takes (and clears) the launch-once reference before the operation starts and passes it to
`LaunchAgentToolAsync`, which - on the UI thread - takes that profile (`AppSettings.FindLaunchProfile`; the resolved
one when it was removed meanwhile) or the resolved one, gets its `LaunchSpec`, resolves the command
(`AgentToolCatalog.GetCommand`, falling back to the `--agent-tool-command` startup override only for a custom-command
profile without a command, which stored settings never hold, so the stored profile always wins) and composes it with
the spec's arguments
(`AgentToolLauncher.ComposeCommandLine`) and logs the profile's name and the composed command line as typed (through the
redacting logger; an environment variable the arguments reference is never expanded by AgentControl, so the log shows
the reference and only the shell puts in its value); shell detection and the start still run on the background worker
as before.
`LaunchWithProfileAsync(reference)` sets the launch-once reference and runs the one `LaunchCommand`, so busy state,
agent file check and error reporting are shared and the stored default never changes. `SetLaunchProfile(reference)`
checks the reference against the profiles (`LaunchProfileRules.RepairReference`) and stores it on the repo through the
owner (`CommitChange`). `GetLaunchOnceChoices` and `GetDefaultLaunchProfileChoices` return the menu entries
(`LaunchProfileResolver.GetRepoLaunchOnceChoices`, `GetRepoDefaultChoices`). `RaiseLaunchProfileChanged` raises the
label, the tooltip and `LaunchProfileId`; `RaiseGroupPropertiesChanged` calls it, because a group's choice or a move
changes what the repo inherits (`AgentControl-RepoCardViewModel-LaunchArguments`, `-LaunchProfile`,
`-LaunchOnceWithProfile`, `-RepoDefaultProfile`).

#### Error Handling

`Launch` catches `InvalidOperationException`/`ArgumentException` from `AgentToolLauncher.BuildProcessStartInfo` and from
the process starter (which reports a process that cannot be started as `InvalidOperationException`) and raises
`ErrorOccurred`, without recording a launch. `EnsureAgentFilesSyncedBeforeLaunchAsync` does not catch the I/O of the
hash itself except `InvalidOperationException` (a link, an unreadable file or a case collision), which it treats as "the
files cannot be vouched for" and answers with the Keep/Update question; cancellation propagates as
`OperationCanceledException` to `Launch`, which launches anyway. `RestorePinnedFilesAsync` catches
`InvalidOperationException` (extraction failure, an invalid source configuration or a failure of a source),
`DirectoryNotFoundException` (unreachable source), `IOException` and `UnauthorizedAccessException` (every configured
source failing, or the copy into the repo failing) and returns a failed `RestoreResult` instead of throwing;
`RestoreOrAskAsync` turns that into the "Launch anyway / Cancel" question, or - with no subscriber - into a passive
`ErrorOccurred` and a launch. `Pull` catches `InvalidOperationException` from `GitClient.Pull` and reports it via
`ErrorOccurred`. `ReadCheapFacts` and `ReadWorkingTreeClean` catch `InvalidOperationException` from `GitClient` and
degrade to "unknown"/`false` rather than propagating, since these run as part of routine, frequent UI refreshes. An
action whose promote-and-await step finds the card retired, its state still unread (the queue was shut down) or its
folder missing does nothing and says so in `StatusMessage` rather than raising `ErrorOccurred`: nothing failed, the
action no longer applies. `ApplyPackageAndShowReleaseNotesAsync` catches `InvalidOperationException` and
`DirectoryNotFoundException`, raising `ErrorOccurred` without applying a partial pin update (a failure of
`GitClient.UntrackAgentFolders` is rethrown with an explanation that nothing was changed and so stops the apply before
any file is replaced; a git that cannot answer the fresh tracking check is treated as "nothing tracked"); its read of a
prior pin (`LoadExistingPinForApply`, on a worker) treats an `InvalidOperationException` (corrupt/unreadable existing
pin file) as "no pin, no persisted decline" rather than letting it propagate to the outer catch, while a pin of a newer
schema (`UnsupportedPinSchemaException`) still stops the apply before the repo is touched; a `RepoPinStore.Save` or
release-notes read failure in `WriteAppliedPackage` is carried back and rethrown on the UI thread, so its handling is
unchanged. `WriteAppliedPackage` catches `InvalidOperationException` from `GitIgnoreEnsurer.Ensure` in its own nested
try/catch and carries the message back, where it is raised through `ErrorOccurred` as a non-blocking warning before a
pin save failure is rethrown - a `.gitignore` I/O failure never aborts the pin write or release-notes display.
`MaybeOfferAgentsMdTemplateAsync` catches `InvalidOperationException`/`ArgumentException`/`NotSupportedException`
(covering both `PackageZipExtractor.ReadAgentsMdTemplate` and `PathHelpers.SafePathCombine` failure modes) from its
worker step, raising `ErrorOccurred` and never propagating. `AcceptAgentsMdTemplateAsync` writes via
`FileMode.CreateNew` in a step isolated from the subsequent write/flush; only that creation step's `IOException` is
guarded by a check that the target file now exists (another user/process created it after the offer was raised but
before this call ran) to report a non-destructive, informational `StatusMessage` rather than an error. A failure during
the write/flush step that follows a successful create is always a genuine error (e.g. disk full) and is never
misreported as "already exists", since it is handled by a separate, later catch. Any
`IOException`/`UnauthorizedAccessException`/ `ArgumentException`/`NotSupportedException` from either step (other than
the guarded create-time "already exists" case) raises `ErrorOccurred` rather than throwing (it never calls
`RepoPinStore`, so `InvalidOperationException` cannot occur on this path). `DeclineAgentsMdTemplateAsync` catches those
same four exception types plus `InvalidOperationException` from `RepoPinStore.Load`/`Save` and likewise raises
`ErrorOccurred` rather than throwing. The constructor throws `ArgumentNullException` for a null `recentRepo`,
`getSettings`, or `packageVersionCache`. `ApplySelectedPackageAsync` throws `ArgumentNullException` for a null
`selection`. `MoveToGroup` and `SetCardColor` never throw: a name that is not valid, or not a palette color, is refused
by returning `false` and changing nothing, and stored values that are missing, blank or unknown read as "no group" and
the automatic color (`GroupName` is sanitized on every read). A change the owner could not save is not an exception
either: the owner reports it to the user, the callback returns `false`, and the card stays as it was (`MoveToGroup` and
`SetCardColor` return `false` for it, as for a refused name). The picture refresh never faults the background task, and
a retired card raises nothing. `RefreshAsPartOfGroupAsync` never throws for a failure of the refresh: an unexpected
exception is logged and shown as the card's error badge (`FailQuietly`, no `ErrorOccurred`, since the group's summary
reports it) and returned as a `Failed` result; a cancellation is returned as `Canceled`.
`SwitchBranchAsPartOfGroupAsync` likewise never throws for a failure: a refusal, a time-out or an unexpected exception
is the card's error badge (`FailQuietly`, no `ErrorOccurred`) and a `Failed` result. `ReadBranchesForGroupAsync` throws
for a read that failed (the dialog names the repo), but never for a fetch that failed.

#### Dependencies

- **RepoGroupName** (`Settings` subsystem) — cleans up, validates and repairs group names, and unifies the
  spelling of groups that differ only in letter case.
- **AppSettings** (`Settings` subsystem data type) — the live settings read through the `getSettings` callback,
  including `FindGroupColor`, the color of the repo's group that the tile falls back to.
- **LaunchProfileResolver**, **LaunchProfileRules**, **AgentToolCatalog** (`Settings` subsystem) — the launch profile
  the repo launches with and its menu entries, the check of a chosen reference, and the tool's command and short name.
- **RepoImageLocator** (`LauncherUI`) — finds and decodes the repo's picture, enforcing every rule about what may be
  shown; **RepoImageLoadLimiter** (`LauncherUI`, a supporting type of `RepoImageLocator`) — bounds how many pictures
  are looked up and decoded at once.
- **RepoPinStore** (`RepoConfig` subsystem) — reads/writes the repo's pin, including the recorded content
  identity and the read-time `LegacySource` hint.
- **PackageContentIdentity**, **IPackageContentReader.ContentIdentity**
  (`AgentPackageManagement`/`RepoSync` subsystems) — the identity of the files a source delivered, the
  comparison with the recorded identity (also what verifies which source delivers the files a pin recorded), and
  `PackageContentIdentity.ComputeInstalledFilesIdentity`, the identity of the files installed in the repo that the
  pre-launch check compares with the pin.
- **PackageSourceRegistry**, **PackageSourceProviderFactory** (the supporting type that builds a registry from the
  credentials, the cache roots and the git executable, used by `CreateSourceRegistry`), **IPackageSourceProvider**,
  **PackageVersionCache**, **DiscoveredPackage**, **PackageSourceAccessException** (`AgentPackageManagement` subsystem)
  — package discovery across all configured sources, acquisition, upgrade-availability checks, the invalidation of Git
  sources on Refresh, and the failure cause that distinguishes "needs a sign-in" from other failures.
- **PackageSourceReadRound** (`AgentPackageManagement` subsystem) — the source-read round of a group's Refresh or
  Switch branch, given to `RefreshAsPartOfGroupAsync` and `SwitchBranchAsPartOfGroupAsync`: the card's upgrade check
  takes its turn in it and reads with its `Failures` memo.
- **PackageCredentialContext** (`PackageCredentials` subsystem) — the session credentials and sign-in prompt
  handed to server sources; `WithoutPrompt` for background work.
- **PackageContentExtractor**, **PackageZipExtractor** (`RepoSync` subsystem) — extracts a
  package into the repo, reads its release notes, and reads an optional root-level `AGENTS.md`
  template via `ReadAgentsMdTemplate`; `PackageContentExtractor.HasInstalledFiles` tells whether any agent file is
  installed, and `PackageZipExtractor.AllManagedFoldersExist` is the weaker folder check for a pin that records no
  identity.
- **GitIgnoreEnsurer** (`RepoSync` subsystem) — proactively ensures the repo's `.gitignore`
  covers the four managed agent folders after a successful extraction.
- **PathHelpers** (`Utilities` subsystem) — used by `FindAgentsMdTemplateToOffer` and
  `WriteAgentsMdTemplate` to safely combine the repo root with the fixed `AGENTS.md`
  filename before any read or write.
- **GitClient**, **CommittedAgentFilesCache** (`GitIntegration` subsystem) — git status,
  branch, and committed-files queries (made on worker threads by the background reads; the cache is safe for
  concurrent use), the fresh check of which managed folders git tracks and the removal of
  those folders from git's index when a repo is converted.
- **RepoRefreshQueue** (`LauncherUI`) — the shared queue its cheap facts and working-tree checks go through, two
  reads at a time across all cards, and its jobs for a group's Switch branch (branch listing, fetch, switch).
- **GroupBranchCoverage** (`LauncherUI`) — decides what its part of a group's Switch branch does with the repo
  (`PlanSwitch`); `RepoBranchSnapshot` is what its group read returns.
- **IBackgroundWorkRunner** / **ThreadPoolBackgroundWorkRunner** (`LauncherUI` supporting type,
  `BackgroundWorkRunner.cs`) — runs all of the card's disk, hashing, git and process work, and is the runner under a
  card's private refresh queue (a card created without the shared one).
- **BlockingCallGuard** (`Utilities` subsystem) — asked indirectly through the units the card calls (`GitClient`,
  `RepoPinStore`, `RepoImageLocator`, `ShellDetector`), so a test refuses any of that work made on the UI thread.
- **CommittedFilesConversionRequest** (`LauncherUI`, own file) — carries the conversion question to the view layer
  and the answer back to the waiting operation.
- **AgentFilesChoiceRequest**, **AgentFilesSyncOutcome** (`LauncherUI`, own file `AgentFilesChoiceRequest.cs`) —
  carries the keep-or-update and launch-anyway-or-cancel questions to the view layer and the answer back, and names
  what the pre-launch check concluded.
- **ShellDetector**, **AgentToolLauncher**, **IAgentToolProcessStarter**/**AgentToolProcessStarter**
  (`AgentToolLauncher` subsystem) — shell detection and process launch; the detector and the starter are
  constructor parameters (the real ones by default).
- **AppLogging**, **ILogger** (`Logging` subsystem) — `_logger` logs the real business
  operations this view model performs (launch, pull, upgrade/apply-package, AGENTS.md
  accept/decline), mirroring the convention already established by `GitClient` and
  `AgentToolLauncher`.
- **SelectPackageWindowViewModel** (`LauncherUI` subsystem) — constructed by the view layer
  in response to `SelectPackageRequested`; its `Confirmed` event is wired to
  `ApplySelectedPackageAsync`.
- **AsyncRelayCommand**, **PackageSourceIcons** (`LauncherUI` subsystem) — back the asynchronous
  commands and supply the source-kind icon of the package chip.

#### Callers

- **MainWindowViewModel** — constructs one `RepoCardViewModel` per `RecentRepo`, passing its `commitChange` callback
  (which applies each of the card's changes at once and saves it in the background), subscribes to
  `FavoriteChanged`/`GroupChanged` to re-section the displayed list and to `UpgradeCheckOwed` to check, in the
  background, a card its upgrade check skipped while busy (it deliberately does not subscribe to
  `LaunchRecorded`: a launch never reorders the list; settings are already applied by then; `CardColorChanged` needs no
  re-ordering), and retires a card when its repo is removed. It also drives a drop in another section through
  `IsFavorite` and `MoveToGroup`, the same paths as the star and the menu, and calls `RaiseGroupPropertiesChanged` on
  the cards after a group is renamed, removed or given a color. It passes its shared refresh queue and its git time
  limits to every card, creates the card of a repo being added from the facts read in the background
  (`ApplyCheapFacts`), and after a settings save refreshes every card with `RefreshRepoStateAsync` (background priority,
  counted; and, where needed, its working tree). For a group's actions it calls `PullFastForwardOnlyAsync` (Pull all),
  `RefreshAsPartOfGroupAsync` (Refresh) and `SwitchBranchAsPartOfGroupAsync` (Switch branch) on every card of the groups
  through the `GroupOperationRunner`, and builds the group branch dialog with one `GroupBranchRepo` per card whose read
  is the card's `ReadBranchesForGroupAsync`.
- **GroupOperationRunner** (`LauncherUI`) — runs the group actions and the clean of the selected cards on the cards:
  `PreviewCleanAsync` and `CleanAsync` (Clean), `PullFastForwardOnlyAsync` (Pull all), `RefreshAsPartOfGroupAsync`
  (Refresh) and `SwitchBranchAsPartOfGroupAsync` (Switch branch), passing the `PackageSourceReadRound` it owns for the
  action to the last two, with a token that its Cancel button, the caller and the window's closing cancel.
- **GroupSwitchBranchViewModel** — calls each card's `ReadBranchesForGroupAsync` through the `GroupBranchRepo` delegate
  `MainWindowViewModel` built, reading the branches (after a fetch when **Fetch first** is checked) for the dialog.
- **MainWindow** (code-behind) — the first time a card's row is attached to the visual tree, promotes its waiting reads
  (`PrioritizeRepoState(Visible)`) and starts its working-tree check (`RefreshRepoStateAsync(Visible, workingTree)`),
  and subscribes to `RemoveRequested` (`AgentControl-RepoCardViewModel-RemoveRequest`), `SelectPackageRequested`,
  `SwitchBranchRequested` (it shows the branch dialog, built with `CreateSwitchBranchViewModel`, and passes the chosen
  branch to `SwitchBranchAsync`),
  `NewGroupRequested`, `ReleaseNotesReady`, `AgentsMdTemplateOfferRequested`, `ContentChangeConfirmationRequested`,
  `CommittedFilesConversionRequested` (answered through a modal `ConfirmationWindow`), `AgentFilesChoiceRequested`
  (answered through a modal `ConfirmationWindow` with the request's own button labels), and `ErrorOccurred` to drive
  dialogs/windows (detaching these handlers when a card leaves the list), calling and awaiting
  `AcceptAgentsMdTemplateAsync`/`DeclineAgentsMdTemplateAsync` from the `ConfirmationWindow` shown for the AGENTS.md
  template offer, `MoveToGroup` from the card menu's "Move to group" entries and the name prompt (for a card that is one
  of several selected cards the window calls `MainWindowViewModel.MoveCardsToGroup` instead), and `SetCardColor` from
  the color palette pop-up.
