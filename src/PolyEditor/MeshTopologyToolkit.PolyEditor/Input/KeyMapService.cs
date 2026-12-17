using Avalonia.Controls;
using Avalonia.Input;
using MeshTopologyToolkit.EditablePoly.Input;
using MeshTopologyToolkit.PolyEditor.Commands;

namespace MeshTopologyToolkit.PolyEditor.Input;

/// <summary>
/// Owns the hotkeys: reads <c>keymap.json</c> from the user's application data folder (writing the defaults the first time, so the
/// file can be edited), and turns key presses of a window into commands.
/// </summary>
internal sealed class KeyMapService
{
    private readonly List<(KeyGesture Gesture, string Command)> _gestures = new();

    public KeyMapService(string? path = null)
    {
        Path = path ?? DefaultPath;
    }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeshTopologyToolkit", "PolyEditor", "keymap.json");

    public string Path { get; }

    public KeyBindings Bindings { get; private set; } = KeyBindings.CreateDefault();

    /// <summary>Problems found while reading the file or parsing the gestures; shown to the user.</summary>
    public List<string> Problems { get; } = new();

    /// <summary>Raised after the bindings were (re)loaded.</summary>
    public event Action? Reloaded;

    /// <summary>Reads the file (creating it from the defaults when missing). A broken file leaves the defaults and reports a problem.</summary>
    public void Load()
    {
        Problems.Clear();
        var defaults = KeyBindings.CreateDefault();
        var bindings = defaults;
        try
        {
            if (File.Exists(Path))
            {
                bindings = defaults.Merge(KeyBindings.FromJson(File.ReadAllText(Path)));
            }
            else
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.WriteAllText(Path, defaults.ToJson());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
        {
            Problems.Add($"Could not read {Path}: {e.Message}. The default hotkeys are used.");
        }
        Bindings = bindings;
        Rebuild();
        Reloaded?.Invoke();
    }

    /// <summary>Writes the bindings that differ from the defaults to the file and loads them.</summary>
    public void Save(KeyBindings bindings)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, bindings.DiffFrom(KeyBindings.CreateDefault()).ToJson());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Load();
            Problems.Add($"Could not write {Path}: {e.Message}.");
            return;
        }
        Load();
    }

    private void Rebuild()
    {
        _gestures.Clear();
        foreach (var command in Bindings.Commands)
            foreach (var text in Bindings.Get(command))
            {
                try
                {
                    _gestures.Add((KeyGesture.Parse(text), command));
                }
                catch (Exception e) when (e is ArgumentException or FormatException or KeyNotFoundException)
                {
                    Problems.Add($"Unknown hotkey \"{text}\" for {command}.");
                }
            }
        foreach (var (gesture, commands) in Bindings.FindConflicts())
            Problems.Add($"{gesture} is bound to several commands: {string.Join(", ", commands)}.");
    }

    /// <summary>The gesture to show next to a menu entry.</summary>
    public KeyGesture? GestureOf(string command)
    {
        foreach (var (gesture, id) in _gestures)
            if (id == command)
                return gesture;
        return null;
    }

    /// <summary>Handles a key press: runs the command bound to it, unless a text box is being edited. Returns whether it was handled.</summary>
    public bool Handle(Window window, KeyEventArgs e, CommandRegistry commands)
    {
        if (TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement() is TextBox)
            return false;
        foreach (var (gesture, command) in _gestures)
        {
            if (gesture.Matches(e) && commands.Run(command))
                return true;
        }
        return false;
    }
}
