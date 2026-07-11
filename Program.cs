using System.Text.RegularExpressions;

namespace UEInputRebind;

internal class Program
{
    private const string Usage = """
        UEInputRebind - rebinds Unreal Engine games' default keybinds to your keyboard layout

        usage:
          UEInputRebind grounded2 [config]           generate keybind override lines for Grounded 2
          UEInputRebind palworld [config]            generate a DefaultInput.ini + DT_UIInputAction mod pak for Palworld
          UEInputRebind pak-scan <file.pak> [regex]  list UE pak (v11) entries matching a regex
          UEInputRebind pak-extract <file.pak> <entry> [out]  extract a pak entry (Zlib/Oodle)

        The config path defaults to "config.json" in the working directory, then next to
        the executable. Start by copying config.example.json.
        """;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        try
        {
            switch (args.FirstOrDefault())
            {
                case "grounded2":
                    Grounded2Rebind.Run(Config.Load(args.ElementAtOrDefault(1)));
                    return 0;
                case "palworld":
                    PalworldRebind.Run(Config.Load(args.ElementAtOrDefault(1)));
                    return 0;
                case "pak-scan" when args.Length >= 2:
                    PakScan(args[1], args.ElementAtOrDefault(2) ?? ".");
                    return 0;
                case "pak-extract" when args.Length >= 3:
                    PakExtract(args[1], args[2], args.ElementAtOrDefault(3));
                    return 0;
                default:
                    Console.WriteLine(Usage);
                    return 1;
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"error: {exception.Message}");
            return 2;
        }
    }

    private static void PakExtract(string pakPath, string entryPath, string? outputPath)
    {
        string? oodleDll = null;
        try
        {
            var config = Config.Load(null);
            oodleDll = config.OodleDll == null ? null : config.ResolvePath(config.OodleDll);
        }
        catch (FileNotFoundException)
        {
            // no config: rely on finding the dll near the pak
        }

        var data = PakArchive.ExtractEntry(pakPath, entryPath, oodleDll);
        outputPath ??= Path.Combine("Out", "Extracted", entryPath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllBytes(outputPath, data);
        Console.WriteLine($"[extract] {data.Length} bytes written to {outputPath}");
    }

    private static void PakScan(string pakPath, string pattern)
    {
        var regex = new Regex(pattern, RegexOptions.IgnoreCase);
        var total = 0;
        List<string> matches = [];
        foreach (var path in PakArchive.ListPaths(pakPath))
        {
            total++;
            if (regex.IsMatch(path))
            {
                matches.Add(path);
            }
        }

        matches.Sort();
        Console.WriteLine(string.Join("\n", matches));
        Console.WriteLine($"[scan] {matches.Count} of {total} entries match \"{pattern}\"");
    }
}
