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
using Avalonia.Markup.Xaml;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     Modal launch profile editor, opened from the Settings window, via a <see cref="LaunchProfilesViewModel"/>.
/// </summary>
/// <remarks>
///     All state and validation live in <see cref="LaunchProfilesViewModel"/>; this code-behind only closes
///     the window when the view model is answered, makes closing it by any other means (the title-bar
///     button, Escape) count as Cancel, and confirms the removal of a profile that is chosen somewhere
///     with a <see cref="ConfirmationWindow"/>.
/// </remarks>
internal sealed partial class LaunchProfilesWindow : Window
{
    /// <summary>
    ///     Initializes a new <see cref="LaunchProfilesWindow"/> with no bound view model; used by the
    ///     Avalonia XAML previewer/loader only. Production code should use
    ///     <see cref="LaunchProfilesWindow(LaunchProfilesViewModel)"/>.
    /// </summary>
    public LaunchProfilesWindow()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    ///     Initializes a new <see cref="LaunchProfilesWindow"/> bound to the given view model.
    /// </summary>
    /// <param name="viewModel">The view model to bind and observe for the answer.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="viewModel"/> is
    ///     <see langword="null"/>.</exception>
    public LaunchProfilesWindow(LaunchProfilesViewModel viewModel) : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        viewModel.Completed += (_, _) => Close();
        viewModel.RemoveRequested += (_, profile) => UiTaskRunner.Run(
            async () =>
            {
                var confirmed = await new ConfirmationWindow(LaunchProfilesViewModel.GetRemovalWarning(profile)).ShowDialog<bool>(this);
                if (confirmed)
                {
                    viewModel.Remove(profile);
                }
            },
            "Confirming the removal of the launch profile");

        // However the window closes, an unanswered editor counts as "cancelled"
        Closed += (_, _) => viewModel.Cancel();

        // Tab stays in the dialog, the list has the focus, and Escape cancels
        DialogBehavior.Apply(this, "LaunchProfilesListBox", viewModel.Cancel);
    }
}
