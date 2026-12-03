## Material.Icons.Avalonia Verification

This document provides the verification evidence for the `Material.Icons.Avalonia` OTS software item.

### Required Functionality

Material.Icons.Avalonia draws, as an Avalonia control, the Material Design icon of the kind it is
given.

### Verification Approach

Material.Icons.Avalonia has no self-validation. It is verified by the headless window tests of the
application, which show the real main window and find the drawn `MaterialIcon` controls in its
visual tree.

### Test Scenarios

#### MainWindow_GitSourceCard_ChipShowsGitIconAliasAndTag

**Scenario**: The main window shows the card of a repo whose package a Git source supplies.

**Expected**: The card's package chip holds one `MaterialIcon` named `PackageSourceIcon` whose kind is
the Git icon.

**Requirement coverage**: `AgentControl-OTS-MaterialIcons-DrawIcon`.

#### MainWindow_UpToDateCue_ShownOnlyForPinnedAndUpToDateCard

**Scenario**: The main window shows an up-to-date card, an older card and an unpinned card.

**Expected**: Each card holds an up-to-date cue `MaterialIcon`, and only the up-to-date card's cue is
visible.

**Requirement coverage**: `AgentControl-OTS-MaterialIcons-DrawIcon`.
