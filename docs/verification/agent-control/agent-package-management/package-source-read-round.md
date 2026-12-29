### PackageSourceReadRound

#### Verification Approach

`PackageSourceReadRound` is verified with unit tests in `PackageSourceReadRoundTests.cs`. Each read is a delegate: one
held by a task source the test completes, to see whether a second read starts while the first runs; one that records a
failure in the round's real `SourceFailureMemo` the way `PackageVersionCache` does after a failed read; and one that
looks at the memo inside its turn, to see which failures it was given. No package source, file or process is involved.
That the round, the version cache and a failing source together read each source once and ask for a sign-in once is
verified at the subsystem level (`AgentPackageManagementSubsystem_SharedSourceReads_...`).

#### Test Environment

N/A - standard test environment.

#### Acceptance Criteria

- A read does not start while another read of the round runs, and starts when it has ended; a read whose wait was
  canceled throws and never runs, and the turn is still given to later reads; a read that throws releases its turn; a
  read with no package runs without the sources being asked for.
- A canceled or rejected sign-in met on a source is given to the reads of the other packages of that source, not to
  another source; a failure of another kind is not given; a sign-in failure met before the memo was cleared is not
  given, while one met after the clear is given again; nothing is remembered from a read that throws.

#### Test Scenarios

**PackageSourceReadRound_OneReadAtATime**: While a first read is held, a second read for another package has not
started; once the first is released both complete and the second has run
(`PackageSourceReadRound_RunInSourceTurn_TwoReads_SecondStartsOnlyAfterFirstEnds`); a read waiting behind a held read
whose wait is canceled throws `OperationCanceledException` and never runs, and a third read later still runs
(`PackageSourceReadRound_RunInSourceTurn_CanceledWhileWaiting_ThrowsWithoutRunningTheRead`); a read that throws
`InvalidOperationException` reaches the caller and the next read runs
(`PackageSourceReadRound_RunInSourceTurn_ReadThrows_PropagatesAndReleasesTheTurn`); a read with no package runs and the
configured sources are never asked for (`PackageSourceReadRound_RunInSourceTurn_NoPackage_RunsTheReadOnly`). This covers
`AgentControl-PackageSourceReadRound-OneReadAtATime`.

**PackageSourceReadRound_SignInPerSource**: After package `a`'s read recorded a canceled sign-in on source `Feed`, the
read of package `b` finds the same failure recorded for `Feed` and none for the other source `Other`
(`PackageSourceReadRound_RunInSourceTurn_SignInCanceledOnSource_IsGivenToOtherPackagesOfThatSource`); a rejected
sign-in is given likewise (`PackageSourceReadRound_RunInSourceTurn_SignInRejected_IsGivenToOtherPackages`); an
unreachable source is not given to package `b`
(`PackageSourceReadRound_RunInSourceTurn_UnreachableSource_IsNotGivenToOtherPackages`); a canceled sign-in followed by a
`Clear` of the memo is not given to package `b`
(`PackageSourceReadRound_RunInSourceTurn_MemoClearedAfterSignInFailure_IsNotGivenAnyMore`); after that `Clear`, a new
canceled sign-in met by package `b` is given to package `c`
(`PackageSourceReadRound_RunInSourceTurn_NewSignInFailureAfterMemoCleared_IsGivenAgain`); a read of package `a` that
records a canceled sign-in and then throws leaves nothing for package `b`
(`PackageSourceReadRound_RunInSourceTurn_ReadThrowsAfterSignInFailure_RemembersNothing`). This covers
`AgentControl-PackageSourceReadRound-SignInPerSource`.
