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
///     How long the user asked to be left alone before the next release notice.
/// </summary>
internal enum UpdateReminderDelay
{
    /// <summary>
    ///     Remind me in one day.
    /// </summary>
    OneDay,

    /// <summary>
    ///     Remind me in one week.
    /// </summary>
    OneWeek,

    /// <summary>
    ///     Remind me in one month.
    /// </summary>
    OneMonth
}

/// <summary>
///     The rules of the release notice: which builds check, when a check is due, whether a release is
///     announced, and when a reminder ends.
/// </summary>
/// <remarks>
///     Kept apart from the network and the window so every decision can be tested with plain values:
///     the functions are pure, take the clock reading as a parameter and never read the settings or the
///     time themselves. Versions are compared with <see cref="PackageVersion"/>, the comparison the
///     package pins already use (Semantic Versioning precedence, build metadata ignored). Stateless and
///     thread-safe.
/// </remarks>
internal static class UpdatePolicy
{
    /// <summary>
    ///     The shortest time between two background checks: one day.
    /// </summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);

    /// <summary>
    ///     Gets the version a running build compares releases with, or tells that it never checks.
    /// </summary>
    /// <remarks>
    ///     Development builds carry version <c>0.0.0</c> (a local build, with or without a
    ///     <c>-run.N</c> suffix or build metadata) and never check: they are not releases, and every
    ///     release would look newer. Text that is not a version never checks either.
    /// </remarks>
    /// <param name="informationalVersion">The running application's informational version (for example
    ///     <c>1.2.3+0123abc</c>); may be <see langword="null"/>.</param>
    /// <returns>The version without build metadata, or <see langword="null"/> for a development build
    ///     or text that is not a version.</returns>
    public static PackageVersion? GetCheckableVersion(string? informationalVersion)
    {
        if (!PackageVersion.TryParse(informationalVersion?.Trim(), out var version) || version is null)
        {
            return null;
        }

        if (version is { Major: 0, Minor: 0, Patch: 0, Revision: 0 })
        {
            return null;
        }

        // The build metadata (the commit) plays no part in a comparison; it is left out of the text too
        return new PackageVersion(version.Major, version.Minor, version.Patch, version.Prerelease, version.Revision);
    }

    /// <summary>
    ///     Tells whether the background check is due.
    /// </summary>
    /// <param name="checksEnabled">Whether the user lets AgentControl check for new versions.</param>
    /// <param name="lastCheck">When the last background check ended, or <see langword="null"/> for
    ///     never.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="false"/> when checking is turned off; otherwise <see langword="true"/>
    ///     when there was no check yet, the last one was at least <see cref="CheckInterval"/> ago, or it
    ///     lies in the future (the clock was set back, so the stored time means nothing).</returns>
    public static bool IsCheckDue(bool checksEnabled, DateTimeOffset? lastCheck, DateTimeOffset now)
    {
        if (!checksEnabled)
        {
            return false;
        }

        if (lastCheck is not { } last || last > now)
        {
            return true;
        }

        return now - last >= CheckInterval;
    }

    /// <summary>
    ///     Tells whether a release is announced to the user.
    /// </summary>
    /// <remarks>
    ///     A reminder pauses every notice until its time, whatever the release; see
    ///     <see cref="IsReminderActive"/> for the reminders that count.
    /// </remarks>
    /// <param name="running">The running version (see <see cref="GetCheckableVersion"/>). Must not be
    ///     <see langword="null"/>.</param>
    /// <param name="latest">The latest release. Must not be <see langword="null"/>.</param>
    /// <param name="skippedVersion">The version the user chose to skip, or <see langword="null"/>; text
    ///     that is not a version is ignored.</param>
    /// <param name="remindAfter">The end of the reminder pause, or <see langword="null"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when the release is a release version (no prerelease suffix)
    ///     newer than <paramref name="running"/>, newer than the skipped version, and no reminder pause
    ///     is running.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="running"/> or
    ///     <paramref name="latest"/> is <see langword="null"/>.</exception>
    public static bool ShouldNotify(
        PackageVersion running, LatestRelease latest, string? skippedVersion, DateTimeOffset? remindAfter, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(running);
        ArgumentNullException.ThrowIfNull(latest);

        // Only a newer release version is worth a notice
        if (latest.Version.Prerelease is not null || latest.Version <= running)
        {
            return false;
        }

        // A skipped version stays quiet; a version newer than it is announced again
        if (PackageVersion.TryParse(skippedVersion?.Trim(), out var skipped) && skipped is not null
            && latest.Version <= skipped)
        {
            return false;
        }

        // A plausible reminder pauses the notice until its time
        return !IsReminderActive(remindAfter, now);
    }

    /// <summary>
    ///     Tells whether a reminder pause is running.
    /// </summary>
    /// <remarks>
    ///     A reminder further away than one month and one day cannot have been set by AgentControl (the
    ///     longest delay is one month) and is ignored, so a damaged or hand-edited value cannot silence
    ///     the notice for good.
    /// </remarks>
    /// <param name="remindAfter">The end of the reminder pause, or <see langword="null"/>.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when the pause ends after <paramref name="now"/> and no later
    ///     than one month and one day after it.</returns>
    public static bool IsReminderActive(DateTimeOffset? remindAfter, DateTimeOffset now) =>
        remindAfter is { } until && until > now && until <= now.AddMonths(1).AddDays(1);

    /// <summary>
    ///     Computes when a reminder pause ends.
    /// </summary>
    /// <param name="delay">The delay the user chose.</param>
    /// <param name="now">The current time.</param>
    /// <returns><paramref name="now"/> plus one day, seven days or one calendar month.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="delay"/> is not a
    ///     defined value.</exception>
    public static DateTimeOffset RemindAfter(UpdateReminderDelay delay, DateTimeOffset now) => delay switch
    {
        UpdateReminderDelay.OneDay => now.AddDays(1),
        UpdateReminderDelay.OneWeek => now.AddDays(7),
        UpdateReminderDelay.OneMonth => now.AddMonths(1),
        _ => throw new ArgumentOutOfRangeException(nameof(delay), delay, "Unknown reminder delay.")
    };
}
