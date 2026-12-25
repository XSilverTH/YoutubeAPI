using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure.Cipher;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed partial class InnerTubeSession : IDisposable
{
    internal YouTubeClient? Owner { get; set; }

    private const string DefaultApiKey = "AIzaSyAO_FJ2SlqU8Q4STEHLGCilw_Y9_11qcW8";
    private const string DefaultClientVersion = "2.20260828.01.00";

    internal const string DefaultUserAgent =
        "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/150.0.0.0 Safari/537.36";

    private const string BaseYouTubeUrl = "https://www.youtube.com";
    private static readonly Uri BaseYouTubeUri = new(BaseYouTubeUrl);
    private const string InnerTubeApiBase = "https://www.youtube.com/youtubei/v1/";

    private const int MaxPooledBufferWriters = 16;
    private const int MaxRetainedBufferCapacity = 64 * 1024;
    private static readonly TimeSpan BootstrapCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan DefaultPersistentBootstrapCacheTtl = TimeSpan.FromHours(12);
    private static readonly TimeSpan PersistentPlayerSourceCacheTtl = TimeSpan.FromDays(7);
    private static readonly Lock DiskBootstrapLock = new();
    private static readonly Lock DiskPlayerSourceLock = new();
    private static readonly TimeSpan ProfileCacheTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan VideoEndpointCacheTtl = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ChannelIdCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ChannelMetadataCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PostDetailParamsCacheTtl = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan PlayerSourceCacheTtl = TimeSpan.FromMinutes(30);

    private static readonly JsonWriterOptions RelaxedJsonWriterOptions =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly ConcurrentBag<ArrayBufferWriter<byte>> BufferWriterPool = [];

    private static readonly SocketsHttpHandler SharedSocketsHttpHandler = new()
    {
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        AllowAutoRedirect = true,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90),
        MaxConnectionsPerServer = 16,
        EnableMultipleHttp2Connections = true,
        KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
        KeepAlivePingDelay = TimeSpan.FromSeconds(30),
        KeepAlivePingTimeout = TimeSpan.FromSeconds(5)
    };

    private static readonly HttpClient HypeMutationHttpClient = new(new SocketsHttpHandler
    {
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90),
        MaxConnectionsPerServer = 16,
        EnableMultipleHttp2Connections = true
    }, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };

    private static readonly SingleflightTtlCache<BootstrapCacheKey, BootstrapInfo> SharedBootstrapCache =
        CreateBootstrapCache();

    private static readonly SingleflightTtlCache<string, PlayerSourceData?> SharedPlayerSourceCache =
        CreatePlayerSourceCache();

    private static readonly SingleflightTtlCache<string, string> SharedNTokenCache =
        CreateNTokenCache();

    private static readonly ConditionalWeakTable<HttpClient, SingleflightTtlCache<BootstrapCacheKey, BootstrapInfo>>
        TestBootstrapCaches = new();

    private static readonly ConditionalWeakTable<HttpClient, SingleflightTtlCache<string, PlayerSourceData?>>
        TestPlayerSourceCaches = new();

    private static readonly ConditionalWeakTable<HttpClient, SingleflightTtlCache<string, string>>
        TestNTokenCaches = new();

    private readonly SingleflightTtlCache<BootstrapCacheKey, BootstrapInfo> _bootstrapCache;
    private readonly BootstrapCacheKey _bootstrapKey;
    private readonly SingleflightTtlCache<string, byte[]> _videoEndpointCache =
        new(64, VideoEndpointCacheTtl, StringComparer.Ordinal);
    private readonly SingleflightTtlCache<string, ChannelId> _channelIdCache =
        new(256, ChannelIdCacheTtl, StringComparer.OrdinalIgnoreCase);
    private readonly SingleflightTtlCache<string, Channel> _channelMetadataCache =
        new(32, ChannelMetadataCacheTtl, StringComparer.Ordinal);
    private readonly SingleflightTtlCache<string, string> _postDetailParamsCache =
        new(256, PostDetailParamsCacheTtl, StringComparer.Ordinal);
    private readonly SingleflightTtlCache<string, PlayerSourceData?> _playerSourceCache;
    private readonly SingleflightTtlCache<string, string> _nTokenCache;

    private readonly Lock _profileSync = new();
    private Profile? _cachedProfile;
    private DateTimeOffset _profileExpiresAt;
    private Task<Profile>? _profileTask;

    private readonly Lock _cookieSync = new();
    private readonly bool _hasPathRestrictedCookies;
    private string? _cachedCookieHeader;
    private DateTimeOffset _cachedCookieExpiry = DateTimeOffset.MinValue;

    private readonly string _acceptLanguageHeader;
    private readonly string? _authUserHeader;
    private readonly string? _cachedSapisid;
    private AuthHeaderSnapshot? _lastAuthHeader;

    private readonly bool _ownsHttpClient;
    private bool _disposed;

    public InnerTubeSession(YouTubeClientOptions? options = null, HttpClient? httpClient = null)
    {
        Options = options ?? new YouTubeClientOptions();
        _acceptLanguageHeader = $"{Options.Language}-{Options.Region},{Options.Language};q=0.9";
        var authUser = Options.InnerTube?.AuthUser ?? 0;
        _authUserHeader = authUser != 0 ? authUser.ToString(CultureInfo.InvariantCulture) : null;
        _cachedSapisid = Options.Authentication?.GetSapisidOrSecure();
        _hasPathRestrictedCookies = HasPathRestrictedCookies(Options.Authentication);
        var innerTubeOptions = Options.InnerTube;
        _bootstrapKey = new BootstrapCacheKey(
            Options.Language,
            Options.Region,
            innerTubeOptions?.VisitorData ?? string.Empty,
            innerTubeOptions?.AuthUser ?? 0,
            innerTubeOptions?.PageId ?? string.Empty,
            Options.Authentication?.AuthIdentityHash ?? "anon");

        if (httpClient != null)
        {
            HttpClient = httpClient;
            _ownsHttpClient = false;
            _bootstrapCache = TestBootstrapCaches.GetValue(httpClient, static _ => CreateBootstrapCache());
            _playerSourceCache = TestPlayerSourceCaches.GetValue(httpClient, static _ => CreatePlayerSourceCache());
            _nTokenCache = TestNTokenCaches.GetValue(httpClient, static _ => CreateNTokenCache());
        }
        else
        {
            HttpClient = new HttpClient(SharedSocketsHttpHandler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromSeconds(30),
                DefaultRequestVersion = HttpVersion.Version20,
                DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
            };
            _ownsHttpClient = true;
            _bootstrapCache = SharedBootstrapCache;
            _playerSourceCache = SharedPlayerSourceCache;
            _nTokenCache = SharedNTokenCache;
        }
    }

    public YouTubeClientOptions Options { get; }

    public HttpClient HttpClient { get; }

    internal HttpRequestMessage CreateRequest(HttpMethod method, string requestUri) =>
        new(method, requestUri)
        {
            Version = HttpClient.DefaultRequestVersion,
            VersionPolicy = HttpClient.DefaultVersionPolicy
        };

    internal HttpRequestMessage CreateRequest(HttpMethod method, Uri requestUri) =>
        new(method, requestUri)
        {
            Version = HttpClient.DefaultRequestVersion,
            VersionPolicy = HttpClient.DefaultVersionPolicy
        };

    public async Task WarmupAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            _ = await GetBootstrapInfoAsync(cancellationToken).ConfigureAwait(false);
            var playerSource = await GetPlayerSourceDataAsync(null, cancellationToken).ConfigureAwait(false);
            if (playerSource is not null && JsCipherEvaluator.IsAvailable && playerSource.CanJsDecipher)
                JsCipherEvaluator.Warmup(playerSource.JsContent);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Best-effort warmup; callers should remain resilient when offline or temporarily rate-limited.
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_ownsHttpClient) HttpClient.Dispose();
    }

    private static SingleflightTtlCache<BootstrapCacheKey, BootstrapInfo> CreateBootstrapCache() =>
        new(32, BootstrapCacheTtl);

    private static SingleflightTtlCache<string, PlayerSourceData?> CreatePlayerSourceCache() =>
        new(4, PlayerSourceCacheTtl, StringComparer.Ordinal);

    private static SingleflightTtlCache<string, string> CreateNTokenCache() =>
        new(256, PlayerSourceCacheTtl, StringComparer.Ordinal);

    [GeneratedRegex("\"INNERTUBE_API_KEY\"\\s*:\\s*\"([^\"]+)\"|\"innertubeApiKey\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex("\"INNERTUBE_CONTEXT_CLIENT_VERSION\"\\s*:\\s*\"([^\"]+)\"|\"clientVersion\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex ClientVersionRegex();

    [GeneratedRegex("\"VISITOR_DATA\"\\s*:\\s*\"([^\"]+)\"|\"visitorData\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex VisitorDataRegex();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeClientVersionRegex();

    [GeneratedRegex("\"jsUrl\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex JsUrlRegex();

    [GeneratedRegex(@"(/s/player/[^""'\s<>]+/base\.js)")]
    private static partial Regex BaseJsPathRegex();

    [GeneratedRegex(@"/s/player/([A-Za-z0-9_-]+)/")]
    private static partial Regex PlayerVersionIdRegex();

    private Task<BootstrapInfo> GetBootstrapInfoAsync(CancellationToken cancellationToken = default)
    {
        return _bootstrapCache.GetOrAddAsync(
            _bootstrapKey,
            Options.TimeProvider,
            () => ResolveBootstrapInfoAsync(CancellationToken.None),
            cancellationToken);
    }

    public void InvalidateBootstrap()
    {
        _bootstrapCache.Invalidate(_bootstrapKey);
        RemovePersistedBootstrapInfo();
    }

    private async Task<(BootstrapInfo Value, bool ShouldCache)> ResolveBootstrapInfoAsync(
        CancellationToken cancellationToken)
    {
        if (TryLoadPersistedBootstrapInfo() is { } persisted)
            return (persisted, true);

        var fetched = await FetchBootstrapInfoAsync(cancellationToken).ConfigureAwait(false);
        if (fetched.ShouldCache)
            PersistBootstrapInfo(fetched.Value);

        return fetched;
    }

    private BootstrapInfo? TryLoadPersistedBootstrapInfo()
    {
        var cachePath = Options.BootstrapCacheFilePath;
        if (string.IsNullOrWhiteSpace(cachePath))
            return null;

        var ttl = Options.BootstrapCacheTtl ?? DefaultPersistentBootstrapCacheTtl;
        if (ttl <= TimeSpan.Zero)
            return null;

        var now = Options.TimeProvider.GetUtcNow();
        var serializedKey = SerializeBootstrapKey(_bootstrapKey);

        lock (DiskBootstrapLock)
        {
            var entries = ReadBootstrapEntries(cachePath);
            if (entries is null || !entries.TryGetValue(serializedKey, out var entry))
                return null;

            if (now - entry.CachedAtUtc >= ttl ||
                string.IsNullOrWhiteSpace(entry.ApiKey) ||
                string.IsNullOrWhiteSpace(entry.ClientVersion))
                return null;

            return new BootstrapInfo(entry.ApiKey, entry.ClientVersion, entry.VisitorData, entry.PlayerJsUrl);
        }
    }

    private void PersistBootstrapInfo(BootstrapInfo info)
    {
        var cachePath = Options.BootstrapCacheFilePath;
        if (string.IsNullOrWhiteSpace(cachePath))
            return;

        var ttl = Options.BootstrapCacheTtl ?? DefaultPersistentBootstrapCacheTtl;
        if (ttl <= TimeSpan.Zero)
            return;

        var now = Options.TimeProvider.GetUtcNow();
        var serializedKey = SerializeBootstrapKey(_bootstrapKey);

        lock (DiskBootstrapLock)
        {
            var entries = ReadBootstrapEntries(cachePath)
                          ?? new Dictionary<string, PersistedBootstrapEntry>(StringComparer.Ordinal);

            foreach (var existingKey in entries.Keys.ToArray())
            {
                if (now - entries[existingKey].CachedAtUtc >= ttl)
                    entries.Remove(existingKey);
            }

            entries[serializedKey] = new PersistedBootstrapEntry(
                info.ApiKey,
                info.ClientVersion,
                info.VisitorData,
                now,
                info.PlayerJsUrl);

            WriteBootstrapEntriesAtomically(cachePath, entries);
        }
    }

    private void RemovePersistedBootstrapInfo()
    {
        var cachePath = Options.BootstrapCacheFilePath;
        if (string.IsNullOrWhiteSpace(cachePath))
            return;

        var serializedKey = SerializeBootstrapKey(_bootstrapKey);
        lock (DiskBootstrapLock)
        {
            var entries = ReadBootstrapEntries(cachePath);
            if (entries is null || !entries.Remove(serializedKey))
                return;

            WriteBootstrapEntriesAtomically(cachePath, entries);
        }
    }

    private static Dictionary<string, PersistedBootstrapEntry>? ReadBootstrapEntries(string cachePath)
    {
        try
        {
            if (!File.Exists(cachePath))
                return null;

            using var stream = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return JsonSerializer.Deserialize(
                stream,
                BootstrapCacheJsonContext.Default.DictionaryStringPersistedBootstrapEntry);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteBootstrapEntriesAtomically(
        string cachePath,
        Dictionary<string, PersistedBootstrapEntry> entries)
    {
        try
        {
            var directory = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = Path.Combine(
                directory ?? Directory.GetCurrentDirectory(),
                $".{Path.GetFileName(cachePath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var writeStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(
                        writeStream,
                        entries,
                        BootstrapCacheJsonContext.Default.DictionaryStringPersistedBootstrapEntry);
                    writeStream.Flush(true);
                }

                File.Move(tempPath, cachePath, true);
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
        }
        catch
        {
            // Best-effort persistent cache; never fail YouTube requests on disk cache I/O errors.
        }
    }

    private static string SerializeBootstrapKey(BootstrapCacheKey key) =>
        $"{key.Language}|{key.Region}|{key.VisitorData}|{key.AuthUser}|{key.PageId}|{key.AuthIdentityHash}";

    private async Task<(BootstrapInfo Value, bool ShouldCache)> FetchBootstrapInfoAsync(
        CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, $"{BaseYouTubeUrl}/?hl={Options.Language}");
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Cookie", BuildCookieHeader(request.RequestUri!));

        using var response = await HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return (new BootstrapInfo(DefaultApiKey, DefaultClientVersion, Options.InnerTube?.VisitorData), false);

        var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var apiKeyMatch = ApiKeyRegex().Match(html);
        var apiKey = apiKeyMatch.Success
            ? apiKeyMatch.Groups[1].Success ? apiKeyMatch.Groups[1].Value : apiKeyMatch.Groups[2].Value
            : DefaultApiKey;

        var versionMatch = ClientVersionRegex().Match(html);
        var clientVersion = versionMatch.Success
            ? versionMatch.Groups[1].Success ? versionMatch.Groups[1].Value : versionMatch.Groups[2].Value
            : DefaultClientVersion;

        var visitorMatch = VisitorDataRegex().Match(html);
        var visitorData = Options.InnerTube?.VisitorData;
        if (string.IsNullOrEmpty(visitorData) && visitorMatch.Success)
            visitorData = visitorMatch.Groups[1].Success
                ? visitorMatch.Groups[1].Value
                : visitorMatch.Groups[2].Value;

        var jsUrlMatch = JsUrlRegex().Match(html);
        var playerJsUrl = jsUrlMatch.Success
            ? jsUrlMatch.Groups[1].Value.Replace("\\/", "/", StringComparison.Ordinal)
            : null;

        return (new BootstrapInfo(apiKey, clientVersion, visitorData, playerJsUrl), true);
    }

    public void EnsureAuthenticated()
    {
        if (Options.Authentication == null)
            throw new AuthenticationRequiredException("This operation requires cookie authentication.");

        Options.Authentication.GetRequiredSapisid();
    }

    public void ValidateContinuationProfile(string? profileId)
    {
        if (string.IsNullOrEmpty(profileId))
            return;

        EnsureAuthenticated();
    }

    public async Task<Profile> GetProfileAsync(CancellationToken cancellationToken)
    {
        EnsureAuthenticated();

        Task<Profile> profileTask;
        var now = Options.TimeProvider.GetUtcNow();
        lock (_profileSync)
        {
            if (_cachedProfile != null && now < _profileExpiresAt)
                return _cachedProfile;

            if (_profileTask == null || _profileTask.IsFaulted || _profileTask.IsCanceled)
                _profileTask = AccountHandler.LoadProfileAsync(this);
            profileTask = _profileTask;
        }

        try
        {
            var profile = await profileTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            var expiresAt = Options.TimeProvider.GetUtcNow() + ProfileCacheTtl;
            lock (_profileSync)
            {
                if (ReferenceEquals(_profileTask, profileTask))
                {
                    _cachedProfile = profile;
                    _profileExpiresAt = expiresAt;
                }
            }

            return profile;
        }
        catch
        {
            lock (_profileSync)
            {
                if (ReferenceEquals(_profileTask, profileTask) &&
                    (profileTask.IsFaulted || profileTask.IsCanceled))
                    _profileTask = null;
            }

            throw;
        }
    }

    public async Task<string?> GetActiveProfileIdAsync(CancellationToken cancellationToken)
    {
        var profile = await GetProfileAsync(cancellationToken).ConfigureAwait(false);
        return GetProfileId(profile);
    }

    internal static string? GetProfileId(Profile profile) =>
        profile.ChannelId?.Value ?? profile.Handle ?? profile.DisplayName;

    public void InvalidateProfile()
    {
        lock (_profileSync)
        {
            _cachedProfile = null;
            _profileExpiresAt = DateTimeOffset.MinValue;
            _profileTask = null;
        }
    }

    public async Task<T> RunBrowseWithProfileIdAsync<T>(
        Action<Utf8JsonWriter> writePayload,
        Func<JsonElement, string?, T> parseResponse,
        CancellationToken cancellationToken)
    {
        EnsureAuthenticated();
        var profileTask = GetActiveProfileIdAsync(cancellationToken);
        try
        {
            using var doc = await PostInnerTubeAsync("browse", writePayload, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var profileId = await profileTask.ConfigureAwait(false);
            return parseResponse(doc.RootElement, profileId);
        }
        catch
        {
            if (!profileTask.IsCompleted)
                _ = profileTask.ContinueWith(
                    static t => _ = t.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            throw;
        }
    }

    public Task<JsonDocument> GetCachedVideoPlayerDocumentAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        return PostInnerTubeCachedDocumentAsync(
            $"player:{videoId.Value}",
            "player",
            writer =>
            {
                writer.WriteString("videoId", videoId.Value);
                writer.WriteBoolean("contentCheckOk", true);
                writer.WriteBoolean("racyCheckOk", true);
            },
            cancellationToken);
    }

    internal void InvalidateVideoPlayerCache(VideoId videoId) =>
        _videoEndpointCache.Invalidate($"player:{videoId.Value}");

    internal async Task<JsonDocument?> GetWatchPlayerDocumentAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{BaseYouTubeUrl}/watch?v={videoId.Value}&hl={Uri.EscapeDataString(Options.Language)}");
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Accept-Language", _acceptLanguageHeader);
        request.Headers.TryAddWithoutValidation("Cookie", BuildCookieHeader(request.RequestUri!));

        try
        {
            using var response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseWatchPlayerDocument(html);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"\bytInitialPlayerResponse\s*=\s*(\{)", RegexOptions.CultureInvariant)]
    private static partial Regex InitialPlayerResponseRegex();

    private static JsonDocument? ParseWatchPlayerDocument(string html) =>
        ParseEmbeddedObject(html, InitialPlayerResponseRegex(), "watch page player response");

    private static JsonDocument? ParseEmbeddedObject(string html, Regex pattern, string source)
    {
        var match = pattern.Match(html);
        if (!match.Success) return null;

        var start = match.Groups[1].Index;
        var quoted = false;
        var depth = 0;
        for (var i = start; i < html.Length; i++)
        {
            var ch = html[i];
            if (ch == '"') quoted = !quoted;
            else if (quoted && ch == '\\') i++;
            else if (!quoted && ch == '{') depth++;
            else if (!quoted && ch == '}' && --depth == 0)
            {
                try { return JsonDocument.Parse(html.AsMemory(start, i - start + 1)); }
                catch (JsonException ex) { throw new YouTubeProtocolException($"The {source} was malformed.", ex); }
            }
        }
        throw new YouTubeProtocolException($"The {source} was incomplete.");
    }

    public Task<JsonDocument> GetFreshVideoNextDocumentAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        return PostInnerTubeAsync(
            "next",
            writer => writer.WriteString("videoId", videoId.Value),
            cancellationToken: cancellationToken);
    }

    public Task<JsonDocument> GetCachedVideoNextDocumentAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        return PostInnerTubeCachedDocumentAsync(
            $"next:{videoId.Value}",
            "next",
            writer => writer.WriteString("videoId", videoId.Value),
            cancellationToken);
    }

    public void InvalidateVideoNextCache(VideoId videoId)
    {
        _videoEndpointCache.Invalidate($"next:{videoId.Value}");
    }

    private async Task<JsonDocument> PostInnerTubeCachedDocumentAsync(
        string cacheKey,
        string endpoint,
        Action<Utf8JsonWriter> writePayload,
        CancellationToken cancellationToken)
    {
        var bytes = await _videoEndpointCache.GetOrAddAsync(
            cacheKey,
            Options.TimeProvider,
            async () =>
            {
                var payloadBytes = await PostInnerTubeRawBytesAsync(endpoint, writePayload, CancellationToken.None)
                    .ConfigureAwait(false);
                return (payloadBytes, true);
            },
            cancellationToken).ConfigureAwait(false);

        return JsonDocument.Parse(bytes);
    }

    public Task<JsonDocument> PostInnerTubeAsync(
        string endpoint,
        Action<Utf8JsonWriter> writePayload,
        Action<string>? captureResponseDiagnostics = null,
        CancellationToken cancellationToken = default)
    {
        return PostInnerTubeAsync(endpoint, writePayload, null, captureResponseDiagnostics, cancellationToken);
    }

    public Task<JsonDocument> PostInnerTubeAsync(
        string endpoint,
        Action<Utf8JsonWriter> writePayload,
        InnerTubeClientContext? clientContext,
        Action<string>? captureResponseDiagnostics = null,
        CancellationToken cancellationToken = default)
    {
        return SendInnerTubePostAsync(
            endpoint,
            writePayload,
            clientContext,
            captureResponseDiagnostics,
            async (response, ct) =>
            {
                JsonDocument document;
                try
                {
                    await using var responseStream = await response.Content.ReadAsStreamAsync(ct)
                        .ConfigureAwait(false);
                    document = await JsonDocument.ParseAsync(responseStream, cancellationToken: ct)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new YouTubeProtocolException(
                        $"Failed to parse JSON response from YouTube endpoint '{endpoint}': {Sanitize(ex.Message)}",
                        ex);
                }

                try
                {
                    CheckResponseAlerts(document.RootElement, endpoint);
                    return document;
                }
                catch
                {
                    document.Dispose();
                    throw;
                }
            },
            cancellationToken);
    }

    public Task<JsonDocument> PostPlayerAsync(
        VideoId videoId,
        InnerTubeClientContext clientContext,
        string? signatureTimestamp,
        string? playerParams,
        CancellationToken cancellationToken)
    {
        return PostInnerTubeAsync(
            "player",
            writer =>
            {
                writer.WriteString("videoId", videoId.Value);
                if (playerParams is not null)
                    writer.WriteString("params", playerParams);
                writer.WriteBoolean("contentCheckOk", true);
                writer.WriteBoolean("racyCheckOk", true);
                if (int.TryParse(signatureTimestamp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sts))
                {
                    writer.WriteStartObject("playbackContext");
                    writer.WriteStartObject("contentPlaybackContext");
                    writer.WriteString("html5Preference", "HTML5_PREF_WANTS");
                    writer.WriteNumber("signatureTimestamp", sts);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
            },
            clientContext,
            null,
            cancellationToken);
    }

    public Task<PlayerSourceData?> GetPlayerSourceDataAsync(VideoId? hintVideoId, CancellationToken cancellationToken)
    {
        return _playerSourceCache.GetOrAddAsync(
            "current",
            Options.TimeProvider,
            async () =>
            {
                var data = await FetchPlayerSourceDataCoreAsync(hintVideoId, CancellationToken.None)
                    .ConfigureAwait(false);
                return (data, data != null);
            },
            cancellationToken);
    }

    public bool TryGetCachedNToken(string playerUrl, string rawN, [MaybeNullWhen(false)] out string solvedN)
    {
        return _nTokenCache.TryGet($"{playerUrl}|{rawN}", Options.TimeProvider, out solvedN);
    }

    public void CacheNToken(string playerUrl, string rawN, string solvedN)
    {
        _nTokenCache.Set($"{playerUrl}|{rawN}", solvedN, Options.TimeProvider);
    }

    private async Task<PlayerSourceData?> FetchPlayerSourceDataCoreAsync(
        VideoId? hintVideoId,
        CancellationToken cancellationToken)
    {
        try
        {
            var bootstrap = await GetBootstrapInfoAsync(cancellationToken).ConfigureAwait(false);
            var jsUrl = bootstrap.PlayerJsUrl;

            if (string.IsNullOrWhiteSpace(jsUrl) && hintVideoId.HasValue)
                jsUrl = await TryExtractJsUrlFromPageAsync(
                    $"{BaseYouTubeUrl}/watch?v={hintVideoId.Value}&bpctr=9999999999&hl={Uri.EscapeDataString(Options.Language)}",
                    cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(jsUrl))
                jsUrl = await TryExtractJsUrlFromPageAsync($"{BaseYouTubeUrl}/iframe_api", cancellationToken)
                    .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(jsUrl))
                return null;

            var candidates = BuildPlayerJsCandidates(jsUrl);
            PlayerSourceData? fallbackData = null;

            foreach (var candidateUrl in candidates)
            {
                var data = await TryDownloadPlayerSourceAsync(candidateUrl, cancellationToken).ConfigureAwait(false);
                if (data == null)
                    continue;

                if (HasSupportedCipherSolver(data))
                    return data;

                fallbackData ??= data;
            }

            return fallbackData;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static List<string> BuildPlayerJsCandidates(string jsUrl)
    {
        var candidates = new List<string>(4);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string url)
        {
            if (seen.Add(url))
                candidates.Add(url);
        }

        var isUnsupportedVariant = jsUrl.Contains("_tcl", StringComparison.OrdinalIgnoreCase);
        if (!isUnsupportedVariant)
            Add(jsUrl);

        var versionMatch = PlayerVersionIdRegex().Match(jsUrl);
        if (versionMatch.Success)
        {
            var versionId = versionMatch.Groups[1].Value;
            Add($"/s/player/{versionId}/tv-player-ias.vflset/tv-player-ias.js");
            Add($"/s/player/{versionId}/player_ias.vflset/en_US/base.js");
            Add($"/s/player/{versionId}/player_es6.vflset/en_US/base.js");
        }

        if (isUnsupportedVariant)
            Add(jsUrl);

        return candidates;
    }

    private async Task<PlayerSourceData?> TryDownloadPlayerSourceAsync(
        string jsUrl,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(BaseYouTubeUri, jsUrl, out var fullUri) ||
            !fullUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return null;

        var fullUrl = fullUri.ToString();
        if (TryLoadPersistedPlayerSource(fullUrl) is { } persistedJs)
        {
            var persistedParsed = PlayerSource.Parse(persistedJs);
            return new PlayerSourceData(fullUrl, persistedJs, persistedParsed.CipherManifest,
                JsCipherEvaluator.CanDecipher(persistedJs));
        }

        using var request = CreateRequest(HttpMethod.Get, fullUri);
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);

        using var response = await HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;

        var jsContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(jsContent))
            return null;

        var parsed = PlayerSource.Parse(jsContent);
        var canJsDecipher = JsCipherEvaluator.CanDecipher(jsContent);
        var data = new PlayerSourceData(fullUrl, jsContent, parsed.CipherManifest, canJsDecipher);
        if (HasSupportedCipherSolver(data))
            PersistPlayerSource(fullUrl, jsContent);
        return data;
    }

    private string? GetPlayerSourceCacheFilePath()
    {
        var bootstrapPath = Options.BootstrapCacheFilePath;
        return string.IsNullOrWhiteSpace(bootstrapPath) ? null : $"{bootstrapPath}.player.json";
    }

    private string? TryLoadPersistedPlayerSource(string playerUrl)
    {
        var cachePath = GetPlayerSourceCacheFilePath();
        if (string.IsNullOrWhiteSpace(cachePath))
            return null;

        var now = Options.TimeProvider.GetUtcNow();
        lock (DiskPlayerSourceLock)
        {
            try
            {
                if (!File.Exists(cachePath))
                    return null;

                using var stream = new FileStream(cachePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var entry = JsonSerializer.Deserialize(
                    stream,
                    BootstrapCacheJsonContext.Default.PersistedPlayerSourceEntry);
                if (entry is null ||
                    !string.Equals(entry.PlayerUrl, playerUrl, StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(entry.JsContent) ||
                    now - entry.CachedAtUtc >= PersistentPlayerSourceCacheTtl)
                    return null;

                return entry.JsContent;
            }
            catch
            {
                return null;
            }
        }
    }

    private void PersistPlayerSource(string playerUrl, string jsContent)
    {
        var cachePath = GetPlayerSourceCacheFilePath();
        if (string.IsNullOrWhiteSpace(cachePath))
            return;

        var entry = new PersistedPlayerSourceEntry(playerUrl, jsContent, Options.TimeProvider.GetUtcNow());
        lock (DiskPlayerSourceLock)
        {
            try
            {
                var directory = Path.GetDirectoryName(cachePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                var tempPath = Path.Combine(
                    directory ?? Directory.GetCurrentDirectory(),
                    $".{Path.GetFileName(cachePath)}.{Guid.NewGuid():N}.tmp");
                try
                {
                    using (var writeStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        JsonSerializer.Serialize(
                            writeStream,
                            entry,
                            BootstrapCacheJsonContext.Default.PersistedPlayerSourceEntry);
                        writeStream.Flush(true);
                    }

                    File.Move(tempPath, cachePath, true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort persistent cache; never fail YouTube requests on disk cache I/O errors.
            }
        }
    }

    private static bool HasSupportedCipherSolver(PlayerSourceData data)
    {
        return (JsCipherEvaluator.IsAvailable && data.CanJsDecipher) ||
               data.CipherManifest is { Operations.Count: > 0 };
    }

    private async Task<string?> TryExtractJsUrlFromPageAsync(string url, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Cookie", BuildCookieHeader(request.RequestUri!));

        using var response = await HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;

        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var jsMatch = JsUrlRegex().Match(content);
        if (jsMatch.Success)
            return jsMatch.Groups[1].Value.Replace("\\/", "/", StringComparison.Ordinal);

        var baseMatch = BaseJsPathRegex().Match(content);
        if (baseMatch.Success)
            return baseMatch.Groups[1].Value.Replace("\\/", "/", StringComparison.Ordinal);

        var versionMatch = PlayerVersionIdRegex().Match(content);
        if (versionMatch.Success)
            return $"/s/player/{versionMatch.Groups[1].Value}/player_ias.vflset/en_US/base.js";

        return null;
    }

    private Task<byte[]> PostInnerTubeRawBytesAsync(
        string endpoint,
        Action<Utf8JsonWriter> writePayload,
        CancellationToken cancellationToken)
    {
        return SendInnerTubePostAsync(
            endpoint,
            writePayload,
            null,
            null,
            async (response, ct) =>
            {
                var responseBuffer = RentBufferWriter();
                try
                {
                    try
                    {
                        await using var responseStream = await response.Content.ReadAsStreamAsync(ct)
                            .ConfigureAwait(false);
                        await ReadStreamIntoBufferAsync(responseStream, responseBuffer, ct).ConfigureAwait(false);
                        using var validationDoc = JsonDocument.Parse(responseBuffer.WrittenMemory);
                        CheckResponseAlerts(validationDoc.RootElement, endpoint);
                    }
                    catch (YouTubeException)
                    {
                        throw;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        throw new YouTubeProtocolException(
                            $"Failed to parse JSON response from YouTube endpoint '{endpoint}': {Sanitize(ex.Message)}",
                            ex);
                    }

                    return responseBuffer.WrittenSpan.ToArray();
                }
                finally
                {
                    ReturnBufferWriter(responseBuffer);
                }
            },
            cancellationToken);
    }

    private async Task<TResult> SendInnerTubePostAsync<TResult>(
        string endpoint,
        Action<Utf8JsonWriter> writePayload,
        InnerTubeClientContext? clientContext,
        Action<string>? captureResponseDiagnostics,
        Func<HttpResponseMessage, CancellationToken, Task<TResult>> handleResponse,
        CancellationToken cancellationToken,
        string? clickTrackingParams = null,
        bool gzip = false,
        bool forbidRedirects = false,
        Action? onDispatch = null)
    {
        var bootstrap = await GetBootstrapInfoAsync(cancellationToken).ConfigureAwait(false);
        var url = $"{InnerTubeApiBase}{endpoint}?key={bootstrap.ApiKey}&prettyPrint=false";

        var bufferWriter = RentBufferWriter();
        HttpRequestMessage? request = null;
        try
        {
            using (var writer = new Utf8JsonWriter(bufferWriter, RelaxedJsonWriterOptions))
            {
                writer.WriteStartObject();
                writer.WritePropertyName("context");
                WriteContextObject(writer, bootstrap, clientContext, clickTrackingParams);
                writePayload(writer);
                writer.WriteEndObject();
                writer.Flush();
            }

            HttpContent content;
            if (gzip)
            {
                using var compressed = new MemoryStream();
                using (var gzipStream = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                    gzipStream.Write(bufferWriter.WrittenSpan);
                content = new ReadOnlyMemoryContent(compressed.GetBuffer().AsMemory(0, (int)compressed.Length));
                content.Headers.ContentEncoding.Add("gzip");
            }
            else
            {
                content = new ReadOnlyMemoryContent(bufferWriter.WrittenMemory);
            }
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            request = CreateRequest(HttpMethod.Post, url);
            request.Content = content;

            ApplyHeaders(request, bootstrap, clientContext);
            var requestDiagnostics = captureResponseDiagnostics == null
                ? null
                : CaptureOutgoingDiagnostics(request, bootstrap);

            HttpResponseMessage response;
            try
            {
                var transport = forbidRedirects && _ownsHttpClient ? HypeMutationHttpClient : HttpClient;
                if (onDispatch is not null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    onDispatch();
                }
                response = await transport
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new YouTubeRequestException(
                    $"Failed to communicate with YouTube endpoint '{endpoint}': {Sanitize(ex.Message)}", endpoint, null,
                    ex);
            }

            using (response)
            {
                if (captureResponseDiagnostics != null && requestDiagnostics != null)
                    captureResponseDiagnostics(CompleteResponseDiagnostics(requestDiagnostics, response));

                switch (response.StatusCode)
                {
                    case HttpStatusCode.TooManyRequests:
                    {
                        var retryAfter = response.Headers.RetryAfter?.Delta;
                        throw new RateLimitedException("YouTube rate limit exceeded (HTTP 429).", retryAfter);
                    }
                    case HttpStatusCode.Unauthorized when Options.Authentication != null:
                        InvalidateProfile();
                        throw new AuthenticationExpiredException(
                            "The provided YouTube session has expired or is invalid (HTTP 401).");
                    case HttpStatusCode.Unauthorized:
                        throw new AuthenticationRequiredException(
                            "Authentication is required for this operation (HTTP 401).");
                    case HttpStatusCode.Forbidden:
                        throw new PermissionDeniedException(
                            "Access to this resource or action was denied by YouTube (HTTP 403).");
                    case HttpStatusCode.NotFound:
                        throw new ResourceNotFoundException(
                            $"Requested YouTube resource was not found (HTTP 404) at '{endpoint}'.");
                }

                if (!response.IsSuccessStatusCode)
                    throw new YouTubeRequestException(
                        $"YouTube request to '{endpoint}' failed with status {(int)response.StatusCode} ({response.StatusCode}).",
                        endpoint,
                        response.StatusCode);

                return await handleResponse(response, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            request?.Dispose();
            if (clickTrackingParams is not null)
                bufferWriter.Clear();
            ReturnBufferWriter(bufferWriter);
        }
    }

    private static async Task ReadStreamIntoBufferAsync(
        Stream stream,
        ArrayBufferWriter<byte> bufferWriter,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var memory = bufferWriter.GetMemory(8192);
            var read = await stream.ReadAsync(memory, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            bufferWriter.Advance(read);
        }
    }

    private static ArrayBufferWriter<byte> RentBufferWriter()
    {
        return BufferWriterPool.TryTake(out var writer) ? writer : new ArrayBufferWriter<byte>(1024);
    }

    private static void ReturnBufferWriter(ArrayBufferWriter<byte> writer)
    {
        if (writer.Capacity > MaxRetainedBufferCapacity || BufferWriterPool.Count >= MaxPooledBufferWriters)
            return;

        writer.ResetWrittenCount();
        BufferWriterPool.Add(writer);
    }

    internal static bool HasExplicitLoggedOut(JsonElement root)
    {
        if (!root.TryGetProperty("responseContext", out var responseContext) ||
            responseContext.ValueKind != JsonValueKind.Object)
            return false;

        if (IsTrueBoolean(responseContext, "loggedOut"))
            return true;

        return responseContext.TryGetProperty("mainAppWebResponseContext", out var mainAppWebResponseContext) &&
               mainAppWebResponseContext.ValueKind == JsonValueKind.Object &&
               IsTrueBoolean(mainAppWebResponseContext, "loggedOut");
    }

    private static bool IsTrueBoolean(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) &&
        value.ValueKind == JsonValueKind.True;

    [SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "Required by YouTube SAPISIDHASH protocol")]
    private void ApplyHeaders(HttpRequestMessage request, BootstrapInfo bootstrap, InnerTubeClientContext? clientContext = null)
    {
        var ctx = clientContext ?? InnerTubeClientContext.Web;
        var clientVersion = ctx.ClientName == "WEB" ? bootstrap.ClientVersion : ctx.ClientVersion;

        request.Headers.TryAddWithoutValidation("User-Agent", ctx.UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        request.Headers.TryAddWithoutValidation("Accept-Language", _acceptLanguageHeader);
        request.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", ctx.ClientNameHeader);
        request.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", clientVersion);

        if (!string.IsNullOrEmpty(bootstrap.VisitorData))
            request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", bootstrap.VisitorData);

        if (!ctx.SupportsWebAuth)
            return;

        request.Headers.TryAddWithoutValidation("Origin", BaseYouTubeUrl);
        request.Headers.TryAddWithoutValidation("Referer", $"{BaseYouTubeUrl}/");

        if (_authUserHeader != null)
            request.Headers.TryAddWithoutValidation("X-Goog-AuthUser", _authUserHeader);

        if (!string.IsNullOrEmpty(Options.InnerTube?.PageId))
            request.Headers.TryAddWithoutValidation("X-Goog-PageId", Options.InnerTube.PageId);

        request.Headers.TryAddWithoutValidation("X-Origin", BaseYouTubeUrl);

        var requestUri = request.RequestUri ?? BaseYouTubeUri;
        request.Headers.TryAddWithoutValidation("Cookie", BuildCookieHeader(requestUri));

        if (string.IsNullOrEmpty(_cachedSapisid))
            return;

        var unixSeconds = Options.TimeProvider.GetUtcNow().ToUnixTimeSeconds();
        var cachedAuth = Volatile.Read(ref _lastAuthHeader);
        string authHeader;
        if (cachedAuth != null && cachedAuth.UnixSeconds == unixSeconds)
        {
            authHeader = cachedAuth.HeaderValue;
        }
        else
        {
            authHeader = ComputeSapisidAuthHeader(unixSeconds, _cachedSapisid);
            Volatile.Write(ref _lastAuthHeader, new AuthHeaderSnapshot(unixSeconds, authHeader));
        }

        request.Headers.TryAddWithoutValidation("Authorization", authHeader);
    }

    [SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "Required by YouTube SAPISIDHASH protocol")]
    private static string ComputeSapisidAuthHeader(long unixSeconds, string sapisid)
    {
        Span<byte> inputBuf = stackalloc byte[256];
        Span<byte> sha1Buf = stackalloc byte[20];
        if (Utf8.TryWrite(inputBuf, CultureInfo.InvariantCulture, $"{unixSeconds} {sapisid} {BaseYouTubeUrl}",
                out var bytesWritten))
        {
            SHA1.TryHashData(inputBuf[..bytesWritten], sha1Buf, out _);
        }
        else
        {
            var fallbackBytes = Encoding.UTF8.GetBytes($"{unixSeconds} {sapisid} {BaseYouTubeUrl}");
            SHA1.TryHashData(fallbackBytes, sha1Buf, out _);
        }

        var hashHex = Convert.ToHexStringLower(sha1Buf);
        return $"SAPISIDHASH {unixSeconds}_{hashHex}";
    }

    private void WriteContextObject(Utf8JsonWriter writer, BootstrapInfo bootstrap, InnerTubeClientContext? clientContext = null, string? clickTrackingParams = null)
    {
        var ctx = clientContext ?? InnerTubeClientContext.Web;
        var clientVersion = ctx.ClientName == "WEB" ? bootstrap.ClientVersion : ctx.ClientVersion;

        writer.WriteStartObject(); // context
        writer.WriteStartObject("client"); // client
        writer.WriteString("hl", Options.Language);
        writer.WriteString("gl", Options.Region);
        writer.WriteString("clientName", ctx.ClientName);
        writer.WriteString("clientVersion", clientVersion);

        if (!string.IsNullOrEmpty(bootstrap.VisitorData)) writer.WriteString("visitorData", bootstrap.VisitorData);

        if (ctx.UsesWebPlayerJs && !string.IsNullOrEmpty(Options.InnerTube?.RolloutToken))
            writer.WriteString("rolloutToken", Options.InnerTube.RolloutToken);

        if (!ctx.SupportsWebAuth || ctx != InnerTubeClientContext.Web)
        {
            writer.WriteString("userAgent", ctx.UserAgent);
            if (!string.IsNullOrEmpty(ctx.DeviceMake)) writer.WriteString("deviceMake", ctx.DeviceMake);
            if (!string.IsNullOrEmpty(ctx.DeviceModel)) writer.WriteString("deviceModel", ctx.DeviceModel);
            if (!string.IsNullOrEmpty(ctx.OsName)) writer.WriteString("osName", ctx.OsName);
            if (!string.IsNullOrEmpty(ctx.OsVersion)) writer.WriteString("osVersion", ctx.OsVersion);
            if (ctx.AndroidSdkVersion.HasValue) writer.WriteNumber("androidSdkVersion", ctx.AndroidSdkVersion.Value);
        }

        writer.WriteNumber("timeZoneUtcOffsetMinutes", 0);

        if (ctx.SupportsWebAuth && !string.IsNullOrEmpty(Options.InnerTube?.ProofOfOriginToken))
        {
            writer.WriteStartObject("serviceIntegrityDimensions");
            writer.WriteString("poToken", Options.InnerTube.ProofOfOriginToken);
            writer.WriteEndObject();
        }

        writer.WriteEndObject(); // client

        if (clickTrackingParams is not null)
        {
            writer.WriteStartObject("clickTracking");
            writer.WriteString("clickTrackingParams", clickTrackingParams);
            writer.WriteEndObject();
        }

        writer.WriteStartObject("user");
        writer.WriteBoolean("lockedSafetyMode", false);
        writer.WriteEndObject();

        writer.WriteEndObject(); // context
    }

    private void CheckResponseAlerts(JsonElement root, string endpoint)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new YouTubeProtocolException($"Expected an object in the response from YouTube endpoint '{endpoint}'.");
        if (!root.TryGetProperty("alerts", out var alerts) || alerts.ValueKind != JsonValueKind.Array) return;
        foreach (var alert in alerts.EnumerateArray())
            if (alert.TryGetProperty("alertRenderer", out var alertRenderer))
            {
                var type = alertRenderer.TryGetProperty("type", out var typeEl) ? typeEl.GetString() ?? "" : "";
                var text = Sanitize(alertRenderer.GetText());

                if (!type.Equals("ERROR", StringComparison.OrdinalIgnoreCase)) continue;
                if (text.Contains("comments are turned off", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("comments are disabled", StringComparison.OrdinalIgnoreCase))
                    throw new CommentsUnavailableException(text);

                if (text.Contains("sign in", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("session expired", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("logged out", StringComparison.OrdinalIgnoreCase))
                {
                    if (Options.Authentication != null)
                    {
                        InvalidateProfile();
                        throw new AuthenticationExpiredException(text);
                    }

                    throw new AuthenticationRequiredException(text);
                }

                if (text.Contains("permission", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("forbidden", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("not authorized", StringComparison.OrdinalIgnoreCase))
                    throw new PermissionDeniedException(text);

                if (text.Contains("private", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("unavailable", StringComparison.OrdinalIgnoreCase))
                    throw new ResourceUnavailableException(text);

                if (text.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
                    throw new ResourceNotFoundException(text);

                throw new YouTubeRequestException(
                    $"YouTube returned error alert from '{endpoint}': {Sanitize(text)}", endpoint);
            }
    }

    public static string Sanitize(string message)
    {
        if (string.IsNullOrEmpty(message))
            return string.Empty;

        message = SapisidHashRegex().Replace(message, "SAPISIDHASH [REDACTED]");
        message = HeaderSecretRegex().Replace(message, "$1 [REDACTED]");
        message = QuerySecretRegex().Replace(message, "$1=[REDACTED]");
        return message;
    }

    [GeneratedRegex(@"SAPISIDHASH\s+\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SapisidHashRegex();

    [GeneratedRegex(@"(Authorization:|Cookie:)\s*[^\r\n]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderSecretRegex();

    [GeneratedRegex(@"(key|continuation|params|poToken)=[^&\s]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuerySecretRegex();

    [GeneratedRegex(
        """<link\b(?=[^>]*\srel\s*=\s*["']canonical["'])(?=[^>]*\shref\s*=\s*["']https://(?:www\.)?youtube\.com/channel/(?<id>UC[A-Za-z0-9_-]{22})/?["'])""",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CanonicalChannelIdRegex();

    [GeneratedRegex("""\bvar\s+ytInitialData\s*=\s*(\{)""", RegexOptions.CultureInvariant)]
    private static partial Regex ChannelInitialDataRegex();

    public Task<ChannelId> ResolveChannelIdAsync(ChannelReference reference, CancellationToken cancellationToken)
    {
        if (reference.Value.StartsWith("UC", StringComparison.Ordinal) &&
            ChannelId.TryParse(reference.Value, out var channelId))
            return Task.FromResult(channelId);

        return _channelIdCache.GetOrAddAsync(
            reference.Value,
            Options.TimeProvider,
            async () =>
            {
                var resolved = await ResolveChannelIdFromHtmlAsync(reference, CancellationToken.None)
                    .ConfigureAwait(false);
                return (resolved, true);
            },
            cancellationToken);
    }

    public void TryCacheChannelId(string? referenceValue, ChannelId channelId)
    {
        if (string.IsNullOrWhiteSpace(referenceValue))
            return;

        if (referenceValue.StartsWith("UC", StringComparison.Ordinal) && ChannelId.TryParse(referenceValue, out _))
            return;

        _channelIdCache.Set(referenceValue.Trim(), channelId, Options.TimeProvider);
    }

    public bool TryGetCachedChannel(ChannelId channelId, [MaybeNullWhen(false)] out Channel channel)
    {
        return _channelMetadataCache.TryGet(channelId.Value, Options.TimeProvider, out channel);
    }

    public void CacheChannel(Channel channel)
    {
        _channelMetadataCache.Set(channel.Id.Value, channel, Options.TimeProvider);
        TryCacheChannelId(channel.Handle, channel.Id);
    }

    public Task<string> GetOrResolvePostDetailParamsAsync(
        PostId postId,
        Func<Task<string>> resolver,
        CancellationToken cancellationToken)
    {
        return _postDetailParamsCache.GetOrAddAsync(
            postId.Value,
            Options.TimeProvider,
            async () =>
            {
                var resolved = await resolver().ConfigureAwait(false);
                return (resolved, !string.IsNullOrWhiteSpace(resolved));
            },
            cancellationToken);
    }

    public void TryCachePostDetailParams(PostId postId, string? detailParams)
    {
        if (string.IsNullOrWhiteSpace(postId.Value) || string.IsNullOrWhiteSpace(detailParams))
            return;

        _postDetailParamsCache.Set(postId.Value, detailParams, Options.TimeProvider);
    }

    private async Task<ChannelId> ResolveChannelIdFromHtmlAsync(
        ChannelReference reference,
        CancellationToken cancellationToken)
    {
        var path = reference.Value.StartsWith('@')
            ? $"/{Uri.EscapeDataString(reference.Value)}"
            : $"/c/{Uri.EscapeDataString(reference.Value)}";
        using var request = CreateRequest(HttpMethod.Get,
            $"{BaseYouTubeUrl}{path}?hl={Uri.EscapeDataString(Options.Language)}");
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Accept-Language", $"{Options.Language}-{Options.Region}");
        request.Headers.TryAddWithoutValidation("Cookie", BuildCookieHeader(request.RequestUri!));

        using var response = await HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        switch (response.StatusCode)
        {
            case HttpStatusCode.TooManyRequests:
            {
                var retryAfter = response.Headers.RetryAfter?.Delta;
                throw new RateLimitedException(
                    $"Channel resolution was rate limited (HTTP 429) for '{reference.Value}'.", retryAfter);
            }
            case >= HttpStatusCode.InternalServerError:
                throw new YouTubeRequestException(
                    $"Channel resolution failed temporarily with status {(int)response.StatusCode} ({response.StatusCode}).",
                    "channel.resolve", response.StatusCode);
        }

        if (!response.IsSuccessStatusCode)
            throw new ResourceNotFoundException($"Channel '{reference.Value}' could not be resolved.");

        var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var canonical = CanonicalChannelIdRegex().Match(html);
        if (canonical.Success && ChannelId.TryParse(canonical.Groups["id"].Value, out var resolved))
            return resolved;

        using var data = ParseEmbeddedObject(html, ChannelInitialDataRegex(), "channel page data");
        var metadata = data?.RootElement.GetPropertyOrDefault("metadata")
            .GetPropertyOrDefault("channelMetadataRenderer");
        if (metadata is { } renderer && ChannelId.TryParse(renderer.GetText("externalId"), out resolved))
            return resolved;

        throw new ResourceNotFoundException($"Channel '{reference.Value}' could not be resolved.");
    }

    private string BuildCookieHeader(Uri requestUri)
    {
        var now = Options.TimeProvider.GetUtcNow();
        if (!_hasPathRestrictedCookies)
        {
            lock (_cookieSync)
            {
                if (_cachedCookieHeader != null && now < _cachedCookieExpiry)
                    return _cachedCookieHeader;

                var (header, minExpiry) = BuildCookieHeaderCore(BaseYouTubeUri, now);
                _cachedCookieHeader = header;
                _cachedCookieExpiry = minExpiry;
                return header;
            }
        }

        return BuildCookieHeaderCore(requestUri, now).Header;
    }

    private (string Header, DateTimeOffset MinExpiry) BuildCookieHeaderCore(Uri requestUri, DateTimeOffset now)
    {
        var builder = new StringBuilder();
        var hasSocs = false;
        var minExpiry = DateTimeOffset.MaxValue;

        if (Options.Authentication != null)
            foreach (var cookie in Options.Authentication.InternalCookies)
            {
                if (IsExpired(cookie, now))
                    continue;

                if (!SecureMatches(requestUri, cookie))
                    continue;

                if (!DomainMatches(requestUri.Host, cookie.Domain))
                    continue;

                if (!PathMatches(requestUri.AbsolutePath, cookie.Path))
                    continue;

                if (cookie.Expires != DateTime.MinValue && !IsSapisidCookie(cookie.Name))
                {
                    var cookieExpiry = new DateTimeOffset(DateTime.SpecifyKind(cookie.Expires, DateTimeKind.Utc));
                    if (cookieExpiry < minExpiry)
                        minExpiry = cookieExpiry;
                }

                if (cookie.Name.Equals("SOCS", StringComparison.OrdinalIgnoreCase))
                    hasSocs = true;

                if (builder.Length > 0)
                    builder.Append("; ");

                builder.Append(cookie.Name).Append('=').Append(cookie.Value);
            }

        if (!hasSocs)
        {
            if (builder.Length > 0)
                builder.Append("; ");
            builder.Append("SOCS=CAI");
        }

        return (builder.ToString(), minExpiry);
    }

    private static bool HasPathRestrictedCookies(YouTubeCookieAuthentication? authentication)
    {
        if (authentication == null)
            return false;

        foreach (var cookie in authentication.InternalCookies)
        {
            if (!string.IsNullOrEmpty(cookie.Path) && cookie.Path != "/")
                return true;
        }

        return false;
    }

    private static bool IsSapisidCookie(string name) =>
        name.Equals("SAPISID", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("__Secure-3PAPISID", StringComparison.OrdinalIgnoreCase);

    private string CaptureOutgoingDiagnostics(HttpRequestMessage request, BootstrapInfo bootstrap)
    {
        var requestUri = request.RequestUri!;
        var cookies = Options.Authentication?.InternalCookies;
        var now = Options.TimeProvider.GetUtcNow();
        var expired = 0;
        var excluded = 0;
        if (cookies != null)
        {
            foreach (Cookie cookie in cookies)
            {
                if (IsExpired(cookie, now))
                    expired++;
                else if (!SecureMatches(requestUri, cookie) ||
                         !DomainMatches(requestUri.Host, cookie.Domain) ||
                         !PathMatches(requestUri.AbsolutePath, cookie.Path))
                    excluded++;
            }
        }

        var cookieNames = new HashSet<string>(StringComparer.Ordinal);
        var unknownCookieCount = 0;
        if (request.Headers.TryGetValues("Cookie", out var cookieHeaders))
        {
            foreach (var header in cookieHeaders)
            {
                var remaining = header.AsSpan();
                while (!remaining.IsEmpty)
                {
                    var separator = remaining.IndexOf(';');
                    var pair = separator < 0 ? remaining : remaining[..separator];
                    var equals = pair.IndexOf('=');
                    if (equals > 0)
                    {
                        var name = pair[..equals].Trim();
                        if (IsDiagnosticCookieName(name))
                            cookieNames.Add(name.ToString());
                        else
                            unknownCookieCount++;
                    }

                    if (separator < 0) break;
                    remaining = remaining[(separator + 1)..];
                }
            }
        }

        var authUser = request.Headers.TryGetValues("X-Goog-AuthUser", out var authUsers)
            ? authUsers.FirstOrDefault()
            : null;
        if (authUser == null || !int.TryParse(authUser, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            authUser = "absent";

        var requestTime = "absent";
        if (request.Headers.TryGetValues("Authorization", out var authorizations))
        {
            var authorization = authorizations.FirstOrDefault();
            var separator = authorization?.IndexOf(' ') ?? -1;
            var underscore = authorization?.IndexOf('_', separator + 1) ?? -1;
            if (separator >= 0 && underscore > separator &&
                long.TryParse(authorization.AsSpan(separator + 1, underscore - separator - 1),
                    NumberStyles.None, CultureInfo.InvariantCulture, out var unixSeconds))
                requestTime = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime
                    .ToString("O", CultureInfo.InvariantCulture);
        }

        var safeVersion = SafeClientVersionRegex().IsMatch(bootstrap.ClientVersion)
            ? bootstrap.ClientVersion
            : "invalid";
        var names = string.Join(",", cookieNames.OrderBy(name => name, StringComparer.Ordinal));
        return $"clientVersion={safeVersion},requestTimeUtc={requestTime},authUser={authUser}," +
               $"pageIdPresent={request.Headers.Contains("X-Goog-PageId").ToString().ToLowerInvariant()}," +
               $"authorizationPresent={request.Headers.Contains("Authorization").ToString().ToLowerInvariant()}," +
               $"cookieNames=[{names}],unknownCookieCount={unknownCookieCount},parsedCookieCount={cookies?.Count ?? 0}," +
               $"expiredCookieCount={expired},excludedCookieCount={excluded}";
    }

    private static bool IsDiagnosticCookieName(ReadOnlySpan<char> name)
    {
        ReadOnlySpan<string> allowed =
        [
            "SAPISID", "__Secure-3PAPISID", "APISID", "__Secure-1PAPISID", "SID", "HSID", "SSID",
            "LOGIN_INFO", "__Secure-1PSID", "__Secure-3PSID", "__Secure-1PSIDTS", "__Secure-3PSIDTS",
            "SIDCC", "__Secure-1PSIDCC", "__Secure-3PSIDCC"
        ];
        foreach (var candidate in allowed)
            if (name.Equals(candidate, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static string CompleteResponseDiagnostics(string requestDiagnostics, HttpResponseMessage response)
    {
        var isYouTubeHost = response.RequestMessage?.RequestUri?.Host.Equals(
            "www.youtube.com", StringComparison.OrdinalIgnoreCase) == true;
        return $"{requestDiagnostics},responseStatus={(int)response.StatusCode},finalResponseHostIsYouTube={isYouTubeHost.ToString().ToLowerInvariant()}";
    }

    private static bool IsExpired(Cookie cookie, DateTimeOffset now)
    {
        // YouTube validates SAPISID credentials server-side; browser-exported expiry metadata
        // can be stale even while the credential remains usable.
        if (cookie.Expires == DateTime.MinValue || IsSapisidCookie(cookie.Name))
            return false;

        return cookie.Expires < now.UtcDateTime;
    }

    private static bool SecureMatches(Uri requestUri, Cookie cookie)
    {
        return !cookie.Secure || requestUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    private static bool DomainMatches(string requestHost, string? cookieDomain)
    {
        if (string.IsNullOrEmpty(cookieDomain))
            return true;

        var domain = cookieDomain.StartsWith('.') ? cookieDomain[1..] : cookieDomain;
        if (string.IsNullOrEmpty(domain))
            return true;

        return requestHost.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
               requestHost.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathMatches(string requestPath, string? cookiePath)
    {
        if (string.IsNullOrEmpty(cookiePath) || cookiePath == "/")
            return true;

        if (string.IsNullOrEmpty(requestPath))
            requestPath = "/";

        return requestPath.StartsWith(cookiePath, StringComparison.Ordinal) &&
               (cookiePath.EndsWith('/') ||
                (requestPath.Length > cookiePath.Length && requestPath[cookiePath.Length] == '/'));
    }

    private readonly record struct BootstrapCacheKey(
        string Language,
        string Region,
        string VisitorData,
        int AuthUser,
        string PageId,
        string AuthIdentityHash);

    private sealed record AuthHeaderSnapshot(long UnixSeconds, string HeaderValue);
}

internal sealed record BootstrapInfo(string ApiKey, string ClientVersion, string? VisitorData, string? PlayerJsUrl = null);

internal sealed record PlayerSourceData(
    string PlayerUrl,
    string JsContent,
    CipherManifest? CipherManifest,
    bool CanJsDecipher = false);

internal sealed record PersistedBootstrapEntry(
    string ApiKey,
    string ClientVersion,
    string? VisitorData,
    DateTimeOffset CachedAtUtc,
    string? PlayerJsUrl = null);

internal sealed record PersistedPlayerSourceEntry(
    string PlayerUrl,
    string JsContent,
    DateTimeOffset CachedAtUtc);

[JsonSerializable(typeof(Dictionary<string, PersistedBootstrapEntry>))]
[JsonSerializable(typeof(PersistedPlayerSourceEntry))]
internal sealed partial class BootstrapCacheJsonContext : JsonSerializerContext;
