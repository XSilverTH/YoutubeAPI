using System.Runtime.CompilerServices;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Infrastructure;

internal static class PageItems
{
    internal static async IAsyncEnumerable<TItem> Stream<TItem, TContinuation>(
        Func<CancellationToken, Task<Page<TItem, TContinuation>>> first,
        Func<TContinuation, CancellationToken, Task<Page<TItem, TContinuation>>> next,
        [EnumeratorCancellation] CancellationToken cancellationToken)
        where TContinuation : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await first(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            foreach (var item in page.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }

            if (page.Next is not { } continuation)
                yield break;

            cancellationToken.ThrowIfCancellationRequested();
            page = await next(continuation, cancellationToken).ConfigureAwait(false);
        }
    }
}
