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
///     profile, appending that profile's arguments, without changing the repo's stored default.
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

        // ... and the launch once stored no default for the repo
        var settingsText = SharedFile.ReadAllText(Path.Combine(context.ConfigDirectory, "settings.json"));
        Assert.DoesNotContain("\"LaunchProfileId\"", settingsText, StringComparison.Ordinal);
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
