### PackageVersionCache

![AgentPackageManagement Structure](AgentPackageManagementView.svg)

#### Purpose

`PackageVersionCache` is a cache of what each configured package source offers, keyed by
`(source alias, package ID)`, whose entries expire five minutes after they were fetched. Per
architecture.md's repo-fact caching strategy, the set of available package versions at a source is
not repo-scoped (every repo pinned to the same package at the same source shares the same answer)
and may involve slow network I/O, so it is fetched once and shared rather than fetched per repo
card. The application is left open all day while packages are published, so a listing that never
expired would hide every release made after it was read. An entry is therefore served for at most
five minutes (`PackageVersionCache.EntryLifetime`), so no automatic check (upgrade badges, finding
the source that offers the pinned package before a launch) uses a listing older than that; a user
action that must show what a source offers now (opening Select Package, Refresh, Upgrade) calls
`Invalidate(sourceAlias)` for the sources it reads first, and the periodic background re-check of
`MainWindowViewModel` clears the cache at the start of each round. It is constructed once by
`MainWindowViewModel` and shared across every `RepoCardViewModel` and every
`SelectPackageWindowViewModel`. Keying by alias (never by location, and never by package ID alone)
guarantees a result fetched from one source is never returned for another.

#### Data Model

**\_sources**: `Dictionary<string, SourceEntry>` (case-insensitive alias) — one private
`SourceEntry` per source holding that source's cached package IDs (`null` = not yet queried) with
the time they were fetched, and a `Dictionary<string, VersionListing>` of descending version lists by
package ID, each with the time it was fetched. A present key with an empty list means "queried, none
found", which is distinct from "not yet queried"; a failed query is never cached (a background check
round, or a single repo card's check, may remember a failure for the length of that round or check only; see
`SourceFailureMemo` below).

**SourceFailureMemo** (class, same file): `Dictionary<(string Alias, string PackageId), Exception>` (alias
case-insensitive, package ID exact, like the cache keys) behind its own lock — the failures of source reads within one
background check round. A caller (`MainWindowViewModel`'s periodic round and launch-time check) creates one per round
and drops it when the round ends; the cache never holds one, so nothing recorded in it can outlive the round. A single
repo card's check that is given no round's memo (one the user started - Refresh or the "Sign-in needed" chip) creates
one of its own for the length of that check, so within it a source that failed - a sign-in the user canceled included -
is read, and the user asked, at most once. Only reads outside any such check (Upgrade, Select Package, restoring the
pinned files at launch) pass none, and every cache miss of theirs reads the source. `Clear()` forgets every recorded
failure (under the same lock), so the round's next read of each source reaches it again; `MainWindowViewModel` calls it
on the memos of the checks that are running when the Settings window closes without saving, because a sign-in made there
(or a connection that came back) may have fixed the failures recorded before. Emptying the entries alone would leave a
race: a read already in flight when the memo is cleared - one that used the state from before the sign-in - would record
its failure when it finishes, and the cards that follow in the round would be given the old "Sign-in needed" again. So
the memo also keeps a generation counter: `GetVersionsDescendingAsync` takes the memo's `Generation` when its read
starts and passes it to `Record`, `Clear()` increments the generation, and `Record` keeps a failure only while the
generation it was given is still the current one. The comparison and the increment are made under the memo's lock, so a
read either finished before the clear (its failure is dropped by it) or started after it (its failure is recorded); a
failure read with the state from before the clear never outlives it.

**\_timeProvider**: `TimeProvider` — the clock that dates fetches and judges expiry; the system
clock unless a test supplies another through the constructor, so tests move time without waiting.

**EntryLifetime**: `TimeSpan` (five minutes) — an entry fetched at time *t* is served while
`now - t` is less than this; at exactly this age it counts as expired.
(`AgentControl-PackageVersionCache-EntriesExpire`)

**\_lock**: `object` — guards the dictionaries and entries so the cache is safe for concurrent
use.

**UpgradeCheck** (record, same file): `IsNewerAvailable: bool`, `Latest: DiscoveredPackage?` —
the answer to the upgrade question.

#### Key Methods

**GetPackageIdsAsync**: Gets the package names a source offers, consulting/populating the
cache (`AgentControl-PackageVersionCache-CachePackageNames`).

- *Parameters*: `PackageSourceRegistry registry`, `string sourceAlias`, `CancellationToken`.
- *Returns*: `Task<IReadOnlyList<string>>`.
- *Postconditions*: The alias is resolved through the registry first, so an alias that is not
  configured fails with `UnknownSourceException` instead of returning cached data
  (`AgentControl-PackageVersionCache-KeyedBySource`). A cached list younger than
  `EntryLifetime` is returned without reading the source; an older one is treated as not yet
  queried, so the source is read and the entry replaced, dated at the moment the read started.

**GetVersionsDescendingAsync**: Gets a package's versions at a source, highest first,
consulting/populating the cache (`AgentControl-PackageVersionCache-CacheVersions`).

- *Parameters*: `PackageSourceRegistry registry`, `string sourceAlias`, `string packageId`,
  `CancellationToken`, and an optional `SourceFailureMemo? failureMemo`.
- *Returns*: `Task<IReadOnlyList<DiscoveredPackage>>`.
- *Postconditions*: Expiry works as for `GetPackageIdsAsync`, per package. With a memo, a cache miss first checks
  whether this round or check already recorded a failure for `(sourceAlias, packageId)` and, if so, rethrows it
  (original stack preserved) without reading the source; a read that fails with an I/O, permission or
  `InvalidOperationException` error is recorded in the memo (and rethrown). Cancellation is never recorded. Without a
  memo nothing is remembered: every miss reads the source.

**IsNewerVersionAvailableAsync**: Determines whether a newer version exists than a pinned one,
using the cached descending list; the highest entry is the latest
(`AgentControl-PackageVersionCache-CacheNewerVersion`).

- *Parameters*: as `GetVersionsDescendingAsync`, plus `string pinnedVersion`.
- *Returns*: `Task<UpgradeCheck>`.
- *Postconditions*: No packages found gives `IsNewerAvailable = false`; an unparsable pinned
  version gives `true` (treated as needing attention); otherwise the latest is compared with
  the pin via `PackageVersion.CompareTo`, so a pin with a fourth segment or build metadata is
  compared by version rather than treated as unparsable.

**Invalidate()**: Clears every cached entry for every source.

**Invalidate(sourceAlias)**: Clears one source's entry, leaving the others cached
(`AgentControl-PackageVersionCache-Invalidate`, `AgentControl-PackageVersionCache-InvalidateBySource`).

- *Postconditions*: A query already in flight for that source captured the old entry; it writes
  its result into that detached entry, so a stale answer never repopulates the cache.

**GetVersionsAcrossSourcesAsync**: Lists what every configured source offers of a package
(`AgentControl-PackageVersionCache-ListAcrossSources`).

- *Parameters*: `PackageSourceRegistry registry`, `string packageId`, `string? excludeAlias`, `CancellationToken`,
  and an
  optional `Action<Exception>? onSourceFailure` and an optional `SourceFailureMemo? failureMemo` (passed to every
  `GetVersionsDescendingAsync` call, so a source that failed earlier in the round or check is skipped - and reported to
  `onSourceFailure` - without being read again).
- *Returns*: `Task<IReadOnlyList<DiscoveredPackage>>` - the offers source by source in the order of
  `registry.GetDefinitions()` (the order the user configured), each source's versions highest first.
- *Algorithm*: For each definition other than `excludeAlias` (which is never contacted), calls
  `GetVersionsDescendingAsync`, so every source is read through - and cached for at most five minutes in - its own
  entry. The repo card passes no `excludeAlias`: a pin names no source, so every configured source is asked.
- *Postconditions*: A source that fails with an I/O, permission or `InvalidOperationException` error (which includes
  `PackageSourceAccessException`) is skipped, remembering the first failure and passing each one to
  `onSourceFailure`, so the others' offers still arrive and a caller can tell "nobody offers it" from "a source that
  might have could not be read"
  (`AgentControl-PackageVersionCache-ListAcrossSourcesTolerateFailure`); when at least one source was consulted and
  every one failed, a failure is rethrown with its original stack (an empty answer would say that nobody
  offers the package): the first refusal of access (a `PackageSourceAccessException` of kind `AccessDenied`, HTTP 403)
  when there was one - it is the failure a person can act on and carries the server's reason, so an earlier
  unreachable or sign-in failure does not mask it - otherwise the first failure. Cancellation always propagates.

**IsNewerVersionAvailableAcrossSourcesAsync**: The upgrade question across all configured sources, which is how a
repo's upgrade is resolved because its pin names no source (`AgentControl-PackageVersionCache-NewestAcrossSources`).

- *Parameters*: `PackageSourceRegistry registry`, `string packageId`, `string pinnedVersion`, `CancellationToken`, and
  an optional `SourceFailureMemo? failureMemo` (forwarded to `GetVersionsAcrossSourcesAsync`).
- *Returns*: `Task<UpgradeCheck>` built by the same private `BuildUpgradeCheck` as the single-source method: the latest
  is the first offer that no later offer exceeds - a later offer replaces the choice only when strictly newer, so a
  tie keeps the earlier source, i.e. Settings order.

#### Error Handling

Every method that queries a source on a cache miss propagates the provider's exceptions
unchanged (`DirectoryNotFoundException` for a missing folder, `InvalidOperationException` for
other source failures, `OperationCanceledException`), and `UnknownSourceException` for an
unconfigured alias; argument checks throw `ArgumentNullException`/`ArgumentException`. A cache
hit returns the previously observed result instead, even if the source has since become
unreachable, until the entry is five minutes old - a deliberate trade-off to avoid re-querying a
potentially slow or offline location on every UI refresh. Two simultaneous misses for the same key
may both query; the one that started later wins whichever completes last (each entry records when its fetch
started, which is also what its expiry counts from, and a completing fetch keeps an existing entry that started
later than itself), so a slow read that ignores cancellation never replaces newer data with older. The
across-sources methods catch a single source's failure (see their descriptions) instead of propagating it, unless
every consulted source failed.

#### Dependencies

- **PackageSourceRegistry** — resolves an alias to its provider on a cache miss.
- **IPackageSourceProvider** (via the registry) — the source being cached.
- **PackageVersion** — used to order versions and compare against a pin.
- **TimeProvider** (.NET) — the clock for expiry.

#### Callers

- **MainWindowViewModel** — constructs the single shared instance (with its own `TimeProvider`),
  calls `Invalidate(sourceAlias)` for each source that is edited or removed when settings are
  applied, `Invalidate()` at the start of each periodic upgrade re-check round, and creates the
  per-round `SourceFailureMemo` of a periodic round and of the launch-time check, calling `Clear()` on those still
  running when the Settings window closes without saving (`RecheckAfterSettingsClosed`).
- **RepoCardViewModel** — calls `GetVersionsAcrossSourcesAsync` (which configured sources offer the pinned package and
  version) and `IsNewerVersionAvailableAcrossSourcesAsync` (the upgrade check and Upgrade) over all configured
  sources, and `Invalidate(sourceAlias)` for every configured source when the card is refreshed (or upgraded), so that
  newly published versions show up at once. A check the user started passes both listings the check's own
  `SourceFailureMemo`, so a source is read at most once within it.
- **SelectPackageWindowViewModel** — calls `Invalidate(sourceAlias)` for every source when the dialog loads (and for a
  source being retried), then `GetPackageIdsAsync`/`GetVersionsDescendingAsync` to populate its picker lists, which
  the open dialog then reuses.
