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
///     Tests of how <see cref="SettingsStore"/> persists and reads the agent tool arguments and the
///     launch profiles, including that damaged or unexpected values never fail the load.
/// </summary>
public class SettingsStoreLaunchProfileTests
{
    /// <summary>
    ///     Test that the arguments of each tool survive a save and a load.
    /// </summary>
    [Fact]
    public void SettingsStore_SaveThenLoad_AgentToolArguments_RoundTrip()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            var settings = new AppSettings
            {
                AgentToolArguments = new Dictionary<string, string>
                {
                    ["CopilotCli"] = "--model m --reasoning-effort high",
                    ["ClaudeCode"] = "--model opus[1m]"
                }
            };

            // Act
            SettingsStore.Save(settings, configDir);
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Equal("--model m --reasoning-effort high", loaded.GetAgentToolArguments(AgentToolKind.CopilotCli)),
                () => Assert.Equal("--model opus[1m]", loaded.GetAgentToolArguments(AgentToolKind.ClaudeCode)),
                () => Assert.Null(loaded.GetAgentToolArguments(AgentToolKind.Cursor)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that a settings file written before arguments existed loads with no arguments for any
    ///     tool.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_FileWithoutArguments_HasNoArguments()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(configDir, "settings.json"), "{ \"AgentTool\": 2 }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Equal(AgentToolKind.ClaudeCode, loaded.AgentTool),
                () => Assert.Empty(loaded.AgentToolArguments),
                () => Assert.Null(loaded.GetAgentToolArguments(AgentToolKind.ClaudeCode)));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that damaged arguments (a value that is not an object, entries that are not strings,
    ///     keys that name no tool, arguments over several lines) load without failing and are repaired.
    /// </summary>
    /// <param name="argumentsJson">The JSON text of the damaged value.</param>
    /// <param name="expectedCopilot">The expected Copilot arguments after the load, or null.</param>
    [Theory]
    [InlineData("null", null)]
    [InlineData("42", null)]
    [InlineData("[ \"--model m\" ]", null)]
    [InlineData("{ \"CopilotCli\": 5, \"Cursor\": { \"a\": 1 } }", null)]
    [InlineData("{ \"Unknown\": \"--x\", \"copilotcli\": \"--model m\\n--agent a\" }", "--model m --agent a")]
    public void SettingsStore_Load_DamagedArguments_LoadsAndRepairs(string argumentsJson, string? expectedCopilot)
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"AgentToolArguments\": " + argumentsJson + ", \"KeepShellOpen\": false }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert: the value after the damaged one is still read
            Assert.Multiple(
                () => Assert.False(loaded.KeepShellOpen),
                () => Assert.Equal(expectedCopilot, loaded.GetAgentToolArguments(AgentToolKind.CopilotCli)),
                () => Assert.DoesNotContain("Unknown", loaded.AgentToolArguments.Keys));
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
                GroupLaunchProfiles = new Dictionary<string, string> { ["Client"] = "p2", ["Sandbox"] = "default" },
                RecentRepos =
                [
                    new RecentRepo { Path = @"C:\repos\a", GroupName = "Client", LaunchProfileId = "default" },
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
                () => Assert.Equal("default", loaded.FindGroupLaunchProfile("Sandbox")),
                () => Assert.Equal("default", loaded.RecentRepos[0].LaunchProfileId),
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
    ///     Test that a settings file written before launch profiles existed loads with none, every level
    ///     inheriting.
    /// </summary>
    [Fact]
    public void SettingsStore_Load_FileWithoutLaunchProfiles_HasNoneAndNoDefaults()
    {
        // Arrange
        var configDir = CreateTempDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "settings.json"),
                "{ \"RecentRepos\": [ { \"Path\": \"C:\\\\repos\\\\a\", \"GroupName\": \"Work\" } ] }");

            // Act
            var loaded = SettingsStore.Load(configDir);

            // Assert
            Assert.Multiple(
                () => Assert.Empty(loaded.LaunchProfiles),
                () => Assert.Null(loaded.DefaultLaunchProfileId),
                () => Assert.Empty(loaded.GroupLaunchProfiles),
                () => Assert.Null(Assert.Single(loaded.RecentRepos).LaunchProfileId));
        }
        finally
        {
            Directory.Delete(configDir, recursive: true);
        }
    }

    /// <summary>
    ///     Test that damaged launch profile values load without failing: a profile list that is not a list,
    ///     entries that are not objects, members of the wrong type and a tool given by name or by an unknown
    ///     number; and that references to profiles that were dropped, and group defaults of groups that do not
    ///     exist, are forgotten.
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
                    { "Id": "a", "Name": "Review", "AgentTool": "claudecode", "Arguments": 7 },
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
                () => Assert.Null(loaded.DefaultLaunchProfileId),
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
