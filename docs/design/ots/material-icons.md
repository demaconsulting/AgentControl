## Material.Icons.Avalonia

This document describes the integration and usage design for the `Material.Icons.Avalonia` OTS
software item.

### Purpose

Material.Icons.Avalonia draws the Material Design icons of AgentControl's windows
(`AgentControl-OTS-MaterialIcons-DrawIcon`): the package source icons of the repo-card chips and the
Settings window, the card status badges, the up-to-date cue, and the toolbar and menu icons. It ships
as part of the application, so it is a part of the system in `docs/sysml2/model/ots.sysml`.

### Features Used

- The `MaterialIcon` Avalonia control, which draws the icon of its `Kind`
- The `MaterialIconKind` enumeration, which view models expose to choose an icon
- The `MaterialIconStyles` registered in `App.axaml`

### Integration Pattern

Material.Icons.Avalonia is consumed as a NuGet package reference of the main project. `App.axaml`
registers its styles; the XAML views place `MaterialIcon` controls and bind their `Kind` to view-model
properties such as `RepoCardViewModel.PinnedSourceIcon`, so the view models choose icons without
drawing them. Users of the library: the `LauncherUI` subsystem's views and the `RepoCardViewModel` unit.
