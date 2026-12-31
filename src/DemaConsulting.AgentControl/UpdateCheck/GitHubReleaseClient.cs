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

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DemaConsulting.AgentControl.AgentPackageManagement;
using DemaConsulting.AgentControl.Logging;
using DemaConsulting.AgentControl.PackageCredentials;
using DemaConsulting.AgentControl.Utilities;
using Microsoft.Extensions.Logging;

namespace DemaConsulting.AgentControl.UpdateCheck;

/// <summary>
///     Asks GitHub's REST API which AgentControl release is the latest, anonymously, and turns every
///     answer - including no answer - into a <see cref="ReleaseLookupResult"/>.
/// </summary>
/// <remarks>
///     <para>
///     Besides the package sources the user configures and the git remotes of the user's repositories
///     (and the certificate revocation checks of signed packages), this is AgentControl's only outbound
///     call. It
///     sends one HTTPS <c>GET</c> to <see cref="DefaultEndpoint"/> (GitHub's "latest release" resource of
///     the <c>demaconsulting/AgentControl</c> repository, which already leaves out drafts and
///     prereleases) with a <c>User-Agent</c> (GitHub refuses requests without one), the GitHub JSON
///     media type and API version, and no <c>Authorization</c> header and no cookies: nothing about the
///     user or their repositories is sent. The request goes through the system proxy settings
///     (<see cref="HttpClient.DefaultProxy"/>, with the user's Windows credentials for a proxy that asks
///     for them), does not follow redirects (so no host but the one asked is contacted), and is
///     limited to <see cref="DefaultTimeout"/> and to an answer of at most
///     <see cref="MaxResponseBytes"/>.
///     </para>
///     <para>
///     The answer is trusted no further than needed: a draft or prerelease flag, or a tag whose version
///     has a prerelease suffix, gives <see cref="ReleaseLookupOutcome.NoUsableRelease"/> (a second guard
///     beside GitHub's own filter), and the release page is accepted only when it is exactly the
///     release's page of the AgentControl repository
///     (<c>https://github.com/demaconsulting/AgentControl/releases/tag/{tag}</c>, no other port, user
///     info, query, fragment or traversal), because it is later handed to the user's browser; a tag
///     shown in a failure reason has its control characters removed and is cut short. Every failure
///     (offline, DNS, TLS, a redirect, an HTTP error status such as a 403 or 429 rate limit, a
///     time-out, an answer over the size limit, malformed JSON, missing fields, a page that is not the
///     release's page) is logged and returned as <see cref="ReleaseLookupOutcome.Failed"/>; only the caller's own
///     cancellation, the client's disposal while a call waits, and a call after the disposal are thrown
///     (the refusal of <see cref="BlockingCallGuard"/> on a thread the tests have guarded is a test-only
///     guard that never happens in the application). The handler and address can be injected, so tests
///     run without a network.
///     Safe for concurrent use (the underlying <see cref="HttpClient"/> is); dispose it to release the
///     connection pool.
///     </para>
/// </remarks>
internal sealed class GitHubReleaseClient : IDisposable
{
    /// <summary>
    ///     The address of GitHub's latest-release resource of the AgentControl repository.
    /// </summary>
    public static readonly Uri DefaultEndpoint =
        new("https://api.github.com/repos/demaconsulting/AgentControl/releases/latest");

    /// <summary>
    ///     How long a look-up may take before it is given up: long enough for a slow proxy, short enough
    ///     that a hanging connection never keeps a check (or the About window's answer) waiting.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    ///     The largest answer read, in bytes (1 MiB); a release's JSON is a few kilobytes, so a larger
    ///     answer is not what was asked for and is refused rather than buffered.
    /// </summary>
    public const int MaxResponseBytes = 1024 * 1024;

    /// <summary>
    ///     The host the release page must be on.
    /// </summary>
    private const string ReleasePageHost = "github.com";

    /// <summary>
    ///     The owner of the repository whose release pages are accepted.
    /// </summary>
    private const string ReleaseOwner = "demaconsulting";

    /// <summary>
    ///     The repository whose release pages are accepted.
    /// </summary>
    private const string ReleaseRepository = "AgentControl";

    /// <summary>
    ///     The most characters of a release tag a failure reason shows.
    /// </summary>
    internal const int MaxTagLength = 64;

    /// <summary>
    ///     The product name sent in the <c>User-Agent</c> header.
    /// </summary>
    private const string ProductName = "AgentControl";

    /// <summary>
    ///     The client that sends the request; owns its handler.
    /// </summary>
    private readonly HttpClient _client;

    /// <summary>
    ///     The address asked.
    /// </summary>
    private readonly Uri _endpoint;

    /// <summary>
    ///     The <c>User-Agent</c> product sent with every request.
    /// </summary>
    private readonly ProductInfoHeaderValue _userAgent;

    /// <summary>
    ///     Receives the outcome of each look-up.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    ///     Whether <see cref="Dispose"/> was called; a call is then refused (see
    ///     <see cref="GetLatestReleaseAsync"/>).
    /// </summary>
    private volatile bool _disposed;

    /// <summary>
    ///     The time limit of a look-up.
    /// </summary>
    private readonly TimeSpan _timeout;

    /// <summary>
    ///     The look-ups that are waiting now, so <see cref="Dispose"/> can end each of them with the cause
    ///     "disposed".
    /// </summary>
    private readonly HashSet<LookUpCancellation> _activeCalls = [];

    /// <summary>
    ///     Initializes a client.
    /// </summary>
    /// <param name="userAgentVersion">The running AgentControl version to name in the
    ///     <c>User-Agent</c> header (for example <c>1.2.3</c>); text that is not a valid header token
    ///     leaves the version out. Must not be <see langword="null"/>.</param>
    /// <param name="endpoint">The address to ask, or <see langword="null"/> for
    ///     <see cref="DefaultEndpoint"/>. Must be an absolute http or https address; tests point it at
    ///     a local server.</param>
    /// <param name="handler">The handler that sends the request, or <see langword="null"/> for a
    ///     <see cref="SocketsHttpHandler"/> that uses the system proxy. Disposed with this client.</param>
    /// <param name="timeout">The time limit of a look-up, or <see langword="null"/> for
    ///     <see cref="DefaultTimeout"/>. Must be positive.</param>
    /// <param name="logger">Receives the outcome of each look-up, or <see langword="null"/> for the
    ///     application log.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="userAgentVersion"/> is
    ///     <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="endpoint"/> is not an absolute
    ///     http or https address.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="timeout"/> is zero or
    ///     negative.</exception>
    public GitHubReleaseClient(
        string userAgentVersion,
        Uri? endpoint = null,
        HttpMessageHandler? handler = null,
        TimeSpan? timeout = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(userAgentVersion);
        endpoint ??= DefaultEndpoint;
        if (!endpoint.IsAbsoluteUri || (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("The release address must be an absolute http or https address.", nameof(endpoint));
        }

        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The time limit must be positive.");
        }

        _endpoint = endpoint;
        _logger = logger ?? AppLogging.Factory.CreateLogger<GitHubReleaseClient>();
        _userAgent = CreateUserAgent(userAgentVersion);

        // The client owns the handler; the default one follows the system proxy settings and offers the
        // user's Windows credentials only to a proxy that asks for them (never to GitHub). The time limit
        // is this class's own (one per look-up, see LookUpCancellation) so a time-out can always be told
        // from a disposal; the client itself never times out.
        _timeout = timeout ?? DefaultTimeout;
        _client = new HttpClient(handler ?? CreateDefaultHandler(), disposeHandler: true)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = MaxResponseBytes
        };
    }

    /// <summary>
    ///     Asks for the latest AgentControl release.
    /// </summary>
    /// <remarks>
    ///     Sends one anonymous HTTPS request (see the class remarks) and reads its answer. Must be called
    ///     off the UI thread: resolving the system proxy and the host name can block, so a call on a
    ///     thread a test has guarded is refused (see <see cref="BlockingCallGuard"/>). Logs the outcome.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the look-up.</param>
    /// <returns>A task that completes with the release found, with no usable release (a draft or
    ///     prerelease), or with the reason the look-up failed; it never faults for a network or answer
    ///     problem.</returns>
    /// <exception cref="OperationCanceledException">Thrown through the task when
    ///     <paramref name="cancellationToken"/> is canceled, or when this client is disposed while the
    ///     call is waiting (that is a cancellation, not a failure of GitHub to answer).</exception>
    /// <exception cref="BlockingCallOnGuardedThreadException">Thrown when called on a thread a test has
    ///     guarded; nothing is sent.</exception>
    /// <exception cref="ObjectDisposedException">Thrown through the task when this client was
    ///     disposed.</exception>
    public async Task<ReleaseLookupResult> GetLatestReleaseAsync(CancellationToken cancellationToken)
    {
        BlockingCallGuard.ThrowIfGuarded("check for AgentControl updates");
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Who ends this call - the caller, the time limit, or the disposal - is recorded by the call itself,
        // at the moment it is ended, so a disposal that follows a time-out cannot turn it into a cancellation
        using var call = new LookUpCancellation(_timeout, cancellationToken);
        lock (_activeCalls)
        {
            _activeCalls.Add(call);
        }

#pragma warning disable S2589 // Dispose can run on another thread between the check above and the registration
        if (_disposed)
#pragma warning restore S2589
        {
            // Disposed between the check above and the registration: Dispose may not have seen this call
            call.End(LookUpCancellation.Disposed);
        }

        ReleaseLookupResult result;
        try
        {
            result = await LookUpAsync(call.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (call.Cause is LookUpCancellation.Caller or LookUpCancellation.Disposed
                                                 || (call.Cause == LookUpCancellation.None && cancellationToken.IsCancellationRequested))
        {
            // The caller's own cancellation, or the client's disposal that cancels the request in flight,
            // is not a failure to report
            throw;
        }
        catch (OperationCanceledException)
        {
            // The time limit (or a cancellation nobody here asked for) is GitHub not answering
            result = ReleaseLookupResult.Failure(
                $"GitHub did not answer within {_timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds");
        }
        catch (HttpRequestException ex)
        {
            // No network, a failed name look-up, a TLS failure, a refused connection or an answer
            // larger than the limit
            result = ReleaseLookupResult.Failure($"GitHub could not be reached ({SecretRedactor.SafeMessage(ex)})");
        }
        catch (JsonException)
        {
            result = ReleaseLookupResult.Failure("GitHub's answer was not readable");
        }
        catch (IOException ex)
        {
            result = ReleaseLookupResult.Failure($"GitHub's answer could not be read ({SecretRedactor.SafeMessage(ex)})");
        }
        finally
        {
            lock (_activeCalls)
            {
                _activeCalls.Remove(call);
            }
        }

        // The outcome is logged only: the background check never shows a failure
        if (_logger.IsEnabled(LogLevel.Information))
        {
            if (result.Outcome == ReleaseLookupOutcome.Found)
            {
                _logger.LogInformation("The latest AgentControl release is {Version}", result.Release!.Version);
            }
            else
            {
                _logger.LogInformation("Checking for AgentControl updates gave no release: {Reason}", result.Reason);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Set first, then every call that waits is ended with the cause "disposed" (before the client
        // is disposed, which would cancel it without a cause): a call that ended earlier, by its time
        // limit or its caller, keeps that cause
        _disposed = true;
        LookUpCancellation[] calls;
        lock (_activeCalls)
        {
            calls = [.. _activeCalls];
        }

        foreach (var call in calls)
        {
            call.End(LookUpCancellation.Disposed);
        }

        _client.Dispose();
    }

    /// <summary>
    ///     The cancellation of one look-up, which records why the look-up was ended: by its caller, by its time
    ///     limit, or by the client's disposal.
    /// </summary>
    /// <remarks>
    ///     All three ends go through <see cref="End"/>, which records the cause before it cancels, and the
    ///     first cause wins; so whoever sees the cancellation also sees which end came first, and a
    ///     later end (a disposal after a time-out) cannot change it.
    /// </remarks>
    private sealed class LookUpCancellation : IDisposable
    {
        /// <summary>The look-up was not ended by anyone this class knows.</summary>
        public const int None = 0;

        /// <summary>The caller canceled the look-up.</summary>
        public const int Caller = 1;

        /// <summary>The time limit ran out.</summary>
        public const int TimedOut = 2;

        /// <summary>The client was disposed.</summary>
        public const int Disposed = 3;

        /// <summary>The source that cancels the look-up; canceled only by <see cref="End"/>.</summary>
        private readonly CancellationTokenSource _source = new();

        /// <summary>The time limit.</summary>
        private readonly CancellationTokenSource _timeoutSource;

        /// <summary>Watches the caller's token.</summary>
        private readonly CancellationTokenRegistration _callerRegistration;

        /// <summary>Watches the time limit.</summary>
        private readonly CancellationTokenRegistration _timeoutRegistration;

        /// <summary>The first cause, or <see cref="None"/>.</summary>
        private int _cause;

        /// <summary>
        ///     Initializes the cancellation of a look-up.
        /// </summary>
        /// <param name="timeout">The time limit.</param>
        /// <param name="caller">The caller's token.</param>
        public LookUpCancellation(TimeSpan timeout, CancellationToken caller)
        {
            _timeoutSource = new CancellationTokenSource(timeout);
            _callerRegistration = caller.Register(() => End(Caller));
            _timeoutRegistration = _timeoutSource.Token.Register(() => End(TimedOut));
        }

        /// <summary>
        ///     Gets the token that is canceled when the look-up is ended.
        /// </summary>
        public CancellationToken Token => _source.Token;

        /// <summary>
        ///     Gets what ended the look-up first, or <see cref="None"/>.
        /// </summary>
        public int Cause => Volatile.Read(ref _cause);

        /// <summary>
        ///     Ends the look-up, recording the cause first when it is the first.
        /// </summary>
        /// <param name="cause">What ends the look-up.</param>
        public void End(int cause)
        {
            Interlocked.CompareExchange(ref _cause, cause, None);
            try
            {
                _source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The look-up is over already
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _callerRegistration.Dispose();
            _timeoutRegistration.Dispose();
            _timeoutSource.Dispose();
            _source.Dispose();
        }
    }

    /// <summary>
    ///     Sends the request and interprets the answer.
    /// </summary>
    /// <param name="cancellationToken">Cancels the look-up.</param>
    /// <returns>A task that completes with the interpreted answer.</returns>
    /// <exception cref="HttpRequestException">Thrown through the task when the request failed.</exception>
    /// <exception cref="OperationCanceledException">Thrown through the task on a cancellation or a
    ///     time-out.</exception>
    /// <exception cref="JsonException">Thrown through the task when the answer is not JSON.</exception>
    private async Task<ReleaseLookupResult> LookUpAsync(CancellationToken cancellationToken)
    {
        // An anonymous request: the GitHub JSON media type and API version, the User-Agent GitHub
        // requires, and nothing that identifies the user
        using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
        request.Headers.UserAgent.Add(_userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return ReleaseLookupResult.Failure(DescribeStatus(response.StatusCode));
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(body);
        return Interpret(document.RootElement);
    }

    /// <summary>
    ///     Interprets GitHub's release JSON.
    /// </summary>
    /// <param name="root">The root element of the answer.</param>
    /// <returns>The release, no usable release, or the reason the answer is not usable.</returns>
    private static ReleaseLookupResult Interpret(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return ReleaseLookupResult.Failure("GitHub's answer was not a release");
        }

        // GitHub's own filter leaves drafts and prereleases out; checked again here as a second guard
        if (IsTrue(root, "draft") || IsTrue(root, "prerelease"))
        {
            return ReleaseLookupResult.NoUsable("the latest release is a draft or a prerelease");
        }

        if (GetString(root, "tag_name") is not { } tag)
        {
            return ReleaseLookupResult.Failure("GitHub's answer named no release tag");
        }

        // Tags are plain versions (1.2.3); a leading "v" is tolerated
        var versionText = tag.Trim();
        if (versionText.StartsWith('v') || versionText.StartsWith('V'))
        {
            versionText = versionText[1..];
        }

        if (!PackageVersion.TryParse(versionText, out var version) || version is null)
        {
            return ReleaseLookupResult.Failure($"the release tag '{SanitizeTag(tag)}' is not a version");
        }

        if (version.Prerelease is not null)
        {
            return ReleaseLookupResult.NoUsable($"the latest release {version} is a prerelease");
        }

        // The page is opened in the user's browser, so only this release's page of the AgentControl
        // repository on GitHub is accepted
        if (GetString(root, "html_url") is not { } pageText || !TryGetReleasePage(pageText, tag, out var page))
        {
            return ReleaseLookupResult.Failure("the release page is not the release's page of the AgentControl repository on GitHub");
        }

        return ReleaseLookupResult.FoundRelease(new LatestRelease(version, page));
    }

    /// <summary>
    ///     Accepts a release page address only when it is exactly the page of the release with
    ///     <paramref name="tag"/> in the AgentControl repository on GitHub.
    /// </summary>
    /// <remarks>
    ///     The address must be https on <c>github.com</c> with the default port, no user info, no query
    ///     and no fragment, and its path must be <c>/demaconsulting/AgentControl/releases/tag/{tag}</c>
    ///     (owner and repository compared without regard to case, as GitHub does; the last segment,
    ///     unescaped, equal to the tag). An address that holds <c>..</c> or a backslash anywhere, even
    ///     escaped, is refused, so the path the browser resolves is the path compared here.
    /// </remarks>
    /// <param name="pageText">The <c>html_url</c> of GitHub's answer.</param>
    /// <param name="tag">The release's <c>tag_name</c>.</param>
    /// <param name="page">The page when accepted; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the address is the release's page.</returns>
    private static bool TryGetReleasePage(string pageText, string tag, [NotNullWhen(true)] out Uri? page)
    {
        page = null;

        // Escaped traversal (%2e%2e, %5c) is refused as well as the plain one; a query or fragment
        // marker is refused even when empty
        string unescaped;
        try
        {
            unescaped = Uri.UnescapeDataString(pageText);
        }
        catch (UriFormatException)
        {
            return false;
        }

        if (unescaped.Contains("..", StringComparison.Ordinal)
            || unescaped.Contains('\\')
            || pageText.Contains('?')
            || pageText.Contains('#'))
        {
            return false;
        }

        if (!Uri.TryCreate(pageText, UriKind.Absolute, out var candidate)
            || candidate.Scheme != Uri.UriSchemeHttps
            || !string.Equals(candidate.Host, ReleasePageHost, StringComparison.OrdinalIgnoreCase)
            || !candidate.IsDefaultPort
            || !string.IsNullOrEmpty(candidate.UserInfo)
            || !string.IsNullOrEmpty(candidate.Query)
            || !string.IsNullOrEmpty(candidate.Fragment))
        {
            return false;
        }

        // Exactly /{owner}/{repository}/releases/tag/{tag}
        var segments = candidate.AbsolutePath.Split('/');
        if (segments.Length != 6
            || segments[0].Length != 0
            || !string.Equals(segments[1], ReleaseOwner, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(segments[2], ReleaseRepository, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(segments[3], "releases", StringComparison.Ordinal)
            || !string.Equals(segments[4], "tag", StringComparison.Ordinal)
            || !string.Equals(Uri.UnescapeDataString(segments[5]), tag, StringComparison.Ordinal))
        {
            return false;
        }

        page = candidate;
        return true;
    }

    /// <summary>
    ///     Makes an untrusted release tag safe to show in a failure reason, the log and the About window:
    ///     control characters are removed and a long tag is cut short.
    /// </summary>
    /// <param name="tag">The tag from GitHub's answer.</param>
    /// <returns>The tag, at most <see cref="MaxTagLength"/> characters of it followed by an ellipsis when
    ///     longer, without control characters.</returns>
    internal static string SanitizeTag(string tag)
    {
        ArgumentNullException.ThrowIfNull(tag);

        var printable = new string([.. tag.Where(c => !char.IsControl(c))]);
        return printable.Length <= MaxTagLength ? printable : string.Concat(printable.AsSpan(0, MaxTagLength), "...");
    }

    /// <summary>
    ///     Describes an HTTP error or redirect status for the log and the About window.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <returns>The description.</returns>
    private static string DescribeStatus(HttpStatusCode status)
    {
        var code = ((int)status).ToString(CultureInfo.InvariantCulture);
        return status switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
                $"GitHub refused the request or limited the rate of requests (HTTP {code})",
            HttpStatusCode.NotFound => $"GitHub has no published release (HTTP {code})",
            >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest =>
                $"GitHub redirected the request elsewhere, which is not followed (HTTP {code})",
            _ => $"GitHub answered with an error (HTTP {code})"
        };
    }

    /// <summary>
    ///     Reads a string property of a JSON object.
    /// </summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The non-blank string, or <see langword="null"/> when the property is missing, not a
    ///     string or blank.</returns>
    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    /// <summary>
    ///     Tells whether a property of a JSON object is the boolean <c>true</c>.
    /// </summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property name.</param>
    /// <returns><see langword="true"/> only for a JSON <c>true</c>.</returns>
    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    /// <summary>
    ///     Builds the <c>User-Agent</c> product token.
    /// </summary>
    /// <param name="version">The version to name.</param>
    /// <returns><c>AgentControl/{version}</c>, or <c>AgentControl</c> when the version is not a valid
    ///     header token.</returns>
    private static ProductInfoHeaderValue CreateUserAgent(string version)
    {
        try
        {
            return new ProductInfoHeaderValue(ProductName, version.Trim());
        }
        catch (FormatException)
        {
            return new ProductInfoHeaderValue(ProductName, null);
        }
    }

    /// <summary>
    ///     Creates the default handler: the system proxy settings, with the user's Windows credentials
    ///     offered only to a proxy that asks for them, and redirects not followed, so no host but the
    ///     one asked is ever contacted.
    /// </summary>
    /// <returns>The handler.</returns>
    internal static SocketsHttpHandler CreateDefaultHandler() => new()
    {
        UseProxy = true,
        DefaultProxyCredentials = CredentialCache.DefaultCredentials,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All
    };
}
