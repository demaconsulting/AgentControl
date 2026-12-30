## GitIntegration

### Verification Approach

The `GitIntegration` subsystem is verified indirectly through its constituent units' test suites (`GitClientTests.cs`,
`GitClientRealRepositoryTests.cs`, `CommittedAgentFilesCacheTests.cs`, `GitCredentialClientTests.cs` /
`GitCredentialClientIntegrationTests.cs` and `GitRemoteClientTests.cs` / `GitRemoteClientIntegrationTests.cs`), each
documented in its own unit-level verification design, plus `GitIntegrationSubsystemTests.cs`, which drives the
saved-sign-in capability through its contract with the real git and a throw-away credential helper, and the remote Git
capability (`GitRemoteClient`) the way the Git package source uses it: against a real local repository with the user's
git configuration replaced by an isolated one (and, for the sign-in test, against `GitHttpsServer.cs`, a private Git
server of the test), or against `GitRemoteStub`, a fake git executable that records its arguments and environment. The
subsystem test class reuses `GitRepositoryFixture` of the `AgentPackageManagement` test folder, a deliberate
cross-hierarchy dependency of test code only (the fixture builds real local repositories with the user's git
configuration isolated; nothing in the shipped code depends on it). `GitClientTests` uses `GitStub`, a fake git
executable script that records its invocation arguments and returns configured output/exit codes, so tests never depend
on a real git installation or a real repository's actual history. The credential tests use `GitCredentialStub`, a
similar fake that also records the environment, working folder and standard input, and - separately - run the real git
against a throw-away credential helper in a temporary folder.

### Test Environment

The `GitStub`, `GitCredentialStub` and `GitRemoteStub` fake executables remove any dependency on a
real git installation for the status, pull and stub-based credential and remote tests (see Verification Approach). Tests
using them
belong to the
`RealProcess` xUnit collection (disabling parallelization) since they still launch a real
subprocess (the stub script itself). The real-git credential and remote tests need a git executable on `PATH`
(of at least the minimum supported version for the remote capability) and are skipped when there is none - and **failed
instead** when the environment variable `CI` is set, so a pipeline never passes with that evidence silently missing;
they never touch the user's real credential store, because every git process runs with the global and system
configuration replaced. The private-server test needs loopback networking (Kestrel with TLS on a fresh port, hosted by
the ASP.NET Core shared framework that the test project references) and trusts its throw-away certificate only through
the test's isolated git configuration.

### Acceptance Criteria

- All unit tests for `GitClient`, `CommittedAgentFilesCache`, `GitCredentialClient` and `GitRemoteClient` pass with zero
  failures.
- Working-tree cleanliness, pull outcome, committed-agent-files detection, and current-branch
  resolution all reflect the exact behavior configured on the git stub.
- A folder is reported as the top folder of a Git repository only when it has its own `.git` folder or file.
- The committed-agent-files cache never serves a stale result for a changed HEAD hash.
- The repository queries (branch, `HEAD`, committed agent folders through a shared cache, repository root and
  working-tree state) give the same answers on several worker threads at once as one at a time, and the cache keeps
  every value stored from several threads.
- A package feed's sign-in is found, kept and removed through the credential helper without any prompt, within a time
  limit, without a secret in the log, and a missing git or helper is "nothing saved" rather than an error.
- The remote Git capability lists the tags of a repository without a clone, fetches exactly one tag shallow, lists its
  tree and reads the raw bytes of its blobs (no conversion, and no filter program runs), and refuses a transport other
  than the one of the address.
- Work the application starts itself never lets git prompt and a repository that needs a sign-in is reported as
  "sign-in needed" without a secret; work the user starts lets the user's own helper prompt and then succeeds.
- A failure of the remote capability is classified and reported in one fixed sentence that repeats neither the address
  nor git's text; a git older than the minimum is refused with advice before any other command; a git that hangs is
  stopped at the time limit.
- A local git command that hangs past its time limit, or whose caller gives up, is stopped before it finishes and
  reported as timed out or canceled.
- A repository is cloned from a local bare repository, its branches are listed, and a remote-tracking branch is
  switched to with the working tree and the branch list following; the password of a clone address is in no log message
  or result.
- The git of package sources and of credential helpers is started off the thread that asks: a tag listing and a
  credential-helper question asked from a thread guarded against blocking calls are answered with nothing refused.

- A clean and a fast-forward pull on real repositories follow their contracts: the dry run and the clean agree on what
  is removed, tracked changes survive, and a pull is refused while the tree is dirty and works once it is clean.
- A fetch makes a branch pushed after the clone known as a remote-tracking branch that can be switched to and moves the
  remote-tracking branch of a remote branch that advanced, without changing the current branch, the local branch's
  commit, the index (a staged change) or the working tree (an unstaged change); a fetch git reports as failed is
  returned as a failed result with git's explanation, not thrown.

### Test Scenarios

**GitIntegration_QueriesFromAnyThread_SubsystemTestUsesTheRealGitOnSeveralThreads**: Against a real temporary repository
that tracks a managed agent folder (`GitRepositoryFixture`; skipped where git is not installed and failed when `CI` is
set), the branch, `HEAD` hash, committed-agent-folders answer, repository-root check and working-tree state are read
once on one thread, then the same queries run on eight worker threads at once, the committed-files answer going
through one shared `CommittedAgentFilesCache` (looked up by `HEAD`, stored on a miss); every thread gets exactly the
one-at-a-time answers and the cache holds the answer afterwards. This scenario is tested by
`GitIntegrationSubsystem_RepositoryQueries_OnSeveralWorkerThreadsAtOnce_GiveTheSameAnswers`, covering
`AgentControl-GitIntegration-QueriesFromAnyThread` (child `AgentControl-CommittedAgentFilesCache-ConcurrentUse`, whose
unit test stores, reads and invalidates from many threads at once).

**GitIntegration_PullGating_UnitTestsCoverCleanAndDirtyWorkingTree**: Working-tree
cleanliness reporting is verified by the `GitClient` unit tests (see the `GitClient` unit
verification design), with `GitClient_IsWorkingTreeClean_CleanRepo_ReturnsTrue` and
`GitClient_IsWorkingTreeClean_DirtyRepo_ReturnsFalse` cited directly at the subsystem level,
covering `AgentControl-GitIntegration-PullGating` (child:
`AgentControl-GitClient-CheckWorkingTree`).

**GitIntegration_Pull_UnitTestsCoverSuccessAndFailureWithoutThrowing**: Pull success/failure
reporting is verified by the `GitClient` unit tests (see the `GitClient` unit verification
design), with `GitClient_Pull_Succeeds_ReturnsSucceededResult` and
`GitClient_Pull_Fails_ReturnsNonSucceededResultWithoutThrowing` cited directly at the
subsystem level, covering `AgentControl-GitIntegration-Pull` (child:
`AgentControl-GitClient-Pull`).

**GitIntegration_DetectCommittedFiles_UnitTestsCoverDetectionAndHashCaching**: Committed
agent-files detection and its HEAD-hash-keyed caching are verified by the `GitClient` and
`CommittedAgentFilesCache` unit tests (see their respective unit verification designs), with
`GitClient_HasCommittedAgentFiles_LsFilesReportsFiles_ReturnsTrue` and
`CommittedAgentFilesCache_SameRepoAndHash_ReturnsCachedValue` cited directly at the subsystem
level, covering `AgentControl-GitIntegration-DetectCommittedFiles` (children:
`AgentControl-GitClient-DetectCommittedFiles`, `AgentControl-CommittedAgentFilesCache-Cache`,
`AgentControl-GitClient-HeadHash`).

**GitIntegration_UntrackAgentFolders_SubsystemTestUsesTheRealGit**: Against a real temporary
repository that tracks two managed agent folders and unrelated files, the folders are reported as
tracked, stopping the tracking of them leaves them reported as no longer tracked (and
`HasCommittedAgentFiles` false), every other path is still tracked and every file is still on
disk. This scenario is tested by
`GitIntegrationSubsystem_CommittedAgentFolders_ReportedThenUntrackedWithoutTouchingFilesOrOtherPaths`,
covering `AgentControl-GitIntegration-UntrackAgentFolders`; the exact behavior of each operation, its refusals and its
failures are verified by the `GitClient` unit tests (see the `GitClient` unit verification design), covering the
children `AgentControl-GitClient-ListTrackedAgentFolders`, `AgentControl-GitClient-UntrackAgentFolders` and
`AgentControl-GitClient-UntrackOnlyAgentFolders`.

**GitIntegration_CurrentBranch_UnitTestsCoverFastPathResolution**: Current-branch resolution
is verified by the `GitClient` unit tests (see the `GitClient` unit verification design), with
`GitClient_GetCurrentBranch_FastPathNormalBranch_ReturnsBranchNameWithoutInvokingGit` cited
directly at the subsystem level, covering `AgentControl-GitIntegration-CurrentBranch` (child:
`AgentControl-GitClient-CurrentBranch`).

**GitIntegration_RepositoryRoot_SubsystemTestUsesARealRepositoryAndWorktree**: With the real git, the working folder of
a repository with one commit is a repository root, and so is a linked worktree created by `git worktree add` (whose
`.git` is a file, as asserted); the repository's `src` subfolder and a plain folder next to it are not. This scenario is
tested by `GitIntegrationSubsystem_RepositoryRoot_RepositoryWorktreeAndSubfolder`, covering
`AgentControl-GitIntegration-RepositoryRoot`; the missing-folder and blank-path cases are verified by the `GitClient`
unit tests (see the `GitClient` unit verification design), covering the child `AgentControl-GitClient-RepositoryRoot`.

**GitIntegration_SavedSignIns_SubsystemTestsUseTheRealCredentialHelperProtocol**: Through the credential-store
contract the rest of the application uses, a sign-in kept by one instance (one session) is found by another, a lookup
before that finds nothing without any prompt, forgetting by origin removes it for every instance, a sign-in whose
values the line-based protocol cannot carry (a line feed, carriage return or NUL) is never handed to the helper -
nothing is stored - while a token with `=` padding is kept and found unchanged, and with no helper configured the
subsystem reports "unavailable" and finds nothing instead of failing,
all against the real git and a throw-away helper. This scenario is tested by
`GitIntegrationSubsystem_SavedSignIn_KeptInOneSessionFoundInAnotherAndRemovedOnRequest`,
`GitIntegrationSubsystem_SavedSignIn_ValueWithLineBreakIsNeverStoredButEqualsIs` and
`GitIntegrationSubsystem_SavedSignIn_NoHelperConfigured_ReportsUnavailableAndNothingSaved`, covering
`AgentControl-GitIntegration-SavedSignIns`. The exact requests, the never-interactive environment, the time limit
and the absence of secrets from the log are verified against a stub git by the `GitCredentialClient` unit tests (see
the `GitCredentialClient` unit verification design) and covered by the children
`AgentControl-GitCredentialClient-FillApproveReject`, `AgentControl-GitCredentialClient-HelperAvailability`,
`AgentControl-GitCredentialClient-NeverInteractive`, `AgentControl-GitCredentialClient-BoundedTime`,
`AgentControl-GitCredentialClient-UnavailableIsNotAnError` and `AgentControl-GitCredentialClient-SecretsNeverLogged`.

**GitIntegration_RemoteGit_SubsystemTestsRunTheRealGitAgainstALocalRepository**: Through the client, with the user's git
configuration replaced and no network, tags of a local bare repository are listed without a clone (an annotated tag
resolves to its commit), one tag is initialized and fetched shallow, its tree is listed, and the same address given with
a transport that is not allowed (https for a local path) is refused by git. In a second test the raw content of a listed
blob is read from the fetched commit under a user configuration that asks for line-ending conversion and defines a
filter program, with attributes that select the filter, expand identifiers and convert line endings: the bytes are those
of the commit, and the filter program never ran. The exact command lines, the prompt rules of background and
interactive work, trace-variable removal, time limits, cancellation, output limits, redaction and
failure classification are verified against a stub git by the `GitRemoteClient` unit tests (see the `GitRemoteClient`
unit verification design). These tests are
`GitIntegrationSubsystem_RemoteClient_ListsFetchesOneTagAndRefusesOtherTransports` and
`GitIntegrationSubsystem_RemoteClient_ReadsRawBlobsWithoutCheckoutFiltersOrConversion`, covering
`AgentControl-GitIntegration-RemoteGit` (children: the `AgentControl-GitRemoteClient-` tag listing, fetch, tree and blob
requirements) and `AgentControl-GitIntegration-RemoteGitNoCodeExecution` (children: the no-hook, transport allow-list,
no-submodule, no-filter, ssh, command-scoped configuration, trace-variable and neutral-folder requirements; the
transport refusal and the filter that never ran are the evidence at this level).

**GitIntegration_RemoteGit_PromptsOnlyForUserStartedWork**: With a stub standing in for git, work the application starts
itself runs git with the terminal, the credential manager's UI and both askpass programs switched off, while work the
user started leaves the credential manager free (and git never reads a terminal in either case). Against a private Git
server of the test (`GitHttpsServer.cs`: Kestrel on a loopback port, TLS with a throw-away self-signed certificate, the
smart HTTP protocol served by the real `git upload-pack`, a 401 for every request without the right credentials) and
a credential helper in an isolated git configuration that behaves like Git Credential Manager (it supplies the
credential only when `GCM_INTERACTIVE` is not `never`, and logs `asked` or `prompted`), the same tag listing started
as background work fails as "sign-in needed" without a secret in the message, the helper was asked but never prompted
and the server saw no credential, and started as user work the helper prompts, the request is signed in and the tags
are listed. These tests are `GitIntegrationSubsystem_RemoteClient_BackgroundWorkNeverPromptsWhileUserStartedWorkMay` and
`GitIntegrationSubsystem_RemoteClient_PrivateRepositorySignInIsOnlyRequestedForUserStartedWork`, covering
`AgentControl-GitIntegration-RemoteGitNoBackgroundPrompt` (child: `AgentControl-GitRemoteClient-NoPromptInBackground`)
and `AgentControl-GitIntegration-RemoteGitSignIn` (child: `AgentControl-GitRemoteClient-InteractiveWhenUserStarted`).

**GitIntegration_RemoteGit_FailuresAreClassifiedBoundedAndVersionChecked**: With the real git,
a repository that does not
exist is reported as "not found" in one fixed sentence that repeats neither the path nor git's text, and a git
executable that does not exist is reported as missing with a pointer to Settings. With a stub that reports a git older
than the minimum, the check refuses it with a message that says what to do before any other command ran, and with a stub
whose tag listing hangs, the listing is stopped at the time limit and reported as timed out, and the command never
finishes. These tests are
`GitIntegrationSubsystem_RemoteClient_FailuresAreClassifiedAndTheirMessagesNeverRepeatThePath` (covering
`AgentControl-GitIntegration-RemoteGitFailureReporting`, children: the fixed-message, secret-free-log, unsafe-value,
classification and missing-git requirements) and
`GitIntegrationSubsystem_RemoteClient_OldGitIsRefusedAndHungGitIsStoppedAtTheTimeLimit` (covering
`AgentControl-GitIntegration-RemoteGitMinimumVersion`, children: the `AgentControl-GitRemoteClient-MinimumGitVersion*`
and `-UnreadableVersionNotBlocked` requirements, and `AgentControl-GitIntegration-RemoteGitBounded`, children: the time
limit, cancellation, unstopped-process and output-limit requirements).

**GitIntegration_LocalGit_HungGitIsStoppedAndReported**: With a stub standing in for git and a one-second local limit,
a working-tree query that hangs is stopped and reported as timed out with the limit, a `HEAD` query whose caller gives
up half a second after it started is stopped and reported as canceled, and neither command finished. This scenario is
tested by `GitIntegrationSubsystem_LocalGitHangs_IsStoppedAndReportedAsTimedOut`, covering
`AgentControl-GitIntegration-LocalGitTimeout` (children: `AgentControl-GitClient-TimeoutStopsGit` and
`AgentControl-GitClient-CancelStopsGit`).

**GitIntegrationSubsystem_RemoteAndCredentialGit_FromGuardedThread_StartOffThatThread**: With stubs standing in for
git, a `GitRemoteClient` tag listing and a `GitCredentialClient` helper question are both started from inside a guard
scope of `BlockingCallGuard`, the record of refused calls read before the `await`s: it is empty, the tag is listed and
the helper is reported available. This scenario is tested by
`GitIntegrationSubsystem_RemoteAndCredentialGit_FromGuardedThread_StartOffThatThread`, covering
`AgentControl-GitIntegration-NoBlockingStart` (children: `AgentControl-GitRemoteClient-StartsOffCallerThread`,
`AgentControl-GitCredentialClient-StartsOffCallerThread`).

**GitIntegration_BranchesAndClone_SubsystemTestUsesTheRealGitAndALocalBareRepository**: Against a real working
repository whose branches `main` and `feature` hold different files and a local bare repository that plays the remote
(`GitRepositoryFixture`; never the network), a repository is cloned, its branches are listed (current `main`, remote
`origin/feature`), the remote branch is switched to with a tracking branch created, and the current branch, the file
content and the branch list (no remote branch is left once a local one of the same name exists) follow. This scenario
is tested by `GitIntegrationSubsystem_CloneThenListAndSwitchBranches_OnRealRepository_FollowsTheBranch`, covering
`AgentControl-GitIntegration-ListBranches`, `AgentControl-GitIntegration-SwitchBranch` and
`AgentControl-GitIntegration-CloneRepository`; a switch git refuses is verified with
`GitClient_SwitchBranch_RealRepo_DirtyConflictingFile_IsRefusedWithGitsReasonAndChangesNothing` and an edit that does
not conflict travels with the switch with `GitClient_SwitchBranch_RealRepo_UnrelatedDirtyFile_SurvivesTheSwitch`, and a
canceled clone with `GitClient_Clone_Canceled_RemovesOnlyItsTempFolder`, cited at the subsystem level (children:
`AgentControl-GitClient-ListBranches`, `-ListBranchesRemoteDistinct`, `-ListBranchesDetached`, `-OutputIsUtf8`,
`-SwitchBranch`, `-SwitchNeverForces`, `-SwitchNeverMergesOrStashes`, `-SwitchNameIsData`,
`-SwitchKeepsNonConflictingChanges`, `-SwitchRefusalReported`, `-EnvironmentPolicy`, `-Clone`, `-CloneTimeLimit`,
`-CloneFailureReported`, `-CommandsRefuseGuardedThread`, `-CloneDestinationRules`, `-CloneNeverPrompts` and
`-CloneCancelStopsGit`). The real clone is made into a new folder through a hidden sibling working folder that is
renamed when git succeeded.

**GitIntegration_CloneSafety_UnitTestsCoverAddressDataCleanupAndRedaction**: An address that git could read as an option
or a remote helper, or an ssh address whose host starts with a dash, is refused before git starts
(`GitClient_Clone_RefusedUrl_ThrowsArgumentExceptionAndRunsNoGit`, covering
`AgentControl-GitIntegration-CloneUrlIsData`, children `AgentControl-GitClient-CloneUrlRefused` and
`-CloneUrlSeparatedFromOptions`); a canceled clone removes only its own hidden working folder - a file, a folder and a
look-alike folder of the user's next to the destination stay - and a failed clone removes that folder and returns git's
text (`GitClient_Clone_Canceled_RemovesOnlyItsTempFolder` and
`GitClient_Clone_Fails_RemovesItsTempFolderAndReturnsGitsReason`, covering
`AgentControl-GitIntegration-CloneRemovesOnlyWhatItCreated`, children `AgentControl-GitClient-CloneIntoFreshFolder`,
`-CloneCleansUpOnlyItsOwnFolder` and `-CloneDestinationAppearedMeanwhile`); and an address with a password never puts
the password into a
log message or a result: with a stub whose clone fails and echoes the address, the subsystem test searches the log and
the result for the password. That scenario is tested by
`GitIntegrationSubsystem_CloneWithCredentialsInUrl_NeverLogsThePassword`, covering
`AgentControl-GitIntegration-CloneNeverLogsCredentials` (child `AgentControl-GitClient-CloneRedactsCredentials`).

**GitIntegration_CleanAndFastForwardPull**: In a real clone that is behind its remote and has an untracked file, the
pull is skipped because of the file, the dry run lists the file, the clean removes it, and the pull then fast-forwards
while the tracked file is intact
(`GitIntegrationSubsystem_CleanAndFastForwardPull_OnRealRepositories_FollowTheContract`; the clean also by
`GitClient_Clean_RealRepo_RemovesUntrackedAndIgnoredKeepsTrackedChanges`, a diverged history is skipped without merging
by `GitClient_PullFastForwardOnly_RealRepo_DivergedHistorySkipsNotFastForwardAndMergesNothing`). This covers
`AgentControl-GitIntegration-Clean` and `AgentControl-GitIntegration-PullFastForwardOnly`.

**GitIntegration_FetchRemotes**: A real clone of a local bare repository, with a staged new file and an unstaged edit,
does not know a branch pushed after it was made and has `origin/main` behind the remote's `main`; after `Fetch` it lists
that branch as `origin/later` and `origin/main` is the remote's new commit, while the local `main` is at the same
commit, the clone is still on `main` with the file of `main`, the index and `git status` are as before, the unstaged
edit is there and the file of the remote's new commit is not; a switch to `origin/later` then brings the branch's file
(`GitIntegrationSubsystem_FetchThenListBranches_OnRealRepository_SeesBranchPushedMeanwhile`). A clone whose `origin` is
then pointed at a folder that does not exist gets, without an exception, a fetch result that has not succeeded and
carries git's explanation, and its `HEAD` is unchanged
(`GitIntegrationSubsystem_Fetch_OnRealRepositoryWithMissingOrigin_ReturnsFailureWithGitText`). This covers
`AgentControl-GitIntegration-FetchRemotes` (children `AgentControl-GitClient-Fetch`,
`AgentControl-GitClient-FetchFailureReported` and
`AgentControl-GitClient-EnvironmentPolicy`).
