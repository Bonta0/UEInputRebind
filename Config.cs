using System.Globalization;
using System.Text.Json;

namespace UEInputRebind;

// Loaded from config.json (see config.example.json). Relative paths are resolved
// against the config file's directory and environment variables are expanded.
internal class Config
{
    public string SourceCulture { get; set; } = "en-US";
    public string? TargetCulture { get; set; }
    public string OutputDir { get; set; } = "Out";
    // Optional: oo2core_*_win64.dll used to decompress Oodle pak entries when the
    // game does not ship one (FModel keeps a copy in its .data folder)
    public string? OodleDll { get; set; }
    public Grounded2Config? Grounded2 { get; set; }
    public PalworldConfig? Palworld { get; set; }

    public CultureInfo Source => new(SourceCulture);
    public CultureInfo Target => new(TargetCulture ?? InputLanguage.CurrentInputLanguage.Culture.Name);

    private string baseDir = "";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Config Load(string? path)
    {
        path ??= File.Exists("config.json") ? "config.json" : Path.Combine(AppContext.BaseDirectory, "config.json");
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"config not found at \"{path}\" — copy config.example.json to config.json and adjust the paths");
        }

        var config = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"\"{path}\" does not contain a config object");
        config.baseDir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return config;
    }

    public string ResolvePath(string path)
    {
        return Path.GetFullPath(Path.Combine(baseDir, Environment.ExpandEnvironmentVariables(path)));
    }
}

internal class RebindConfig
{
    // Physical rebinds applied before the layout translation, in source-layout key
    // names (e.g. WASD -> ESDF), and rebinds applied after it, in target-layout names.
    public Dictionary<string, string> PreTranslationRebinds { get; set; } = [];
    public Dictionary<string, string> PostTranslationRebinds { get; set; } = [];
}

internal class Grounded2Config : RebindConfig
{
    public required string DefaultInputIni { get; set; }
    public string? InputMappingContextsDir { get; set; }
    public string? InputActionsDir { get; set; }
}

internal class PalworldConfig : RebindConfig
{
    public string GamePak { get; set; } = @"C:\Program Files (x86)\Steam\steamapps\common\Palworld\Pal\Content\Paks\Pal-Windows.pak";
    public string ModPakName { get; set; } = "InputRebind_P.pak";
    // Optional .usmap reflection dump; when present the UI keybind changes are
    // reported per action instead of per key
    public string? Usmap { get; set; }
}
