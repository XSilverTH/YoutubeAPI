using System.Text.Json;
using YoutubeAPI.Exceptions;

namespace YoutubeAPI.Infrastructure;

internal sealed partial class InnerTubeSession
{
    internal Task<JsonDocument> PostHypeMutationAsync(
        string paramsValue,
        string clickTrackingParams,
        Action onDispatch,
        CancellationToken cancellationToken)
    {
        return SendInnerTubePostAsync(
            "pdg/get_pdg_buy_flow",
            writer => writer.WriteString("params", paramsValue),
            null,
            null,
            async (response, ct) =>
            {
                try
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
                    try
                    {
                        CheckResponseAlerts(document.RootElement, "pdg/get_pdg_buy_flow");
                        return document;
                    }
                    catch
                    {
                        document.Dispose();
                        throw;
                    }
                }
                catch (YouTubeException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new YouTubeProtocolException("Failed to parse the free Hype response.", ex);
                }
            },
            cancellationToken,
            clickTrackingParams,
            gzip: true,
            forbidRedirects: true,
            onDispatch: onDispatch);
    }
}
