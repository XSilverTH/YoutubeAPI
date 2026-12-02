using System.CommandLine;
using System.CommandLine.Parsing;
using YoutubeAPI.Cli.Configuration;

namespace YoutubeAPI.Cli.Options;

public sealed record GlobalOptions(
    string? CookiesPath, string Language, string Region, int AuthUser, string? PageId,
    string? VisitorData, string? RolloutToken, string? ProofOfOriginToken, string Format,
    bool Pretty, bool Yes, bool Quiet, bool NoInteractive, bool NoColor)
{
    public static OptionDefinitions CreateDefinitions()
    {
        static Option<T> Make<T>(string name, string description, bool hidden = false)
            => new(name) { Description = description, Hidden = hidden, Recursive = true };
        var text = Make<bool>("--text", "Human-readable output.");
        text.Aliases.Add("--table");
        var yes = Make<bool>("--yes", "Skip confirmation prompts.");
        yes.Aliases.Add("-y");
        var quiet = Make<bool>("--quiet", "Suppress status output.");
        quiet.Aliases.Add("-q");
        return new OptionDefinitions(
            Make<string?>("--cookies", "Path to Netscape-formatted cookie file."),
            new Option<string>("--hl") { Description = "Language code.", DefaultValueFactory = _ => "en", Recursive = true },
            new Option<string>("--gl") { Description = "Region/country code.", DefaultValueFactory = _ => "US", Recursive = true },
            Make<int>("--auth-user", "", true), Make<string?>("--page-id", "", true),
            Make<string?>("--visitor-data", "", true), Make<string?>("--rollout-token", "", true),
            Make<string?>("--po-token", "", true),
            Make<string>("--format", "Output format: auto, text, json, or ndjson."),
            Make<bool>("--pretty", "Indent JSON output."), Make<bool>("--json", "Output JSON."),
            Make<bool>("--ndjson", "Output newline-delimited JSON."), text,
            yes, quiet, Make<bool>("--no-interactive", "Disable prompts and spinners."));
    }
}

public sealed record OptionDefinitions(
    Option<string?> Cookies, Option<string> Hl, Option<string> Gl, Option<int> AuthUser,
    Option<string?> PageId, Option<string?> VisitorData, Option<string?> RolloutToken,
    Option<string?> PoToken, Option<string> Format, Option<bool> Pretty,
    Option<bool> Json, Option<bool> Ndjson, Option<bool> Text,
    Option<bool> Yes, Option<bool> Quiet, Option<bool> NoInteractive)
{
    public void AddToCommand(Command command)
    {
        command.Options.Add(Cookies); command.Options.Add(Hl); command.Options.Add(Gl);
        command.Options.Add(AuthUser); command.Options.Add(PageId); command.Options.Add(VisitorData);
        command.Options.Add(RolloutToken); command.Options.Add(PoToken); command.Options.Add(Format);
        command.Options.Add(Pretty); command.Options.Add(Json); command.Options.Add(Ndjson);
        command.Options.Add(Text); command.Options.Add(Yes);
        command.Options.Add(Quiet); command.Options.Add(NoInteractive);
    }

    public string GetErrorFormat(ParseResult result)
    {
        CliConfig config;
        try { config = CliConfig.Load(); }
        catch (Exception error) when (error is FormatException or IOException or UnauthorizedAccessException)
        {
            config = new CliConfig();
        }

        try { return ResolveFormat(GetPreferredFormat(result, config)); }
        catch (ArgumentException) { return ResolveFormat("auto"); }
    }

    public GlobalOptions Parse(ParseResult result) => Parse(result, CliConfig.Load());

    public string GetPreferredFormat(ParseResult result, CliConfig config)
    {
        var explicitFormat = result.GetResult(Format) is { Implicit: false };
        var json = result.GetResult(Json) is { Implicit: false };
        var ndjson = result.GetResult(Ndjson) is { Implicit: false };
        var text = result.GetResult(Text) is { Implicit: false };
        if ((json && ndjson) || (json && text) || (ndjson && text))
            throw new ArgumentException("--json, --ndjson, and --text are mutually exclusive.");
        if (explicitFormat && (json || ndjson || text))
            throw new ArgumentException("--format cannot be combined with --json, --ndjson, --text, or --table.");

        var value = json ? "json" : ndjson ? "ndjson" : text ? "text"
            : explicitFormat ? result.GetValue(Format) ?? "auto"
            : Environment.GetEnvironmentVariable("YT_FORMAT") ?? config.Format ?? "auto";
        var normalized = value.ToLowerInvariant();
        return normalized switch
        {
            "auto" => "auto",
            "table" or "text" => "text",
            "json" or "ndjson" => normalized,
            _ => throw new ArgumentException($"Invalid format '{value}'. Valid formats are auto, text, json, ndjson.")
        };
    }

    public GlobalOptions Parse(ParseResult result, CliConfig config)
    {
        string? Value(Option<string?> option, string? env, string? configured)
        {
            var parsed = result.GetResult(option);
            if (parsed is not null && !parsed.Implicit) return result.GetValue(option);
            var environment = env is null ? null : Environment.GetEnvironmentVariable(env);
            return !string.IsNullOrEmpty(environment) ? environment : configured;
        }
        string Pick(Option<string> option, string? env, string? configured, string fallback)
        {
            var parsed = result.GetResult(option);
            if (parsed is not null && !parsed.Implicit) return result.GetValue(option) ?? fallback;
            return !string.IsNullOrEmpty(env) ? env : configured ?? fallback;
        }
        var cookies = Value(Cookies, "YT_COOKIES", config.Cookies);
        var hl = Pick(Hl, Environment.GetEnvironmentVariable("YT_HL"), config.Hl, "en");
        var gl = Pick(Gl, Environment.GetEnvironmentVariable("YT_GL"), config.Gl, "US");
        var format = ResolveFormat(GetPreferredFormat(result, config));
        var prettyResult = result.GetResult(Pretty);
        bool pretty;
        if (prettyResult is not null && !prettyResult.Implicit) pretty = result.GetValue(Pretty);
        else
            pretty = config.Pretty ?? false;
        var authUser = 0;
        var authResult = result.GetResult(AuthUser);
        if (authResult is not null && !authResult.Implicit)
            authUser = result.GetValue(AuthUser);
        else if (Environment.GetEnvironmentVariable("YT_AUTH_USER") is { } env &&
            !int.TryParse(env, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out authUser))
            throw new ArgumentException("Invalid YT_AUTH_USER value; expected an integer.");
        string? Advanced(Option<string?> option, string name)
        {
            var parsed = result.GetResult(option);
            return parsed is not null && !parsed.Implicit ? result.GetValue(option) : Environment.GetEnvironmentVariable(name);
        }
        return new GlobalOptions(cookies, hl, gl, authUser, Advanced(PageId, "YT_PAGE_ID"),
            Advanced(VisitorData, "YT_VISITOR_DATA"), Advanced(RolloutToken, "YT_ROLLOUT_TOKEN"),
            Advanced(PoToken, "YT_PO_TOKEN"), format, pretty, result.GetValue(Yes), result.GetValue(Quiet),
            result.GetValue(NoInteractive), Environment.GetEnvironmentVariable("NO_COLOR") is not null);
    }

    private static string ResolveFormat(string preferred) =>
        preferred == "auto" ? (Console.IsOutputRedirected ? "json" : "text") : preferred;
}

