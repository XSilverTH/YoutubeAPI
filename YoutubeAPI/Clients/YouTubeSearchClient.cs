using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Search;

namespace YoutubeAPI.Clients;

public interface ISearchClient
{
    Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchRequest request,
        CancellationToken cancellationToken = default);

    Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchContinuation continuation,
        CancellationToken cancellationToken = default);

    Task<Page<SearchResult, SearchContinuation>> GetPageAsync(string query, SearchKind kind = SearchKind.All,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<SearchResult> GetResultsAsync(string query, SearchKind kind = SearchKind.All,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<SearchResult> GetResultsAsync(SearchRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetSuggestionsAsync(string query, CancellationToken cancellationToken = default);
}

/// <summary>
///     Provides operations for querying and paginating YouTube search results.
/// </summary>
public sealed class YouTubeSearchClient : ISearchClient
{
    private readonly IYouTubeSearchHandler _handler;
    private readonly IYouTubeSuggestionsHandler _suggestions;

    internal YouTubeSearchClient(IYouTubeSearchHandler handler, IYouTubeSuggestionsHandler suggestions)
    {
        _handler = handler;
        _suggestions = suggestions;
    }

    /// <summary>
    ///     Executes a search request and retrieves the first page of polymorphic search results.
    /// </summary>
    /// <param name="request">The search query and filtering parameters.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the first page of search results with an optional continuation token.</returns>
    public Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchRequest request,
        CancellationToken cancellationToken = default)
    {
        return _handler.GetPageAsync(request, cancellationToken);
    }

    /// <summary>
    ///     Retrieves the next page of search results using a continuation token.
    /// </summary>
    /// <param name="continuation">The continuation token returned from a prior search page.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the next page of search results with an optional continuation token.</returns>
    public Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchContinuation continuation,
        CancellationToken cancellationToken = default)
    {
        return _handler.GetPageAsync(continuation, cancellationToken);
    }

    /// <summary>
    ///     Retrieves the first page of search results for a query.
    /// </summary>
    public Task<Page<SearchResult, SearchContinuation>> GetPageAsync(string query, SearchKind kind = SearchKind.All,
        CancellationToken cancellationToken = default)
    {
        return _handler.GetPageAsync(new SearchRequest(query, kind), cancellationToken);
    }

    /// <summary>
    ///     Streams search results for a query.
    /// </summary>
    public IAsyncEnumerable<SearchResult> GetResultsAsync(string query, SearchKind kind = SearchKind.All,
        CancellationToken cancellationToken = default)
    {
        return GetResultsAsync(new SearchRequest(query, kind), cancellationToken);
    }

    /// <summary>
    ///     Streams results for a search request across all available pages.
    /// </summary>
    public IAsyncEnumerable<SearchResult> GetResultsAsync(SearchRequest request,
        CancellationToken cancellationToken = default)
    {
        return PageItems.Stream<SearchResult, SearchContinuation>(
            token => _handler.GetPageAsync(request, token),
            (continuation, token) => _handler.GetPageAsync(continuation, token),
            cancellationToken);
    }

    /// <summary>
    ///     Retrieves search auto-completion suggestions for the given query prefix.
    /// </summary>
    public Task<IReadOnlyList<string>> GetSuggestionsAsync(string query,
        CancellationToken cancellationToken = default)
    {
        return _suggestions.GetAsync(query, cancellationToken);
    }
}