### SettingsStore

#### Verification Approach

`SettingsStore` is verified with unit tests defined in `SettingsStoreTests.cs` and, for the user's own organizing
choices (a repo's group and card color, the collapsed sections, the group colors and the group order),
`SettingsStoreOrganizingTests.cs`, and for the hierarchy of nested groups (`GroupParents`)
`SettingsStoreGroupHierarchyTests.cs`, and for the user's own repo order (the stored sequence, the one-time arrangement
of a file without it, a damaged marker), `SettingsStoreRepoOrderTests.cs`, and for the launch profiles and their
defaults (the round trip, the repair of damaged values, the first profile and the migration of an agent tool older
settings stored) `SettingsStoreLaunchProfileTests.cs`, and for tolerance of a briefly locked settings file
`SettingsStoreLockTests.cs` (the file replace and the wait are replaced by test doubles, so no test depends on real
timing; one test holds the real file open). Every test uses a real temporary configuration directory on disk, so
load/save round-tripping, the no-file-yet default case, and directory-creation-on-save are exercised against genuine
filesystem state.

#### Test Environment

N/A - standard test environment.

#### Acceptance Criteria

- All unit tests pass with zero failures.
- Package sources (with all fields) round-trip; a legacy single package-folder path migrates to a
  Default zip source, loses to a configured source list, and is never written back.
- The persisted JSON contains no property named like a secret, and a source location that embeds a
  credential is refused with nothing written.
- A repo's group, card color and the collapsed sections round-trip, and a repo without a group or color writes
  nothing for them.
- The repos round-trip in the sequence the user gave them with the repo-order marker; a file without the marker is
  arranged once as favorites first and then by most recent launch, a file with it keeps its sequence, and a marker that
  is not a boolean reads as not arranged yet without failing the load.
- A settings file from before these values existed loads as no group, the automatic color and nothing collapsed;
  damaged or wrongly typed values read as "none" without failing the load, and the values after them are still read.
- Stored group names are repaired on load by the repo group name rules (the rules themselves are verified by the
  `RepoGroupName` unit), and a card color name that is not a known color reads as the automatic color and is not
  saved back.
- The group colors and the group order round-trip; a file without them loads with none; damaged entries, unknown
  colors, built-in section names and entries of groups no repo is in (and that are not in the hierarchy) are dropped
  without failing the load and are not saved back.
- The group hierarchy round-trips; a file without it loads with every group top level; a damaged one (wrong types,
  unknown, self or cyclic parents, built-in section names) is repaired without failing the load and the load does not
  rewrite the file (the repair is what a later save writes, and saving and loading again changes nothing); a group in
  the hierarchy survives with no repo in it.
- The theme round-trips by name, a settings file without a theme loads as the system default, and an unknown or
  invalid theme value reads as the system default without failing the load.
- A save leaves only the settings file, holding the latest content.
- A settings file that is briefly locked while it is replaced is still saved (retried with a growing back-off, at most
  eight attempts and about 0.9 s of waiting), also for the write-back made by a load; a lock that outlasts the retries
  fails the save as before, leaving the old file and no temporary file; a failure that is not a lock is not retried.
- Settings saved and then loaded again return every field unchanged.
- Loading with no settings file present returns default settings rather than throwing, with the GitHub Copilot CLI
  launch profile as the global default.
- A settings file without launch profiles (released or earlier development format) loads with one profile made from
  the agent tool, custom command and that tool's arguments it stored, named after the tool and chosen as the global
  default; references to the implicit default of earlier builds inherit; a file whose profiles are all unusable gets
  one too; a file that has profiles gets none and an unset or unknown global default names the first; once saved, the
  file holds none of the stored agent tool values and a second load makes no second profile.
- Saving creates the configuration directory when it does not yet exist.
- A null settings value passed to save is rejected.
- A save on a thread guarded against blocking calls is refused and recorded, and writes nothing.
- The default configuration directory resolves under the user's application-data folder.

#### Test Scenarios

**SettingsStore_Load_RoundTripsAndReturnsDefaultsWhenAbsent**: Saving settings and then
loading them back returns all fields unchanged, and loading when no settings file exists
returns default settings. This scenario is tested by
`SettingsStore_SaveThenLoad_RoundTripsAllFields` and
`SettingsStore_Load_NoSettingsFile_ReturnsDefaults`, covering
`AgentControl-SettingsStore-Load`. Settings files with an explicit JSON null for the source list,
the recent-repos list, a source's package IDs (or its alias/location, or a null list entry) load
as empty collections and can be saved, and a null source list still migrates a legacy path;
these are tested by `SettingsStore_Load_ExplicitJsonNulls_NormalizedToEmptyCollections` and
`SettingsStore_Load_NullSourcesWithLegacyPath_MigratesToDefaultZipSource`, also covering
`AgentControl-SettingsStore-Load`.

**SettingsStore_Save_CreatesDirectoryAndRejectsNull**: Saving when the configuration
directory does not yet exist creates it, and saving a null settings value throws
`ArgumentNullException`. This scenario is tested by
`SettingsStore_Save_DirectoryDoesNotExist_CreatesDirectory` and
`SettingsStore_Save_NullSettings_ThrowsArgumentNullException`, covering
`AgentControl-SettingsStore-Save`.

**SettingsStore_DefaultDirectory_ResolvesUnderApplicationData**: The default configuration
directory resolves to a path under the user's application-data folder. This scenario is
tested by `SettingsStore_GetDefaultConfigDirectory_ReturnsPathUnderApplicationData`, covering
`AgentControl-SettingsStore-DefaultDirectory`.

**SettingsStore_SourcesRoundTrip_AllSourceFieldsSurvive**: A zip source and a NuGet source with
package IDs and trust options survive a save-then-load round trip, as does a recent repo's pinned
source. This scenario is tested by `SettingsStore_SaveThenLoad_RoundTripsAllFields`, covering
`AgentControl-SettingsStore-SourcesRoundTrip`.

**SettingsStore_LegacySourceMigration_DefaultZipSourceAndNoLegacyWrite**: A settings file with
only the legacy path loads with it as the `Default` zip source and the legacy field cleared; when
both a source list and a legacy path are present the list wins; saving in-memory settings that
only carry the legacy path writes a `Sources` entry, writes no legacy field, and leaves the
caller's instance unchanged. This scenario is tested by
`SettingsStore_Load_LegacyPackageSourcePath_MigratesToDefaultZipSource`,
`SettingsStore_Load_SourcesAndLegacyPath_SourcesWin`, and
`SettingsStore_Save_LegacyPackageSourcePath_WritesSourcesNotLegacyField`, covering
`AgentControl-SettingsStore-LegacySourceMigration`.

**SettingsStore_NoSecretsPersisted_JsonHasNoSecretLikeProperties**: The persisted JSON of settings
holding a fully populated NuGet server source has no property named like a password, token,
secret, credential or key, and settings whose source location embeds a sentinel password (as URL
user information, for a source or for the legacy single path) are refused without writing any file
and without the password appearing in the error. This scenario is tested by
`SettingsStore_Save_FullyPopulatedSources_JsonContainsNoSecretLikeProperties`,
`SettingsStore_Save_SourceLocationWithEmbeddedCredential_ThrowsAndWritesNothing`, and
`SettingsStore_Save_LegacyPackageSourcePathWithEmbeddedCredential_ThrowsAndWritesNothing`, covering
`AgentControl-SettingsStore-NoSecretsPersisted`.

**SettingsStore_AtomicSave_LeavesOnlySettingsFileWithLatestContent**: After two saves the
configuration directory holds exactly the settings file, with the second save's content. This
scenario is tested by `SettingsStore_Save_RepeatedSaves_LeavesOnlySettingsFileWithLatestContent`,
covering `AgentControl-SettingsStore-AtomicSave`.

**SettingsStore_LockedFileTolerance_RetriesTransientLocksOnly**: A replace that fails with a sharing violation, a lock
violation or access denied three times and then works saves the settings with waits of 20, 40 and 80 ms and no error; a
replace that always fails with a sharing violation is attempted exactly `ReplaceMaxAttempts` times with bounded waits
(each at most `ReplaceMaxDelay`, at most 1 s in total), then fails with `InvalidOperationException`, keeps the earlier
file and leaves no temporary file; a full-disk error, a missing directory and a plain I/O error are attempted once,
without waiting; the settings file really held open without delete sharing, and released during the back-off, is saved
(on Windows after exactly two waits); and the seeded repo order written back by a load survives two locked attempts and
reaches the file. This scenario is tested by `SettingsStore_Save_ReplaceBrieflyLocked_RetriesAndSaves`,
`SettingsStore_Save_ReplaceLockedBeyondRetries_ThrowsInvalidOperationAndCleansUp`,
`SettingsStore_Save_NonTransientReplaceFailure_IsNotRetried`,
`SettingsStore_Save_SettingsFileHeldOpenThenReleased_Saves` and
`SettingsStore_Load_SeedWriteBrieflyLocked_RetriesAndPersistsSeededOrder`, covering
`AgentControl-SettingsStore-LockedFileTolerance`.

**SettingsStore_Theme_RoundTripsByName**: Each of system default, light and dark survives a save and a load, and the
file holds it by name. This scenario is tested by `SettingsStore_SaveThenLoad_Theme_RoundTripsByName`, covering
`AgentControl-SettingsStore-Theme`.

**SettingsStore_Theme_NoValueDefaultsToSystem**: A settings file without a `Theme` value loads as the system default
(as does a new `AppSettings`). This scenario is tested by `SettingsStore_Load_NoThemeValue_DefaultsToSystem`,
covering `AgentControl-SettingsStore-ThemeDefaultsToSystem`.

**SettingsStore_Theme_InvalidValueReadsAsSystem**: An unknown name, an empty string, an out-of-range or negative number,
null, a boolean, an object and an array all load as the system default - with the setting that follows the value still
read, proving the reader stays positioned - while a name in another letter case and a defined number are accepted as the
theme they name. This scenario is tested by `SettingsStore_Load_UnknownOrInvalidTheme_FallsBackToSystem`, covering
`AgentControl-SettingsStore-ThemeInvalidReadsAsSystem`.

**SettingsStore_KeepShellOpen_RoundTrips**: Both keep-shell-open choices survive a save and a load, and the file holds
a JSON boolean. This scenario is tested by `SettingsStore_SaveThenLoad_KeepShellOpen_RoundTrips`, covering
`AgentControl-SettingsStore-KeepShellOpen`.

**SettingsStore_KeepShellOpen_NoValueDefaultsToOn**: A settings file without a `KeepShellOpen` value loads as on (as
does a new `AppSettings`). This scenario is tested by `SettingsStore_Load_NoKeepShellOpenValue_DefaultsToOn`, covering
`AgentControl-SettingsStore-KeepShellOpenDefaultsToOn`.

**SettingsStore_KeepShellOpen_InvalidValueReadsAsOn**: A null, a string, a number, an array and an object all load as
on - with the setting that follows the value still read, proving the reader stays positioned. This scenario is tested
by `SettingsStore_Load_InvalidKeepShellOpenValue_ReadsAsOn`, covering
`AgentControl-SettingsStore-KeepShellOpenInvalidReadsAsOn`.

**SettingsStore_RepoOrganization_RoundTrips**: Tested by `SettingsStoreOrganizingTests.cs` (temporary configuration
directories, no UI). A repo's group, a repo's card color and the collapsed section names survive a save and a load.
This scenario is tested by `SettingsStore_SaveThenLoad_GroupColorAndCollapsedGroups_RoundTrip`, covering
`AgentControl-SettingsStore-RepoOrganization`.

**SettingsStore_RepoOrganization_OmitsUnsetValues**: A repo without a group or color writes nothing for them: the
saved file holds one group entry and one color entry for the two repos, one of which has neither. This scenario is
tested by `SettingsStore_SaveThenLoad_GroupColorAndCollapsedGroups_RoundTrip`, covering
`AgentControl-SettingsStore-RepoOrganizationOmitsUnset`.

**SettingsStore_RepoOrganization_FileFromBeforeLoadsAsDefaults**: A settings file from before these values existed
loads with no group, the automatic color and nothing collapsed, and its other values are kept. This scenario is
tested by `SettingsStore_Load_FileWithoutOrganizingValues_UsesDefaults`, covering
`AgentControl-SettingsStore-RepoOrganizationDefaults`.

**SettingsStore_RepoOrganization_InvalidGroupOrColorReadsAsNone**: A group or color that is null, a number, a boolean,
an object or an array reads as none and the value after it is still read. This scenario is tested by
`SettingsStore_Load_InvalidGroupOrColorType_ReadsAsNone`, covering
`AgentControl-SettingsStore-InvalidGroupOrColorReadsAsNone`.

**SettingsStore_RepoOrganization_InvalidCollapsedGroupsRepaired**: A collapsed list that is null, a number, a string,
an object or empty reads as empty, and a list with mixed entries keeps only its clean, distinct string entries; the
value after it is still read. This scenario is tested by
`SettingsStore_Load_InvalidCollapsedGroups_KeepsOnlyCleanStrings`, covering
`AgentControl-SettingsStore-InvalidCollapsedGroupsRepaired`.

**SettingsStore_RepoOrganization_GroupNamesAreRepaired**: A settings file whose repos hold group names with extra
white space, a look-alike in another letter case, a blank, the built-in section names in other letter case and an
overlong name loads with each name cleaned, the look-alike names sharing the first one's spelling, the blank and the
built-in names as no group, and the overlong name cut to 40 characters. The rules themselves are verified by the
`RepoGroupName` unit; this scenario shows that the store applies them. This scenario is tested by
`SettingsStore_Load_GroupNames_AreRepairedAndUnified`, covering `AgentControl-SettingsStore-GroupNamesRepaired`.

**SettingsStore_RepoOrganization_UnknownCardColorReadsAsAutomatic**: A file with the color names `Chartreuse` (unknown),
`tEAL` (known, in another letter case, with surrounding white space) and white space only loads as no color, `Teal`
and no color; after the loaded settings are saved the file does not contain `Chartreuse` and holds exactly one color
entry. This scenario is tested by `SettingsStore_Load_UnknownCardColorName_ReadsAsAutomaticAndIsNotSavedBack`,
covering `AgentControl-SettingsStore-UnknownCardColorIsAutomatic`.

**SettingsStore_GroupColorsAndOrder_RoundTrip**: Tested by `SettingsStoreOrganizingTests.cs` (temporary configuration
directories, no UI). A color for each of two groups and the order of the two groups survive a save and a load; a color
is found under its group in another letter case, both through the dictionary and through `FindGroupColor`. This
scenario is tested by `SettingsStore_SaveThenLoad_GroupColorsAndOrder_RoundTrip`, covering
`AgentControl-SettingsStore-GroupColorsAndOrder`.

**SettingsStore_GroupColorsAndOrder_FileFromBeforeLoadsAsNone**: A settings file from before group colors and group
order existed loads with no group colors, no stored group order and no color for its group. This scenario is tested by
`SettingsStore_Load_FileWithoutGroupColorsOrOrder_ReadsAsNone`, covering
`AgentControl-SettingsStore-GroupColorsAndOrderDefaults`.

**SettingsStore_GroupColorsAndOrder_DamagedValuesKeepOnlyUsableEntries**: Group colors and a group order that are null,
a number, a string, an array where an object belongs, an object where an array belongs, members that are numbers,
arrays, objects or null, and case duplicates load without failing: only the usable entries are kept (the first of the
case duplicates winning, the color spelled canonically and the names spelled as the groups are), and the setting after
them is still read, proving the readers stay positioned. A known color in odd letter case and spacing under a padded
group name is kept as `Teal` under the group's spelling, while an unknown color (`Chartreuse`) is dropped and is not
in the file after the loaded settings are saved. This scenario is tested by
`SettingsStore_Load_DamagedGroupColorsAndOrder_KeepsOnlyUsableEntries` and
`SettingsStore_Load_UnknownGroupColor_IsDroppedAndNotSavedBack`, covering
`AgentControl-SettingsStore-InvalidGroupColorsAndOrderRepaired`.

**SettingsStore_GroupColorsAndOrder_StaleEntriesAreDropped**: The color and the position of a group no repo is in and
that is not part of the group hierarchy, and of a built-in section's name, are dropped on load, while those of a group
whose only repo is a favorite are kept (a favorite still counts as a member of its group). This scenario is tested by
`SettingsStore_Load_ColorAndOrderOfGroupWithoutRepos_AreDropped`, covering
`AgentControl-SettingsStore-StaleGroupSettingsDropped`.

**SettingsStore_GroupParents_RoundTripAndDefaults**: Tested by `SettingsStoreGroupHierarchyTests.cs` (temporary
configuration directories, no UI). A hierarchy that puts one group inside a registered group with no repo survives a
save and a load and is found by group name in another letter case; a file written before groups nested loads with an
empty hierarchy, every group top level in its stored order, and saving it writes an empty hierarchy. This scenario is
tested by `SettingsStore_SaveThenLoad_GroupParents_RoundTrip` and
`SettingsStore_Load_FileWithoutGroupParents_ReadsEveryGroupAsTopLevel`, covering
`AgentControl-SettingsStore-GroupParents` and `AgentControl-SettingsStore-GroupParentsDefaults`.

**SettingsStore_GroupParents_DamagedValuesAreRepaired**: Parents that name an unknown group, a group that is its own
parent or form a cycle load without failing, the cycle cut at the group that sorts first, and the load itself does not
rewrite the file (`SettingsStore_Load_DamagedHierarchy_DoesNotRewriteTheFile`: the file is byte-for-byte and in its
write time as it was; only the one-time seeding of the repo order of a file that does not mark it yet writes at
load); a save of the repaired settings is what writes the repair; entries of the built-in section names or blank names
are dropped and a built-in section as a parent means top level; a hierarchy that is null, a number, a string or an
array reads as empty, and one with members that are numbers, arrays or objects keeps only the usable entries, the
setting after it still being read; a hierarchy in another letter case is spelled like the groups. Six damaged shapes -
a cycle of two, a cycle with a tail, a cycle whose names differ in letter case, duplicate keys in other letter case with
different parents, a parent naming a group no repo is in and one that a repo spells in another letter case - are each
repaired so that no group is lost and a second save, load and save writes the same text
(`SettingsStore_Load_DamagedHierarchyShapes_AreRepairedAndAFurtherLoadSaveIsAFixedPoint`). This scenario is tested by
`SettingsStore_Load_UnknownSelfAndCyclicParents_AreRepairedOnLoad`,
`SettingsStore_Load_DamagedHierarchy_DoesNotRewriteTheFile`,
`SettingsStore_Load_DamagedHierarchyShapes_AreRepairedAndAFurtherLoadSaveIsAFixedPoint`,
`SettingsStore_Load_ReservedAndBlankNamesInGroupParents_AreDropped`,
`SettingsStore_Load_DamagedGroupParents_KeepsOnlyUsableEntries` and
`SettingsStore_Load_GroupParentsInOtherLetterCase_AreSpelledLikeTheGroups`, covering
`AgentControl-SettingsStore-InvalidGroupParentsRepaired`.

**SettingsStore_GroupParents_RegisteredGroupSurvivesWithoutRepos**: A group that is a key of the hierarchy with no repo
in it still exists after a load, with its color and its place in the order and with its parent registered too, while a
group that is neither in the hierarchy nor has a repo loses its color and place. This scenario is tested by
`SettingsStore_Load_RegisteredGroupWithoutRepos_SurvivesButUnregisteredIsDropped`, covering
`AgentControl-SettingsStore-RegisteredGroupKept`.

**SettingsStore_RepoOrder_RoundTripsInTheStoredSequence**: Tested by `SettingsStoreRepoOrderTests.cs` (temporary
configuration directories, no UI). Three repos whose sequence differs from favorites-first and from the launch order
are saved with the repo-order marker and loaded in that sequence, with the marker set and written to the file. This
scenario is tested by `SettingsStore_SaveThenLoad_RepoOrder_RoundTripsInTheStoredSequence`, covering
`AgentControl-SettingsStore-RepoOrder`.

**SettingsStore_RepoOrder_FileWithoutMarkerIsSeededOnce**: A file without the marker, listing repos in the order they
were added, loads arranged as the favorite first, then the repos by most recent launch with the never-launched ones last
(keeping their sequence), and marked as holding the user's order; a file with the marker keeps its sequence exactly,
whatever the favorites and launch times say. The arrangement and the marker are written back to the file on that first
load: a second load, after a launch time has changed on disk, keeps the seeded order, and when the write-back fails (a
source address that embeds a credential makes the save refuse) the load still succeeds with the seeded order, leaves the
file and the folder unchanged and so tries again next time. This scenario is tested by
`SettingsStore_Load_FileWithoutOrderMarker_SeedsFavoritesFirstThenMostRecentlyLaunched`,
`SettingsStore_Load_FileWithoutOrderMarker_PersistsSeededOrderSoLaterLoadsDoNotReorder`,
`SettingsStore_Load_FileWithoutOrderMarker_SeedWriteFails_LoadStillSucceedsAndFileIsUnchanged` and
`SettingsStore_Load_FileWithOrderMarker_KeepsTheStoredSequence`, covering
`AgentControl-SettingsStore-RepoOrderLegacySeed`. A first run (no file) returns an empty, unmarked list, which the view
model arranges (`SettingsStore_Load_NoFile_ReturnsEmptyUnseededSettings`).

**SettingsStore_RepoOrder_InvalidMarkerReadsAsNotSeeded**: A marker that is null, a string, a number, an object, an
array or `false` loads as not arranged yet, so the file is arranged once like a file without the marker, and the setting
that follows the marker is still read, proving the reader stays positioned. This scenario is tested by
`SettingsStore_Load_InvalidOrderMarker_ReadsAsNotSeededAndSeeds`, covering
`AgentControl-SettingsStore-RepoOrderMarkerRepaired`.

**SettingsStore_GitSource_RoundTripsByNameWithoutSecretLikeProperties**: A Git source with an ssh-style address, a tag
pattern, a sub-folder and one package ID is saved and loaded unchanged and written with its type by name, with no
secret-like property name in the file. This scenario is tested by
`SettingsStore_SaveThenLoad_GitSource_RoundTripsByNameWithoutSecretLikeProperties`, covering
`AgentControl-SettingsStore-GitSourceRoundTrip`.

**SettingsStore_GitSource_AddressWithCredentialIsRefusedWithoutChangingTheFile**: After a Git source was saved,
changing its address to one with a user and password stops the next save with a message that does not repeat the
secret and leaves the saved file as it was. This scenario is tested by
`SettingsStore_Save_GitSourceAddressWithCredential_IsRefusedWithoutChangingTheFile`, covering
`AgentControl-SettingsStore-GitSourceRefusesCredential`.

**SettingsStore_Save_OnGuardedThread_IsRefusedAndWritesNothing**: Inside a guard scope of `BlockingCallGuard` (as the
headless UI thread is guarded), a save throws `BlockingCallOnGuardedThreadException`, the record of refused calls holds
`settings save` once, and no settings file was written, covering `AgentControl-SettingsStore-RefusesGuardedThread`.

**SettingsStore_UpdateCheckChoices_RoundTrip**: Checking off, a check time with an offset, skipped version 1.3.0 and a
reminder are saved and loaded unchanged (`SettingsStore_SaveThenLoad_UpdateCheckChoices_RoundTrip`), covering
`AgentControl-SettingsStore-UpdateCheckChoices`.

**SettingsStore_UpdateCheckChoices_Defaults**: A file without release-check values loads with checking on and no time,
skipped version or reminder, and saving it writes `"CheckForUpdates": true` but none of the three unset values
(`SettingsStore_Load_NoUpdateCheckValues_ChecksOnAndNoChoices`), covering
`AgentControl-SettingsStore-UpdateCheckDefaults`.

**SettingsStore_UpdateCheckChoices_DamagedValuesRepaired**: Files whose switch is null, a string, an array or a number,
whose two times are a non-date string, a number, an object or an array, and whose skipped version is a number, text
that is not a version, a prerelease or an object load with checking on, no times and nothing skipped, and the value
after them is still read (`SettingsStore_Load_DamagedUpdateCheckValues_AreRepaired`); a skipped version written with
white space and build metadata loads as `1.3.0`
(`SettingsStore_Load_SkippedVersionWithMetadata_KeepsCanonicalVersion`). These cover
`AgentControl-SettingsStore-UpdateCheckInvalidRepaired`.

**SettingsStore_Load_ReleasedFormatFile_MigratesToOneProfileNamedAfterTool**: A theory over files a released version
wrote - Claude Code; GitHub Copilot CLI with a `null` custom command; a custom tool with a padded, quoted command; a
custom tool with a blank command; an unknown tool number with a custom command that is a number; an object as tool; a
tool given by name - each loads with one profile named after the tool (GitHub Copilot CLI for the unusable ones), the
custom command trimmed, chosen as the global default, the repo and its group inheriting, the value after them still
read and the legacy values cleared.

**SettingsStore_Load_EarlierBuildFormatWithArguments_MigratesArgumentsOfItsTool**: A file an earlier development build
wrote, with per-tool arguments (an unknown key, the tool's own over two lines in other letter case, another tool's), an
empty profile list and `default` as the global, a group and a repo reference: one GitHub Copilot CLI profile with its
own arguments on one line, chosen as the global default; the group and the repo inherit.

**SettingsStore_SaveAfterMigration_WritesNoLegacyAgentToolValues**: A migrated custom-command file, saved and loaded
again, has no top-level `AgentTool`, `CustomAgentCommand` or `AgentToolArguments`, keeps the same profile (same id,
command and arguments) and its default, and makes no second profile.

**SettingsStore_Load_LegacyFileNotSaved_MigratesEquivalentlyEachTimeAndKeepsIdOnceSaved**: A released-format
custom-command file already marked as holding the user's repo order is loaded twice without a save: the file text is
unchanged and both loads make an equivalent profile (`Custom command`, the custom tool, the command and the arguments)
chosen as their default (the ids may differ); after the second load is saved, two more loads keep that id as
the profile's and the default's. These four cover `AgentControl-SettingsStore-LaunchProfileMigration`.

**SettingsStore_Load_NoFile_HasOneCopilotProfileAsDefault**,
**SettingsStore_Load_NoUsableProfiles_RepairMakesOne** and
**SettingsStore_Load_EarlierBuildFormatWithProfiles_GlobalDefaultIsFirstProfile**: A first run gets the GitHub Copilot
CLI profile as the global default without writing a file; a file whose three profiles are all unusable gets one made
from its stored tool (Cursor) as the global default; a theory over files that already hold two profiles and an unset,
`default` or removed global default keeps the two profiles (no profile made from the stored tool, which is ignored),
points the global default at the first and lets the group and repo references to `default` inherit. Cover
`AgentControl-SettingsStore-AlwaysAProfile`.

**SettingsStore_SaveThenLoad_LaunchProfilesAndDefaults_RoundTrip**: Two profiles (one with a quoted custom command), the
Settings default, a group default and a repo default survive a save and a load; the tool is written as a number and a
repo that inherits writes no `LaunchProfileId`. Covers `AgentControl-SettingsStore-LaunchProfiles`.
**SettingsStore_Load_DamagedLaunchProfiles_LoadsAndRepairs**: A file with non-object entries, a tool given by name, a
member of the wrong type, an unknown tool number, an object as id, a Settings default and group and repo defaults naming
the dropped profile, a group that does not exist and a number as a repo's default loads without failing: the two usable
profiles are kept (the one without an id gets one), every repo and group reference to the dropped profile or to the
missing group is forgotten, and the global default names the first profile.
**SettingsStore_Load_LaunchProfilesNotAList_ReadsAsEmptyAndMakesDefaultProfile**: A theory over a `LaunchProfiles` value
that is not a list - a number, text, a Boolean, `null` and an object with nested members - reads as no profiles without
disturbing the members after it, so the load makes the one default GitHub Copilot CLI profile, which the global default
names. Cover `AgentControl-SettingsStore-LaunchProfilesRepaired`.
