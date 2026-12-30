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

using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.Tests.Settings;

/// <summary>
///     Tests of how <see cref="SettingsStore"/> persists and reads the launch profiles, including the
///     one-time migration of the agent tool settings older versions stored, and that damaged or unexpected
///     values never fail the load.
/// </summary>
public class SettingsStoreLaunchProfileTests
{
    /// <summary>
    ///     Test that a settings file written by a released version (an agent tool, no launch profiles) loads
    ///     with one launch profile made from it, named after the tool and chosen as the global default, every
    ///     repo and group inheriting; and that a custom tool keeps its command, while a custom tool without a
    ///     command (which could launch nothing) and an unknown or damaged tool become GitHub Copilot CLI.
    /// </summary>
    /// <param name="legacyJson">The released version's agent tool members.</param>
    /// <param name="expectedName">The expected profile name.</param>
    /// <param name="expectedTool">The expected profile tool's member name.</param>
    /// <param name="expectedCommand">The expected custom command, or null.</param>
    [Theory]
    [InlineData("\"AgentTool\": 2", "Claude Code", "ClaudeCode", null)]
    [InlineData("\"AgentTool\": 0, \"CustomAgentCommand\": null", "GitHub Copilot CLI", "CopilotCli", null)]
    [InlineData("\"AgentTool\": 3, \"CustomAgentCommand\": \"  \\\"C:\\\\tools\\\\agent.exe\\\" --x  \"", "Custom command", "Custom", "\"C:\\tools\\agent.exe\" --x")]
    [InlineData("\"AgentTool\": 3, \"CustomAgentCommand\": \" \"", "GitHub Copilot CLI", "CopilotCli", null)]
    [InlineData("\"AgentTool\": 99, \"CustomAgentCommand\": 5", "GitHub Copilot CLI", "CopilotCli", null)]
    [InlineData("\"AgentTool\": { \"x\": 1 }", "GitHub Copilot CLI", "CopilotCli", null)]
    [InlineData("\"AgentTool\": \"cursor\"", "Cursor", "Cursor", null)]
    public void SettingsStore_Load_ReleasedFormatFile_MigratesToOneProfileNamedAfterTool(
        string legacyJson, string expectedName, string expectedTool, string? expectedCommand)
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ " + legacyJson + ", \"KeepShellOpen\": false, \"HasUserRepoOrder\": true," +
                " \"RecentRepos\": [ { \"Path\": \"C:\\\\repos\\\\a\", \"GroupName\": \"Work\" } ] }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var profile = Assert.Single(loaded.LaunchProfiles);
            Assert.Multiple(
                () => Assert.False(loaded.KeepShellOpen),
                () => Assert.Equal(expectedName, profile.Name),
                () => Assert.Equal(expectedTool, profile.AgentTool?.ToString()),
                () => Assert.Equal(expectedCommand, profile.CustomCommand),
                () => Assert.Null(profile.Arguments),
                () => Assert.False(string.IsNullOrEmpty(profile.Id)),
                () => Assert.Equal(profile.Id, loaded.DefaultLaunchProfileId),
                () => Assert.Empty(loaded.GroupLaunchProfiles),
                () => Assert.Null(Assert.Single(loaded.RecentRepos).LaunchProfileId),
                () => Assert.Null(loaded.LegacyAgentTool),
                () => Assert.Null(loaded.LegacyCustomAgentCommand),
                () => Assert.Null(loaded.LegacyAgentToolArguments));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file written by an earlier development build (an agent tool with arguments
    ///     stored per tool, references to the implicit default, no launch profiles) loads with one profile
    ///     holding the arguments of its tool, and every reference to the implicit default inheriting.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_EarlierBuildFormatWithArguments_MigratesArgumentsOfItsTool()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                """
                {
                  "AgentTool": 0,
                  "AgentToolArguments": { "Unknown": "--x", "copilotCli": "--model m\n--agent a", "ClaudeCode": "--effort high" },
                  "LaunchProfiles": [],
                  "DefaultLaunchProfileId": "default",
                  "GroupLaunchProfiles": { "Work": "default" },
                  "HasUserRepoOrder": true,
                  "RecentRepos": [ { "Path": "C:\\repos\\a", "GroupName": "Work", "LaunchProfileId": "default" } ]
                }
                """);

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var profile = Assert.Single(loaded.LaunchProfiles);
            Assert.Multiple(
                () => Assert.Equal("GitHub Copilot CLI", profile.Name),
                () => Assert.Equal(AgentToolKind.CopilotCli, profile.AgentTool),
                () => Assert.Equal("--model m --agent a", profile.Arguments),
                () => Assert.Equal(profile.Id, loaded.DefaultLaunchProfileId),
                () => Assert.Null(loaded.FindGroupLaunchProfile("Work")),
                () => Assert.Null(Assert.Single(loaded.RecentRepos).LaunchProfileId));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file written by an earlier development build that already holds launch
    ///     profiles gets no new profile: the stored agent tool is ignored, an unset or implicit global default
    ///     becomes the first profile, and references to the implicit default inherit.
    /// </summary>
    /// <param name="defaultJson">The stored global default member, or empty for none.</param>
    [Theory]
    [InlineData("")]
    [InlineData("\"DefaultLaunchProfileId\": \"default\",")]
    [InlineData("\"DefaultLaunchProfileId\": \"removed\",")]
    public void SettingsStore_Load_EarlierBuildFormatWithProfiles_GlobalDefaultIsFirstProfile(string defaultJson)
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"AgentTool\": 2, \"AgentToolArguments\": { \"ClaudeCode\": \"--effort high\" }, " + defaultJson +
                " \"LaunchProfiles\": [ { \"Id\": \"q\", \"Name\": \"Quick\", \"AgentTool\": 0 }," +
                " { \"Id\": \"r\", \"Name\": \"Review\", \"AgentTool\": 2 } ]," +
                " \"GroupLaunchProfiles\": { \"Work\": \"default\" }, \"HasUserRepoOrder\": true," +
                " \"RecentRepos\": [ { \"Path\": \"C:\\\\repos\\\\a\", \"GroupName\": \"Work\", \"LaunchProfileId\": \"DEFAULT\" } ] }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Equal(["Quick", "Review"], loaded.LaunchProfiles.Select(profile => profile.Name)),
                () => Assert.Null(loaded.LaunchProfiles[1].Arguments),
                () => Assert.Equal("q", loaded.DefaultLaunchProfileId),
                () => Assert.Empty(loaded.GroupLaunchProfiles),
                () => Assert.Null(Assert.Single(loaded.RecentRepos).LaunchProfileId));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a first run (no settings file) starts with the GitHub Copilot CLI launch profile as the
    ///     global default, so there is always a profile to launch with.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NoFile_HasOneCopilotProfileAsDefault()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var profile = Assert.Single(loaded.LaunchProfiles);
            Assert.Multiple(
                () => Assert.Equal("GitHub Copilot CLI", profile.Name),
                () => Assert.Equal(AgentToolKind.CopilotCli, profile.AgentTool),
                () => Assert.Equal(profile.Id, loaded.DefaultLaunchProfileId),
                () => Assert.False(File.Exists(Path.Combine(configDir, "settings.json"))));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file whose launch profiles are all unusable (no tool, no name, a custom tool
    ///     without a command) loads with one profile made from the stored agent tool as the global default,
    ///     so there is always a profile to launch with.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_NoUsableProfiles_RepairMakesOne()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"AgentTool\": 1, \"HasUserRepoOrder\": true, \"DefaultLaunchProfileId\": \"b\"," +
                " \"LaunchProfiles\": [ { \"Id\": \"a\", \"Name\": \"No tool\" }, { \"Id\": \"b\", \"Name\": \" \", \"AgentTool\": 0 }," +
                " { \"Id\": \"c\", \"Name\": \"No command\", \"AgentTool\": 3 } ] }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var profile = Assert.Single(loaded.LaunchProfiles);
            Assert.Multiple(
                () => Assert.Equal(("Cursor", AgentToolKind.Cursor), (profile.Name, profile.AgentTool!.Value)),
                () => Assert.Equal(profile.Id, loaded.DefaultLaunchProfileId));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the migrated settings, once saved, hold the launch profile and none of the agent tool
    ///     values older versions stored (no top-level <c>AgentTool</c>, <c>CustomAgentCommand</c> or
    ///     <c>AgentToolArguments</c>), and load again unchanged without a second migration.
    /// </summary>
    [Fact]
    public void SettingsStore_SaveAfterMigration_WritesNoLegacyAgentToolValues()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"AgentTool\": 3, \"CustomAgentCommand\": \"my-agent\", \"AgentToolArguments\": { \"Custom\": \"--x\" }," +
                " \"HasUserRepoOrder\": true }");
            var migrated = SettingsStore.Load(configDir);

            // Act
            SettingsStore.Save(migrated, configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));
            var reloaded = SettingsStore.Load(configDir);

            // Assert
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var names = document.RootElement.EnumerateObject().Select(member => member.Name).ToList();
            var profile = Assert.Single(reloaded.LaunchProfiles);
            Assert.Multiple(
                () => Assert.DoesNotContain("AgentTool", names),
                () => Assert.DoesNotContain("CustomAgentCommand", names),
                () => Assert.DoesNotContain("AgentToolArguments", names),
                () => Assert.Contains("LaunchProfiles", names),
                () => Assert.Equal(migrated.LaunchProfiles[0].Id, profile.Id),
                () => Assert.Equal(("Custom command", "my-agent", "--x"), (profile.Name, profile.CustomCommand, profile.Arguments)),
                () => Assert.Equal(profile.Id, reloaded.DefaultLaunchProfileId));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a released-format file that is loaded but never saved is left as it is (the legacy
    ///     values stay in the file), so each load migrates it again to an equivalent profile (same name,
    ///     tool, custom command and arguments, though a new id); and that once the migrated settings are
    ///     saved, every later load keeps the saved profile's id.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_LegacyFileNotSaved_MigratesEquivalentlyEachTimeAndKeepsIdOnceSaved()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var filePath = Path.Combine(configDir, "settings.json");
            const string legacyText =
                "{ \"AgentTool\": 3, \"CustomAgentCommand\": \"my-agent --y\", \"AgentToolArguments\": { \"Custom\": \"--x\" }," +
                " \"HasUserRepoOrder\": true }";
            File.WriteAllText(filePath, legacyText);

            // Act: load twice without saving, then save and load twice more
            var first = SettingsStore.Load(configDir);
            var second = SettingsStore.Load(configDir);
            var textAfterLoads = File.ReadAllText(filePath);
            SettingsStore.Save(second, configDir);
            var afterSave = SettingsStore.Load(configDir);
            var afterSaveAgain = SettingsStore.Load(configDir);

            // Assert
            var firstProfile = Assert.Single(first.LaunchProfiles);
            var secondProfile = Assert.Single(second.LaunchProfiles);
            var savedProfile = Assert.Single(afterSave.LaunchProfiles);
            var savedAgainProfile = Assert.Single(afterSaveAgain.LaunchProfiles);
            Assert.Multiple(
                () => Assert.Equal(legacyText, textAfterLoads),
                () => Assert.Equal(
                    ("Custom command", AgentToolKind.Custom, "my-agent --y", "--x"),
                    (firstProfile.Name, firstProfile.AgentTool!.Value, firstProfile.CustomCommand, firstProfile.Arguments)),
                () => Assert.Equal(
                    (firstProfile.Name, firstProfile.AgentTool, firstProfile.CustomCommand, firstProfile.Arguments),
                    (secondProfile.Name, secondProfile.AgentTool, secondProfile.CustomCommand, secondProfile.Arguments)),
                () => Assert.Equal(firstProfile.Id, first.DefaultLaunchProfileId),
                () => Assert.Equal(secondProfile.Id, second.DefaultLaunchProfileId),
                () => Assert.Equal(secondProfile.Id, savedProfile.Id),
                () => Assert.Equal(secondProfile.Id, savedAgainProfile.Id),
                () => Assert.Equal(secondProfile.Id, afterSaveAgain.DefaultLaunchProfileId),
                () => Assert.Equal(
                    (secondProfile.Name, secondProfile.AgentTool, secondProfile.CustomCommand, secondProfile.Arguments),
                    (savedAgainProfile.Name, savedAgainProfile.AgentTool, savedAgainProfile.CustomCommand, savedAgainProfile.Arguments)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that the launch profiles, the global default, the group defaults and a repo's default
    ///     survive a save and a load, with the tool written as a number and nothing written for a repo that
    ///     inherits.
    /// </summary>
    [Fact]
    public void SettingsStore_SaveThenLoad_LaunchProfilesAndDefaults_RoundTrip()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                LaunchProfiles =
                [
                    new LaunchProfile { Id = "p1", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" },
                    new LaunchProfile { Id = "p2", Name = "My script", AgentTool = AgentToolKind.Custom, CustomCommand = "\"C:\\tools\\agent.exe\"" }
                ],
                DefaultLaunchProfileId = "p1",
                GroupLaunchProfiles = new Dictionary<string, string> { ["Client"] = "p2" },
                RecentRepos =
                [
                    new RecentRepo { Path = @"C:\repos\a", GroupName = "Client", LaunchProfileId = "p1" },
                    new RecentRepo { Path = @"C:\repos\b", GroupName = "Sandbox" }
                ]
            };

            // Act
            SettingsStore.Save(settings, configDir);
            var loaded = SettingsStore.Load(configDir);
            var json = File.ReadAllText(Path.Combine(configDir, "settings.json"));

            // Assert
            Assert.Multiple(
                () => Assert.Equal(["p1", "p2"], loaded.LaunchProfiles.Select(profile => profile.Id)),
                () => Assert.Equal(["Review", "My script"], loaded.LaunchProfiles.Select(profile => profile.Name)),
                () => Assert.Equal(AgentToolKind.Custom, loaded.LaunchProfiles[1].AgentTool),
                () => Assert.Equal("\"C:\\tools\\agent.exe\"", loaded.LaunchProfiles[1].CustomCommand),
                () => Assert.Equal("--agent reviewer", loaded.LaunchProfiles[0].Arguments),
                () => Assert.Equal("p1", loaded.DefaultLaunchProfileId),
                () => Assert.Equal("p2", loaded.FindGroupLaunchProfile("client")),
                () => Assert.Null(loaded.FindGroupLaunchProfile("Sandbox")),
                () => Assert.Equal("p1", loaded.RecentRepos[0].LaunchProfileId),
                () => Assert.Null(loaded.RecentRepos[1].LaunchProfileId),
                () => Assert.Contains("\"AgentTool\": 2", json, StringComparison.Ordinal),
                () => Assert.Equal(1, CountOccurrences(json, "\"LaunchProfileId\"")));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that damaged launch profile values load without failing: profile list entries that are not
    ///     objects (a number, text, a nested list and null), members of the wrong type and a tool given by
    ///     name or by an unknown number; and that references to profiles that were dropped, and group
    ///     defaults of groups that do not exist, are forgotten, the global default then naming the first
    ///     profile.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_DamagedLaunchProfiles_LoadsAndRepairs()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                """
                {
                  "LaunchProfiles": [
                    5, "text", [ 1 ], null,
                    { "Id": "a", "Name": "Review", "AgentTool": "claudeCode", "Arguments": 7 },
                    { "Id": "b", "Name": "Broken", "AgentTool": 99 },
                    { "Id": { "x": 1 }, "Name": "No id", "AgentTool": 0 }
                  ],
                  "DefaultLaunchProfileId": "b",
                  "GroupLaunchProfiles": { "Work": "a", "Gone": "a", "Other": "b" },
                  "RecentRepos": [ { "Path": "C:\\repos\\a", "GroupName": "Work", "LaunchProfileId": 3 },
                                   { "Path": "C:\\repos\\b", "GroupName": "Other", "LaunchProfileId": "b" } ],
                  "KeepShellOpen": false
                }
                """);

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.False(loaded.KeepShellOpen),
                () => Assert.Equal(["Review", "No id"], loaded.LaunchProfiles.Select(profile => profile.Name)),
                () => Assert.Equal(AgentToolKind.ClaudeCode, loaded.LaunchProfiles[0].AgentTool),
                () => Assert.Null(loaded.LaunchProfiles[0].Arguments),
                () => Assert.False(string.IsNullOrEmpty(loaded.LaunchProfiles[1].Id)),
                () => Assert.Equal("a", loaded.DefaultLaunchProfileId),
                () => Assert.Equal("a", loaded.FindGroupLaunchProfile("Work")),
                () => Assert.Null(loaded.FindGroupLaunchProfile("Gone")),
                () => Assert.Null(loaded.FindGroupLaunchProfile("Other")),
                () => Assert.All(loaded.RecentRepos, repo => Assert.Null(repo.LaunchProfileId)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a profile list that is not a list (a number, text, a Boolean, null or an object, whole
    ///     with its nested members) reads as empty without disturbing the members after it, so the load
    ///     then makes the one default GitHub Copilot CLI profile, the global default naming it.
    /// </summary>
    /// <param name="listJson">The value of the <c>LaunchProfiles</c> member.</param>
    [Theory]
    [InlineData("5")]
    [InlineData("\"text\"")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{ \"Id\": \"a\", \"Nested\": { \"x\": [ 1, 2 ] } }")]
    public void SettingsStore_Load_LaunchProfilesNotAList_ReadsAsEmptyAndMakesDefaultProfile(string listJson)
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"LaunchProfiles\": " + listJson + ", \"KeepShellOpen\": false }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            var profile = Assert.Single(loaded.LaunchProfiles);
            Assert.Multiple(
                () => Assert.False(loaded.KeepShellOpen),
                () => Assert.Equal("GitHub Copilot CLI", profile.Name),
                () => Assert.Equal(AgentToolKind.CopilotCli, profile.AgentTool),
                () => Assert.Equal(profile.Id, loaded.DefaultLaunchProfileId));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Counts the occurrences of a text in another.
    /// </summary>
    /// <param name="text">The text to search.</param>
    /// <param name="value">The text to count.</param>
    /// <returns>The number of non-overlapping occurrences.</returns>
    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    ///     Creates a fresh, empty temporary directory to act as the settings directory.
    /// </summary>
    /// <returns>The directory's path.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlSettingsProfiles-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
