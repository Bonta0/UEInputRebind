using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace UEInputRebind;

internal partial class UnrealInputConfig
{
    public static List<InputMapping> GetIniConfigInputs(string inputConfigPath)
    {
        var inputConfigContent = File.ReadAllText(inputConfigPath);

        var results = new List<InputMapping>();
        foreach (var inputConfig in inputConfigContent.Replace("\r", "").Split("\n"))
        {
            var match = MappingRegex().Match(inputConfig);
            if (!match.Success)
            {
                continue;
            }

            var type = match.Groups["type"];
            var key = match.Groups["key"];

            if (type.Value == "AxisMappings")
            {
                var axisNameMatch = AxisNameRegex().Match(inputConfig);

                var mapping = new InputMapping
                {
                    Name = axisNameMatch.Groups["value"].Value,
                    Key = key.Value,
                    IsAxis = true,
                    IsEnhanced = false,
                };

                var scaleMatch = ScaleRegex().Match(inputConfig);
                if (scaleMatch.Success && scaleMatch.Groups["value"].Value.Substring(0, 1) == "-")
                {
                    mapping.Modifiers.Negate = true;
                }

                results.Add(mapping);
            }
            else if (type.Value == "ActionMappings")
            {
                var actionNameMatch = ActionNameRegex().Match(inputConfig);

                var mapping = new InputMapping
                {
                    Name = actionNameMatch.Groups["value"].Value,
                    Key = key.Value,
                    IsAxis = false,
                    IsEnhanced = false,
                };

                var shift = ShiftRegex().Match(inputConfig);
                if (shift.Success && shift.Groups["value"].Value == "True")
                {
                    mapping.Modifiers.Shift = true;
                }

                var ctrl = CtrlRegex().Match(inputConfig);
                if (ctrl.Success && ctrl.Groups["value"].Value == "True")
                {
                    mapping.Modifiers.Ctrl = true;
                }

                var alt = AltRegex().Match(inputConfig);
                if (alt.Success && alt.Groups["value"].Value == "True")
                {
                    mapping.Modifiers.Alt = true;
                }

                var cmd = CmdRegex().Match(inputConfig);
                if (cmd.Success && cmd.Groups["value"].Value == "True")
                {
                    mapping.Modifiers.Cmd = true;
                }

                results.Add(mapping);
            }
        }

        return results;
    }

    public static List<InputMapping> GetMappingContextsInputs(string contextsDir, string actionsDir)
    {
        var jsonActions = new List<JsonArray>();
        foreach (var file in Directory.GetFiles(actionsDir, "*.json"))
        {
            var jsonContent = File.ReadAllText(file);
            var jsonNode = JsonNode.Parse(jsonContent);
            if (jsonNode is not JsonArray actions)
            {
                continue;
            }

            jsonActions.Add(actions);
        }

        var results = new List<InputMapping>();
        foreach (var file in Directory.GetFiles(contextsDir, "*.json"))
        {
            var jsonContent = File.ReadAllText(file);
            var jsonNode = JsonNode.Parse(jsonContent);
            if (jsonNode is not JsonArray mappingContexts)
            {
                continue;
            }

            foreach (var mappingNode in mappingContexts)
            {
                if (mappingNode is not JsonObject mappingContext ||
                    !mappingContext.TryGetPropertyValue("Type", out var type) ||
                    type?.ToString() != "InputMappingContext")
                {
                    continue;
                }

                if (mappingContext["Properties"]?["Mappings"] is not JsonArray mappings)
                {
                    continue;
                }

                foreach (var mapping in mappings)
                {
                    var keyName = mapping?["Key"]?["KeyName"]?.ToString();
                    if (string.IsNullOrEmpty(keyName))
                    {
                        continue;
                    }

                    var actionName = mapping?["Action"]?["ObjectName"]?.ToString();
                    if (string.IsNullOrEmpty(actionName))
                    {
                        continue;
                    }
                    var actionNameMatch = ObjectNameRegex().Match(actionName ?? "");

                    var isAxis = jsonActions.Any(a => a.Any(action =>
                        action?["Type"]?.ToString() == actionNameMatch.Groups["type"].Value &&
                        action?["Name"]?.ToString() == actionNameMatch.Groups["name"].Value &&
                        (action?["Properties"]?["ValueType"]?.ToString() == "EInputActionValueType::Axis1D" || action?["ValueType"]?.ToString() == "EInputActionValueType::Axis2D")));

                    var isNegated = (mapping?["Modifiers"] as JsonArray)?.Any(m => ObjectNameRegex().Match(m?["ObjectName"]?.ToString() ?? "").Groups["type"].Value == "InputModifierNegate");

                    var playerMappableKeySettingsName = mapping?["PlayerMappableKeySettings"]?["ObjectName"]?.ToString();
                    if (string.IsNullOrEmpty(playerMappableKeySettingsName))
                    {
                        continue;
                    }
                    var playerMappableKeySettingsNameMatch = ObjectNameRegex().Match(playerMappableKeySettingsName ?? "");

                    var playerMappableKeySettings = mappingContexts.FirstOrDefault(m =>
                        (string.IsNullOrEmpty(playerMappableKeySettingsNameMatch.Groups["type"].Value) || m?["Type"]?.ToString() == playerMappableKeySettingsNameMatch.Groups["type"].Value) &&
                        m?["Name"]?.ToString() == playerMappableKeySettingsNameMatch.Groups["name"].Value &&
                        (string.IsNullOrEmpty(playerMappableKeySettingsNameMatch.Groups["outer"].Value) || m?["Outer"]?.ToString() == playerMappableKeySettingsNameMatch.Groups["outer"].Value));

                    var settingsName = playerMappableKeySettings?["Properties"]?["Name"]?.ToString();
                    if (string.IsNullOrEmpty(settingsName))
                    {
                        continue;
                    }

                    results.Add(new()
                    {
                        Name = settingsName,
                        Key = keyName,
                        IsAxis = isAxis,
                        IsEnhanced = true,
                        Modifiers = new()
                        {
                            Negate = isNegated ?? false,
                        },
                    });
                }
            }
        }
        return results;
    }

    public class InputMapping
    {
        public required string Name { get; set; }
        public required string Key { get; set; }

        public required bool IsAxis { get; set; }
        public required bool IsEnhanced { get; set; }

        public class ModifiersConfig
        {
            public bool Shift { get; set; }
            public bool Ctrl { get; set; }
            public bool Alt { get; set; }
            public bool Cmd { get; set; }
            public bool Negate { get; set; }
        }
        public ModifiersConfig Modifiers { get; set; } = new();
    }

    [GeneratedRegex(@"^\+(?<type>ActionMappings|AxisMappings)=\(.*Key=(?<key>[^,)]*)")]
    private static partial Regex MappingRegex();


    [GeneratedRegex(@"ActionName=""(?<value>[^""]+)""")]
    private static partial Regex ActionNameRegex();

    [GeneratedRegex(@"bShift=(?<value>True|False)")]
    private static partial Regex ShiftRegex();

    [GeneratedRegex(@"bCtrl=(?<value>True|False)")]
    private static partial Regex CtrlRegex();

    [GeneratedRegex(@"bAlt=(?<value>True|False)")]
    private static partial Regex AltRegex();

    [GeneratedRegex(@"bCmd=(?<value>True|False)")]
    private static partial Regex CmdRegex();


    [GeneratedRegex(@"AxisName=""(?<value>[^""]+)""")]
    private static partial Regex AxisNameRegex();

    [GeneratedRegex(@"Scale=(?<value>-?\d+\.?\d*)")]
    private static partial Regex ScaleRegex();


    [GeneratedRegex(@"^(?<type>[^']*)'(?:(?<outer>[^:]+):)?(?<name>[^']+)'$")]
    private static partial Regex ObjectNameRegex();
}
