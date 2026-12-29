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

using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;
using DemaConsulting.AgentControl.Tests.AgentToolLauncher;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Headless window tests of the launch profiles: the Settings window's row, the launch profile editor,
///     the card's Launch drop-down and the card's and the group header's "Default launch profile" menus.
/// </summary>
/// <remarks>
///     Every window runs under <see cref="HeadlessTestApp"/>; launches go to a
///     <see cref="FakeAgentToolProcessStarter"/>, so no shell is opened. Runs in the <c>RealProcess</c>
///     collection because a card's background repo-state read spawns real git subprocesses.
/// </remarks>
[Collection("RealProcess")]
public sealed class LaunchProfileWindowTests : IDisposable
{
    /// <summary>
    ///     The temporary folders created by the test.
    /// </summary>
    private readonly List<string> _tempPaths = [];

    /// <summary>
    ///     Test that the Settings window offers only the default launch profile picker (real profiles, the
    ///     default selected) on one row with the button that opens the editor: no agent tool picker, custom
    ///     command box or arguments box, since launch profiles are the only way to choose what is launched.
    /// </summary>
    [Fact]
    public void SettingsWindow_ToolsRows_LaunchProfileRowOnly() => HeadlessTestApp.Run(() =>
    {
        // Arrange: a Claude Code profile is the global default
        var settings = new AppSettings
        {
            LaunchProfiles =
            [
                LaunchProfileRules.CreateToolProfile(AgentToolKind.CopilotCli, null, null, "copilot"),
                LaunchProfileRules.CreateToolProfile(AgentToolKind.ClaudeCode, null, "--effort high", "claude")
            ],
            DefaultLaunchProfileId = "claude"
        };
        var viewModel = new SettingsWindowViewModel(settings, _ => Task.CompletedTask);
        var window = new SettingsWindow(viewModel);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var profile = window.FindControl<ComboBox>("DefaultLaunchProfileComboBox")!;
            var manage = window.FindControl<Button>("ManageLaunchProfilesButton")!;

            // Assert
            Assert.Multiple(
                () => Assert.Same(profile.Parent, manage.Parent),
                () => Assert.Null(window.FindControl<ComboBox>("AgentToolComboBox")),
                () => Assert.Null(window.FindControl<TextBox>("AgentToolArgumentsTextBox")),
                () => Assert.Null(window.FindControl<TextBox>("CustomAgentCommandTextBox")),
                () => Assert.Equal(
                    ["GitHub Copilot CLI", "Claude Code"],
                    profile.Items.OfType<LaunchProfileChoice>().Select(choice => choice.Label)),
                () => Assert.Equal("Claude Code", ((LaunchProfileChoice)profile.SelectedItem!).Label));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the launch profile editor's arguments box has the selected profile tool's common flags
    ///     as its tooltip, following the tool when it changes, and that the Remove button is unavailable for
    ///     the last profile with a tooltip saying why.
    /// </summary>
    [Fact]
    public void LaunchProfilesWindow_ArgumentsHelpAndLastProfile_FollowToolAndExplainRemove() => HeadlessTestApp.Run(() =>
    {
        // Arrange: one Claude Code profile
        var editor = new LaunchProfilesViewModel(
            [LaunchProfileRules.CreateToolProfile(AgentToolKind.ClaudeCode, null, null, "claude")]);
        var window = new LaunchProfilesWindow(editor);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var arguments = Assert.Single(window.GetVisualDescendantsOf<TextBox>("LaunchProfileArgumentsTextBox"));
            var remove = window.FindControl<Button>("RemoveLaunchProfileButton")!;
            Assert.Equal(AgentToolCatalog.GetArgumentsHelp(AgentToolKind.ClaudeCode), ToolTip.GetTip(arguments));

            // Act: the profile launches another tool
            editor.SelectedProfile!.AgentTool = AgentToolKind.CopilotCli;
            Dispatcher.UIThread.RunJobs();

            // Assert
            Assert.Multiple(
                () => Assert.Equal(AgentToolCatalog.GetArgumentsHelp(AgentToolKind.CopilotCli), ToolTip.GetTip(arguments)),
                () => Assert.False(remove.IsEffectivelyEnabled),
                () => Assert.Equal(LaunchProfilesViewModel.LastProfileToolTipText, ToolTip.GetTip(remove)));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the Settings window's "Profiles..." button opens the launch profile editor as a dialog,
    ///     and that adding a profile there and choosing OK adds it to the default launch profile picker.
    /// </summary>
    [Fact]
    public void SettingsWindow_ManageLaunchProfiles_EditorAddsProfile() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var viewModel = new SettingsWindowViewModel(new AppSettings(), _ => Task.CompletedTask);
        var window = new SettingsWindow(viewModel);
        window.Show();
        try
        {
            // Act: open the editor, add a profile, name it and choose OK
            DialogWindowTests.Click(window, "ManageLaunchProfilesButton");
            Dispatcher.UIThread.RunJobs();
            var editor = Assert.Single(window.OwnedWindows.OfType<LaunchProfilesWindow>());
            DialogWindowTests.Click(editor, "AddLaunchProfileButton");
            Dispatcher.UIThread.RunJobs();
            var name = Assert.Single(editor.GetVisualDescendantsOf<TextBox>("LaunchProfileNameTextBox"));
            name.Text = "Review";
            DialogWindowTests.Click(editor, "SaveLaunchProfilesButton");
            Dispatcher.UIThread.RunJobs();

            // Assert: the editor closed and the profile is in the picker
            Assert.Empty(window.OwnedWindows.OfType<LaunchProfilesWindow>());
            Assert.Equal(["GitHub Copilot CLI", "Review"], viewModel.DefaultLaunchProfileChoices.Select(choice => choice.Label));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the card's Launch drop-down lists the profiles and that choosing one launches once with
    ///     its tool and arguments, leaving the repo's stored default unchanged.
    /// </summary>
    [Fact]
    public void MainWindow_LaunchProfileMenu_ChoiceLaunchesOnceAndKeepsDefault() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange
        var starter = new FakeAgentToolProcessStarter();
        var (window, viewModel) = CreateWindow(starter, group: null);
        try
        {
            var card = Assert.Single(viewModel.RepoCards);
            var button = Assert.Single(window.GetVisualDescendantsOf<Button>("LaunchProfileMenuButton"));
            Assert.Equal("Launch with another launch profile", AutomationProperties.GetName(button));
            var flyout = (MenuFlyout)button.Flyout!;
            await WaitUntilAsync(() => card.LaunchCommand.CanExecute(null));

            // Act: open the drop-down and choose Review
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var entries = flyout.Items.OfType<MenuItem>().ToList();
            var review = Assert.Single(entries, entry => AutomationProperties.GetName(entry) == "Review");
            review.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            flyout.Hide();
            await WaitUntilAsync(() => starter.Started.Count == 1 && !card.IsBusy);

            // Assert
            Assert.Multiple(
                () => Assert.All(entries, entry => Assert.Equal("LaunchWithProfileItem", AutomationProperties.GetAutomationId(entry))),
                () => Assert.Equal(["GitHub Copilot CLI", "Review"], entries.Select(AutomationProperties.GetName)),
                () => Assert.Empty(flyout.Items.OfType<Separator>()),
                () => Assert.Equal("/S /C \"claude --agent reviewer\"", starter.Started[0].Arguments),
                () => Assert.Null(card.LaunchProfileId),
                () => Assert.Equal("Launch Copilot", card.LaunchButtonText));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the card's Launch drop-down, opened through UI Automation as a FlaUI test or a screen
    ///     reader opens it, shows its entries in the pop-up every time it opens: the entries are built when
    ///     the menu opens, and a menu that started empty would open as an empty strip.
    /// </summary>
    [Fact]
    public void MainWindow_LaunchProfileMenu_OpenedThroughAutomation_ShowsEntries() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, _) = CreateWindow(new FakeAgentToolProcessStarter(), group: null);
        try
        {
            var button = Assert.Single(window.GetVisualDescendantsOf<Button>("LaunchProfileMenuButton"));
            var invoke = ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>();
            Assert.NotNull(invoke);
            var flyout = (MenuFlyout)button.Flyout!;
            for (var open = 0; open < 2; open++)
            {
                // Act: open the drop-down the way UI Automation does
                invoke.Invoke();
                Dispatcher.UIThread.RunJobs();

                // Assert: each entry is in the pop-up, laid out
                var entries = flyout.Items.OfType<MenuItem>().ToList();
                Assert.Equal(["GitHub Copilot CLI", "Review"], entries.Select(AutomationProperties.GetName));
                Assert.All(entries, entry =>
                {
                    Assert.NotNull(TopLevel.GetTopLevel(entry));
                    Assert.True(entry.Bounds.Height > 0);
                });
                flyout.Hide();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the card's "Default launch profile" submenu sets the repo's default, which the Launch
    ///     button then names.
    /// </summary>
    [Fact]
    public void MainWindow_CardDefaultLaunchProfileMenu_SetsRepoDefault() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, viewModel) = CreateWindow(new FakeAgentToolProcessStarter(), group: null);
        try
        {
            var card = Assert.Single(viewModel.RepoCards);
            var button = window.GetVisualDescendantsOf<Button>("MoreActionsButton").First();
            var flyout = (MenuFlyout)button.Flyout!;

            // Act: open the card menu and choose Review in the submenu
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var submenu = flyout.Items.OfType<MenuItem>().Single(item => item.Name == "LaunchProfileMenuItem");
            var entries = submenu.Items.OfType<MenuItem>().ToList();
            Assert.Equal(
                ["Inherit (now: GitHub Copilot CLI)", "GitHub Copilot CLI", "Review"],
                entries.Select(AutomationProperties.GetName));
            Assert.Single(submenu.Items.OfType<Separator>());
            Assert.All(entries, entry => Assert.Equal("LaunchProfileChoiceItem", AutomationProperties.GetAutomationId(entry)));
            entries[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            flyout.Hide();

            // Assert
            Assert.Equal("review", card.LaunchProfileId);
            Assert.Equal("Launch Claude", Assert.Single(window.GetVisualDescendantsOf<TextBlock>("LaunchButtonText")).Text);

            // Assert: the choice is only in the settings; nothing was written into the repository
            Assert.Empty(Directory.GetFileSystemEntries(card.RepoPath));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that the card's Launch button launches the default launch profile's agent tool with the
    ///     profile's arguments appended to its command.
    /// </summary>
    [Fact]
    public void MainWindow_LaunchButton_AppendsArgumentsOfDefaultProfile() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: arguments for the default profile (GitHub Copilot CLI)
        var starter = new FakeAgentToolProcessStarter();
        var (window, viewModel) = CreateWindow(starter, group: null, "--model m --agent a");
        try
        {
            var card = Assert.Single(viewModel.RepoCards);
            await WaitUntilAsync(() => card.LaunchCommand.CanExecute(null));

            // Act: the button's command, as a click runs it
            var button = Assert.Single(window.GetVisualDescendantsOf<Button>("LaunchButton"));
            button.Command!.Execute(button.CommandParameter);
            await WaitUntilAsync(() => starter.Started.Count == 1 && !card.IsBusy);

            // Assert
            Assert.Equal("/S /C \"copilot --model m --agent a\"", starter.Started[0].Arguments);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that a group header's "Default launch profile" submenu sets the group's default, which the
    ///     group's card then launches with.
    /// </summary>
    [Fact]
    public void MainWindow_GroupDefaultLaunchProfileMenu_SetsGroupDefault() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var (window, viewModel) = CreateWindow(new FakeAgentToolProcessStarter(), group: "Work");
        try
        {
            var card = Assert.Single(viewModel.RepoCards);
            var button = Assert.Single(window.GetVisualDescendantsOf<Button>("GroupHeaderMenuButton"), candidate => candidate.IsVisible);
            var flyout = (MenuFlyout)button.Flyout!;

            // Act: open the group menu and choose Review in the submenu
            flyout.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var submenu = flyout.Items.OfType<MenuItem>().Single(item => item.Name == "GroupLaunchProfileMenuItem");
            var review = submenu.Items.OfType<MenuItem>().Single(entry => AutomationProperties.GetName(entry) == "Review");
            Assert.Equal("GroupLaunchProfileChoiceItem", AutomationProperties.GetAutomationId(review));
            review.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            flyout.Hide();

            // Assert
            Assert.Equal("review", viewModel.Settings.FindGroupLaunchProfile("Work"));
            Assert.Contains("from the group Work", card.LaunchTooltip, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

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
                // A git started by the background check may still hold the folder; harmless
            }
        }
    }

    /// <summary>
    ///     Runs the UI thread's jobs until the condition holds (or about thirty seconds passed), then asserts it.
    /// </summary>
    /// <param name="condition">The condition to wait for.</param>
    /// <returns>A task that completes when the condition holds.</returns>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 1200 && !condition(); attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }

    /// <summary>
    ///     Shows a main window over one repo with the GitHub Copilot CLI launch profile (the global default)
    ///     and a Review launch profile, launching through the Command shell into a recording starter.
    /// </summary>
    /// <param name="starter">The recording process starter.</param>
    /// <param name="group">The repo's group, or <see langword="null"/>.</param>
    /// <param name="arguments">The arguments of the default profile, or <see langword="null"/> for none.</param>
    /// <returns>The shown window and its view model.</returns>
    private (MainWindow Window, MainWindowViewModel ViewModel) CreateWindow(
        FakeAgentToolProcessStarter starter, string? group, string? arguments = null)
    {
        var settings = new AppSettings
        {
            CheckForUpdates = false,
            ShellPreference = "cmd",
            KeepShellOpen = false,
            LaunchProfiles =
            [
                LaunchProfileRules.CreateToolProfile(AgentToolKind.CopilotCli, null, arguments, "copilot"),
                new LaunchProfile { Id = "review", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" }
            ],
            DefaultLaunchProfileId = "copilot",
            RecentRepos = [new RecentRepo { Path = CreateTempDirectory(), GroupName = group }]
        };
        var viewModel = new MainWindowViewModel(
            settings, configDirectory: CreateTempDirectory(),
            processStarter: starter, shellDetector: FakeAgentToolProcessStarter.CreateShellDetector());
        var window = new MainWindow { DataContext = viewModel, Width = 900, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, viewModel);
    }

    /// <summary>
    ///     Creates an empty temporary folder that is deleted when the test ends.
    /// </summary>
    /// <returns>The folder's path.</returns>
    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "AgentControlLaunchProfileWindow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempPaths.Add(path);
        return path;
    }
}
