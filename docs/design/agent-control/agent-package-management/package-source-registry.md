### PackageSourceRegistry

![AgentPackageManagement Structure](AgentPackageManagementView.svg)

#### Purpose

`PackageSourceRegistry` maps a package source alias to the provider that serves that source. It
is the single place a source is looked up by alias, and the guarantee behind pin integrity: it
returns the provider of exactly the named source, and an alias that is not configured is an
error — never a reason to use another source. A package ID is not unique across sources, so
resolving by anything weaker than the alias could install another source's package under a pin
that names a different one (`AgentControl-System-SourcePinIntegrity`). It satisfies
`AgentControl-PackageSourceRegistry-ResolveAlias`, `AgentControl-PackageSourceRegistry-MissingAliasIsError`,
`AgentControl-PackageSourceRegistry-BlankAliasNeverConfigured`,
`AgentControl-PackageSourceRegistry-InvalidAliasesRejected`,
`AgentControl-PackageSourceRegistry-NullDefinitionRejected`,
`AgentControl-PackageSourceRegistry-PlainHttpServerSourceRefused`,
`AgentControl-PackageSourceRegistry-DefinitionsAreASnapshot`,
`AgentControl-PackageSourceRegistry-NoCrossSourceFallback`,
`AgentControl-PackageSourceRegistry-ReadsOffCallerThread` and
`AgentControl-PackageSourceRegistry-PromptOnlyForUserStartedWork`.

#### Data Model

**\_definitions**: `Dictionary<string, PackageSourceDefinition>` (case-insensitive alias) — the
configured sources; **\_ordered**: `IReadOnlyList<PackageSourceDefinition>` — the same definitions in
configuration order. Both hold the registry's own private clones of the definitions it was given, so
no caller holds a reference to anything the registry resolves from.

**\_providers**: `Dictionary<string, IPackageSourceProvider>` — providers created so far, built
lazily on first resolve so a misconfigured source only fails when it is used.

**\_providerFactory**: `Func<PackageSourceDefinition, IPackageSourceProvider>` — creates a
provider for a definition; `Create` supplies the built-in factory (zip folder and NuGet folder or server
providers), tests supply fakes.

**UnknownSourceException** (same file): an `InvalidOperationException` subtype carrying the
missing `Alias`, with a message that names it and says how to fix it.

**BackgroundPackageSourceProvider** (supporting type, `BackgroundPackageSourceProvider.cs`): an
`IPackageSourceProvider` decorator that `Create` wraps around every built-in provider. It holds the decorated
provider (`Inner`) and nothing else, and is safe to call from any thread.

**PackageSourceProviderFactory** (supporting type, `PackageSourceProviderFactory.cs`): the one place that turns the
ingredients of a provider - the git executable (a function, so a changed setting takes effect), the cache root of Git
sources, the base folder of the NuGet caches and the optional `PackageCredentialContext` - into registries and
providers; the signature policy of a NuGet source travels in its definition, so every provider built here applies it the
same way, and lets git prompt for a Git source only for work the user started
(`AgentControl-PackageSourceRegistry-PromptOnlyForUserStartedWork`). The callers - the cards' registries, the connection
test of the settings window and the source editor's default - all use it so that which git runs, where the caches are
and when a sign-in may open are the same for every caller; that consistency is a design decision, not a product
requirement. Immutable and thread-safe; `PackageSourceProviderFactory.Default` (`git` from the path, the per-user
caches, no credential facilities) serves isolated uses such as the source editor on its own.

An instance is a genuine snapshot of the definitions it was built from: changing a definition, or
the list it was built from, afterwards does not change which source an alias resolves to; callers
build a new one when settings change. All members are thread-safe.

#### Key Methods

**Constructor**: Builds a registry from definitions and a provider factory.

- *Postconditions*: The definitions are cloned, then indexed by alias, compared case-insensitively
  (`AgentControl-PackageSourceRegistry-DefinitionsAreASnapshot`). A blank alias, or an alias
  configured twice, is rejected with `InvalidOperationException` rather than resolved ambiguously
  (`AgentControl-PackageSourceRegistry-InvalidAliasesRejected`). A missing (`null`) element in the
  sequence is rejected with `InvalidOperationException` ("A configured package source entry is
  missing.") rather than surfacing as an incidental `NullReferenceException`
  (`AgentControl-PackageSourceRegistry-NullDefinitionRejected`).

**Create**: Builds a registry whose provider factory maps `PackageSourceType.Zip` to
`ZipFolderSourceProvider` and `PackageSourceType.NuGet` to `NuGetSourceProvider`, passing through
the base folder under which NuGet sources keep their private caches, the optional
`PackageCredentialContext` that NuGet server sources use to sign in (a context without a prompt gives work
that must not open a dialog, such as the background upgrade check) and the optional `GitSourceOptions` that Git
sources are built with (`PackageSourceType.Git` to `GitSourceProvider`). Each built-in provider is wrapped in a
`BackgroundPackageSourceProvider` (`AgentControl-PackageSourceRegistry-ReadsOffCallerThread`). Registries built with
the constructor and a custom factory (the tests' fakes) are not wrapped.

**BackgroundPackageSourceProvider**: Runs every call of the decorated provider on the thread pool, so a caller on the
UI thread never runs a source's synchronous work: the Git provider's cache checks, folder creation and git start, the
NuGet provider's configuration load, cache-folder checks and library calls (whose synchronous parts and continuations
then run on the pool, which has no synchronization context), and the zip provider's folder scan and zip open.

- `ListPackageIdsAsync` / `ListVersionsAsync`: `Task.Run(() => Inner.X(...), cancellationToken)`.
- `AcquireAsync`: `Task.Run` of an async step that awaits `Inner.AcquireAsync` (with `ConfigureAwait(false)`) and
  then reads the reader's `ContentIdentity` on the worker before returning it. Readers remember the identity, so the
  caller's later reads cost nothing and never hash on the UI thread. A reader whose identity cannot be read is
  disposed and the failure is thrown.
- *Postconditions*: The answers, exceptions and cancellation are those of the decorated provider; a token that is
  already canceled cancels the call before the provider is reached. `Alias` is the decorated provider's.
- The source editor's connection test does not use the registry: it creates its providers through the factory's
  `CreateConnectionTestProvider` (it needs the Git provider's tag preview, so they are not wrapped) and runs their calls
  on a worker of its own (see *SourceEditorViewModel*).

**PackageSourceProviderFactory**: `CreateRegistry(definitions, allowPrompt)` is `Create` over the factory's ingredients:
the NuGet base folder, the credentials - with the sign-in prompt removed (`WithoutPrompt`) when `allowPrompt` is
`false`, so work the user did not start shares the session credentials but never opens a dialog - and
`GitSourceOptions` with the factory's git executable and cache root, interactive only when `allowPrompt` is `true`, and
always enforcing the minimum git version. `CreateConnectionTestProvider(definition)` builds the unwrapped provider the
settings window's **Test connection** lists versions through: a `GitSourceProvider` that is interactive (the user
started the test) and enforces the minimum git version, or, for any other source, a `NuGetSourceProvider` with the
factory's cache base folder and credentials. It throws what the providers' constructors throw for a definition they
refuse. `RepoCardViewModel.CreateSourceRegistry`, `MainWindowViewModel.CreateConnectionTestProvider` and the source
editor's default all go through it, so the three can never differ in how a provider is built.

**Resolve**: Returns the provider that serves exactly the named source
(`AgentControl-PackageSourceRegistry-ResolveAlias`).

- *Parameters*: `string alias`.
- *Returns*: `IPackageSourceProvider`.
- *Postconditions*: The provider is created once and reused. An alias that is not configured
  throws `UnknownSourceException` naming the alias
  (`AgentControl-PackageSourceRegistry-MissingAliasIsError`); there is no fallback to a default, a
  first, or the only source, and no other provider is created or contacted
  (`AgentControl-PackageSourceRegistry-NoCrossSourceFallback`). A blank alias is rejected with
  `ArgumentException` (`AgentControl-PackageSourceRegistry-BlankAliasNeverConfigured`). A provider
  factory failure (for example a server address that is plain `http` while the source does not allow
  insecure HTTP) propagates as the factory's `InvalidOperationException`
  (`AgentControl-PackageSourceRegistry-PlainHttpServerSourceRefused`).

**Contains / GetDefinitions**: Report whether an alias is configured (case-insensitively; a blank
alias never is) and list the configured definitions in order. `GetDefinitions` returns a fresh
immutable list of clones on every call, so a caller that changes what it gets back — or the list
itself — cannot affect the registry (`AgentControl-PackageSourceRegistry-DefinitionsAreASnapshot`).

**Git sources**: `Create` takes an optional `GitSourceOptions` (the git executable, the cache root, and whether the
work was started by the user) and resolves a `Git` source to a `GitSourceProvider` built with it, or with the defaults
(`AgentControl-PackageSourceRegistry-GitSourceResolved`); the provider validates its source when it is created, so an
invalid Git source fails when it is resolved, not when the registry is built
(`AgentControl-PackageSourceRegistry-GitSourceInvalidFailsWhenResolved`).

#### Error Handling

`UnknownSourceException` for an unconfigured alias; `ArgumentException` for a blank alias passed
to `Resolve`; `InvalidOperationException` for invalid configuration at construction (a blank or
duplicate alias, or a missing entry). Callers turn these into user-visible messages
(`RepoCardViewModel`'s source problem and error events).

#### Dependencies

- **IPackageSourceProvider** (subsystem contract) — what it hands out.
- **PackageSourceDefinition** / **PackageSourceType** (subsystem data types) — the configuration
  it is built from.
- **PackageCredentialContext** (`PackageCredentials` subsystem) — handed to NuGet server providers by
  `Create` and the factory.
- **ZipFolderSourceProvider**, **NuGetSourceProvider**, **GitSourceProvider** — constructed by `Create` and wrapped
  in the `BackgroundPackageSourceProvider` decorator;
  **GitSourceOptions** (same subsystem) — the optional Git settings `Create` hands to every Git provider.

#### Callers

- **PackageVersionCache** — resolves an alias to a provider on a cache miss.
- **RepoCardViewModel** — builds a registry from the current settings for every source operation (through the factory),
  and resolves the pin's alias; it calls the providers from the UI thread, which the decorator keeps free.
- **MainWindowViewModel**, **SourceEditorViewModel** — build the connection-test provider through the factory.
- **SelectPackageWindowViewModel** — receives a registry for the dialog's source.
