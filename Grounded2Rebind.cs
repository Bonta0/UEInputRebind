namespace UEInputRebind;

// Generates the Removed*/Added* keybind override lines Grounded 2 persists in its
// user settings, from the game's DefaultInput.ini and FModel JSON exports of its
// Enhanced Input assets. Binds whose key is unchanged by the translation are skipped.
internal class Grounded2Rebind
{
    public static void Run(Config config)
    {
        var profile = config.Grounded2 ?? throw new InvalidOperationException("the config has no \"Grounded2\" section");

        var translation = KeyTranslator.Build(config.Source, config.Target, profile.PreTranslationRebinds, profile.PostTranslationRebinds);
        Console.WriteLine($"Grounded 2  —  {config.Source.Name} to {config.Target.Name}  ({translation.Count} keys remapped)");
        Console.WriteLine();

        IEnumerable<UnrealInputConfig.InputMapping> inputs = UnrealInputConfig.GetIniConfigInputs(config.ResolvePath(profile.DefaultInputIni));
        if (profile.InputMappingContextsDir != null && profile.InputActionsDir != null)
        {
            inputs = inputs.Concat(UnrealInputConfig.GetMappingContextsInputs(
                config.ResolvePath(profile.InputMappingContextsDir),
                config.ResolvePath(profile.InputActionsDir)));
        }

        List<string> binds = [];
        List<(string Action, string From, string To)> changes = [];
        foreach (var input in inputs)
        {
            if (input.Key == "None" || input.Key.StartsWith("Gamepad_") || input.Key.StartsWith("Mouse") || input.Key.EndsWith("MouseButton"))
            {
                continue;
            }
            if (!translation.TryGetValue(input.Key, out var remappedKey))
            {
                continue;
            }
            changes.Add((input.Name, input.Key, remappedKey));

            if (input.IsAxis)
            {
                var commonParameters = $@"AxisName=""{input.Name}"",Scale={(input.Modifiers.Negate ? "-" : "")}1.000000,";
                binds.Add(@$"{(input.IsEnhanced ? "RemovedEnhancedInputAxisKeyBinds" : "RemovedAxisKeyBinds")}=({commonParameters}Key={input.Key})");
                binds.Add(@$"{(input.IsEnhanced ? "AddedEnhancedInputAxisKeyBinds" : "AddedAxisKeyBinds")}=({commonParameters}Key={remappedKey})");
            }
            else
            {
                var commonParameters = $@"ActionName=""{input.Name}"",bShift={(input.Modifiers.Shift ? "True" : "False")},bCtrl={(input.Modifiers.Ctrl ? "True" : "False")},bAlt={(input.Modifiers.Alt ? "True" : "False")},bCmd={(input.Modifiers.Cmd ? "True" : "False")},";
                binds.Add(@$"{(input.IsEnhanced ? "RemovedEnhancedInputActionKeyBinds" : "RemovedActionKeyBinds")}=({commonParameters}Key={input.Key})");
                binds.Add(@$"{(input.IsEnhanced ? "AddedEnhancedInputActionKeyBinds" : "AddedActionKeyBinds")}=({commonParameters}Key={remappedKey})");
            }
        }

        var lines = binds.Distinct().ToList();
        var outputDir = Path.Combine(config.ResolvePath(config.OutputDir), "Grounded2");
        Directory.CreateDirectory(outputDir);
        var outputPath = Path.Combine(outputDir, "KeyBinds.txt");
        File.WriteAllText(outputPath, string.Join("\n", lines));

        changes = changes.Distinct().ToList();
        var width = changes.Count == 0 ? 0 : Math.Min(32, changes.Max(c => c.Action.Length));
        Console.WriteLine($"{changes.Count} binds remapped:");
        foreach (var (action, from, to) in changes)
        {
            Console.WriteLine($"  {action.PadRight(width)}   {from} → {to}");
        }
        Console.WriteLine();
        Console.WriteLine($"Wrote {lines.Count} override lines to {outputPath}");
        Console.WriteLine("Paste them into Grounded 2's user Input.ini (under [/Script/Engine.InputSettings]).");
    }
}
