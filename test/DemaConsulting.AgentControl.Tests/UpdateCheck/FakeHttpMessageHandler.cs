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

using System.Net;
using System.Text;

namespace DemaConsulting.AgentControl.Tests.UpdateCheck;

/// <summary>
///     An <see cref="HttpMessageHandler"/> that answers every request from a delegate and records the
///     requests it received, so the release client can be tested without a network.
/// </summary>
/// <remarks>
///     Thread-safe for the recording; configure the answer before the first request.
/// </remarks>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    /// <summary>
    ///     Produces the answer to a request.
    /// </summary>
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

    /// <summary>
    ///     The requests received.
    /// </summary>
    private readonly List<HttpRequestMessage> _requests = [];

    /// <summary>
    ///     Initializes a handler that answers with <paramref name="respond"/>.
    /// </summary>
    /// <param name="respond">Produces the answer to a request.</param>
    public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    {
        _respond = respond;
    }

    /// <summary>
    ///     Gets the requests received so far.
    /// </summary>
    public IReadOnlyList<HttpRequestMessage> Requests
    {
        get
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>
    ///     Creates a handler that answers every request with a JSON body and a status.
    /// </summary>
    /// <param name="json">The body.</param>
    /// <param name="status">The status; 200 by default.</param>
    /// <returns>The handler.</returns>
    public static FakeHttpMessageHandler Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        // codeql[cs/local-not-disposed] The response is handed to the HttpClient under test, which disposes it once the content is read
        new((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));

    /// <summary>
    ///     Builds the JSON of a GitHub release.
    /// </summary>
    /// <param name="tag">The tag name.</param>
    /// <param name="page">The release page address, or <see langword="null"/> for the release's page of
    ///     the AgentControl repository on GitHub.</param>
    /// <param name="draft">The draft flag.</param>
    /// <param name="prerelease">The prerelease flag.</param>
    /// <returns>The JSON text.</returns>
    public static string ReleaseJson(
        string tag,
        string? page = null,
        bool draft = false,
        bool prerelease = false) =>
        $$"""
          {
            "tag_name": "{{tag}}",
            "name": "AgentControl {{tag}}",
            "html_url": "{{page ?? $"https://github.com/demaconsulting/AgentControl/releases/tag/{tag}"}}",
            "draft": {{(draft ? "true" : "false")}},
            "prerelease": {{(prerelease ? "true" : "false")}},
            "assets": []
          }
          """;

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_requests)
        {
            _requests.Add(request);
        }

        return _respond(request, cancellationToken);
    }
}
