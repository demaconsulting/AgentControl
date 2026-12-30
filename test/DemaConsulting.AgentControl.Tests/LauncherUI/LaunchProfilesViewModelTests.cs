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

using DemaConsulting.AgentControl.LauncherUI;
using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Unit tests for <see cref="LaunchProfilesViewModel"/>, the launch profile editor.
/// </summary>
/// <remarks>
///     The editor is a plain view model with no I/O and no dispatcher, so the tests drive it directly.
/// </remarks>
public class LaunchProfilesViewModelTests
{
    /// <summary>
    ///     Test that the editor lists the profiles in order with the first selected, and that OK returns
    ///     them with the edits applied and cleaned up, ids unchanged.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_EditAndAccept_ReturnsEditedProfiles()
    {
        // Arrange
        var editor = new LaunchProfilesViewModel(Profiles());
        IReadOnlyList<LaunchProfile>? accepted = null;
        var completed = 0;
        editor.Accepted += (_, profiles) => accepted = profiles;
        editor.Completed += (_, _) => completed++;
        Assert.Equal(["Review", "Quick fix"], editor.Profiles.Select(item => item.DisplayName));
        Assert.Same(editor.Profiles[0], editor.SelectedProfile);

        // Act: rename, change the tool to a custom command and change the arguments
        var review = editor.Profiles[0];
        review.Name = "  Code   review ";
        review.AgentTool = AgentToolKind.Custom;
        review.CustomCommand = " my-agent ";
        review.Arguments = "--a\n--b";
        var shownArguments = review.Arguments;
        editor.AcceptCommand.Execute(null);

        // Assert
        Assert.NotNull(accepted);
        Assert.Multiple(
            () => Assert.Equal(1, completed),
            () => Assert.Equal(["review", "quick"], accepted.Select(profile => profile.Id)),
            () => Assert.Equal("Code review", accepted[0].Name),
            () => Assert.Equal(AgentToolKind.Custom, accepted[0].AgentTool),
            () => Assert.Equal("my-agent", accepted[0].CustomCommand),
            () => Assert.Equal("--a --b", shownArguments),
            () => Assert.Equal("--a --b", accepted[0].Arguments),
            () => Assert.Null(accepted[1].CustomCommand));
    }

    /// <summary>
    ///     Test that Add creates a free-named profile at the end with a new id and selects it (a second one
    ///     is numbered), and that the profiles can be moved up and down within the list, Move up unavailable
    ///     on the first and Move down on the last.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_AddAndReorder_ChangesOrder()
    {
        // Arrange
        var created = 0;
        var editor = new LaunchProfilesViewModel(Profiles(), createId: () => $"new{++created}");

        // Act: add a profile and move it to the top
        editor.AddCommand.Execute(null);
        var added = editor.SelectedProfile;
        editor.MoveUpCommand.Execute(null);
        editor.MoveUpCommand.Execute(null);

        // Assert
        Assert.NotNull(added);
        Assert.Multiple(
            () => Assert.Equal("new1", added.Id),
            () => Assert.Equal("New profile", added.Name),
            () => Assert.Equal(AgentToolKind.CopilotCli, added.AgentTool),
            () => Assert.Equal(["New profile", "Review", "Quick fix"], editor.Profiles.Select(item => item.DisplayName)),
            () => Assert.False(editor.MoveUpCommand.CanExecute(null)),
            () => Assert.True(editor.MoveDownCommand.CanExecute(null)));

        // Act: add another, which lands last
        editor.AddCommand.Execute(null);
        var second = editor.SelectedProfile;

        // Assert
        Assert.NotNull(second);
        Assert.Multiple(
            () => Assert.Equal("new2", second.Id),
            () => Assert.Equal("New profile (2)", second.Name),
            () => Assert.Same(editor.Profiles[^1], second),
            () => Assert.False(editor.MoveDownCommand.CanExecute(null)),
            () => Assert.True(editor.MoveUpCommand.CanExecute(null)));
    }

    /// <summary>
    ///     Test the validation: an empty, too long or repeated name, or a custom profile without a command,
    ///     shows a
    ///     problem and makes OK unavailable; fixing it makes OK available again. No name is reserved.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_Validation_ProblemsDisableAccept()
    {
        // Arrange
        var editor = new LaunchProfilesViewModel(Profiles());
        var review = editor.Profiles[0];
        Assert.True(editor.AcceptCommand.CanExecute(null));

        // Act / Assert: each problem in turn
        review.Name = " ";
        Assert.Contains("needs a name", editor.ErrorText, StringComparison.Ordinal);
        Assert.False(editor.AcceptCommand.CanExecute(null));

        review.Name = "Default";
        Assert.Null(editor.ErrorText);

        review.Name = new string('x', LaunchProfileRules.MaxNameLength + 1);
        Assert.Contains("is longer than", editor.ErrorText, StringComparison.Ordinal);
        Assert.False(editor.AcceptCommand.CanExecute(null));

        review.Name = "QUICK FIX";
        Assert.Contains("More than one launch profile", editor.ErrorText, StringComparison.Ordinal);

        review.Name = "Review";
        review.AgentTool = AgentToolKind.Custom;
        Assert.Contains("enter the command", editor.ErrorText, StringComparison.Ordinal);

        review.CustomCommand = "my-agent";
        Assert.Null(editor.ErrorText);
        Assert.False(editor.HasError);
        Assert.True(editor.AcceptCommand.CanExecute(null));
    }

    /// <summary>
    ///     Test that removing an unused profile removes it at once, while removing a profile that is chosen
    ///     somewhere asks first with a warning that counts the places.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_Remove_ReferencedProfileAsksFirst()
    {
        // Arrange: Review is chosen in two places; a third profile is chosen nowhere
        var profiles = Profiles();
        profiles.Add(new LaunchProfile { Id = "spare", Name = "Spare", AgentTool = AgentToolKind.Cursor });
        var editor = new LaunchProfilesViewModel(profiles, id => id == "review" ? 2 : 0);
        LaunchProfileItemViewModel? asked = null;
        editor.RemoveRequested += (_, profile) => asked = profile;

        // Act: remove Review (asks), then Spare (removed at once)
        editor.RemoveCommand.Execute(null);
        var askedAbout = asked;
        editor.SelectedProfile = editor.Profiles[2];
        editor.RemoveCommand.Execute(null);

        // Assert
        Assert.NotNull(askedAbout);
        Assert.Multiple(
            () => Assert.Equal("review", askedAbout.Id),
            () => Assert.Contains("2 repos, groups or defaults use it", LaunchProfilesViewModel.GetRemovalWarning(askedAbout), StringComparison.Ordinal),
            () => Assert.Equal(["Review", "Quick fix"], editor.Profiles.Select(item => item.DisplayName)));

        // Act: the user agreed
        editor.Remove(askedAbout);

        // Assert
        Assert.Equal(["Quick fix"], editor.Profiles.Select(item => item.DisplayName));
        Assert.Same(editor.Profiles[0], editor.SelectedProfile);
    }

    /// <summary>
    ///     Test that the last profile cannot be removed: Remove is unavailable with a tooltip that says why,
    ///     and a removal asked for directly changes nothing; adding a profile makes Remove available again.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_Remove_LastProfile_IsKeptWithReason()
    {
        // Arrange: one profile, chosen nowhere
        var editor = new LaunchProfilesViewModel([Profiles()[0]]);
        var changed = new List<string?>();
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var canExecuteChanged = 0;
        editor.RemoveCommand.CanExecuteChanged += (_, _) => canExecuteChanged++;

        // Act / Assert: the last profile stays
        Assert.False(editor.RemoveCommand.CanExecute(null));
        Assert.Equal(LaunchProfilesViewModel.LastProfileToolTipText, editor.RemoveToolTip);
        editor.RemoveCommand.Execute(null);
        editor.Remove(editor.Profiles[0]);
        Assert.Equal(["Review"], editor.Profiles.Select(item => item.DisplayName));

        // Act: another profile makes Remove available again
        editor.AddCommand.Execute(null);

        // Assert
        Assert.Multiple(
            () => Assert.True(editor.RemoveCommand.CanExecute(null)),
            () => Assert.Equal(LaunchProfilesViewModel.RemoveToolTipText, editor.RemoveToolTip),
            () => Assert.Contains(nameof(LaunchProfilesViewModel.RemoveToolTip), changed),
            () => Assert.True(canExecuteChanged > 0));
    }

    /// <summary>
    ///     Test that an editor given no profile starts with the GitHub Copilot CLI profile, so there is always
    ///     at least one profile.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_Constructor_NoProfiles_StartsWithCopilotProfile()
    {
        // Act
        var editor = new LaunchProfilesViewModel([], createId: () => "new");

        // Assert
        var item = Assert.Single(editor.Profiles);
        Assert.Multiple(
            () => Assert.Equal(("new", "GitHub Copilot CLI", AgentToolKind.CopilotCli), (item.Id, item.Name, item.AgentTool)),
            () => Assert.Same(item, editor.SelectedProfile),
            () => Assert.False(editor.RemoveCommand.CanExecute(null)),
            () => Assert.Null(editor.ErrorText));
    }

    /// <summary>
    ///     Test that Cancel answers once with no profiles, so nothing changes, and that the input is never
    ///     changed by the edits.
    /// </summary>
    [Fact]
    public void LaunchProfilesViewModel_Cancel_ChangesNothing()
    {
        // Arrange
        var profiles = Profiles();
        var editor = new LaunchProfilesViewModel(profiles);
        var accepted = false;
        var completed = 0;
        editor.Accepted += (_, _) => accepted = true;
        editor.Completed += (_, _) => completed++;

        // Act
        editor.Profiles[0].Name = "Changed";
        editor.CancelCommand.Execute(null);
        editor.Cancel();
        editor.AcceptCommand.Execute(null);

        // Assert
        Assert.Multiple(
            () => Assert.False(accepted),
            () => Assert.Equal(1, completed),
            () => Assert.Equal("Review", profiles[0].Name));
    }

    /// <summary>
    ///     Test that the tooltip of the arguments box follows the profile's tool, and that the custom command
    ///     box is shown only for a custom command.
    /// </summary>
    [Fact]
    public void LaunchProfileItemViewModel_ToolChanged_HelpAndCustomCommandFollow()
    {
        // Arrange
        var item = new LaunchProfileItemViewModel("id", "Review", AgentToolKind.CopilotCli, null, null, 0);
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Act
        item.AgentTool = AgentToolKind.Custom;

        // Assert
        Assert.Multiple(
            () => Assert.True(item.IsCustomTool),
            () => Assert.Equal(AgentToolCatalog.GetArgumentsHelp(AgentToolKind.Custom), item.ArgumentsHelp),
            () => Assert.Equal("Custom command", item.ToolName),
            () => Assert.Contains(nameof(LaunchProfileItemViewModel.ArgumentsHelp), changed),
            () => Assert.Contains(nameof(LaunchProfileItemViewModel.IsCustomTool), changed));
    }

    /// <summary>
    ///     Creates the profiles of the tests.
    /// </summary>
    /// <returns>Review (Claude Code) and Quick fix (GitHub Copilot CLI).</returns>
    private static List<LaunchProfile> Profiles() =>
    [
        new LaunchProfile { Id = "review", Name = "Review", AgentTool = AgentToolKind.ClaudeCode, Arguments = "--agent reviewer" },
        new LaunchProfile { Id = "quick", Name = "Quick fix", AgentTool = AgentToolKind.CopilotCli, CustomCommand = "unused" }
    ];
}
