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

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.UiTests;

/// <summary>
///     An in-process stand-in for GitHub's latest-release resource of the AgentControl repository, served
///     over plain HTTP by Kestrel on a fresh loopback port, so the application's release check can be
///     tested end to end without contacting GitHub.
/// </summary>
/// <remarks>
///     Answers <c>GET /repos/demaconsulting/AgentControl/releases/latest</c> with the JSON of one release
///     (its tag, a release page on <c>github.com</c>, and the draft and prerelease flags off), like GitHub
///     does; every other path is answered 404. Counts the requests, so a test can tell the background
///     check and the About window's check apart. Thread-safe for the counting.
/// </remarks>
internal sealed class MockReleaseServer : IAsyncDisposable
{
    /// <summary>
    ///     The path GitHub serves the latest release of the AgentControl repository at.
    /// </summary>
    private const string LatestReleasePath = "/repos/demaconsulting/AgentControl/releases/latest";

    /// <summary>
    ///     The running web application.
    /// </summary>
    private readonly WebApplication _app;

    /// <summary>
    ///     The tag of the release served.
    /// </summary>
    private readonly string _tag;

    /// <summary>
    ///     Backing field for <see cref="RequestCount"/>.
    /// </summary>
    private int _requestCount;

    /// <summary>
    ///     Initializes the server around an already built (not yet started) web application.
    /// </summary>
    /// <param name="app">The web application.</param>
    /// <param name="tag">The tag of the release served.</param>
    private MockReleaseServer(WebApplication app, string tag)
    {
        _app = app;
        _tag = tag;
    }

    /// <summary>
    ///     Gets the address of the latest-release resource, to pass as <c>--update-check-url</c>.
    /// </summary>
    public string LatestReleaseUrl { get; private set; } = string.Empty;

    /// <summary>
    ///     Gets how many requests of the latest release were answered.
    /// </summary>
    public int RequestCount => Volatile.Read(ref _requestCount);

    /// <summary>
    ///     Starts a server on a fresh loopback port that announces the release <paramref name="tag"/>.
    /// </summary>
    /// <param name="tag">The tag of the release served, such as <c>9.9.9</c>.</param>
    /// <returns>The running server.</returns>
    public static async Task<MockReleaseServer> StartAsync(string tag)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Logging.ClearProviders();

        // Port 0 lets the OS pick a free port; the real address is read back after the start
#pragma warning disable S5332 // Plain HTTP on loopback is the point of this test server: no TLS certificate needed
        builder.WebHost.UseUrls("http://127.0.0.1:0");
#pragma warning restore S5332
        var app = builder.Build();
        var server = new MockReleaseServer(app, tag);
        app.MapGet(LatestReleasePath, server.AnswerLatestRelease);
        await app.StartAsync();
        server.LatestReleaseUrl = app.Urls.First() + LatestReleasePath;
        return server;
    }

    /// <summary>
    ///     Stops the server and releases its port.
    /// </summary>
    /// <returns>A task that completes when the server has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    /// <summary>
    ///     Answers a request of the latest release with the release's JSON, as GitHub does.
    /// </summary>
    /// <returns>The JSON result.</returns>
    private IResult AnswerLatestRelease()
    {
        Interlocked.Increment(ref _requestCount);
        return Results.Json(new Dictionary<string, object>
        {
            ["tag_name"] = _tag,
            ["name"] = $"AgentControl {_tag}",
            ["html_url"] = $"https://github.com/demaconsulting/AgentControl/releases/tag/{_tag}",
            ["draft"] = false,
            ["prerelease"] = false
        });
    }
}
