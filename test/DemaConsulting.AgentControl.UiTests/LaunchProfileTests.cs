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

using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace DemaConsulting.AgentControl.UiTests;

/// <summary>
///     End-to-end test of the launch profiles: the card's Launch drop-down launches once with another
///     profile, appending that profile's arguments, without changing the repo's stored default; and settings
///     written by the released version, before launch profiles existed, launch the same command afterwards.
/// </summary>
/// <remarks>
///     The profile runs the arg-logger stub (the same custom command every UI test uses) with an extra
///     marker argument, so the stub's record shows which profile launched it.
/// </remarks>
public sealed class LaunchProfileTests
{
    /// <summary>
    ///     The extra argument of the seeded launch profile.
    /// </summary>
    private const string ProfileMarkerArgument = "--profile-marker";

    /// <summary>
    ///     Choosing a launch profile in the card's Launch drop-down launches the agent tool once with that
    ///     profile's arguments, and the settings file gains no per-repo default.
    /// </summary>
    [Fact]
    public void LaunchProfileMenuButton_ChooseProfile_LaunchesOnceWithItsArgumentsAndKeepsDefault()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: a Review profile, after the seeded default profile, that runs the stub with an extra
        // marker argument
        var stubCommand = TestSettingsWriter.AgentStubCommand(TestPaths.ResolveArgLoggerStubExe());
        using var context = new AgentControlTestContext(
            customizeSettings: (settings, _) => ((List<object>)settings["LaunchProfiles"]!).Add(new
            {
                Id = "review",
                Name = "Review",
                AgentTool = 3, // AgentToolKind.Custom
                CustomCommand = stubCommand,
                Arguments = ProfileMarkerArgument
            }));
        var mainWindow = context.Launch();
        var launchButton = Find(mainWindow, "LaunchButton").AsButton();
        Assert.True(Retry.WhileFalse(() => launchButton.IsEnabled, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200)).Result);

        // Act: open the Launch drop-down and choose Review
        mainWindow.SetForeground();
        Find(mainWindow, "LaunchProfileMenuButton").AsButton().Invoke();
        var review = Retry.WhileNull(
            () => mainWindow.FindFirstDescendant(cf => cf.ByAutomationId("LaunchWithProfileItem").And(cf.ByName("Review"))),
            timeout: TimeSpan.FromSeconds(10),
            interval: TimeSpan.FromMilliseconds(200)).Result?.AsMenuItem();
        Assert.NotNull(review);
        review.Invoke();

        // Assert: the stub ran with the profile's argument after the custom command's own ...
        var invocation = ArgLoggerLog.WaitForInvocation(
            context.ArgLoggerOutputFile,
            record => record.Arguments.Contains(TestSettingsWriter.AgentToolMarkerArgument) &&
                      record.Arguments.Contains(ProfileMarkerArgument),
            TimeSpan.FromSeconds(15));
        Assert.NotNull(invocation);
        Assert.True(context.WaitForLaunchedShellToExit(TimeSpan.FromSeconds(15)));

        // ... and the launch once stored no default for the repo: the launch time is written in the background a
        // moment after the launch, so wait until the file holds it, and check the file only after that write
        var settingsPath = Path.Combine(context.ConfigDirectory, "settings.json");
        Assert.True(Retry.WhileFalse(
            () => SharedFile.ReadAllText(settingsPath).Contains("\"LastLaunchedUtc\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10),
            TimeSpan.FromMilliseconds(200)).Result);
        var settingsText = SharedFile.ReadAllText(settingsPath);
        Assert.DoesNotContain("\"LaunchProfileId\"", settingsText, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Settings written by the released version (a custom agent tool command, no launch profiles) are
    ///     migrated on the first load into one launch profile named "Custom command": the card's Launch
    ///     button runs that command, and Settings offers that profile, chosen, as the only default.
    /// </summary>
    [Fact]
    public void ReleasedFormatSettings_LaunchAndOpenSettings_RunsCustomCommandAndPickerShowsMigratedProfile()
    {
        if (!System.OperatingSystem.IsWindows())
        {
            Assert.Skip("FlaUI end-to-end tests require Windows UI Automation.");
            return;
        }

        // Arrange: the agent tool members exactly as the released version wrote them (the tool as the
        // plain-integer AgentToolKind.Custom, the stub as its custom command), with no launch profile
        // members at all
        var stubCommand = TestSettingsWriter.AgentStubCommand(TestPaths.ResolveArgLoggerStubExe());
        using var context = new AgentControlTestContext(
            customizeSettings: (settings, _) =>
            {
                settings.Remove("LaunchProfiles");
                settings.Remove("DefaultLaunchProfileId");
                settings["AgentTool"] = 3; // AgentToolKind.Custom
                settings["CustomAgentCommand"] = stubCommand;
            });
        var seededText = SharedFile.ReadAllText(Path.Combine(context.ConfigDirectory, "settings.json"));
        Assert.DoesNotContain("\"LaunchProfiles\"", seededText, StringComparison.Ordinal);
        var mainWindow = context.Launch();
        var launchButton = Find(mainWindow, "LaunchButton").AsButton();
        Assert.True(Retry.WhileFalse(() => launchButton.IsEnabled, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200)).Result);

        // Act: launch the repo with the default launch profile
        launchButton.Invoke();

        // Assert: the migrated profile ran the released version's custom command (the stub, with its marker
        // argument and nothing else) in the repo
        var invocation = ArgLoggerLog.WaitForInvocation(
            context.ArgLoggerOutputFile,
            record => record.Arguments.Contains(TestSettingsWriter.AgentToolMarkerArgument),
            TimeSpan.FromSeconds(15));
        Assert.NotNull(invocation);
        Assert.Equal([TestSettingsWriter.AgentToolMarkerArgument], invocation.Arguments);
        Assert.True(context.WaitForLaunchedShellToExit(TimeSpan.FromSeconds(15)));

        // Act: open Settings and drop down the default launch profile picker (a closed picker names its
        // choice by the item's type, not by the text it shows)
        mainWindow.SetForeground();
        Find(mainWindow, "OpenSettingsButton").AsButton().Invoke();
        var settingsWindow = context.WaitForWindowWithDescendant("DefaultLaunchProfileComboBox", TimeSpan.FromSeconds(15));
        Assert.NotNull(settingsWindow);
        var picker = Find(settingsWindow, "DefaultLaunchProfileComboBox").AsComboBox();
        picker.Expand();

        // Assert: the picker offers exactly the one migrated profile, named after the custom tool, and it is
        // the chosen default
        var offered = Retry.WhileNull(
            () =>
            {
                var names = picker.Items.Select(item => item.Text).ToList();
                return names.Count > 0 ? names : null;
            },
            timeout: TimeSpan.FromSeconds(10),
            interval: TimeSpan.FromMilliseconds(200),
            ignoreException: true).Result;
        Assert.Equal(["Custom command"], offered);
        Assert.Equal("Custom command", picker.SelectedItem?.Text);
        picker.Collapse();
    }

    /// <summary>
    ///     Finds an element by its AutomationId, waiting a bounded time for it to appear.
    /// </summary>
    /// <param name="root">The element to search below.</param>
    /// <param name="automationId">The AutomationId.</param>
    /// <returns>The element.</returns>
    private static AutomationElement Find(AutomationElement root, string automationId)
    {
        var element = Retry.WhileNull(
            () => root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            timeout: TimeSpan.FromSeconds(15),
            interval: TimeSpan.FromMilliseconds(200)).Result;
        Assert.NotNull(element);
        return element;
    }
}
