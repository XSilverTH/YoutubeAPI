using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

/// <summary>Reads YouTube's Hype leaderboard and sends free Hypes.</summary>
public interface IHypeClient
{
    /// <summary>Gets leaderboard shelves and previews in the order YouTube supplies them.</summary>
    /// <remarks>Sign-in is not required. YouTube determines which regional leaderboard to show.</remarks>
    Task<IReadOnlyList<HypeShelf>> GetLeaderboardAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets the full chart for a reference supplied by a leaderboard shelf.</summary>
    Task<IReadOnlyList<HypeChartEntry>> GetChartAsync(HypeChartReference chart, CancellationToken cancellationToken = default);

    /// <summary>Checks whether YouTube currently offers free Hype for this video in the signed-in session.</summary>
    /// <remarks>This does not send a Hype or reserve a use. It does not report a quota or eligibility reason.</remarks>
    Task<bool> IsFreeHypeAvailableAsync(VideoId videoId, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="IsFreeHypeAvailableAsync(VideoId, CancellationToken)"/>
    Task<bool> IsFreeHypeAvailableAsync(string videoId, CancellationToken cancellationToken = default) =>
        IsFreeHypeAvailableAsync(VideoId.Parse(videoId), cancellationToken);

    /// <summary>Sends one free Hype for this video in the signed-in session, if YouTube offers it.</summary>
    /// <remarks>
    /// A free Hype cannot be undone. An indeterminate result means YouTube may have applied it;
    /// check YouTube before attempting another Hype. Cancellation after submission can return
    /// an indeterminate result instead of throwing.
    /// If you supply your own HTTP transport, make sure it does not redirect or retry this write.
    /// </remarks>
    Task<FreeHypeResult> HypeFreeAsync(VideoId videoId, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="HypeFreeAsync(VideoId, CancellationToken)"/>
    Task<FreeHypeResult> HypeFreeAsync(string videoId, CancellationToken cancellationToken = default) =>
        HypeFreeAsync(VideoId.Parse(videoId), cancellationToken);
}
