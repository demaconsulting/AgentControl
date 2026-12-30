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
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DemaConsulting.AgentControl.AgentPackageManagement;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     Modal dialog that adds or edits one zip-package folder, NuGet-package folder or
///     NuGet-package server source via a
///     <see cref="SourceEditorViewModel"/>, mirroring <see cref="ConfirmationWindow"/>'s
///     <see cref="Window.ShowDialog{TResult}(Window)"/> convention.
/// </summary>
/// <remarks>
///     All validation, the connection test and the resulting definition live in
///     <see cref="SourceEditorViewModel"/>;
///     this code-behind only wires the folder-browse dialog (which requires a live
///     <see cref="IStorageProvider"/>), the "Cancel" button, abandons a running connection test
///     when the window closes, and closes the window with the saved
///     <see cref="PackageSourceDefinition"/> once <see cref="SourceEditorViewModel.Saved"/> fires
///     (or with <see langword="null"/> when canceled).
/// </remarks>
internal sealed partial class SourceEditorWindow : Window
{
    /// <summary>
    ///     The smallest height the window is limited to, however small the screen reports itself
    ///     to be, so the form never becomes unusably short.
    /// </summary>
    private const double MinimumUsableHeight = 360;
    /// <summary>
    ///     Initializes a new <see cref="SourceEditorWindow"/> with no bound view model; used by
    ///     the Avalonia XAML previewer/loader only. Production code should use
    ///     <see cref="SourceEditorWindow(SourceEditorViewModel)"/>.
    /// </summary>
    public SourceEditorWindow()
    {
        AvaloniaXamlLoader.Load(this);
        DialogBehavior.Apply(this, "SourceAliasTextBox", () => Close(null));
    }

    /// <summary>
    ///     Initializes a new <see cref="SourceEditorWindow"/> bound to the given view model,
    ///     closing itself with the saved definition once the view model reports a save.
    /// </summary>
    /// <param name="viewModel">The view model to bind and observe for the "Saved" event.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="viewModel"/> is
    ///     <see langword="null"/>.</exception>
    public SourceEditorWindow(SourceEditorViewModel viewModel) : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        viewModel.Saved += (_, definition) => Close(definition);
        viewModel.ForgetConfirmationRequested += (_, question) =>
            UiTaskRunner.Run(() => ConfirmAndForgetAsync(viewModel, question), "Confirming forgetting the saved sign-in");

        // A connection test still running when the dialog closes (including a sign-in dialog it
        // opened) is abandoned rather than left running unseen
        Closed += (_, _) => viewModel.TestConnectionCommand.Cancel();

        // The form is long (a server source has many sections), so it never grows taller than the
        // screen's usable area; beyond that the form scrolls and Save/Cancel stay in view
        Opened += (_, _) => LimitHeightToScreen();

        // Progress and the outcome of a connection test appear at the bottom of the form, and the
        // outcome of forgetting a sign-in in the middle of it; scroll them into view instead of
        // leaving them below the fold
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SourceEditorViewModel.IsTesting) or nameof(SourceEditorViewModel.HasTestResult))
            {
                Dispatcher.UIThread.Post(() => this.FindControl<ScrollViewer>("SourceEditorScrollViewer")?.ScrollToEnd());
            }
            else if (e.PropertyName is nameof(SourceEditorViewModel.HasForgetResult))
            {
                Dispatcher.UIThread.Post(() => this.FindControl<Control>("SourceForgetResultText")?.BringIntoView());
            }
        };
    }

    /// <summary>
    ///     Limits the window's height to what fits on the screen it opened on (the working area,
    ///     which excludes the taskbar, less a margin), so the form scrolls instead of running off
    ///     the screen and hiding the Save button.
    /// </summary>
    private void LimitHeightToScreen()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        const double margin = 40;
        MaxHeight = Math.Max(MinimumUsableHeight, (screen.WorkingArea.Height / screen.Scaling) - margin);

        // Keep the title bar on the screen when the window had opened taller than the area
        var top = screen.WorkingArea.Y;
        if (Position.Y < top)
        {
            Position = new Avalonia.PixelPoint(Position.X, top + (int)(margin / 2));
        }
    }

    /// <summary>
    ///     Asks the user to confirm forgetting the saved sign-in and forgets it only if they
    ///     agree.
    /// </summary>
    /// <param name="viewModel">The editor view model that performs the forgetting.</param>
    /// <param name="question">The confirmation question to show.</param>
    /// <returns>A task that completes when the user has answered and any forgetting is done.</returns>
    private async Task ConfirmAndForgetAsync(SourceEditorViewModel viewModel, string question)
    {
        var confirmed = await new ConfirmationWindow(question).ShowDialog<bool>(this);
        if (confirmed)
        {
            await viewModel.ForgetSavedSignInAsync();
        }
    }

    /// <summary>
    ///     Opens a native folder-browse dialog and applies the chosen folder to
    ///     <see cref="SourceEditorViewModel.Location"/>.
    /// </summary>
    /// <param name="sender">The clicked "Browse..." button.</param>
    /// <param name="e">Routed event arguments (unused).</param>
    private void BrowseButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SourceEditorViewModel viewModel)
        {
            return;
        }

        UiTaskRunner.Run(() => BrowseForLocationAsync(viewModel), "Browsing for the source folder");
    }

    /// <summary>
    ///     Asks the user for a folder and applies it to <see cref="SourceEditorViewModel.Location"/>.
    /// </summary>
    /// <param name="viewModel">The editor view model.</param>
    /// <returns>A task that completes when the picker has closed and the folder was applied.</returns>
    private async Task BrowseForLocationAsync(SourceEditorViewModel viewModel)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = GetBrowseTitle(viewModel),
            AllowMultiple = false
        });

        var folder = folders.Count > 0 ? folders[0] : null;
        var localPath = folder?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(localPath))
        {
            viewModel.Location = localPath;
        }
    }

    /// <summary>
    ///     Chooses the title of the folder-browse dialog for the kind of source being edited.
    /// </summary>
    /// <param name="viewModel">The editor view model.</param>
    /// <returns>The title.</returns>
    private static string GetBrowseTitle(SourceEditorViewModel viewModel)
    {
        if (viewModel.IsGit)
        {
            return "Select the folder of the Git repository";
        }

        return viewModel.IsNuGet ? "Select the folder of NuGet packages" : "Select the folder of agent package zips";
    }

    /// <summary>
    ///     Closes the window reporting that the user canceled the edit.
    /// </summary>
    /// <param name="sender">The clicked "Cancel" button.</param>
    /// <param name="e">Routed event arguments (unused).</param>
    private void CancelButton_Click(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
