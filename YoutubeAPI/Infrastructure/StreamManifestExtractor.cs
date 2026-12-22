using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure.Cipher;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal static partial class StreamManifestExtractor
{
    private const string ExperimentalFastStartupParams = "eAFgAQ";

    private static readonly InnerTubeClientContext[] AuthenticatedWithPoTokenClientOrder =
    [
        InnerTubeClientContext.Web,
        InnerTubeClientContext.TvSamsung,
        InnerTubeClientContext.AndroidVr,
        InnerTubeClientContext.VisionOs
    ];

    private static readonly InnerTubeClientContext[] AuthenticatedClientOrder =
    [
        InnerTubeClientContext.TvSamsung,
        InnerTubeClientContext.Web,
        InnerTubeClientContext.AndroidVr,
        InnerTubeClientContext.VisionOs
    ];

    private static readonly InnerTubeClientContext[] AnonymousClientOrder =
    [
        InnerTubeClientContext.VisionOs,
        InnerTubeClientContext.TvSamsung,
        InnerTubeClientContext.Web,
        InnerTubeClientContext.AndroidVr
    ];

    [GeneratedRegex(@"codecs=""([^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex CodecsRegex();

    [GeneratedRegex(@"[?&]expire=(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex QueryExpireRegex();

    [GeneratedRegex(@"/expire/(\d+)(?:/|$|\?)", RegexOptions.CultureInvariant)]
    private static partial Regex PathExpireRegex();

    public static async Task<StreamManifest> ExtractAsync(
        InnerTubeSession session,
        VideoId videoId,
        bool enableExperimentalFastStartup,
        CancellationToken cancellationToken)
    {
        var isAuthenticated = session.Options.Authentication != null;
        var tryExperimentalFastStartup = enableExperimentalFastStartup &&
                                         session.Options.EnableExperimentalFastStartup &&
                                         session.Options.Authentication?.HasAuthenticationCookies == true;
        var clients = isAuthenticated
            ? !string.IsNullOrEmpty(session.Options.InnerTube?.ProofOfOriginToken)
                ? AuthenticatedWithPoTokenClientOrder
                : AuthenticatedClientOrder
            : AnonymousClientOrder;

        string? authFailureStatus = null;
        string? authFailureReason = null;
        var anyAuthClientReturnedOk = false;
        var unresolvedChallenge = false;
        string? lastFailureStatus = null;
        string? lastFailureReason = null;
        Exception? lastRequestException = null;

        foreach (var client in clients)
        {
            PlayerSourceData? playerSource = null;
            if (client.UsesWebPlayerJs)
            {
                playerSource = await session.GetPlayerSourceDataAsync(videoId, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (tryExperimentalFastStartup && client == InnerTubeClientContext.TvSamsung &&
                await TryExperimentalFastStartupAsync(session, videoId, client, playerSource, cancellationToken)
                    .ConfigureAwait(false) is { } fastManifest)
            {
                return fastManifest;
            }

            JsonDocument doc;
            try
            {
                doc = await session.PostPlayerAsync(
                    videoId,
                    client,
                    playerSource?.CipherManifest?.SignatureTimestamp,
                    playerParams: null,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (RateLimitedException)
            {
                throw;
            }
            catch (AuthenticationRequiredException ex)
            {
                if (client.SupportsWebAuth)
                {
                    authFailureStatus ??= "LOGIN_REQUIRED";
                    authFailureReason ??= ex.Message;
                }
                else
                {
                    lastFailureStatus ??= "LOGIN_REQUIRED";
                    lastFailureReason ??= ex.Message;
                }
                continue;
            }
            catch (AuthenticationExpiredException ex)
            {
                if (client.SupportsWebAuth)
                {
                    authFailureStatus ??= "LOGIN_REQUIRED";
                    authFailureReason ??= ex.Message;
                }
                else
                {
                    lastFailureStatus ??= "LOGIN_REQUIRED";
                    lastFailureReason ??= ex.Message;
                }
                continue;
            }
            catch (YouTubeException ex)
            {
                lastRequestException = ex;
                continue;
            }

            using (doc)
            {
                var root = doc.RootElement;
                var (status, reason) = ParsePlayability(root);
                if (!IsPlayableStatus(status))
                {
                    var isLoginStatus = string.Equals(status, "LOGIN_REQUIRED", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(status, "AGE_VERIFICATION_REQUIRED", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(status, "AGE_CHECK_REQUIRED", StringComparison.OrdinalIgnoreCase);

                    if (isAuthenticated && client.SupportsWebAuth)
                    {
                        if (isLoginStatus)
                        {
                            authFailureStatus ??= "LOGIN_REQUIRED";
                            authFailureReason ??= reason;
                        }
                        else
                        {
                            authFailureStatus = status;
                            authFailureReason ??= reason;
                        }
                    }
                    else if (!isAuthenticated && isLoginStatus)
                    {
                        lastFailureStatus = "LOGIN_REQUIRED";
                        lastFailureReason ??= reason;
                    }
                    else if (lastFailureStatus == null)
                    {
                        lastFailureStatus = status;
                        lastFailureReason = reason;
                    }

                    continue;
                }

                if (isAuthenticated && client.SupportsWebAuth)
                    anyAuthClientReturnedOk = true;

                var manifest = TryBuildManifest(session, root, client, playerSource, out var challengeFailed);
                if (manifest != null)
                    return manifest;

                unresolvedChallenge |= challengeFailed;

                lastFailureStatus ??= "UNPLAYABLE";
                lastFailureReason ??= reason ?? "No playable streams found in player response.";
            }
        }

        if (unresolvedChallenge)
        {
            throw new ResourceUnavailableException(JsCipherEvaluator.IsAvailable
                ? "Could not resolve the YouTube player JavaScript challenge for this video."
                : "This video requires a JavaScript runtime. Install Node.js, make sure node is on PATH, and restart the application.");
        }

        if (isAuthenticated)
        {
            if (!anyAuthClientReturnedOk &&
                string.Equals(authFailureStatus, "LOGIN_REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                throw new AuthenticationExpiredException(
                    InnerTubeSession.Sanitize(authFailureReason ?? "This video requires sign-in."));
            }

            var effectiveStatus = lastFailureStatus ?? authFailureStatus;
            var effectiveReason = lastFailureReason ?? authFailureReason;
            if (!string.IsNullOrEmpty(effectiveStatus))
            {
                throw new ResourceUnavailableException(
                    $"Video '{videoId}' is unavailable: {InnerTubeSession.Sanitize(effectiveReason ?? effectiveStatus)}");
            }
        }
        else
        {
            if (string.Equals(lastFailureStatus, "LOGIN_REQUIRED", StringComparison.OrdinalIgnoreCase))
            {
                throw new AuthenticationRequiredException(
                    InnerTubeSession.Sanitize(lastFailureReason ?? "This video requires sign-in."));
            }

            if (!string.IsNullOrEmpty(lastFailureStatus))
            {
                throw new ResourceUnavailableException(
                    $"Video '{videoId}' is unavailable: {InnerTubeSession.Sanitize(lastFailureReason ?? lastFailureStatus)}");
            }
        }

        if (lastRequestException != null)
            throw lastRequestException;

        throw new ResourceNotFoundException($"Video '{videoId}' was not found or has no playable streams.");
    }

    private static async Task<StreamManifest?> TryExperimentalFastStartupAsync(
        InnerTubeSession session,
        VideoId videoId,
        InnerTubeClientContext client,
        PlayerSourceData? playerSource,
        CancellationToken cancellationToken)
    {
        try
        {
            using var doc = await session.PostPlayerAsync(videoId, client, playerSource?.CipherManifest?.SignatureTimestamp,
                ExperimentalFastStartupParams, cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            var (status, _) = ParsePlayability(root);
            return IsPlayableStatus(status)
                ? TryBuildManifest(session, root, client, playerSource, out _, usedExperimentalFastStartup: true)
                : null;
        }
        catch (YouTubeException ex) when (ex is not RateLimitedException)
        {
            // Only stock responses contribute to the normal profile and authentication failure decisions.
            return null;
        }

        catch (Exception ex) when (ex is InvalidOperationException and not ObjectDisposedException
                                        or OverflowException or ArgumentOutOfRangeException)
        {
            // Player JSON can have an unexpected property type or an out-of-range duration.
            return null;
        }
    }

    private static bool IsPlayableStatus(string? status) =>
        string.IsNullOrEmpty(status) || string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase);

    private static StreamManifest? TryBuildManifest(
        InnerTubeSession session,
        JsonElement root,
        InnerTubeClientContext client,
        PlayerSourceData? playerSource,
        out bool challengeFailed,
        bool usedExperimentalFastStartup = false)
    {
        challengeFailed = false;
        if (!root.TryGetProperty("streamingData", out var streamingData) ||
            streamingData.ValueKind != JsonValueKind.Object)
            return null;

        var isLive = DetectIsLive(root);
        if (usedExperimentalFastStartup && isLive)
            return null;

        var duration = isLive ? null : ExtractDuration(root, streamingData);

        var hlsManifestUrl = streamingData.TryGetProperty("hlsManifestUrl", out var hlsEl) &&
                             hlsEl.ValueKind == JsonValueKind.String
            ? hlsEl.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(hlsManifestUrl) || (usedExperimentalFastStartup && !IsHttpUrl(hlsManifestUrl)))
            hlsManifestUrl = null;

        var dashManifestUrl = streamingData.TryGetProperty("dashManifestUrl", out var dashEl) &&
                              dashEl.ValueKind == JsonValueKind.String
            ? dashEl.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(dashManifestUrl) || (usedExperimentalFastStartup && !IsHttpUrl(dashManifestUrl)))
            dashManifestUrl = null;

        var rawFormats = new List<RawFormatEntry>();
        CollectRawFormats(streamingData, "formats", isMuxed: true, rawFormats);
        CollectRawFormats(streamingData, "adaptiveFormats", isMuxed: false, rawFormats);

        ResolveFormatUrls(session, rawFormats, client, playerSource);

        var muxed = new List<MuxedStreamInfo>();
        var videoOnly = new List<VideoStreamInfo>();
        var audioOnly = new List<AudioStreamInfo>();
        DateTimeOffset? earliestExpiry = null;

        UpdateEarliestExpiry(ref earliestExpiry, hlsManifestUrl);
        UpdateEarliestExpiry(ref earliestExpiry, dashManifestUrl);

        foreach (var entry in rawFormats)
        {
            if (entry.ResolvedUrl == null && client.UsesWebPlayerJs &&
                (!string.IsNullOrEmpty(entry.RawN) || !string.IsNullOrEmpty(entry.RawSig)))
                challengeFailed = true;

            if (string.IsNullOrWhiteSpace(entry.ResolvedUrl) ||
                (usedExperimentalFastStartup && !IsHttpUrl(entry.ResolvedUrl)))
                continue;

            UpdateEarliestExpiry(ref earliestExpiry, entry.ResolvedUrl);

            var (mediaKind, container, codecs) = ParseMimeType(entry.MimeType);
            if (entry.IsMuxed)
            {
                var (videoCodec, audioCodec) = SplitMuxedCodecs(codecs);
                muxed.Add(new MuxedStreamInfo(
                    entry.Itag,
                    entry.ResolvedUrl,
                    container,
                    entry.MimeType,
                    entry.Bitrate,
                    entry.ContentLength,
                    codecs,
                    entry.Width,
                    entry.Height,
                    entry.Framerate,
                    entry.QualityLabel,
                    videoCodec,
                    audioCodec,
                    entry.AudioSampleRate,
                    entry.AudioChannels,
                    entry.AudioQuality,
                    entry.IsDefaultAudio,
                    entry.AudioLanguage));
            }
            else if (string.Equals(mediaKind, "video", StringComparison.OrdinalIgnoreCase) ||
                     entry.Width.HasValue || entry.Height.HasValue)
            {
                var videoCodec = FirstCodecToken(codecs);
                videoOnly.Add(new VideoStreamInfo(
                    entry.Itag,
                    entry.ResolvedUrl,
                    container,
                    entry.MimeType,
                    entry.Bitrate,
                    entry.ContentLength,
                    codecs,
                    entry.Width,
                    entry.Height,
                    entry.Framerate,
                    entry.QualityLabel,
                    videoCodec));
            }
            else if (string.Equals(mediaKind, "audio", StringComparison.OrdinalIgnoreCase) ||
                     entry.AudioSampleRate.HasValue || entry.AudioChannels.HasValue ||
                     !string.IsNullOrEmpty(entry.AudioQuality))
            {
                var audioCodec = FirstCodecToken(codecs);
                audioOnly.Add(new AudioStreamInfo(
                    entry.Itag,
                    entry.ResolvedUrl,
                    container,
                    entry.MimeType,
                    entry.Bitrate,
                    entry.ContentLength,
                    codecs,
                    audioCodec,
                    entry.AudioSampleRate,
                    entry.AudioChannels,
                    entry.AudioQuality,
                    entry.IsDefaultAudio,
                    entry.AudioLanguage));
            }
        }

        if (muxed.Count == 0 && videoOnly.Count == 0 && audioOnly.Count == 0 &&
            hlsManifestUrl == null && dashManifestUrl == null)
        {
            return null;
        }

        if (earliestExpiry == null &&
            TryGetLong(streamingData, "expiresInSeconds", out var expiresInSec) &&
            expiresInSec > 0)
        {
            earliestExpiry = session.Options.TimeProvider.GetUtcNow() + TimeSpan.FromSeconds(expiresInSec);
        }

        var captions = ParseClosedCaptions(root);
        var availableAt = isLive ? null : ComputeAvailableAt(session, root);

        return new StreamManifest(
            muxed,
            videoOnly,
            audioOnly,
            captions,
            duration,
            earliestExpiry,
            client.UserAgent,
            hlsManifestUrl,
            dashManifestUrl,
            isLive,
            availableAt)
        {
            ClientProfile = client.ClientName,
            UsedExperimentalFastStartup = usedExperimentalFastStartup
        };
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        !string.IsNullOrEmpty(uri.Host);

    private static DateTimeOffset? ComputeAvailableAt(InnerTubeSession session, JsonElement root)
    {
        double totalWaitSeconds = 0;

        if (root.TryGetProperty("adPlacements", out var placements) && placements.ValueKind == JsonValueKind.Array)
        {
            foreach (var placement in placements.EnumerateArray())
            {
                if (!placement.TryGetProperty("adPlacementRenderer", out var apr) ||
                    !apr.TryGetProperty("config", out var cfg) ||
                    !cfg.TryGetProperty("adPlacementConfig", out var apc) ||
                    !apc.TryGetProperty("kind", out var kindEl) ||
                    !string.Equals(kindEl.GetString(), "AD_PLACEMENT_KIND_START", StringComparison.Ordinal))
                {
                    continue;
                }

                if (apr.TryGetProperty("renderer", out var renderer) &&
                    renderer.TryGetProperty("instreamVideoAdRenderer", out var instream))
                {
                    totalWaitSeconds += ParseInstreamAdWaitSeconds(instream);
                }
            }
        }

        if (root.TryGetProperty("adSlots", out var slots) && slots.ValueKind == JsonValueKind.Array)
        {
            foreach (var slot in slots.EnumerateArray())
            {
                if (!slot.TryGetProperty("adSlotRenderer", out var asr) ||
                    !asr.TryGetProperty("adSlotMetadata", out var meta) ||
                    !meta.TryGetProperty("triggerEvent", out var triggerEl) ||
                    !string.Equals(triggerEl.GetString(), "SLOT_TRIGGER_EVENT_BEFORE_CONTENT", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!asr.TryGetProperty("fulfillmentContent", out var fc) ||
                    !fc.TryGetProperty("fulfilledLayout", out var fl) ||
                    !fl.TryGetProperty("playerBytesAdLayoutRenderer", out var pbalr) ||
                    !pbalr.TryGetProperty("renderingContent", out var rc))
                {
                    continue;
                }

                if (rc.TryGetProperty("instreamVideoAdRenderer", out var directInstream))
                    totalWaitSeconds += ParseInstreamAdWaitSeconds(directInstream);

                if (rc.TryGetProperty("playerBytesSequentialLayoutRenderer", out var seq) &&
                    seq.TryGetProperty("sequentialLayouts", out var layouts) &&
                    layouts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var layout in layouts.EnumerateArray())
                    {
                        if (layout.TryGetProperty("playerBytesAdLayoutRenderer", out var nestedPbalr) &&
                            nestedPbalr.TryGetProperty("renderingContent", out var nestedRc) &&
                            nestedRc.TryGetProperty("instreamVideoAdRenderer", out var nestedInstream))
                        {
                            totalWaitSeconds += ParseInstreamAdWaitSeconds(nestedInstream);
                        }
                    }
                }
            }
        }

        if (totalWaitSeconds <= 0)
            return null;

        var now = session.Options.TimeProvider.GetUtcNow();
        var ceilSeconds = (long)Math.Ceiling(now.ToUnixTimeMilliseconds() / 1000.0);
        return DateTimeOffset.FromUnixTimeSeconds(ceilSeconds) + TimeSpan.FromSeconds(totalWaitSeconds);
    }

    private static double ParseInstreamAdWaitSeconds(JsonElement instream)
    {
        if (instream.ValueKind != JsonValueKind.Object)
            return 0;

        if (TryGetDouble(instream, "skipOffsetMilliseconds", out var skipMs) && skipMs >= 0)
            return skipMs / 1000.0;

        if (instream.TryGetProperty("playerVars", out var pvEl) &&
            pvEl.ValueKind == JsonValueKind.String &&
            pvEl.GetString() is { } playerVars)
        {
            foreach (var pair in playerVars.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0)
                    continue;

                var key = WebUtility.UrlDecode(pair[..eq]);
                if (!string.Equals(key, "length_seconds", StringComparison.Ordinal))
                    continue;

                var val = WebUtility.UrlDecode(pair[(eq + 1)..]);
                if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && sec > 0)
                    return sec;
            }
        }

        return 0;
    }

    private static void CollectRawFormats(
        JsonElement streamingData,
        string propertyName,
        bool isMuxed,
        List<RawFormatEntry> target)
    {
        if (!streamingData.TryGetProperty(propertyName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;

            if (!item.TryGetProperty("itag", out var itagEl) || !itagEl.TryGetInt32(out var itag))
                continue;

            var mimeType = item.TryGetProperty("mimeType", out var mimeEl) && mimeEl.ValueKind == JsonValueKind.String
                ? mimeEl.GetString() ?? string.Empty
                : string.Empty;

            if (string.IsNullOrWhiteSpace(mimeType))
                continue;

            string? directUrl = null;
            string? rawSig = null;
            string sp = "signature";

            if (item.TryGetProperty("url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String)
            {
                directUrl = urlEl.GetString();
            }
            else
            {
                var cipherRaw = item.TryGetProperty("signatureCipher", out var scEl) && scEl.ValueKind == JsonValueKind.String
                    ? scEl.GetString()
                    : item.TryGetProperty("cipher", out var cEl) && cEl.ValueKind == JsonValueKind.String
                        ? cEl.GetString()
                        : null;

                if (!string.IsNullOrWhiteSpace(cipherRaw))
                    ParseSignatureCipher(cipherRaw, out directUrl, out rawSig, out sp);
            }

            if (string.IsNullOrWhiteSpace(directUrl))
                continue;

            TryGetLong(item, "bitrate", out var bitrate);
            long? contentLength = TryGetLong(item, "contentLength", out var cl) ? cl : null;
            int? width = TryGetInt(item, "width", out var w) ? w : null;
            int? height = TryGetInt(item, "height", out var h) ? h : null;
            int? fps = TryGetInt(item, "fps", out var f) ? f : null;
            var qualityLabel = item.TryGetProperty("qualityLabel", out var qlEl) && qlEl.ValueKind == JsonValueKind.String
                ? qlEl.GetString()
                : null;
            int? audioSampleRate = TryGetInt(item, "audioSampleRate", out var asr) ? asr : null;
            int? audioChannels = TryGetInt(item, "audioChannels", out var ac) ? ac : null;
            var audioQuality = item.TryGetProperty("audioQuality", out var aqEl) && aqEl.ValueKind == JsonValueKind.String
                ? aqEl.GetString()
                : null;
            long? approxDurationMs = TryGetLong(item, "approxDurationMs", out var adm) ? adm : null;

            var (isDefaultAudio, audioLanguage) = ParseAudioTrackMetadata(item);

            target.Add(new RawFormatEntry(
                itag,
                directUrl,
                rawSig,
                sp,
                mimeType,
                bitrate,
                contentLength,
                width,
                height,
                fps,
                qualityLabel,
                audioSampleRate,
                audioChannels,
                audioQuality,
                approxDurationMs,
                isDefaultAudio,
                audioLanguage,
                isMuxed));
        }
    }

    private static void ResolveFormatUrls(
        InnerTubeSession session,
        List<RawFormatEntry> formats,
        InnerTubeClientContext client,
        PlayerSourceData? playerSource)
    {
        if (formats.Count == 0)
            return;

        if (!client.UsesWebPlayerJs)
        {
            foreach (var f in formats)
            {
                if (f.RawSig == null)
                    f.ResolvedUrl = f.BaseUrl;
            }
            return;
        }

        var uniqueBatchItems = new List<(string? RawSig, string? RawN)>();
        var uniqueBatchLookup = new Dictionary<(string RawSig, string RawN), int>();
        var entryToBatchIndex = new Dictionary<int, int>();

        for (var i = 0; i < formats.Count; i++)
        {
            var entry = formats[i];
            var rawN = TryExtractQueryParam(entry.BaseUrl, "n");
            entry.RawN = rawN;
            string? cachedN = null;
            if (!string.IsNullOrEmpty(rawN) &&
                playerSource != null &&
                session.TryGetCachedNToken(playerSource.PlayerUrl, rawN, out cachedN))
            {
                entry.CachedSolvedN = cachedN;
            }

            var needsSig = !string.IsNullOrEmpty(entry.RawSig);
            var needsN = !string.IsNullOrEmpty(rawN) && cachedN == null;

            if ((needsSig || needsN) && playerSource != null)
            {
                var sigKey = entry.RawSig ?? string.Empty;
                var nKey = needsN ? rawN! : string.Empty;
                var dedupKey = (sigKey, nKey);
                if (!uniqueBatchLookup.TryGetValue(dedupKey, out var batchIdx))
                {
                    batchIdx = uniqueBatchItems.Count;
                    uniqueBatchLookup[dedupKey] = batchIdx;
                    uniqueBatchItems.Add((entry.RawSig, needsN ? rawN : null));
                }

                entryToBatchIndex[i] = batchIdx;
            }
        }

        IReadOnlyList<(string? DecipheredSig, string? DecipheredN)>? solvedBatch = null;
        if (uniqueBatchItems.Count > 0 && playerSource != null && JsCipherEvaluator.IsAvailable)
        {
            solvedBatch = JsCipherEvaluator.DecipherBatch(playerSource.JsContent, uniqueBatchItems);
        }

        var batchLookup = new Dictionary<int, (string? DecipheredSig, string? DecipheredN)>();
        foreach (var (entryIdx, batchIdx) in entryToBatchIndex)
        {
            if (solvedBatch != null && batchIdx < solvedBatch.Count)
                batchLookup[entryIdx] = solvedBatch[batchIdx];
        }

        for (var i = 0; i < formats.Count; i++)
        {
            var entry = formats[i];
            batchLookup.TryGetValue(i, out var solved);

            var finalUrl = entry.BaseUrl;

            if (!string.IsNullOrEmpty(entry.RawSig))
            {
                var decipheredSig = solved.DecipheredSig;
                if (string.IsNullOrEmpty(decipheredSig) && playerSource?.CipherManifest is { Operations.Count: > 0 } manifest)
                {
                    decipheredSig = manifest.Decipher(entry.RawSig);
                }

                if (string.IsNullOrEmpty(decipheredSig))
                    continue;

                var separator = finalUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
                finalUrl = $"{finalUrl}{separator}{Uri.EscapeDataString(entry.Sp)}={Uri.EscapeDataString(decipheredSig)}";
            }

            var solvedN = entry.CachedSolvedN ?? solved.DecipheredN;
            if (!string.IsNullOrEmpty(entry.RawN))
            {
                if (string.IsNullOrEmpty(solvedN) || solvedN == entry.RawN)
                    continue;

                if (entry.CachedSolvedN == null && playerSource != null)
                    session.CacheNToken(playerSource.PlayerUrl, entry.RawN, solvedN);

                finalUrl = ReplaceQueryParam(finalUrl, "n", Uri.EscapeDataString(solvedN));
            }

            entry.ResolvedUrl = finalUrl;
        }
    }

    private static (bool IsDefault, string? Language) ParseAudioTrackMetadata(JsonElement item)
    {
        var isDefault = true;
        string? language = null;

        if (item.TryGetProperty("audioTrack", out var track) && track.ValueKind == JsonValueKind.Object)
        {
            if (track.TryGetProperty("audioIsDefault", out var isDefEl) &&
                isDefEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                isDefault = isDefEl.GetBoolean();
            }
            else if (item.TryGetProperty("isAutoDubbed", out var dubEl) && dubEl.ValueKind == JsonValueKind.True)
            {
                isDefault = false;
            }

            if (track.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                var id = idEl.GetString();
                if (!string.IsNullOrWhiteSpace(id))
                {
                    var dot = id.IndexOf('.');
                    language = dot > 0 ? id[..dot] : id;
                }
            }

            if (string.IsNullOrWhiteSpace(language) &&
                track.TryGetProperty("displayName", out var dnEl) &&
                dnEl.ValueKind == JsonValueKind.String)
            {
                language = dnEl.GetString();
            }
        }
        else if (item.TryGetProperty("isAutoDubbed", out var autoDubEl) &&
                 autoDubEl.ValueKind == JsonValueKind.True)
        {
            isDefault = false;
        }

        return (isDefault, language);
    }

    private static (string? Status, string? Reason) ParsePlayability(JsonElement root)
    {
        if (!root.TryGetProperty("playabilityStatus", out var ps) || ps.ValueKind != JsonValueKind.Object)
            return (null, null);

        var status = ps.TryGetProperty("status", out var stEl) && stEl.ValueKind == JsonValueKind.String
            ? stEl.GetString()
            : null;

        var reason = ps.TryGetProperty("reason", out var rEl) && rEl.ValueKind == JsonValueKind.String
            ? rEl.GetString()
            : ps.GetText("reason");

        if (string.IsNullOrWhiteSpace(reason) &&
            ps.TryGetProperty("errorScreen", out var errScreen) &&
            errScreen.TryGetProperty("playerErrorMessageRenderer", out var pemr))
        {
            reason = pemr.GetText("reason");
            if (string.IsNullOrWhiteSpace(reason))
                reason = pemr.GetText("subreason");
        }

        return (status, string.IsNullOrWhiteSpace(reason) ? null : reason);
    }

    private static bool DetectIsLive(JsonElement root)
    {
        if (root.TryGetProperty("videoDetails", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            if (details.TryGetProperty("isLive", out var ilEl) && ilEl.ValueKind == JsonValueKind.True)
                return true;
            if (details.TryGetProperty("isLowLatencyLiveStream", out var illEl) && illEl.ValueKind == JsonValueKind.True)
                return true;
            if (details.TryGetProperty("isLiveContent", out var ilcEl) &&
                ilcEl.ValueKind == JsonValueKind.True &&
                (!TryGetLong(details, "lengthSeconds", out var ls) || ls <= 0))
                return true;
        }

        if (root.TryGetProperty("microformat", out var mf) &&
            mf.TryGetProperty("playerMicroformatRenderer", out var pmr) &&
            pmr.TryGetProperty("liveBroadcastDetails", out var lbd) &&
            lbd.TryGetProperty("isLiveNow", out var ilnEl) &&
            ilnEl.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        return false;
    }

    private static TimeSpan? ExtractDuration(JsonElement root, JsonElement streamingData)
    {
        if (root.TryGetProperty("videoDetails", out var details) &&
            TryGetLong(details, "lengthSeconds", out var sec) &&
            sec > 0)
        {
            return TimeSpan.FromSeconds(sec);
        }

        if (root.TryGetProperty("microformat", out var mf) &&
            mf.TryGetProperty("playerMicroformatRenderer", out var pmr) &&
            TryGetLong(pmr, "lengthSeconds", out var mfSec) &&
            mfSec > 0)
        {
            return TimeSpan.FromSeconds(mfSec);
        }

        if (streamingData.TryGetProperty("adaptiveFormats", out var adaptive) &&
            adaptive.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in adaptive.EnumerateArray())
            {
                if (TryGetLong(item, "approxDurationMs", out var ms) && ms > 0)
                    return TimeSpan.FromMilliseconds(ms);
            }
        }

        return null;
    }

    internal static IReadOnlyList<ClosedCaptionTrack> ParseClosedCaptions(JsonElement root)
    {
        if (!root.TryGetProperty("captions", out var captions) ||
            !captions.TryGetProperty("playerCaptionsTracklistRenderer", out var pctr) ||
            !pctr.TryGetProperty("captionTracks", out var tracks) ||
            tracks.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<ClosedCaptionTrack>();
        foreach (var track in tracks.EnumerateArray())
        {
            var baseUrl = track.TryGetProperty("baseUrl", out var buEl) && buEl.ValueKind == JsonValueKind.String
                ? buEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(baseUrl))
                continue;

            var vssId = track.TryGetProperty("vssId", out var viEl) && viEl.ValueKind == JsonValueKind.String
                ? viEl.GetString()
                : null;
            var langCode = track.TryGetProperty("languageCode", out var lcEl) && lcEl.ValueKind == JsonValueKind.String
                ? lcEl.GetString() ?? string.Empty
                : string.Empty;
            var displayName = track.GetText("name");
            if (string.IsNullOrWhiteSpace(displayName))
                displayName = langCode;

            var kind = track.TryGetProperty("kind", out var kEl) && kEl.ValueKind == JsonValueKind.String
                ? kEl.GetString() ?? string.Empty
                : string.Empty;
            var isAuto = kind.Equals("asr", StringComparison.OrdinalIgnoreCase) ||
                         vssId?.StartsWith("a.", StringComparison.OrdinalIgnoreCase) == true;

            var vttUrl = NormalizeCaptionVttUrl(baseUrl);
            list.Add(new ClosedCaptionTrack(vttUrl, langCode, displayName, isAuto));
        }

        return list;
    }

    private static string NormalizeCaptionVttUrl(string baseUrl)
    {
        var url = baseUrl.StartsWith('/') ? $"https://www.youtube.com{baseUrl}" : baseUrl;
        if (TryExtractQueryParam(url, "fmt") != null)
            return ReplaceQueryParam(url, "fmt", "vtt");

        var separator = url.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return $"{url}{separator}fmt=vtt";
    }

    private static void ParseSignatureCipher(
        string rawCipher,
        out string? url,
        out string? signature,
        out string signatureParam)
    {
        url = null;
        signature = null;
        signatureParam = "signature";

        foreach (var pair in rawCipher.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0)
                continue;

            var key = WebUtility.UrlDecode(pair[..eq]);
            var val = WebUtility.UrlDecode(pair[(eq + 1)..]);

            if (string.Equals(key, "url", StringComparison.Ordinal))
                url = val;
            else if (string.Equals(key, "s", StringComparison.Ordinal))
                signature = val;
            else if (string.Equals(key, "sp", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(val))
                signatureParam = val;
        }
    }

    private static string? TryExtractQueryParam(string url, string paramName)
    {
        var queryStart = url.IndexOf('?');
        if (queryStart < 0)
            return null;

        var prefix = $"{paramName}=";
        var span = url.AsSpan(queryStart + 1);
        var hashIdx = span.IndexOf('#');
        if (hashIdx >= 0)
            span = span[..hashIdx];

        while (!span.IsEmpty)
        {
            var amp = span.IndexOf('&');
            var part = amp < 0 ? span : span[..amp];
            if (part.StartsWith(prefix, StringComparison.Ordinal))
            {
                return WebUtility.UrlDecode(part[prefix.Length..].ToString());
            }

            if (amp < 0)
                break;

            span = span[(amp + 1)..];
        }

        return null;
    }

    private static string ReplaceQueryParam(string url, string paramName, string newEncodedValue)
    {
        var queryStart = url.IndexOf('?');
        if (queryStart < 0)
            return url;

        var prefix = $"{paramName}=";
        var pos = queryStart + 1;
        while (pos <= url.Length)
        {
            var amp = url.IndexOf('&', pos);
            var end = amp < 0 ? url.Length : amp;
            var hash = url.IndexOf('#', pos);
            if (hash >= 0 && hash < end)
                end = hash;

            if (end - pos >= prefix.Length &&
                url.AsSpan(pos, prefix.Length).Equals(prefix, StringComparison.Ordinal))
            {
                return string.Concat(
                    url.AsSpan(0, pos + prefix.Length),
                    newEncodedValue,
                    url.AsSpan(end));
            }

            if (amp < 0 || (hash >= 0 && hash < amp))
                break;

            pos = amp + 1;
        }

        return url;
    }

    private static void UpdateEarliestExpiry(ref DateTimeOffset? earliest, string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        var match = QueryExpireRegex().Match(url);
        if (!match.Success)
            match = PathExpireRegex().Match(url);

        if (!match.Success ||
            !long.TryParse(match.Groups[1].ValueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix))
            return;

        try
        {
            var dto = DateTimeOffset.FromUnixTimeSeconds(unix);
            if (earliest == null || dto < earliest.Value)
                earliest = dto;
        }
        catch (ArgumentOutOfRangeException)
        {
            // Ignore invalid timestamps
        }
    }

    private static (string MediaKind, string Container, string? Codecs) ParseMimeType(string mimeType)
    {
        var semi = mimeType.IndexOf(';');
        var typePart = (semi >= 0 ? mimeType[..semi] : mimeType).Trim();
        var slash = typePart.IndexOf('/');
        var mediaKind = slash > 0 ? typePart[..slash].Trim() : string.Empty;
        var container = slash > 0 && slash + 1 < typePart.Length ? typePart[(slash + 1)..].Trim() : "mp4";

        var codecsMatch = CodecsRegex().Match(mimeType);
        var codecs = codecsMatch.Success ? codecsMatch.Groups[1].Value.Trim() : null;
        if (string.IsNullOrEmpty(codecs))
            codecs = null;

        return (mediaKind, container, codecs);
    }

    private static string? FirstCodecToken(string? codecs)
    {
        if (string.IsNullOrWhiteSpace(codecs))
            return null;

        var comma = codecs.IndexOf(',');
        return (comma >= 0 ? codecs[..comma] : codecs).Trim();
    }

    private static (string? VideoCodec, string? AudioCodec) SplitMuxedCodecs(string? codecs)
    {
        if (string.IsNullOrWhiteSpace(codecs))
            return (null, null);

        var parts = codecs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1)
            return (parts[0], null);

        string? video = null;
        string? audio = null;
        foreach (var part in parts)
        {
            if (part.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("opus", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("vorbis", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("ac-3", StringComparison.OrdinalIgnoreCase) ||
                part.StartsWith("ec-3", StringComparison.OrdinalIgnoreCase))
            {
                audio ??= part;
            }
            else
            {
                video ??= part;
            }
        }

        return (video ?? parts[0], audio ?? (parts.Length > 1 ? parts[1] : null));
    }

    private static bool TryGetInt(JsonElement element, string propertyName, out int value)
    {
        value = 0;
        if (!element.TryGetProperty(propertyName, out var prop))
            return false;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value))
            return true;

        if (prop.ValueKind == JsonValueKind.String &&
            int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        return false;
    }

    private static bool TryGetLong(JsonElement element, string propertyName, out long value)
    {
        value = 0;
        if (!element.TryGetProperty(propertyName, out var prop))
            return false;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out value))
            return true;

        if (prop.ValueKind == JsonValueKind.String &&
            long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        return false;
    }

    private static bool TryGetDouble(JsonElement element, string propertyName, out double value)
    {
        value = 0;
        if (!element.TryGetProperty(propertyName, out var prop))
            return false;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out value))
            return double.IsFinite(value);

        if (prop.ValueKind == JsonValueKind.String &&
            double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return double.IsFinite(value);

        return false;
    }

    private sealed class RawFormatEntry(
        int itag,
        string baseUrl,
        string? rawSig,
        string sp,
        string mimeType,
        long bitrate,
        long? contentLength,
        int? width,
        int? height,
        int? framerate,
        string? qualityLabel,
        int? audioSampleRate,
        int? audioChannels,
        string? audioQuality,
        long? approxDurationMs,
        bool isDefaultAudio,
        string? audioLanguage,
        bool isMuxed)
    {
        public int Itag { get; } = itag;
        public string BaseUrl { get; } = baseUrl;
        public string? RawSig { get; } = rawSig;
        public string Sp { get; } = sp;
        public string MimeType { get; } = mimeType;
        public long Bitrate { get; } = bitrate;
        public long? ContentLength { get; } = contentLength;
        public int? Width { get; } = width;
        public int? Height { get; } = height;
        public int? Framerate { get; } = framerate;
        public string? QualityLabel { get; } = qualityLabel;
        public int? AudioSampleRate { get; } = audioSampleRate;
        public int? AudioChannels { get; } = audioChannels;
        public string? AudioQuality { get; } = audioQuality;
        public long? ApproxDurationMs { get; } = approxDurationMs;
        public bool IsDefaultAudio { get; } = isDefaultAudio;
        public string? AudioLanguage { get; } = audioLanguage;
        public bool IsMuxed { get; } = isMuxed;
        public string? RawN { get; set; }
        public string? CachedSolvedN { get; set; }
        public string? ResolvedUrl { get; set; }
    }
}
