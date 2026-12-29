### PackageSourceReadRound

![AgentPackageManagement Structure](AgentPackageManagementView.svg)

#### Purpose

`PackageSourceReadRound` is what the reads of one operation over many repos - a group's Refresh or a group's Switch
branch - share so that each package source is read once for the whole operation rather than once per repo. Its single
responsibility is to coordinate those reads: they take turns, one at a time, and a sign-in that was canceled or rejected
on a source is given to the reads of every other package of that source. It knows nothing of repo cards or windows - a
read is any delegate and the configured sources are asked through a delegate - so it belongs beside the
`PackageVersionCache` whose failure memo it drives, and the presentation layer depends on it rather than the other way
round. Its behavior is specified by `AgentControl-PackageSourceReadRound-OneReadAtATime` and
`AgentControl-PackageSourceReadRound-SignInPerSource`, which serve
`AgentControl-AgentPackageManagement-SharedSourceReads`.

#### Data Model

- **Failures** (`SourceFailureMemo`, read-only, from the constructor): the operation's failure memo, which its owner
  registers so that a Settings save can clear it; the reads pass it to `PackageVersionCache`.
- **_sourceTurn** (`SemaphoreSlim(1, 1)`): the turn gate.
- **_signInFailures** (`Dictionary<string, (Exception Failure, long Generation)>`, case-insensitive by source alias):
  the first sign-in failure met on each source, with the memo `Generation` it was found in. Only touched inside a turn,
  so one read at a time, and it needs no lock.

Invariant: at most one read runs inside a turn at any moment.

#### Key Methods

**RunInSourceTurnAsync** (`packageId`, `getSourceAliases`, `read`, `CancellationToken`): Waits for the turn gate (an
`OperationCanceledException` when canceled while waiting; `read` then does not run). With no package (`null` or blank)
it only runs `read`. Otherwise it records each kept sign-in failure in `Failures` for `packageId` on its source -
`Record` with the kept generation, so a failure from before a `Clear` is dropped - runs `read`, then, for each alias of
`getSourceAliases()` (the configured sources, asked after the read), keeps the failure the memo holds for `packageId`
on that source when it is a `PackageSourceAccessException` of kind `AuthenticationFailed` or `SignInCanceled` and none
is kept for the source in the current generation. The gate is released in `finally`, so a read that throws still lets
the next one go, and its exception propagates.

Keeping the sign-in failures per source is what makes "asked once" hold across packages: the memo is keyed by source
and package, so on its own a canceled sign-in would be asked for again by the first read of every other package of that
source. One turn at a time is what makes the reads "once": two concurrent cache misses for one package would both read,
and two concurrent reads of a protected server would each ask for a sign-in; the cost is that first listings of
different packages run one after another, while cache hits are instant. The turn gate (a `SemaphoreSlim`) is not
reentrant: a read must never call `RunInSourceTurnAsync` on the same round, or it waits for its own turn forever.

**Dispose**: Releases the turn gate; the owner disposes the round after every read has finished.

#### Error Handling

`ArgumentNullException` for a null memo, alias delegate or read. A cancellation while waiting for the turn is an
`OperationCanceledException` and the read does not run. An exception thrown by the read propagates after the turn was
released; nothing is remembered from a read that threw before it returned.

#### Dependencies

- **SourceFailureMemo** (in `PackageVersionCache.cs`, the `PackageVersionCache` unit) - `Record`, `TryGetFailure` and
  `Generation`.
- **PackageSourceAccessException** / **PackageSourceFailureKind** (`AgentPackageManagement` supporting types) - which
  failures are sign-in failures.

#### Callers

- **GroupOperationRunner** (`LauncherUI`) - creates one round per group Refresh and group Switch branch over the memo
  its owner registered, hands it to every card and disposes it when they have finished.
- **RepoCardViewModel** (`LauncherUI`) - runs its upgrade check through `RunInSourceTurnAsync` with its pinned package,
  the aliases of its configured sources and `Failures` as the check's memo.
