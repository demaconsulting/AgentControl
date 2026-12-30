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

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     Modal "Switch branch" dialog of a repo group: lists the branch names the group's repos share and
///     lets the user choose one, via a <see cref="GroupSwitchBranchViewModel"/>, mirroring
///     <see cref="SwitchBranchWindow"/>'s <see cref="Window.ShowDialog{TResult}(Window)"/> convention: the
///     awaited result is the chosen branch name, or <see langword="null"/> when the user canceled.
/// </summary>
/// <remarks>
///     All state lives in <see cref="GroupSwitchBranchViewModel"/>; this code-behind only starts the
///     (asynchronous, cancelable) reading of the repos when the window opens and stops it when the window
///     closes, asks the view model's confirmation question in a <see cref="ConfirmationWindow"/>, closes
///     the window with the result the view model reports, makes closing it by any other means (the
///     title-bar button, Escape) count as "Cancel", and turns a double-click on a branch into a choice.
/// </remarks>
internal sealed partial class GroupSwitchBranchWindow : Window
{
    /// <summary>
    ///     Signaled when the window closes: stops the reads (and the fetches) still running.
    /// </summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>
    ///     Initializes a new <see cref="GroupSwitchBranchWindow"/> with no bound view model; used by the
    ///     Avalonia XAML previewer/loader only. Production code should use
    ///     <see cref="GroupSwitchBranchWindow(GroupSwitchBranchViewModel)"/>.
    /// </summary>
    public GroupSwitchBranchWindow()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    ///     Initializes a new <see cref="GroupSwitchBranchWindow"/> bound to the given view model.
    /// </summary>
    /// <param name="viewModel">The view model to bind and observe for the answer.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="viewModel"/> is
    ///     <see langword="null"/>.</exception>
    public GroupSwitchBranchWindow(GroupSwitchBranchViewModel viewModel) : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        viewModel.Completed += (_, branchName) => Close(branchName);
        viewModel.ConfirmationRequested += (_, question) =>
            UiTaskRunner.Run(() => ConfirmSwitchAsync(viewModel, question), "Asking about the group branch switch");

        // However the window closes, an unanswered dialog counts as "canceled", and the reads that are
        // still running are given up
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            viewModel.Cancel();
            _lifetime.Dispose();
        };

        // Tab stays in the dialog, the filter box has the (visible) focus, and Escape cancels
        DialogBehavior.Apply(this, "GroupSwitchBranchFilterTextBox", viewModel.Cancel);
        Opened += (_, _) =>
            UiTaskRunner.Run(() => viewModel.LoadAsync(_lifetime.Token), "Reading the branches of the group");
    }

    /// <summary>
    ///     Asks whether to switch the repos that have the branch and skip the others, and ends the dialog
    ///     with the branch when the user agrees; the safe answer, the default, keeps the dialog open.
    /// </summary>
    /// <param name="viewModel">The view model that asked.</param>
    /// <param name="question">The question, naming what would be switched and skipped.</param>
    /// <returns>A task that completes when the user has answered.</returns>
    private async Task ConfirmSwitchAsync(GroupSwitchBranchViewModel viewModel, string question)
    {
        var confirmed = await new ConfirmationWindow(question, "Switch", "Cancel").ShowDialog<bool>(this);
        if (confirmed)
        {
            viewModel.ConfirmSwitch();
        }
    }

    /// <summary>
    ///     Chooses the branch that was double-clicked.
    /// </summary>
    /// <param name="sender">The branch list.</param>
    /// <param name="e">The event arguments (unused).</param>
    private void BranchList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        // The row under the pointer is the selected one: the first tap of the double-click selected it
        if (DataContext is GroupSwitchBranchViewModel { SelectedItem: { } item } viewModel)
        {
            viewModel.Confirm(item);
        }
    }
}
