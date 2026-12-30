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
using DemaConsulting.AgentControl.Utilities;

namespace DemaConsulting.AgentControl.Tests.LauncherUI;

/// <summary>
///     Test helpers that add folders to a <see cref="MainWindowViewModel"/> through the background add
///     the window uses (<see cref="MainWindowViewModel.EnqueueAddReposAsync"/>), the only way to add:
///     each helper starts the add on a thread the <see cref="BlockingCallGuard"/> guards, so an add that
///     did blocking work on the calling (UI) thread fails the test.
/// </summary>
internal static class MainWindowViewModelAddExtensions
{
    /// <summary>
    ///     Starts a background add of folders on a guarded thread and checks that nothing blocking ran
    ///     on it.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="paths">The folders' paths.</param>
    /// <param name="groupName">The group to add them to, or <see langword="null"/>.</param>
    /// <returns>The add's task.</returns>
    public static Task<AddReposBatchResult> StartGuardedAdd(
        this MainWindowViewModel viewModel, IReadOnlyList<string> paths, string? groupName)
    {
        BlockingCallGuard.TakeViolations();
        Task<AddReposBatchResult> add;
        using (BlockingCallGuard.GuardCurrentThread())
        {
            add = viewModel.EnqueueAddReposAsync(paths, groupName);
        }

        Assert.Empty(BlockingCallGuard.TakeViolations());
        return add;
    }

    /// <summary>
    ///     Adds one folder to the end of the list through the background add.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="repoPath">The folder's path.</param>
    /// <returns><see langword="true"/> when the repo was added as a new entry.</returns>
    public static async Task<bool> AddRepoAsync(this MainWindowViewModel viewModel, string repoPath) =>
        (await viewModel.AddFoldersAsync([repoPath], null)).Single().Result == AddRepoResult.Added;

    /// <summary>
    ///     Adds one folder to a group through the background add.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="repoPath">The folder's path.</param>
    /// <param name="groupName">The group.</param>
    /// <returns>What became of the folder.</returns>
    public static async Task<AddRepoResult> AddRepoToGroupAsync(
        this MainWindowViewModel viewModel, string repoPath, string groupName) =>
        (await viewModel.AddFoldersAsync([repoPath], groupName)).Single().Result;

    /// <summary>
    ///     Adds folders through the background add.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <param name="paths">The folders' paths.</param>
    /// <param name="groupName">The group to add them to, or <see langword="null"/>.</param>
    /// <returns>What became of each folder.</returns>
    public static async Task<IReadOnlyList<AddRepoOutcome>> AddFoldersAsync(
        this MainWindowViewModel viewModel, IReadOnlyList<string> paths, string? groupName) =>
        (await viewModel.StartGuardedAdd(paths, groupName)).Outcomes;
}
