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

namespace DemaConsulting.AgentControl.AgentPackageManagement;

/// <summary>
///     What the reads of one operation over many repos - a group's "Refresh" or a group's "Switch
///     branch" - share so that each package source is read once for the whole operation rather than
///     once per repo: a turn gate, the operation's <see cref="SourceFailureMemo"/>, and the sign-in
///     failures met per source.
/// </summary>
/// <remarks>
///     <para>
///     The owner drops what the shared <see cref="PackageVersionCache"/> holds once before the reads
///     start; each repo's read then runs inside its turn (<see cref="RunInSourceTurnAsync"/>). The turns
///     are taken one read at a time, so the first read of each package reads the sources and fills the
///     cache, and every later read of that package is answered from what it read. Concurrent reads
///     could both miss the cache and read the same source twice, and a server that needs a sign-in
///     would ask once per concurrent read, which is why the turns are not taken side by side.
///     </para>
///     <para>
///     A source that could not be read - unreachable, or a sign-in the user canceled or the server
///     rejected - is not cached; <see cref="Failures"/> remembers it for the length of the operation, so
///     the reads that follow end in the same state without reading the source or asking again. The
///     memo is kept per source and package, so on its own a canceled sign-in would be asked for again
///     by the first read of every other package of the same source. A sign-in is asked for the source,
///     not for one package, so the round also remembers a sign-in failure per source and gives it to
///     the reads of every package of that source before they run (see
///     <see cref="RunInSourceTurnAsync"/>): the user is asked at most once per source for the whole
///     operation.
///     </para>
///     <para>
///     Knows nothing of repo cards or windows: a read is any delegate, and the configured sources are
///     asked through a delegate, so the round serves any caller that reads package sources for many
///     repos at once. Safe for concurrent use: the turn gate is a <see cref="SemaphoreSlim"/>, the memo
///     is thread-safe, and the per-source sign-in failures are only touched inside a turn. The turn gate
///     is not reentrant: a read must never call <see cref="RunInSourceTurnAsync"/> on the same round, or
///     it waits for its own turn forever. Disposed by its owner once every read has finished.
///     </para>
/// </remarks>
internal sealed class PackageSourceReadRound : IDisposable
{
    /// <summary>
    ///     Lets one read at a time reach the package sources (see the class remarks).
    /// </summary>
    private readonly SemaphoreSlim _sourceTurn = new(1, 1);

    /// <summary>
    ///     The first sign-in failure of each source in this round (by alias, case-insensitive), with the
    ///     <see cref="SourceFailureMemo.Generation"/> of <see cref="Failures"/> it was found in, so a
    ///     failure from before the memo was cleared is not given to later reads. Only touched inside a
    ///     turn (see <see cref="RunInSourceTurnAsync"/>), so one read at a time.
    /// </summary>
    private readonly Dictionary<string, (Exception Failure, long Generation)> _signInFailures =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Initializes a new round.
    /// </summary>
    /// <param name="failures">The memo of the source failures of this operation; the owner registers it
    ///     so that a Settings save, or closing Settings without saving, makes it forget (and with it the
    ///     per-source sign-in failures, which are tied to its generation). Must not be
    ///     <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="failures"/> is
    ///     <see langword="null"/>.</exception>
    public PackageSourceReadRound(SourceFailureMemo failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        Failures = failures;
    }

    /// <summary>
    ///     Gets the source failures recorded during this round, replayed to the reads that follow; the
    ///     reads pass it to <see cref="PackageVersionCache"/>.
    /// </summary>
    public SourceFailureMemo Failures { get; }

    /// <summary>
    ///     Runs one repo's reading of the package sources in its turn: waits until no other read of the
    ///     round runs, gives the read the sign-in failures earlier reads met on any source, runs
    ///     <paramref name="read"/>, remembers the sign-in failures it met per source, then lets the next
    ///     read go.
    /// </summary>
    /// <remarks>
    ///     A source that asked for a sign-in the user canceled, or whose sign-in the server rejected,
    ///     still needs one for every package it serves: the failure is recorded in <see cref="Failures"/>
    ///     for <paramref name="packageId"/> on that source before <paramref name="read"/> runs, so the
    ///     read ends in the same "Sign-in needed" state without reading the source or asking again. A
    ///     failure found before the memo was cleared (the user signed in meanwhile) is not given. The
    ///     turn is released however <paramref name="read"/> ends; an exception it throws propagates.
    /// </remarks>
    /// <param name="packageId">The package the read checks, or <see langword="null"/> or blank when it
    ///     has none (nothing is given or remembered then; the read still runs in its turn).</param>
    /// <param name="getSourceAliases">Gets the aliases of the configured sources, asked after
    ///     <paramref name="read"/> for the sign-in failures it met. Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="read">The read, for example a repo's upgrade check, which passes
    ///     <see cref="Failures"/> to the cache. Must not be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Gives up the wait for the turn.</param>
    /// <returns>A task that completes when <paramref name="read"/> has finished.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="getSourceAliases"/> or
    ///     <paramref name="read"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is
    ///     canceled while the read waits for its turn; <paramref name="read"/> then does not run.</exception>
    public async Task RunInSourceTurnAsync(
        string? packageId,
        Func<IEnumerable<string>> getSourceAliases,
        Func<Task> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getSourceAliases);
        ArgumentNullException.ThrowIfNull(read);

        await _sourceTurn.WaitAsync(cancellationToken);
        try
        {
            if (string.IsNullOrWhiteSpace(packageId))
            {
                await read();
                return;
            }

            // A sign-in an earlier read's package met on a source is the answer for this package too
            foreach (var (alias, known) in _signInFailures)
            {
                Failures.Record(alias, packageId, known.Failure, known.Generation);
            }

            await read();
            RememberSignInFailures(packageId, getSourceAliases());
        }
        finally
        {
            _sourceTurn.Release();
        }
    }

    /// <summary>
    ///     Releases the turn gate.
    /// </summary>
    public void Dispose() => _sourceTurn.Dispose();

    /// <summary>
    ///     Remembers, per source, a sign-in failure that a read of a package met (or was given), for the
    ///     reads of the other packages that follow.
    /// </summary>
    /// <param name="packageId">The package the read checked.</param>
    /// <param name="sourceAliases">The aliases of the configured sources.</param>
    private void RememberSignInFailures(string packageId, IEnumerable<string> sourceAliases)
    {
        // The generation is taken before the memo is read: a failure read before a clear that happens
        // afterwards then carries the old generation, and Record drops it
        var generation = Failures.Generation;
        // codeql[cs/linq/missed-where] The condition binds the failure and the known entry that the body uses, so it cannot move into a Where
        foreach (var alias in sourceAliases)
        {
            if (Failures.TryGetFailure(alias, packageId, out var failure)
                && failure is PackageSourceAccessException
                {
                    Kind: PackageSourceFailureKind.AuthenticationFailed or PackageSourceFailureKind.SignInCanceled
                }
                && (!_signInFailures.TryGetValue(alias, out var known) || known.Generation != generation))
            {
                _signInFailures[alias] = (failure, generation);
            }
        }
    }
}
