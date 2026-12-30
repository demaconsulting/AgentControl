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

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     Bounds how many repo picture lookups and decodes run at once, so adding a large number of
///     repos queues the pictures instead of starting one thread-pool job per card.
/// </summary>
/// <remarks>
///     A supporting type of the <c>RepoImageLocator</c> unit. The window creates one limiter and hands
///     it to every card it owns, so the bound holds across the cards; a card used on its own (as in
///     tests) gets a limiter of its own. The default bound is the same small number as
///     <see cref="RepoRefreshQueue.DefaultMaxConcurrentReads"/>. Waiting for a free slot is
///     asynchronous (the caller's context is not blocked) and honors the caller's cancellation.
///     Safe for concurrent use.
/// </remarks>
internal sealed class RepoImageLoadLimiter
{
    /// <summary>
    ///     The number of picture loads that may run at once unless a limiter is created with another
    ///     bound.
    /// </summary>
    public const int DefaultMaxConcurrentLoads = RepoRefreshQueue.DefaultMaxConcurrentReads;

    /// <summary>
    ///     Counts the free slots.
    /// </summary>
    private readonly SemaphoreSlim _slots;

    /// <summary>
    ///     Initializes a new <see cref="RepoImageLoadLimiter"/>.
    /// </summary>
    /// <param name="maxConcurrentLoads">How many loads may run at once; at least 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when
    ///     <paramref name="maxConcurrentLoads"/> is less than 1.</exception>
    public RepoImageLoadLimiter(int maxConcurrentLoads = DefaultMaxConcurrentLoads)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentLoads, 1);
        _slots = new SemaphoreSlim(maxConcurrentLoads, maxConcurrentLoads);
    }

    /// <summary>
    ///     Waits for a free slot, runs <paramref name="load"/> and frees the slot again.
    /// </summary>
    /// <typeparam name="T">The type of the load's result.</typeparam>
    /// <param name="load">The load; it is started only once a slot is free.</param>
    /// <param name="shouldRun">Asked once a slot is free: <see langword="false"/> skips the load
    ///     (the picture was superseded while it waited) and completes with
    ///     <paramref name="skipped"/>.</param>
    /// <param name="skipped">The result when the load was skipped.</param>
    /// <returns>A task that completes with the load's result, or with <paramref name="skipped"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="load"/> or
    ///     <paramref name="shouldRun"/> is <see langword="null"/>.</exception>
    public async Task<T> RunAsync<T>(Func<Task<T>> load, Func<bool> shouldRun, T skipped)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(shouldRun);

        // Resumes on the caller's context (the UI thread), where the supersession check is safe
        await _slots.WaitAsync();
        try
        {
            return shouldRun() ? await load() : skipped;
        }
        finally
        {
            _slots.Release();
        }
    }
}
