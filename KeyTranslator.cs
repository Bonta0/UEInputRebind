using System.Globalization;

namespace UEInputRebind;

internal static class KeyTranslator
{
    // Builds one UE-key-name -> UE-key-name map composing three steps: the physical
    // pre-rebinds (source layout key space), the source -> target layout translation
    // (same physical key position, via scancodes), and the post-rebinds (target key
    // space). Keys that end up unchanged are omitted.
    public static Dictionary<string, string> Build(CultureInfo source, CultureInfo target, Dictionary<string, string> preRebinds, Dictionary<string, string> postRebinds)
    {
        var layout = BuildLayoutTranslation(source, target);

        var result = new Dictionary<string, string>();
        foreach (var key in preRebinds.Keys.Union(layout.Keys).Union(postRebinds.Keys))
        {
            var remapped = preRebinds.GetValueOrDefault(key, key);
            remapped = layout.GetValueOrDefault(remapped, remapped);
            remapped = postRebinds.GetValueOrDefault(remapped, remapped);
            if (remapped != key)
            {
                result[key] = remapped;
            }
        }
        return result;
    }

    private static Dictionary<string, string> BuildLayoutTranslation(CultureInfo source, CultureInfo target)
    {
        var sourceMap = UnrealKeyMap.GetUnrealMap(source);
        var targetMap = UnrealKeyMap.GetUnrealMap(target);
        if (sourceMap.Count == 0 || targetMap.Count == 0)
        {
            throw new InvalidOperationException($"could not load a keyboard layout for \"{(sourceMap.Count == 0 ? source : target)}\"");
        }

        var result = new Dictionary<string, string>();
        foreach (var (scanCode, sourceName) in sourceMap)
        {
            if (targetMap.TryGetValue(scanCode, out var targetName) && sourceName != targetName && !result.ContainsKey(sourceName))
            {
                result[sourceName] = targetName;
            }
        }
        return result;
    }
}
