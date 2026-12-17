namespace MeshTopologyToolkit.PolyEditor.Commands;

/// <summary>Something the user can run from a menu, a toolbar button or a hotkey.</summary>
internal sealed class EditorCommand
{
    public EditorCommand(string id, string header, Action execute)
    {
        Id = id;
        _header = header;
        Execute = execute;
    }

    public string Id { get; }

    /// <summary>The text of the menu entry; an underscore marks the access key.</summary>
    public string Header => DynamicHeader?.Invoke() ?? _header;

    private readonly string _header;

    /// <summary>When set, supplies the header each time (for entries such as "Undo Create Box").</summary>
    public Func<string>? DynamicHeader { get; init; }

    public Action Execute { get; }

    /// <summary>Null means always available.</summary>
    public Func<bool>? CanExecute { get; init; }

    /// <summary>Non-null for commands that are on or off (they show a check mark).</summary>
    public Func<bool>? IsChecked { get; init; }

    public bool Enabled => CanExecute?.Invoke() ?? true;
}

internal sealed class CommandRegistry
{
    private readonly Dictionary<string, EditorCommand> _commands = new(StringComparer.Ordinal);

    public IEnumerable<EditorCommand> All => _commands.Values;

    public EditorCommand Add(EditorCommand command)
    {
        _commands[command.Id] = command;
        return command;
    }

    public EditorCommand Get(string id) => _commands[id];

    public bool TryGet(string id, out EditorCommand command) => _commands.TryGetValue(id, out command!);

    /// <summary>Runs a command if it exists and is enabled. Returns whether it ran.</summary>
    public bool Run(string id)
    {
        if (!_commands.TryGetValue(id, out var command) || !command.Enabled)
            return false;
        command.Execute();
        return true;
    }
}
