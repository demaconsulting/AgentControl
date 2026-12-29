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

using System.Text.Json.Nodes;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Utilities;

namespace DemaConsulting.AgentControl.Tests.Settings;

/// <summary>
///     Unit tests for <see cref="SettingsStore"/>.
/// </summary>
public class SettingsStoreTests
{
    /// <summary>
    ///     Test that settings round-trip through save and load with all fields preserved.
    /// </summary>
    [Fact]
    public void SettingsStore_SaveThenLoad_RoundTripsAllFields()
    {
        // Arrange: a temp config directory and a fully populated settings instance
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                Sources =
                [
                    new PackageSourceDefinition
                    {
                        Alias = "Default",
                        Type = PackageSourceType.Zip,
                        Location = @"\\shared\agent-packages"
                    },
                    new PackageSourceDefinition
                    {
                        Alias = "Feed",
                        Type = PackageSourceType.NuGet,
                        Location = @"\\shared\feed",
                        PackageIds = ["contoso.agents", "contoso.extras"],
                        AllowInsecureHttp = true,
                        RequireSignedPackages = true,
                        SignerFingerprint = "AB12"
                    }
                ],
                GitExecutablePath = @"C:\tools\git.exe",
                LaunchProfiles = LaunchProfileTestData.CustomCommand("my-custom-tool --flag"),
                DefaultLaunchProfileId = "only",
                ShellPreference = "pwsh",
                RecentRepos =
                [
                    new RecentRepo
                    {
                        Path = @"C:\repos\example",
                        PinnedPackageName = "contoso-agents",
                        PinnedPackageVersion = "1.2.3",
                        PinnedSource = "Feed"
                    }
                ]
            };

            // Act: save then reload from the same directory
            SettingsStore.Save(settings, configDir);
            var loaded = SettingsStore.Load(configDir);

            // Assert: every field round-trips exactly
            Assert.Equal(2, loaded.Sources.Count);
            Assert.Equal("Default", loaded.Sources[0].Alias);
            Assert.Equal(PackageSourceType.Zip, loaded.Sources[0].Type);
            Assert.Equal(@"\\shared\agent-packages", loaded.Sources[0].Location);
            Assert.Equal("Feed", loaded.Sources[1].Alias);
            Assert.Equal(PackageSourceType.NuGet, loaded.Sources[1].Type);
            Assert.Equal(@"\\shared\feed", loaded.Sources[1].Location);
            Assert.Equal(["contoso.agents", "contoso.extras"], loaded.Sources[1].PackageIds);
            Assert.True(loaded.Sources[1].AllowInsecureHttp);
            Assert.True(loaded.Sources[1].RequireSignedPackages);
            Assert.Equal("AB12", loaded.Sources[1].SignerFingerprint);
            Assert.Null(loaded.PackageSourcePath);
            Assert.Equal(settings.GitExecutablePath, loaded.GitExecutablePath);
            Assert.Equal("my-custom-tool --flag", Assert.Single(loaded.LaunchProfiles).CustomCommand);
            Assert.Equal("only", loaded.DefaultLaunchProfileId);
            Assert.Equal(settings.ShellPreference, loaded.ShellPreference);
            var loadedRepo = Assert.Single(loaded.RecentRepos);
            Assert.Equal(@"C:\repos\example", loadedRepo.Path);
            Assert.Equal("contoso-agents", loadedRepo.PinnedPackageName);
            Assert.Equal("1.2.3", loadedRepo.PinnedPackageVersion);
            Assert.Equal("Feed", loadedRepo.PinnedSource);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a Git source round-trips through the settings file with its address, tag pattern,
    ///     sub-folder and single package ID, is written by name and holds no secret-like property.
    /// </summary>
    [Fact]
    public void SettingsStore_SaveThenLoad_GitSource_RoundTripsByNameWithoutSecretLikeProperties()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                Sources =
                [
                    new PackageSourceDefinition
                    {
                        Alias = "Repo",
                        Type = PackageSourceType.Git,
                        Location = "git@example.invalid:org/repo.git",
                        TagPattern = "release/{version}",
                        Subfolder = "packaging/agents",
                        PackageIds = ["contoso-agents"]
                    }
                ]
            };

            // Act
            SettingsStore.Save(settings, configDir);
            var loaded = SettingsStore.Load(configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert
            var source = Assert.Single(loaded.Sources);
            Assert.Equal(PackageSourceType.Git, source.Type);
            Assert.Equal("git@example.invalid:org/repo.git", source.Location);
            Assert.Equal("release/{version}", source.TagPattern);
            Assert.Equal("packaging/agents", source.Subfolder);
            Assert.Equal(["contoso-agents"], source.PackageIds);
            Assert.Contains("\"Type\": \"Git\"", json, StringComparison.Ordinal);
            var names = new List<string>();
            CollectPropertyNames(JsonNode.Parse(json)!, names);
            Assert.DoesNotContain(
                names,
                name => new[] { "password", "token", "secret", "credential", "key" }
                    .Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a Git source whose address embeds a credential is refused before anything is
    ///     written: the failure does not repeat the secret and the saved file is unchanged.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_GitSourceAddressWithCredential_IsRefusedWithoutChangingTheFile()
    {
        // Arrange: a saved Git source
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                Sources =
                [
                    new PackageSourceDefinition
                    {
                        Alias = "Repo",
                        Type = PackageSourceType.Git,
                        Location = "git@example.invalid:org/repo.git",
                        TagPattern = "release/{version}",
                        PackageIds = ["contoso-agents"]
                    }
                ]
            };
            SettingsStore.Save(settings, configDir);
            var before = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Act: a credential in the address stops the save
            settings.Sources[0].Location = "https://user:SentinelSecretValue@example.invalid/org/repo.git";
            var failure = Assert.Throws<InvalidOperationException>(() => SettingsStore.Save(settings, configDir));

            // Assert: the secret is not repeated and nothing new was written
            Assert.DoesNotContain("SentinelSecretValue", failure.Message, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllText(Path.Combine(configDir, "settings.json")));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that loading from a directory with no settings file returns defaults instead of
    ///     throwing.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NoSettingsFile_ReturnsDefaults()
    {
        // Arrange: an empty temp directory with no settings.json
        var configDir = CreateTempDirectory();
        try
        {
            // Act: load from the empty directory
            var loaded = SettingsStore.Load(configDir);

            // Assert: a fresh default instance is returned, not an error
            Assert.Null(loaded.PackageSourcePath);
            Assert.Equal(AgentToolKind.CopilotCli, Assert.Single(loaded.LaunchProfiles).AgentTool);
            Assert.Empty(loaded.RecentRepos);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that saving creates the configuration directory when it does not already exist.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_DirectoryDoesNotExist_CreatesDirectory()
    {
        // Arrange: a path to a directory that does not yet exist
        var parent = CreateTempDirectory();
        var configDir = Path.Combine(parent, "nested", "config");
        try
        {
            // Act: save settings to the non-existent nested directory
            SettingsStore.Save(new AppSettings(), configDir);

            // Assert: the directory and settings file were created
            Assert.True(File.Exists(Path.Combine(configDir, "settings.json")));
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    /// <summary>
    ///     Test that saving with an invalid configuration directory path throws
    ///     InvalidOperationException rather than leaking the raw path-validation exception.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_InvalidDirectoryPath_ThrowsInvalidOperationException()
    {
        // Arrange: a configuration directory path containing a NUL character - rejected by
        // Directory.CreateDirectory on every platform since a path can never legally contain one
        var invalidConfigDir = Path.Combine(Path.GetTempPath(), "agentcontrol_invalid_\0_dir");

        // Act / Assert: the documented InvalidOperationException contract is honored instead of
        // the raw ArgumentException escaping uncaught
        Assert.Throws<InvalidOperationException>(() => SettingsStore.Save(new AppSettings(), invalidConfigDir));
    }

    /// <summary>
    ///     Test that a save made on a thread that refuses blocking calls (as the window's UI thread does
    ///     in the headless tests) is refused and recorded before anything is written, so a settings
    ///     save that slips back onto the UI thread fails the tests.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_OnGuardedThread_IsRefusedAndWritesNothing()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            // Act: save on a guarded thread
            using (BlockingCallGuard.GuardCurrentThread())
            {
                Assert.Throws<BlockingCallOnGuardedThreadException>(
                    () => SettingsStore.Save(new AppSettings { GitExecutablePath = "refused" }, configDir));
            }

            // Assert: the refusal was recorded and nothing was written
            Assert.Equal(["settings save"], BlockingCallGuard.TakeViolations());
            Assert.False(File.Exists(Path.Combine(configDir, "settings.json")));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that saving with a null settings instance throws an ArgumentNullException.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_NullSettings_ThrowsArgumentNullException()
    {
        // Act / Assert: null settings are rejected
        Assert.Throws<ArgumentNullException>(() => SettingsStore.Save(null!, CreateTempDirectory()));
    }

    /// <summary>
    ///     Test that the default configuration directory is rooted under the special
    ///     ApplicationData folder and named "AgentControl".
    /// </summary>
    [Fact]
    public void SettingsStore_GetDefaultConfigDirectory_ReturnsPathUnderApplicationData()
    {
        // Act: read the default configuration directory
        var directory = SettingsStore.GetDefaultConfigDirectory();

        // Assert: it is nested under ApplicationData and named "AgentControl"
        var expectedRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Assert.StartsWith(expectedRoot, directory, StringComparison.Ordinal);
        Assert.EndsWith("AgentControl", directory, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Test that a settings file written before multiple sources existed (only the legacy
    ///     PackageSourcePath) loads with that path migrated to a Default zip source.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_LegacyPackageSourcePath_MigratesToDefaultZipSource()
    {
        // Arrange: a legacy settings file with only the single-path field
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                """{ "PackageSourcePath": "\\\\shared\\agent-packages", "AgentTool": 0 }""");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert: the path became the Default zip source and the legacy field is cleared
            var source = Assert.Single(loaded.Sources);
            Assert.Equal("Default", source.Alias);
            Assert.Equal(PackageSourceType.Zip, source.Type);
            Assert.Equal(@"\\shared\agent-packages", source.Location);
            Assert.Null(loaded.PackageSourcePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that explicit JSON nulls for the source list, recent-repos list and a source's
    ///     package IDs load as empty collections instead of crashing migration or startup.
    /// </summary>
    /// <param name="json">A settings file containing an explicit null.</param>
    [Theory]
    [InlineData("""{ "Sources": null }""")]
    [InlineData("""{ "Sources": null, "PackageSourcePath": "C:\\legacy" }""")]
    [InlineData("""{ "RecentRepos": null }""")]
    [InlineData("""{ "Sources": [ { "Alias": "Feed", "Type": "NuGet", "Location": "C:\\feed", "PackageIds": null } ] }""")]
    [InlineData("""{ "Sources": [ null ], "RecentRepos": [ null ] }""")]
    [InlineData("""{ "Sources": [ { "Alias": null, "Location": null, "PackageIds": [ null ] } ] }""")]
    public void SettingsStore_Load_ExplicitJsonNulls_NormalizedToEmptyCollections(string json)
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(configDir, "settings.json"), json);

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert: no null collection survives, and the effective sources and a save work
            Assert.NotNull(loaded.Sources);
            Assert.NotNull(loaded.RecentRepos);
            Assert.All(loaded.Sources, source =>
            {
                Assert.NotNull(source.PackageIds);
                Assert.NotNull(source.Alias);
                Assert.NotNull(source.Location);
                Assert.DoesNotContain(null!, source.PackageIds);
            });
            _ = loaded.GetEffectiveSources();
            SettingsStore.Save(loaded, configDir);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a null source list still migrates the legacy path, exactly as a missing one
    ///     does.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NullSourcesWithLegacyPath_MigratesToDefaultZipSource()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                """{ "Sources": null, "PackageSourcePath": "C:\\legacy" }""");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var source = Assert.Single(loaded.Sources);
            Assert.Equal("Default", source.Alias);
            Assert.Equal(@"C:\legacy", source.Location);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that when a settings file has both a Sources list and a legacy path, the Sources
    ///     list wins and the legacy path is ignored (not added as another source).
    /// </summary>
    [Fact]
    public void SettingsStore_Load_SourcesAndLegacyPath_SourcesWin()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                """{ "PackageSourcePath": "C:\\legacy", "Sources": [ { "Alias": "Mine", "Type": "Zip", "Location": "C:\\mine" } ] }""");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var source = Assert.Single(loaded.Sources);
            Assert.Equal("Mine", source.Alias);
            Assert.Null(loaded.PackageSourcePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that saving settings that only carry the legacy path writes it as a Sources entry
    ///     and never writes the legacy field, without altering the in-memory settings.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_LegacyPackageSourcePath_WritesSourcesNotLegacyField()
    {
        // Arrange: in-memory settings seeded the legacy way
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings { PackageSourcePath = @"D:\packages" };

            // Act
            SettingsStore.Save(settings, configDir);
            var json = JsonNode.Parse(File.ReadAllText(Path.Combine(configDir, "settings.json")))!.AsObject();

            // Assert: Sources holds the Default zip source, the legacy field is absent, and the
            // caller's instance is untouched
            Assert.False(json.ContainsKey("PackageSourcePath"));
            var source = Assert.Single(json["Sources"]!.AsArray())!.AsObject();
            Assert.Equal("Default", (string?)source["Alias"]);
            Assert.Equal("Zip", (string?)source["Type"]);
            Assert.Equal(@"D:\packages", (string?)source["Location"]);
            Assert.Equal(@"D:\packages", settings.PackageSourcePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the persisted settings JSON never contains a property that could hold a
    ///     secret, even for a fully populated NuGet source.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_FullyPopulatedSources_JsonContainsNoSecretLikeProperties()
    {
        // Arrange: a NuGet server source with every option populated
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                Sources =
                [
                    new PackageSourceDefinition
                    {
                        Alias = "Server",
                        Type = PackageSourceType.NuGet,
                        Location = "https://feeds.example.com/v3/index.json",
                        PackageIds = ["contoso.agents"],
                        AllowInsecureHttp = false,
                        RequireSignedPackages = true,
                        SignerFingerprint = "ABCDEF"
                    }
                ]
            };

            // Act
            SettingsStore.Save(settings, configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: no property name suggests a stored credential
            string[] secretMarkers = ["password", "passwd", "secret", "token", "credential", "key", "pat"];
            var propertyNames = new List<string>();
            CollectPropertyNames(JsonNode.Parse(json)!, propertyNames);
            Assert.All(
                propertyNames,
                name => Assert.DoesNotContain(
                    secretMarkers, marker => string.Equals(name, marker, StringComparison.OrdinalIgnoreCase) ||
                                             (marker.Length > 3 && name.Contains(marker, StringComparison.OrdinalIgnoreCase))));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that settings holding a source location with an embedded credential are refused:
    ///     nothing is written, so the sentinel password can never appear in the settings file.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_SourceLocationWithEmbeddedCredential_ThrowsAndWritesNothing()
    {
        // Arrange: a NuGet server source whose location embeds a sentinel password
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                Sources =
                [
                    new PackageSourceDefinition
                    {
                        Alias = "Server",
                        Type = PackageSourceType.NuGet,
                        Location = "https://user:SentinelSecretValue@feeds.example.com/v3/index.json"
                    }
                ]
            };

            // Act
            var ex = Assert.Throws<InvalidOperationException>(() => SettingsStore.Save(settings, configDir));

            // Assert: refused without leaking the secret, and no settings file (or temp file) exists
            Assert.DoesNotContain("SentinelSecretValue", ex.Message, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(configDir));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a legacy single package path embedding a credential is refused on save too,
    ///     so the migration path cannot write a secret either.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_LegacyPackageSourcePathWithEmbeddedCredential_ThrowsAndWritesNothing()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings { PackageSourcePath = "https://user:SentinelSecretValue@host/feed" };

            // Act / Assert
            Assert.Throws<InvalidOperationException>(() => SettingsStore.Save(settings, configDir));
            Assert.Empty(Directory.GetFiles(configDir));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a save replaces the settings file atomically: afterwards only the settings
    ///     file exists (no temporary file is left behind) and it holds the latest content.
    /// </summary>
    [Fact]
    public void SettingsStore_Save_RepeatedSaves_LeavesOnlySettingsFileWithLatestContent()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            SettingsStore.Save(new AppSettings { GitExecutablePath = "first" }, configDir);

            // Act: overwrite with new content
            SettingsStore.Save(new AppSettings { GitExecutablePath = "second" }, configDir);

            // Assert: exactly one file, with the second value
            var file = Assert.Single(Directory.GetFiles(configDir));
            Assert.Equal("settings.json", Path.GetFileName(file));
            Assert.Equal("second", SettingsStore.Load(configDir).GitExecutablePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Recursively collects every JSON property name in a node.
    /// </summary>
    /// <param name="node">The node to walk.</param>
    /// <param name="names">Receives the property names.</param>
    private static void CollectPropertyNames(JsonNode node, List<string> names)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj)
                {
                    names.Add(name);
                    if (child is not null)
                    {
                        CollectPropertyNames(child, names);
                    }
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (child is not null)
                    {
                        CollectPropertyNames(child, names);
                    }
                }

                break;
        }
    }

    /// <summary>
    ///     Test that a settings file written before themes existed (no theme value) loads as
    ///     "follow the system", and so does a brand-new settings instance.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NoThemeValue_DefaultsToSystem()
    {
        // Arrange: an old settings file without a Theme value
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(configDir, "settings.json"), """{ "GitExecutablePath": "git" }""");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Equal(ThemePreference.System, loaded.Theme);
            Assert.Equal(ThemePreference.System, new AppSettings().Theme);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that every theme choice round-trips through save and load, and is written by name.
    /// </summary>
    /// <param name="preferenceName">The name of the theme to save.</param>
    [Theory]
    [InlineData("System")]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void SettingsStore_SaveThenLoad_Theme_RoundTripsByName(string preferenceName)
    {
        // Arrange
        var preference = Enum.Parse<ThemePreference>(preferenceName);
        var configDir = CreateTempDirectory();
        try
        {
            // Act
            SettingsStore.Save(new AppSettings { Theme = preference }, configDir);
            var loaded = SettingsStore.Load(configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: the value is kept, and the file is readable (the name, not a number)
            Assert.Equal(preference, loaded.Theme);
            Assert.Contains($"\"Theme\": \"{preference}\"", json, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a theme value this version does not know - a typo, a number out of range, a
    ///     value of the wrong JSON type or null - falls back to "follow the system" instead of
    ///     failing the load, while a case difference is forgiven.
    /// </summary>
    /// <param name="themeJson">The JSON text of the Theme value.</param>
    /// <param name="expectedName">The name of the theme the load must report.</param>
    [Theory]
    [InlineData("\"Purple\"", "System")]
    [InlineData("\"\"", "System")]
    [InlineData("99", "System")]
    [InlineData("-1", "System")]
    [InlineData("null", "System")]
    [InlineData("true", "System")]
    [InlineData("{ \"nested\": [1, 2] }", "System")]
    [InlineData("[ \"Dark\" ]", "System")]
    [InlineData("\"dark\"", "Dark")]
    [InlineData("\"LIGHT\"", "Light")]
    [InlineData("2", "Dark")]
    public void SettingsStore_Load_UnknownOrInvalidTheme_FallsBackToSystem(string themeJson, string expectedName)
    {
        // Arrange: a settings file whose Theme value may be anything, followed by another value
        // that must still be read (proves the reader stays positioned correctly)
        var expected = Enum.Parse<ThemePreference>(expectedName);
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"Theme\": " + themeJson + ", \"GitExecutablePath\": \"git-after\" }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Equal(expected, loaded.Theme);
            Assert.Equal("git-after", loaded.GitExecutablePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file written before the keep-shell-open choice existed (no value)
    ///     loads as "keep the shell open", and so does a brand-new settings instance.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NoKeepShellOpenValue_DefaultsToOn()
    {
        // Arrange: an old settings file without a KeepShellOpen value
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(configDir, "settings.json"), """{ "GitExecutablePath": "git" }""");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.True(loaded.KeepShellOpen);
            Assert.True(new AppSettings().KeepShellOpen);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that both keep-shell-open choices round-trip through save and load, and are
    ///     written as a JSON boolean.
    /// </summary>
    /// <param name="keepShellOpen">The choice to save.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SettingsStore_SaveThenLoad_KeepShellOpen_RoundTrips(bool keepShellOpen)
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            // Act
            SettingsStore.Save(new AppSettings { KeepShellOpen = keepShellOpen }, configDir);
            var loaded = SettingsStore.Load(configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: the value is kept, and the file holds a boolean
            Assert.Equal(keepShellOpen, loaded.KeepShellOpen);
            Assert.Contains(
                $"\"KeepShellOpen\": {(keepShellOpen ? "true" : "false")}", json, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a keep-shell-open value that is not a boolean - null, a string, a number, an
    ///     array or an object - reads as "keep the shell open" instead of failing the load, and
    ///     that the value after it is still read.
    /// </summary>
    /// <param name="valueJson">The JSON text of the KeepShellOpen value.</param>
    [Theory]
    [InlineData("null")]
    [InlineData("\"no\"")]
    [InlineData("0")]
    [InlineData("[]")]
    [InlineData("{ \"a\": 1 }")]
    public void SettingsStore_Load_InvalidKeepShellOpenValue_ReadsAsOn(string valueJson)
    {
        // Arrange: a settings file whose KeepShellOpen value may be anything, followed by another
        // value that must still be read (proves the reader stays positioned correctly)
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"KeepShellOpen\": " + valueJson + ", \"GitExecutablePath\": \"git-after\" }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.True(loaded.KeepShellOpen);
            Assert.Equal("git-after", loaded.GitExecutablePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the release-check choices - the switch, the last check time, the skipped version and
    ///     the reminder - round-trip through save and load.
    /// </summary>
    [Fact]
    public void SettingsStore_SaveThenLoad_UpdateCheckChoices_RoundTrip()
    {
        // Arrange: every release-check choice set
        var configDir = CreateTempDirectory();
        var lastCheck = new DateTimeOffset(2027, 3, 15, 9, 30, 0, TimeSpan.FromHours(-5));
        var remindAfter = new DateTimeOffset(2027, 4, 15, 9, 30, 0, TimeSpan.Zero);
        try
        {
            // Act
            SettingsStore.Save(
                new AppSettings
                {
                    CheckForUpdates = false,
                    LastUpdateCheck = lastCheck,
                    SkippedUpdateVersion = "1.3.0",
                    UpdateRemindAfter = remindAfter
                },
                configDir);
            var loaded = SettingsStore.Load(configDir);

            // Assert: every value is kept
            Assert.False(loaded.CheckForUpdates);
            Assert.Equal(lastCheck, loaded.LastUpdateCheck);
            Assert.Equal("1.3.0", loaded.SkippedUpdateVersion);
            Assert.Equal(remindAfter, loaded.UpdateRemindAfter);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file without release-check values (an older version's) loads with
    ///     checking on, no check made, nothing skipped and no reminder, and that those unset values are
    ///     not written.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NoUpdateCheckValues_ChecksOnAndNoChoices()
    {
        // Arrange: an old settings file without the values
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(configDir, "settings.json"), """{ "GitExecutablePath": "git" }""");

            // Act
            var loaded = SettingsStore.Load(configDir);
            SettingsStore.Save(loaded, configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: the defaults, and only the switch written
            Assert.True(loaded.CheckForUpdates);
            Assert.Null(loaded.LastUpdateCheck);
            Assert.Null(loaded.SkippedUpdateVersion);
            Assert.Null(loaded.UpdateRemindAfter);
            Assert.Contains("\"CheckForUpdates\": true", json, StringComparison.Ordinal);
            Assert.DoesNotContain("LastUpdateCheck", json, StringComparison.Ordinal);
            Assert.DoesNotContain("SkippedUpdateVersion", json, StringComparison.Ordinal);
            Assert.DoesNotContain("UpdateRemindAfter", json, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that damaged release-check values are repaired on load instead of failing it: a switch
    ///     that is not a boolean reads as on, dates that are not dates read as none, and a skipped version
    ///     that is not a string or not a release version reads as none; the value after each is still
    ///     read.
    /// </summary>
    /// <param name="checkJson">The JSON text of the switch.</param>
    /// <param name="dateJson">The JSON text of the two dates.</param>
    /// <param name="skippedJson">The JSON text of the skipped version.</param>
    [Theory]
    [InlineData("null", "\"yesterday\"", "42")]
    [InlineData("\"no\"", "17", "\"not a version\"")]
    [InlineData("[]", "{ \"a\": 1 }", "\"2.0.0-beta.1\"")]
    [InlineData("0", "[\"2027-01-01\"]", "{ \"v\": \"1.0.0\" }")]
    public void SettingsStore_Load_DamagedUpdateCheckValues_AreRepaired(string checkJson, string dateJson, string skippedJson)
    {
        // Arrange: a settings file with damaged values, each followed by another value
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"CheckForUpdates\": " + checkJson + ", \"LastUpdateCheck\": " + dateJson +
                ", \"SkippedUpdateVersion\": " + skippedJson + ", \"UpdateRemindAfter\": " + dateJson +
                ", \"GitExecutablePath\": \"git-after\" }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert: repaired, and the following value still read
            Assert.True(loaded.CheckForUpdates);
            Assert.Null(loaded.LastUpdateCheck);
            Assert.Null(loaded.SkippedUpdateVersion);
            Assert.Null(loaded.UpdateRemindAfter);
            Assert.Equal("git-after", loaded.GitExecutablePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a skipped version stored in another spelling of a release version is kept in its
    ///     canonical spelling.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_SkippedVersionWithMetadata_KeepsCanonicalVersion()
    {
        // Arrange: a skipped version with build metadata and white space
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"), """{ "SkippedUpdateVersion": " 1.3.0+abc " }""");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Equal("1.3.0", loaded.SkippedUpdateVersion);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Creates a unique temporary directory for test isolation.
    /// </summary>
    /// <returns>The created directory's path.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "agentcontrol_settings_test_" + Guid.NewGuid());
        Directory.CreateDirectory(path);
        return path;
    }
}
