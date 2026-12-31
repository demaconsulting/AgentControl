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

using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.PackageCredentials;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     The one exception boundary of the windows' asynchronous event handlers: runs the handler's
///     work, ignores a cancellation, and logs - and, where the window can, shows - anything else, so
///     no <see langword="async void"/> handler can leave an exception unhandled on the UI thread.
/// </summary>
/// <remarks>
///     A supporting type of <c>LauncherUI</c>, not a unit. An event handler is a plain method that
///     hands its work to <c>Run</c> (which starts it at once, on the calling thread, exactly
///     as an <see langword="async void"/> handler would run up to its first <see langword="await"/>)
///     instead of being <see langword="async void"/> itself. <see cref="RunAsync"/> is the same
///     boundary as a task that never faults, so tests can await it. Work that must always answer a
///     request (a dialog's question, a pending save) keeps its own <see langword="finally"/> inside
///     the work; the boundary only decides what happens to what escapes it.
/// </remarks>
internal static class UiTaskRunner
{
    /// <summary>
    ///     The application logger used when the caller supplies none.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Minor Code Smell",
        "S6669:Logger field or property name should comply with a naming convention",
        Justification = "The name says what the logger is for: the one used when the caller supplies none, as the fallback in Run.")]
    private static readonly ILogger DefaultLogger = AppLogging.Factory.CreateLogger(nameof(UiTaskRunner));

    /// <summary>
    ///     Starts <paramref name="work"/> and returns at once; whatever the work throws is handled as
    ///     <see cref="RunAsync"/> describes.
    /// </summary>
    /// <param name="work">The handler's work; it is started on the calling thread.</param>
    /// <param name="logger">Receives the failure.</param>
    /// <param name="operation">What the work does, in words that finish "... failed" (for example
    ///     "Showing the branch dialog"), for the log and the message.</param>
    /// <param name="showError">Shows the user a message about the failure, or <see langword="null"/>
    ///     to only log it; a failure of this callback is logged and swallowed.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="work"/> or
    ///     <paramref name="logger"/> is <see langword="null"/>.</exception>
    public static void Run(Func<Task> work, ILogger logger, string operation, Action<string>? showError = null)
    {
        // Validated here, synchronously, so a bad argument throws to the caller instead of becoming a
        // faulted task that nobody observes
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(logger);

        // The task never faults, so dropping it is safe; it is not awaited because the handler
        // returns to the dispatcher
        _ = RunAsync(work, logger, operation, showError);
    }

    /// <summary>
    ///     Starts <paramref name="work"/> like <see cref="Run(Func{Task}, ILogger, string, Action{string}?)"/>
    ///     and only logs a failure, through the application logger; for the handlers of dialogs, whose
    ///     view models report their own failures.
    /// </summary>
    /// <param name="work">The handler's work; it is started on the calling thread.</param>
    /// <param name="operation">What the work does, in words that finish "... failed".</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="work"/> is
    ///     <see langword="null"/>.</exception>
    public static void Run(Func<Task> work, string operation) => Run(work, DefaultLogger, operation);

    /// <summary>
    ///     Runs <paramref name="work"/> and completes when it has ended, without ever faulting.
    /// </summary>
    /// <remarks>
    ///     A cancellation (<see cref="OperationCanceledException"/>) is a normal end and is ignored.
    ///     Any other exception - thrown before the work's first <see langword="await"/> or after it -
    ///     is logged (through a <see cref="SecretRedactingLogger"/>, so no secret reaches the log) and
    ///     then shown through <paramref name="showError"/> with its secrets redacted.
    /// </remarks>
    /// <param name="work">The handler's work.</param>
    /// <param name="logger">Receives the failure.</param>
    /// <param name="operation">What the work does, for the log and the message.</param>
    /// <param name="showError">Shows the user a message about the failure, or <see langword="null"/>
    ///     to only log it.</param>
    /// <returns>A task that completes when the work has ended and its failure, if any, was
    ///     handled.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="work"/> or
    ///     <paramref name="logger"/> is <see langword="null"/>.</exception>
    public static async Task RunAsync(Func<Task> work, ILogger logger, string operation, Action<string>? showError = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(logger);

        var safeLogger = logger as SecretRedactingLogger ?? new SecretRedactingLogger(logger);
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            // A canceled handler is a normal end
        }
        catch (Exception ex)
        {
            safeLogger.LogError(ex, "{Operation} failed", operation);
            if (showError is not null)
            {
                try
                {
                    showError(SecretRedactor.Redact($"{operation} failed: {ex.Message}"));
                }
                catch (Exception showFailure)
                {
                    safeLogger.LogError(showFailure, "Could not tell the user that {Operation} failed", operation);
                }
            }
        }
    }
}
