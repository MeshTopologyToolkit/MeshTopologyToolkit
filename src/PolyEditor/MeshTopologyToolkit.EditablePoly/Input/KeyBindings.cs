using System.Text.Json;

namespace MeshTopologyToolkit.EditablePoly.Input;

/// <summary>
/// Which key gestures run which command. Gestures are text such as "W", "Ctrl+Z" or "Ctrl+Shift+P" (the host parses them with its own
/// key type), so the bindings can be tested and saved without any UI toolkit.
/// </summary>
public sealed class KeyBindings
{
    private readonly Dictionary<string, List<string>> _map = new(StringComparer.Ordinal);

    public IEnumerable<string> Commands => _map.Keys;

    /// <summary>The gestures of a command; empty when it has none.</summary>
    public IReadOnlyList<string> Get(string command) => _map.TryGetValue(command, out var list) ? list : Array.Empty<string>();

    /// <summary>Replaces the gestures of a command. An empty list leaves the command without a hotkey.</summary>
    public void Set(string command, params string[] gestures) => _map[command] = gestures.ToList();

    /// <summary>The first gesture of a command, for display next to a menu entry.</summary>
    public string? Primary(string command) => Get(command).FirstOrDefault();

    /// <summary>A copy of these bindings where every command of <paramref name="overrides"/> uses the override's gestures (an empty list unbinds it).</summary>
    public KeyBindings Merge(KeyBindings overrides)
    {
        var result = new KeyBindings();
        foreach (var (command, gestures) in _map)
            result._map[command] = gestures.ToList();
        foreach (var (command, gestures) in overrides._map)
            result._map[command] = gestures.ToList();
        return result;
    }

    /// <summary>The commands whose gestures differ from <paramref name="defaults"/>, as a KeyBindings to write as overrides (an unbound command has an empty list).</summary>
    public KeyBindings DiffFrom(KeyBindings defaults)
    {
        var result = new KeyBindings();
        foreach (var (command, gestures) in _map)
        {
            var normal = gestures.Select(Normalize).OrderBy(g => g, StringComparer.Ordinal).ToList();
            var original = defaults.Get(command).Select(Normalize).OrderBy(g => g, StringComparer.Ordinal).ToList();
            if (!normal.SequenceEqual(original))
                result._map[command] = gestures.ToList();
        }
        return result;
    }

    /// <summary>The commands that share a gesture. Gestures are compared ignoring case and the order of modifiers.</summary>
    public IReadOnlyList<(string Gesture, IReadOnlyList<string> Commands)> FindConflicts()
    {
        var byGesture = new Dictionary<string, List<string>>();
        foreach (var (command, gestures) in _map)
            foreach (var gesture in gestures)
            {
                var key = Normalize(gesture);
                if (!byGesture.TryGetValue(key, out var commands))
                    byGesture[key] = commands = new List<string>();
                if (!commands.Contains(command))
                    commands.Add(command);
            }
        return byGesture.Where(p => p.Value.Count > 1).Select(p => (p.Key, (IReadOnlyList<string>)p.Value.OrderBy(c => c, StringComparer.Ordinal).ToList())).ToList();
    }

    /// <summary>Canonical spelling of a gesture: modifiers as Ctrl, Alt, Shift in that order, then the key with a capital first letter.</summary>
    public static string Normalize(string gesture)
    {
        bool ctrl = false, alt = false, shift = false;
        string key = string.Empty;
        foreach (var part in gesture.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                default: key = char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant(); break;
            }
        }
        return (ctrl ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + key;
    }

    public string ToJson() =>
        JsonSerializer.Serialize(_map.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value), new JsonSerializerOptions { WriteIndented = true });

    /// <summary>Reads bindings written by <see cref="ToJson"/>: an object of command id to a gesture or a list of gestures.</summary>
    public static KeyBindings FromJson(string json)
    {
        var result = new KeyBindings();
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new FormatException("A key map file is a JSON object of command ids.");
        foreach (var property in document.RootElement.EnumerateObject())
        {
            var gestures = new List<string>();
            switch (property.Value.ValueKind)
            {
                case JsonValueKind.String:
                    gestures.Add(property.Value.GetString()!);
                    break;
                case JsonValueKind.Array:
                    gestures.AddRange(property.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
                    break;
                case JsonValueKind.Null:
                    break;
                default:
                    throw new FormatException($"The hotkeys of {property.Name} must be a text or a list of texts.");
            }
            result._map[property.Name] = gestures;
        }
        return result;
    }

    private static readonly Dictionary<string, string> OperationKeys = new()
    {
        ["remove"] = "Back",
        ["extrude"] = "Ctrl+E",
        ["bevel"] = "Ctrl+B",
        ["inset"] = "Ctrl+Shift+I",
        ["chamfer"] = "Ctrl+Shift+C",
        ["connect"] = "Ctrl+Shift+E",
        ["weld"] = "Ctrl+Shift+W",
        ["collapse"] = "Ctrl+Alt+C",
        ["cap"] = "Ctrl+Alt+P",
        ["hide"] = "Alt+H",
        ["hideUnselected"] = "Alt+I",
        ["unhideAll"] = "Alt+U",
    };

    public static KeyBindings CreateDefault()
    {
        var b = new KeyBindings();
        b.Set(CommandIds.ToolSelect, "Q");
        b.Set(CommandIds.ToolMove, "W");
        b.Set(CommandIds.ToolRotate, "E");
        b.Set(CommandIds.ToolScale, "R");

        b.Set(CommandIds.ViewTop, "T");
        b.Set(CommandIds.ViewBottom, "B");
        b.Set(CommandIds.ViewFront, "F");
        b.Set(CommandIds.ViewBack, "K");
        b.Set(CommandIds.ViewLeft, "L");
        b.Set(CommandIds.ViewRight, Array.Empty<string>());
        b.Set(CommandIds.ViewUser, "U");
        b.Set(CommandIds.ViewPerspective, "P");
        b.Set(CommandIds.ViewZoomExtents, "Z");
        b.Set(CommandIds.ViewWireframe, "F3");
        b.Set(CommandIds.ViewEdgedFaces, "F4");
        b.Set(CommandIds.ViewGrid, "G");

        b.Set(CommandIds.SnapToggle3D, "S");
        b.Set(CommandIds.SnapToggleAngle, "A");
        b.Set(CommandIds.SnapTogglePercent, "Ctrl+Shift+P");

        b.Set(CommandIds.EditUndo, "Ctrl+Z");
        b.Set(CommandIds.EditRedo, "Ctrl+Y");
        b.Set(CommandIds.EditDelete, "Delete");
        b.Set(CommandIds.EditSelectAll, "Ctrl+A");
        b.Set(CommandIds.EditSelectNone, "Ctrl+D");
        b.Set(CommandIds.EditCancel, "Escape");
        b.Set(CommandIds.EditClone, "Ctrl+V");
        b.Set(CommandIds.EditSelectInvert, "Ctrl+I");
        b.Set(CommandIds.EditTypeIn, "F12");
        b.Set(CommandIds.EditResetPosition, Array.Empty<string>());
        b.Set(CommandIds.EditResetRotation, Array.Empty<string>());
        b.Set(CommandIds.EditResetScale, Array.Empty<string>());

        b.Set(CommandIds.SubVertex, "D1");
        b.Set(CommandIds.SubEdge, "D2");
        b.Set(CommandIds.SubBorder, "D3");
        b.Set(CommandIds.SubPolygon, "D4");
        b.Set(CommandIds.SubElement, "D5");
        b.Set(CommandIds.SubObject, "D6");
        b.Set(CommandIds.SubConvertVertex, "Ctrl+D1");
        b.Set(CommandIds.SubConvertEdge, "Ctrl+D2");
        b.Set(CommandIds.SubConvertBorder, "Ctrl+D3");
        b.Set(CommandIds.SubConvertPolygon, "Ctrl+D4");
        b.Set(CommandIds.SubConvertElement, "Ctrl+D5");
        b.Set(CommandIds.SubGrow, "Ctrl+PageUp");
        b.Set(CommandIds.SubShrink, "Ctrl+PageDown");
        b.Set(CommandIds.SubLoop, "Alt+L");
        b.Set(CommandIds.SubRing, "Alt+R");
        b.Set(CommandIds.SubIgnoreBackfacing, Array.Empty<string>());
        b.Set(CommandIds.SubWeldTarget, Array.Empty<string>());
        b.Set(CommandIds.SubCut, "Alt+C");
        b.Set(CommandIds.ViewChecker, "Ctrl+Shift+K");
        b.Set(CommandIds.ViewMaximize, "Alt+W");
        b.Set(CommandIds.ViewExplorer, "Alt+E");
        b.Set(CommandIds.ViewBackground, "Alt+B");
        b.Set(CommandIds.BooleanUnion, Array.Empty<string>());
        b.Set(CommandIds.BooleanSubtract, Array.Empty<string>());
        b.Set(CommandIds.BooleanIntersect, Array.Empty<string>());
        b.Set(CommandIds.EditPreferences, Array.Empty<string>());
        b.Set(CommandIds.FileExportAgain, Array.Empty<string>());
        b.Set(CommandIds.HelpAxisTest, Array.Empty<string>());
        b.Set(CommandIds.PivotCenter, Array.Empty<string>());
        b.Set(CommandIds.PivotBottom, Array.Empty<string>());
        b.Set(CommandIds.PivotAlignWorld, Array.Empty<string>());
        b.Set(CommandIds.PivotResetXForm, Array.Empty<string>());
        b.Set(CommandIds.PivotAffectOnly, Array.Empty<string>());
        b.Set(CommandIds.ToolAlign, "Alt+A");
        b.Set(CommandIds.EditUvEditor, Array.Empty<string>());
        b.Set(CommandIds.TrimAuto, Array.Empty<string>());
        b.Set(CommandIds.TrimRefit, Array.Empty<string>());
        b.Set(CommandIds.TrimCutBevels, Array.Empty<string>());
        b.Set(CommandIds.TrimClear, Array.Empty<string>());
        b.Set(CommandIds.TrimLoadSheet, Array.Empty<string>());
        b.Set(CommandIds.TrimDefaultSheet, Array.Empty<string>());
        b.Set(CommandIds.SubQuickSlice, "Ctrl+Shift+Q");
        b.Set(CommandIds.SubTargetWeld, Array.Empty<string>());
        b.Set(CommandIds.SubDetach, Array.Empty<string>());
        b.Set(CommandIds.EditAttach, Array.Empty<string>());
        foreach (var op in EditOperations.All)
            b.Set(EditOperations.CommandId(op.Id), OperationKeys.TryGetValue(op.Id, out var gesture) ? new[] { gesture } : Array.Empty<string>());

        b.Set(CommandIds.FileNew, "Ctrl+N");
        b.Set(CommandIds.FileOpen, "Ctrl+O");
        b.Set(CommandIds.FileSave, "Ctrl+S");
        b.Set(CommandIds.FileSaveAs, "Ctrl+Shift+S");
        b.Set(CommandIds.FileImport, Array.Empty<string>());
        b.Set(CommandIds.FileExport, Array.Empty<string>());
        return b;
    }
}
