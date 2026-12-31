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

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.PackageCredentials;
using DemaConsulting.AgentControl.RepoSync;

namespace DemaConsulting.AgentControl.Tests.AgentPackageManagement;

/// <summary>
///     Unit tests for <see cref="NuGetSourceProvider"/>.
/// </summary>
/// <remarks>
///     Every test runs against a real NuGet folder feed created on the fly in a temporary folder
///     (see <see cref="NuGetFeedBuilder"/>), so no network is involved. Each test also supplies its
///     own per-source cache base folder and uses package IDs unique to the test, so tests are safe
///     to run in parallel and never read or write the developer's real NuGet cache.
/// </remarks>
public sealed class NuGetSourceProviderTests : IDisposable
{
    /// <summary>
    ///     The temporary folders (feeds and per-source cache bases) created by the tests, deleted
    ///     (best effort) when the test ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that listing versions of a package in a folder feed returns every version, each
    ///     stamped with the source alias, including prereleases.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_FolderFeedWithVersions_ReturnsAllVersionsStampedWithAlias()
    {
        // Arrange: a feed with three versions of one package and one of another
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "2.0.0-beta.1");
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.2.3.4");
        NuGetFeedBuilder.CreateAgentPackage(feed, UniqueId(), "9.9.9");
        var provider = CreateProvider("Feed", feed);

        // Act
        var versions = await provider.ListVersionsAsync(id, CancellationToken.None);

        // Assert: all three versions of the requested package, and only those, with the alias
        Assert.Equal(
            ["1.0.0", "1.2.3.4", "2.0.0-beta.1"],
            versions.OrderBy(p => p.Version).Select(p => p.Version.ToString()));
        Assert.All(versions, package =>
        {
            Assert.Equal("Feed", package.SourceAlias);
            Assert.Equal(id, package.PackageName);
        });
    }

    /// <summary>
    ///     Test that many providers of the same source (each repo card builds its own) can list at the
    ///     same time: preparing their shared cache root at once must not make any of them fail, or a
    ///     card would wrongly see the source as unreadable.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_ManyProvidersOfOneSourceAtOnce_AllListTheVersions()
    {
        // Arrange: one feed, one cache base and several providers of the same source, none prepared yet
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var definition = CreateDefinition("Feed", feed);
        var providers = Enumerable.Range(0, 16).Select(_ => new NuGetSourceProvider(definition, rootBase)).ToList();

        // Act: every provider lists at once
        var listings = await Task.WhenAll(providers.Select(provider =>
            Task.Run(() => provider.ListVersionsAsync(id, CancellationToken.None), TestContext.Current.CancellationToken)));

        // Assert: each one listed the version, from the one shared root
        Assert.All(listings, versions => Assert.Equal("1.0.0", Assert.Single(versions).Version.ToString()));
        Assert.Single(providers.Select(provider => provider.RootFolder).Distinct());
    }

    /// <summary>
    ///     Test that equivalent spellings of one cache base (trailing separator, dot segment) resolve
    ///     to the same root and packages folders, so they also share one preparation lock, and that
    ///     providers built that way can list at the same time.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_EquivalentSpellingsOfOneBase_ShareFoldersAndList()
    {
        // Arrange: one feed and one cache base spelled four equivalent ways
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var definition = CreateDefinition("Feed", feed);
        var sep = Path.DirectorySeparatorChar;
        string[] spellings =
        [
            rootBase,
            rootBase + sep,
            Path.Combine(rootBase, ".") + sep,
            Path.Combine(rootBase, "other", "..")
        ];
        var providers = Enumerable.Range(0, 16)
            .Select(index => new NuGetSourceProvider(definition, spellings[index % spellings.Length]))
            .ToList();

        // Assert: every spelling resolves to the same folders
        Assert.Single(providers.Select(provider => provider.RootFolder).Distinct());
        Assert.Single(providers.Select(provider => provider.PackagesFolder).Distinct());

        // Act: every provider lists at once
        var listings = await Task.WhenAll(providers.Select(provider =>
            Task.Run(() => provider.ListVersionsAsync(id, CancellationToken.None), TestContext.Current.CancellationToken)));

        // Assert: each one listed the version
        Assert.All(listings, versions => Assert.Equal("1.0.0", Assert.Single(versions).Version.ToString()));
    }

    /// <summary>
    ///     Test that the generated configuration is still written when another holder (another
    ///     process, or the NuGet library reading it) has it open during the first attempt - whether
    ///     the holder lets nobody else open it or only stops it from being replaced - once the
    ///     holder lets go: the write is retried after a short pause and leaves no temporary file.
    ///     The holder is released inside the pause seam, so the test is deterministic; it runs on
    ///     Windows only, where an open file cannot be read against its sharing mode or replaced.
    /// </summary>
    /// <param name="share">The sharing the holder allows.</param>
    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    public void NuGetSourceProvider_WriteConfigFile_ConfigHeldThenReleased_RetriesAndLeavesNoTemporaryFile(FileShare share)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Only Windows refuses to read or replace a file that another holder has open.");
        }

        // Arrange: an existing configuration with other content, held open
        var folder = CreateTempDirectory();
        var configPath = Path.Combine(folder, "nuget.config");
        File.WriteAllText(configPath, "<configuration />");
        // codeql[cs/missed-using-statement] The Delay callback closes the file in the middle of the call and clears the variable, so a using declaration would dispose it a second time
        FileStream? holder = new(configPath, FileMode.Open, FileAccess.Read, share);
        var delays = new List<TimeSpan>();
        void Delay(TimeSpan wait)
        {
            delays.Add(wait);
            holder?.Dispose();
            holder = null;
        }

        try
        {
            // Act
            NuGetSourceProvider.WriteConfigFile(configPath, "<configuration><config /></configuration>", Delay);
        }
        finally
        {
            holder?.Dispose();
        }

        // Assert: one failed attempt, one pause, then written; nothing else in the folder
        Assert.Equal([TimeSpan.FromMilliseconds(50)], delays);
        Assert.Equal("<configuration><config /></configuration>", File.ReadAllText(configPath));
        Assert.Equal(["nuget.config"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Test that a generated configuration held open for longer than the retries allow is given
    ///     up on after the bounded number of attempts with growing pauses: the last attempt's failure
    ///     is thrown, the file keeps its earlier content and no temporary file is left behind.
    ///     Windows only, where an open file cannot be replaced.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_WriteConfigFile_ConfigHeldBeyondRetries_ThrowsAndKeepsTheFileWithoutTemporaryFiles()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Only Windows refuses to replace a file that another holder has open.");
        }

        // Arrange: an existing configuration, readable but not replaceable for the whole call
        var folder = CreateTempDirectory();
        var configPath = Path.Combine(folder, "nuget.config");
        File.WriteAllText(configPath, "<configuration />");
        var delays = new List<TimeSpan>();

        // Act
        Exception? failure;
        using (new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            failure = Record.Exception(
                () => NuGetSourceProvider.WriteConfigFile(configPath, "<configuration><config /></configuration>", delays.Add));
        }

        // Assert: every attempt made, with growing pauses between them, and nothing changed
        Assert.True(failure is IOException or UnauthorizedAccessException, $"Unexpected failure: {failure}");
        Assert.Equal(NuGetSourceProvider.ConfigWriteAttempts - 1, delays.Count);
        Assert.Equal(
            Enumerable.Range(1, NuGetSourceProvider.ConfigWriteAttempts - 1).Select(attempt => TimeSpan.FromMilliseconds(50 * attempt)),
            delays);
        Assert.Equal("<configuration />", File.ReadAllText(configPath));
        Assert.Equal(["nuget.config"], Directory.GetFileSystemEntries(folder).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Test that a source whose generated configuration stays held open beyond the retries
    ///     reports that its package cache could not be prepared (and not that its feed is
    ///     unreadable), and works on its next use once the file is released. Windows only, where an
    ///     open file cannot be replaced.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_ConfigHeldBeyondRetries_ReportsPreparationFailureAndRecoversAfterRelease()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Only Windows refuses to replace a file that another holder has open.");
        }

        // Arrange: a feed, and a provider whose root already holds a stale configuration
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), CreateTempDirectory());
        Directory.CreateDirectory(provider.RootFolder);
        var configPath = Path.Combine(provider.RootFolder, "nuget.config");
        await File.WriteAllTextAsync(configPath, "<configuration />", TestContext.Current.CancellationToken);

        // Act: list while the configuration cannot be replaced, then again after it is released
        InvalidOperationException failure;
        using (new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            failure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.ListVersionsAsync(id, CancellationToken.None));
        }

        var versions = await provider.ListVersionsAsync(id, CancellationToken.None);

        // Assert
        Assert.StartsWith("Failed to prepare the package cache for source 'Feed':", failure.Message, StringComparison.Ordinal);
        Assert.Equal("1.0.0", Assert.Single(versions).Version.ToString());
        Assert.Equal(["nuget.config"], Directory.GetFiles(provider.RootFolder).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Test that listing versions of a package the feed does not carry returns an empty list
    ///     rather than failing.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_PackageNotInFeed_ReturnsEmptyList()
    {
        // Arrange: a feed with an unrelated package
        var feed = CreateTempDirectory();
        NuGetFeedBuilder.CreateAgentPackage(feed, UniqueId(), "1.0.0");
        var provider = CreateProvider("Feed", feed);

        // Act
        var versions = await provider.ListVersionsAsync(UniqueId(), CancellationToken.None);

        // Assert
        Assert.Empty(versions);
    }

    /// <summary>
    ///     Test that a feed folder that does not exist is reported as a missing folder, the same
    ///     way a missing zip source folder is.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_FolderDoesNotExist_ThrowsDirectoryNotFoundException()
    {
        // Arrange
        var missing = Path.Combine(Path.GetTempPath(), "agentcontrol_missing_feed_" + Guid.NewGuid());
        var provider = CreateProvider("Feed", missing);

        // Act / Assert
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => provider.ListVersionsAsync(UniqueId(), CancellationToken.None));
    }

    /// <summary>
    ///     Test that listing honors cancellation instead of completing.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_AlreadyCanceled_ThrowsOperationCanceledException()
    {
        // Arrange
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var provider = CreateProvider("Feed", feed);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act / Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.ListVersionsAsync(id, cancellation.Token));
    }

    /// <summary>
    ///     Test that a token that is already canceled stops a listing before any preparation: no
    ///     missing-folder report and no cache root is created.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_PreCanceledToken_ThrowsOperationCanceledWithoutPreparingAnything()
    {
        // Arrange: a feed folder that does not exist, so any preparation would report it instead
        var missing = Path.Combine(Path.GetTempPath(), "agentcontrol_missing_feed_" + Guid.NewGuid());
        var provider = CreateProvider("Feed", missing);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act / Assert: cancellation wins, not DirectoryNotFoundException
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.ListVersionsAsync(UniqueId(), cancellation.Token));
        Assert.False(Directory.Exists(provider.RootFolder));
    }

    /// <summary>
    ///     Test that a token that is already canceled stops an acquisition before any preparation:
    ///     no missing-folder report and no cache root is created.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_PreCanceledToken_ThrowsOperationCanceledWithoutPreparingAnything()
    {
        // Arrange
        var missing = Path.Combine(Path.GetTempPath(), "agentcontrol_missing_feed_" + Guid.NewGuid());
        var provider = CreateProvider("Feed", missing);
        var package = new DiscoveredPackage(UniqueId(), ParseVersion("1.0.0"), "1.0.0", "Feed");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act / Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => provider.AcquireAsync(package, cancellation.Token));
        Assert.False(Directory.Exists(provider.RootFolder));
    }

    /// <summary>
    ///     Test that the options every library call is made with are non-interactive - with and
    ///     without a credential callback - so that nothing the library or a plug-in does can open a
    ///     user interface of its own.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_CreateOptions_AreNonInteractive()
    {
        // Arrange
        var folder = CreateProvider("Feed", CreateTempDirectory());
        var server = new NuGetSourceProvider(
            new PackageSourceDefinition
            {
                Alias = "Server",
                Type = PackageSourceType.NuGet,
                Location = "https://feeds.example.com/v3/index.json"
            },
            CreateTempDirectory());
        var callback = new PackageCredentialCallback(
            FeedOrigin.Create(new Uri("https://feeds.example.com/v3/index.json")),
            "Server",
            new SessionCredentialStore());

        // Act
        var folderOptions = folder.CreateOptions(null);
        var serverOptions = server.CreateOptions(callback);

        // Assert
        Assert.False(folderOptions.Interactive);
        Assert.False(serverOptions.Interactive);
        Assert.NotNull(serverOptions.CredentialCallback);
    }

    /// <summary>
    ///     Test that acquiring a package unpacks it and returns a reader over its content folder,
    ///     exposing the managed folders, release notes, and AGENTS.md template.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_ExistingPackage_ReturnsReaderOverContentFolder()
    {
        // Arrange: a feed holding an agent package with release notes and an AGENTS.md template
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(
            feed, id, "1.0.0", marker: "agents v1", releaseNotes: "notes v1", agentsMdTemplate: "template v1");
        var provider = CreateProvider("Feed", feed);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));

        // Act
        using var reader = await provider.AcquireAsync(package, CancellationToken.None);

        // Assert: the reader sees the content folder exactly as a zip reader sees a zip root
        var files = reader.ListFiles();
        Assert.Contains(".github/agents/copilot.md", files);
        Assert.Contains(".github/skills/skill.md", files);
        Assert.Equal("notes v1", reader.ReadText("release-notes.md"));
        Assert.Equal("template v1", reader.ReadText("AGENTS.md"));
    }

    /// <summary>
    ///     Test that the reader of an acquired NuGet package reports the identity of the agent files in
    ///     the package (not of the package file), the same one a zip of the same files reports.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_ExistingPackage_ReportsFilesIdentityIndependentOfNupkg()
    {
        // Arrange: two feeds holding the same agent files, one of them packed with a different nuspec
        // and extra entries, so their package files differ in bytes
        var feed = CreateTempDirectory();
        var otherFeed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        NuGetFeedBuilder.CreatePackage(
            otherFeed, id, "1.0.0",
            ("content/.github/skills/skill.md", "skills content"),
            ("content/.github/templates/template.md", "templates content"),
            ("content/.github/standards/style.md", "standards content"),
            ("content/.github/agents/copilot.md", "agents v1"),
            ("content/release-notes.md", "different notes"),
            ("lib/readme.txt", "unrelated"));
        var provider = CreateProvider("Feed", feed);
        var otherProvider = CreateProvider("Other", otherFeed);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));
        var otherPackage = Assert.Single(await otherProvider.ListVersionsAsync(id, CancellationToken.None));

        // Act
        using var reader = await provider.AcquireAsync(package, CancellationToken.None);
        using var otherReader = await otherProvider.AcquireAsync(otherPackage, CancellationToken.None);

        // Assert: a files identity, equal for the same files although the package files differ
        Assert.True(PackageContentIdentity.IsFilesIdentity(reader.ContentIdentity));
        Assert.Equal(reader.ContentIdentity, otherReader.ContentIdentity);
        Assert.NotEqual(
            await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(feed, "*.nupkg")), TestContext.Current.CancellationToken),
            await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(otherFeed, "*.nupkg")), TestContext.Current.CancellationToken));
    }

    /// <summary>
    ///     Test that two versions of one package with different agent files report different identities.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_TwoVersions_ReportDifferentIdentities()
    {
        // Arrange: two versions with different content
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "2.0.0", marker: "agents v2");
        var provider = CreateProvider("Feed", feed);
        var packages = await provider.ListVersionsAsync(id, CancellationToken.None);

        // Act
        var identities = new Dictionary<string, string?>();
        foreach (var package in packages)
        {
            using var reader = await provider.AcquireAsync(package, CancellationToken.None);
            identities[package.Version.ToString()] = reader.ContentIdentity;
        }

        // Assert: each version names its own files, and the two differ
        Assert.True(PackageContentIdentity.IsFilesIdentity(identities["1.0.0"]));
        Assert.True(PackageContentIdentity.IsFilesIdentity(identities["2.0.0"]));
        Assert.NotEqual(identities["1.0.0"], identities["2.0.0"]);
    }

    /// <summary>
    ///     Test that the identity of an acquired package describes the copy held in the source's
    ///     private package cache: a second acquisition of the same version reports the same identity
    ///     as the first even though the feed's file was replaced in between, because NuGet versions
    ///     are immutable by convention and the cached copy is what is unpacked and applied.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_SameVersionTwice_ReportsIdentityOfTheCachedCopy()
    {
        // Arrange: a package acquired once, so it is in the private cache
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        var nupkg = Assert.Single(Directory.GetFiles(feed, "*.nupkg"));
        var provider = CreateProvider("Feed", feed);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));
        string? first;
        using (var reader = await provider.AcquireAsync(package, CancellationToken.None))
        {
            first = reader.ContentIdentity;
        }

        // Act: the feed's file is replaced under the same version, and the version is acquired again
        File.Delete(nupkg);
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "republished");
        using var again = await provider.AcquireAsync(package, CancellationToken.None);

        // Assert: the identity is that of the cached copy that was unpacked, the same both times
        Assert.True(PackageContentIdentity.IsFilesIdentity(first));
        Assert.Equal(first, again.ContentIdentity);
        Assert.Equal("agents v1", again.ReadText(".github/agents/copilot.md"));
    }

    /// <summary>
    ///     Test that an acquired package can be applied to a repo through the shared extractor,
    ///     producing the same managed folders a zip package would.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_ThenExtract_WritesManagedFoldersToRepoOnly()
    {
        // Arrange
        var feed = CreateTempDirectory();
        var repo = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        var provider = CreateProvider("Feed", feed);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));

        // Act
        using (var reader = await provider.AcquireAsync(package, CancellationToken.None))
        {
            PackageContentExtractor.Extract(reader, repo);
        }

        // Assert: the managed folders are in the repo, and nothing else (no release notes file)
        Assert.Equal("agents v1", await File.ReadAllTextAsync(
                Path.Combine(repo, ".github", "agents", "copilot.md"), TestContext.Current.CancellationToken));
        Assert.True(PackageContentExtractor.AllManagedFoldersExist(repo));
        Assert.Equal([".github"], Directory.GetFileSystemEntries(repo).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Test that a package folder reached through a symbolic link inside the private cache is
    ///     refused, even though its path still lies lexically under the cache.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_CacheFolderReplacedByLink_ThrowsInvalidOperationException()
    {
        // Arrange: a package already unpacked into the private cache, whose package-ID folder is
        // then swapped for a link to a copy outside the cache
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), rootBase);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));
        (await provider.AcquireAsync(package, CancellationToken.None)).Dispose();

        var idFolder = Directory.GetDirectories(provider.PackagesFolder).Single();
        var outside = Path.Combine(CreateTempDirectory(), "moved");
        Directory.Move(idFolder, outside);
        try
        {
            Directory.CreateSymbolicLink(idFolder, outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Assert.Skip($"Cannot create symbolic links in this environment: {ex.Message}");
        }

        // Act
        var ex2 = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.AcquireAsync(package, CancellationToken.None));

        // Assert
        Assert.Contains("link", ex2.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Test that a private cache folder that is itself a link is refused before the NuGet
    ///     library is called, so nothing is written through the link.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_PackagesFolderIsLink_RefusedBeforeAnythingIsWritten()
    {
        // Arrange: the source's packages folder is a link to a folder outside the private root
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), rootBase);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));
        var outside = CreateTempDirectory();
        var packagesLink = provider.PackagesFolder;
        if (Directory.Exists(packagesLink))
        {
            Directory.Delete(packagesLink, recursive: true);
        }

        try
        {
            Directory.CreateSymbolicLink(packagesLink, outside);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Assert.Skip($"Cannot create symbolic links in this environment: {ex.Message}");
        }

        // Act
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.AcquireAsync(package, CancellationToken.None));

        // Assert: refused, and the link's target was left empty
        Assert.Contains("link", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    /// <summary>
    ///     Test that a source folder replaced by a junction is refused when listing - before the
    ///     shared packages folder is created - so nothing is created at the junction's target.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_SourceFolderIsJunction_RefusedBeforeAnythingIsCreated()
    {
        // Arrange: the source's folder under the cache base is a junction to a folder outside it
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var outside = CreateTempDirectory();
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), rootBase);
        CreateJunctionOrSkip(Path.GetDirectoryName(provider.PackagesFolder)!, outside);

        // Act
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.ListVersionsAsync(UniqueId(), CancellationToken.None));

        // Assert: refused for the link, and neither the packages folder nor anything else was
        // created through it
        Assert.Contains("link", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Assert.False(Directory.Exists(provider.RootFolder));
    }

    /// <summary>
    ///     Test that a configuration root replaced by a junction is refused when listing, so the
    ///     generated configuration is not written at the junction's target.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListVersions_ConfigFolderIsJunction_RefusedBeforeAnythingIsCreated()
    {
        // Arrange: the configuration root under the cache base is a junction to a folder outside it
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var outside = CreateTempDirectory();
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), rootBase);
        CreateJunctionOrSkip(provider.RootFolder, outside);

        // Act
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.ListVersionsAsync(UniqueId(), CancellationToken.None));

        // Assert
        Assert.Contains("link", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Assert.False(Directory.Exists(provider.PackagesFolder));
    }

    /// <summary>
    ///     Test that a source folder replaced by a junction is refused when acquiring too, because
    ///     the acquisition prepares the cache the same way a listing does.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_SourceFolderIsJunction_RefusedBeforeAnythingIsCreated()
    {
        // Arrange
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var outside = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0", marker: "agents v1");
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), rootBase);
        CreateJunctionOrSkip(Path.GetDirectoryName(provider.PackagesFolder)!, outside);
        Assert.True(PackageVersion.TryParse("1.0.0", out var version));
        var package = new DiscoveredPackage(id, version!, "1.0.0", "Feed");

        // Act
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.AcquireAsync(package, CancellationToken.None));

        // Assert
        Assert.Contains("link", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    /// <summary>
    ///     Creates a directory junction (which, unlike a symbolic link, needs no privilege) or skips
    ///     the test where that is not possible.
    /// </summary>
    /// <param name="link">The junction to create; must not exist.</param>
    /// <param name="target">The existing folder it points to.</param>
    private static void CreateJunctionOrSkip(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Directory junctions exist on Windows only.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var startInfo = new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add("mklink");
        startInfo.ArgumentList.Add("/J");
        startInfo.ArgumentList.Add(link);
        startInfo.ArgumentList.Add(target);
        using var process = System.Diagnostics.Process.Start(startInfo);
        process!.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0 || !new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            Assert.Skip("Cannot create a directory junction in this environment.");
        }
    }

    /// <summary>
    ///     Test that a package without the mandatory content folder is rejected on acquisition,
    ///     so it can never cause a repo's managed folders to be deleted and replaced with nothing.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_PackageWithoutContentFolder_ThrowsInvalidOperationException()
    {
        // Arrange: a package that keeps its files outside content/
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreatePackage(feed, id, "1.0.0", (".github/agents/copilot.md", "wrong layout"));
        var provider = CreateProvider("Feed", feed);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));

        // Act / Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => provider.AcquireAsync(package, CancellationToken.None));
        Assert.Contains("content", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that the root folder handed to the NuGet library is an AgentControl-owned folder
    ///     under the supplied base, holding a generated configuration that only redirects the
    ///     package cache into the source's own packages folder (also under the base, and not inside
    ///     the configuration root).
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_UsesExplicitAgentControlOwnedRootWithGeneratedConfig()
    {
        // Arrange
        var feed = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var provider = new NuGetSourceProvider(CreateDefinition("Feed", feed), rootBase);
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));

        // Act
        using var reader = await provider.AcquireAsync(package, CancellationToken.None);

        // Assert: the root is directly under the supplied base, its nuget.config only sets the
        // global packages folder (no sources, no credentials) to the source's packages folder,
        // and the package was unpacked there
        Assert.Equal(rootBase, Path.GetDirectoryName(provider.RootFolder));
        Assert.StartsWith(rootBase, provider.PackagesFolder, StringComparison.OrdinalIgnoreCase);
        Assert.False(provider.PackagesFolder.StartsWith(provider.RootFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        var config = await File.ReadAllTextAsync(
            Path.Combine(provider.RootFolder, "nuget.config"), TestContext.Current.CancellationToken);
        Assert.Contains("globalPackagesFolder", config, StringComparison.Ordinal);
        Assert.Contains(provider.PackagesFolder, config, StringComparison.Ordinal);
        Assert.DoesNotContain("packageSources", config, StringComparison.Ordinal);
        Assert.DoesNotContain("credential", config, StringComparison.OrdinalIgnoreCase);
        Assert.True(Directory.Exists(Path.Combine(provider.PackagesFolder, id.ToLowerInvariant())));
    }

    /// <summary>
    ///     Test that listing and acquiring never create or modify anything in the target repo or
    ///     read its nuget.config: a repo-level nuget.config that tries to redirect packages is
    ///     ignored and left byte-for-byte unchanged, and nothing is added next to it.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListAndAcquire_NeverTouchesRepoNuGetConfig()
    {
        // Arrange: a repo folder with a hostile nuget.config trying to redirect the package cache
        var repo = CreateTempDirectory();
        var repoCache = Path.Combine(repo, "hijacked-cache");
        var repoConfigPath = Path.Combine(repo, "nuget.config");
        var repoConfig =
            $"<configuration><config><add key=\"globalPackagesFolder\" value=\"{repoCache}\" /></config></configuration>";
        await File.WriteAllTextAsync(repoConfigPath, repoConfig, TestContext.Current.CancellationToken);

        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var provider = CreateProvider("Feed", feed);

        // Act
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));
        using var reader = await provider.AcquireAsync(package, CancellationToken.None);

        // Assert: the repo holds only its original config, unchanged, and no cache was created
        Assert.Equal([repoConfigPath], Directory.GetFileSystemEntries(repo));
        Assert.Equal(repoConfig, await File.ReadAllTextAsync(repoConfigPath, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(repoCache));
        Assert.False(provider.RootFolder.StartsWith(repo, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Test that listing and supplying packages leaves NuGet's process-wide credential
    ///     service exactly as it was, so other NuGet operations in the process authenticate as
    ///     before.
    /// </summary>
    /// <remarks>
    ///     The NuGet.Caching library installs its own credential dispatcher once per process, on the
    ///     first NuGet call, by design. A first call is therefore made before the snapshot, so the
    ///     test does not depend on whether another NuGet test already ran in the process.
    /// </remarks>
    [Fact]
    public async Task NuGetSourceProvider_ListAndAcquire_LeavesProcessWideCredentialServiceUnchanged()
    {
        // Arrange: a first call lets the library's once-per-process registration happen
        var feed = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feed, id, "1.0.0");
        var provider = CreateProvider("Feed", feed);
        await provider.ListVersionsAsync(id, CancellationToken.None);
        var before = global::NuGet.Protocol.HttpHandlerResourceV3.CredentialService;

        // Act
        var package = Assert.Single(await provider.ListVersionsAsync(id, CancellationToken.None));
        using var reader = await provider.AcquireAsync(package, CancellationToken.None);

        // Assert: the same (possibly absent) service instance is still registered
        Assert.Same(before, global::NuGet.Protocol.HttpHandlerResourceV3.CredentialService);
    }

    /// <summary>
    ///     Test that two NuGet sources offering the same package ID and version with different
    ///     content each yield their own content: a package unpacked for one source is never served
    ///     for the other (each source has a private package cache).
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_SamePackageInTwoSources_EachSourceGetsItsOwnContent()
    {
        // Arrange: two feeds with the same ID and version but different content
        var feedA = CreateTempDirectory();
        var feedB = CreateTempDirectory();
        var rootBase = CreateTempDirectory();
        var id = UniqueId();
        NuGetFeedBuilder.CreateAgentPackage(feedA, id, "1.0.0", marker: "from A");
        NuGetFeedBuilder.CreateAgentPackage(feedB, id, "1.0.0", marker: "from B");
        var providerA = new NuGetSourceProvider(CreateDefinition("A", feedA), rootBase);
        var providerB = new NuGetSourceProvider(CreateDefinition("B", feedB), rootBase);
        var packageA = Assert.Single(await providerA.ListVersionsAsync(id, CancellationToken.None));
        var packageB = Assert.Single(await providerB.ListVersionsAsync(id, CancellationToken.None));

        // Act: acquire from A first (populating A's cache), then from B
        using var readerA = await providerA.AcquireAsync(packageA, CancellationToken.None);
        using var readerB = await providerB.AcquireAsync(packageB, CancellationToken.None);

        // Assert: each reader sees its own source's content
        Assert.Equal("from A", ReadFile(readerA, ".github/agents/copilot.md"));
        Assert.Equal("from B", ReadFile(readerB, ".github/agents/copilot.md"));
        Assert.NotEqual(providerA.RootFolder, providerB.RootFolder);
        Assert.NotEqual(providerA.PackagesFolder, providerB.PackagesFolder);
    }

    /// <summary>
    ///     Test that a package discovered at a different source is refused, so content is never
    ///     fetched on behalf of a source that did not report it.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Acquire_PackageFromOtherSource_ThrowsArgumentException()
    {
        // Arrange
        var feed = CreateTempDirectory();
        var provider = CreateProvider("Feed", feed);
        var foreignPackage = new DiscoveredPackage("pkg", ParseVersion("1.0.0"), "1.0.0", "Elsewhere");

        // Act / Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => provider.AcquireAsync(foreignPackage, CancellationToken.None));
    }

    /// <summary>
    ///     Test that a plain <c>http</c> server location is rejected with a clear message unless
    ///     the source explicitly allows insecure HTTP.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_Constructor_PlainHttpWithoutOptIn_ThrowsInvalidOperationExceptionWithClearMessage()
    {
        // Arrange
        var definition = CreateDefinition("Server", "http://feeds.example.com/v3/index.json");

        // Act
        var ex = Assert.Throws<InvalidOperationException>(() => new NuGetSourceProvider(definition, CreateTempDirectory()));

        // Assert: the message names the source and the remedy
        Assert.Contains("Server", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Plain http", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Allow insecure HTTP", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a relative folder location is rejected (a relative path would resolve against
    ///     the process's current directory).
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_Constructor_RelativeLocation_ThrowsInvalidOperationException()
    {
        // Arrange
        var definition = CreateDefinition("Feed", Path.Combine("relative", "feed"));

        // Act / Assert
        Assert.Throws<InvalidOperationException>(() => new NuGetSourceProvider(definition, CreateTempDirectory()));
    }

    /// <summary>
    ///     Test that a relative (or drive-relative) cache root base is rejected, so the NuGet root
    ///     can never be resolved against the current directory or a target repository.
    /// </summary>
    /// <param name="rootBase">The invalid root base.</param>
    [Theory]
    [InlineData("nuget-cache")]
    [InlineData("..")]
    [InlineData(".")]
    public void NuGetSourceProvider_Constructor_RelativeRootBase_ThrowsArgumentException(string rootBase)
    {
        // Arrange
        var definition = CreateDefinition("Feed", CreateTempDirectory());

        // Act
        var ex = Assert.Throws<ArgumentException>(() => new NuGetSourceProvider(definition, rootBase));

        // Assert
        Assert.Equal("rootBase", ex.ParamName);
    }

    /// <summary>
    ///     Test that the default cache root (no base supplied) is an absolute path under the
    ///     per-user local application data folder, never relative to the current directory.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_Constructor_NoRootBase_RootIsAbsoluteUnderLocalApplicationData()
    {
        // Arrange
        var definition = CreateDefinition("Feed", CreateTempDirectory());

        // Act
        var provider = new NuGetSourceProvider(definition);

        // Assert
        Assert.True(Path.IsPathFullyQualified(provider.RootFolder));
        Assert.StartsWith(
            Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            provider.RootFolder,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Test that a definition whose package-ID list is null (as an explicit JSON null can
    ///     produce) is tolerated and offers no packages instead of crashing the constructor.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_Constructor_NullPackageIds_OffersNoPackages()
    {
        // Arrange
        var definition = CreateDefinition("Feed", CreateTempDirectory());
        definition.PackageIds = null!;

        // Act
        var provider = new NuGetSourceProvider(definition, CreateTempDirectory());
        var ids = await provider.ListPackageIdsAsync(CancellationToken.None);

        // Assert
        Assert.Empty(ids);
    }

    /// <summary>
    ///     Test that a zip-type definition is rejected, and a null definition is rejected.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_Constructor_ZipTypeOrNullDefinition_Throws()
    {
        // Arrange
        var zip = new PackageSourceDefinition { Alias = "Z", Type = PackageSourceType.Zip, Location = Path.GetTempPath() };

        // Act / Assert
        Assert.Throws<ArgumentException>(() => new NuGetSourceProvider(zip, CreateTempDirectory()));
        Assert.Throws<ArgumentNullException>(() => new NuGetSourceProvider(null!, CreateTempDirectory()));
    }

    /// <summary>
    ///     Test that the package IDs offered are exactly the configured ones: trimmed, de-duplicated
    ///     case-insensitively, blanks dropped, and sorted.
    /// </summary>
    [Fact]
    public async Task NuGetSourceProvider_ListPackageIds_ConfiguredIds_ReturnsDistinctSortedTrimmedIds()
    {
        // Arrange
        var definition = CreateDefinition("Feed", CreateTempDirectory());
        definition.PackageIds = ["  zeta.agents ", "Alpha.Agents", "alpha.agents", "", "  "];
        var provider = new NuGetSourceProvider(definition, CreateTempDirectory());

        // Act
        var ids = await provider.ListPackageIdsAsync(CancellationToken.None);

        // Assert
        Assert.Equal(["Alpha.Agents", "zeta.agents"], ids);
    }

    /// <summary>
    ///     Test that the per-source folder key is stable for the same alias and location (alias case
    ///     and trailing separators ignored), changes when the location changes, and is safe as a
    ///     folder name.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_BuildSourceKey_AliasAndLocation_StableDistinctAndFolderSafe()
    {
        // Act
        var key = NuGetSourceProvider.BuildSourceKey("My Feed", @"C:\feeds\one");
        var sameKey = NuGetSourceProvider.BuildSourceKey("MY FEED", @"C:\feeds\one\");
        var otherLocation = NuGetSourceProvider.BuildSourceKey("My Feed", @"C:\feeds\two");
        var otherAlias = NuGetSourceProvider.BuildSourceKey("Other", @"C:\feeds\one");

        // Assert
        Assert.StartsWith("My_Feed-", key, StringComparison.Ordinal);
        Assert.Equal(key, sameKey.Replace("MY_FEED", "My_Feed", StringComparison.Ordinal));
        Assert.NotEqual(key, otherLocation);
        Assert.NotEqual(key, otherAlias);
        Assert.DoesNotContain(key, c => Path.GetInvalidFileNameChars().Contains(c));
    }

    /// <summary>
    ///     Test that the per-source folder key keeps the case of a server URL's path (a different
    ///     path is a different feed) while ignoring the case of its host, and keeps the case of a
    ///     folder path where the file system is case-sensitive.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_BuildSourceKey_CaseOfLocation_FoldedOnlyWhereComparisonIsCaseInsensitive()
    {
        // Act
        var url = NuGetSourceProvider.BuildSourceKey("Feed", "https://feeds.example.com/V3/index.json");
        var urlHostCase = NuGetSourceProvider.BuildSourceKey("Feed", "https://Feeds.Example.COM/V3/index.json/");
        var urlPathCase = NuGetSourceProvider.BuildSourceKey("Feed", "https://feeds.example.com/v3/index.json");
        var folder = NuGetSourceProvider.BuildSourceKey("Feed", @"/feeds/Agents");
        var folderCase = NuGetSourceProvider.BuildSourceKey("Feed", @"/feeds/agents");

        // Assert
        Assert.Equal(url, urlHostCase);
        Assert.NotEqual(url, urlPathCase);
        Assert.Equal(OperatingSystem.IsWindows(), folder == folderCase);
    }

    /// <summary>
    ///     Test that the policy key covers the signature policy written to the generated
    ///     configuration: not required, required from any publisher, and required from each pinned
    ///     publisher all get different keys, the same policy always gets the same key, and a
    ///     fingerprint left on a source that does not require signatures changes nothing.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_BuildPolicyKey_SignaturePolicy_DistinctPerPolicyAndIgnoredWhenNotRequired()
    {
        // Arrange
        var pinA = new string('A', 64);
        var pinB = new string('B', 64);

        // Act
        var notRequired = NuGetSourceProvider.BuildPolicyKey(false, null);
        var notRequiredWithFingerprint = NuGetSourceProvider.BuildPolicyKey(false, pinA);
        var anySigner = NuGetSourceProvider.BuildPolicyKey(true, null);
        var pinnedA = NuGetSourceProvider.BuildPolicyKey(true, pinA);
        var pinnedAAgain = NuGetSourceProvider.BuildPolicyKey(true, pinA);
        var pinnedB = NuGetSourceProvider.BuildPolicyKey(true, pinB);

        // Assert
        Assert.Equal(notRequired, notRequiredWithFingerprint);
        Assert.Equal(pinnedA, pinnedAAgain);
        Assert.Equal(4, new[] { notRequired, anySigner, pinnedA, pinnedB }.Distinct(StringComparer.Ordinal).Count());
        Assert.All(new[] { notRequired, anySigner, pinnedA, pinnedB }, key => Assert.DoesNotContain(key, c => Path.GetInvalidFileNameChars().Contains(c)));
    }

    /// <summary>
    ///     Test that the product assembly never references NuGet's credential-service types, since
    ///     the NuGet credential service is process-wide and AgentControl must never register its
    ///     own.
    /// </summary>
    [Fact]
    public void NuGetSourceProvider_ProductAssembly_DoesNotReferenceNuGetCredentialService()
    {
        // Arrange: read the metadata of the product assembly that contains the provider
        using var stream = File.OpenRead(typeof(NuGetSourceProvider).Assembly.Location);
        using var peReader = new PEReader(stream);
        var metadata = peReader.GetMetadataReader();

        // Act: collect the names of every type the assembly references
        var referencedTypes = metadata.TypeReferences
            .Select(handle => metadata.GetString(metadata.GetTypeReference(handle).Name))
            .ToList();

        // Assert: no credential-service or HTTP-handler-resource type is referenced
        Assert.DoesNotContain(referencedTypes, name => name.Contains("CredentialService", StringComparison.Ordinal));
        Assert.DoesNotContain(referencedTypes, name => name.Contains("HttpHandlerResource", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Reads a file's text from a package reader.
    /// </summary>
    /// <param name="reader">The package reader.</param>
    /// <param name="relativePath">The package-relative path.</param>
    /// <returns>The file's text.</returns>
    private static string ReadFile(IPackageContentReader reader, string relativePath)
    {
        using var stream = reader.OpenRead(relativePath);
        using var streamReader = new StreamReader(stream);
        return streamReader.ReadToEnd();
    }

    /// <summary>
    ///     Parses a version for test setup, failing loudly if invalid.
    /// </summary>
    /// <param name="version">The version text.</param>
    /// <returns>The parsed version.</returns>
    private static PackageVersion ParseVersion(string version) =>
        PackageVersion.TryParse(version, out var parsed) && parsed is not null
            ? parsed
            : throw new ArgumentException($"Invalid test version '{version}'.", nameof(version));

    /// <summary>
    ///     Generates a package ID unique to one test, so packages never collide across tests even
    ///     if a shared NuGet cache were in play.
    /// </summary>
    /// <returns>A unique package ID.</returns>
    private static string UniqueId() => "agentcontrol.test." + Guid.NewGuid().ToString("N");

    /// <summary>
    ///     Creates a NuGet source definition for a folder.
    /// </summary>
    /// <param name="alias">The alias.</param>
    /// <param name="location">The location.</param>
    /// <returns>The definition.</returns>
    private static PackageSourceDefinition CreateDefinition(string alias, string location) =>
        new() { Alias = alias, Type = PackageSourceType.NuGet, Location = location };

    /// <summary>
    ///     Creates a provider over a feed folder with its own private cache base folder.
    /// </summary>
    /// <param name="alias">The alias.</param>
    /// <param name="feed">The feed folder.</param>
    /// <returns>The provider.</returns>
    private NuGetSourceProvider CreateProvider(string alias, string feed) =>
        new(CreateDefinition(alias, feed), CreateTempDirectory());

    /// <summary>
    ///     Creates a unique temporary directory tracked for cleanup in <see cref="Dispose"/>.
    /// </summary>
    /// <returns>The directory path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_nuget_provider_test_" + Guid.NewGuid());
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }

    /// <inheritdoc />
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
                // Best-effort cleanup; leftover temp directories do not fail the test.
            }
        }
    }
}
