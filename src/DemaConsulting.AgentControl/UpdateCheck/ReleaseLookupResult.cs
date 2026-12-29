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

using DemaConsulting.AgentControl.AgentPackageManagement;

namespace DemaConsulting.AgentControl.UpdateCheck;

/// <summary>
///     The newest published AgentControl release: its version and the address of its release page.
/// </summary>
/// <remarks>
///     A supporting value type of <see cref="GitHubReleaseClient"/>: the client only builds one for a
///     release that is neither a draft nor a prerelease, whose version has no prerelease suffix and
///     whose page is exactly the release's page of the AgentControl repository on GitHub
///     (<c>https://github.com/demaconsulting/AgentControl/releases/tag/{tag}</c> with the default port,
///     no user info, query or fragment), so a consumer can open <see cref="Page"/> in the user's
///     browser without checking it again. Immutable and thread-safe.
/// </remarks>
/// <param name="Version">The release's version, parsed from its tag (a leading <c>v</c> removed);
///     never a prerelease.</param>
/// <param name="Page">The absolute https address of the release's page of the AgentControl repository
///     on <c>github.com</c>.</param>
internal sealed record LatestRelease(PackageVersion Version, Uri Page);

/// <summary>
///     What a look-up of the latest AgentControl release ended with.
/// </summary>
internal enum ReleaseLookupOutcome
{
    /// <summary>
    ///     A usable release was found; <see cref="ReleaseLookupResult.Release"/> holds it.
    /// </summary>
    Found,

    /// <summary>
    ///     The answer was read, but the latest release is a draft or a prerelease, so there is no
    ///     release to offer.
    /// </summary>
    NoUsableRelease,

    /// <summary>
    ///     The latest release could not be found out (no network, a refused or rate-limited request, a
    ///     time-out, an unreadable answer); <see cref="ReleaseLookupResult.Reason"/> says why.
    /// </summary>
    Failed
}

/// <summary>
///     The result of one look-up of the latest AgentControl release, returned instead of an exception
///     so that a failure can never escape a background check.
/// </summary>
/// <remarks>
///     A supporting value type of <see cref="GitHubReleaseClient"/>. Created only through
///     <see cref="FoundRelease"/>, <see cref="NoUsable"/> and <see cref="Failure"/>, which keep the
///     invariants: <see cref="Release"/> is set exactly when <see cref="Outcome"/> is
///     <see cref="ReleaseLookupOutcome.Found"/>, and <see cref="Reason"/> is set for the two other
///     outcomes. Immutable and thread-safe.
/// </remarks>
internal sealed class ReleaseLookupResult
{
    /// <summary>
    ///     Initializes a result; use the factory methods.
    /// </summary>
    /// <param name="outcome">What the look-up ended with.</param>
    /// <param name="release">The release found, for <see cref="ReleaseLookupOutcome.Found"/> only.</param>
    /// <param name="reason">Why there is no release, for the other outcomes only.</param>
    private ReleaseLookupResult(ReleaseLookupOutcome outcome, LatestRelease? release, string? reason)
    {
        Outcome = outcome;
        Release = release;
        Reason = reason;
    }

    /// <summary>
    ///     Gets what the look-up ended with.
    /// </summary>
    public ReleaseLookupOutcome Outcome { get; }

    /// <summary>
    ///     Gets the release found, or <see langword="null"/> unless <see cref="Outcome"/> is
    ///     <see cref="ReleaseLookupOutcome.Found"/>.
    /// </summary>
    public LatestRelease? Release { get; }

    /// <summary>
    ///     Gets a short, user-readable reason there is no release (for example <c>GitHub refused the
    ///     request or limited the rate of requests (HTTP 403)</c>), or <see langword="null"/> when one
    ///     was found. Never holds a secret: the request carries none.
    /// </summary>
    public string? Reason { get; }

    /// <summary>
    ///     Creates the result of a look-up that found a usable release.
    /// </summary>
    /// <param name="release">The release. Must not be <see langword="null"/>.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="release"/> is
    ///     <see langword="null"/>.</exception>
    public static ReleaseLookupResult FoundRelease(LatestRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        return new ReleaseLookupResult(ReleaseLookupOutcome.Found, release, null);
    }

    /// <summary>
    ///     Creates the result of a look-up whose latest release is a draft or a prerelease.
    /// </summary>
    /// <param name="reason">Why the release is not usable. Must not be blank.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="reason"/> is blank.</exception>
    public static ReleaseLookupResult NoUsable(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new ReleaseLookupResult(ReleaseLookupOutcome.NoUsableRelease, null, reason);
    }

    /// <summary>
    ///     Creates the result of a look-up that could not find out the latest release.
    /// </summary>
    /// <param name="reason">Why. Must not be blank.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="reason"/> is blank.</exception>
    public static ReleaseLookupResult Failure(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new ReleaseLookupResult(ReleaseLookupOutcome.Failed, null, reason);
    }
}
