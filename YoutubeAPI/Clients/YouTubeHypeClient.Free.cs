using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

internal sealed partial class YouTubeHypeClient
{
    public async Task<bool> IsFreeHypeAvailableAsync(
        VideoId videoId,
        CancellationToken cancellationToken = default)
    {
        return await DiscoverFreeHypeAsync(videoId, cancellationToken).ConfigureAwait(false) is not null;
    }

    public async Task<FreeHypeResult> HypeFreeAsync(
        VideoId videoId,
        CancellationToken cancellationToken = default)
    {
        if (await DiscoverFreeHypeAsync(videoId, cancellationToken).ConfigureAwait(false) is not { } action)
            return new FreeHypeResult(FreeHypeStatus.Unavailable);

        var dispatched = false;
        try
        {
            using var response = await session.PostHypeMutationAsync(action.Parameters, action.ClickTracking,
                    () => dispatched = true, cancellationToken)
                .ConfigureAwait(false);
            return TryParseCompletion(response.RootElement, out var confirmation, out var remaining)
                ? new FreeHypeResult(FreeHypeStatus.Confirmed, confirmation, remaining)
                : new FreeHypeResult(FreeHypeStatus.Indeterminate);
        }
        catch (Exception ex) when (dispatched && ex is YouTubeException or OperationCanceledException)
        {
            return new FreeHypeResult(FreeHypeStatus.Indeterminate);
        }
        finally
        {
            if (dispatched)
                session.InvalidateVideoNextCache(videoId);
        }
    }

    private async Task<(string Parameters, string ClickTracking)?> DiscoverFreeHypeAsync(
        VideoId videoId, CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();
        session.EnsureAuthenticated();
        using var next = await session.GetFreshVideoNextDocumentAsync(videoId, cancellationToken)
            .ConfigureAwait(false);
        if (InnerTubeSession.HasExplicitLoggedOut(next.RootElement))
        {
            session.InvalidateProfile();
            throw new AuthenticationExpiredException("YouTube did not recognize the signed-in session.");
        }
        return TryFindFreeHypeAction(next.RootElement, out var parameters, out var tracking)
            ? (parameters, tracking)
            : null;
    }

    internal static bool TryFindFreeHypeAction(JsonElement root, out string actionParams, out string clickTracking)
    {
        actionParams = string.Empty;
        clickTracking = string.Empty;
        if (!TryPath(root, out var contents, "contents", "twoColumnWatchNextResults", "results", "results", "contents") ||
            contents.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var node in contents.EnumerateArray())
        {
            if (!TryPath(node, out var items, "videoPrimaryInfoRenderer", "videoActions", "menuRenderer", "items") ||
                items.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var item in items.EnumerateArray())
            {
                if (!TryPath(item, out var renderer, "menuServiceItemRenderer") ||
                    !TryPath(renderer, out var iconType, "icon", "iconType") ||
                    iconType.ValueKind != JsonValueKind.String || iconType.GetString() != "STAR_SHOOTING" ||
                    !TryPath(renderer, out var endpoint, "serviceEndpoint"))
                    continue;

                if (!TryPath(endpoint, out var metadata, "commandMetadata", "webCommandMetadata") ||
                    !TryPath(metadata, out var sendPost, "sendPost") || sendPost.ValueKind != JsonValueKind.True ||
                    !TryPath(metadata, out var apiUrl, "apiUrl") || apiUrl.ValueKind != JsonValueKind.String ||
                    apiUrl.GetString() != "/youtubei/v1/pdg/get_pdg_buy_flow" ||
                    !TryPath(endpoint, out var paramsElement, "getPdgBuyFlowCommand", "params") ||
                    paramsElement.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(paramsElement.GetString()) ||
                    !TryPath(endpoint, out var trackingElement, "clickTrackingParams") ||
                    trackingElement.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(trackingElement.GetString()))
                    continue;

                actionParams = paramsElement.GetString()!;
                clickTracking = trackingElement.GetString()!;
                return true;
            }
        }
        return false;
    }

    internal static bool TryParseCompletion(JsonElement root, out string? confirmation, out string? remaining)
    {
        confirmation = null;
        remaining = null;
        if (!TryPath(root, out var commands, "command", "commandExecutorCommand", "commands") ||
            commands.ValueKind != JsonValueKind.Array)
            return false;

        var freeEngagement = false;
        JsonElement completionPanel = default;
        foreach (var command in commands.EnumerateArray())
        {
            if (TryPath(command, out var engagementType, "engagementType") &&
                engagementType.ValueKind == JsonValueKind.String && engagementType.GetString() == "ENGAGEMENT_TYPE_VIDEO_HYPE" &&
                TryPath(command, out var ids, "ids") && ids.ValueKind == JsonValueKind.Array &&
                ids.EnumerateArray().Any(id => TryPath(id, out var kind, "videoHypeId", "hypeType") &&
                    kind.ValueKind == JsonValueKind.String && kind.GetString() == "HYPE_TYPE_FREE"))
                freeEngagement = true;

            if (TryPath(command, out var endpoint, "showEngagementPanelEndpoint") &&
                endpoint.GetPropertyOrDefault("panelIdentifier") is { ValueKind: JsonValueKind.String } panelId &&
                panelId.ValueEquals("hype-buy-flow-panel-id") &&
                TryPath(endpoint, out var panel, "engagementPanel", "engagementPanelSectionListRenderer",
                    "content", "hypeBuyFlowViewModel") && panel.ValueKind == JsonValueKind.Object)
                completionPanel = panel;
        }

        var hasHypePoints = TryPath(root, out var mutations, "frameworkUpdates", "entityBatchUpdate", "mutations") &&
            mutations.ValueKind == JsonValueKind.Array && mutations.EnumerateArray().Any(mutation =>
                TryPath(mutation, out var points, "payload", "hypePointsEntity") && points.ValueKind == JsonValueKind.Object);
        if (!freeEngagement || completionPanel.ValueKind != JsonValueKind.Object || !hasHypePoints)
            return false;

        if (TryPath(completionPanel, out var text, "subtitle", "content") && text.ValueKind == JsonValueKind.String)
            confirmation = text.GetString();
        if (TryPath(completionPanel, out text, "footer", "hypeBuyFlowFooterViewModel", "belowButtonText", "content") &&
            text.ValueKind == JsonValueKind.String)
            remaining = text.GetString();
        return true;
    }

    private static bool TryPath(JsonElement element, out JsonElement value, params string[] path)
    {
        value = element;
        foreach (var property in path)
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(property, out value))
                return false;
        }
        return true;
    }
}
