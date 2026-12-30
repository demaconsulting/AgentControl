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

using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.Tests.GitIntegration;

namespace DemaConsulting.AgentControl.Tests.AgentPackageManagement;

/// <summary>
///     Tests of the <see cref="PackageSourceProviderFactory"/> that builds package-source providers and
///     registries from the one set of ingredients (git executable, cache roots, credentials).
/// </summary>
[Collection("RealProcess")]
public sealed class PackageSourceProviderFactoryTests : IDisposable
{
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a connection test for a Git source gets a Git provider that runs the factory's git
    ///     executable, checks the git version first and lets git show its sign-in (the user started the
    ///     test).
    /// </summary>
    [Fact]
    public async Task PackageSourceProviderFactory_CreateConnectionTestProvider_GitSource_RunsTheGitOfTheFactoryInteractively()
    {
        // Arrange: a stub standing in for the factory's git
        var stub = GitRemoteStub.Create();
        try
        {
            var factory = new PackageSourceProviderFactory(() => stub.Path, CreateTempDirectory());

            // Act
            var provider = factory.CreateConnectionTestProvider(CreateGitDefinition());
            await provider.ListVersionsAsync("contoso-agents", TestContext.Current.CancellationToken);

            // Assert
            Assert.IsType<GitSourceProvider>(provider);
            var invocations = stub.ReadInvocations();
            Assert.Equal(["version", "ls-remote"], invocations.Select(item => item.Command));
            Assert.All(invocations, invocation => Assert.NotEqual("never", invocation.Environment["GCM_INTERACTIVE"]));
        }
        finally
        {
            stub.Delete();
        }
    }

    /// <summary>
    ///     Test that a NuGet folder source gets a NuGet provider.
    /// </summary>
    [Fact]
    public void PackageSourceProviderFactory_CreateConnectionTestProvider_NuGetSource_ReturnsNuGetProvider()
    {
        // Arrange
        var factory = new PackageSourceProviderFactory(nugetRootBase: CreateTempDirectory());
        var definition = new PackageSourceDefinition
        {
            Alias = "Feed",
            Type = PackageSourceType.NuGet,
            Location = CreateTempDirectory(),
            PackageIds = ["contoso-agents"]
        };

        // Act
        var provider = factory.CreateConnectionTestProvider(definition);

        // Assert
        Assert.IsType<NuGetSourceProvider>(provider);
        Assert.Equal("Feed", provider.Alias);
    }

    /// <summary>
    ///     Test that the default factory, used by the source editor on its own, builds both kinds of
    ///     provider without any ingredient.
    /// </summary>
    [Fact]
    public void PackageSourceProviderFactory_Default_BuildsGitAndNuGetProviders()
    {
        // Arrange
        var nuGet = new PackageSourceDefinition
        {
            Alias = "Feed",
            Type = PackageSourceType.NuGet,
            Location = CreateTempDirectory(),
            PackageIds = ["x"]
        };

        // Act / Assert
        Assert.IsType<GitSourceProvider>(PackageSourceProviderFactory.Default.CreateConnectionTestProvider(CreateGitDefinition()));
        Assert.IsType<NuGetSourceProvider>(PackageSourceProviderFactory.Default.CreateConnectionTestProvider(nuGet));
    }

    /// <summary>
    ///     Test that the registry the factory builds runs the factory's git executable, and that work that
    ///     is not started by the user (<c>allowPrompt</c> false) never lets git show a credential dialog.
    /// </summary>
    /// <param name="allowPrompt">Whether the work was started by the user.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PackageSourceProviderFactory_CreateRegistry_GitSource_PromptsOnlyForWorkTheUserStarted(bool allowPrompt)
    {
        // Arrange
        var stub = GitRemoteStub.Create();
        try
        {
            var factory = new PackageSourceProviderFactory(() => stub.Path, CreateTempDirectory());
            var registry = factory.CreateRegistry([CreateGitDefinition()], allowPrompt);

            // Act
            await registry.Resolve("Repo").ListVersionsAsync("contoso-agents", TestContext.Current.CancellationToken);

            // Assert: git ran through the factory's executable, interactive only when the user started it
            var invocations = stub.ReadInvocations();
            Assert.Contains("ls-remote", invocations.Select(item => item.Command));
            Assert.All(
                invocations,
                invocation => Assert.Equal(allowPrompt, invocation.Environment["GCM_INTERACTIVE"] != "never"));
        }
        finally
        {
            stub.Delete();
        }
    }

    /// <summary>
    ///     Deletes the temporary folders the tests created.
    /// </summary>
    public void Dispose()
    {
        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A left-over temporary folder is harmless
            }
        }
    }

    /// <summary>
    ///     Creates a Git source definition.
    /// </summary>
    /// <returns>The definition.</returns>
    private static PackageSourceDefinition CreateGitDefinition() => new()
    {
        Alias = "Repo",
        Type = PackageSourceType.Git,
        Location = "https://git.example.com/org/agents.git",
        TagPattern = "v{version}",
        PackageIds = ["contoso-agents"]
    };

    /// <summary>
    ///     Creates a unique temporary folder that is removed on disposal.
    /// </summary>
    /// <returns>The folder's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_provider_factory_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
