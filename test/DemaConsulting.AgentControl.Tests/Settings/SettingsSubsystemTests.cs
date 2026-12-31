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
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Time.Testing;

namespace DemaConsulting.AgentControl.Tests.Settings;

/// <summary>
///     Subsystem tests for Settings: the user's theme choice, repo groups, card colors and collapsed
///     sections used the way the rest of the application uses them - saved by one session and loaded
///     by a later one through the subsystem's public surface (<see cref="SettingsStore"/> with
///     <see cref="AppSettings"/> and <see cref="RecentRepo"/>) against a real temporary configuration
///     folder, including that a damaged settings file never keeps the application from starting.
/// </summary>
public class SettingsSubsystemTests
{
    /// <summary>
    ///     Test that each theme the user can choose is still chosen in a later session, and that a
    ///     theme value the later session cannot read (missing, unknown or of the wrong type) reads
    ///     as the system default without failing the load or disturbing other settings.
    /// </summary>
    [Fact]
    public void Settings_Appearance_ChosenThemeSurvivesSessionsAndDamagedValueReadsAsSystemDefault()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            // Act / Assert: every choice is kept by name for the next session
            foreach (var preference in Enum.GetValues<ThemePreference>())
            {
                SettingsStore.Save(
                    new AppSettings { Theme = preference, GitExecutablePath = "git-kept" }, configDir);
                var nextSession = SettingsStore.Load(configDir);
                Assert.Equal(preference, nextSession.Theme);
                Assert.Equal("git-kept", nextSession.GitExecutablePath);
            }

            // Act / Assert: values no session may fail on read as the system default
            foreach (var themeJson in new[] { "\"Sepia\"", "99", "true", "null", "{ \"a\": 1 }", "[ \"Dark\" ]" })
            {
                File.WriteAllText(
                    Path.Combine(configDir, "settings.json"),
                    "{ \"Theme\": " + themeJson + ", \"GitExecutablePath\": \"git-after\" }");
                var damaged = SettingsStore.Load(configDir);
                Assert.Equal(ThemePreference.System, damaged.Theme);
                Assert.Equal("git-after", damaged.GitExecutablePath);
            }

            // Act / Assert: a file written before themes existed starts on the system default too
            File.WriteAllText(Path.Combine(configDir, "settings.json"), "{ \"GitExecutablePath\": \"git-old\" }");
            Assert.Equal(ThemePreference.System, SettingsStore.Load(configDir).Theme);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the user's release-check choices (the switch, the last check time, the skipped
    ///     version and the reminder) are still chosen in a later session, and that damaged values are
    ///     repaired - checking on, no time, nothing skipped - without failing the load or disturbing other
    ///     settings.
    /// </summary>
    [Fact]
    public void Settings_UpdateCheckChoices_SurviveSessionsAndDamagedValuesAreRepaired()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        var lastCheck = new DateTimeOffset(2027, 3, 15, 9, 30, 0, TimeSpan.Zero);
        try
        {
            // Act: one session stores every choice, a later one loads them
            SettingsStore.Save(
                new AppSettings
                {
                    CheckForUpdates = false,
                    LastUpdateCheck = lastCheck,
                    SkippedUpdateVersion = "1.3.0",
                    UpdateRemindAfter = lastCheck.AddDays(7),
                    GitExecutablePath = "git-kept"
                },
                configDir);
            var nextSession = SettingsStore.Load(configDir);

            // Assert: every choice is kept
            Assert.False(nextSession.CheckForUpdates);
            Assert.Equal(lastCheck, nextSession.LastUpdateCheck);
            Assert.Equal("1.3.0", nextSession.SkippedUpdateVersion);
            Assert.Equal(lastCheck.AddDays(7), nextSession.UpdateRemindAfter);
            Assert.Equal("git-kept", nextSession.GitExecutablePath);

            // Act: a damaged file
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"CheckForUpdates\": \"off\", \"LastUpdateCheck\": 5, \"SkippedUpdateVersion\": \"1.4.0-rc.1\", " +
                "\"UpdateRemindAfter\": \"soon\", \"GitExecutablePath\": \"git-after\" }");
            var damaged = SettingsStore.Load(configDir);

            // Assert: repaired, and the other settings still read
            Assert.True(damaged.CheckForUpdates);
            Assert.Null(damaged.LastUpdateCheck);
            Assert.Null(damaged.SkippedUpdateVersion);
            Assert.Null(damaged.UpdateRemindAfter);
            Assert.Equal("git-after", damaged.GitExecutablePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the user's keep-shell-open choice (either value) is still chosen in a later
    ///     session, and that a missing or damaged value reads as "keep the shell open" without
    ///     failing the load or disturbing other settings.
    /// </summary>
    [Fact]
    public void Settings_KeepShellOpen_ChosenValueSurvivesSessionsAndMissingOrDamagedValueReadsAsOn()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            // Act / Assert: both choices are kept for the next session
            foreach (var keepShellOpen in new[] { false, true })
            {
                SettingsStore.Save(
                    new AppSettings { KeepShellOpen = keepShellOpen, GitExecutablePath = "git-kept" }, configDir);
                var nextSession = SettingsStore.Load(configDir);
                Assert.Equal(keepShellOpen, nextSession.KeepShellOpen);
                Assert.Equal("git-kept", nextSession.GitExecutablePath);
            }

            // Act / Assert: values no session may fail on read as "keep the shell open"
            foreach (var valueJson in new[] { "\"nope\"", "0", "null", "{ \"a\": 1 }", "[ false ]" })
            {
                File.WriteAllText(
                    Path.Combine(configDir, "settings.json"),
                    "{ \"KeepShellOpen\": " + valueJson + ", \"GitExecutablePath\": \"git-after\" }");
                var damaged = SettingsStore.Load(configDir);
                Assert.True(damaged.KeepShellOpen);
                Assert.Equal("git-after", damaged.GitExecutablePath);
            }

            // Act / Assert: a file written before the choice existed keeps the shell open too
            File.WriteAllText(Path.Combine(configDir, "settings.json"), "{ \"GitExecutablePath\": \"git-old\" }");
            Assert.True(SettingsStore.Load(configDir).KeepShellOpen);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a repo's group and card color and the collapsed sections are kept for the next
    ///     session in the user's own settings file only, change with later saves, and are not lost
    ///     when other settings are saved.
    /// </summary>
    [Fact]
    public void Settings_RepoOrganization_GroupColorAndCollapsedSectionsSurviveSessionsInSettingsFileOnly()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var firstSession = new AppSettings
            {
                RecentRepos =
                [
                    new RecentRepo
                    {
                        Path = @"C:\repos\a", GroupName = "Client Work", CardColor = "Teal", IsFavorite = true
                    },
                    new RecentRepo { Path = @"C:\repos\b", GroupName = "Home" },
                    new RecentRepo { Path = @"C:\repos\c" }
                ],
                CollapsedGroups = ["Home", "Ungrouped"]
            };

            // Act: the first session saves; a later session loads, changes one repo and saves again
            SettingsStore.Save(firstSession, configDir);
            var secondSession = SettingsStore.Load(configDir);
            secondSession.RecentRepos[1].GroupName = null;
            secondSession.RecentRepos[2].CardColor = "Orange";
            secondSession.CollapsedGroups = ["Client Work"];
            secondSession.GitExecutablePath = "git-later";
            SettingsStore.Save(secondSession, configDir);
            var thirdSession = SettingsStore.Load(configDir);

            // Assert: the later session sees the changes, and the earlier values that were not changed
            var repos = thirdSession.RecentRepos;
            Assert.Multiple(
                () => Assert.Equal(["Client Work", null, null], repos.Select(repo => repo.GroupName)),
                () => Assert.Equal(["Teal", null, "Orange"], repos.Select(repo => repo.CardColor)),
                () => Assert.True(repos[0].IsFavorite),
                () => Assert.Equal(["Client Work"], thirdSession.CollapsedGroups),
                () => Assert.Equal("git-later", thirdSession.GitExecutablePath),
                () => Assert.Equal(
                    ["settings.json"], Directory.GetFileSystemEntries(configDir).Select(Path.GetFileName)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file whose organizing values are missing, damaged or written by another
    ///     version loads as "no group", the automatic color and "nothing collapsed" (with group names
    ///     repaired and unified), keeps the values around them, and that saving what was loaded writes
    ///     a clean file that reads back the same.
    /// </summary>
    [Fact]
    public void Settings_RepoOrganization_DamagedValuesFallBackAndNextSaveWritesCleanFile()
    {
        // Arrange: damage of every kind in one file, with valid values between them
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"RecentRepos\": [" +
                " { \"Path\": \"a\", \"GroupName\": 42, \"CardColor\": { \"x\": 1 }, \"IsFavorite\": true }," +
                " { \"Path\": \"b\", \"GroupName\": \"  Client   Work \", \"CardColor\": \"Chartreuse\" }," +
                " { \"Path\": \"c\", \"GroupName\": \"client work\", \"CardColor\": \"  tEAL \" }," +
                " { \"Path\": \"d\", \"GroupName\": \"Favorites\", \"CardColor\": null }," +
                " { \"Path\": \"e\" }" +
                "], \"CollapsedGroups\": [ \"Client Work\", 3, null, \"client work\", \"\" ]," +
                " \"GitExecutablePath\": \"git-after\" }");

            // Act
            var loaded = SettingsStore.Load(configDir);
            SettingsStore.Save(loaded, configDir);
            var reloaded = SettingsStore.Load(configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: damaged values read as none, group names are repaired and unified, valid values stay
            var groups = loaded.RecentRepos.Select(repo => repo.GroupName).ToList();
            var colors = loaded.RecentRepos.Select(repo => repo.CardColor).ToList();
            Assert.Multiple(
                () => Assert.Equal([null, "Client Work", "Client Work", null, null], groups),
                () => Assert.Equal([null, null, "Teal", null, null], colors),
                () => Assert.True(loaded.RecentRepos[0].IsFavorite),
                () => Assert.Equal(["Client Work"], loaded.CollapsedGroups),
                () => Assert.Equal("git-after", loaded.GitExecutablePath),
                () => Assert.Equal(groups, reloaded.RecentRepos.Select(repo => repo.GroupName)),
                () => Assert.Equal(colors, reloaded.RecentRepos.Select(repo => repo.CardColor)),
                () => Assert.Equal(loaded.CollapsedGroups, reloaded.CollapsedGroups),
                () => Assert.DoesNotContain("Chartreuse", json, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the color and the position of each of the user's groups are kept for the next
    ///     session in the settings file only, found by group name ignoring letter case, and that damaged
    ///     entries, unknown colors and entries of groups no repo is in are dropped (and not written
    ///     back) while the values around them are kept.
    /// </summary>
    [Fact]
    public void SettingsSubsystem_GroupOrganization_ColorAndOrderSurviveSessionsAndDamagedOrStaleEntriesAreDropped()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var firstSession = new AppSettings
            {
                RecentRepos =
                [
                    new RecentRepo { Path = @"C:\repos\a", GroupName = "Client Work" },
                    new RecentRepo { Path = @"C:\repos\b", GroupName = "Home", IsFavorite = true },
                    new RecentRepo { Path = @"C:\repos\c" }
                ],
                GroupColors = new() { ["Client Work"] = "Teal", ["Home"] = "Amber" },
                GroupOrder = ["Home", "Client Work"]
            };

            // Act: the first session saves; a later session loads and finds the values by name
            SettingsStore.Save(firstSession, configDir);
            var secondSession = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Equal("Teal", secondSession.FindGroupColor("client work")),
                () => Assert.Equal("Amber", secondSession.FindGroupColor("Home")),
                () => Assert.Equal(["Home", "Client Work"], secondSession.GroupOrder),
                () => Assert.Equal(
                    ["settings.json"], Directory.GetFileSystemEntries(configDir).Select(Path.GetFileName)));

            // Arrange: a damaged file - wrong types, an unknown color, a stale group, a built-in name
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"RecentRepos\": [ { \"Path\": \"a\", \"GroupName\": \"Work\" } ]," +
                " \"GroupColors\": { \"work\": \"lime\", \"Gone\": \"Teal\", \"Ungrouped\": \"Red\", \"x\": 3 }," +
                " \"GroupOrder\": [ \"Gone\", 4, \"WORK\" ], \"GitExecutablePath\": \"git-after\" }");

            // Act
            var damaged = SettingsStore.Load(configDir);
            SettingsStore.Save(damaged, configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: only the usable entries, spelled as the group is, and nothing stale written back
            Assert.Multiple(
                () => Assert.Equal(["Work"], damaged.GroupColors.Keys),
                () => Assert.Equal("Lime", damaged.GroupColors["Work"]),
                () => Assert.Equal(["Work"], damaged.GroupOrder),
                () => Assert.Equal("git-after", damaged.GitExecutablePath),
                () => Assert.DoesNotContain("Gone", json, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the hierarchy of the user's groups - which group is inside which, including a group
    ///     with no repo in it - is kept for the next session in the settings file only, that a file
    ///     written before groups nested reads as a flat list, and that a damaged hierarchy (a cycle, an
    ///     unknown parent) is repaired while the values around it are kept.
    /// </summary>
    [Fact]
    public void SettingsSubsystem_GroupHierarchy_NestedGroupsSurviveSessionsAndDamagedHierarchyIsRepaired()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var firstSession = new AppSettings
            {
                RecentRepos =
                [
                    new RecentRepo { Path = @"C:\repos\a", GroupName = "Project" },
                    new RecentRepo { Path = @"C:\repos\b", GroupName = "Home" }
                ],
                GroupParents = new() { ["Client"] = string.Empty, ["Project"] = "Client" },
                GroupColors = new() { ["Client"] = "Teal" }
            };

            // Act: the first session saves; a later session loads
            SettingsStore.Save(firstSession, configDir);
            var secondSession = SettingsStore.Load(configDir);
            var tree = new RepoGroupHierarchy(
                secondSession.GetGroupNames(), secondSession.GroupParents, secondSession.GroupOrder);

            // Assert: Client exists though no repo is in it, with Project inside it, and Home is top level
            Assert.Multiple(
                () => Assert.Equal(["Client", "Home", "Project"], secondSession.GetGroupNames()),
                () => Assert.Equal("Client", tree.GetParent("Project")),
                () => Assert.Null(tree.GetParent("Home")),
                () => Assert.Equal("Teal", secondSession.FindGroupColor("Client")),
                () => Assert.Equal(
                    ["settings.json"], Directory.GetFileSystemEntries(configDir).Select(Path.GetFileName)));

            // Arrange: a file from before groups nested
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"RecentRepos\": [ { \"Path\": \"a\", \"GroupName\": \"Work\" } ] }");

            // Act
            var flat = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Empty(flat.GroupParents),
                () => Assert.Equal(["Work"], flat.GetGroupNames()));

            // Arrange: a damaged hierarchy - a cycle and an unknown parent - and a later value
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"RecentRepos\": [ { \"Path\": \"a\", \"GroupName\": \"One\" }, { \"Path\": \"b\", \"GroupName\": \"Two\" } ]," +
                " \"GroupParents\": { \"One\": \"Two\", \"Two\": \"One\", \"Lost\": \"Nowhere\" }," +
                " \"GitExecutablePath\": \"git-after\" }");

            // Act
            var damaged = SettingsStore.Load(configDir);
            SettingsStore.Save(damaged, configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert: the cycle is cut at One, the unknown parent is top level, nothing unknown is written back
            Assert.Multiple(
                () => Assert.Equal(string.Empty, damaged.GroupParents["One"]),
                () => Assert.Equal("One", damaged.GroupParents["Two"]),
                () => Assert.Equal(string.Empty, damaged.GroupParents["Lost"]),
                () => Assert.Equal("git-after", damaged.GitExecutablePath),
                () => Assert.DoesNotContain("Nowhere", json, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the subsystem writes the settings the way the window uses it: changes handed to the
    ///     background writer on a thread that refuses blocking calls are written - the newest state,
    ///     once - by the settings store on another thread, and the next session reads them; a direct
    ///     save on that thread is refused.
    /// </summary>
    [Fact]
    public async Task SettingsSubsystem_BackgroundWriter_WritesNewestStateOffTheGuardedThread()
    {
        // Arrange: a writer over the real store, on a clock the test moves
        var configDir = CreateTempDirectory();
        try
        {
            var writes = 0;
            var time = new FakeTimeProvider();
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            SettingsWriter writer;
            try
            {
                writer = new SettingsWriter(
                    snapshot =>
                    {
                        Interlocked.Increment(ref writes);
                        SettingsStore.Save(snapshot, configDir);
                    },
                    time,
                    TimeSpan.FromMilliseconds(300));
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }

            using (writer)
            {
                // Act: two changes in quick succession, and a direct save, on a guarded thread
                Exception? directSave;
                IReadOnlyList<string> refused;
                using (BlockingCallGuard.GuardCurrentThread())
                {
                    writer.Schedule(new AppSettings { GitExecutablePath = "first" });
                    writer.Schedule(new AppSettings { GitExecutablePath = "newest" });
                    time.Advance(TimeSpan.FromMilliseconds(300));
                    directSave = Record.Exception(() => SettingsStore.Save(new AppSettings(), configDir));

                    // The record of refused calls is kept per thread, so it is read on this one
                    refused = BlockingCallGuard.TakeViolations();
                }

                await writer.FlushAsync();

                // Assert: written once with the newest state for the next session; the direct save
                // on the guarded thread was refused
                Assert.Multiple(
                    () => Assert.Equal(1, writes),
                    () => Assert.Equal("newest", SettingsStore.Load(configDir).GitExecutablePath),
                    () => Assert.IsType<BlockingCallOnGuardedThreadException>(directSave),
                    () => Assert.Equal(["settings save"], refused));
            }
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the user's own repo order is kept for the next session in the settings file only,
    ///     that a file written before the order was stored is arranged once as favorites first and then
    ///     the most recently launched (and that arrangement is what later sessions see, even when
    ///     launch times change), and that a damaged marker never fails the load.
    /// </summary>
    [Fact]
    public void SettingsSubsystem_RepoOrder_SurvivesSessionsAndSeedsALegacyFileOnce()
    {
        // Arrange: a file as an older version wrote it - repos in the order they were added
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"RecentRepos\": [" +
                " { \"Path\": \"never\" }," +
                " { \"Path\": \"old\", \"LastLaunchedUtc\": \"2026-01-01T00:00:00+00:00\" }," +
                " { \"Path\": \"fav\", \"IsFavorite\": true, \"LastLaunchedUtc\": \"2025-01-01T00:00:00+00:00\" }," +
                " { \"Path\": \"new\", \"LastLaunchedUtc\": \"2026-06-01T00:00:00+00:00\" }" +
                "] }");

            // Act: the first session seeds the order, the user then moves one repo and saves
            var firstSession = SettingsStore.Load(configDir);
            var seeded = firstSession.RecentRepos.Select(repo => repo.Path).ToList();
            (firstSession.RecentRepos[3], firstSession.RecentRepos[0]) = (firstSession.RecentRepos[0], firstSession.RecentRepos[3]);
            SettingsStore.Save(firstSession, configDir);

            // A newer launch time does not move anything in a later session
            var secondSession = SettingsStore.Load(configDir);
            secondSession.RecentRepos.Single(repo => repo.Path == "never").LastLaunchedUtc = DateTimeOffset.UtcNow;
            SettingsStore.Save(secondSession, configDir);
            var thirdSession = SettingsStore.Load(configDir);

            // Act: a damaged marker reads as "not seeded", so the file is arranged again, without failing
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"HasUserRepoOrder\": \"yes\", \"RecentRepos\": [ { \"Path\": \"x\" }," +
                " { \"Path\": \"y\", \"IsFavorite\": true } ] }");
            var damaged = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Equal(["fav", "new", "old", "never"], seeded),
                () => Assert.True(firstSession.HasUserRepoOrder),
                () => Assert.Equal(["never", "new", "old", "fav"], thirdSession.RecentRepos.Select(repo => repo.Path)),
                () => Assert.True(thirdSession.HasUserRepoOrder),
                () => Assert.Equal(["y", "x"], damaged.RecentRepos.Select(repo => repo.Path)),
                () => Assert.True(damaged.HasUserRepoOrder),
                () => Assert.Equal(
                    ["settings.json"], Directory.GetFileSystemEntries(configDir).Select(Path.GetFileName)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a Git source the user configured is kept for the next session with the other
    ///     sources and settings - its address, tag pattern, sub-folder and single package name, the
    ///     type written by name and nothing secret-like in the file - and that an address which
    ///     embeds a credential is refused when saved, without repeating it and without touching the
    ///     file the earlier session wrote.
    /// </summary>
    [Fact]
    public void Settings_GitSource_SurvivesSessionsAndAddressWithCredentialIsRefusedWithoutChangingTheFile()
    {
        // Arrange: a Git source next to a zip source, with another setting that must be kept
        var configDir = CreateTempDirectory();
        try
        {
            var firstSession = new AppSettings
            {
                GitExecutablePath = "git-kept",
                Sources =
                [
                    new PackageSourceDefinition { Alias = "Zips", Type = PackageSourceType.Zip, Location = @"C:\zips" },
                    new PackageSourceDefinition
                    {
                        Alias = "Repo",
                        Type = PackageSourceType.Git,
                        Location = "git@example.invalid:org/agents.git",
                        TagPattern = "release/{version}",
                        Subfolder = "packaging/agents",
                        PackageIds = ["contoso-agents"]
                    }
                ]
            };

            // Act: one session saves, a later session loads
            SettingsStore.Save(firstSession, configDir);
            var laterSession = SettingsStore.Load(configDir);
            var savedFile = Path.Combine(configDir, "settings.json");
            var savedText = File.ReadAllText(savedFile);

            // Assert: the Git source came back whole, next to the other source and the other setting
            var git = Assert.Single(laterSession.Sources, source => source.Type == PackageSourceType.Git);
            Assert.Multiple(
                () => Assert.Equal(["Zips", "Repo"], laterSession.Sources.Select(source => source.Alias)),
                () => Assert.Equal("Repo", git.Alias),
                () => Assert.Equal("git@example.invalid:org/agents.git", git.Location),
                () => Assert.Equal("release/{version}", git.TagPattern),
                () => Assert.Equal("packaging/agents", git.Subfolder),
                () => Assert.Equal(["contoso-agents"], git.PackageIds),
                () => Assert.Equal("git-kept", laterSession.GitExecutablePath),
                () => Assert.Contains("\"Type\": \"Git\"", savedText, StringComparison.Ordinal),
                () => Assert.DoesNotContain("password", savedText, StringComparison.OrdinalIgnoreCase),
                () => Assert.DoesNotContain("token", savedText, StringComparison.OrdinalIgnoreCase));

            // Act: a later session tries to keep an address that embeds a credential
            git.Location = "https://user:SentinelSecretValue@example.invalid/org/agents.git";
            var refusal = Assert.Throws<InvalidOperationException>(() => SettingsStore.Save(laterSession, configDir));

            // Assert: refused without repeating the secret, and the saved file and folder are unchanged
            Assert.Multiple(
                () => Assert.DoesNotContain("SentinelSecretValue", refusal.Message, StringComparison.Ordinal),
                () => Assert.Equal(savedText, File.ReadAllText(savedFile)),
                () => Assert.Equal(["settings.json"], Directory.GetFileSystemEntries(configDir).Select(Path.GetFileName)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that settings written by a released version (an agent tool and its custom command, plus
    ///     per-tool arguments an earlier development build added) become one launch profile on the first load,
    ///     named after the tool and chosen as the global default; that the next session finds the same
    ///     profile (the migration happens once, and the agent tool values are no longer written); and that
    ///     damaged agent tool values load as the GitHub Copilot CLI profile without disturbing other settings.
    /// </summary>
    [Fact]
    public void Settings_LaunchProfileMigration_LegacyAgentToolBecomesOneProfileOnce()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(configDir, "settings.json");
            File.WriteAllText(
                path,
                "{ \"AgentTool\": 2, \"AgentToolArguments\": { \"CopilotCli\": \"--model m\", \"ClaudeCode\": \"--effort high\" }," +
                " \"HasUserRepoOrder\": true }");

            // Act: the first session migrates and saves; a later session loads what it saved
            var firstSession = SettingsStore.Load(configDir);
            SettingsStore.Save(firstSession, configDir);
            var nextSession = SettingsStore.Load(configDir);

            // Assert
            var profile = Assert.Single(nextSession.LaunchProfiles);
            Assert.Multiple(
                () => Assert.Equal(("Claude Code", AgentToolKind.ClaudeCode, "--effort high"), (profile.Name, profile.AgentTool!.Value, profile.Arguments)),
                () => Assert.Equal(firstSession.LaunchProfiles[0].Id, profile.Id),
                () => Assert.Equal(profile.Id, nextSession.DefaultLaunchProfileId),
                () => Assert.DoesNotContain("\"AgentToolArguments\"", File.ReadAllText(path), StringComparison.Ordinal),
                () => Assert.DoesNotContain("\"CustomAgentCommand\"", File.ReadAllText(path), StringComparison.Ordinal));

            // Act / Assert: damaged agent tool values read as GitHub Copilot CLI and the rest of the file is kept
            File.WriteAllText(
                path,
                "{ \"AgentTool\": \"unknown\", \"AgentToolArguments\": [ 1, 2 ], \"GitExecutablePath\": \"git-after\" }");
            var damaged = SettingsStore.Load(configDir);
            Assert.Equal("GitHub Copilot CLI", Assert.Single(damaged.LaunchProfiles).Name);
            Assert.Null(damaged.LaunchProfiles[0].Arguments);
            Assert.Equal("git-after", damaged.GitExecutablePath);
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }
    /// <summary>
    ///     Test that launch profiles (in their order) and the defaults chosen for the Settings default, a
    ///     group and a repo are still there in a later session; that damaged profiles, references to them
    ///     and a default for a group that does not exist are dropped on load, a repo's choice of the implicit
    ///     default of earlier development builds inheriting; that renaming a profile keeps every default that
    ///     chose it; and that removing a profile makes the group and the repo that chose it inherit and the
    ///     Settings default name the first profile left.
    /// </summary>
    [Fact]
    public void Settings_LaunchProfiles_DefaultsSurviveSessionsResolveInOrderAndFallBackWhenRemoved()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            // Act: one session stores profiles (two of them damaged) and defaults, a later one loads them
            SettingsStore.Save(
                new AppSettings
                {
                    LaunchProfiles =
                    [
                        new LaunchProfile { Id = "review", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" },
                        new LaunchProfile { Id = "broken", Name = "No command", AgentTool = AgentToolKind.Custom },
                        new LaunchProfile { Id = "quick", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli, Arguments = "--model m" },
                        new LaunchProfile { Id = "nameless", Name = "  ", AgentTool = AgentToolKind.Cursor }
                    ],
                    DefaultLaunchProfileId = "review",
                    GroupParents = new Dictionary<string, string> { ["Project"] = "Client", ["Client"] = "" },
                    GroupLaunchProfiles = new Dictionary<string, string> { ["Client"] = "review", ["Ghost"] = "quick" },
                    RecentRepos =
                    [
                        new RecentRepo { Path = @"C:\repos\own", GroupName = "Project", LaunchProfileId = "quick" },
                        new RecentRepo { Path = @"C:\repos\nested", GroupName = "Project" },
                        new RecentRepo { Path = @"C:\repos\loose", LaunchProfileId = "review" },
                        new RecentRepo { Path = @"C:\repos\damaged", LaunchProfileId = "broken" }
                    ]
                },
                configDir);
            var nextSession = SettingsStore.Load(configDir);
            var own = LaunchProfileResolver.Resolve(nextSession, nextSession.RecentRepos[0]);
            var nested = LaunchProfileResolver.Resolve(nextSession, nextSession.RecentRepos[1]);

            // Assert: the order, the defaults, and the damaged values dropped
            Assert.Multiple(
                () => Assert.Equal(["Review", "Quick fix"], nextSession.LaunchProfiles.Select(profile => profile.Name)),
                () => Assert.Equal("review", nextSession.DefaultLaunchProfileId),
                () => Assert.Equal(["Client"], nextSession.GroupLaunchProfiles.Keys),
                () => Assert.Equal("review", nextSession.RecentRepos[2].LaunchProfileId),
                () => Assert.Null(nextSession.RecentRepos[3].LaunchProfileId),
                () => Assert.Equal(LaunchProfileOrigin.Repo, own.Origin),
                () => Assert.Equal("Quick fix", own.Profile.Name),
                () => Assert.Equal("Review", nested.Profile.Name),
                () => Assert.Equal("Client", nested.Group));

            // Act: rename Review in a later session
            nextSession.LaunchProfiles[0].Name = "Code review";
            SettingsStore.Save(nextSession, configDir);
            var renamed = SettingsStore.Load(configDir);

            // Assert: every default still chooses it, by its id
            Assert.Multiple(
                () => Assert.Equal("review", renamed.DefaultLaunchProfileId),
                () => Assert.Equal("review", renamed.FindGroupLaunchProfile("Client")),
                () => Assert.Equal("review", renamed.RecentRepos[2].LaunchProfileId),
                () => Assert.Equal("Code review", LaunchProfileResolver.Resolve(renamed, renamed.RecentRepos[1]).Profile.Name));

            // Act: remove the profile, as a later Settings save would, and repair the references
            renamed.LaunchProfiles.RemoveAll(profile => profile.Id == "review");
            renamed.RepairGroupSettings();
            SettingsStore.Save(renamed, configDir);
            var afterRemoval = SettingsStore.Load(configDir);

            // Assert: the group and the repo that chose it inherit, and the Settings default names the first
            // profile left, so the repos launch with it
            Assert.Multiple(
                () => Assert.Equal("quick", afterRemoval.DefaultLaunchProfileId),
                () => Assert.Empty(afterRemoval.GroupLaunchProfiles),
                () => Assert.Null(afterRemoval.RecentRepos[2].LaunchProfileId),
                () => Assert.Equal(
                    new LaunchProfileResolution(afterRemoval.LaunchProfiles[0], LaunchProfileOrigin.Global, null),
                    LaunchProfileResolver.Resolve(afterRemoval, afterRemoval.RecentRepos[1])),
                () => Assert.Equal(
                    new LaunchProfileResolution(afterRemoval.LaunchProfiles[0], LaunchProfileOrigin.Global, null),
                    LaunchProfileResolver.Resolve(afterRemoval, afterRemoval.RecentRepos[2])));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test how a repo's launch profile is decided, as the cards and menus use it, on settings whose
    ///     references have not been repaired: a repo or group choice of a removed profile (or of the implicit
    ///     default of earlier development builds) is skipped, the nearest group that chose wins, the Settings
    ///     default comes next and, when it names no profile, the first profile (there is no implicit
    ///     default); and what each entry of the launch profile menus offers - only real profiles, plus
    ///     "Inherit" in a repo's menu.
    /// </summary>
    [Fact]
    public void Settings_LaunchProfileResolution_DecidesWhatEachRepoRunsAndOffersTheMenuEntries()
    {
        // Arrange: a profile was just removed ("gone"); nothing has been repaired yet
        var settings = new AppSettings
        {
            LaunchProfiles =
            [
                new LaunchProfile { Id = "review", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" },
                new LaunchProfile { Id = "quick", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli, Arguments = "--model m" }
            ],
            DefaultLaunchProfileId = "quick",
            GroupParents = new Dictionary<string, string> { ["Project"] = "Client", ["Client"] = "" },
            GroupLaunchProfiles = new Dictionary<string, string> { ["Project"] = "gone", ["Client"] = "review" }
        };
        var dangling = new RecentRepo { Path = @"C:\repos\dangling", GroupName = "Project", LaunchProfileId = "gone" };
        var stopper = new RecentRepo { Path = @"C:\repos\stopper", GroupName = "Project", LaunchProfileId = "default" };
        var loose = new RecentRepo { Path = @"C:\repos\loose" };
        settings.RecentRepos.AddRange([dangling, stopper, loose]);

        // Act
        var forDangling = LaunchProfileResolver.Resolve(settings, dangling);
        var forStopper = LaunchProfileResolver.Resolve(settings, stopper);
        var forLoose = LaunchProfileResolver.Resolve(settings, loose);
        var launchOnce = LaunchProfileResolver.GetRepoLaunchOnceChoices(settings, dangling);
        var repoDefaults = LaunchProfileResolver.GetRepoDefaultChoices(settings, dangling);
        var settingsDefaults = LaunchProfileResolver.GetDefaultChoices(settings.LaunchProfiles, settings.DefaultLaunchProfileId, null);
        var onceFromResolution = LaunchProfileResolver.GetLaunchOnceChoices(settings.LaunchProfiles, forLoose);
        settings.DefaultLaunchProfileId = null;
        var nothingChosen = LaunchProfileResolver.Resolve(settings, loose);

        // Assert: what each repo launches with
        Assert.Multiple(
            () => Assert.Equal("Review", forDangling.Profile.Name),
            () => Assert.Equal(LaunchProfileOrigin.Group, forDangling.Origin),
            () => Assert.Equal("Client", forDangling.Group),
            () => Assert.Equal(new LaunchProfileResolution(settings.LaunchProfiles[0], LaunchProfileOrigin.Group, "Client"), forStopper),
            () => Assert.Equal("Quick fix", forLoose.Profile.Name),
            () => Assert.Equal(LaunchProfileOrigin.Global, forLoose.Origin),
            () => Assert.Equal(new LaunchProfileResolution(settings.LaunchProfiles[0], LaunchProfileOrigin.Global, null), nothingChosen),
            () => Assert.Equal(
                new LaunchSpec(AgentToolKind.ClaudeCode, null, "--agent reviewer"), LaunchProfileResolver.GetLaunchSpec(nothingChosen.Profile)));

        // Assert: the menu entries, the current one marked
        Assert.Multiple(
            () => Assert.Equal(["Review", "Quick fix"], launchOnce.Select(choice => choice.Label)),
            () => Assert.Equal("review", Assert.Single(launchOnce, choice => choice.IsCurrent).ProfileId),
            () => Assert.Contains("copilot --model m", launchOnce[1].ToolTip, StringComparison.Ordinal),
            () => Assert.Equal(
                ["Inherit (now: Review)", "Review", "Quick fix"],
                repoDefaults.Select(choice => choice.Label)),
            () => Assert.Null(Assert.Single(repoDefaults, choice => choice.IsCurrent).ProfileId),
            () => Assert.Equal(["Review", "Quick fix"], settingsDefaults.Select(choice => choice.Label)),
            () => Assert.Equal("quick", Assert.Single(settingsDefaults, choice => choice.IsCurrent).ProfileId),
            () => Assert.Equal("quick", Assert.Single(onceFromResolution, choice => choice.IsCurrent).ProfileId));
    }

    /// <summary>
    ///     Test that every agent tool the user can choose has a command (the custom tool through its custom
    ///     command), a friendly name, a short name for the Launch button and a help text for its arguments,
    ///     the help of the built-in tools listing common flags.
    /// </summary>
    [Fact]
    public void Settings_AgentToolFacts_EveryToolHasCommandNamesAndArgumentsHelp()
    {
        // Act / Assert: every tool, as the Settings window and the launch use them together
        foreach (var tool in Enum.GetValues<AgentToolKind>())
        {
            var command = AgentToolCatalog.GetCommand(tool, "my-agent --fast");
            var help = AgentToolCatalog.GetArgumentsHelp(tool);
            Assert.False(string.IsNullOrWhiteSpace(command));
            Assert.False(string.IsNullOrWhiteSpace(AgentToolCatalog.GetDisplayName(tool)));
            Assert.NotNull(AgentToolCatalog.GetShortName(tool, "my-agent --fast"));
            Assert.Contains(tool == AgentToolKind.Custom ? "custom command" : "--model", help, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Creates a unique, empty temporary configuration folder.
    /// </summary>
    /// <returns>The path of the new folder.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(), "AgentControlSettingsSubsystemTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
