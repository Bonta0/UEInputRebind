namespace UEInputRebind;

internal class Program
{
    private const string DefaultInputConfigPath = @"F:\Sources\UEModding\G2EA\Output\Exports\Augusta\Config\DefaultInput.ini";
    private const string InputMappingContextsJsonsDir = @"F:\Sources\UEModding\G2EA\Output\Exports\Augusta\Content\_Augusta\Inputs\InputMappingContexts";
    private const string InputActionsJsonsDir = @"F:\Sources\UEModding\G2EA\Output\Exports\Augusta\Content\_Augusta\Inputs\InputActions";

    private static readonly Dictionary<string, string> ESDFRebindMap = new()
    {
        { "Q", "W" },
        { "W", "E" },
        { "E", "R" },
        { "R", "Q" },

        { "A", "S" },
        { "S", "D" },
        { "D", "F" },
        { "F", "A" },
    };

    private static readonly Dictionary<string, string> PersonalRebindMap = new()
    {
        { "Comma", "A" },
        { "A", "T" },
        { "T", "Y" },
        { "Y", "Comma" },

        { "G", "J" },
        { "J", "Multiply" },
        // Manually remap *some* R binds to the now freed G

        { "LeftAlt", "Q" },
        { "Q", "<" },
        // LeftAlt is now free, remap swim down to Q and move voice chat to Exclamation
    };

    [STAThread]
    static void Main()
    {
        var srcVscToUe = UnrealKeyMap.GetUnrealMap(new("en-US"));
        var destVscToUe = UnrealKeyMap.GetUnrealMap(new("fr-FR"));

        var defaultInputs = UnrealInputConfig.GetIniConfigInputs(DefaultInputConfigPath);
        var enhancedInputs = UnrealInputConfig.GetMappingContextsInputs(InputMappingContextsJsonsDir, InputActionsJsonsDir);

        List<string> binds = [];
        foreach (var input in defaultInputs.Concat(enhancedInputs))
        {
            if (input.Key == "None" || input.Key.StartsWith("Gamepad_") || input.Key.StartsWith("Mouse") || input.Key.EndsWith("MouseButton"))
            {
                continue;
            }

            var remappedInput = input.Key;
            if (ESDFRebindMap.TryGetValue(remappedInput, out var esdfKey))
            {
                remappedInput = esdfKey;
            }

            var kkonaKey = srcVscToUe.First(x => x.Value == remappedInput);
            var localizedKey = destVscToUe.First(x => x.Key == kkonaKey.Key);

            var remappedKey = localizedKey.Value;
            if (PersonalRebindMap.TryGetValue(remappedKey, out var personalKey))
            {
                remappedKey = personalKey;
            }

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

        Console.WriteLine(string.Join("\n", binds.Distinct()));
        Clipboard.SetText(string.Join("\n", binds.Distinct()));
    }
}
