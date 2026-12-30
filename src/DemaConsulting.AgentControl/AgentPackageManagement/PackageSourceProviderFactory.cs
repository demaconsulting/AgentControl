// Copyright (c) DEMA Consulting
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using DemaConsulting.AgentControl.PackageCredentials;

namespace DemaConsulting.AgentControl.AgentPackageManagement;

/// <summary>
///     The one place that turns the ingredients of a package source provider - the credential
///     facilities, the cache locations and the git executable - into providers and registries, so the
///     repo cards, the settings window's connection test and the source editor never build providers
///     by hand.
/// </summary>
/// <remarks>
///     A supporting type of the <c>PackageSourceRegistry</c> unit. The signature policy of a NuGet
///     source (<see cref="PackageSourceDefinition.RequireSignedPackages"/> and its pinned signer)
///     travels in the definition itself, so every provider built here applies it the same way. An
///     instance is immutable and safe for concurrent use; <see cref="Default"/> serves isolated uses
///     (the source editor on its own, in tests) that have no credential facilities, no cache override
///     and the <c>git</c> found on the path.
/// </remarks>
internal sealed class PackageSourceProviderFactory
{
    /// <summary>
    ///     Resolves the git executable on each use, so a changed setting takes effect.
    /// </summary>
    private readonly Func<string> _resolveGitExecutable;

    /// <summary>
    ///     The folder under which Git sources keep what they fetch, or <see langword="null"/> for the
    ///     per-user default.
    /// </summary>
    private readonly string? _gitCacheRoot;

    /// <summary>
    ///     The folder under which NuGet sources keep their private caches, or <see langword="null"/>
    ///     for the per-user default.
    /// </summary>
    private readonly string? _nugetRootBase;

    /// <summary>
    ///     The credential facilities NuGet server sources sign in with, or <see langword="null"/> for
    ///     none.
    /// </summary>
    private readonly PackageCredentialContext? _credentials;

    /// <summary>
    ///     Initializes a new <see cref="PackageSourceProviderFactory"/>.
    /// </summary>
    /// <param name="resolveGitExecutable">Resolves the git executable; <see langword="null"/> uses
    ///     <c>git</c> from the path.</param>
    /// <param name="gitCacheRoot">The folder under which Git sources keep what they fetch, or
    ///     <see langword="null"/> for the per-user default.</param>
    /// <param name="nugetRootBase">The folder under which NuGet sources keep their private caches, or
    ///     <see langword="null"/> for the per-user default.</param>
    /// <param name="credentials">The credential facilities NuGet server sources sign in with, or
    ///     <see langword="null"/> for none.</param>
    public PackageSourceProviderFactory(
        Func<string>? resolveGitExecutable = null,
        string? gitCacheRoot = null,
        string? nugetRootBase = null,
        PackageCredentialContext? credentials = null)
    {
        _resolveGitExecutable = resolveGitExecutable ?? (() => "git");
        _gitCacheRoot = gitCacheRoot;
        _nugetRootBase = nugetRootBase;
        _credentials = credentials;
    }

    /// <summary>
    ///     Gets the factory for isolated uses: <c>git</c> from the path, the per-user caches and no
    ///     credential facilities.
    /// </summary>
    public static PackageSourceProviderFactory Default { get; } = new();

    /// <summary>
    ///     Creates the registry of the built-in providers over <paramref name="definitions"/>.
    /// </summary>
    /// <param name="definitions">The configured sources.</param>
    /// <param name="allowPrompt">Whether a NuGet server or a Git source may show its sign-in; work
    ///     the user did not start passes <see langword="false"/>, so it shares the session
    ///     credentials but never opens a dialog.</param>
    /// <returns>The registry (see <see cref="PackageSourceRegistry.Create"/>).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="definitions"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when aliases are blank or duplicated.</exception>
    public PackageSourceRegistry CreateRegistry(IEnumerable<PackageSourceDefinition> definitions, bool allowPrompt = true) =>
        PackageSourceRegistry.Create(
            definitions,
            _nugetRootBase,
            allowPrompt ? _credentials : _credentials?.WithoutPrompt(),
            new GitSourceOptions(
                _resolveGitExecutable, _gitCacheRoot, Interactive: allowPrompt, EnforceMinimumGitVersion: true));

    /// <summary>
    ///     Creates the provider a connection test lists versions through for a source being edited.
    /// </summary>
    /// <remarks>
    ///     A NuGet source gets a NuGet provider with the factory's credential facilities and cache
    ///     location; a Git source gets a Git provider that runs the configured git executable, may
    ///     show Git's own sign-in (the user started the test) and refuses a git older than the
    ///     supported version before listing any tag. The provider is not wrapped in a
    ///     <see cref="BackgroundPackageSourceProvider"/>: the caller runs the test off the UI thread.
    /// </remarks>
    /// <param name="definition">The source as currently edited (not yet saved).</param>
    /// <returns>A provider for the source's kind.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the definition is not an acceptable
    ///     NuGet or Git source.</exception>
    /// <exception cref="ArgumentException">Thrown when the definition is a Git source whose settings
    ///     the Git provider refuses.</exception>
    public IPackageSourceProvider CreateConnectionTestProvider(PackageSourceDefinition definition) =>
        definition.Type == PackageSourceType.Git
            ? new GitSourceProvider(
                definition,
                new GitSourceOptions(
                    _resolveGitExecutable, _gitCacheRoot, Interactive: true, EnforceMinimumGitVersion: true))
            : new NuGetSourceProvider(definition, _nugetRootBase, _credentials);
}
