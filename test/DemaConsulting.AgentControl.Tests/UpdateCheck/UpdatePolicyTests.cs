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
using DemaConsulting.AgentControl.UpdateCheck;

namespace DemaConsulting.AgentControl.Tests.UpdateCheck;

/// <summary>
///     Unit tests for <see cref="UpdatePolicy"/>.
/// </summary>
public class UpdatePolicyTests
{
    /// <summary>
    ///     A fixed clock reading for the tests.
    /// </summary>
    private static readonly DateTimeOffset Now = new(2027, 3, 15, 9, 30, 0, TimeSpan.Zero);

    /// <summary>
    ///     Test that a development build (version 0.0.0 in any form) or text that is not a version never
    ///     checks.
    /// </summary>
    /// <param name="version">The running version.</param>
    [Theory]
    [InlineData("0.0.0")]
    [InlineData("0.0.0+0123abc")]
    [InlineData("0.0.0-run.5+0123abc")]
    [InlineData("nonsense")]
    [InlineData("")]
    public void UpdatePolicy_GetCheckableVersion_DevelopmentOrUnreadableBuild_ReturnsNull(string version)
    {
        // Act / Assert: no version to check with
        Assert.Null(UpdatePolicy.GetCheckableVersion(version));
    }

    /// <summary>
    ///     Test that a release build checks with its version, without the build metadata.
    /// </summary>
    [Fact]
    public void UpdatePolicy_GetCheckableVersion_ReleaseBuild_ReturnsVersionWithoutMetadata()
    {
        // Act: the informational version of a release build
        var version = UpdatePolicy.GetCheckableVersion("1.2.3+0123456789abcdef");

        // Assert: 1.2.3, without the commit
        Assert.NotNull(version);
        Assert.Equal("1.2.3", version.ToString());
    }

    /// <summary>
    ///     Test that a check is due when there was none yet.
    /// </summary>
    [Fact]
    public void UpdatePolicy_IsCheckDue_NeverChecked_ReturnsTrue()
    {
        // Act / Assert: due
        Assert.True(UpdatePolicy.IsCheckDue(true, null, Now));
    }

    /// <summary>
    ///     Test that a check is not due less than a day after the last one.
    /// </summary>
    [Fact]
    public void UpdatePolicy_IsCheckDue_CheckedLessThanADayAgo_ReturnsFalse()
    {
        // Act / Assert: not due 23 hours 59 minutes later
        Assert.False(UpdatePolicy.IsCheckDue(true, Now.AddDays(-1).AddMinutes(1), Now));
    }

    /// <summary>
    ///     Test that a check is due a day after the last one.
    /// </summary>
    [Fact]
    public void UpdatePolicy_IsCheckDue_CheckedADayAgo_ReturnsTrue()
    {
        // Act / Assert: due exactly one day later
        Assert.True(UpdatePolicy.IsCheckDue(true, Now.AddDays(-1), Now));
    }

    /// <summary>
    ///     Test that a last check in the future (the clock was set back) makes a check due.
    /// </summary>
    [Fact]
    public void UpdatePolicy_IsCheckDue_LastCheckInFuture_ReturnsTrue()
    {
        // Act / Assert: due
        Assert.True(UpdatePolicy.IsCheckDue(true, Now.AddDays(3), Now));
    }

    /// <summary>
    ///     Test that no check is due while checking is turned off.
    /// </summary>
    [Fact]
    public void UpdatePolicy_IsCheckDue_ChecksTurnedOff_ReturnsFalse()
    {
        // Act / Assert: never due
        Assert.False(UpdatePolicy.IsCheckDue(false, null, Now));
    }

    /// <summary>
    ///     Test that a newer release is announced.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_NewerRelease_ReturnsTrue()
    {
        // Act / Assert: 1.3.0 is announced to 1.2.3
        Assert.True(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), null, null, Now));
    }

    /// <summary>
    ///     Test that the same or an older release is not announced.
    /// </summary>
    /// <param name="latest">The latest release.</param>
    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.2.2")]
    [InlineData("0.9.0")]
    public void UpdatePolicy_ShouldNotify_SameOrOlderRelease_ReturnsFalse(string latest)
    {
        // Act / Assert: not announced to 1.2.3
        Assert.False(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release(latest), null, null, Now));
    }

    /// <summary>
    ///     Test that a prerelease is never announced, even when it is newer.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_PrereleaseLatest_ReturnsFalse()
    {
        // Act / Assert: 2.0.0-rc.1 is not announced to 1.2.3
        Assert.False(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("2.0.0-rc.1"), null, null, Now));
    }

    /// <summary>
    ///     Test that the skipped version is not announced.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_SkippedVersion_ReturnsFalse()
    {
        // Act / Assert: the skipped 1.3.0 is not announced
        Assert.False(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), "1.3.0", null, Now));
    }

    /// <summary>
    ///     Test that a release that is the skipped version or older than it is not announced, though it is
    ///     newer than the running version.
    /// </summary>
    /// <param name="skippedVersion">The version the user skipped.</param>
    [Theory]
    [InlineData("1.3.0")]
    [InlineData("1.4.0")]
    public void UpdatePolicy_ShouldNotify_SkippedOrOlderThanSkipped_ReturnsFalse(string skippedVersion)
    {
        // Act / Assert: 1.3.0 is not announced once 1.3.0 or the later 1.4.0 was skipped
        Assert.False(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), skippedVersion, null, Now));
    }

    /// <summary>
    ///     Test that a stored skipped version that is blank or not a version is ignored, so a damaged
    ///     setting never silences a newer release.
    /// </summary>
    /// <param name="skippedVersion">The stored skipped version.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a version")]
    [InlineData("1.3")]
    public void UpdatePolicy_ShouldNotify_MalformedSkippedVersion_IsIgnored(string skippedVersion)
    {
        // Act / Assert: 1.3.0 is announced as if nothing was skipped
        Assert.True(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), skippedVersion, null, Now));
    }

    /// <summary>
    ///     Test that a skipped version stored with surrounding white space still counts.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_SkippedVersionWithWhiteSpace_StillSkips()
    {
        // Act / Assert: " 1.3.0 " silences 1.3.0
        Assert.False(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), " 1.3.0 ", null, Now));
    }

    /// <summary>
    ///     Test that a missing running version or release is refused.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_NullRunningOrLatest_ThrowsArgumentNullException()
    {
        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => UpdatePolicy.ShouldNotify(null!, Release("1.3.0"), null, null, Now));
        Assert.Throws<ArgumentNullException>(() => UpdatePolicy.ShouldNotify(Version("1.2.3"), null!, null, null, Now));
    }

    /// <summary>
    ///     Test that a reminder delay that is not a defined value is refused.
    /// </summary>
    [Fact]
    public void UpdatePolicy_RemindAfter_UndefinedDelay_ThrowsArgumentOutOfRangeException()
    {
        // Act / Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => UpdatePolicy.RemindAfter((UpdateReminderDelay)99, Now));
    }

    /// <summary>
    ///     Test that a release newer than the skipped version is announced again.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_NewerThanSkippedVersion_ReturnsTrue()
    {
        // Act / Assert: 1.4.0 is announced although 1.3.0 was skipped
        Assert.True(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.4.0"), "1.3.0", null, Now));
    }

    /// <summary>
    ///     Test that a reminder ends one day, one week or one calendar month later.
    /// </summary>
    [Fact]
    public void UpdatePolicy_RemindAfter_EachDelay_AddsADayAWeekOrAMonth()
    {
        // Act / Assert: each delay from the fixed clock
        Assert.Equal(Now.AddDays(1), UpdatePolicy.RemindAfter(UpdateReminderDelay.OneDay, Now));
        Assert.Equal(Now.AddDays(7), UpdatePolicy.RemindAfter(UpdateReminderDelay.OneWeek, Now));
        Assert.Equal(new DateTimeOffset(2027, 4, 15, 9, 30, 0, TimeSpan.Zero), UpdatePolicy.RemindAfter(UpdateReminderDelay.OneMonth, Now));
    }

    /// <summary>
    ///     Test that nothing is announced before the reminder's time.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_BeforeReminderDate_ReturnsFalse()
    {
        // Act / Assert: a week's reminder set yesterday still runs
        Assert.False(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), null, Now.AddDays(6), Now));
    }

    /// <summary>
    ///     Test that a release is announced once the reminder's time has passed.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_ReminderDatePassed_ReturnsTrue()
    {
        // Act / Assert: the reminder ended an hour ago
        Assert.True(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), null, Now.AddHours(-1), Now));
    }

    /// <summary>
    ///     Test that a reminder further away than AgentControl can set (more than a month and a day) is
    ///     ignored, so a damaged value cannot silence the notice for good.
    /// </summary>
    [Fact]
    public void UpdatePolicy_ShouldNotify_ReminderImplausiblyFarAway_IsIgnored()
    {
        // Act / Assert: a reminder a year away does not pause the notice
        Assert.True(UpdatePolicy.ShouldNotify(Version("1.2.3"), Release("1.3.0"), null, Now.AddYears(1), Now));
    }

    /// <summary>
    ///     Test that a reminder runs only while its end is still ahead and no further away than
    ///     AgentControl can set (a month and a day).
    /// </summary>
    /// <param name="hoursAhead">How far the reminder's end lies ahead, in hours (negative for past), or
    ///     <see langword="null"/> for no reminder.</param>
    /// <param name="expected">Whether the reminder runs.</param>
    [Theory]
    [InlineData(null, false)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(24 * 30, true)]
    [InlineData(24 * 365, false)]
    public void UpdatePolicy_IsReminderActive_OnlyFutureAndPlausibleReminderRuns(int? hoursAhead, bool expected)
    {
        // Arrange: the reminder's end
        DateTimeOffset? remindAfter = hoursAhead is { } hours ? Now.AddHours(hours) : null;

        // Act / Assert: runs only when ahead and plausible
        Assert.Equal(expected, UpdatePolicy.IsReminderActive(remindAfter, Now));
    }

    /// <summary>
    ///     Test that a reminder that ends exactly one month and one day from now is accepted, and one that
    ///     ends the least bit later is ignored.
    /// </summary>
    [Fact]
    public void UpdatePolicy_IsReminderActive_AtPlausibilityBoundary_AcceptsEndOnItAndRejectsJustPast()
    {
        // Arrange: the latest end AgentControl could have set, and the least bit later
        var boundary = Now.AddMonths(1).AddDays(1);
        var justPast = boundary.AddTicks(1);

        // Act
        var onBoundary = UpdatePolicy.IsReminderActive(boundary, Now);
        var pastBoundary = UpdatePolicy.IsReminderActive(justPast, Now);

        // Assert
        Assert.True(onBoundary);
        Assert.False(pastBoundary);
        Assert.Equal(new DateTimeOffset(2027, 4, 16, 9, 30, 0, TimeSpan.Zero), boundary);
    }

    /// <summary>
    ///     Test that a month's reminder set at the end of a month ends on the last day of the next month
    ///     (and in the next year from December), and still counts as a plausible reminder.
    /// </summary>
    /// <param name="year">The year of the clock reading.</param>
    /// <param name="month">The month of the clock reading.</param>
    /// <param name="day">The day of the clock reading.</param>
    /// <param name="expectedYear">The year the reminder ends in.</param>
    /// <param name="expectedMonth">The month the reminder ends in.</param>
    /// <param name="expectedDay">The day the reminder ends on.</param>
    [Theory]
    [InlineData(2027, 1, 31, 2027, 2, 28)]
    [InlineData(2028, 1, 31, 2028, 2, 29)]
    [InlineData(2027, 3, 31, 2027, 4, 30)]
    [InlineData(2027, 12, 31, 2028, 1, 31)]
    public void UpdatePolicy_RemindAfter_OneMonthAtEndOfMonth_EndsOnLastDayOfNextMonth(
        int year, int month, int day, int expectedYear, int expectedMonth, int expectedDay)
    {
        // Arrange: a clock reading at the end of a month
        var now = new DateTimeOffset(year, month, day, 9, 30, 0, TimeSpan.Zero);

        // Act
        var until = UpdatePolicy.RemindAfter(UpdateReminderDelay.OneMonth, now);
        var active = UpdatePolicy.IsReminderActive(until, now);

        // Assert: the calendar month is clamped to the shorter month, and the reminder runs
        Assert.Equal(new DateTimeOffset(expectedYear, expectedMonth, expectedDay, 9, 30, 0, TimeSpan.Zero), until);
        Assert.True(active);
    }

    /// <summary>
    ///     Parses a version for a test.
    /// </summary>
    /// <param name="text">The version text.</param>
    /// <returns>The version.</returns>
    private static PackageVersion Version(string text)
    {
        Assert.True(PackageVersion.TryParse(text, out var version));
        return version!;
    }

    /// <summary>
    ///     Builds a release for a test.
    /// </summary>
    /// <param name="version">The version text.</param>
    /// <returns>The release.</returns>
    private static LatestRelease Release(string version) =>
        new(Version(version), new Uri($"https://github.com/demaconsulting/AgentControl/releases/tag/{version}"));
}
