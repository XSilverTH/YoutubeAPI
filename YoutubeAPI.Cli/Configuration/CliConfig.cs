using System.Text.Json;
using YoutubeAPI.Cli.Serialization;
namespace YoutubeAPI.Cli.Configuration;

public sealed record CliConfig
{
    public string? Cookies { get; init; }
    public string? Hl { get; init; }
    public string? Gl { get; init; }
    public string? Format { get; init; }
    public bool? Pretty { get; init; }
    public string? FfmpegPath { get; init; }

    public static string GetPath()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string root;
        if (!OperatingSystem.IsWindows() && !string.IsNullOrEmpty(xdg) && Path.IsPathFullyQualified(xdg))
            root = xdg;
        else if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetEnvironmentVariable("APPDATA");
            root = !string.IsNullOrEmpty(appData) && Path.IsPathFullyQualified(appData)
                ? appData
                : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }
        else
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(root, "ytapi", "config.json");
    }

    public static CliConfig Load(string? path = null)
    {
        path ??= GetPath();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), CliJsonContext.Default.CliConfig) ?? new CliConfig();
        }
        catch (FileNotFoundException) { return new CliConfig(); }
        catch (DirectoryNotFoundException) { return new CliConfig(); }
        catch (JsonException ex)
        {
            throw new FormatException($"Could not parse config file '{path}': {ex.Message}", ex);
        }
    }

    public void Save(string? path = null)
    {
        path ??= GetPath();
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = File.Create(temporary))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                JsonSerializer.Serialize(writer, this, CliJsonContext.Default.CliConfig);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
