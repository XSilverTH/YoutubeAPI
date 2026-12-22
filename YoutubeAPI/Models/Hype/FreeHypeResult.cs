namespace YoutubeAPI.Models.Hype;

/// <summary>The outcome known for a free Hype request.</summary>
public enum FreeHypeStatus
{
    Unavailable,
    Confirmed,
    Indeterminate
}

/// <summary>The result of checking or submitting a free Hype action.</summary>
public sealed record FreeHypeResult(
    FreeHypeStatus Status,
    string? ConfirmationText = null,
    string? RemainingAllowanceText = null);
