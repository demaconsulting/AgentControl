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
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;
using DemaConsulting.AgentControl.Tests.PackageCredentials;
using Microsoft.Extensions.Logging;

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
    ///     Test that a launch appends the arguments of the default launch profile after its tool's command,
    ///     and that choosing another default launch profile uses that profile's own tool and arguments.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchCommand_DefaultProfile_AppendsItsArguments()
    {
        // Arrange: a profile for each of two tools, the first the default
        var settings = new AppSettings
        {
            ShellPreference = "cmd",
            KeepShellOpen = false,
            LaunchProfiles =
            [
                LaunchProfileRules.CreateToolProfile(AgentToolKind.CopilotCli, null, "--model m --agent a", "copilot"),
                LaunchProfileRules.CreateToolProfile(AgentToolKind.ClaudeCode, null, "--effort high", "claude")
            ],
            DefaultLaunchProfileId = "copilot"
        };
        var starter = new FakeAgentToolProcessStarter();
        var card = CreateCard(new RecentRepo { Path = CreateTempDirectory() }, settings, starter);

        // Act: launch, choose the other default, launch again
        await card.LaunchCommand.ExecuteAsync();
        settings.DefaultLaunchProfileId = "claude";
        await card.LaunchCommand.ExecuteAsync();

        // Assert
        Assert.Equal(2, starter.Started.Count);
        Assert.Multiple(
            () => Assert.Equal("/S /C \"copilot --model m --agent a\"", starter.Started[0].Arguments),
            () => Assert.Equal("/S /C \"claude --effort high\"", starter.Started[1].Arguments));
    }

    /// <summary>
    ///     Test that a custom-command launch profile gets its arguments appended to its command.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchCommand_CustomCommandWithArguments_AppendsArguments()
    {
        // Arrange
        var settings = new AppSettings
        {
            ShellPreference = "pwsh",
            KeepShellOpen = false,
            LaunchProfiles = LaunchProfileTestData.Tool(AgentToolKind.Custom, "my-agent --flag", "--profile-marker")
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
    ///     Test that a launch uses the resolved launch profile: the repo's own, else its group's (or the
    ///     group it is inside), else the Settings default, with the profile's tool, command and arguments.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchCommand_ResolvedProfile_LaunchesItsToolAndArguments()
    {
        // Arrange: Child inside Parent; Parent chose Review; the Settings default is Quick fix
        var settings = CreateProfileSettings();
        settings.GroupParents = new Dictionary<string, string> { ["Child"] = "Parent", ["Parent"] = "" };
        settings.GroupLaunchProfiles = new Dictionary<string, string> { ["Parent"] = "review" };
        settings.DefaultLaunchProfileId = "quick";
        var starter = new FakeAgentToolProcessStarter();
        var own = CreateCard(new RecentRepo { Path = CreateTempDirectory(), GroupName = "Child", LaunchProfileId = "script" }, settings, starter);
        var nested = CreateCard(new RecentRepo { Path = CreateTempDirectory(), GroupName = "Child" }, settings, starter);
        var loose = CreateCard(new RecentRepo { Path = CreateTempDirectory() }, settings, starter);

        // Act
        await own.LaunchCommand.ExecuteAsync();
        await nested.LaunchCommand.ExecuteAsync();
        await loose.LaunchCommand.ExecuteAsync();

        // Assert
        Assert.Equal(3, starter.Started.Count);
        Assert.Multiple(
            () => Assert.Equal("/S /C \"my-agent --profile-marker\"", starter.Started[0].Arguments),
            () => Assert.Equal("/S /C \"claude --agent reviewer\"", starter.Started[1].Arguments),
            () => Assert.Equal("/S /C \"copilot --model m\"", starter.Started[2].Arguments));
    }

    /// <summary>
    ///     Test that launching once with another profile uses that profile for that launch only: the stored
    ///     default is unchanged, a profile removed in the meantime launches the resolved profile, and the next
    ///     plain launch uses the resolved profile again.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchWithProfileAsync_OtherProfile_UsedOnceDefaultUnchanged()
    {
        // Arrange: a repo whose default is Quick fix
        var settings = CreateProfileSettings();
        var recent = new RecentRepo { Path = CreateTempDirectory(), LaunchProfileId = "quick" };
        var starter = new FakeAgentToolProcessStarter();
        var card = CreateCard(recent, settings, starter);

        // Act: once with Review, once with a profile that was removed, then a plain launch
        await card.LaunchWithProfileAsync("review");
        await card.LaunchWithProfileAsync("removed");
        await card.LaunchCommand.ExecuteAsync();

        // Assert
        Assert.Equal(3, starter.Started.Count);
        Assert.Multiple(
            () => Assert.Equal("/S /C \"claude --agent reviewer\"", starter.Started[0].Arguments),
            () => Assert.Equal("/S /C \"copilot --model m\"", starter.Started[1].Arguments),
            () => Assert.Equal("/S /C \"copilot --model m\"", starter.Started[2].Arguments),
            () => Assert.Equal("quick", recent.LaunchProfileId),
            () => Assert.Equal("quick", card.LaunchProfileId));
    }

    /// <summary>
    ///     Test that launching once with a null profile reference is refused rather than quietly becoming a
    ///     plain launch.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchWithProfileAsync_NullReference_ThrowsArgumentNullException()
    {
        // Arrange
        var settings = CreateProfileSettings();
        var recent = new RecentRepo { Path = CreateTempDirectory() };
        var starter = new FakeAgentToolProcessStarter();
        var card = CreateCard(recent, settings, starter);

        // Act
        var exception = await Record.ExceptionAsync(() => card.LaunchWithProfileAsync(null!));

        // Assert
        Assert.Multiple(
            () => Assert.IsType<ArgumentNullException>(exception),
            () => Assert.Empty(starter.Started));
    }

    /// <summary>
    ///     Test that a launch once with another profile that is refused because the card is busy does not
    ///     carry over: the next plain launch uses the profile the repo resolves to.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchWithProfileAsync_CardBusy_NextPlainLaunchUsesResolvedProfile()
    {
        // Arrange: a repo whose default is Quick fix and a card that is busy with its own refresh, which the
        // runner holds
        var settings = CreateProfileSettings();
        var recent = new RecentRepo { Path = CreateTempDirectory(), LaunchProfileId = "quick" };
        settings.RecentRepos.Add(recent);
        var starter = new FakeAgentToolProcessStarter();
        var gate = new GatedBackgroundWorkRunner();
        var card = new RepoCardViewModel(
            recent, () => settings, new PackageVersionCache(),
            processStarter: starter,
            shellDetector: FakeAgentToolProcessStarter.CreateShellDetector(),
            backgroundWork: gate);
        var refresh = card.RefreshAsync(TestContext.Current.CancellationToken);
        await gate.FirstCall;
        Assert.True(card.IsBusy);

        // Act: launch once with Review, which the busy card refuses; then let the refresh end and launch plainly
        await card.LaunchWithProfileAsync("review");
        gate.Release();
        await refresh;
        await card.LaunchCommand.ExecuteAsync();

        // Assert: only the plain launch started a tool, with the resolved profile, not Review
        Assert.Equal("/S /C \"copilot --model m\"", Assert.Single(starter.Started).Arguments);
    }

    /// <summary>
    ///     Test that choosing the repo's default launch profile stores it on the repo, updates the Launch
    ///     label and tooltip, and that an unknown profile is refused.
    /// </summary>
    [Fact]
    public void RepoCardViewModel_SetLaunchProfile_ProfileChosen_ChoiceStoredAndLabelFollows()
    {
        // Arrange
        var settings = CreateProfileSettings();
        var recent = new RecentRepo { Path = CreateTempDirectory() };
        var card = CreateCard(recent, settings, new FakeAgentToolProcessStarter());
        var changed = new List<string?>();
        card.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Launch Copilot", card.LaunchButtonText);
        Assert.Equal("Launch Copilot in this repo with the launch profile Quick fix (the default launch profile)", card.LaunchTooltip);

        // Act
        var chosen = card.SetLaunchProfile("REVIEW");
        var refused = card.SetLaunchProfile("removed");

        // Assert
        Assert.Multiple(
            () => Assert.True(chosen),
            () => Assert.False(refused),
            () => Assert.Equal("review", recent.LaunchProfileId),
            () => Assert.Equal("Launch Claude", card.LaunchButtonText),
            () => Assert.Equal("Launch Claude in this repo with the launch profile Review (set for this repo)", card.LaunchTooltip),
            () => Assert.Contains(nameof(RepoCardViewModel.LaunchButtonText), changed),
            () => Assert.Contains(nameof(RepoCardViewModel.LaunchTooltip), changed));

        // Act / Assert: back to inherit
        Assert.True(card.SetLaunchProfile(null));
        Assert.Null(recent.LaunchProfileId);
    }

    /// <summary>
    ///     Test that a repo whose chosen profile no longer exists launches what it inherits, and that the
    ///     card's menus list the choices with the current one marked.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchProfile_RemovedProfile_FallsBackAndMenusMarkCurrent()
    {
        // Arrange: the repo chose a profile that is gone; the Settings default is Quick fix
        var settings = CreateProfileSettings();
        settings.DefaultLaunchProfileId = "quick";
        var starter = new FakeAgentToolProcessStarter();
        var card = CreateCard(new RecentRepo { Path = CreateTempDirectory(), LaunchProfileId = "removed" }, settings, starter);

        // Act
        await card.LaunchCommand.ExecuteAsync();
        var once = card.GetLaunchOnceChoices();
        var defaults = card.GetDefaultLaunchProfileChoices();

        // Assert
        Assert.Multiple(
            () => Assert.Equal("/S /C \"copilot --model m\"", Assert.Single(starter.Started).Arguments),
            () => Assert.Equal("quick", Assert.Single(once, choice => choice.IsCurrent).ProfileId),
            () => Assert.Equal("Inherit (now: Quick fix)", defaults[0].Label),
            () => Assert.True(defaults[0].IsCurrent));
    }

    /// <summary>
    ///     Test that a launch logs the composed command line as typed, with an environment variable the
    ///     arguments reference logged as the reference and never its value, even while it is set.
    /// </summary>
    [Fact]
    public async Task RepoCardViewModel_LaunchCommand_EnvironmentVariableInArguments_LoggedUnexpanded()
    {
        // Arrange: arguments referencing a set variable, and a factory whose loggers record every message
        // (the card takes its logger when it is created)
        Environment.SetEnvironmentVariable("AGENTCONTROL_TEST_TOKEN", "secret-value-123");
        try
        {
            var settings = new AppSettings
            {
                ShellPreference = "pwsh",
                KeepShellOpen = false,
                LaunchProfiles = LaunchProfileTestData.Tool(
                    AgentToolKind.CopilotCli, arguments: "--token $env:AGENTCONTROL_TEST_TOKEN --model m")
            };
            var starter = new FakeAgentToolProcessStarter();
            var logger = new ListLogger();
            var previousFactory = AppLogging.Factory;
            RepoCardViewModel card;
            AppLogging.Factory = new SingleLoggerFactory(logger);
            try
            {
                card = CreateCard(new RecentRepo { Path = CreateTempDirectory() }, settings, starter);
            }
            finally
            {
                AppLogging.Factory = previousFactory;
            }

            // Act
            await card.LaunchCommand.ExecuteAsync();

            // Assert: passed and logged as the reference, never the value
            Assert.Equal(
                ["-NoLogo", "-Command", "copilot --token $env:AGENTCONTROL_TEST_TOKEN --model m"],
                Assert.Single(starter.Started).ArgumentList);
            Assert.Contains(
                logger.Snapshot(),
                line => line.Contains("copilot --token $env:AGENTCONTROL_TEST_TOKEN --model m", StringComparison.Ordinal));
            Assert.All(logger.Snapshot(), line => Assert.DoesNotContain("secret-value-123", line, StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTCONTROL_TEST_TOKEN", null);
        }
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
    ///     Creates settings with three launch profiles (Review: Claude Code; Quick fix: GitHub Copilot CLI;
    ///     My script: a custom command), Quick fix the global default, and the Command shell that ends with
    ///     the tool.
    /// </summary>
    /// <returns>The settings, with no repo yet.</returns>
    private static AppSettings CreateProfileSettings() => new()
    {
        ShellPreference = "cmd",
        KeepShellOpen = false,
        DefaultLaunchProfileId = "quick",
        LaunchProfiles =
        [
            new LaunchProfile { Id = "review", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" },
            new LaunchProfile { Id = "quick", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli, Arguments = "--model m" },
            new LaunchProfile { Id = "script", Name = "My script", AgentTool = AgentToolKind.Custom, CustomCommand = "my-agent", Arguments = "--profile-marker" }
        ]
    };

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

    /// <summary>
    ///     A logger factory whose every logger is one recording logger.
    /// </summary>
    /// <param name="logger">The logger handed out.</param>
    private sealed class SingleLoggerFactory(ILogger logger) : ILoggerFactory
    {
        /// <inheritdoc />
        public void AddProvider(ILoggerProvider provider)
        {
            // Every logger is the one given
        }

        /// <inheritdoc />
        public ILogger CreateLogger(string categoryName) => logger;

        /// <inheritdoc />
        public void Dispose()
        {
            // Nothing to release
        }
    }
}
