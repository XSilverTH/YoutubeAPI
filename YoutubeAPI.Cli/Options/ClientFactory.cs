
namespace YoutubeAPI.Cli.Options;

public static class ClientFactory
{
    public static YouTubeClient Create(GlobalOptions options)
    {
        YouTubeCookieAuthentication? auth = null;
        if (!string.IsNullOrWhiteSpace(options.CookiesPath))
        {
            if (!File.Exists(options.CookiesPath))
                throw new ArgumentException($"Cookie file not found: {options.CookiesPath}");
            using var stream = File.OpenRead(options.CookiesPath);
            auth = YouTubeCookieAuthentication.FromNetscape(stream);
        }
        return new YouTubeClient(new YouTubeClientOptions
        {
            Language = options.Language,
            Region = options.Region,
            Authentication = auth,
            InnerTube = new InnerTubeOptions
            {
                VisitorData = options.VisitorData,
                RolloutToken = options.RolloutToken,
                ProofOfOriginToken = options.ProofOfOriginToken,
                AuthUser = options.AuthUser,
                PageId = options.PageId
            }
        });
    }
}
