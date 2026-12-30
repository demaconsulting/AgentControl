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
///     asynchronous (the caller's context is not blocked) and honors the caller's cancellation token
///     (the card passes one that is canceled when the card is retired) and <see cref="Shutdown"/> (the
///     window calls it when it closes), so a queued load is dropped instead of waiting for a slot.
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
    ///     Signaled by <see cref="Shutdown"/>; gives up every wait for a slot. Never disposed: it holds no
    ///     timer or wait handle, and the limiter lives as long as the window, so there is nothing to
    ///     release (disposing it would only race with the waits that link to it).
    /// </summary>
#pragma warning disable S2930 // See the summary: no unmanaged resource is held, and waits link to the token
    private readonly CancellationTokenSource _shutdown = new();
#pragma warning restore S2930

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
    ///     Gives up every load that still waits for a slot, and every later one, when the window closes;
    ///     loads that already run are not interrupted. Idempotent.
    /// </summary>
    public void Shutdown() => _shutdown.Cancel();

    /// <summary>
    ///     Waits for a free slot, runs <paramref name="load"/> and frees the slot again.
    /// </summary>
    /// <typeparam name="T">The type of the load's result.</typeparam>
    /// <param name="load">The load; it is started only once a slot is free.</param>
    /// <param name="shouldRun">Asked once a slot is free: <see langword="false"/> skips the load
    ///     (the picture was superseded while it waited) and completes with
    ///     <paramref name="skipped"/>.</param>
    /// <param name="skipped">The result when the load was skipped.</param>
    /// <param name="cancellationToken">Gives up the wait for a free slot (a retired card, or the window
    ///     closing, must not keep a queued load alive); a load that already started is not interrupted
    ///     by it.</param>
    /// <returns>A task that completes with the load's result, or with <paramref name="skipped"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="load"/> or
    ///     <paramref name="shouldRun"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> was
    ///     signaled (or <see cref="Shutdown"/> was called) before the load started; the load never ran and
    ///     no slot stays taken.</exception>
    public async Task<T> RunAsync<T>(
        Func<Task<T>> load, Func<bool> shouldRun, T skipped, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(shouldRun);

        // Resumes on the caller's context (the UI thread), where the supersession check is safe
        using var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        var token = giveUp.Token;

        // A wait for a free slot that is already canceled must not start, even when a slot is free
        token.ThrowIfCancellationRequested();
        await _slots.WaitAsync(token);
        try
        {
            // SemaphoreSlim may still hand over a slot when the cancellation and a release race (the
            // canceled waiter was already signaled before it could be removed); the contract is that a
            // load given up before it started never runs, so the slot is returned (finally) instead
            token.ThrowIfCancellationRequested();
            return shouldRun() ? await load() : skipped;
        }
        finally
        {
            _slots.Release();
        }
    }
}
