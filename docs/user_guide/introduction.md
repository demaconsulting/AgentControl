# Introduction

## Purpose

Agent Control is a Windows desktop launcher application that lets a company distribute
proprietary AI-agent configuration (Copilot/agentic-CLI instruction files, standards,
templates, and skills) alongside public source repositories, without committing that
proprietary content to source control. A developer opens a repo from a repo list,
has AgentControl ensure the repo's `.github/agents`, `.github/standards`,
`.github/templates`, and `.github/skills` folders match the version pinned in that repo's
`.agentcontrol.json` file, optionally pulls the latest commits, and then launches their
preferred agentic CLI tool (for example, GitHub Copilot CLI) in that repo's working
directory.

The figure below shows how the pieces fit together: the developer works in the launcher window, whose view-models
coordinate the subsystems that fetch a package version from a package source, extract its agent folders into the
repo and record the pin, and launch the agentic CLI tool, with git run as the user's own subprocess.

![Architecture: the launcher syncs agent packages into a repo, then launches the agentic CLI tool](architecture.svg)

## Scope

This user guide covers:

- Installing AgentControl
- The main window: the app bar, the repo cards, and the light and dark themes
- Adding a repository to the repo list, and cloning a repository from its address into a new folder
- Keeping the repo list in your own order: groups (nested, sorted by name, deleted with or without their repos),
  selecting several repos to move or remove together, selecting several groups to move together, the Reorder submenu and
  drag and drop
- Reading a repo card's chips: pinned package, upgrade, branch, and status warnings
- Configuring package sources (zip-package folders, NuGet-package folders, NuGet-package
  servers and Git repositories), including testing a connection and signing in
- Why a published package version should never be reused, and how to guard against it
- Selecting an initial agent package for a never-pinned repo, changing the package or version of a pinned repo,
  and upgrading an already-pinned repo
- Launch behavior, including how the agent files are checked against the pin before launch
- Pulling the latest commits for a repo, and switching a repo to another branch
- Configuring per-user settings (package sources, git executable, the default launch profile, shell, the check for
  updates)
- Launch profiles: named agent tool and arguments combinations - the only way to choose what Launch runs - chosen per
  repo, per group or in Settings, and how the agent tool you chose in an earlier version becomes your first profile
- Staying up to date: the notice of a newer AgentControl release and its choices
- The About dialog, including checking for updates on demand
- Authoring agent packages (zip files, NuGet packages and tagged Git repositories) so AgentControl can discover and
  apply them

# Installation

AgentControl is distributed as a Windows MSI installer, built from
`src/DemaConsulting.AgentControl.Msi/`.

1. Download the latest `AgentControl-{version}-win-x64.msi` release.
2. Run the installer and follow the prompts.
3. Launch **AgentControl** from the Start menu.

Running an AgentControl installer always replaces the AgentControl that is installed - an upgrade, a reinstall of
the same version, or an older version (a downgrade) - so there is only ever one installed copy.

The installed application is **self-contained and single-file**: it bundles its own copy of
the .NET 10 runtime (matching the app's `net10.0` target framework and the Avalonia UI
framework's Windows desktop requirements), so the target machine needs no pre-installed
runtime.

# The Main Window

![The AgentControl main window in the dark theme: the app bar, then repo cards in the Favorites section and in the
Internal and Client Work groups, listed in the user's own order; the Client Work header has a teal color bar and, next
to its count, an amber upgrade chip with the number 1, as one of its repos has an upgrade available, and the repos of
that group without a card color of their own, including the favorite payments-api, have teal
tiles; each card's Launch Copilot button has an arrow for launching with another launch
profile](images/main-window-dark.png)

The top of the main window is one compact **app bar** below the window's normal title bar. From left to right it
holds:

- the AgentControl **logo** (hover for its name; the name and a short description are in the **About** dialog),
- the **filter box**, which stretches across the bar and narrows first when the window is made narrower (it is
  also the first stop when you press **Tab**), and
- four icon buttons: **Add repository** (a folder with a plus; it adds one or more repositories, see *Adding a
  Repository*), **Clone repository** (a cloud with a down arrow; it downloads a repository with Git and adds it, see
  *Cloning a Repository*), **Settings** (a gear) and **About** (an information mark), each with a tooltip.

Below the app bar is the list of **repo cards**, described in the next section, in your own order within each
section (see *Organizing Repos with Groups* and *Ordering Your Repos*). With no repos, or when the filter matches
none, a short message says so instead.

While AgentControl works on many repos at once - reading the cards when it starts, adding repositories, or refreshing
every card after you save Settings - a thin **progress strip** appears directly under the app bar: a progress bar and a
short line that counts the work, such as "Adding 7 of 20 repositories..." or "Refreshing repositories 12 of 50...", with
a **Cancel** button while repositories are being added (reading the cards at start-up and refreshing them after you save
Settings cannot be canceled, and need not be: they only read). A group's **Pull all**, **Refresh** and **Switch
branch...** show their progress there too, with a **Cancel** button (see *Pulling All Repos of a Group*, *Refreshing All
Repos of a Group* and *Switching the Branch of a Group*). The window stays usable meanwhile. The strip disappears,
taking no space, as soon as the work is done. Work on a single card - its **Refresh**, a **Git Pull**, a launch - shows
on that card instead, as a small spinning icon (see *Reading the Badges*).

**When AgentControl starts**, the window and every card appear at once, built from what AgentControl remembered, and
each card is then filled in in the background: its pin file, Git branch and committed agent folders are read, the
cards you can see first, two repos at a time, while the strip counts them ("Refreshing repositories 3 of 12..."). Until
a card has been read it does not show anything it does not know yet as a fact:

- a small spinning **busy badge** appears at the right of its path row (it also appears whenever the card is read again,
  next to the values it already shows; hover it for what is happening),
- its status bar is grey, and hovering it says "Refreshing: reading this repo's folder, pin file and Git state...",
- its branch chip shows a dimmed **...** (hover: "Reading the current Git branch..."), and
- the **No agent package** chip and the **committed agent files** warning are not shown yet, and **Git Pull** says
  the Git status has not been checked yet.

The picture below shows the window a moment after it opened: the first two cards have been read, and the other two
are still being read.

![The main window while AgentControl starts: the progress strip under the app bar reads "Refreshing repositories 2 of
4..."; payments-api and docs-site have been read and show their branch main and a green status bar, while web-portal
and mobile-app still show a dimmed "..." branch chip and a grey status bar; every card still shows a small spinning
busy badge at the right of the path row, as the check of its working tree is still to
come](images/startup-refreshing.png)

The upgrade check of a card follows once it has been read. A card that is busy with an action when its check comes
(for example a **Launch** or **Git Pull** you started while it was still being read) is checked as soon as that action
ends. A repo on a slow or offline network share, or one with a very large working tree, only keeps its own card
waiting: the window stays usable, and the other cards keep being read meanwhile.

**Actions wait for the card, not the window.** If you click **Launch**, or choose **Git Pull**, **Upgrade** or apply a
package, while the card is still being read, the card shows that it is busy, its read is moved to the front of the
queue, and the action continues as soon as the card's state is known - you do not need to click again, and the window
stays usable meanwhile. If the read finds that the action no longer applies (for example the folder is gone, the working
tree now has uncommitted changes, or the pinned package changed), the card says so (see *Reading the Badges*) and
nothing is done. A card whose state is already known acts at once.

AgentControl follows your operating system's light or dark setting by default, and every window works in both
themes; to always use one of them, choose a **Theme** in Settings (see *Settings*).

![The same main window in the light theme](images/main-window-light.png)

# Adding a Repository

Click the **Add repository** button (the folder-plus icon) in the main window's app bar. A folder-browse dialog
opens; select the top folder of the Git repository you want to manage, or hold **Ctrl** or **Shift** while clicking
to choose several folders at once. Each repo is added to the repo list as a card, at the bottom of its section.

You can also drag one or more folders from File Explorer onto the repo list:

- Dropped on a group's header, or on a card in a group's section, they join that group.
- Dropped on **Favorites**, on **Ungrouped**, on the list while there are no groups, on empty space in the list or
  on the message shown while the list is empty, they are added without a group (a drop on **Favorites** does not
  make them favorites).
- While you drag, the group's header is tinted, or the whole list area is outlined when the folders would be added
  without a group. A dropped file is not added: it is named in the message that follows the drop as not the top
  folder of a Git repository, so a drop never passes without a word.

Only the top folder of a Git repository can be added: the folder that holds the repository's `.git` folder, or its
`.git` file as in a Git worktree or submodule. A subfolder of a repository or a plain folder is refused, and a repo
that is already in the list stays as it is (the same folder written in another letter case or with a trailing `\` is
already in the list).

When you add one folder that cannot be added, a message says why, for example that it is not the top folder of a
Git repository (it has no `.git` folder or file). When you add several folders, nothing is shown if all of them
were added; otherwise one message says, for example, "Added 3 of 5 folders.", followed by a line for each reason
(already in the list or moved into the group, not the top folder of a Git repository, not found, or not saved).
Each line names at most five folders and then says how many more there are.

**Adding many folders at once.** The folders are checked in the background, so the window stays usable - you can
filter, collapse sections, or remove repos and groups meanwhile. The progress strip under the app bar shows how far
the check has got, for example "Adding 7 of 20 repositories...", and the new cards appear together once every folder
has been checked. A repo that you add in another way while the check runs is not added twice. If you remove a group
while repositories are being added to it, the add creates the group again, because that is where you asked to put
them. Likewise, a repository you remove while it is being added is added again, and a group you collapse while
repositories are being added to it is opened so you can see them. The picture below shows an add of 20 folders in
progress.

![The top of the main window while 20 folders are being added: directly under the app bar, the progress strip shows a
partly filled bar, the text "Adding 6 of 20 repositories..." and a Cancel button, and the cards below stay as they
were](images/global-progress.png)

- **Cancel.** Click **Cancel** in the progress strip to stop the add: nothing of it is added, and no message is shown.
  Once the add has started saving ("Saving..."), Cancel is no longer offered and the add completes. If the cards are
  refreshed while repositories are being added (for example after you save Settings), the strip keeps showing the add
  with its **Cancel** button; the refresh is shown once the add has ended or was canceled.
- **Adding more while an add runs.** Folders you drop or pick while an add is still running wait for it and are added
  right after it; one Cancel stops them all.
- **When the settings cannot be saved.** If AgentControl cannot save the new repos (for example because the settings
  file is locked or the disk is full), a question says why and offers **Retry** and **Discard**. **Retry** tries to
  save again - and if that fails too, you are asked again, as often as needed, until the add is saved or you choose
  **Discard**. **Discard** (also the answer to **Escape** and to closing the question) gives up the add and leaves the
  list exactly as it was saved, and the message that follows names the folders that were not added.

The question looks like this, with the reason that the settings could not be saved:

![The question shown when an add cannot be saved: "The repositories could not be added because the settings could
not be saved.", followed by the reason (here, access to the settings folder was denied) and "Retry to save again, or
Discard to leave the list as it is.", with the buttons Discard (the default) and Retry](images/add-save-failed.png)

A new card's Git status (whether it has uncommitted changes) is checked in the background once the card is shown;
until then the card does not show the **uncommitted-changes** warning and **Git Pull** says the status has not been
checked yet.

Each repo card shows:

- A colored **status bar** on the card's left edge: **green** — an agent package is pinned and no newer
  version is available; **amber** — an upgrade is available; **red** — something needs attention (the folder is
  missing, the package source has a problem or needs a sign-in, or the last action you started on the card
  failed); **grey** — no agent package is pinned, the upgrade check is still running, or the card is still being read
(see *The Main Window*). Color is never the
  only signal: hover the bar for the status and its reason, and the chips below say the same in words.
- On the first line, the **favorite star** (click it, or press Space on it, to list the repo under
  **Favorites** - the first section, or the top of the list while there are no groups - and click it again to
  remove it from there; it is a gold filled star when favorited and an outline otherwise) and
  the repo's name (its folder name) right beside it
- On the same line at the right, the **Launch** button, labeled with the agent tool of the repo's launch profile (see
  *Launching* and *Launch Profiles*), with an arrow that launches once with another profile, and a "..." menu
- Below the first line, the repo's **picture tile** (see *Giving a Repo a Card Icon*) beside a row of **chips** —
  small rounded labels, each with a hover tooltip that explains it in full (see *Reading the Chips* below) —
  and, in smaller muted text below them, the repo's full path. When the window is narrow a long name is
  shortened at its end and a long path in the middle, so the repo's own folder name at the end of the path stays
  visible (hover over either for the full text)
- The "..." menu is grouped. **Repository**: **Git Pull** (see *Pulling Changes*), **Switch branch...** (see *Switching
  Branches*) and **Refresh** (re-checks the repo's git state, upgrade status and committed-agent-files chip without
  waiting for the next app launch - its read goes ahead of any background reading of the other cards - and re-reads all
  your package sources - NuGet, zip folders and Git repositories - so that a newly published version or pushed tag shows
  up at once; for a repo whose folder is missing it reads **Check again** and checks whether the folder is available
  again). **Agent files**: **Select Package...** (a repo with no package yet), **Change package...** (a repo that
  already has one) and **Upgrade to x.y.z** (when a newer version exists); the group is hidden when none of them
  applies - see below. **Organize**: **Move to group**, **Reorder** (a submenu with **Move to top**, **Move up**, **Move
  down** and **Move to bottom**), **Card color...** and **Default launch profile** (see *Organizing Repos with Groups*,
  *Ordering Your Repos*, *Choosing a Card Color* and *Launch Profiles*). Then **Remove from list**; when several cards
  are selected and you open the menu **of one of the selected cards**, this item removes all of them (see *Selecting
  Several Repos*).

![A card with the repo's own picture and an up-to-date package, a group header with its teal color bar and an upgrade
summary chip with the number 1, and a card
with a teal tile from its group, an upgrade chip and an uncommitted-changes warning; each card has the Launch Copilot
button with its arrow for another launch profile, and a "..." menu button](images/repo-card-anatomy.png)

![The open "..." menu of a card: Git Pull (disabled, as the working tree has uncommitted changes), Switch branch...,
Clean... and Refresh under Repository, Change package... and Upgrade to 1.1.0 under Agent files, Move to group,
Reorder (its submenu open, with Move to top and Move up disabled, as the card is the first of its group, and Move down
and Move to bottom), Card color... and Default launch profile (with a submenu) under Organize, and Remove from
list](images/card-menu.png)

Removing a repo from the list prompts for confirmation first, since it is a destructive
action against AgentControl's own repo list state (it does not touch the repository
itself).

## Cloning a Repository

Click the **Clone repository** button (the cloud-with-arrow icon) in the app bar to download a repository with Git
into a new folder and add it to the list in one step. A dialog asks for:

- **Repository address** - what you would give `git clone`: an `https://` URL, an SSH address such as
  `git@host:owner/repo.git`, or the path of a repository on your computer. The address is used only for this clone;
  it is not stored.
- **Parent folder** - the existing folder the new folder is created in. Type it, or choose it with **Browse...**; it
  starts in your user profile folder.
- **Folder name** - the name of the new folder inside the parent folder. It follows the address (the last part of
  it without `.git`, so `https://host/owner/repo.git` suggests `repo`) until you type a name of your own; a line under
  the box shows the full path the clone will be made in.
- **Group** - where the new card is listed: **Ungrouped**, or one of your groups (a group inside another is shown with
  its path, for example `Work > Backend`).

**Clone** stays unavailable until the address, the parent folder and the folder name are filled in and acceptable. A
message under the boxes says what is not, for example:

- an address that starts with a dash, that uses Git's *remote helper* syntax (anything with `::` before its first `/`,
  such as
  `ext::...` or `fd::...`; an IPv6 address in brackets, such as `https://[::1]/repo.git`, is fine) or that
  spans more than one line is refused - AgentControl treats the address as an address and never lets Git read it as
  an option or as a command to run;
- the folder name must be one valid Windows folder name: no `\`, `/`, `:`, `*`, `?`, `"`, `<`, `>` or `|`, no `.` or
  `..`, no space at the start or the end, no trailing dot, and not a name Windows reserves (`CON`, `NUL`, `COM1`...).
  The name is used exactly as you typed it - AgentControl never trims it silently, because Windows would drop a
  trailing space or dot and the folder would not have the name shown under the boxes;
- the parent folder must be a complete path such as `C:\Source`.

When you press **Clone** (or **Enter**), AgentControl checks the folder in the background: the parent folder must
exist, and the new folder must not exist yet - not even as an empty folder, a file or a shortcut-like link. If
anything is there the dialog stays open and says so, so nothing of yours can be overwritten or mixed with the clone.
The boxes stay editable while the folder is checked; if you change one of them meanwhile, the answer of that check is
ignored and you can press **Clone** again for what the dialog shows now.

The dialog then closes and the clone runs in the background, shown in the progress strip under the app bar as "Cloning"
followed by the new folder's name (for example "Cloning repo..."). The window stays usable meanwhile, but one clone
runs at a time: the **Clone repository** button is
unavailable (its tooltip says so) while a clone, the adding of its folder or any other operation with a **Cancel**
button in the strip is running, so wait for it to finish or cancel it, then clone again. Git does not write into your
new folder while it works: the clone is made in a hidden folder named `.agentcontrol-clone-` followed by a long random
text, next to the new folder, and renamed to the name you chose when Git has finished. If something with your chosen
name appears in the meantime, the clone is not moved there; the message says so and what appeared is left as it was.

- **Cancel.** **Cancel** in the strip (named "Cancel cloning repository" for screen readers) stops Git and removes the
  hidden folder with what the clone had written so far. Nothing else is removed, and the folder you chose never existed
  in the meantime. No message is shown after a Cancel, unless the hidden folder could not be removed (a file in it is
  still in use, for example by a virus scanner): the message then names the folder so that you can delete it yourself. A
  clone that Git itself ends with an error removes the same hidden folder and shows Git's reason. If you close the
  window in the middle of a clone, AgentControl stops Git and waits up to five seconds for the hidden folder to be
  removed; if the application crashes or is ended in the middle of a clone, the hidden `.agentcontrol-clone-...` folder
  can stay behind and you can delete it yourself.
- **Added like any repo.** When Git has finished, the folder is added to the list exactly as **Add repository** adds
  it - into the group you chose, which is created again if you removed it meanwhile - and the card appears. If that add
  cannot be saved, the same **Retry** or **Discard** question is asked, and the message that follows says that the
  cloned folder is still on disk.
- **When it fails.** A message starting "Cloning failed:" gives Git's own reason, for example that the repository was
  not found or that access was denied, and nothing is added. **Do not put a password in the address.** One written
  into an address (`https://user:password@host/...`) is removed from every message and log of AgentControl, but Git
  itself keeps the address, password included, in the `.git/config` file of the new folder; use a credential helper
  instead (see *Signing in* below).
- **Signing in.** Git runs without a terminal, so it cannot ask for a password in the window. A credential helper such
  as Git Credential Manager can still show its own sign-in window; if Git needs a sign-in that no helper provides, the
  clone fails with Git's message - sign in with your Git credential helper first (see *Git on Your Computer*) and
  clone again.
- **Time limit.** A clone may take up to 60 minutes; use **Cancel** to end it sooner.

## Giving a Repo a Card Icon

Instead of the colored tile with the repo name's first letters, a card can show your repository's own picture.
Put a PNG file named `icon.png` (or, if there is no usable `icon.png`, `logo.png`) in the **root folder** of the
repository - the name's letter case does not matter. AgentControl looks for it when it starts and whenever you
choose **Refresh** in the card's "..." menu, and shows it, scaled down, inside the same rounded tile (a wide or
transparent logo is centered on a light background so it stays tidy). A repository can be untrusted, so the
picture is only used when it is a plain file (not a link) of at most 1 MB that really is a PNG image of a
reasonable size; anything else is ignored and the colored tile stays. Pictures in folders below the root are never used.

## Organizing Repos with Groups

When you track many repos, put related ones into **groups** of your own. Groups (with their colors and order, and
the card colors below) are personal: they are stored only in your own AgentControl settings file and are never
written to a repository or to its `.agentcontrol.json`, so they are not shared with anyone through git, and a repo
is in at most one group. A group can also be inside another group (see *Nested Groups*).

1. Open the repo card's "..." menu and choose **Organize > Move to group**.
2. Pick one of your existing groups (the repo's current group has a check mark), or choose **New group...**. The
   small prompt checks the name as you type: it must not be blank, may have up to 40 characters, and may not be
   **Favorites** or **Ungrouped** (those are the built-in sections). Typing the name of an existing group in
   another letter case simply adds the repo to that group. **Create** stays disabled until the name is usable.
3. To take a repo out of its group, choose **Remove from group** in the same submenu. When the repo's card is one of
   several selected cards, these choices apply to all the selected cards (see *Selecting Several Repos*).

As soon as one repo is in a group the list is shown in **sections**, each with a header that shows the section's
name and how many repos it holds:

- **Favorites** comes first and holds your starred repos. A favorite is listed **only** here, not again under its
  group, so every repo appears once; its card shows its group as a small chip, and it returns to its group when you
  remove the star.
- Then come **your groups**, in your own order (see *Ordering Your Repos*); a group you have not ordered yet, such as
  a new one, follows the ordered ones, alphabetically (letter case ignored). Finally comes **Ungrouped**, the repos
  in no group. A section with no repo has no header, except a group inside another group (see *Nested Groups*), which
  keeps its header while it is empty. Within a section the repos are in your own order, and a repo
  you add goes to the bottom of its section (see *Ordering Your Repos*).

Click a header (its chevron, name or count) to **collapse** or **expand** the section; AgentControl remembers which
sections you collapsed. A group's header also has a "..." menu. Its first item, **Add repository...**, opens the same
folder picker as the **Add repository** button in the app bar, where you can choose one or more folders, and puts the
repos you choose straight into that group (a repo that is already in the list is moved into the group and a message
tells you so; if you cancel the picker, nothing changes). **New subgroup...** creates a group inside this one (see
*Nested Groups*). **Pull all** and **Refresh** pull or read again every repo of the group and the groups inside it, and
**Switch branch...** moves them all onto one branch (see *Pulling All Repos of a Group*, *Refreshing All Repos of a
Group* and *Switching the Branch of a Group*). After a separator come **Move up** and **Move down** (see *Ordering Your
Repos*), **Move into group** (see *Nested Groups*), **Sort by name** (see *Sorting a Group*), **Group color...** (see
*Choosing a Group Color*) and **Default launch profile** (see *Launch Profiles*), and after another separator **Rename
group...** (the same prompt; another group's name is refused) and the two ways to delete a group, **Delete group, keep
contents** and **Delete group and its contents** (see *Deleting a Group*). Nothing on disk changes. The built-in
**Favorites** and **Ungrouped** headers have no menu.

![The open "..." menu of the Client Work group header, which has a teal color bar and an upgrade summary chip with the
number 1: Add repository..., New
subgroup..., Pull all, Refresh and Switch branch..., then Move up and Move down (both disabled, as Client Work is the
only group), Move into group (with a submenu), Sort by name, Group color... and Default launch profile (with a
submenu), then Rename group..., Delete group, keep contents and Delete group and its contents](images/group-menu.png)

Each header also **summarizes what needs attention** among the repos it counts, whether the section is collapsed or
expanded, so you can keep groups collapsed and still see where to look. Next to the count, up to three small chips
appear, each with the icon of the matching chip on the cards and a number:

- an amber **upgrade** chip (up arrow): how many of the repos have a newer agent package version available;
- an amber **committed agent files** chip (warning triangle): how many have agent files committed to source control;
- a red **problem** chip (alert circle): how many have a problem - the repo's folder is missing, its package source has
  a problem or needs a sign-in, its last action failed, or Git did not answer in time (what its card shows in red).

A chip appears only when its number is above zero, and hovering over it says what it counts in words, for example
"1 repo has a problem" or "3 repos have upgrades available"; a screen reader hears the same sentences as part of the
header's name. The chips count the same repos as the header's count: a group's repos together with those of its
subgroups, a favorite only under **Favorites**, and, while the filter has text, only the matches. The chips follow
the repos as their state is read and changes, and clicking one collapses or expands the section like the rest of the
header. Uncommitted changes are not summarized, because they are only checked for the cards on screen.

The **filter box** always searches all repos: while it has text, every section is shown expanded and a section
without a match disappears, so a repo is never hidden inside a collapsed group; clear the filter and your collapsed
sections are back as you left them (the headers' toggles are disabled while filtering). While there is no group
there are no headers at all, and favorites simply come first.

## Nested Groups

A group can be inside another group, for example one group for each customer and inside it one group for each
project. The groups are then listed as a **tree**: a group's header is followed first by the headers of its subgroups
(each with its own repos) and then by the group's own repos, and every header and card is drawn further in for each
group it is inside. A header's count is the number of repos in the whole group, subgroups included, and its
accessible name says which group it is inside (for example "Phase 1, 2 repos, expanded, inside Work"). The status
chips of a group's header (see *Organizing Repos with Groups*) likewise summarize the whole group, subgroups included.
Collapsing a
group hides everything inside it. Headers and cards are drawn further in for each level only down to the eighth level:
a group nested deeper looks as deep as level 8, and its accessible name still says which group it is inside.

![Nested groups: the top-level group Client Work, with a teal color bar and a count of 4 repos, is followed by its
subgroups Phase 1 (web-portal and mobile-app) and Phase 2 (search-service), whose headers and cards are drawn further
in, and then by its own repo payments-api; the headers of Client Work and Phase 1 both show an upgrade chip with the
number 1 for web-portal's upgrade](images/nested-groups.png)

- **Create a subgroup.** Choose **New subgroup...** in the "..." menu of the group that is to contain it and type a
  name. The prompt checks the name as you type like the **New group...** prompt does, and also refuses the name of
  **any** existing group: a group is known by its name alone, so two groups, even in different places of the tree,
  cannot have the same name (letter case ignored). The new group is listed inside its parent, with no repos in it
  yet, and the parent is expanded. Cancel changes nothing.
- **Put repos in a nested group.** **Move to group** in a card's menu lists every group, also the ones with no repo
  yet and the nested ones (hover over a nested group to see its path, for example "Client > Project"), and
  **Add repository...** on its header works as for any group.
- **Move a group by dragging its header.** Press anywhere on a header except its "..." button and drop it on another
  group's header. The header is split in three parts: dropped on the **upper third** the group goes **before** that
  group (a line shows where), dropped on the **middle third** it goes **inside** that group, as its last subgroup (the
  header is tinted), and dropped on the **lower third** it goes **after** that group - in each case at the level of the
  group you dropped it on, so dropping next to a nested group takes the dragged group out of the group it was in.
  While you hold the header near the top or bottom edge of a list that scrolls (see *Scrolling while you drag*), the
  list is moving under the pointer, so a header there is split in halves instead: the upper half puts the group
  **before** it, the lower half **after** it, and it is never put inside - move the pointer toward the middle of the
  list to nest it.
  A group cannot be dropped on itself or on a group inside it (nothing is shown there, and nothing changes), and
  **Favorites** and **Ungrouped** can neither be moved nor contain a group.
- **Move a group into another from the menu.** Choose **Move into group** in the group's "..." menu: its submenu lists
  every group the group can go into (hover over one to see its path, for example "Client > Project") and the group
  becomes the **last subgroup** of the one you choose, with its repos and subgroups. For a group that is inside another
  group the submenu starts with **Move to top level**, which makes it a top-level group again (the last one). This does
  the same as dragging and needs no dragging. The group itself, the groups inside it and the group it is already inside
  are not listed; the item is disabled, with a tooltip that says why, only while the filter has text.
- **Put a group inside a new group.** The last entry of the **Move into group** submenu is **New group...**, which is
  always there, also when the group has no other group to go into. Choose it and type a name: the prompt checks the name
  as you type like the **New subgroup...** prompt does, and refuses the name of **any** existing group (letter case
  ignored). The new group is created **in the place of the group** - inside the same parent group, or at the top level
  for a top-level group, and at the same position among its neighbors - and the group, with its repos and subgroups,
  is put inside it. Cancel changes nothing.
- **Select several groups.** **Ctrl+click** a group's header to add it to the selection or, when it is selected, take it
  out; **Shift+click** selects the headers from the last one you clicked to the one you click, in the order the list
  shows them (the repos between them are not selected). A selected header has a tinted, outlined box and a check mark,
  and assistive technology reports it as selected. These clicks do not collapse or expand the group; a plain click works
  as before. **Favorites** and **Ungrouped** cannot be selected, and selected groups and selected repos exclude each
  other: selecting a header clears the selected repos and selecting a repo clears the selected headers. When you use the
  menu of a selected header, **Move into group** says how many groups it moves ("Move 3 selected groups into group")
  and, with **New group...** and **Move to top level**, acts on **all** the selected groups, keeping the order the list
  shows them. Only groups that every selected group can go into are listed, and **Move to top level** is offered only
  when every selected group is inside another group. **New group...** creates the group in the place of the first
  selected group and puts all of them inside it. A selected group that is inside another selected group stays inside it
  and moves with it. Dragging one of the selected headers moves all of them to where you drop it. **Pull all**,
  **Refresh** and **Switch branch...** also act on all the selected groups, each repo once. Every other item of the menu
  (color, default launch profile, rename, sort, delete, new subgroup) acts on the group whose menu you opened only; the
  tooltip of **Default launch profile** says so when several groups are selected. The
  move is one change, saved once.
- **Move up and Move down** move a group one place among the groups of its own level. They are disabled at the ends
  of the level, and while the filter has text.
- **Rename** keeps a group's place in the tree, its color, and everything inside it.

A group you create inside another group stays in the list even while it has no repo; you remove it with **Delete
group**. A top-level group that has no subgroup and that you never put anything in still disappears when its last
repo leaves it, as it always did. A settings file written before groups could be nested loads as it was - every group
at the top level - and the tree is stored in your own settings file, never in a repository, and is there after you
restart AgentControl.

## Sorting a Group

**Sort by name** in a group header's "..." menu puts the repos of that group in alphabetical order of their names,
ignoring letter case and following your language's rules. Only the repos listed directly under this group are sorted:
the repos of its subgroups, the favorites (listed under **Favorites**) and every other section keep their order. The
sorted order is then simply your own order of that group - drag, **Reorder** and new repos work as before - and it is
kept when you restart. AgentControl does not sort the group again by itself when you add or move repos; choose **Sort
by name** again when you want to.

The item is disabled, and its tooltip says why, when the group has fewer than two repos of its own, when they are
already in name order, and while the filter has text (only some repos are shown then).

## Deleting a Group

A group's "..." menu has two ways to delete it. Both ask for confirmation first, and neither deletes anything on
disk: AgentControl only changes its own list.

- **Delete group, keep contents** removes the group but keeps what is in it. Its subgroups move to the group it was
  inside (or become top-level groups when it was a top-level group) and take the deleted group's place among that
  group's other subgroups, in their own order, so they appear exactly where the group was. Its repos stay in the group
  it was inside, or become ungrouped for a top-level group: they are listed together, in the order they had, after the
  repos that group already listed itself (after the other ungrouped repos for a top-level group). A repo of the group
  that is also a favorite stays where it is in **Favorites**. The question says where the repos and subgroups go, and
  which of the repos are favorites staying in **Favorites**. For
  a group with nothing in it the item reads **Delete group**.
- **Delete group and its contents** removes the group, every group inside it and **all their repos** from your list
  of repos, so it is the quick way to retire a whole area. It is offered only for a group that has a repo or a
  subgroup. The question names the group and says how many repos go - also how many of them are favorites, because a
  favorite in the group goes too - and how many subgroups, and that nothing on disk or in any repository is deleted.
  The repos are only removed from AgentControl: their folders and their `.agentcontrol.json` files stay where they
  are, and you can add them again later.

Answering **No** (or closing the question) changes nothing. The group's color, its place in the order and its entry
in the tree go with the group. **Favorites** and **Ungrouped** cannot be deleted.

## Selecting Several Repos

You can select more than one repo card, to move them together or to remove them in one step. The selected cards are
drawn with a tinted background and a stronger border, so the selection does not depend on color alone, and screen
readers report each card as selected (and that the list allows several selected items).

![The main window in the light theme with the three cards of the Client Work group selected - each is drawn with a
tinted background and a stronger border - and the "..." menu of mobile-app open, whose items read "Clean 3
selected repos...", "Move 3 selected repos to group" and "Remove 3 selected repos from list"](images/multi-select.png)

- **Ctrl+click** a card adds it to the selection or, when it is selected, takes it out. A plain **click** selects
  just that card.
- **Shift+click** selects every card from the one you clicked last to the one you click now. The range follows the
  **visual order of the list** - the order you see the cards in from top to bottom: **Favorites**, then your groups
  as the tree is listed (a group's subgroups before its own repos), then **Ungrouped** - not the order the repos
  are stored in, so a range can run across group boundaries. Cards that are not shown, because their group is
  collapsed or the filter hides them, are not in the range.
- **Ctrl+A** selects every card that is shown. A section header is never selected, only cards are.
- **Drag** any selected card to move **all** the selected cards together to the place where you drop it - into another
  group, into **Favorites**, **Ungrouped** or next to a card - the same places and rules as for one card (see *Ordering
  Your Repos*). The cards keep their order of the list and stay selected afterwards, and the move is one change. Drag a
  card that is **not** selected and only that card moves. A drop next to one of the dragged cards themselves is
  refused, with no line shown.
- **Move to group** in the "..." menu of any selected card does the same without dragging, for people who cannot or
  do not want to drag: it then reads "Move 3 selected repos to group" when three are selected, and its entries - one of
  your groups, **New group...** (the prompt then says it is for the selected repos) and **Remove from group** - act on
  **all** the selected cards. Only the group changes: a favorite stays a favorite and no repo changes its place in
  the stored order. The item of a card that is not selected moves only that card.
- **Delete** (the key) removes all the selected cards from the list after **one** confirmation that says how many
  repos will be removed and that nothing on disk is deleted or modified; **No** changes nothing. The **Remove from
  list** item in the menu of a selected card does the same (it then reads "Remove 3 selected repos from list" when
  three are selected), while the item of a card that is not selected removes only that card. The keys do nothing
  while you are typing in a text box.

Pressing on a card that is already part of a selection keeps the selection, so you can start dragging it; a click
that is not a drag then selects just that card when you release the button.

## Ordering Your Repos

The repo list stays in the order **you** choose, and it is stable: **Launch**, **Refresh** and every other action
leave the cards where they are, so a repo is always where you last put it.

- **New repos go to the bottom.** A repo you add is placed at the bottom of its section, also when you use
  **Add repository...** on a group header. A repo that is already listed and that you add to a group again moves to
  the bottom of that group. **Favorites** are still listed first: in the **Favorites** section, or at the top of the
  list while no groups exist.
- **Upgrading from an earlier version** keeps the order you last saw: AgentControl arranges the list once, favorites
  first and then the most recently launched repos, and from then on the order only changes when you change
  it.
- **The Move items.** In a card's "..." menu, under **Organize**, open **Reorder** and choose **Move to top**,
  **Move up**, **Move down** or **Move to bottom** to move the card within its own section (a step at a time, or to
  either end). An item that does not apply is disabled, and its tooltip says why: the first repo of a section cannot
  move up or to the top, and the last cannot move down or to the bottom. When no item applies (the only repo of its
  section), **Reorder** itself is disabled. These items work from the keyboard, so they are the way to
  reorder without a mouse.
- **Drag and drop.** Press on a card anywhere that is not one of its buttons (for example its colored status bar on
  the left edge, or an empty part of the card) and drag it. A line shows where the card will land: above the card
  under the pointer when the pointer is in its upper half, below it when the pointer is in its lower half. Drop to
  put the card there. Dropping inside the same section reorders it.
- **Dropping into another section** moves the repo there at the drop position, exactly like **Move to group** and
  the favorite star: into a group puts the repo in that group; into **Ungrouped** takes it out of its group; into
  **Favorites** marks it a favorite (it keeps its group); out of **Favorites** removes the favorite mark and puts it
  in the section you dropped it on (a group, or no group). Dropping on a section **header** puts the card at the
  bottom of that section. A **collapsed** section stays collapsed when you drop on its header, and its count
  updates. Where a drop is accepted, no line is shown next to the card itself.
- **In the flat list** (no groups) there are no sections to drop into, so dragging only reorders within the
  favorites at the top, or within the other repos.
- **Scrolling while you drag.** To move a card further than the window shows, hold it near the top or bottom edge
  of the list, over the app bar above the list, or below the list: the list keeps scrolling while you hold it there -
  also when you hold the pointer perfectly still - faster the further out the pointer is, and the line follows the
  card under the pointer. The same works when you drag a group header or folders from File Explorer. The scrolling
  stops at the top or bottom of the list, and when you drop, move back toward the middle of the list, or leave the
  window. Nothing can be dropped on the app bar.
- **While the filter has text, ordering is off.** Only some repos are shown, so their positions cannot be changed:
  dragging does nothing and the **Reorder** submenu is disabled, with the tooltip "Clear the filter to change the order:
  while the filter has text only some repos are shown, so their positions cannot be changed." Filtering itself
  never changes the order.

**Ordering groups.** Your groups are listed in your own order too: **Favorites** first, then your groups, then
**Ungrouped** last. A group you have not ordered yet, such as a new one, follows the ordered groups, alphabetically.
Inside a group, its subgroups are ordered the same way among themselves.

- **Move up and Move down.** In a group header's "..." menu, **Move up** and **Move down** move the group one place.
  They are disabled for the first and the last group, and the tooltip says why.
- **Drag a header.** Press anywhere on a group's header except its "..." button and drag it onto another group's
  header: the upper third puts it before that group, the lower third after it (a line shows where it will land) and
  the middle third inside it (see *Nested Groups*; near the top or bottom edge of a list that scrolls a header is split
  in halves, before and after, and nothing nests there). **Favorites** and **Ungrouped** cannot be moved, and a group
  cannot be dropped on them. A collapsed group stays collapsed.
- **While the filter has text**, groups cannot be reordered either: clear the filter first.

Like groups and card colors, the order of your repos and of your groups, and the tree of nested groups, is stored only
in your own AgentControl settings file (`%APPDATA%\AgentControl\settings.json`), never in the repository or its
`.agentcontrol.json`, and it is kept when you restart AgentControl. Removing a repo from the list also removes it from
the order.

## How Your Changes Are Saved

Everything you change in the main window - a favorite, a group (creating, nesting, sorting, renaming or deleting it),
a card or group color, the order of your repos or groups, collapsing a section, removing one or several repos, and
the time of a launch - takes effect at once and is saved to your settings file in the background a moment later, so
the window never waits for the
disk (another program, such as a virus scanner or a sync client, can hold the file for a while). Several quick changes
are saved together. Repositories you add, and the values you save in **Settings**, are the exception: they are
applied only once they are saved (see *Adding a Repository* and *Settings*).

If a background save fails (for example the disk is full or the file is locked), a message says so and why: "Your
latest changes could not be saved to the settings file." Your changes **stay in effect** while AgentControl runs, and
AgentControl saves them again with your next change and when it closes. The message is shown once - not again for
every click while saving keeps failing - and AgentControl does not wait for you to close it. When AgentControl
closes, it waits a few seconds at most for the last changes to be written.

## Choosing a Card Color

Choose **Organize > Card color...** in a card's "..." menu to color that repo's tile. A small palette opens under
the "..." button with ten colors (blue, violet, magenta, green, amber, teal, orange, indigo, red and lime) that look
right in both the light and the dark theme; the chosen one shows a check mark. **Automatic** goes back to the
automatic color: the group's color when the repo is in a colored group (see *Choosing a Group Color*), otherwise the
color AgentControl derives from the repo's path. The palette's heading says which one applies, for example "Card
color: Automatic (group color Teal)". The letters on the tile are white or near-black, whichever is easier to
read on that color (at least 4.5:1 contrast in both themes). A repo that shows its own picture (see *Giving a Repo a
Card Icon*) keeps the picture's light backing so the picture stays legible, and the color appears as a ring around
it. The **status bar** on the card's left edge never changes with the color: green, amber, red and grey keep their
meaning.

![The card color palette: ten colors with a check mark on the chosen one (Teal) and an Automatic
button](images/card-color-palette.png)

## Choosing a Group Color

A group can have a color too. Choose **Group color...** in the "..." menu of one of your own group headers: the same
palette as for a card opens under the "..." button, with the same ten colors and **None**, which removes the group's
color. The chosen color shows as a short colored bar at the start of the group's header; hover over it to see its
name, for example "Group color: Teal" (screen readers announce the same).

The tiles of the group's repos that have no card color of their own use the group's color. A repo's own card color
always wins (see *Choosing a Card Color*), and a favorite in a colored group keeps its group's color while it is
listed under **Favorites**. The built-in **Favorites** and **Ungrouped** sections cannot be colored. In the main
window picture, Client Work is a teal group.

Like the group itself, its color is stored only in your own AgentControl settings file. It follows the group when you
rename it, and it is forgotten when the group is deleted or - for a group that is not part of a tree of nested groups -
its last repo leaves it.

## Reading the Chips

- **Agent package chip** (robot icon) — the agent package the repo is pinned to and its
  version, for example `contoso-agents 1.0.0`. Beside the version, a small icon shows the kind of
  source that currently supplies the files (a folder of zips, a folder of NuGet packages, a NuGet server or a Git
  repository) and that source's **alias** is shown as muted text next to it, so you can see where the files
  come from without hovering. The icon and the alias are left out when no source of yours is known to supply the
  files. The tooltip names the source in full: "Agent files: contoso-agents 1.0.0 from source 'Default' (zip
  folder)." For a Git repository the tooltip also names the tag, for example "Agent files: contoso-agents 1.0.0 from
  source 'Contoso' (git repository), tag v1.0.0." The source shown is one of **your** configured sources that delivers
  the files the repo was set up with, whatever it is called on a teammate's computer (see *Sharing a Repo With a
  Team*). When the pinned
  package is the newest one available, a small green **check mark** inside the chip (tooltip "Agent files are
  up to date") says so, in addition to the green bar on the card's left edge; it is not shown while an upgrade is
  available, while AgentControl is still checking, or when there is a problem.
- **Upgrade chip** (amber, up arrow) — **Upgrade to** and the version an upgrade would move to, for example
  `Upgrade to 1.1.0`. It appears only when one of your configured sources offers a newer version of the package (the
  newest one across all of them). **Click the chip** (its tooltip says "Upgrade the agent files to 1.1.0"), or use the
  card's "..." menu > **Upgrade to 1.1.0**, to apply it: both do exactly the same thing, with the same confirmations,
  and both are unavailable while another operation is running on the card. While AgentControl is still checking the
  source, the chip is not shown yet (the card's busy badge spins and says "Checking for updates..." when you hover it);
  a slow or unreachable source never blocks the window.
- **No agent package chip** (grey) — the repo has no pin yet. Click it, or use "..." > **Select
  Package...**, to choose one.
- **Branch chip** — the repo's current git branch. While the card
  is still being read it shows a dimmed **...** instead (see *The Main Window*). Each branch can pin its own agent
  package, so after you switch branches (see *Switching Branches*) the chip and the package chip follow the new
  branch.
- **Uncommitted changes** (amber) — the repo has uncommitted local changes; this disables the
  **Git Pull** action for that card.
- **Committed agent files** (amber) — one or more of `.github/agents`, `.github/standards`,
  `.github/templates`, `.github/skills` are tracked by git in this repo. For **Launch** this is purely
  advisory: Launch never changes git tracking state, it only warns that content meant to stay untracked (via
  `.gitignore`) appears to have been committed, and skips the check of the agent files. **Select Package...**, **Change
  package...** and **Upgrade** instead offer to *convert* the repo: after you confirm, AgentControl stops git
  tracking those folders and manages them from the package (see *Repos with Committed Agent Files* below). They
  also ensure your `.gitignore` covers the four folders, which keeps them out of git from then on.
- **Folder missing** (red) — the repo path no longer exists on disk (for example, a deleted
  folder or an unmounted network/removable drive). This suppresses the card's other chips and
  actions, and offers a "Remove from list" action instead (the card is never auto-removed, since
  the path may reappear, such as a drive being remounted). When the folder is back, choose the card's "..." menu >
  **Check again**; the badge goes away and the card's actions return, without restarting AgentControl.
- **Package source problem** (red) — the package the repo is pinned to cannot be obtained from your configured
  sources. The tooltip states which of two problems it is. "No configured source offers contoso-agents 1.0.0. Add a
  source that delivers it in Settings, or use Change package... to select the package from a configured source."
  means that none of your sources (or no source at all) lists that version - for example the source was removed, or a
  feed deleted old versions. "No configured source delivers contoso-agents 1.0.0 with the files this repo was set
  up with" means that some source lists the version, but its files are not the ones the repo was set up with: the
  package may have been republished (see *Version Immutability and Trust*). A source whose files are not proven
  identical to the recorded ones is never used. A repo
  whose pin has no recorded fingerprint (written by an older AgentControl) has nothing to check, so it is never
  refused for that reason. A newer version that one of your sources offers is **still** offered as an **Upgrade**,
  which is the way out of either problem (the tooltip then ends "Upgrade to 1.1.0 to move to a version a
  configured source offers."), so the red chip and the amber upgrade chip can be shown together. When one of your
  sources *does* deliver the identical files, there is no problem: the package chip names that source instead (see
  *Sharing a Repo With a Team*).
- **Sign-in needed** (red) — a server or a Git repository of yours needs a sign-in, and the
  background check never asks. Click the chip (or use the card's "..." menu > **Refresh**) to sign in; the chip says
  so in its tooltip (see *Signing In* and *Adding a Git Repository*). If you then cancel or close the sign-in window,
  or the server rejects what you typed, the chip stays, so you can click it again to retry. The other red source
  chips are not clickable: their tooltip explains what to change.

## Reading the Badges

A card is always the same height, whether it is idle, busy or has just failed: it has no line of status text. What is
going on is shown by small icons at the right end of the card's path row (the path shortens with an ellipsis to make
room):

- **Busy** (a spinning circle) - something is running on the card: a **Git Pull**, **Switch branch**, **Clean**, a
  launch's preparation, a refresh or the check for upgrades. Hover it for what is running. When the operation can be
  stopped, a small **Cancel** button (a circle with a cross) appears next to it.
- **Failed** (a circle with an exclamation mark, red) - the last action on the card failed, or Git did not answer in
  time. Hover it for the complete message - for example the reason a **Git Pull** failed; a screen reader reads it as
  "Failed:" and the message. It goes away when you start the next action on the card, and when that action works.
- **Skipped** (a circle with a forward arrow, amber) - **Pull all**, a group's **Refresh** or a group's **Switch
  branch...** left the repo alone; hover it for the reason (see *Pulling All Repos of a Group*, *Refreshing All Repos of
  a Group* and *Switching the Branch of a Group*). It goes away when you start the next action on the card.

A success shows no badge. The three icons differ in shape as well as color, and their colors have enough contrast
against the card in the light and the dark theme.

**When Git does not answer.** AgentControl gives each Git command on your repo 60 seconds (a **Git Pull** 10 minutes,
since it uses the network and may wait for your sign-in; switching branches 10 minutes, since checking out a large
working tree can be slow; cloning 60 minutes, which you can end sooner with **Cancel**). A Git command that takes
longer - for example on a network share that has gone away, or a Git that waits for something - is stopped, and the
card's message says: "Git did not answer within 60 seconds and was stopped; the repo's Git state is unknown. Use Refresh
to try again." The rest of the window, and the other cards, carry on meanwhile. When the cause is gone, choose
**Refresh** in the card's "..." menu. That 60-second message is for the reads that fill the card. A **branch switch**
that does not finish within its 10 minutes is stopped part-way, so the card says it plainly: "Switching to 'main' did
not finish within 10 minutes and was stopped; the result is unknown. The card shows what is on disk now." The card then
reads the branch and the uncommitted changes again, so what it shows is what is on disk; if Git left a lock file behind
(`.git/index.lock`), make sure no Git is running in that repo and delete the file before trying again.

# Package Sources

AgentControl takes agent packages from one or more **package sources**, which you manage in
Settings. Four kinds of source are supported:

- **Zip-package folder** — a folder (local, mapped drive, or UNC share) holding agent package
  zip files named `{package-name}-{version}.zip`.
- **NuGet-package folder** — a folder (local, mapped drive, or UNC share) holding `.nupkg`
  files, as a NuGet "folder feed" does. A feed folder cannot be listed cheaply, so you also give
  the **package IDs** it offers.
- **NuGet-package server** — a NuGet feed served over the web, such as JFrog Artifactory or Azure
  Artifacts. You give its **feed address** and, as for a folder, the **package IDs** you want from it.
  A server may need you to sign in (see *Signing In*).
- **Git repository** — one Git repository (https, SSH, or a local or UNC path) that delivers **one package**,
  whose versions are the repository's **tags** (for example `v1.2.0`). It uses your own Git installation and
  sign-in (see *Adding a Git Repository*).

Each source has an **alias**, the short name shown in the app. An alias belongs to **your** configuration only: a
repo's pin does not record it, so teammates can call the same source anything they like.

## Adding a Source

1. Open Settings (the gear icon) and, above the **Package sources** list, click **Add** and choose
   **Zip-package folder**, **NuGet-package folder**, **NuGet-package server** or **Git repository** from the menu
   (each item shows its icon and a one-line description; see *Adding a NuGet-Package Server* and *Adding a Git
   Repository* for the last two).
2. Type an **alias** - the name shown for this source on repo cards. It must be unique (letters are compared ignoring
   case) and cannot be changed later.
3. For a folder, enter the **location** as a full folder path, or use **Browse** to pick the
   folder. A location that contains a user name or password is refused, and so is a web address
   (a web address is a server, which has its own button).
4. For a NuGet-package folder, enter each package ID and click **Add**; at least one is required.
   A NuGet source (folder or server) also has a **Package signatures** section, where you can require signed
   packages (see *Requiring Signed Packages*). A Git repository has its own fields (see *Adding a Git
   Repository*).
5. Messages under each field say what is wrong, and **Save** stays disabled until everything is
   valid. Then save the source, and save the Settings window to keep the change.

![The Settings window with the Add menu open: the four kinds of source - Zip-package folder, NuGet-package folder,
NuGet-package server and Git repository](images/settings-add-menu.png)

Each row of the list shows the alias, an icon for the kind of source, the location (hover for
the full text) and a status. For a folder (or a Git repository given as a local path) the status is whether the
folder can currently be found, checked in the background so an offline network share never freezes Settings. A
server or a remote Git repository shows a neutral **Online source** status with a cloud icon: AgentControl
contacts it only when it needs it - when you select a package, check for upgrades, install or update files at launch
(not when the files already match) or press
**Test connection** - never just to draw the list, because
that could mean a wait, or a sign-in, for a window you only opened to look. A NuGet source (a folder or a server)
that requires signed packages also shows a small **Signed only** badge with a shield; hover over it to see that
signed packages are required and, when you pinned a publisher, that only that publisher is accepted (shown by the
start and end of its certificate fingerprint).

The Settings window and the package source editor windows can be **resized** (drag an edge or corner): paths and
feed addresses can be long, so the fields and the source list widen with the window and show more of the text, and a
window made shorter than its content scrolls while **Save** stays in view. The windows reopen at their usual size.

## Adding a NuGet-Package Server

Click **Add** and choose **NuGet-package server**. The dialog is a stack of titled sections - **Source**, **Packages**,
**Sign-in**, **Package signatures** and **Connection test** - and scrolls when the screen is short, while its
**Cancel** and **Save** buttons stay in view at the bottom. The **Source** section asks for:

- **Alias** — as for any source.
- **Feed address** — the address of the feed's NuGet V3 **service index**. It must start with
  `https://` and end in `index.json`, and it must not contain a user name, password, query string
  or fragment. Typical addresses:

  ```text
  JFrog Artifactory: https://<host>/artifactory/api/nuget/v3/<repo>/index.json
  Azure Artifacts:   https://pkgs.dev.azure.com/<org>/_packaging/<feed>/nuget/v3/index.json
  ```

- **Allow insecure HTTP** — off by default. A plain `http://` address is refused until you tick it,
  and ticking it shows a warning: anything you type into the sign-in dialog for that server would
  cross the network unprotected. Tick it only for a feed on a network you trust (for example a
  test server on your own machine).
- **Package IDs** (the **Packages** section) — the packages you want from this server, at least one. A server cannot be
  listed cheaply, so you name the packages. Package IDs use the same names as the NuGet packages
  themselves.
- **Sign-in** — explains when AgentControl asks you to sign in and holds **Forget saved sign-in** (see
  *Remembering a Sign-In*).
- **Package signatures** — see *Requiring Signed Packages*.
- **Connection test** — see *Testing the Connection*.

![The Add NuGet-Package Server dialog filled in with an alias, a feed address and one package
ID](images/source-editor-nuget-server.png)

## Testing the Connection

Before saving a server, click **Test connection**. It becomes available once the address is
acceptable and at least one package ID is listed. AgentControl asks the server for the versions of
the **first** package ID in your list - it reads only the version list and downloads no package, and it
saves no package or source setting. A sign-in you type during the test is handled as for any other
sign-in: kept for this session, and saved by your Git credential helper only if you tick the
remember option (see *Signing In* and *Remembering a Sign-In*). While it works you see progress and a
**Cancel test** button (separate from the dialog's own **Cancel**; a server that has to refuse a
credential first can take several seconds to answer). The result tells you in words what happened:

- **Connection OK** — the server answered and has the package; the number of versions found and the
  latest one are shown.
- **Sign-in failed** — the server needs a sign-in or refused the one given (HTTP 401): the user name,
  password or token is wrong.
- **Access denied** — you are signed in, but the server refused access (HTTP 403) and says why, for
  example that your account lacks the **ReadPackages** permission on the feed. No sign-in dialog opens,
  because a different password cannot fix a missing permission - see *Troubleshooting a Server Source*.
- **Sign-in canceled** — you closed the sign-in dialog without signing in.
- **Package not found** — the server answered, but it has no package with that ID. Check the ID, and
  that your account may see it.
- **Timed out** — signing in took longer than the allowed time (see *Signing In*).
- **Server unreachable** — the server could not be reached, or the address did not answer as a NuGet
  feed. Check that the address ends in `index.json` and that the server is reachable from your
  machine.
- **Connection failed** — anything else; the message says what.

The test may open the sign-in dialog, exactly as selecting a package would. The sign-in you give is kept for the
session, so when you close Settings - saved or not - the cards that showed **Sign-in needed** are checked again with
it (see *Signing In*). If you change the
address, the insecure-HTTP tick or the package IDs, the last result is cleared, because it described
the old values.

## Requiring Signed Packages

A **NuGet-package folder** or **NuGet-package server** source can insist that every package it supplies
is **validly signed**. An agent package changes the instructions your AI agent follows in a repo, so this
is how an organization decides who may publish what reaches those repos. In the source's dialog, under
**Package signatures**:

- **Require signed packages** — off by default. When it is on, AgentControl never installs a package from
  this source that is unsigned, whose signature is invalid, or whose signer your computer does not trust.
  The check is made **every time** a package is used, including one AgentControl downloaded earlier, so
  turning the option on later, or changing the fingerprint, takes effect immediately.
- **Trusted signer certificate fingerprint (SHA-256)** — optional, and **recommended**. Without a
  fingerprint, *any* validly signed package that chains to a certificate authority your computer trusts is
  accepted, including a package signed by an unrelated publisher. With a fingerprint, only packages signed
  by that publisher are accepted. The field is usable only while the checkbox is ticked. Paste the
  fingerprint as you find it - 64 hexadecimal characters, in upper or lower case, with or without colons,
  dashes or spaces; AgentControl saves it in one normalized form, and a value that is not a SHA-256
  fingerprint is reported and stops you saving.

**What the fingerprint is.** It is the SHA-256 fingerprint of the package **author** certificate - the
certificate of the publisher who signed the package, not the repository countersignature that a feed such
as nuget.org adds. Pinning the repository's certificate therefore does not match, and the package is
refused. To find the fingerprint of a package you trust, run

```text
dotnet nuget verify --all contoso-agents.1.2.0.nupkg
```

and read the **SHA256 hash** printed under the *Author* signature's signer certificate; a certificate viewer
on the signing certificate shows the same value as its SHA-256 (thumbprint) fingerprint.

**Your own NuGet settings are ignored for this.** The trusted signers you may have configured in your
user-level or machine-level NuGet configuration neither add publishers to nor remove the pinned publisher
from what a source accepts; the source's own dialog decides alone. A **zip-package** folder has no signature
requirement, because a zip file carries no signature.

**When a package is refused.** The upgrade or selection stops, nothing is installed, the repo is left as it
was, and a message names the package and the source. For a source with no pinned publisher it reads *"Package
'contoso-agents' 1.2.0 from source 'Feed' is not validly signed, but the source requires signed packages. It
may be unsigned, its signature may be invalid, or its certificate may not be trusted on this computer."* For
a source with a pinned publisher it reads *"... is not signed by the trusted publisher (certificate
A3AF7AF1…7641). It may be unsigned, signed by someone else, or its signature may be invalid."* - only the
start and end of the fingerprint are shown. A repo card whose package comes from a source that requires signatures
shows a small
**shield** in its package chip; hover over it to see whether any trusted signer is accepted or the signer is
pinned.

**Platforms.** Signature verification works on Windows, Linux and macOS. On any other platform the checkbox
is **disabled** and hovering over it says *"Package signature verification is not supported on this
platform"*; and if a settings file that was edited by hand requires signatures there anyway, AgentControl
refuses to list or supply packages from that source - it **fails closed** - rather than silently skipping
the check.

**Certificates and revocation.** Verification needs the computer to trust the certificate chain of the
signer, which on Windows, macOS and most Linux systems means the operating system's trust store. A package
signed with a certificate from a private authority needs that authority in the trust store. NuGet also
checks whether certificates have been revoked, which needs network access to the certificate authority; on a
computer that is offline, or behind a firewall that blocks it, verification of an otherwise good package can
fail, in which case the message above is shown.

**Signing your own packages** (for authors): sign a package with a code-signing certificate, then publish it.
Sign with the same certificate every time, so the fingerprint your consumers pin stays valid until the
certificate is renewed:

```text
dotnet nuget sign <package>.nupkg --certificate-path <signing.pfx>
    --certificate-password <password> --timestamper <timestamp-server-url>
```

(One command, shown on two lines.)

## Signing In

When a server needs credentials for something you started - **Test connection**, **Select
Package...**, **Upgrade**, or a card's **Refresh** - AgentControl opens a **sign-in dialog** over the
window you were using. It shows:

- the **server that will receive what you type** (for example `https://pkgs.dev.azure.com`) in large
  text, so you can check it is the server you meant;
- the alias of the source it is for;
- a warning when the server uses plain `http` (what you type is not encrypted), and a notice when the
  credential you gave last time was rejected;
- a **user name** box and a masked **password or token** box (for Azure Artifacts, use a personal
  access token as the password);
- the sentence **"Used for this session only - AgentControl does not save it."**;
- a **"Remember on this computer (saved by your Git credential helper)"** checkbox, unticked by default
  (see *Remembering a Sign-In*). Ticking it changes the sentence to **"Saved by your
  Git credential helper on this computer - AgentControl does not store it."**

**Sign in** is enabled only when both boxes are filled. **Cancel**, pressing Escape or closing the
window all mean "do not sign in". What happens next:

- **Wrong user name or password** — the server refuses it, AgentControl forgets it, and the operation
  reports *Sign-in failed*. It asks only once per operation and never loops; start the action again
  (for example with **Retry** in the Select Package dialog) to get a fresh dialog, which tells you the
  last attempt was rejected. On a repo card, the card keeps its **Sign-in needed** chip: click it to try again.
- **Cancel** — the operation stops with *Sign-in canceled*; nothing is remembered. If you opened the
  dialog from a repo card (its **Sign-in needed** chip or **Refresh**), the card keeps showing **Sign-in needed**,
  not *Update check failed*, so you can click the chip again whenever you are ready. AgentControl does not ask
  again by itself.
- **Taking too long** — if the sign-in is not completed within **2 minutes** AgentControl stops the
  operation and reports *Timed out*, so an abandoned dialog never holds anything up forever.
- **Success** — the credential is remembered **in memory for the rest of this session**, so the next
  operation on the same server (selecting a package after testing the connection, for example) does
  not ask again. It is forgotten if the server ever rejects it, and when you close AgentControl - unless
  you ticked **Remember on this computer**.

Only one sign-in dialog is shown at a time; if two sources need one at once, the second waits for the
first.

**Background checks never open the dialog.** When AgentControl starts, after you change Settings, when
you add a repo, and then every five minutes while AgentControl stays open (see *How Up to Date the Lists Are*), it
checks each repo's package against your configured sources for upgrades in the background.
For a server
that needs a sign-in, that check uses a credential you already typed this session (or saved, see below)
and otherwise does
**not** ask: the card shows a **Sign-in needed** chip. Click that chip, or use
the card's "..." menu > **Refresh** (or Select Package / Upgrade) - actions you start - to sign in. Each click asks
once; if you cancel, or the server rejects the sign-in, the chip stays for the next try.

**Closing Settings checks the cards again.** When you close the Settings window without saving, AgentControl checks
again, in the background and without asking you to sign in, the cards that show a **Sign-in needed** chip, another
source problem or a failed check. So if you signed in with **Test connection** (or your network came back), the
cards show it as soon as you close Settings. When you save, every card is checked anyway.

## Troubleshooting a Server Source

- **"Signed in, but '`<server>`' refused access: ..."** (headline *Access denied*) — the server knows who
  you are (for example your Windows account on an on-premises Azure DevOps Server) but your account may
  not read this feed. AgentControl does not ask you to sign in again, and does not forget a saved sign-in,
  because neither can help. The message repeats the reason the server gave. Ask the feed's administrator
  to give your account the **Reader** role on the feed (on Azure DevOps this includes **ReadPackages**);
  then choose the card's "..." menu > **Refresh**.
- **"... needs a sign-in"** or **Sign-in failed** — the server wants a user name and password or token; sign
  in as described above.
- **Server unreachable** — check the address (it ends in `index.json`) and your network.

## Remembering a Sign-In

By default AgentControl keeps what you type for the current session only. If you do not want to type a
token every time you start AgentControl, you can **opt in, for one sign-in at a time**, by ticking
**Remember on this computer (saved by your Git credential helper)** in the sign-in dialog.

**AgentControl never stores the secret itself.** It hands the sign-in to your **Git credential helper** - the
program Git already uses on your computer to keep the passwords for your Git remotes - and asks it for the
sign-in again when it is needed:

- On **Windows** the helper is normally **Git Credential Manager**, which keeps the secret in the **Windows
  Credential Manager** (look for an entry named like `git:https://<host>`).
- On **macOS** the helper keeps it in the **keychain** (Git Credential Manager or the `osxkeychain` helper).
- On **Linux** it is usually **libsecret** (the GNOME keyring or another *secret service*) or Git Credential
  Manager; a plain `credential-store` helper keeps it in a **file** (`~/.git-credentials`) that is not
  encrypted, so prefer a helper that uses the system keyring.

To see whether a helper is configured, run `git config credential.helper` in a terminal; it prints the helper's
name (for example `manager`, `osxkeychain` or `libsecret`). If it prints nothing, no helper is configured, and
the checkbox is **disabled** with a tooltip that says so (hover over it); install Git with a credential helper
(for example Git Credential Manager) to enable it. A helper that is configured only for some hosts counts as
available only for those hosts.

How it works, so there are no surprises:

- **Off by default**, and decided each time you sign in. Nothing is saved unless you tick the box, and only
  **after the sign-in worked**: a wrong password is never saved.
- **What is read.** When a server needs a sign-in, AgentControl asks the helper for an entry for that server's
  exact **scheme, host and port** (for example `https://pkgs.dev.azure.com`), **once per server per session**,
  without any dialog - also for the background checks - and never for any other server. If the helper has
  nothing, you are asked as usual.
- **A saved sign-in that stops working** (for example the token expired) is **removed** from the helper when
  the server rejects it, and you are asked once.
- **No window from Git.** AgentControl runs Git with prompts disabled and gives it ten seconds, so a helper
  that wants to ask something simply counts as "nothing saved".

**Forget saved sign-in.** To remove a saved sign-in yourself, open the server source in Settings (**Edit**) and
click **Forget saved sign-in**. AgentControl asks you to confirm, naming the server, then removes the sign-in
from your Git credential helper and from this session, and tells you the result: it was forgotten, there was
nothing saved, or the helper could not remove it. The button is disabled, with a tooltip, when no Git
credential helper is configured for the server (nothing can have been saved then) or while AgentControl is
still checking. That check runs in the background when the editor opens, and again shortly after you stop typing the
feed address (not on every keystroke), so the button becomes available a moment after you finish typing; meanwhile
its tooltip says "Checking whether a Git credential helper is available for this server...". You can always remove
the entry with the helper's own tools instead - for example
delete the `git:https://<host>` entry in the Windows **Credential Manager**, remove the item from the macOS
**Keychain Access**, or delete the entry from your Linux keyring.

## Where Credentials Come From

For a server, AgentControl looks for credentials in this order and asks you only as a last resort:

1. **What NuGet itself already knows.** If your own NuGet configuration (`nuget.config`) lists a
   source whose address is the same as the source's feed address (letters and a trailing slash are
   ignored), the credentials stored there are used. Installed NuGet **credential providers**, such as
   the Azure Artifacts Credential Provider, are also run, but only without interaction (they can sign
   in silently, for example with your Windows or Visual Studio identity, but never open a window of their
   own). A configuration entry for an Azure Artifacts feed looks like this:

   ```xml
   <configuration>
     <packageSources>
       <add key="Contoso" value="https://pkgs.dev.azure.com/contoso/_packaging/agents/nuget/v3/index.json" />
     </packageSources>
     <packageSourceCredentials>
       <Contoso>
         <add key="Username" value="you@contoso.com" />
         <add key="ClearTextPassword" value="YOUR_PERSONAL_ACCESS_TOKEN" />
       </Contoso>
     </packageSourceCredentials>
   </configuration>
   ```

   Replace `YOUR_PERSONAL_ACCESS_TOKEN` with your own token. Put it in your user-level NuGet
   configuration (`%AppData%\NuGet\NuGet.Config`). The
   `dotnet nuget add source` and `dotnet nuget update source` commands can create and update such an
   entry for you (with `--username` and `--password`; add `--store-password-in-clear-text` where the
   platform cannot encrypt it). Credentials stored in your NuGet configuration are yours to protect -
   AgentControl only reads them. AgentControl never reads or writes the `nuget.config` of a repo.
2. **A credential you already typed in this session, or one you saved earlier with "Remember on this
   computer"** (kept by your Git credential helper; see *Remembering a Sign-In*).
3. **The sign-in dialog**, at most once per operation, and only after the server has refused the
   first two.

A credential is only ever sent to a server when that server asks for it (an HTTP 401 answer) -
AgentControl never sends one ahead of time - and AgentControl offers it only to the server it was
for. A different server, a different port, or an address the first server redirects to is never given
your credential by AgentControl and never causes a sign-in dialog.

## Only Add Servers You Trust

AgentControl itself only ever offers your credential to the feed address you configured. There is one
limit it cannot remove: a feed's own index says where its package resources live, and once a server has
authenticated, the NuGet client answers sign-in challenges from other hosts that the index names with
the same credential. In testing, a second server named by a feed's index received an `Authorization`
header. So **add only servers you trust**, because the feed you add decides where package downloads
are requested from. If you do not trust a feed's operator, do not sign in to it.

## Adding a Git Repository

A **Git repository** source delivers **one package** from **one repository**: the package's versions are the
repository's **tags** that match a pattern you choose, and a version's files are the package layout (see
*Authoring a Git Package*) as it was at that tag. Use it when your team already keeps its agent files in a Git
repository: tagging a release publishes it, with no zip or NuGet package to build.

Click **Add** and choose **Git repository**. The dialog is a stack of titled sections - **Source**, **Package**,
**Versions**, **Location in repo**, **Sign-in** and **Connection test** - and scrolls when the screen is short.

![The lower part of the Add Git Repository dialog: the tag pattern, the optional folder in the repository, the
sign-in note and a successful Test connection that lists the tags matching the pattern](images/source-editor-git.png)

### Source, package and versions

- **Alias** — as for any source: unique, and fixed once the source is saved. The repo cards that get their files from
  this source show the alias in the package chip.
- **Repository URL** — where the repository is. Three forms of address are accepted, plus a local path:

  ```text
  https:       https://host/org/repo.git
  SSH:         git@host:org/repo.git
               ssh://git@host/org/repo.git
  Local path:  C:\Demo\agent-packages.git   or   \\server\share\agent-packages.git
  ```

  For a local path you can also use **Browse**. An address with a user name and password or a token in it is
  refused (AgentControl never stores credentials; see *Signing In to a Git Repository*), and so are other
  transports: plain `http://`, `git://` and remote helpers such as `ext::` are never used.
- **Package name** (the **Package** section) — the name this package has in Select Package and on repo cards. Leave
  it empty to use the alias (when the alias is a valid package name: letters, digits, `.`, `_` and `-`).
- **Tag pattern** (the **Versions** section) — which tags are versions. The text `{version}` stands for the version
  and everything else must match the tag **exactly**. The default is `v{version}`. Examples:

  | Pattern | Finds a tag such as | Version |
  | :--- | :--- | :--- |
  | `v{version}` (default) | `v1.2.3` | 1.2.3 |
  | `release/V{version}` | `release/V1.2.3-beta.1` | 1.2.3-beta.1 |
  | `ver{version}` | `ver1.2.3` | 1.2.3 |

  The version part must be a strict SemVer: three numbers without leading zeros such as `1.2.3`, optionally with a
  prerelease such as `1.2.3-beta.1`. A tag with build metadata (`v1.2.3+build.5`), with two or four numbers, with a
  leading zero (`v01.2.3`) or without a version is **ignored**. The fixed parts of the pattern are **case-sensitive**:
  `V{version}` does not find `v1.2.3`, and
  `v{version}` does not find `V1.2.3`. The box checks the pattern as you type and says what is wrong.
- **Folder (optional)** (the **Location in repo** section) — if the package layout is not at the top of the
  repository but in a subfolder (for example `packaging/agents`), enter that folder; the `.github` folders,
  `release-notes.md` and `AGENTS.md` are then taken from it. Leave it empty for the top of the repository.

**Save** stays disabled until the alias, the address, the package name, the pattern and the folder are all valid.

### Testing the connection

Click **Test connection** to try the source before saving it. AgentControl **lists the repository's tags without
cloning it** (nothing is downloaded but the list of tags), and shows which tags match your pattern. While it works
you see progress and a **Cancel test** button. The result says in words what happened:

- **Connection OK** — the repository answered and has tags that match. A summary such as "4 of 17 tags match the
  pattern" and the newest matching versions (each with its tag name) appear, and the newest version is named.
- **No matching tags** — the repository answered, but no tag is a version under your pattern (or it has no tags
  yet). The message shows a few tags the repository **does** have and reminds you to check the prefix and the
  capitalization of the pattern - the fixed parts are case-sensitive - and that the version part is three numbers
  such as `1.2.3`.
- **Sign-in needed** — the repository wants a sign-in that AgentControl could not complete (see *Signing In to a Git
  Repository*).
- **Repository not found** — the address is wrong, or your account may not see the repository.
- **Repository unreachable** — the server could not be reached (for SSH this includes a host key that is not
  trusted yet; the message says how to fix it).
- **Timed out** — Git did not answer in time and was stopped.
- **Git is too old** — the installed Git is older than AgentControl supports (see *Git on Your Computer*).
- **Connection failed** — anything else; the message says what.

If you change the address, the pattern, the folder or the package name, the last result is cleared, because it
described the old values.

### Signing In to a Git Repository

AgentControl **never stores credentials** for a Git repository and never shows its own sign-in dialog for one; it uses
the sign-in your own Git setup already provides:

- **https** — your Git credential helper (on Windows normally **Git Credential Manager**). If it needs to ask you,
  it shows its own window.
- **SSH** — your own SSH keys, or the keys in your **ssh-agent**. AgentControl runs `ssh` without any prompt, so the
  key must work **without a passphrase prompt** (load it into ssh-agent first), and the server's **host key must
  already be trusted**: connect once from a terminal (for example `ssh git@host`) and accept the host key. AgentControl
  never accepts a host key on your behalf.
- **Local path** — the file permissions of your own account.

Sign-in may be asked for only when **you** start the action: **Test connection**, **Select Package...**,
**Change package...**, **Upgrade** and the card's **Refresh**. The background checks AgentControl makes (at start,
after you change Settings and when you add a repo) **never prompt**. When one needs a sign-in, the repo's card shows a
red **Sign-in needed** chip; sign in with Git as above, then click the chip or choose the card's "..." menu >
**Refresh**.

### Git on Your Computer

A Git repository source runs the `git` program installed on your computer - the same one used for **Git Pull**,
**Switch branch...** (see *Switching Branches*) and **Clone repository** (see *Cloning a Repository*) - and
needs a recent Git: **install the latest Git**. With a Git that is too old, **Test connection** and the other actions
report **Git is too old** and say which version was found. Install a newer Git, or set **Git executable** in
Settings (see *Settings*) to a newer `git`.

### What Git Does and Never Does

AgentControl runs Git with a locked-down command line, because the contents of a repository are not trusted:

- It **lists** tags (no clone), and to apply a version it **fetches just that tag, one commit deep**, and then reads
  **only the package layout** straight from the fetched commit - nothing is checked out: the four managed folders
  (`.github/agents`, `.github/standards`, `.github/templates`, `.github/skills`), `release-notes.md` and `AGENTS.md`
  (inside the configured folder, if any). Each file is written exactly as the commit holds it (no line-ending
  conversion, no filters). Nothing else in the repository is read or written.
- It **never runs hooks**, never initializes or updates **submodules**, never runs **Git LFS** filters, and never
  uses **remote helpers** (such as `ext::` or `fd::`). Only https, SSH and a local path are allowed - never plain
  `http` or `git://`.
- A **symbolic link or submodule** inside the package layout makes AgentControl refuse that version, and the
  `.git` folder is **never copied** into your repo.
- The fetched files are **cached** per repository and commit in AgentControl's own folder under your local
  application data (the last few commits per repository are kept), so a version already used on this computer is
  applied again without the network.
- It does not change your Git configuration, and it does not override Git's safety checks (for example "dubious
  ownership" is reported, not bypassed).

### Where Git Sources Are Recorded

Like the other kinds, a Git source is saved in your `settings.json` (see *What Is Stored*). A repo's pin records the
package name, the version and a fingerprint of the agent files - not the source, the tag or the commit - see
*Version Immutability and Trust* for what happens when a tag is moved.

On a repo card, the package chip of a repo whose files come from a Git repository shows the Git icon and the alias of
your source that supplies them:

![A repo card whose agent package comes from a Git repository: the package chip shows contoso-agents 1.1.0 with a check
mark for up to date, the Git icon and the source's alias Contoso Git, followed by the branch
chip](images/repo-card-git.png)

## Editing and Removing a Source

Select a row and click **Edit** (the **Edit** and **Remove** buttons sit above the list and act on the
selected row) to change its location (a server's feed address and insecure-HTTP
choice, a Git repository's address, tag pattern, folder and package name) or (for NuGet) its package IDs; the alias
is fixed, and a server opens the same dialog as when
adding, including the **Sign-in** section with **Forget saved sign-in** (see
*Remembering a Sign-In*), the signature options and **Test connection**; a Git repository opens the Git dialog
(see *Adding a Git Repository*).
**Remove** asks for confirmation. Removing a source is allowed
even when repos get their agent package from it, but the confirmation tells you how many do: "N repo(s) get its agent
package from 'Contoso'. Without it those repos use another configured source that delivers the identical files; if
there is none they will show a "Package source problem"." (see *Sharing a Repo With a Team*).

## What Is Stored

Sources are saved in your per-user `settings.json` (in AgentControl's folder under your user
profile) as alias, kind, location, package IDs and - for a server - the insecure-HTTP choice, - for a
NuGet source - whether signed packages are required and the optional publisher fingerprint (a fingerprint is
public information, not a secret) and - for a Git repository - the tag pattern (`TagPattern`), the optional folder
in the repository (`Subfolder`) and its one package name. The same file also remembers, for each repo in your
list, the alias of the source that last supplied its agent files (a per-user cache, so AgentControl need not
read every source again at each check). Each
repo's `.agentcontrol.json` pin records only the package name, the exact version and a **content
identity** of the agent files that were applied (`ContentIdentity`: `files-sha256:` and a SHA-256 over the files
themselves, the same whether they came from a zip, a NuGet package or a Git tag; see *Version Immutability and
Trust*), plus whether you declined the `AGENTS.md` template offer and a schema version (4). It records **no package
source and no Git commit**: a pin is committed and shared, while sources and their aliases are each user's own
configuration. A pin an older AgentControl wrote may still name a source (`Source`) or a commit (`SourceRevision`);
AgentControl reads the source only as a hint for choosing among your own sources and removes both the next time it
saves the pin.
AgentControl never reads or writes a repo's own `nuget.config`, and keeps its NuGet caches
in its own folder under your user profile.

| Item | Stored? |
| :--- | :--- |
| Alias, kind, location, feed address, package IDs, signature options, Git tag pattern and folder | In `settings.json` |
| Which source last supplied a repo's agent files | In your `settings.json` only, never in the repo |
| Package name, version and content identity | In the repo's `.agentcontrol.json` |
| The user name and password or token you type in the sign-in dialog | **Never by AgentControl** - memory only |
| The same sign-in, when you tick **Remember on this computer** | Only by **your Git credential helper** |
| A Git repository's sign-in (https credentials, SSH keys) | **Never by AgentControl** - your Git setup holds it |
| Secrets in the log, the settings, a pin file or the repo | **Never** - redacted (arguments: see below) |
| Release check: on or off, time of the last check, skipped version, end of a reminder | In `settings.json` only |
| Launch profile arguments | Plain text in `settings.json` and **in the log, as typed** |
| Launch profiles and every default launch profile | In `settings.json` only, never in a repo |

**Secrets in the log: never** - the log redacts the secrets AgentControl handles. The arguments you type in a launch
profile are different: they are your own text, stored as plain text in `settings.json`,
never in a repo, and written to the log as typed, so a launch can be diagnosed. Do not type a secret into them; keep it
in an environment variable and reference it from the arguments - `$env:NAME` in PowerShell, `%NAME%` in `cmd`,
`$NAME` in a POSIX shell. AgentControl never expands the reference: the settings and the log hold `$env:NAME`, and only
the shell puts in the value when it runs the tool.

The log removes passwords, authorization headers (whatever their scheme) and the query strings and user
information of addresses, and the same clean-up is applied to the error messages AgentControl shows -
and to any unexpected error that reaches AgentControl's last-resort handlers before it is written to the log.

A source location that contains a user name, password, query string or fragment is refused, so a
secret cannot end up in `settings.json` by being pasted into an address.

Besides your package sources, your repositories' own Git remotes (**Git Pull**, **Pull all**, **Switch branch**,
**Clone**) and the certificate revocation checks of signed NuGet packages (see *Requiring Signed Packages*), the only
server AgentControl contacts is `api.github.com`, to look for a newer AgentControl release (see *Staying Up to Date*):
in the background at most once a day, and each time you click **Check for updates** in About. That request carries no
sign-in, no cookie and nothing about you or your repositories - only a `User-Agent` naming AgentControl and its version,
which GitHub requires. It goes through your system proxy, if any; a proxy that asks for a sign-in gets your Windows
credentials, as it does from any other Windows application. Turning the check off in Settings stops the background
check; the About button still asks when you click it.

## Moving From a Single Package Source Folder

Earlier versions had a single "package source folder". If your settings still have one, it
appears automatically as a zip-package folder source named **Default**. Repos pinned before
sources existed keep working: when such a pin has no fingerprint to check, AgentControl prefers `Default` among the
sources that offer the version, so nothing needs to be redone.

## Sharing a Repo With a Team

A repo's `.agentcontrol.json` is committed and shared, but the sources in Settings belong to each person: you may
have called a source `Contoso` while a teammate reaches the same agent files through a NuGet server they named
`Artifactory`, a folder of zips, or a Git repository. So the pin names **no source at all** - only the package, the
version and the **content identity**, which is computed from the agent files themselves (see *Version Immutability and
Trust*). Teammates may therefore use **any alias and any kind of source**, as long as one of their sources offers the
same package name and version and - verified - delivers the identical files. The files are matched by **content**,
never by name:

1. AgentControl asks **your** configured sources, in the order of your list in Settings, which of them offer the
   package name and version the pin names.
2. It fetches them - the one that last supplied this repo's files on your computer first - and uses the **first whose
   files are identical** to what the pin recorded. A source whose files differ is never used, however well its
   package name and version match. A pin that recorded no content identity (for example one written by an older
   AgentControl) has nothing to check, so it is never refused: AgentControl uses the source that last supplied the
   repo, else the source an older pin file named, else the first of your sources that offers the version.
3. If no source of yours offers the version you see the red **Package source problem** chip saying that no configured
   source offers it; if some offer it but none delivers the recorded files, the chip says that no configured source
   delivers it with the files this repo was set up with.

When a source supplies the files, the card shows no problem. The package chip names the source that is really
used (its alias, kind icon and tooltip), the **Upgrade** check looks at all the sources that offer the package (the
newest version wins; with equal versions the source higher in your list wins), and **launching** a freshly cloned repo
restores the agent files from that source (only when files have to be installed; a launch whose files already match the
pin reads no source at all). AgentControl remembers which source supplied the files in **your own**
settings, never in the pin. Launching never rewrites the pin, so it never changes a file in your working tree.
**Select Package...**, **Change package...** and **Upgrade** are deliberate actions: they record the package name, the
version and the identity of the files, and make the source you used the one remembered for the repo. Sign-in rules are
unchanged: the background check never asks you to sign in, so a source that needs one is simply not used for the check
until you refresh it.

## Version Immutability and Trust

A pin names a package and a version, but a version number is only a label: whether the content behind
`contoso-agents 1.1.0` can change later depends on the source. AgentControl therefore also records a **content
identity** in the pin: `files-sha256:` followed by a SHA-256 computed over the **agent files themselves** - exactly the
files AgentControl writes into `.github/agents`, `.github/standards`, `.github/templates` and `.github/skills`, each
with its path, size and bytes, in a fixed order. Release notes, the `AGENTS.md` template and anything else in the
package are not part of it. Because it describes the files rather than the container, the identity is **the same for the
same files** whether they came from a zip, a NuGet package or a Git tag, however they were compressed or ordered, and
whichever source delivered them - which is what lets teammates use different sources (see *Sharing a Repo With a
Team*), and what proves that the files you apply are the ones the repo was set up with.

AgentControl uses the identity to refuse a version you already applied that has been **republished** with different
files, or whose Git tag was **moved** to other files (see *Republished Versions* below). The
identity detects a changed package; it does not tell you who published it. For a NuGet package the identity describes
the files of the copy **cached on this computer**, so a **server-side republish of a version that this computer already
has cached is not detected** until that cached copy is cleared (AgentControl's NuGet caches live in its own folder under
your user profile and may be deleted while AgentControl is closed; they are downloaded again when needed). Another
computer that has not cached the version yet gets, and reports, the new content - which is the warning you want - but
the first one keeps the old copy. This is why a published version number must never be reused.

- **Zip-package folders and NuGet-package folders** - anyone with write access to the folder can overwrite
  `contoso-agents-1.1.0.zip` or `contoso-agents.1.1.0.nupkg` in place. For a NuGet folder this can also make
  machines differ: AgentControl keeps a private package cache for each source and uses the copy it unpacked first,
  so a machine that already has 1.1.0 keeps the old content while one that did not gets the new content - and
  because the identity describes the files of the copy a machine unpacked, the second machine reports a changed
  package, which is the warning you want.
- **NuGet-package servers** - nuget.org, JFrog Artifactory and Azure Artifacts normally refuse to overwrite a
  version that is already published, but some servers can be configured to allow a redeploy, or a delete followed
  by a push of the same version.
- **Git repositories** - a tag is only a name for a commit, and it can be **moved** to a different commit (a forced
  tag), or deleted and created again. AgentControl does not record the commit or watch the tag: it checks the
  **files** the tag delivers. A moved tag that delivers other files is refused exactly like a republished package (see
  below); one that delivers the identical files makes no difference. Annotated tags are recommended, but they can be
  moved too.

To keep a version trustworthy:

- Restrict write access to shared package folders to the people who publish.
- Turn on "no overwrite" (immutable versions) wherever the server offers it.
- Never reuse a version number: publish a new version instead, even for a small fix. For a Git repository this
  means **never moving, and never deleting and re-creating, a tag** - tag a new version instead.
- For NuGet sources, use **Require signed packages** with a pinned publisher fingerprint (see *Requiring Signed
  Packages*), so a package that was not signed by your publisher is refused. A signature does not stop the
  publisher itself from signing different content under the same version, so the rules above still apply.

### Republished Versions

When AgentControl is about to apply or restore the exact version your repo is pinned to and finds that its files
no longer match the identity in the pin - because the package was republished, or its Git tag was moved to other
files - it does **not** quietly replace your agent files:

- **Upgrade** and the **installation or update of agent files when you launch** stop, change nothing and tell you in a
  message that no configured source delivers the package "with the files this repo was set up with" (it "now contains
  different files than the copy this repo was set up with, although the version number is the same") and may have been
  republished. At launch the message is the one of the "Launch anyway?" question: **Launch anyway** starts your tool
  without the files (or, after an **Update from package** that failed part-way, with the files exactly as they are on
  disk, which may be partially updated), **Cancel** (the default) starts
  nothing. The right fix is for the package's maintainer
  to publish the changed files as a **new version**. If you trust the
  change and want the new content anyway, use the card's "..." menu > **Change package...** and choose the same
  version again, as described next; the new content's identity is then recorded. (The source does not matter: a
  version of the same name that has another file set is never used just because it has the same version number - see
  *Sharing a Repo With a Team*.)
- **Change package...** (and **Select Package...**) of that same version asks you to confirm first (a question that
  names the package and defaults to **No**); only **Yes** replaces the agent files and records the new identity.
  The check compares the package, the version and the files, whichever source delivers them.
- **A moved Git tag** is handled in exactly the same way, because only the files matter: there is no separate warning
  chip, and a tag that was moved to a commit with the very same files is not a concern at all. An upgrade to a
  **newer** version is still possible while the files of the pinned version cannot be matched.
- A pin made before identities existed, or by a source that cannot provide one, has nothing to compare, so you are
  **never warned** about it: the identity is simply recorded the next time you select a package or upgrade (choosing
  the same package and version again with **Change package...** is enough, and also switches on the full check of
  your files before a launch, see *Launching*). A launch never writes the pin, so it never changes a file in your
  working tree.

Content identities are recorded in the pin file with **schema version 4**. An older AgentControl refuses to read or
change such a pin (it tells you to update), so keep the same AgentControl version across the people who share a
repo's pin. Pins made by earlier versions still load: an older pin recorded a fingerprint of the zip or NuGet *file*,
or the commit of a Git tag, which cannot be compared with the identity of the files, so it is read as having **no
identity** - you are never warned because of it, but it also cannot be used to match a source - and the identity of
the files is recorded the next time you select a package, change it or upgrade. The source and the commit that older
pins named are no longer stored.

# Selecting and Upgrading Agent Packages

A repo's card shows **Select Package...** in its "..." menu while the repo has no pin, and **Change package...**
once it has one; **Upgrade to x.y.z** is added when a newer version is available.

## How Up to Date the Lists Are

AgentControl is meant to stay open all day, and new package versions are published meanwhile (to a NuGet server, a
folder of zips or as a Git tag). What a source offers is therefore never trusted for long:

- **Every action you start reads the sources again.** Opening **Select Package...** or **Change package...**
  (and **Retry** in it), the card's **Refresh** (and the refresh after a **Git Pull**), a group's **Refresh** and
  **Upgrade** all ask the sources what they offer *now*, so a version published a minute ago is in the list. Within the
  one open Select Package dialog, switching between sources and packages does not read them again; a group's
  **Refresh** reads each source once for the whole group, not once per repo.
- **Automatic checks use a list that is at most five minutes old.** The upgrade badges, and finding the source that
  supplies a repo's package before a launch, never rely on a list older than five minutes.
- **Upgrade badges follow without you doing anything.** While AgentControl is open it checks every card's package
  against your sources again every five minutes - the same check as at start, which never opens a sign-in dialog and
  skips a card whose folder is missing or that is busy - so a new version appears as an upgrade chip within about five
  minutes. A source that cannot be read, or that needs a sign-in, is reported on the card as at start; click **Sign-in
  needed** or use **Refresh** to sign in. Each source is read once per round, however many repos use its packages (a
  source that is down is not asked again for each repo, only again in the next round). The checking stops when you close
  the window.
- **Closing Settings re-checks the cards with a problem.** Closing the Settings window without saving checks again
  the cards that show a source problem or a failed check (saving checks every card anyway), so a sign-in made with
  **Test connection**, or a connection that came back, shows on them at once.

## Selecting an Initial Package

A repo with no `.agentcontrol.json` pin yet (for example, a repo just added to the list)
shows **Select Package...**. Choosing it opens a dialog with three columns:

1. **Source** — every configured package source, with its kind icon, alias, kind and the number of
   packages it offers. Each source loads
   in the background with a progress indicator; if a source cannot be read (for example, an
   offline share, or a server that could not be reached), it shows **Unavailable** and its error appears
   in the dialog with a
   **Retry** button that reads just that source again, and the other sources still work. A server
   that needs a sign-in opens the sign-in dialog (see *Signing In*) when you select it.
2. **Package** — the packages the selected source offers.
3. **Version** — until you pick a package it reads "Select a package to see its versions."; once you
   do, its versions in descending order, defaulting the
   selection to the latest. If the versions cannot be read, the error is shown with **Retry**
   beside it. Reading a server can take several seconds, and a canceled or failed sign-in can be
   retried from here without closing the dialog. A Git repository source offers its one package, and its versions
   are the matching tags; Git may ask for your sign-in here (see *Signing In to a Git Repository*).

![The Select Package dialog with the source Contoso, the package contoso-agents and the version 1.1.0
selected](images/select-package.png)

On confirm, AgentControl runs the same extract-and-pin sequence as an upgrade: validate the
package, delete the four managed folders if present, extract the new files, ensure your
`.gitignore` covers the four managed folders, write the `.agentcontrol.json` pin (the package name, version and
content identity - no source), offer the `AGENTS.md` template if applicable (see *AGENTS.md Template Offer* below),
then show the
release notes. While this runs the card shows
that it is busy and offers **Cancel**. If the repo has agent folders committed to git, AgentControl asks first
(see *Repos with Committed Agent Files* below).

## Changing the Package or Version of a Pinned Repo

A repo that already has a package shows **Change package...** in the "..." menu's **Agent files** group. It opens the
same Select Package dialog, **preselected** on the source that supplies the repo's files, the package and the version.
Use it to:

- **Move to another version or package** (for example an older version, or a package from another source): pick it
  and confirm; AgentControl runs the same extract-and-pin sequence as an upgrade and nothing more is asked (unless the
  repo has agent folders committed to git, see *Repos with Committed Agent Files*).
- **Accept changed content of the version you already use**: choose the **same** version again. If its content has
  not changed there is nothing to confirm; if it has changed (a republished zip or NuGet package, or a Git tag moved
  to other files), AgentControl asks you to confirm, with **No** as the default - only
  **Yes** replaces the agent files and records the new content identity (see *Republished Versions*).

The messages of **Upgrade** and of an install or update at launch, when they refuse a changed package, point to this
action: use the card's "..." menu > **Change package...** and choose the same version again.

## Upgrading an Already-Pinned Repo

Once a repo has a pin, the "..." menu's **Agent files** group shows **Upgrade to x.y.z** instead, appearing
whenever one of your configured sources offers a newer version of the pinned package - the newest across all of them
wins, and with equal versions the source higher in your list does (shown by the
upgrade chip, which you can also click to start the upgrade). It is offered even while the card shows a **Package
source problem**, because upgrading is the way out. An upgrade you start while the card is still being read waits for
that read first, and stops with the message "The pinned package changed; check for an upgrade again." when the pin
file turned out to name another package or version. Upgrading:

1. Opens and validates the new package. If it opens without error, its contents are
   assumed good - unless the source requires signed packages (see
   *Requiring Signed Packages*), in which case a package that is not validly
   signed (or not signed by the pinned publisher) is refused and nothing is changed.
2. Deletes the four managed agent folders under the repo root, if present.
3. Extracts the new files into those same four folders.
4. Ensures your `.gitignore` covers the four managed folders (adding them if not already
   covered), so they are far less likely to be committed by accident.
5. Rewrites the `.agentcontrol.json` pin to the new package name, version and
   content identity (no source and no commit). (If the
   version is the one you are already pinned to but its content changed, the upgrade stops before step 2 - see
   *Republished Versions*.)
6. Offers the package's `AGENTS.md` template if applicable (see
   [AGENTS.md Template Offer](#agentsmd-template-offer) below). This question comes first.
7. Shows the new package's `release-notes.md` (when the package includes one) in a
   non-modal, resizable window, in front, once the question (if there was one) has been answered. A Markdown link
   in the notes - `[text](https://...)`, `<https://...>` or a bare `https://...` address - is shown as a link: hover
   over it to see the full address, then click it (or focus it with **Tab** and press **Enter** or **Space**) to open
   it in your default web browser. Only `http` and `https` addresses become links; anything else (a `file:` path,
   `mailto:`, a relative path) is shown as plain text and is never opened, because release notes come from packages.
   Inline `` `code` `` is shown in a monospace font, without the backticks.

There is no rollback if a step fails partway through — a message box reports the error, and
you are expected to resolve it manually. Any local customizations you may have added inside
the four managed folders are not preserved across an upgrade: AgentControl always performs a
blind delete-and-replace of those exact four folders, never a precise diff against the
previous package's contents.

## Repos with Committed Agent Files

If a repo has some of the four managed folders (`.github/agents`, `.github/standards`, `.github/templates`,
`.github/skills`) committed to git - the card shows the amber **Committed agent files** chip - AgentControl cannot
manage them from a package as they are: adding them to `.gitignore` has no effect on files git already tracks, so
replacing them would leave git showing the old files as modified or deleted and the new ones invisible, and committing
everything would record a broken mix. So **Select Package...**, **Change package...** and **Upgrade** convert such a
repo, only with your consent:

1. AgentControl asks git, at that moment, which of the four folders are tracked (the chip is not relied on, as it can
   be out of date), and - **before anything is downloaded or changed** - shows a question that names the repo, the
   tracked folders and the package. For example: *'my-repo' has agent files committed to git in .github/agents,
   .github/standards. AgentControl manages these folders from the package and keeps them out of git. To continue,
   AgentControl will stop tracking them in git (the files stay on disk until the package replaces them), add them
   to .gitignore, and apply contoso-agents 1.1.0. Commit the result afterwards to finish the change. Continue?*
   The card shows that it is busy while the question is open, and **No** is the default.
2. If you answer **No**, nothing changes at all: nothing is downloaded, git still tracks the same files, your files,
   `.gitignore` and the pin are untouched, and the card says the action was canceled.
3. If you answer **Yes**, AgentControl opens and validates the package as usual and then, just before replacing the
   files, tells git to stop tracking exactly the folders that were tracked (`git rm -r --cached`: only git's index
   changes, nothing is deleted from your disk by this step). If git cannot do that - for example another git process
   is running in the repo - the apply stops before any file is replaced, and the message says nothing was changed.
4. The package is then applied as described above (the old files are replaced, `.gitignore` is updated and the pin is
   written). The **Committed agent files** chip clears, and the **Uncommitted changes** chip appears, as expected:
   the removal of the old files from git is staged but not committed.
5. **Commit the change** - the deletions of the old files, `.gitignore` and `.agentcontrol.json` - to finish. The
   card's status message reminds you.

A repo that has no managed folders tracked by git, or whose git state cannot be read (git is not installed, or the
folder is not a git repository), is applied exactly as before, with no question. **Launch** never converts a repo: it
still leaves the managed folders alone and skips the check of the agent files, as described under *Launching*.

# Launching

Click **Launch** on a repo card (the button names the agent tool of the repo's launch profile, for example **Launch
Copilot**, or just **Launch** when the tool has a long or unknown name) to start your configured agentic CLI tool in
that repo's working directory, with the repo's **launch profile** (its tool and arguments; see *Launch Profiles*). The
Launch button's tooltip names the profile and where it was chosen, for example "with the launch profile Review (from the
group Client A)". Launch is a **split button**: the small arrow next to it opens a list of all your launch profiles,
with a check mark on the one this repo launches with (which may come from the repo, from a group it is in, or from
Settings); choosing one launches **once** with it and changes no default. Agent-package state does **not block** a
launch — an agentic CLI tool remains useful whether or not any agent files are present, and may even help you migrate
away from agent files you've committed to the repo. The one thing that can stop a launch is your own **Cancel** when
agent files that were needed could not be installed (see below). If the card is still being read when you click
**Launch** (its busy badge spins), the launch waits for that read, without holding up the window, so the check below
sees the repo as it is now (see *The Main Window*).

Before starting the tool, Launch checks that the agent files in the repo are those of the package the repo is pinned
to. The check looks at the **files themselves** in the four managed agent folders (`.github/agents`,
`.github/standards`, `.github/templates`, `.github/skills`), not just at whether the folders exist, so a repo whose
folders are there but whose files are partly missing (for example after an interrupted sync) is noticed. It follows
these rules, and the first that applies wins:

1. If the repo has **committed agent files** (see the warning chip above), the four managed folders are never touched
   — no delete, no extract — and Launch proceeds straight to starting the tool with an informational status message.
2. Otherwise, if the repo has **no pin yet**, Launch proceeds anyway with an informational status message noting that
   no managed agent files are present.
3. Otherwise, if the four managed folders contain **no files at all** (the folders are missing or empty — the common
   case for a freshly cloned repo whose `.gitignore`'d agent folders were never unpacked on this machine),
   AgentControl **silently installs** the **currently pinned** version before proceeding, from whichever of your
   configured sources delivers the files the pin recorded (the one that last supplied this repo first; see *Sharing a
   Repo With a Team*). It never auto-upgrades to a newer version during this check; upgrading always remains a
   separate, deliberate action.
4. Otherwise, if the pin records **the identity of its files** (every pin written by this version of AgentControl; see
   *Republished Versions*), AgentControl compares the files on disk with it. This is done on your own computer, on a
   background thread, and **nothing is downloaded and no package source is read** when the files match. The files are
   compared **byte for byte, line endings included**: if you change a file in a way that only converts its line
   endings, it counts as changed. Only the files in the four managed folders count; your own `AGENTS.md`, other
   files in `.github` and empty folders do not. If the files **match**, the tool starts at once, with no question.
5. If the files **differ** — a file is missing, changed or added, or something in the folders cannot be read, such as a
   folder that is a link — AgentControl asks you in a window:

   > The agent files in 'repo' do not match the package this repo is pinned to (package version). Some files may be
   > missing, changed or added — for example you may be trying out new agent files. **Update from package** replaces
   > the agent folders with the pinned package's files and discards any changes there. **Keep current files** launches
   > with the files exactly as they are.

   The buttons are **Update from package** and **Keep current files**; **Keep current files** is the default (it has
   the focus, and **Esc** or closing the window also keeps your files). Keep launches with the files untouched.
   Update deletes the four managed folders and installs the pinned package's files, exactly as a restore does, and
   then launches. AgentControl does not remember your answer: while the files differ you are asked again on every
   launch, so a difference can never hide. Nothing is written to the pin.
6. A repo whose pin was written by an **older AgentControl** records **no identity of its files** (see
   *Republished Versions*), so there is nothing to compare the files with, and getting the package just to compare
   would cost a source listing or a download on every launch. Such a repo keeps the simple check: when all four
   managed folders exist, Launch starts the tool with a status message saying the files cannot be verified; when a
   folder is missing, the pinned version is installed silently, as in rule 3. Choosing the package once more with
   **Change package...** (or upgrading) records the identity in the pin, and the full check described above then
   applies.

When AgentControl installs files (rule 3, rule 6's missing folder, or **Update from package**), it also offers the
package's `AGENTS.md` template if applicable, consistent with Select Package and Upgrade (see
[AGENTS.md Template Offer](#agentsmd-template-offer) below). The pin file is never rewritten by a launch.

**If the files that are needed cannot be installed** — the package source is unreachable, no configured source offers
the pinned version any more ("No configured source offers ..."), a file cannot be written, or sources offer the pinned
version but none delivers the files this repo was set up with (the version has been republished with different files,
or its Git tag moved to other files; see *Republished Versions*, in which case nothing is installed) —
AgentControl tells you why in a window that ends with "Launch anyway?". The buttons are **Launch anyway** and
**Cancel**; **Cancel** is the default (and **Esc** or closing the window also cancels). **Launch anyway** starts the
tool without (all of) its agent files. After an **Update from package** that failed, the agent files may already be
partially updated or incomplete (the update replaces the managed folders before it copies the package's files), and
the window says so; **Launch anyway** then starts the tool with the files as they are on disk. **Cancel** starts
nothing and records no launch. If you cancel the wait itself while the check is running, the tool is launched as well.

## Launch Profiles

A **launch profile** is a name, an agent tool (one of the well-known tools or a custom command line of its own) and its
arguments - for example **Review** = Claude Code with `--agent reviewer`, or **Long session** = GitHub Copilot CLI
with `--context long_context`. Launch profiles are the **only** place where you choose what **Launch** runs: Settings
has no separate agent tool or arguments, only the default **Launch profile**. There is **always at least one** profile.

Open **Settings** > **Profiles...** to manage them: **+** adds a profile, **-** removes the selected one (asking first
when repos, groups or the Settings default use it; it is unavailable while only one profile is left, and its tooltip
says why), the arrows change the order (the order of the menus), and on the right you change the selected profile's:

- **Name** - unique ignoring letter case, up to 40 characters; **+** names a new profile "New profile",
  "New profile (2)"...
- **Agent tool** - **GitHub Copilot CLI** (`copilot`), **Cursor** (its agent CLI, `cursor-agent`, not the `cursor`
  editor command), **Claude Code** (`claude`), or a **Custom command** line that you supply
  yourself (a custom-command profile needs one). In a custom command line, quote the executable path if it contains
  spaces, for example `"C:\Program Files\My Tool\tool.exe" --flag`. Double quotes work in every shell; single quotes
  (`'C:\Program Files\My Tool\tool.exe' --flag`) work in PowerShell and POSIX shells but not in `cmd`, which only
  understands double quotes (AgentControl hands `cmd` the command exactly as typed, quotes included). When the launch
  shell is PowerShell, AgentControl automatically adds the PowerShell call operator (`&`) in front of a command that
  starts with a quote, so you do not need to type it yourself (a command you already start with `&` is left alone).
  Commands launched through `cmd` or a POSIX shell are used exactly as typed.
- **Arguments** - flags added after the tool's command each time the profile is launched, for example
  `--model claude-opus-5.5 --reasoning-effort high`. Point at the box to see the chosen tool's common flags with an
  example (the help follows the tool when you change it): GitHub Copilot CLI's `--model <id>`,
  `--context default|long_context`, `--reasoning-effort none|minimal|low|medium|high|xhigh|max` and `--agent <name>`;
  Claude Code's `--model <alias or id>` (add `[1m]` for the long context, for example `opus[1m]`),
  `--effort low|medium|high|xhigh|max` and `--agent <name>`; Cursor's `--model <id>`; for a custom command, the
  arguments are appended to it. The arguments are **yours, like a custom command line**: AgentControl adds them after a
  space and passes them to the shell **as typed** (only blanks at the very start and end are dropped), without quoting
  or checking them, so the shell's own rules apply (PowerShell treats `$`, backticks and `;` specially; `cmd` treats
  `&`, `|`, `^` and `%` specially). They are kept on one line: a line break you paste shows as a space at once. The
  arguments are saved as plain text in `settings.json` and written to the log as typed, so **do not type a secret** (a
  token, a password) here: keep it in an environment variable and reference it - `$env:NAME` in PowerShell, `%NAME%` in
  `cmd`, `$NAME` in a POSIX shell. AgentControl never expands the reference itself; only the shell puts in the value,
  after AgentControl has logged the text, so the log and the settings show `$env:NAME`, not the secret.

While a profile breaks a rule the problem is shown and **OK** is unavailable. **OK** keeps the changes and **Save** in
Settings stores them; **Cancel** or **Esc** changes nothing. Removing the profile chosen as the Settings **Launch
profile** makes the first remaining profile the default, which takes effect when you **Save**.

![The Launch profiles window: on the left the list of profiles, Review (Claude Code, selected) and Long session (GitHub
Copilot CLI), with the add, remove, move up and move down buttons under it; on the right the selected profile's Name
Review, Agent tool Claude Code and Arguments --agent reviewer; Cancel and OK at the bottom](images/launch-profiles.png)

Each repo launches with the profile chosen nearest to it:

1. the repo's own choice - card menu **...** > **Default launch profile**;
2. otherwise the choice of the repo's group, or of the nearest group it is inside (see *Nested Groups*) - group
   header menu **...** > **Default launch profile**;
3. otherwise the **Launch profile** chosen in Settings, which always names one of your profiles.

Both menus offer **Inherit (now: *profile*)**, which removes the choice at that level and shows what you would get,
then every profile; the current choice is checked. The Launch button's arrow and the Settings **Launch profile** list
only your profiles. Renaming a profile keeps every choice of it; removing a profile makes the repos and groups that
chose it inherit again. Renaming a group keeps its choice; deleting a group forgets it.

**Your first launch profile.** The first time this version of AgentControl starts with settings from an earlier
version, which stored one agent tool (and, in some development builds, arguments for each tool) in Settings, it turns
them into one launch profile: the agent tool you had chosen, its custom command line if you used one, and the arguments
you had typed for that tool, named after the tool - for example **GitHub Copilot CLI** or **Custom command** - and
chosen as the Settings **Launch profile**. Every repo and group launches with it exactly as before until you choose
otherwise; rename it or add more profiles like any other. A first run with no settings starts with a **GitHub Copilot
CLI** profile. If you go back to an earlier version, it no longer finds the agent tool it stored and uses its own
default, GitHub Copilot CLI with no arguments.

# Pulling Changes

**Git Pull**, in the "..." menu of a repo card (under **Repository**), runs `git pull` in that repo's working directory.
When the pull has finished, the card refreshes itself completely - the same as **Refresh** - so a pin file, branch or
committed agent files that the pull changed, and the upgrade chip, are current at once. If the card was still being read
when you chose **Git Pull**, the pull first waits for that read, and does not run if the working tree turns out to have
uncommitted changes. A pull that fails shows the **Failed** badge, whose tooltip is the reason (see *Reading the
Badges*); one that works shows no badge. It stays in the menu but is disabled (with a tooltip explaining why, shown even
while it is disabled) whenever the repo's working tree has uncommitted changes, the repo is missing, or the repo's Git
status could not be determined (for example, the folder is not a Git repository, or git could not be run). It also
starts disabled, with a "Git status has not been checked yet" tooltip, briefly while a repo card is first realized,
before its initial (deferred) Git status check has completed. The "Uncommitted changes" chip, if shown, specifically
denotes a confirmed dirty working tree - it is not shown when Git Pull is disabled because of a missing repo, an
undetermined status, or a status check that simply hasn't run yet.

## Pulling All Repos of a Group

**Pull all**, in the "..." menu of a group's header (right after **New subgroup...**), brings every repo of the group up
to date in one go - the repos directly in the group and those in the groups inside it. When several groups are selected
(see *Selecting Several Repos*) and you use the menu of one of them, it says "Pull all in 3 selected groups" and pulls
them all, each repo once.

It only ever **fast-forwards the branch that is checked out** in each repo: it never merges, never rebases and never
touches your changes. A repo is **skipped**, and its working tree, index and checked-out branch are left exactly as they
were, when

- it has uncommitted changes (untracked files count),
- its current branch has no upstream branch,
- it is on a detached HEAD, or
- its branch and its upstream have each got commits the other lacks, so pulling would need a merge.

A skipped repo's card shows the **Skipped** badge; hover it for the reason. A repo whose Git fails (for example the
remote cannot be reached) shows the **Failed** badge with Git's message, and the other repos are pulled all the same. A
repo that is already up to date, or has only commits of its own, is counted as up to date.

While it runs, the progress strip shows "Pulling 12 repositories... (5 of 12)" with a **Cancel** button, and each card
spins while its repo waits for its turn (no more than two repos are pulled at once) and while it is pulled. **Cancel**
stops the pulls that have not started; a pull that has started finishes. At the end a message gives the counts - pulled,
up to date, skipped, failed - and lists the first ten repos that were skipped or failed with their reasons.

## Refreshing All Repos of a Group

**Refresh**, in the "..." menu of a group's header (right after **Pull all**), reads every repo of the group again in
one go - the repos directly in the group and those in the groups inside it - exactly as each card's own **Refresh**
would: its pin file, Git branch, working tree and committed agent folders, then whether a newer version of its package
is available. It is offered whenever the group or a group inside it has a repo. When several groups are selected (see
*Selecting Several Repos*) and you use the menu of one of them, it says "Refresh 3 selected groups" and refreshes them
all, each repo once.

Like a card's own **Refresh**, it asks your package sources what they offer *now*, so a version published a minute ago
shows as an upgrade chip - but it reads **each source once for the whole group**, not once per repo: 20 repos that use
the same package cost one listing. A source that needs a sign-in asks for it at most once for the whole refresh, even
when the repos use different packages from it; if you cancel the sign-in (or the server rejects it), every repo that
uses that source shows the same **Sign-in needed** chip without asking again. If, while the refresh runs, you sign in
from **Settings** (Test connection) or save a change to the source there, the repos it has not reached yet read the
source again once Settings is saved or closed. A server that is down is likewise read
once per package, and every repo that uses the package shows the same source problem chip. Such a source problem is
shown on the cards as after a card's own **Refresh**; it does not count as a failure of the refresh.

A repo that is busy with another operation (for example a **Git Pull** or a launch still running) is **skipped**: its
card shows the **Skipped** badge with "Busy with another operation." and nothing of it is read. A repo whose refresh
fails, or whose Git does not answer in time, shows the **Failed** badge with the reason, and the other repos are
refreshed all the same.

While it runs, the progress strip shows "Refreshing 12 repositories... (5 of 12)" with a **Cancel** button, and each
card spins while it waits for its turn (two repos are read at a time) and while it is read. **Cancel** stops the reads
that have not started - those repos are reported as canceled, without an error, and their sources are not read - and
stops a package source that is being read; a Git read of a repo that has started finishes. When every repo was
refreshed, nothing more is shown: the cards are the result. Only when a
repo was skipped, failed or canceled does a message give the counts - refreshed, skipped, failed (and canceled) - and
list the first ten of those repos with their reasons.

## Switching the Branch of a Group

**Switch branch...**, in the "..." menu of a group's header (right after **Refresh**), moves every repo of the group -
the repos directly in the group and those in the groups inside it - onto one branch in one go. It is offered whenever
the group or a group inside it has a repo. When several groups are selected (see *Selecting Several Repos*) and you use
the menu of one of them, it says "Switch branch in 3 selected groups..." and acts on them all, each repo once.

A dialog opens first and **reads every repo's branches now** - nothing is remembered from earlier - with a bar that
shows how many repos have been read ("Reading branches... (5 of 12)"). It lists **one row per branch name**: a local
`main` and a remote `origin/main` are the same branch, because switching to either ends on a local `main`. The branches
that **every** repo has come first, captioned "in all 12"; then the others by how many repos have them, captioned "in 7
of 12" - hover such a row to see which repos do not have it. A row also says how many repos are on that branch already
("2 on it", "all on it"). Type in the filter box to narrow the list; when only one branch that would switch a repo is
left it is selected, so typing a few letters and pressing **Enter** is enough.

- **Fetch first.** The list is what each repo already knows. To see branches pushed recently, check **Fetch first**:
  every repo fetches all its remotes (`git fetch --all --no-prune`, which changes no working tree and no local branch,
  and deletes nothing it already knew, whatever your Git prune settings) and is read again. It is off by default because
  it talks to the remotes and may ask you to sign in. A repo whose fetch fails is named under the list, and the branches
  it already knew are still listed.
- **Repos with uncommitted changes** (untracked files count) are named under the list: the switch skips them, so your
  work never moves to another branch - except that one already on the branch you choose is simply left as it is and
  counted as already on it. A repo that could not be read is named there too, with the reason.
- **What the switch would do.** With a branch selected, the line under the list says, for example, "Switches 7
  repositories, 2 already on it, skips 3." A branch every repo is on already, or that only skipped repos have, cannot be
  chosen.
- **A branch only some repos have.** Choosing it asks first (also when every repo without it has uncommitted changes),
  for example "Switch 7 repositories to 'release/2.0' and skip 5?", followed by which repos do not have the branch,
  which have uncommitted changes and so on. Choose **Switch** to go ahead, or **Cancel** to choose again.

**Enter** or a double-click on a branch, or **Switch**, starts the switch; **Cancel** or **Esc** closes the dialog and
changes nothing. When the switch starts, each repo is checked again, just before it is switched:

- a repo that is **already on the branch** is left as it is;
- a repo with **uncommitted changes**, a repo **without the branch**, and a repo that has the branch on **more than one
  remote** but not as a local branch (which remote to track is your choice: switch that repo from its own card) are
  **skipped** - the card shows the **Skipped** badge; hover it for the reason;
- a repo that is **busy** with another operation is skipped with "Busy with another operation.";
- every other repo is switched with `git switch`: to its local branch or, for a branch it knows only on its one
  remote, to a new local branch that tracks it, as **Switch branch...** on a card does. Nothing is ever forced,
  stashed, merged or created from scratch. If Git refuses, the card shows the **Failed** badge with Git's reason and
  nothing in that repo is changed; there is no message per repo.

After a repo is switched its card refreshes completely, as after a card's own switch: the **branch chip** shows the new
branch and, because each branch has its own `.agentcontrol.json`, the package chips are those of the new branch, and
the next **Launch** uses that pin. Your package sources are read **once for the whole switch**, not once per repo.

While it runs, the progress strip shows "Switching 12 repositories... (5 of 12)" with a **Cancel** button (no more than
two repos are worked on at once). **Cancel** stops the switches that have not started - those repos stay on their
branch and are reported as canceled; a switch that has started finishes. When every repo ended on the branch, nothing
more is shown. Only when a repo was skipped, failed or canceled does a message give the counts - switched, already on,
skipped, failed (and canceled) - and list the first ten of those repos with their reasons.

# Cleaning a Repo

**Clean...**, in the "..." menu of a repo card (under **Repository**, right after **Switch branch...**), removes the
files in the repo that Git does not track: new files you never added **and** the files Git ignores (build output,
caches, `node_modules`, the agent folders AgentControl manages). It is for starting an agent session from what is really
in the repo. When several cards are selected (see *Selecting Several Repos*) the item says "Clean 3 selected repos..."
and cleans them all.

**This cannot be undone.** Nothing is removed before you have seen what would go and agreed:

1. The cards show their spinning busy badge while AgentControl asks Git what a clean would remove (a dry run that
   changes nothing). If there is nothing to remove, a message says so and that is all. A repo that is busy with another
   operation, or whose check fails, is not part of the clean: the question and the message name it with the reason.
2. A question lists how many files and folders would be removed from which repos and the first five paths, which repos
   are left out and why, and says that only the listed repos will be cleaned and that the clean cannot be undone. **No**
   is the default answer.
3. Only if you choose **Clean** is anything removed. The cards spin while it runs and are read again afterwards. A repo
   where the clean fails shows the **Failed** badge with Git's reason; the others are still cleaned.

What a clean leaves alone: files Git tracks, and the changes you made to them (they stay as they are), and repositories
inside the repo. What it removes that may surprise you: the **git-ignored agent folders** (`.github/agents`,
`.github/standards`, `.github/templates` and `.github/skills`) - AgentControl puts the agent package there and keeps it
out of Git. They are restored from the package the repo is pinned to the next time you launch the repo. The question
warns you when the pin file (`.agentcontrol.json`) or `AGENTS.md` is among the files to remove: if Git does not track
them, they cannot be restored.

# Switching Branches

**Switch branch...**, in the "..." menu of a repo card (under **Repository**, right after **Git Pull**), opens a
dialog in which you choose the branch the repo's working directory should be on. It is unavailable while the card is
still being read, while the repo's folder is missing and while another operation runs on the card. To move every repo
of a group onto one branch at once, use **Switch branch...** in the group header's menu instead (see *Switching the
Branch of a Group*).

The dialog says where the repo is now ("Currently on main", or "Detached HEAD at 1a2b3c4" when no branch is checked out)
and lists the branches Git already knows: the **local** branches first, then the **remote** branches (each with its
remote's name, for example "remote origin"). The current branch is marked and cannot be chosen. Type in the filter box
to narrow the list (letter case does not matter); when only one branch you can choose is left it is selected, so typing
a few letters and pressing **Enter** is enough. **Enter** or a double-click on a branch switches to it, **Switch** does
the same for the selected branch, and **Cancel** or **Esc** closes the dialog and changes nothing.

- **Remote branches.** Choosing a remote branch creates a local branch of the same name that tracks it and switches to
  it. A remote branch that already has a local branch of the same name is listed once, as the local branch.
- **Nothing is fetched.** The list is what Git already knows, so the dialog opens at once and never asks you to sign
  in. To see branches that were pushed recently, use **Git Pull** first (it also updates what Git knows of the remote).
- **Your changes.** AgentControl uses `git switch` as it is and never forces anything: uncommitted changes that do not
  touch the files that differ between the two branches go with you to the new branch, and nothing is stashed,
  discarded or merged for you.
- **When Git refuses.** If switching would overwrite your uncommitted work, Git refuses and nothing is changed. The
  card and a message show Git's own reason, for example "Could not switch to 'main': error: Your local changes to the
  following files would be overwritten by checkout: ... Nothing was changed." Commit or stash your changes (or move
  them somewhere else), then switch again.
- **When Git does not finish.** A switch that takes longer than 10 minutes is stopped; because it may have been
  stopped part-way, the message says that the result is unknown, and the card shows what is on disk after reading it
  again.
- **Another operation is running.** If you choose a branch and, before the switch can start, another operation has
  started on the same card, the switch is not started and the card says so; switch again when the card is idle.
While the switch runs, the card shows "Switching to main..." and its actions are unavailable; the switch may take up to
10 minutes. When it has finished, the card says "Switched to branch 'main'." and refreshes completely, the same as after
**Git Pull**: the **branch chip** shows the new branch, and because each branch has its own `.agentcontrol.json`, the
**agent package chip**, the upgrade chip, the committed-files chip and the uncommitted-changes warning are those of the
new branch. The next **Launch** works with the pin of the branch you are on.

# Staying Up to Date

AgentControl tells you when a newer release of AgentControl is published, so you do not miss fixes and new features.

- **When it checks**: about ten seconds after AgentControl starts, in the background, and at most once a day (the time
  of the last check is remembered between sessions). The window never waits for the check.
- **What it asks**: the latest AgentControl release on GitHub (`api.github.com`), anonymously - no sign-in, no cookie,
  nothing about you or your repositories (through your system proxy, if any). Only final releases count: drafts and
  prereleases (versions such as `1.3.0-beta.1`) are never announced. A development build (version 0.0.0) never checks.
- **When it cannot check** (offline, behind a firewall, GitHub limiting the number of requests), nothing is shown; the
  reason is written to the log, and the next check is the next day.

When a newer release is found, a small notice appears under the app bar (in the same area as the progress strip):
"AgentControl 1.3.0 is available". It never blocks the window, and offers:

- **View release** — opens the release's page on GitHub in your browser, where you can read what changed and download
  the installer. AgentControl itself downloads and installs nothing.
- **Remind me in** — **1 day**, **1 week** or **1 month**: hides the notice and pauses every release notice until
  then.
- **Skip this version** — hides the notice and never announces this version again; a later version is announced.
- **Don't check for updates** — hides the notice and turns the check off (turn it back on in Settings).

Your choice is saved at once. Settings shows the skipped version and the end of a reminder, with **Reset** to clear
them, and the **Check for new versions of AgentControl** checkbox (see *Settings*). You can also check at any time from
the About dialog (see *About*), whatever these choices say.

# Settings

Open Settings from the **Settings** button (the gear icon) in the main window's app bar to configure:

![The Settings window in the dark theme: the package sources, the Appearance section, the Tools section (Git
executable, the default Launch profile with the Profiles... button, the shell and Keep the shell open) and the Updates
section](images/settings-dark.png)

- **Package sources** — the list of configured package sources, with one **Add** button (a menu of
  **Zip-package folder**, **NuGet-package folder**, **NuGet-package server** and **Git repository**), **Edit** and
  **Remove** (see *Package Sources*).
  A NuGet source can require signed packages (see *Requiring Signed Packages*);
  a source that does not require them is not checked - no checksum or signature
  verification is performed on its packages by AgentControl, so the security and integrity of such a
  shared folder or server is the responsibility of whoever maintains it.
- **Appearance** (its own section, above **Tools**) — the **Theme**: **System default** (the default; AgentControl
  follows your operating system's light or dark setting, and follows it live if you change it while AgentControl is
  running),
  **Light** or **Dark**. The choice applies as soon as you save Settings - no restart - to every window. A
  settings file from an older version, or with a value AgentControl does not recognize, simply means System
  default.
- **Tools** — the next settings:
- **Git executable** — an override: a specific `git` executable to use instead of resolving
  `git` from the process `PATH` (used for everything AgentControl asks Git: the repo card's state, **Git Pull**,
  **Switch branch...**, **Clone repository** and the Git repository sources; see *Git on Your Computer*).
- **Launch profile** — the default launch profile, used for every repo and group that has not chosen one (see *Launch
  Profiles*). The list holds only your launch profiles, which are the only place where you choose the agent tool and
  its arguments. **Profiles...** next to it opens the launch profile editor.
- **Shell/terminal preference** — the shell AgentControl launches the agent tool in, chosen
  from an editable dropdown of OS-appropriate presets (`pwsh`/`powershell`/`cmd` on Windows,
  `bash`/`zsh`/`sh` on macOS/Linux) or a custom path you type in. Leave this unset (the blank
  "auto-detect" entry) to let AgentControl auto-detect the best available shell (it prefers the
  highest available PowerShell/`pwsh`, falls back to Windows PowerShell 5, then to `cmd`, on
  Windows; the platform default shell is used on macOS/Linux).
- **Keep the shell open after the agent tool exits** — a checkbox next to the shell preference, on by default (as in
  earlier versions). When it is on, the terminal window stays open after the agent tool exits, so error messages stay
  visible and you stay at a prompt in the repo. Clear it to have the window close together with the tool. It applies to
  Windows PowerShell, PowerShell (`pwsh`) and the Command shell (`cmd`), from the next launch; you do not need to
  restart AgentControl. On macOS/Linux behavior is unchanged: AgentControl does not open a terminal window there, so
  the choice has no effect.
- **Updates** (the last section) — **Check for new versions of AgentControl**, a checkbox that is on by default: once a
  day, shortly after start-up, AgentControl asks GitHub whether a newer release is published (see *Staying Up to
  Date*). Below it, the section shows the version you skipped and, while a reminder is still running, the time until
  which you asked to be reminded later, and **Reset**, which clears both so the latest release is announced again - at
  once, after **Save**, if this session has already found it, otherwise at the next background check. Like the other
  settings, these take effect when you click **Save**.

When you click **Save**, the settings are written in the background: the **Save** button is briefly disabled while
they are, and the window closes once they are saved. If they cannot be saved (for example the settings file is locked
or the disk is full), the window stays open and says why, and nothing changes until a save succeeds.

After you save Settings, AgentControl refreshes every card (its pin, branch and committed agent folders) in the
background, two repos at a time, showing a count such as "Refreshing repositories 3 of 12..." in the progress strip
under the app bar, and then checks for upgrades against your sources; the window stays usable meanwhile, and the strip
disappears when the cards have been refreshed.

# About

The About dialog, reachable from the **About** (information) button in the main window's app bar, is a simple
dialog (the main window waits until you close it). A banner across its top shows the application logo, the name
AgentControl and its tagline, "A Desktop Launcher for Distributing Proprietary Agent Packages", in both the light and
the dark theme. Everything below the banner scrolls together in one region: a short description of what AgentControl
is for, the running build's application version (a labeled **Version** row; hover over it for the full build
version, including the build identifier after a `+`), copyright, and license text, so you can identify the running
build without inspecting file properties, and the list of this application's direct third-party dependencies and
their licenses. The window is wide enough for the banner, and the **Close** button stays visible at the bottom
however far you scroll.

![The About window in the dark theme: the banner with the AgentControl logo, name and tagline, then the description,
the Version row with the Check for updates button, copyright, license and the list of dependencies, and the Close
button](images/about.png)

Under the **Version** row, **Check for updates** asks GitHub now whether a newer AgentControl release is published and
shows the answer below the button (the button is disabled and reads "Checking..." until the answer arrives):
"AgentControl is up to date (1.2.3).", "AgentControl 1.3.0 is available." with a
**View release** button that opens the release page in your browser, or "Could not check for updates:" with the reason
(for example when you are offline). It always asks - even when the check is turned off in Settings, you skipped a
version, set a reminder or the daily check already ran - and it changes none of those choices. A development build
(version 0.0.0) does not check and says so.

# Using the Keyboard in Dialogs

Every dialog (Settings, the package source editors, the sign-in dialog, Select Package, confirmations, message boxes,
the group name prompt, Switch branch, Clone repository and About) is modal: the window behind it cannot be used until
you close it. When a dialog opens, the keyboard focus is already in it - on its first field or button (a confirmation
starts on the safe answer, **No**; Switch branch starts in its filter box and Clone repository in the address box) -
and, when you use the keyboard, it is drawn with a focus ring. **Tab** and **Shift+Tab** move between the dialog's
controls and wrap around inside the dialog; they never reach the window behind it. **Escape** cancels a dialog that can
be canceled (a confirmation answers No; a message box, About, Select Package, the group name prompt, Switch branch,
Clone repository, the source editors and the sign-in dialog close without applying anything). Settings has no Escape, so
a stray key press cannot throw away your changes; use **Save**, or the window's close button to leave without saving.
When a dialog closes, the focus is back where it was in the main window.

# Authoring Agent Packages

This section is the reference for teams that build and publish agent packages for
AgentControl to discover and apply — not for developers who only consume packages through
the app's own Select Package/Upgrade UI. A package can be published as a **zip file** in a
zip-package folder, as a **NuGet package** in a NuGet-package folder, or as **tags of a Git repository**; all carry
the same content (see *Managed Folders* and the sections after it), differing only in
where the content sits and how the name and version are found.

## Package File Naming

An agent package published as a zip is a single `.zip` file placed in a zip-package folder
source, named:

```text
{package-name}-{version}.zip
```

For example: `contoso-agents-1.2.0.zip`.

AgentControl discovers package names and versions purely from the zip's file name — it does
not read any manifest inside the zip to determine its name or version. The split between
`{package-name}` and `{version}` is found with a **leftmost-hyphen-scan** algorithm:

1. Take the file name without its `.zip` extension.
2. Scan its hyphens (`-`) left to right.
3. For each hyphen position, test whether the text **after** that hyphen parses as a valid
   package version (see [Version Format](#version-format) below).
4. The **first** (leftmost) hyphen whose suffix parses successfully is the split point:
   everything before it is the package name, everything after it is the version.
5. If no hyphen's suffix parses as a valid version, the file is not a recognized package and
   is silently skipped — a package source directory is expected to hold arbitrary or
   unrelated files alongside package zips.

Because the scan is leftmost-first, a package name that itself contains hyphens still splits
correctly as long as no earlier hyphen's suffix happens to also parse as a version. For
example, `contoso-agents-extra-1.2.0.zip` splits into name `contoso-agents-extra`, version
`1.2.0`, because the earlier candidate suffixes (`agents-extra-1.2.0`, `extra-1.2.0`) do not
parse as valid versions.

**When choosing a package name, avoid naming segments that could themselves be mistaken for
a version** — for example, a package name ending in something like `-1.2.3` (a complete version of its own) could
cause an earlier hyphen to win the split unexpectedly, since the scan stops at the first
hyphen whose suffix parses as a complete version (three numbers, with an optional prerelease), not necessarily the
one the author intended. This is
an accepted "simplicity over precision" limitation: choose package names that don't create
this ambiguity, rather than relying on any escaping mechanism (none exists).

## Version Format

The package version in a **zip file name** must exactly match:

```text
MAJOR.MINOR.PATCH[-PRERELEASE]
```

- `MAJOR`, `MINOR`, and `PATCH` are each required, non-negative integers, separated by dots.
  There must be exactly three dot-separated numeric components — not two, not four.
- An optional prerelease identifier may follow a single `-`. Everything after the **first**
  `-` in the version string is taken as the prerelease identifier verbatim (so a prerelease
  identifier may itself contain further hyphens, e.g. `1.2.0-beta-2` is a valid version with
  prerelease identifier `beta-2`). A trailing `-` with nothing after it is invalid.
- Build-metadata suffixes (a trailing `+...` segment, as permitted by full Semantic
  Versioning 2.0.0) are **not** supported in zip file names — they must never carry one.
- A version with a prerelease identifier always sorts as lower precedence than the same
  `MAJOR.MINOR.PATCH` without one (for example, `1.0.0-beta` is considered older than
  `1.0.0`), matching standard semantic-versioning precedence rules.

Valid examples: `1.0.0`, `2.4.13`, `1.2.0-beta`, `1.2.0-beta.1`, `1.2.0-rc-2`.

Invalid examples for zip file names: `1.0` (only two components), `1.0.0.0` (four components),
`1.0.0-` (empty prerelease), `1.0.0+build.5` (build metadata is unsupported).

NuGet packages carry their version in the package, so they may use NuGet's wider version forms:
three or four numeric components (`1.2.0` or `1.2.0.1`; `1.2.0.0` equals `1.2.0`), an optional
prerelease, and optional build metadata after `+` (`1.2.0+build.5`). Build metadata is kept in
the pin as written but is ignored when versions are compared, so `1.2.0+a` and `1.2.0+b` are the
same version. Prerelease labels compare ignoring letter case.

## Managed Folders

Every extract or upgrade performs a **blind delete-and-replace** of exactly four folders,
relative to the repo root:

- `.github/agents`
- `.github/standards`
- `.github/templates`
- `.github/skills`

Each of these four folders is deleted (recursively, if it exists) and then re-created from
the package zip's matching entries. Any other content in the zip — including any root-level
files — is **not** extracted to disk at all; only zip entries that fall inside one of these
four folders are written out. There is no merge or diff against the previous package's
contents, so any local customizations a developer may have added inside these folders will
be lost on the next upgrade — package authors and package consumers should treat these four
folders as fully owned and replaced by the package, not a place for local edits. When you launch a repo whose files
in these folders differ from the pinned package, AgentControl never replaces them without asking: it asks whether to
**Update from package** or **Keep current files** (see *Launching*), so trying out edited agent files is possible, but
the question comes back on every launch while they differ.

## Release Notes

A package zip may optionally include a root-level `release-notes.md` entry. It is never
extracted to disk as part of the managed folders; instead, AgentControl reads its content
directly from the zip and displays it in a non-modal window after a successful extract or
upgrade. Links in the notes (`[text](https://...)`, `<https://...>` and bare `https://` addresses) are clickable
and open in your default web browser - only for `http` and `https` addresses; any other kind of link is shown as
plain text and never opened. A package with no `release-notes.md` entry is still extracted successfully — the
release-notes display is simply skipped.

## AGENTS.md Template Offer

A package zip may also optionally include a root-level `AGENTS.md` entry, following the same
convention as `release-notes.md`: it is never extracted into any of the four managed folders,
and it is never deleted or overwritten by a sync.

Whenever a package is extracted — Select Package, Upgrade, or an install or update of the agent files at
launch — AgentControl checks whether the repo already has its own root-level
`AGENTS.md` file:

- If the repo **already has** an `AGENTS.md` file, nothing happens: it is never touched,
  overwritten, or even read.
- If the repo **has no** `AGENTS.md` file, and the package being applied **has** an
  `AGENTS.md` template to offer, AgentControl shows a modal Yes/No dialog explaining that the
  package includes a starting `AGENTS.md` template, that the repo doesn't have one yet, and
  that you are responsible for customizing it afterward — it is a starting point, not a
  finished file.
  - Choosing **Yes** writes the package's template verbatim to the repo's root as
    `AGENTS.md`.
  - Choosing **No** records that decision for the repo so you are **not** asked again on a
    later sync; this preference does not reset automatically — for example, deleting the
    repo's `AGENTS.md` later does not revive the prompt.
- If the package has **no** `AGENTS.md` template at all, no prompt is ever shown.

## Worked Example

A package named `contoso-agents` at version `1.2.0` would be published as a single zip file:

```text
contoso-agents-1.2.0.zip
├── release-notes.md
├── AGENTS.md
├── .github/
│   ├── agents/
│   │   └── ...
│   ├── standards/
│   │   └── ...
│   ├── templates/
│   │   └── ...
│   └── skills/
│       └── ...
```

Only the four `.github/agents`, `.github/standards`, `.github/templates`, and
`.github/skills` subtrees are extracted into a repo; `release-notes.md` is shown to the user
but never written to the repo's working directory, and `AGENTS.md` is only ever written to
the repo root if the repo lacks one and the user accepts the offer.

## Publishing a Package

For a zip package, place the finished zip file directly in a folder configured as a
**zip-package folder** source in AgentControl's Settings (a local drive, mapped network drive, or
UNC share).
AgentControl's package source directory scan discovers every `*.zip` file there on demand —
there is no publish command, index file, or registration step beyond copying the zip into
that directory. Publishing a new version alongside older versions of the same package (for
example, keeping both `contoso-agents-1.1.0.zip` and `contoso-agents-1.2.0.zip` in the same
directory) is expected and normal: existing repos remain pinned to whichever version they
last synced until a developer explicitly upgrades.

For a NuGet package, see the next section.

## Authoring a NuGet Package

A **NuGet-package folder** source reads `.nupkg` files from a folder feed. Package authors need to
know three things:

1. **The package ID and version** come from the package's `.nuspec` (or project properties). The
   consumer adds the package ID to the NuGet source's package ID list in Settings; AgentControl
   offers exactly the listed IDs and finds their versions in the folder.
2. **The content lives under `content/`.** Inside the package, use the zip layout rooted at
   `content/` (there is no mapping from other layouts and no fallback):

   ```text
   contoso-agents.1.2.0.nupkg
   └── content/
       ├── release-notes.md
       ├── AGENTS.md
       └── .github/
           ├── agents/
           ├── standards/
           ├── templates/
           └── skills/
   ```

   `content/release-notes.md` and `content/AGENTS.md` are optional and behave as described
   above; only the four `.github` subtrees are extracted into a repo.
3. **A package without a `content` folder is not an agent package** and is refused with an
   error.

A minimal `.nuspec` listing the files explicitly:

```xml
<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>contoso-agents</id>
    <version>1.2.0</version>
    <authors>Contoso</authors>
    <description>Contoso agent files for AgentControl.</description>
  </metadata>
  <files>
    <file src="agents\**" target="content\.github\agents" />
    <file src="standards\**" target="content\.github\standards" />
    <file src="templates\**" target="content\.github\templates" />
    <file src="skills\**" target="content\.github\skills" />
    <file src="release-notes.md" target="content" />
    <file src="AGENTS.md" target="content" />
  </files>
</package>
```

Pack it with `nuget pack` or `dotnet pack`, and copy the resulting `.nupkg` into the folder the
source points to. If the source requires signed packages, sign it first (see
*Requiring Signed Packages*).

When you pack with an **SDK-style project** instead, use an explicit `PackagePath` that names the
`.github` folder, because wildcard globbing may skip dot-folders:

```xml
<ItemGroup>
  <None Include="agents\**" Pack="true" PackagePath="content\.github\agents" />
  <None Include="standards\**" Pack="true" PackagePath="content\.github\standards" />
  <None Include="templates\**" Pack="true" PackagePath="content\.github\templates" />
  <None Include="skills\**" Pack="true" PackagePath="content\.github\skills" />
  <None Include="release-notes.md" Pack="true" PackagePath="content" />
  <None Include="AGENTS.md" Pack="true" PackagePath="content" />
</ItemGroup>
```

Inspect the produced `.nupkg` (it is a zip file) to confirm the `content/.github/...` entries are
present before publishing.

## Authoring a Git Package

A **Git repository** source needs no file to build or copy: the repository itself is the package, and its tags are
the versions. Package authors need to know four things:

1. **The layout** is the same as for a zip package, at the **top of the repository** (or in the **subfolder** the
   consumer configures in the source, for example `packaging/agents`):

   ```text
   your-agent-repo/
   ├── release-notes.md
   ├── AGENTS.md
   └── .github/
       ├── agents/
       ├── standards/
       ├── templates/
       └── skills/
   ```

   Only the four `.github` folders, `release-notes.md` and the optional `AGENTS.md` are used (they behave as
   described in *Managed Folders*, *Release Notes* and *AGENTS.md Template Offer*); everything else in the repository is
   ignored and never read. A tag is a package when it holds at least **one** file of that layout - a file below one of
   the four folders, `release-notes.md` or `AGENTS.md`; a tag with none of them is refused as having no package layout.
   Applying a version replaces the four managed folders with what the tag holds, so a version that holds only
   `AGENTS.md` or `release-notes.md` would leave them empty: always include every folder you want delivered. (A zip
   package has no such minimum either, and a NuGet package only needs its `content` folder.) A symbolic link or a
   submodule anywhere inside the layout makes AgentControl refuse that version, so do not use them there.
2. **A release is a tag.** Tag each release with a **SemVer** tag that matches the tag pattern the consumers
   configured - by default `v{version}`, for example `v1.2.0` or `v1.3.0-beta.1`. The version part must be three
   numbers without leading zeros, with an optional prerelease; tags with build metadata (`+...`), leading zeros or any
   other form are ignored. The literal
   parts of the pattern are case-sensitive, so tell consumers the exact pattern you use (`v{version}`,
   `release/V{version}`, `ver{version}`, ...). Create and publish the tag:

   ```text
   git tag -a v1.2.0 -m "Release 1.2.0"
   git push origin v1.2.0
   ```

   **Annotated tags** (`-a`) are recommended: they record who tagged the release and when. Consumers see the
   version as soon as the tag is on the server; there is no index or registration step.
3. **The package name** is not in the repository: consumers give it when they add the source (it defaults to the
   source's alias), so one repository delivers exactly one package.
4. **Never move a tag, and never delete and re-create one.** Publish a new version instead, even for a small fix.
   AgentControl records a fingerprint of the files a version delivered, so a tag moved to other files after it was
   used is refused on **every** user's computer when the files would be applied (at launch or Upgrade), and each of
   them has to decide deliberately, with **Change package...**, whether to accept the new content (see *Version
   Immutability and Trust*). If a published tag was a mistake, publish the correction as the
   next version and say so in its `release-notes.md`.

## References

N/A
