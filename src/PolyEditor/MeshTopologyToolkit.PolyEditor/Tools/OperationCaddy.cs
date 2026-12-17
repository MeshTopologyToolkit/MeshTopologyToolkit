using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>
/// Runs editing operations on the object being edited. An operation without parameters is applied at once as one undo step. One with
/// parameters opens a caddy: every change of a value recomputes the result from the mesh as it was when the caddy opened and replaces the
/// previous preview, so the whole session is one undo step. OK keeps it, "+" keeps it and starts over on the result, Cancel undoes it.
/// Anything else that changes the document or the selection while the caddy is open counts as OK.
/// </summary>
internal sealed class OperationCaddy
{
    private const string Key = "caddy";

    private readonly PolyDocument _document;
    private readonly Dictionary<string, float> _values = new();
    private EditOperation? _operation;
    private int _objectId;
    private PolyMesh? _original;
    private SubSelection _originalSelection = SubSelection.Empty;
    private SubLevel _level;
    private bool _hasPreview;
    private bool _applying;

    public OperationCaddy(PolyDocument document)
    {
        _document = document;
        document.Changed += OnDocumentChanged;
        document.SubObjectChanged += OnDocumentChanged;
    }

    public bool IsOpen => _operation != null;

    public EditOperation? Operation => _operation;

    public IReadOnlyDictionary<string, float> Values => _values;

    /// <summary>The reason the last preview could not be made, or null.</summary>
    public string? PreviewMessage { get; private set; }

    /// <summary>The caddy opened or closed.</summary>
    public event Action? StateChanged;

    /// <summary>The preview was recomputed.</summary>
    public event Action? PreviewChanged;

    /// <summary>Something to tell the user (a status line).</summary>
    public event Action<string>? Message;

    public void Run(EditOperation operation, IReadOnlyDictionary<string, float>? initialValues = null)
    {
        if (IsOpen)
            Ok();
        if (_document.EditObject is not { } o || !operation.AppliesTo(_document.Level))
            return;
        if (operation.Parameters.Count == 0)
        {
            Commit(operation.Name, operation.Run0);
            return;
        }
        _operation = operation;
        _objectId = o.Id;
        _original = o.Mesh;
        _originalSelection = _document.SubSelection;
        _level = _document.Level;
        _hasPreview = false;
        _values.Clear();
        initialValues ??= operation.Seed?.Invoke(o.Mesh, _document.Level, _document.SubSelection, o.LocalToWorld);
        foreach (var p in operation.Parameters)
            _values[p.Id] = initialValues != null && initialValues.TryGetValue(p.Id, out var initial) && float.IsFinite(initial)
                ? Math.Clamp(initial, p.Min, p.Max)
                : p.Default;
        _document.BreakCoalescing();
        StateChanged?.Invoke();
        Preview();
    }

    /// <summary>Applies something computed from the mesh being edited, as one undo step.</summary>
    public void Commit(string name, Func<PolyMesh, SubLevel, SubSelection, OpResult> run)
    {
        if (_document.EditObject is not { } o)
            return;
        var result = run(o.Mesh, _document.Level, _document.SubSelection);
        if (!result.Success)
        {
            Message?.Invoke(result.Message!);
            return;
        }
        _document.BreakCoalescing();
        _applying = true;
        try
        {
            _document.ReplaceMesh(o.Id, result.Mesh, result.Selection, name);
        }
        finally
        {
            _applying = false;
        }
        Message?.Invoke($"{name}: {result.Mesh.Faces.Count} polygons.");
    }

    public void SetValue(string id, float value)
    {
        if (!IsOpen || !float.IsFinite(value))
            return;
        if (_values.TryGetValue(id, out var current) && current == value)
            return;
        _values[id] = value;
        Preview();
    }

    /// <summary>Sets several values at once (one preview).</summary>
    public void SetValues(IReadOnlyDictionary<string, float> values)
    {
        if (!IsOpen)
            return;
        bool changed = false;
        foreach (var (id, value) in values)
            if (float.IsFinite(value) && (!_values.TryGetValue(id, out var current) || current != value))
            {
                _values[id] = value;
                changed = true;
            }
        if (changed)
            Preview();
    }

    /// <summary>The mesh the open operation works from, its selection, and the object's transform (for operations that show a widget).</summary>
    public (PolyMesh Mesh, SubSelection Selection, SubLevel Level, System.Numerics.Matrix4x4 ObjectToWorld)? Source =>
        IsOpen && _original != null ? (_original, _originalSelection, _level, _document.Find(_objectId)?.LocalToWorld ?? System.Numerics.Matrix4x4.Identity) : null;

    public void Ok()
    {
        if (!IsOpen)
            return;
        var name = _operation!.Name;
        Close();
        Message?.Invoke($"{name} applied.");
    }

    /// <summary>OK, then open the same operation again on the result.</summary>
    public void Apply()
    {
        if (!IsOpen)
            return;
        var operation = _operation!;
        Ok();
        Run(operation);
    }

    public void Cancel()
    {
        if (!IsOpen)
            return;
        if (_hasPreview)
        {
            _applying = true;
            try
            {
                _document.Undo();
            }
            finally
            {
                _applying = false;
            }
        }
        Close();
    }

    private void Close()
    {
        _operation = null;
        _original = null;
        PreviewMessage = null;
        _document.BreakCoalescing();
        StateChanged?.Invoke();
    }

    private void Preview()
    {
        var operation = _operation!;
        var objectToWorld = _document.Find(_objectId)?.LocalToWorld ?? System.Numerics.Matrix4x4.Identity;
        var result = operation.RunFor(_original!, _level, _originalSelection, _values, objectToWorld);
        _applying = true;
        try
        {
            if (result.Success)
            {
                _document.ReplaceMesh(_objectId, result.Mesh, result.Selection, operation.Name, Key);
                _hasPreview = true;
                PreviewMessage = null;
            }
            else
            {
                if (_hasPreview)
                    _document.ReplaceMesh(_objectId, _original!, _originalSelection, operation.Name, Key);
                PreviewMessage = result.Message;
            }
        }
        finally
        {
            _applying = false;
        }
        PreviewChanged?.Invoke();
    }

    private void OnDocumentChanged()
    {
        if (IsOpen && !_applying)
            Ok();
    }
}
