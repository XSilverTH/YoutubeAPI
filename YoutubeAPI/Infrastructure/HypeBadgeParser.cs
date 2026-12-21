using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Models.Hype;

namespace YoutubeAPI.Infrastructure;

internal static class HypeBadgeParser
{
    public static HypeBadge? ParsePreview(JsonElement element)
    {
        var badges = element.GetPropertyOrDefault("badges");
        if (badges.ValueKind != JsonValueKind.Array) return null;
        foreach (var badge in badges.EnumerateArray())
        {
            var renderer = badge.GetPropertyOrDefault("metadataBadgeRenderer");
            if (GetString(renderer.GetPropertyOrDefault("icon").GetPropertyOrDefault("iconType")) != "STAR_SHOOTING")
                continue;
            return ParseLabel(renderer.GetText("label"));
        }
        return null;
    }

    public static HypeBadge? ParseLockup(JsonElement lockup)
    {
        var rows = lockup.GetPropertyOrDefault("metadata").GetPropertyOrDefault("lockupMetadataViewModel")
            .GetPropertyOrDefault("metadata").GetPropertyOrDefault("contentMetadataViewModel")
            .GetPropertyOrDefault("metadataRows");
        if (rows.ValueKind != JsonValueKind.Array) return null;
        foreach (var row in rows.EnumerateArray())
        {
            var badges = row.GetPropertyOrDefault("badges");
            if (badges.ValueKind != JsonValueKind.Array) continue;
            foreach (var badge in badges.EnumerateArray())
            {
                var view = badge.GetPropertyOrDefault("badgeViewModel");
                if (GetString(view.GetPropertyOrDefault("iconName")) != "STAR_SHOOTING") continue;
                return ParseLabel(view.GetText("badgeText"));
            }
        }
        return null;
    }

    private static string? GetString(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static HypeBadge? ParseLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        int? rank = null;
        const string suffix = " hyped";
        if (label.StartsWith('#') && label.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(label.AsSpan(1, label.Length - suffix.Length - 1), NumberStyles.None,
                CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            rank = parsed;
        return new HypeBadge(label, rank);
    }
}
