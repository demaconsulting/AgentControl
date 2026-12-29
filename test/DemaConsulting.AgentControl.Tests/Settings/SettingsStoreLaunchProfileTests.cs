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
