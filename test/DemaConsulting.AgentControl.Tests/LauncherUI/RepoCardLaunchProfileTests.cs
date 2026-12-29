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
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests of how <see cref="RepoCardViewModel"/> launches with the agent tool arguments and the
///     launch profiles, and how its Launch label and tooltip describe them.
/// </summary>
/// <remarks>
///     The process is started through a <see cref="FakeAgentToolProcessStarter"/> with a deterministic
///     shell, so no shell is ever opened. The repos have no pin, so the launch never reads a package.
/// </remarks>
[Collection("RealProcess")]
public sealed class RepoCardLaunchProfileTests : IDisposable
{
    /// <summary>
    ///     The temporary folders created by the test, deleted when it ends.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that a launch appends the arguments of the tool chosen in Settings after its command, and
    ///     that switching the tool uses that tool's own arguments.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchCommand_ToolArguments_AppendsArgumentsOfChosenTool()
    {
        // Arrange: arguments stored for two tools
        var settings = new AppSettings
        {
            AgentTool = AgentToolKind.CopilotCli,
            ShellPreference = "cmd",
            KeepShellOpen = false,
            AgentToolArguments = new Dictionary<string, string>
            {
                ["CopilotCli"] = "--model m --agent a",
                ["ClaudeCode"] = "--effort high"
            }
        };
        var starter = new FakeAgentToolProcessStarter();
        var card = CreateCard(new RecentRepo { Path = CreateTempDirectory() }, settings, starter);

        // Act: launch, switch the tool, launch again
        await card.LaunchCommand.ExecuteAsync();
        settings.AgentTool = AgentToolKind.ClaudeCode;
        await card.LaunchCommand.ExecuteAsync();

        // Assert
        Assert.Equal(2, starter.Started.Count);
        Assert.Multiple(
            () => Assert.Equal(["/C", "copilot --model m --agent a"], starter.Started[0].ArgumentList),
            () => Assert.Equal(["/C", "claude --effort high"], starter.Started[1].ArgumentList));
    }

    /// <summary>
    ///     Test that the custom command gets the arguments stored for the custom tool appended.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchCommand_CustomCommandWithArguments_AppendsArguments()
    {
        // Arrange
        var settings = new AppSettings
        {
            AgentTool = AgentToolKind.Custom,
            CustomAgentCommand = "my-agent --flag",
            ShellPreference = "pwsh",
            KeepShellOpen = false,
            AgentToolArguments = new Dictionary<string, string> { ["Custom"] = "--profile-marker" }
        };
        var starter = new FakeAgentToolProcessStarter();
        var card = CreateCard(new RecentRepo { Path = CreateTempDirectory() }, settings, starter);

        // Act
        await card.LaunchCommand.ExecuteAsync();

        // Assert
        var started = Assert.Single(starter.Started);
        Assert.Equal(["-NoLogo", "-Command", "my-agent --flag --profile-marker"], started.ArgumentList);
    }

    /// <summary>
    ///     Deletes the temporary folders the test created.
    /// </summary>
    public void Dispose()
    {
        foreach (var path in _tempPaths.Where(Directory.Exists))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    ///     Creates a card over a settings entry whose launches are recorded and never start a process.
    /// </summary>
    /// <param name="recent">The settings entry; added to <paramref name="settings"/> when missing.</param>
    /// <param name="settings">The settings the card reads.</param>
    /// <param name="starter">The recording process starter.</param>
    /// <returns>The card, not refreshed.</returns>
    private static RepoCardViewModel CreateCard(RecentRepo recent, AppSettings settings, FakeAgentToolProcessStarter starter)
    {
        if (!settings.RecentRepos.Contains(recent))
        {
            settings.RecentRepos.Add(recent);
        }

        return new RepoCardViewModel(
            recent, () => settings, new PackageVersionCache(),
            processStarter: starter,
            shellDetector: FakeAgentToolProcessStarter.CreateShellDetector());
    }

    /// <summary>
    ///     Creates an empty temporary folder that is deleted when the test ends.
    /// </summary>
    /// <returns>The folder's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlLaunchProfile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
