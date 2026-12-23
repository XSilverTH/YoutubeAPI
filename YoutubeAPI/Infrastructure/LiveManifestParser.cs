using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using YoutubeAPI.Models.Live;

namespace YoutubeAPI.Infrastructure;

internal static partial class LiveManifestParser
{
    [GeneratedRegex(@"/itag/(\d+)(?:/|$|\?)", RegexOptions.CultureInvariant)]
    private static partial Regex PathItagRegex();

    [GeneratedRegex(@"[?&]itag=(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex QueryItagRegex();

    public static (IReadOnlyList<LiveVideoVariant> Videos, IReadOnlyList<LiveAudioVariant> Audios)
        ParseHlsMaster(string content, Uri baseUrl)
    {
        var videos = new List<LiveVideoVariant>();
        var audios = new List<LiveAudioVariant>();

        if (string.IsNullOrWhiteSpace(content))
            return (videos, audios);

        var lines = content.Split('\n');
        Dictionary<string, string>? pendingStreamInf = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrEmpty(line))
                continue;

            if (line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal))
            {
                var attrs = ParseHlsAttributes(line["#EXT-X-MEDIA:".Length..]);
                if (attrs.TryGetValue("TYPE", out var type) &&
                    string.Equals(type, "AUDIO", StringComparison.OrdinalIgnoreCase) &&
                    attrs.TryGetValue("URI", out var rawUri) &&
                    Uri.TryCreate(baseUrl, rawUri, out var resolvedUri))
                {
                    attrs.TryGetValue("GROUP-ID", out var groupId);
                    attrs.TryGetValue("NAME", out var name);
                    attrs.TryGetValue("LANGUAGE", out var lang);
                    var isDefault = attrs.TryGetValue("DEFAULT", out var def) &&
                                    string.Equals(def, "YES", StringComparison.OrdinalIgnoreCase);
                    var itag = ExtractItagFromUrl(resolvedUri.AbsoluteUri);
                    audios.Add(new LiveAudioVariant(
                        itag,
                        LiveStreamProtocol.Hls,
                        resolvedUri,
                        Bitrate: null,
                        AudioCodec: null,
                        Language: string.IsNullOrWhiteSpace(lang) ? null : lang,
                        Name: string.IsNullOrWhiteSpace(name) ? null : name,
                        IsDefault: isDefault,
                        GroupId: string.IsNullOrWhiteSpace(groupId) ? null : groupId));
                }
                continue;
            }

            if (line.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal))
            {
                pendingStreamInf = ParseHlsAttributes(line["#EXT-X-STREAM-INF:".Length..]);
                continue;
            }

            if (line.StartsWith('#'))
                continue;

            if (pendingStreamInf is not null)
            {
                var attrs = pendingStreamInf;
                pendingStreamInf = null;

                if (!Uri.TryCreate(baseUrl, line, out var variantUri))
                    continue;

                long? bitrate = attrs.TryGetValue("BANDWIDTH", out var bwStr) &&
                                long.TryParse(bwStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bw)
                    ? bw
                    : null;

                int? width = null;
                int? height = null;
                if (attrs.TryGetValue("RESOLUTION", out var resStr))
                {
                    var xIdx = resStr.IndexOf('x', StringComparison.OrdinalIgnoreCase);
                    if (xIdx > 0 &&
                        int.TryParse(resStr[..xIdx], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) &&
                        int.TryParse(resStr[(xIdx + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                    {
                        width = w;
                        height = h;
                    }
                }

                double? framerate = attrs.TryGetValue("FRAME-RATE", out var fpsStr) &&
                                    double.TryParse(fpsStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps)
                    ? fps
                    : null;

                attrs.TryGetValue("CODECS", out var codecs);
                attrs.TryGetValue("AUDIO", out var audioGroup);
                var (videoCodec, audioCodec) = SplitCodecs(codecs);
                var itag = ExtractItagFromUrl(variantUri.AbsoluteUri);
                var isMuxed = string.IsNullOrWhiteSpace(audioGroup);
                var qualityLabel = BuildQualityLabel(height, framerate);

                videos.Add(new LiveVideoVariant(
                    itag,
                    LiveStreamProtocol.Hls,
                    variantUri,
                    width,
                    height,
                    framerate,
                    bitrate,
                    qualityLabel,
                    string.IsNullOrWhiteSpace(codecs) ? null : codecs,
                    videoCodec,
                    audioCodec,
                    isMuxed,
                    string.IsNullOrWhiteSpace(audioGroup) ? null : audioGroup));
            }
        }

        return (videos, audios);
    }

    public static LiveMediaPlaylist ParseHlsMediaPlaylist(string content, Uri playlistUrl)
    {
        var segments = new List<LiveMediaSegment>();
        long mediaSequence = 0;
        var targetDuration = TimeSpan.FromSeconds(2);
        var isEnded = false;
        Uri? initSegmentUrl = null;
        var nextDiscontinuity = false;
        DateTimeOffset? nextProgramDateTime = null;
        double? pendingDurationSec = null;

        if (!string.IsNullOrWhiteSpace(content))
        {
            var lines = content.Split('\n');
            var seq = 0L;

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (string.IsNullOrEmpty(line))
                    continue;

                if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.Ordinal))
                {
                    if (long.TryParse(line["#EXT-X-MEDIA-SEQUENCE:".Length..].Trim(),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSeq))
                    {
                        mediaSequence = parsedSeq;
                        seq = parsedSeq;
                    }
                    continue;
                }

                if (line.StartsWith("#EXT-X-TARGETDURATION:", StringComparison.Ordinal))
                {
                    if (double.TryParse(line["#EXT-X-TARGETDURATION:".Length..].Trim(),
                            NumberStyles.Float, CultureInfo.InvariantCulture, out var targetSec) && targetSec > 0)
                    {
                        targetDuration = TimeSpan.FromSeconds(targetSec);
                    }
                    continue;
                }

                if (line.StartsWith("#EXT-X-ENDLIST", StringComparison.Ordinal))
                {
                    isEnded = true;
                    continue;
                }

                if (line.StartsWith("#EXT-X-DISCONTINUITY", StringComparison.Ordinal))
                {
                    nextDiscontinuity = true;
                    continue;
                }

                if (line.StartsWith("#EXT-X-PROGRAM-DATE-TIME:", StringComparison.Ordinal))
                {
                    if (DateTimeOffset.TryParse(line["#EXT-X-PROGRAM-DATE-TIME:".Length..].Trim(),
                            CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var pdt))
                    {
                        nextProgramDateTime = pdt;
                    }
                    continue;
                }

                if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
                {
                    var attrs = ParseHlsAttributes(line["#EXT-X-MAP:".Length..]);
                    if (attrs.TryGetValue("URI", out var mapUri) &&
                        Uri.TryCreate(playlistUrl, mapUri, out var resolvedMap))
                    {
                        initSegmentUrl = resolvedMap;
                    }
                    continue;
                }

                if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
                {
                    var rest = line["#EXTINF:".Length..];
                    var comma = rest.IndexOf(',');
                    var durText = comma >= 0 ? rest[..comma] : rest;
                    if (double.TryParse(durText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) && sec >= 0)
                        pendingDurationSec = sec;
                    continue;
                }

                if (line.StartsWith('#'))
                    continue;

                if (pendingDurationSec.HasValue && Uri.TryCreate(playlistUrl, line, out var segUri))
                {
                    segments.Add(new LiveMediaSegment(
                        seq++,
                        TimeSpan.FromSeconds(pendingDurationSec.Value),
                        segUri,
                        nextProgramDateTime,
                        nextDiscontinuity));
                    pendingDurationSec = null;
                    nextProgramDateTime = null;
                    nextDiscontinuity = false;
                }
            }
        }

        return new LiveMediaPlaylist(playlistUrl, mediaSequence, targetDuration, isEnded, initSegmentUrl, segments);
    }

    public static (IReadOnlyList<LiveVideoVariant> Videos, IReadOnlyList<LiveAudioVariant> Audios, TimeSpan? DvrWindow, TimeSpan? SegmentDuration)
        ParseDashMpd(string xml, Uri baseUrl)
    {
        var videos = new List<LiveVideoVariant>();
        var audios = new List<LiveAudioVariant>();
        TimeSpan? dvrWindow = null;
        TimeSpan? segmentDuration = null;

        if (string.IsNullOrWhiteSpace(xml))
            return (videos, audios, null, null);

        XDocument doc;
        try
        {
            doc = XDocument.Parse(xml);
        }
        catch (XmlException)
        {
            return (videos, audios, null, null);
        }

        var mpd = doc.Root;
        if (mpd is null)
            return (videos, audios, null, null);

        var tsbd = mpd.Attribute("timeShiftBufferDepth")?.Value;
        if (!string.IsNullOrWhiteSpace(tsbd))
        {
            try { dvrWindow = XmlConvert.ToTimeSpan(tsbd); }
            catch (FormatException) { }
        }

        var maxSeg = mpd.Attribute("maxSegmentDuration")?.Value;
        if (!string.IsNullOrWhiteSpace(maxSeg))
        {
            try { segmentDuration = XmlConvert.ToTimeSpan(maxSeg); }
            catch (FormatException) { }
        }

        foreach (var adaptation in mpd.Descendants().Where(e => e.Name.LocalName == "AdaptationSet"))
        {
            var mimeType = adaptation.Attribute("mimeType")?.Value ?? string.Empty;
            var lang = adaptation.Attribute("lang")?.Value;
            var isVideo = mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
            var isAudio = mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase);

            var adaptationBase = adaptation.Elements().FirstOrDefault(e => e.Name.LocalName == "BaseURL")?.Value;

            foreach (var rep in adaptation.Elements().Where(e => e.Name.LocalName == "Representation"))
            {
                var repMime = rep.Attribute("mimeType")?.Value ?? mimeType;
                var repIsVideo = isVideo || repMime.StartsWith("video/", StringComparison.OrdinalIgnoreCase);
                var repIsAudio = isAudio || repMime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase);
                if (!repIsVideo && !repIsAudio)
                    continue;

                var repBase = rep.Elements().FirstOrDefault(e => e.Name.LocalName == "BaseURL")?.Value ?? adaptationBase;
                if (string.IsNullOrWhiteSpace(repBase) || !Uri.TryCreate(baseUrl, repBase, out var repUri))
                    repUri = baseUrl;

                int? itag = int.TryParse(rep.Attribute("id")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedId)
                    ? parsedId
                    : ExtractItagFromUrl(repUri.AbsoluteUri);
                long? bitrate = long.TryParse(rep.Attribute("bandwidth")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bw)
                    ? bw
                    : null;
                var codecs = rep.Attribute("codecs")?.Value;

                if (repIsVideo)
                {
                    int? width = int.TryParse(rep.Attribute("width")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) ? w : null;
                    int? height = int.TryParse(rep.Attribute("height")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : null;
                    double? fps = ParseDashFrameRate(rep.Attribute("frameRate")?.Value);
                    var (videoCodec, audioCodec) = SplitCodecs(codecs);

                    videos.Add(new LiveVideoVariant(
                        itag,
                        LiveStreamProtocol.Dash,
                        repUri,
                        width,
                        height,
                        fps,
                        bitrate,
                        BuildQualityLabel(height, fps),
                        codecs,
                        videoCodec,
                        audioCodec,
                        IsMuxed: false));
                }
                else
                {
                    audios.Add(new LiveAudioVariant(
                        itag,
                        LiveStreamProtocol.Dash,
                        repUri,
                        bitrate,
                        codecs,
                        string.IsNullOrWhiteSpace(lang) ? null : lang,
                        Name: null,
                        IsDefault: string.IsNullOrWhiteSpace(lang)));
                }
            }
        }

        return (videos, audios, dvrWindow, segmentDuration);
    }

    internal static Dictionary<string, string> ParseHlsAttributes(string input)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        var len = input.Length;

        while (i < len)
        {
            while (i < len && (input[i] == ',' || char.IsWhiteSpace(input[i])))
                i++;
            if (i >= len) break;

            var keyStart = i;
            while (i < len && input[i] != '=' && input[i] != ',')
                i++;
            if (i >= len || input[i] != '=')
            {
                while (i < len && input[i] != ',') i++;
                continue;
            }

            var key = input[keyStart..i].Trim();
            i++; // skip '='
            if (i >= len) break;

            string value;
            if (input[i] == '"')
            {
                i++;
                var valStart = i;
                while (i < len && input[i] != '"')
                    i++;
                value = input[valStart..i];
                if (i < len && input[i] == '"')
                    i++;
            }
            else
            {
                var valStart = i;
                while (i < len && input[i] != ',')
                    i++;
                value = input[valStart..i].Trim();
            }

            if (!string.IsNullOrEmpty(key))
                result[key] = value;
        }

        return result;
    }

    private static int? ExtractItagFromUrl(string url)
    {
        var pathMatch = PathItagRegex().Match(url);
        if (pathMatch.Success && int.TryParse(pathMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p))
            return p;

        var queryMatch = QueryItagRegex().Match(url);
        if (queryMatch.Success && int.TryParse(queryMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q))
            return q;

        return null;
    }

    private static (string? VideoCodec, string? AudioCodec) SplitCodecs(string? codecs)
    {
        if (string.IsNullOrWhiteSpace(codecs))
            return (null, null);

        string? video = null;
        string? audio = null;
        foreach (var raw in codecs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("opus", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("ec-3", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("ac-3", StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("vorbis", StringComparison.OrdinalIgnoreCase))
            {
                audio ??= raw;
            }
            else
            {
                video ??= raw;
            }
        }

        return (video, audio);
    }

    private static string? BuildQualityLabel(int? height, double? fps)
    {
        if (!height.HasValue || height.Value <= 0)
            return null;

        if (fps.HasValue && fps.Value > 30.5)
            return string.Create(CultureInfo.InvariantCulture, $"{height.Value}p{(int)Math.Round(fps.Value)}");

        return string.Create(CultureInfo.InvariantCulture, $"{height.Value}p");
    }

    private static double? ParseDashFrameRate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var slash = raw.IndexOf('/');
        if (slash > 0 &&
            double.TryParse(raw[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var num) &&
            double.TryParse(raw[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var den) &&
            den > 0)
        {
            return num / den;
        }

        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) ? fps : null;
    }
}
