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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using DemaConsulting.AgentControl.GitIntegration;
using DemaConsulting.AgentControl.LauncherUI;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Headless tests of a group's "Switch branch" dialog (<see cref="GroupSwitchBranchWindow"/>) as the
///     user meets it: opening, the list with coverage, the notes, the "Fetch first" option, choosing a
///     branch by Enter in the filter box or by double-click, choosing a branch only some repositories
///     have (with its question), and canceling.
/// </summary>
/// <remarks>
///     The repositories are canned readers, so no git runs; the rules themselves are tested in
///     <see cref="GroupSwitchBranchViewModelTests"/> and <see cref="GroupBranchCoverageTests"/>.
/// </remarks>
public sealed class GroupSwitchBranchWindowTests
{
    /// <summary>
    ///     Test that the dialog lists the branches once read - the ones in every repository first, each
    ///     with its coverage - names the repositories with uncommitted changes, hides its progress, gives
    ///     the focus to the filter box and keeps Switch disabled until a branch is chosen.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_Opened_ListsBranchesWithCoverageAndFocusesFilterBox() => HeadlessTestApp.Run(() =>
    {
        // Arrange / Act
        var (window, viewModel) = OpenDialog(CreateRepos(fetchRequests: null));

        try
        {
            // Assert: the list, the texts and the controls
            var list = window.FindControl<ListBox>("GroupSwitchBranchList")!;
            var items = list.Items.OfType<GroupBranchItemViewModel>().ToList();
            Assert.Equal(["main", "feature"], items.Select(item => item.Name));
            Assert.Equal(["in all 3", "in 2 of 3"], items.Select(item => item.CoverageText));
            Assert.Equal("3 repositories in Work, subgroups included", window.FindControl<TextBlock>("GroupSwitchBranchScopeText")!.Text);
            Assert.Contains("uncommitted changes and is skipped unless already on the chosen branch: C", window.FindControl<TextBlock>("GroupSwitchBranchNotesText")!.Text, StringComparison.Ordinal);
            Assert.False(window.FindControl<ProgressBar>("GroupSwitchBranchProgress")!.IsEffectivelyVisible);
            Assert.False(window.FindControl<CheckBox>("GroupSwitchBranchFetchFirstCheckBox")!.IsChecked);
            Assert.Equal("Switch branch - Work", window.Title);
            Assert.Same(window.FindControl<TextBox>("GroupSwitchBranchFilterTextBox"), window.FocusManager.GetFocusedElement());
            Assert.False(window.FindControl<Button>("GroupSwitchBranchAcceptButton")!.IsEffectivelyEnabled);

            // Act: choose the partial branch
            list.SelectedItem = viewModel.Items[1];
            Dispatcher.UIThread.RunJobs();

            // Assert
            Assert.True(window.FindControl<Button>("GroupSwitchBranchAcceptButton")!.IsEffectivelyEnabled);
            Assert.Equal("Switches 1 repository, skips 2.", window.FindControl<TextBlock>("GroupSwitchBranchHintText")!.Text);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that Switch on a branch only some repositories have asks first, naming what is skipped,
    ///     and that the dialog returns the branch once the user agrees.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_BranchInSomeReposSwitchClicked_AsksThenReturnsTheBranch() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange
        var owner = new Window();
        owner.Show();
        try
        {
            var viewModel = new GroupSwitchBranchViewModel("Work", CreateRepos(fetchRequests: null));
            var dialog = new GroupSwitchBranchWindow(viewModel);
            var result = dialog.ShowDialog<string?>(owner);
            HeadlessTestApp.RunJobsUntil(() => !viewModel.IsLoading, "The branches were not read.");
            dialog.FindControl<ListBox>("GroupSwitchBranchList")!.SelectedItem = viewModel.Items.Single(item => item.Name == "feature");
            Dispatcher.UIThread.RunJobs();

            // Act: Switch, then the question's confirming button
            DialogWindowTests.Click(dialog, "GroupSwitchBranchAcceptButton");
            HeadlessTestApp.RunJobsUntil(() => dialog.OwnedWindows.OfType<ConfirmationWindow>().Any(), "No question was asked.");
            var question = dialog.OwnedWindows.OfType<ConfirmationWindow>().Single();
            var questionText = question.FindControl<TextBlock>("ConfirmationMessageText")!.Text;
            var openWhileAsking = dialog.IsVisible;
            DialogWindowTests.Click(question, "ConfirmationYesButton");

            // Assert
            Assert.True(openWhileAsking);
            Assert.StartsWith("Switch 1 repository to 'feature' and skip 2?", questionText, StringComparison.Ordinal);
            Assert.Contains("1 does not have the branch: B.", questionText, StringComparison.Ordinal);
            Assert.Equal("feature", await result);
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>
    ///     Test that checking "Fetch first" reads every repository again with a fetch, and lists the branch
    ///     the fetch revealed.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_FetchFirstChecked_ReadsAgainWithFetch() => HeadlessTestApp.Run(() =>
    {
        // Arrange
        var fetchRequests = new List<bool>();
        var (window, viewModel) = OpenDialog(CreateRepos(fetchRequests));

        try
        {
            // Act
            window.FindControl<CheckBox>("GroupSwitchBranchFetchFirstCheckBox")!.IsChecked = true;
            HeadlessTestApp.RunJobsUntil(() => !viewModel.IsLoading, "The branches were not read again.");

            // Assert: three reads without a fetch, then three with one; the new branch is listed
            Assert.Equal([false, false, false, true, true, true], fetchRequests);
            Assert.True(viewModel.FetchFirst);
            Assert.Contains(
                window.FindControl<ListBox>("GroupSwitchBranchList")!.Items.OfType<GroupBranchItemViewModel>(),
                item => item.Name == "pushed-later");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    ///     Test that Escape and the Cancel button close the dialog with no branch.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_Close_EscapeOrCancel_ReturnsNull() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange
        var owner = new Window();
        owner.Show();
        try
        {
            var first = new GroupSwitchBranchWindow(new GroupSwitchBranchViewModel("Work", CreateRepos(fetchRequests: null)));
            var escaped = first.ShowDialog<string?>(owner);
            Dispatcher.UIThread.RunJobs();

            // Act: Escape
            first.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

            // Assert
            Assert.Null(await escaped);

            // Act: the Cancel button of another dialog
            var second = new GroupSwitchBranchWindow(new GroupSwitchBranchViewModel("Work", CreateRepos(fetchRequests: null)));
            var canceled = second.ShowDialog<string?>(owner);
            Dispatcher.UIThread.RunJobs();
            DialogWindowTests.Click(second, "GroupSwitchBranchCancelButton");

            // Assert
            Assert.Null(await canceled);
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>
    ///     Test that a filter that leaves one branch every repository has lets Enter in the filter box
    ///     choose it, without a question.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_FilterThenEnter_ChoosesTheOnlyMatchingBranch() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange
        var owner = new Window();
        owner.Show();
        try
        {
            var viewModel = new GroupSwitchBranchViewModel("Work", CreateSharedRepos());
            var dialog = new GroupSwitchBranchWindow(viewModel);
            var result = dialog.ShowDialog<string?>(owner);
            HeadlessTestApp.RunJobsUntil(() => !viewModel.IsLoading, "The branches were not read.");

            // Act: type a filter that leaves one branch, then press Enter in the box
            var filter = dialog.FindControl<TextBox>("GroupSwitchBranchFilterTextBox")!;
            filter.Text = "rel";
            Dispatcher.UIThread.RunJobs();
            var listed = dialog.FindControl<ListBox>("GroupSwitchBranchList")!.Items.OfType<GroupBranchItemViewModel>().Select(item => item.Name).ToList();
            filter.Focus(NavigationMethod.Tab);
            dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

            // Assert
            Assert.Equal(["release"], listed);
            Assert.Empty(dialog.OwnedWindows.OfType<ConfirmationWindow>());
            Assert.Equal("release", await result);
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>
    ///     Test that a double-click on a branch every repository has chooses it at once, without a
    ///     question.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_DoubleClickOnBranch_ReturnsIt() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange
        var owner = new Window();
        owner.Show();
        try
        {
            var viewModel = new GroupSwitchBranchViewModel("Work", CreateSharedRepos());
            var dialog = new GroupSwitchBranchWindow(viewModel);
            var result = dialog.ShowDialog<string?>(owner);
            HeadlessTestApp.RunJobsUntil(() => !viewModel.IsLoading, "The branches were not read.");
            var list = dialog.FindControl<ListBox>("GroupSwitchBranchList")!;
            var index = viewModel.Items.ToList().FindIndex(item => item.Name == "feature");
            list.SelectedItem = viewModel.Items[index];
            Dispatcher.UIThread.RunJobs();

            // Act: two quick clicks on the selected row; the second press is the double-click, which
            // closes the dialog
            var row = list.ContainerFromIndex(index)!;
            var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), dialog)!.Value;
            dialog.MouseDown(point, MouseButton.Left);
            dialog.MouseUp(point, MouseButton.Left);
            dialog.MouseDown(point, MouseButton.Left);

            // Assert
            Assert.Equal("feature", await result);
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>
    ///     Test that closing the dialog while the repositories are still being read cancels every read and
    ///     returns no branch.
    /// </summary>
    [Fact]
    public void GroupSwitchBranchWindow_ClosedWhileLoading_CancelsEveryReadAndReturnsNull() => HeadlessTestApp.RunAsync(async () =>
    {
        // Arrange: two repositories whose reads wait until their token is canceled
        var tokens = new System.Collections.Concurrent.ConcurrentBag<CancellationToken>();
        GroupBranchRepo Repo(string name) => new(name, async (_, token) =>
        {
            tokens.Add(token);
            await Task.Delay(Timeout.Infinite, token);
            return new RepoBranchSnapshot(new GitBranchList("main", null, ["main"], []), true, null);
        });
        var owner = new Window();
        owner.Show();
        try
        {
            var viewModel = new GroupSwitchBranchViewModel("Work", [Repo("A"), Repo("B")]);
            var dialog = new GroupSwitchBranchWindow(viewModel);
            var result = dialog.ShowDialog<string?>(owner);
            HeadlessTestApp.RunJobsUntil(() => tokens.Count == 2, "The reads did not start.");
            var loadingWhenClosed = viewModel.IsLoading;
            var canceledBeforeClose = tokens.Count(token => token.IsCancellationRequested);

            // Act: close the dialog while both reads wait
            dialog.Close();
            Dispatcher.UIThread.RunJobs();

            // Assert: the reads were running, none was canceled before, then every one was; no branch
            Assert.True(loadingWhenClosed);
            Assert.Equal(0, canceledBeforeClose);
            Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
            Assert.Null(await result);
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>
    ///     Creates three repositories: A on main with feature, B on main without it, C on main with
    ///     feature and uncommitted changes; a read with a fetch also reveals <c>pushed-later</c> in A.
    /// </summary>
    /// <param name="fetchRequests">Collects whether each read asked for a fetch, or
    ///     <see langword="null"/>.</param>
    /// <returns>The repositories.</returns>
    private static List<GroupBranchRepo> CreateRepos(List<bool>? fetchRequests)
    {
        GroupBranchRepo Repo(string name, string[] local, bool clean) => new(name, (fetchFirst, _) =>
        {
            fetchRequests?.Add(fetchFirst);
            var remote = fetchFirst && name == "A" ? new[] { new GitRemoteBranch("origin", "pushed-later", "origin/pushed-later") } : [];
            return Task.FromResult(new RepoBranchSnapshot(new GitBranchList("main", null, local, remote), clean, null));
        });

        return
        [
            Repo("A", ["feature", "main"], clean: true),
            Repo("B", ["main"], clean: true),
            Repo("C", ["feature", "main"], clean: false)
        ];
    }

    /// <summary>
    ///     Creates two clean repositories on main that both have <c>feature</c> and <c>release</c> (B
    ///     knows <c>release</c> only as <c>origin/release</c>), so either branch is chosen without a
    ///     question.
    /// </summary>
    /// <returns>The repositories.</returns>
    private static List<GroupBranchRepo> CreateSharedRepos()
    {
        static GroupBranchRepo Repo(string name, string[] local, GitRemoteBranch[] remote) => new(
            name,
            (_, _) => Task.FromResult(new RepoBranchSnapshot(new GitBranchList("main", null, local, remote), true, null)));

        return
        [
            Repo("A", ["feature", "main", "release"], []),
            Repo("B", ["feature", "main"], [new GitRemoteBranch("origin", "release", "origin/release")])
        ];
    }

    /// <summary>
    ///     Opens the dialog non-modally and runs the UI thread until the repositories are read.
    /// </summary>
    /// <param name="repos">The repositories.</param>
    /// <returns>The window and its view model.</returns>
    private static (GroupSwitchBranchWindow Window, GroupSwitchBranchViewModel ViewModel) OpenDialog(List<GroupBranchRepo> repos)
    {
        var viewModel = new GroupSwitchBranchViewModel("Work", repos);
        var window = new GroupSwitchBranchWindow(viewModel);
        window.Show();
        HeadlessTestApp.RunJobsUntil(() => !viewModel.IsLoading, "The branches were not read.");
        return (window, viewModel);
    }
}
