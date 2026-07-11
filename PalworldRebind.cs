using System.Text;
using System.Text.RegularExpressions;

namespace UEInputRebind;

// Palworld hard-codes most keybinds and ignores Input.ini, so the fix is a mod pak
// overriding the pak-shipped DefaultInput.ini (legacy action/axis mappings) and the
// DT_UIInputAction DataTable (the hard-coded UI/prompt keys).
//
// Only generates the artifact into the output folder; installing it into the game's
// pak folder is up to the user (instructions are printed).
internal partial class PalworldRebind
{
    public static void Run(Config config)
    {
        var profile = config.Palworld ?? throw new InvalidOperationException("the config has no \"Palworld\" section");

        var translation = KeyTranslator.Build(config.Source, config.Target, profile.PreTranslationRebinds, profile.PostTranslationRebinds);
        Console.WriteLine($"Palworld  —  {config.Source.Name} to {config.Target.Name}  ({translation.Count} keys remapped)");
        Console.WriteLine();

        var outputDir = Path.Combine(config.ResolvePath(config.OutputDir), "Palworld");
        Directory.CreateDirectory(outputDir);

        var gamePakPath = config.ResolvePath(profile.GamePak);
        var oodleDllPath = config.OodleDll == null ? null : config.ResolvePath(config.OodleDll);
        var usmapPath = profile.Usmap == null ? null : config.ResolvePath(profile.Usmap);
        var pakOutputPath = GenerateModPak(translation, gamePakPath, oodleDllPath, usmapPath, Path.Combine(outputDir, profile.ModPakName));

        Console.WriteLine("Install — close Palworld, then copy:");
        Console.WriteLine($"  {pakOutputPath}");
        Console.WriteLine($"    to {Path.Combine(Path.GetDirectoryName(gamePakPath)!, "~mods")}");
    }

    // The mod pak carries a key-translated Pal/Config/DefaultInput.ini (legacy
    // action/axis mappings) and the CommonUI DataTable DT_UIInputAction (the
    // hard-coded UI/prompt keys). Both are read straight from the game pak. For the
    // DataTable only the .uasset name table is edited; the unchanged .uexp is bundled
    // alongside so the pair always loads from the same pak.
    private const string DefaultInputPath = "Pal/Config/DefaultInput.ini";
    private const string UIInputActionBasePath = "Pal/Content/Pal/DataTable/UI/DT_UIInputAction";

    private static string GenerateModPak(Dictionary<string, string> translation, string gamePakPath, string? oodleDllPath, string? usmapPath, string outputPath)
    {
        if (!File.Exists(gamePakPath))
        {
            throw new FileNotFoundException($"game pak not found at \"{gamePakPath}\"");
        }

        var format = PakArchive.Probe(gamePakPath, "Pal/Config/", "DefaultInput.ini");

        var defaultInput = Encoding.UTF8.GetString(PakArchive.ExtractEntry(gamePakPath, DefaultInputPath, oodleDllPath));
        List<(string Action, string From, string To)> iniChanges = [];
        var patched = MappingKeyRegex().Replace(defaultInput, match =>
        {
            var from = match.Groups["key"].Value;
            if (!translation.TryGetValue(from, out var to))
            {
                return match.Value;
            }
            iniChanges.Add((MappingNameRegex().Match(match.Groups["prefix"].Value).Groups["name"].Value, from, to));
            return match.Groups["prefix"].Value + to;
        });
        PrintChanges($"DefaultInput.ini — {iniChanges.Count} binds", iniChanges);

        var uiInputActions = PakArchive.ExtractEntry(gamePakPath, UIInputActionBasePath + ".uasset", oodleDllPath);
        var uiInputActionsData = PakArchive.ExtractEntry(gamePakPath, UIInputActionBasePath + ".uexp", oodleDllPath);
        var (patchedUiInputActions, uiChanges) = UAssetNames.RenameNames(uiInputActions, translation);
        PrintUIInputActionChanges(usmapPath, uiInputActions, uiInputActionsData, translation, uiChanges);

        // Re-parse the result: RenameNames re-verifies every name hash and the
        // summary on read, so a clean no-op pass proves the rewrite is consistent.
        var (reparsed, _) = UAssetNames.RenameNames(patchedUiInputActions, []);
        if (!reparsed.SequenceEqual(patchedUiInputActions))
        {
            throw new InvalidDataException("patched DT_UIInputAction failed its round-trip self-check");
        }

        Dictionary<string, byte[]> entries = new()
        {
            [format.StoredDir + format.StoredFileName] = Encoding.UTF8.GetBytes(patched),
            [UIInputActionBasePath + ".uasset"] = patchedUiInputActions,
            [UIInputActionBasePath + ".uexp"] = uiInputActionsData,
        };
        PakArchive.WriteModPak(outputPath, format, entries);
        PakArchive.Probe(outputPath, format.StoredDir, format.StoredFileName); // self-check: throws if malformed
        return outputPath;
    }

    // With a .usmap available the DataTable rows can be decoded, so the change list
    // names the affected UI actions; without one it falls back to the bare keys.
    private static void PrintUIInputActionChanges(string? usmapPath, byte[] uasset, byte[] uexp, Dictionary<string, string> translation, List<(string From, string To)> keyChanges)
    {
        if (usmapPath != null)
        {
            try
            {
                var usmap = UsmapFile.Read(usmapPath);
                var names = UAssetNames.ReadNames(uasset);
                var rows = UnversionedReader.ReadDataTableRows(usmap, names, uexp, "CommonInputActionDataBase");

                List<(string Key, string To, string Action)> actions = [];
                foreach (var (rowName, row) in rows)
                {
                    if (row.GetValueOrDefault("KeyboardInputTypeInfo") is Dictionary<string, object?> info &&
                        info.GetValueOrDefault("Key") is Dictionary<string, object?> key &&
                        key.GetValueOrDefault("KeyName") is string keyName &&
                        translation.TryGetValue(keyName, out var translated))
                    {
                        actions.Add((keyName, translated, rowName));
                    }
                }

                Console.WriteLine($"DT_UIInputAction — {actions.Count} UI actions");
                var groups = actions.GroupBy(a => (a.Key, a.To)).OrderBy(g => g.Key.Key, StringComparer.Ordinal).ToList();
                var width = groups.Count == 0 ? 0 : groups.Max(g => g.Key.Key.Length + g.Key.To.Length);
                foreach (var group in groups)
                {
                    Console.WriteLine($"  {$"{group.Key.Key} → {group.Key.To}".PadRight(width + 3)}   {string.Join(", ", group.Select(a => a.Action))}");
                }
                Console.WriteLine();
                return;
            }
            catch (Exception exception)
            {
                Console.WriteLine($"  (could not decode DT_UIInputAction rows with the usmap: {exception.Message})");
            }
        }

        Console.WriteLine($"DT_UIInputAction — {keyChanges.Count} UI keys");
        Console.WriteLine("  " + string.Join(", ", keyChanges.Select(c => $"{c.From} → {c.To}")));
        Console.WriteLine();
    }

    private static void PrintChanges(string title, List<(string Action, string From, string To)> changes)
    {
        Console.WriteLine(title);
        var width = changes.Count == 0 ? 0 : Math.Min(32, changes.Max(c => c.Action.Length));
        foreach (var (action, from, to) in changes)
        {
            Console.WriteLine($"  {action.PadRight(width)}   {from} → {to}");
        }
        Console.WriteLine();
    }

    [GeneratedRegex(@"(?m)^(?<prefix>\+(?:ActionMappings|AxisMappings)=\([^)\r\n]*Key=)(?<key>[A-Za-z0-9_]+)")]
    private static partial Regex MappingKeyRegex();

    [GeneratedRegex(@"(?:Action|Axis)Name=""(?<name>[^""]+)""")]
    private static partial Regex MappingNameRegex();
}
