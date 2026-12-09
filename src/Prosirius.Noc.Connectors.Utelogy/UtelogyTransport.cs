using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Prosirius.Noc.Connectors.Abstractions;

namespace Prosirius.Noc.Connectors.Utelogy;

/// <summary>Transport limits. Defaults are conservative because Utelogy publishes no rate limits.</summary>
public sealed class UtelogyConnectorOptions
{
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Total attempts for read calls (first try plus retries). Remote actions are never retried.</summary>
    public int MaxAttempts { get; init; } = 3;

    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Upper bound on a server-requested Retry-After wait.</summary>
    public TimeSpan MaxRetryAfter { get; init; } = TimeSpan.FromSeconds(60);

    public long MaxResponseBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>Allows http://localhost base URLs. Only for the load harness and tests; never set in production.</summary>
    public bool AllowLoopbackHttp { get; init; }
}

/// <summary>A failure talking to Utelogy. The message never contains the API key or response bodies.</summary>
public sealed class UtelogyException : ConnectorException
{
    public UtelogyException()
    {
    }

    public UtelogyException(string message)
        : base(message)
    {
    }

    public UtelogyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public UtelogyFailureKind Kind { get; init; }
}

public enum UtelogyFailureKind
{
    Network = 1,
    Timeout = 2,
    Authentication = 3,
    RateLimited = 4,
    ServerError = 5,
    NotFound = 6,
    Rejected = 7,
    MalformedPayload = 8,
    NotConfigured = 9,
}

/// <summary>
/// HTTP access to the U-Manage REST gateway. Sends <c>Authorization: Basic Base64(API key)</c> (UG p.4), applies a
/// per-call timeout, retries transient failures with exponential backoff and jitter, honours HTTP 429 Retry-After and
/// the documented <c>RateLimitExceeded</c> response code (SW Packet.ResponseCode), and unwraps the Packet envelope.
/// </summary>
internal sealed class UtelogyTransport(HttpClient http, UtelogyConnectorOptions options, TimeProvider clock, ILogger logger)
{
    private static readonly HashSet<string> TransientCodes = new(StringComparer.Ordinal) { "RateLimitExceeded", "ServerError", "NotAvailable", "TransportError", "Queued" };
    private static readonly HashSet<string> SuccessCodes = new(StringComparer.Ordinal) { "Ok", "None" };

    public async Task<JsonDocument> GetAsync(Uri baseUrl, string relativePath, string apiKey, string operation, bool allowRetry, CancellationToken cancellationToken)
    {
        var attempts = allowRetry ? Math.Max(1, options.MaxAttempts) : 1;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SendOnceAsync(baseUrl, relativePath, apiKey, operation, cancellationToken);
            }
            catch (UtelogyException ex) when (ex.IsTransient && attempt < attempts && !cancellationToken.IsCancellationRequested)
            {
                var delay = ex.Data["RetryAfter"] is TimeSpan retryAfter ? retryAfter : Backoff(attempt);
                logger.LogWarning("Utelogy {Operation} attempt {Attempt} failed ({Kind}); retrying in {DelayMs} ms", operation, attempt, ex.Kind, (int)delay.TotalMilliseconds);
                await Task.Delay(delay, clock, cancellationToken);
            }
        }
    }

    private TimeSpan Backoff(int attempt)
    {
        var baseMs = options.RetryBaseDelay.TotalMilliseconds;
        var jitter = Random.Shared.NextDouble() * baseMs;
        return TimeSpan.FromMilliseconds((baseMs * Math.Pow(2, attempt - 1)) + jitter);
    }

    private async Task<JsonDocument> SendOnceAsync(Uri baseUrl, string relativePath, string apiKey, string operation, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUrl, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(apiKey)));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.RequestTimeout);
        var started = clock.GetTimestamp();
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Fail(UtelogyFailureKind.Timeout, $"Utelogy {operation} timed out after {options.RequestTimeout.TotalSeconds:0} s.", transient: true);
        }
        catch (HttpRequestException ex)
        {
            throw Fail(UtelogyFailureKind.Network, $"Utelogy {operation} could not connect ({ex.HttpRequestError}).", transient: true);
        }

        using (response)
        {
            logger.LogDebug("Utelogy {Operation} returned HTTP {Status} in {ElapsedMs} ms", operation, (int)response.StatusCode, (int)clock.GetElapsedTime(started).TotalMilliseconds);
            var status = (int)response.StatusCode;
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    throw Fail(UtelogyFailureKind.Authentication, $"Utelogy rejected the API key (HTTP {status}) for {operation}.", transient: false);
                case HttpStatusCode.TooManyRequests:
                    var retry = Fail(UtelogyFailureKind.RateLimited, $"Utelogy rate limit reached (HTTP 429) for {operation}.", transient: true);
                    retry.Data["RetryAfter"] = RetryAfter(response);
                    throw retry;
                case HttpStatusCode.NotFound:
                    throw Fail(UtelogyFailureKind.NotFound, $"Utelogy returned HTTP 404 for {operation}.", transient: false);
            }

            if (status >= 500)
            {
                throw Fail(UtelogyFailureKind.ServerError, $"Utelogy returned HTTP {status} for {operation}.", transient: status is 500 or 502 or 503 or 504);
            }

            if (status is < 200 or >= 300)
            {
                throw Fail(UtelogyFailureKind.Rejected, $"Utelogy returned HTTP {status} for {operation}.", transient: false);
            }

            if (response.Content.Headers.ContentLength is { } length && length > options.MaxResponseBytes)
            {
                throw Fail(UtelogyFailureKind.MalformedPayload, $"Utelogy {operation} response is larger than the {options.MaxResponseBytes / (1024 * 1024)} MB limit.", transient: false);
            }

            JsonDocument document;
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                await using var limited = new LimitedReadStream(stream, options.MaxResponseBytes);
                document = await JsonDocument.ParseAsync(limited, default, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw Fail(UtelogyFailureKind.Timeout, $"Utelogy {operation} timed out while reading the response.", transient: true);
            }
            catch (JsonException)
            {
                throw Fail(UtelogyFailureKind.MalformedPayload, $"Utelogy {operation} response is not valid JSON.", transient: false);
            }
            catch (InvalidDataException)
            {
                throw Fail(UtelogyFailureKind.MalformedPayload, $"Utelogy {operation} response is larger than the {options.MaxResponseBytes / (1024 * 1024)} MB limit.", transient: false);
            }

            try
            {
                CheckEnvelope(document.RootElement, operation);
            }
            catch
            {
                document.Dispose();
                throw;
            }

            return document;
        }
    }

    /// <summary>Applies SW Packet.ResponseCode when the body is a Packet envelope.</summary>
    private static void CheckEnvelope(JsonElement root, string operation)
    {
        if (!UtelogyJson.IsPacket(root) || !root.TryGetProperty("ResponseCode", out var codeElement) || codeElement.ValueKind != JsonValueKind.String)
        {
            return;
        }

        var code = codeElement.GetString() ?? string.Empty;
        var hasErrors = root.TryGetProperty("HasErrors", out var he) && he.ValueKind == JsonValueKind.True;
        if (SuccessCodes.Contains(code) && !hasErrors)
        {
            return;
        }

        if (code == "AuthenticationError")
        {
            throw Fail(UtelogyFailureKind.Authentication, $"Utelogy reported AuthenticationError for {operation}.", transient: false);
        }

        if (code == "NotFound")
        {
            throw Fail(UtelogyFailureKind.NotFound, $"Utelogy reported NotFound for {operation}.", transient: false);
        }

        var kind = code == "RateLimitExceeded" ? UtelogyFailureKind.RateLimited : TransientCodes.Contains(code) ? UtelogyFailureKind.ServerError : UtelogyFailureKind.Rejected;
        var shown = code.Length is > 0 and <= 40 ? code : "an unrecognised code";
        throw Fail(kind, $"Utelogy reported {shown} for {operation}.", transient: TransientCodes.Contains(code));
    }

    private TimeSpan RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? requested = header?.Delta ?? (header?.Date is { } date ? date - clock.GetUtcNow() : null);
        if (requested is null || requested <= TimeSpan.Zero)
        {
            return options.RetryBaseDelay;
        }

        return requested.Value > options.MaxRetryAfter ? options.MaxRetryAfter : requested.Value;
    }

    internal static UtelogyException Fail(UtelogyFailureKind kind, string message, bool transient) =>
        new(message) { Kind = kind, IsTransient = transient };

    /// <summary>Stops reading once a response exceeds the size limit (covers chunked responses without Content-Length).</summary>
    private sealed class LimitedReadStream(Stream inner, long limit) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _read;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Count(await inner.ReadAsync(buffer, cancellationToken));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int Count(int n)
        {
            _read += n;
            if (_read > limit)
            {
                throw new InvalidDataException("Response too large.");
            }

            return n;
        }
    }
}

/// <summary>Helpers for reading SW-shaped JSON without inventing fields.</summary>
internal static class UtelogyJson
{
    /// <summary>A Packet envelope (SW) has no _id and carries ResponseCode, MessageType or Content.</summary>
    public static bool IsPacket(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object
        && !element.TryGetProperty("_id", out _)
        && (element.TryGetProperty("ResponseCode", out _) || element.TryGetProperty("MessageType", out _) || element.TryGetProperty("Content", out _));

    /// <summary>
    /// Returns the documents in a list response. Accepts a JSON array (observed, UG p.6), a single document (SW
    /// declares one object, D2), or a Packet whose Content is an array or a single document (D3). Anything else is
    /// reported as unrecognised by returning null.
    /// </summary>
    public static IReadOnlyList<JsonElement>? Documents(JsonElement root)
    {
        if (IsPacket(root))
        {
            if (!root.TryGetProperty("Content", out var content) || content.ValueKind == JsonValueKind.Null)
            {
                return [];
            }

            root = content;
        }

        return root.ValueKind switch
        {
            JsonValueKind.Array => root.EnumerateArray().ToList(),
            JsonValueKind.Object when root.TryGetProperty("_id", out _) => [root],
            _ => null,
        };
    }

    public static string? String(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
    }

    public static JsonElement? Object(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    public static bool? Bool(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
            : null;

    /// <summary>Times are UTC (UG p.6). Values without a zone are treated as UTC.</summary>
    public static DateTime? Date(JsonElement element, string name)
    {
        var text = String(element, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value)
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : null;
    }

    /// <summary>Formats a UTC time for occurredFrom/occurredTo in the documented ISO form (UG p.6).</summary>
    public static string Iso(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
