using System.Text.Json;
using YoutubeAPI.Exceptions;

namespace YoutubeAPI.Infrastructure;

internal sealed class SuggestionsHandler(InnerTubeSession session) : IYouTubeSuggestionsHandler
{
    public async Task<IReadOnlyList<string>> GetAsync(string query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        var options = session.Options;
        var url =
            $"https://suggestqueries-clients6.youtube.com/complete/search?client=youtube&hl={Uri.EscapeDataString(options.Language)}&gl={Uri.EscapeDataString(options.Region)}&q={Uri.EscapeDataString(query)}&ds=yt&xhr=t";

        using var request = session.CreateRequest(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", InnerTubeSession.DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*");

        HttpResponseMessage response;
        try
        {
            response = await session.HttpClient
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
                $"Failed to fetch suggestions for '{query}': {InnerTubeSession.Sanitize(ex.Message)}", "suggestions",
                null, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new YouTubeRequestException($"Suggestions request failed with status {response.StatusCode}.",
                    "suggestions", response.StatusCode);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await ParseSuggestionsAsync(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<List<string>> ParseSuggestionsAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() >= 2)
            {
                var suggestionsArray = root[1];
                if (suggestionsArray.ValueKind == JsonValueKind.Array)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    return
                    [
                        .. suggestionsArray.EnumerateArray()
                            .Select(item => item.ValueKind switch
                            {
                                JsonValueKind.String => item.GetString(),
                                JsonValueKind.Array when item.GetArrayLength() > 0 &&
                                                         item[0].ValueKind == JsonValueKind.String => item[0]
                                    .GetString(),
                                _ => null
                            })
                            .Where(suggestion => !string.IsNullOrWhiteSpace(suggestion))
                            .Select(suggestion => suggestion!.Trim())
                            .Where(seen.Add)
                    ];
                }
            }
        }
        catch
        {
            // Fallback
        }

        return [];
    }
}