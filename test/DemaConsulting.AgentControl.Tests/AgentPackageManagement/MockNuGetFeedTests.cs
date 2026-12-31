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

namespace DemaConsulting.AgentControl.Tests.AgentPackageManagement;

/// <summary>
///     Tests of <see cref="MockNuGetFeed"/>'s port handling: the NuGet library remembers a feed's service
///     index by URL for the life of the process, so no two feeds of a test run may share a port.
/// </summary>
/// <remarks>
///     Runs in the <c>RealProcess</c> collection with every other class that starts a feed, so no feed
///     starts while these tests count the ports.
/// </remarks>
[Collection("RealProcess")]
public sealed class MockNuGetFeedTests
{
    /// <summary>
    ///     Test that a port which a feed used stays claimed after the feed has stopped, so the OS handing it
    ///     out again can never bring a second feed up on the URL of the first.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task MockNuGetFeed_StartAsync_PortOfStoppedFeed_StaysClaimed()
    {
        // Arrange: a feed that has been stopped
        var stopped = await MockNuGetFeed.StartAsync();
        var port = new Uri(stopped.BaseUrl).Port;
        await stopped.DisposeAsync();

        // Act: another claim of the same port, as when the OS names it again
        var claimedAgain = MockNuGetFeed.TryReservePort(port);

        // Assert: refused
        Assert.False(claimedAgain);
    }

    /// <summary>
    ///     Test that feeds started one after the other, each stopped before the next starts (the way the
    ///     tests use them), never share a port.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task MockNuGetFeed_StartAsync_FeedsOneAfterAnother_NeverShareAPort()
    {
        // Arrange
        var ports = new List<int>();

        // Act: start and stop several feeds in turn
        for (var i = 0; i < 8; i++)
        {
            var feed = await MockNuGetFeed.StartAsync();
            ports.Add(new Uri(feed.BaseUrl).Port);
            await feed.DisposeAsync();
        }

        // Assert: every feed had a port of its own
        Assert.Equal(ports.Count, ports.Distinct().Count());
    }

    /// <summary>
    ///     Test that a port nobody has claimed is granted once, and refused the second time.
    /// </summary>
    [Fact]
    public void MockNuGetFeed_TryReservePort_UnclaimedPort_GrantedOnlyOnce()
    {
        // Arrange: a port number that no feed can have used (outside the range the OS hands out)
        const int unusedPort = 1;

        // Act
        var first = MockNuGetFeed.TryReservePort(unusedPort);
        var second = MockNuGetFeed.TryReservePort(unusedPort);

        // Assert
        Assert.True(first);
        Assert.False(second);
    }
}
