using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim.Editor;

/// <summary>The model being edited, its trim mapping, the selection and the undo history. Knows nothing about the UI.</summary>
internal sealed class EditorDocument
{
    private readonly List<TrimMapping> _undo = new();
    private readonly List<TrimMapping> _redo = new();
    private TrimModel? _model;

    public static TrimSheet DefaultSheet() => new TrimSheet(new[] { 8, 16, 32, 64, 128, 256, 448 }, 1024, 8, 5.0f);

    public FileContainer? Source { get; private set; }
    public string? ModelPath { get; private set; }
    public TrimMapping Mapping { get; private set; } = new TrimMapping { Sheet = DefaultSheet() };
    public UnwrapOptions Options { get; } = new UnwrapOptions();
    public HashSet<int> Selection { get; } = new();
    public TrimGenerationArguments Args => Mapping.Sheet.ToArguments();
    public TrimModel? Model => _model;

    /// <summary>Raised after the mapping, the sheet or the model changed.</summary>
    public event Action? Changed;

    /// <summary>Raised after the selection changed.</summary>
    public event Action? SelectionChanged;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public IReadOnlyList<ChartMapping> SelectedCharts => Mapping.Charts.Where(c => Selection.Contains(c.Id)).ToList();

    /// <summary>Opens a model with a mapping, or detects the mapping with the sheet.</summary>
    public void Open(FileContainer source, string path, TrimSheet? sheet, TrimMapping? mapping)
    {
        Source = source;
        ModelPath = path;
        _model = new TrimModel(source);
        _undo.Clear();
        _redo.Clear();
        Selection.Clear();

        var detected = TrimUnwrapper.AutoMap(source, sheet ?? mapping?.Sheet ?? DefaultSheet(), Options, Path.GetFileName(path));
        if (mapping == null)
            Mapping = detected;
        else if (mapping.Matches(detected) && mapping.Sheet.SameLayout(detected.Sheet))
            Mapping = mapping;
        else
            Mapping = mapping.Rebind(detected);
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void SetMapping(TrimMapping mapping)
    {
        PushUndo();
        Mapping = mapping;
        Selection.RemoveWhere(id => Mapping.Charts.All(c => c.Id != id));
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void SetSheet(TrimSheet sheet)
    {
        if (Source == null)
        {
            Mapping.Sheet = sheet;
            Changed?.Invoke();
            return;
        }
        PushUndo();
        var detected = TrimUnwrapper.AutoMap(Source, sheet, Options, Mapping.Source);
        Mapping = Mapping.Rebind(detected);
        Mapping.Sheet = sheet;
        Selection.Clear();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    /// <summary>Forgets all the manual changes and detects the surfaces again.</summary>
    public void RedetectAll()
    {
        if (Source == null)
            return;
        PushUndo();
        Mapping = TrimUnwrapper.AutoMap(Source, Mapping.Sheet, Options, Mapping.Source);
        Selection.Clear();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    // ---- selection ----

    public void Select(IEnumerable<int> ids, bool additive)
    {
        if (!additive)
            Selection.Clear();
        foreach (var id in ids)
        {
            if (additive && !Selection.Add(id))
                Selection.Remove(id);
            else
                Selection.Add(id);
        }
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (Selection.Count == 0)
            return;
        Selection.Clear();
        SelectionChanged?.Invoke();
    }

    // ---- editing ----

    /// <summary>Starts an undoable change. Follow it with any number of <see cref="Modify"/> calls.</summary>
    public void BeginEdit() => PushUndo();

    /// <summary>Changes the selected charts. A manually changed chart is locked so that it survives a re-detection of a changed model.</summary>
    public void Modify(Action<ChartMapping> change)
    {
        foreach (var chart in SelectedCharts)
        {
            change(chart);
            chart.Locked = true;
        }
        Changed?.Invoke();
    }

    /// <summary>An undoable change of the selected charts.</summary>
    public void Edit(Action<ChartMapping> change)
    {
        if (Selection.Count == 0)
            return;
        BeginEdit();
        Modify(change);
    }

    public void RedetectSelected()
    {
        if (_model == null || Selection.Count == 0)
            return;
        BeginEdit();
        var args = Args;
        foreach (var chart in SelectedCharts)
        {
            _model.Refit(chart, args);
            chart.Slice = true;
            chart.Scale = 1.0f;
            chart.OffsetU = chart.OffsetV = 0;
            chart.SnapToRight = chart.SnapToBottom = false;
            chart.Locked = false;
        }
        Changed?.Invoke();
    }

    public void MergeSelected()
    {
        var selected = SelectedCharts;
        if (_model == null || selected.Count < 2 || selected.Select(c => c.Mesh).Distinct().Count() != 1)
            return;
        BeginEdit();
        var kind = selected.Any(c => c.Kind == ChartKind.Band) ? ChartKind.Band : selected[0].Kind;
        var merged = _model.Merge(selected, kind, Args);
        var index = Mapping.Charts.IndexOf(selected[0]);
        foreach (var chart in selected)
            Mapping.Charts.Remove(chart);
        merged.Id = NextId();
        Mapping.Charts.Insert(Math.Min(index, Mapping.Charts.Count), merged);
        Selection.Clear();
        Selection.Add(merged.Id);
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void SplitSelected()
    {
        if (_model == null || Selection.Count == 0)
            return;
        BeginEdit();
        var options = new UnwrapOptions { PlanarAngle = Options.PlanarAngle * 0.4f, BandAxisTolerance = Options.BandAxisTolerance, BandMaxAspect = Options.BandMaxAspect };
        var added = new List<int>();
        foreach (var chart in SelectedCharts)
        {
            var parts = _model.Split(chart, options, Args);
            if (parts.Count <= 1)
            {
                added.Add(chart.Id);
                continue;
            }
            var index = Mapping.Charts.IndexOf(chart);
            Mapping.Charts.RemoveAt(index);
            foreach (var part in parts)
            {
                part.Id = NextId();
                part.Locked = false;
                Mapping.Charts.Insert(index++, part);
                added.Add(part.Id);
            }
        }
        Selection.Clear();
        foreach (var id in added)
            Selection.Add(id);
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    public void SetKindOfSelected(ChartKind kind)
    {
        if (_model == null || Selection.Count == 0)
            return;
        BeginEdit();
        foreach (var chart in SelectedCharts)
        {
            chart.Kind = kind;
            _model.Refit(chart, Args);
            chart.Locked = true;
        }
        Changed?.Invoke();
    }

    private int NextId() => Mapping.Charts.Count == 0 ? 0 : Mapping.Charts.Max(c => c.Id) + 1;

    // ---- history ----

    private void PushUndo()
    {
        _undo.Add(Mapping.Clone());
        if (_undo.Count > 200)
            _undo.RemoveAt(0);
        _redo.Clear();
    }

    public void Undo()
    {
        if (_undo.Count == 0)
            return;
        _redo.Add(Mapping.Clone());
        Mapping = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        AfterHistory();
    }

    public void Redo()
    {
        if (_redo.Count == 0)
            return;
        _undo.Add(Mapping.Clone());
        Mapping = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        AfterHistory();
    }

    private void AfterHistory()
    {
        Selection.RemoveWhere(id => Mapping.Charts.All(c => c.Id != id));
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    // ---- results ----

    /// <summary>The model with the UVs of the current mapping.</summary>
    public FileContainer? BuildResult(bool paintCharts)
    {
        if (Source == null)
            return null;
        var options = new UnwrapOptions
        {
            PlanarAngle = Options.PlanarAngle,
            BandAngle = Options.BandAngle,
            MaxDeviation = Options.MaxDeviation,
            GenerateTangents = !paintCharts,
            PaintCharts = paintCharts,
        };
        return TrimUnwrapper.Apply(Source, Mapping, options);
    }

    /// <summary>The UV triangles of every chart, for the trim sheet view.</summary>
    public Dictionary<int, List<Vector2[]>> BuildUvPreview()
    {
        var result = new Dictionary<int, List<Vector2[]>>();
        if (_model == null)
            return result;
        var args = Args;
        foreach (var chart in Mapping.Charts)
            result[chart.Id] = _model.GetUvTriangles(chart, args, Options).ToList();
        return result;
    }
}
