using MeshTopologyToolkit.UltimateTrim;
using System.Numerics;
using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>An object a file import wants to add; the face material IDs refer to <see cref="ImportedScene.Materials"/>.</summary>
public sealed record ImportedObject(string Name, PolyMesh Mesh, Vector3 Position, Quaternion Rotation, Vector3 Scale);

public sealed record ImportedScene(IReadOnlyList<ImportedObject> Objects, IReadOnlyList<DocMaterial> Materials);

/// <summary>
/// The scene being edited: objects, materials, the selection and the undo history. Knows nothing about the UI; it raises events instead.
/// Every public change is one undo step. Meshes are never modified in place, so snapshots share them.
/// </summary>
public sealed class PolyDocument
{
    private static readonly Vector4[] Palette =
    {
        new(0.55f, 0.75f, 0.95f, 1), new(0.95f, 0.65f, 0.45f, 1), new(0.60f, 0.85f, 0.55f, 1), new(0.90f, 0.55f, 0.75f, 1),
        new(0.95f, 0.85f, 0.45f, 1), new(0.65f, 0.60f, 0.90f, 1), new(0.50f, 0.85f, 0.80f, 1), new(0.85f, 0.60f, 0.55f, 1),
    };

    /// <summary>The part of the document that undo restores.</summary>
    private sealed class State
    {
        public required SceneObject[] Objects { get; init; }
        public required DocMaterial[] Materials { get; init; }
        public required int[] Selection { get; init; }
        public required int NextId { get; init; }
        public required SubSelection Sub { get; init; }
        public TrimSheet? Sheet { get; init; }
        public Rig? Rig { get; init; }
        public required Dictionary<int, ObjectSkin> Skins { get; init; }
    }

    private readonly Dictionary<int, SceneObject> _objects = new();
    private readonly List<int> _order = new();
    private readonly List<DocMaterial> _materials = new() { new DocMaterial("Default", new Vector4(0.72f, 0.72f, 0.74f, 1f)) };
    private readonly HashSet<int> _selection = new();
    private readonly UndoStack<object> _undo;
    private int _nextId = 1;
    private SubLevel _level = SubLevel.Object;
    private int _editObject = -1;
    private SubSelection _sub = SubSelection.Empty;
    private CoordinateConvention _convention = CoordinateConvention.Unity;
    private bool _conventionDirty;
    private TrimSheet? _trimSheet;
    private Rig? _rig;
    private readonly Dictionary<int, ObjectSkin> _skins = new();

    public PolyDocument()
    {
        _undo = new UndoStack<object>(Capture, s => Restore((State)s), SameContent);
        _undo.HistoryChanged += () => HistoryChanged?.Invoke();
    }

    // ---- events ----

    /// <summary>Raised after the objects or materials changed, including by undo and redo.</summary>
    public event Action? Changed;

    public event Action? SelectionChanged;

    /// <summary>Raised when the sub-object level, the edited object or the sub-object selection changed.</summary>
    public event Action? SubObjectChanged;

    /// <summary>Raised when the undo history or the saved state changed.</summary>
    public event Action? HistoryChanged;

    // ---- state ----

    public IReadOnlyList<SceneObject> Objects => _order.Select(id => _objects[id]).ToList();

    public int ObjectCount => _order.Count;

    public SceneObject? Find(int id) => _objects.GetValueOrDefault(id);

    /// <summary>The materials; a material ID is a 1 based position in this list.</summary>
    public IReadOnlyList<DocMaterial> Materials => _materials;

    public IReadOnlySet<int> Selection => _selection;

    /// <summary>The sub-object level; <see cref="SubLevel.Object"/> when the whole objects are edited.</summary>
    public SubLevel Level => _level;

    /// <summary>The object whose vertices, edges or polygons are edited, or -1.</summary>
    public int EditObjectId => _editObject;

    public SceneObject? EditObject => _level == SubLevel.Object ? null : Find(_editObject);

    /// <summary>The selected vertices, edges and polygons of <see cref="EditObject"/>.</summary>
    public SubSelection SubSelection => _sub;

    public IReadOnlyList<SceneObject> SelectedObjects => _order.Where(_selection.Contains).Select(id => _objects[id]).ToList();

    /// <summary>How coordinates and angles are shown and typed. Saved with the file; changing it is not an undo step.</summary>
    public CoordinateConvention Convention
    {
        get => _convention;
        set
        {
            if (_convention.Equals(value))
                return;
            _convention = value;
            _conventionDirty = true;
            HistoryChanged?.Invoke();
        }
    }

    public string? FilePath { get; set; }

    public bool IsDirty => _undo.IsModified || _conventionDirty || _backdropsDirty;

    private readonly Dictionary<string, ViewBackdrop> _backdrops = new();
    private bool _backdropsDirty;

    /// <summary>The reference pictures by view name (see <see cref="ViewBackdrop.Views"/>). View settings: not an undo step.</summary>
    public IReadOnlyDictionary<string, ViewBackdrop> Backdrops => _backdrops;

    /// <summary>Raised when a backdrop was set, changed or removed.</summary>
    public event Action? BackdropsChanged;

    /// <summary>Sets (or with null removes) the backdrop of a view. It marks the document modified but is not on the undo stack.</summary>
    public void SetBackdrop(string view, ViewBackdrop? backdrop)
    {
        view = ViewBackdrop.KeyOf(view);
        if (backdrop == null ? !_backdrops.Remove(view) : _backdrops.TryGetValue(view, out var current) && current.Equals(backdrop))
            return;
        if (backdrop != null)
            _backdrops[view] = backdrop;
        _backdropsDirty = true;
        BackdropsChanged?.Invoke();
        HistoryChanged?.Invoke();
    }

    /// <summary>How many steps the undo history keeps (10 to 1000).</summary>
    public int UndoDepth
    {
        get => _undo.MaxDepth;
        set => _undo.MaxDepth = Math.Clamp(value, 10, 1000);
    }

    public bool CanUndo => _undo.CanUndo;

    public bool CanRedo => _undo.CanRedo;

    public IReadOnlyList<string> UndoNames => _undo.UndoNames;

    public IReadOnlyList<string> RedoNames => _undo.RedoNames;

    public bool Undo() => Run(() => _undo.Undo());

    public bool Redo() => Run(() => _undo.Redo());

    /// <summary>Undoes the most recent <paramref name="steps"/> steps.</summary>
    public void Undo(int steps) => Run(() =>
    {
        _undo.Undo(steps);
        return true;
    });

    public void MarkSaved()
    {
        _conventionDirty = false;
        _backdropsDirty = false;
        _undo.MarkSaved();
    }

    // ---- editing ----

    /// <summary>Adds a primitive standing at <paramref name="position"/> and selects it.</summary>
    public SceneObject AddPrimitive(PrimitiveParams primitive, Vector3 position, string? name = null)
    {
        SceneObject? created = null;
        Edit($"Create {primitive.DisplayName}", null, () =>
        {
            created = Add(name ?? UniqueName(primitive.DisplayName), PrimitiveBuilder.Build(primitive), primitive, position, Quaternion.Identity, Vector3.One);
            SetSelectionCore(new[] { created.Id });
        });
        return created!;
    }

    /// <summary>Adds a mesh as an editable poly object and selects it.</summary>
    public SceneObject AddMesh(string name, PolyMesh mesh, Vector3? position = null, Quaternion? rotation = null, Vector3? scale = null)
    {
        SceneObject? created = null;
        Edit("Create Object", null, () =>
        {
            created = Add(UniqueName(name), mesh, null, position ?? Vector3.Zero, rotation ?? Quaternion.Identity, scale ?? Vector3.One);
            SetSelectionCore(new[] { created.Id });
        });
        return created!;
    }

    /// <summary>Adds the objects and materials of an import in one undo step and selects the new objects.</summary>
    public IReadOnlyList<SceneObject> Import(ImportedScene imported)
    {
        var created = new List<SceneObject>();
        Edit("Import", null, () =>
        {
            int offset = _materials.Count;
            _materials.AddRange(imported.Materials);
            foreach (var o in imported.Objects)
            {
                var builder = o.Mesh.ToBuilder();
                for (int i = 0; i < builder.Faces.Count; ++i)
                    builder.Faces[i] = builder.Faces[i].WithMaterial(builder.Faces[i].MaterialId + offset);
                created.Add(Add(UniqueName(o.Name), builder.ToMesh(), null, o.Position, o.Rotation, o.Scale));
            }
            SetSelectionCore(created.Select(c => c.Id));
        });
        return created;
    }

    public void Remove(IEnumerable<int> ids)
    {
        var list = ids.Where(_objects.ContainsKey).Distinct().ToList();
        if (list.Count == 0)
            return;
        Edit(list.Count == 1 ? "Delete " + _objects[list[0]].Name : "Delete Objects", null, () =>
        {
            foreach (var id in list)
            {
                _objects.Remove(id);
                _order.Remove(id);
                _selection.Remove(id);
                _skins.Remove(id);
            }
        });
        RaiseSubObjectIfChanged(ValidateSubObject);
        SelectionChanged?.Invoke();
    }

    public void Rename(int id, string name)
    {
        if (!_objects.TryGetValue(id, out var o) || string.IsNullOrWhiteSpace(name) || o.Name == name)
            return;
        Edit("Rename", $"rename:{id}", () => _objects[id] = o with { Name = name.Trim() });
    }

    public void SetTransform(int id, Vector3? position = null, Quaternion? rotation = null, Vector3? scale = null, string? coalesceKey = null)
    {
        if (!_objects.TryGetValue(id, out var o))
            return;
        Edit("Transform", coalesceKey, () => _objects[id] = o with
        {
            Position = position ?? o.Position,
            Rotation = rotation ?? o.Rotation,
            Scale = scale ?? o.Scale,
        });
    }

    /// <summary>Sets the transforms of several objects as one undo step.</summary>
    public void SetTransforms(IEnumerable<(int Id, ObjectTransform Transform)> changes, string name = "Transform", string? coalesceKey = null)
    {
        var list = changes.Where(c => _objects.ContainsKey(c.Id)).ToList();
        if (list.Count == 0)
            return;
        Edit(name, coalesceKey, () =>
        {
            foreach (var (id, t) in list)
                _objects[id] = _objects[id] with { Position = t.Position, Rotation = t.Rotation, Scale = t.Scale };
        });
    }

    /// <summary>Moves the pivots of objects without moving their geometry: position, rotation and the re-expressed mesh change together.</summary>
    public void SetPivots(IEnumerable<(int Id, Vector3 Position, Quaternion Rotation, Vector3 Scale, PolyMesh Mesh)> changes, string name = "Pivot", string? coalesceKey = null)
    {
        var list = changes.Where(c => _objects.ContainsKey(c.Id)).ToList();
        if (list.Count == 0)
            return;
        Edit(name, coalesceKey, () =>
        {
            foreach (var (id, position, rotation, scale, mesh) in list)
                _objects[id] = _objects[id] with { Position = position, Rotation = rotation, Scale = scale, Mesh = mesh, Primitive = null };
        });
    }

    /// <summary>Copies objects (sharing the immutable meshes), moves the copies by <paramref name="offset"/> and selects them.</summary>
    public IReadOnlyList<SceneObject> Clone(IEnumerable<int> ids, Vector3 offset = default)
    {
        var sources = _order.Where(id => ids.Contains(id)).Select(id => _objects[id]).ToList();
        var copies = new List<SceneObject>();
        if (sources.Count == 0)
            return copies;
        Edit("Clone", null, () =>
        {
            foreach (var o in sources)
            {
                var baseName = Regex.Replace(o.Name, @"\d+$", string.Empty);
                copies.Add(Add(UniqueName(baseName.Length == 0 ? "Object" : baseName), o.Mesh, o.Primitive, o.Position + offset, o.Rotation, o.Scale));
            }
            SetSelectionCore(copies.Select(c => c.Id));
        });
        return copies;
    }

    /// <summary>Resets parts of the transform of objects to the identity.</summary>
    public void ResetTransform(IEnumerable<int> ids, bool position, bool rotation, bool scale)
    {
        var changes = ids.Select(Find).Where(o => o != null).Select(o => (o!.Id, new ObjectTransform(
            position ? Vector3.Zero : o.Position, rotation ? Quaternion.Identity : o.Rotation, scale ? Vector3.One : o.Scale))).ToList();
        SetTransforms(changes, position ? "Reset Position" : rotation ? "Reset Rotation" : "Reset Scale");
    }

    /// <summary>
    /// Sets texture coordinates of single polygon corners (the UV editor's edits) without touching anything else. Repeated calls with the
    /// same <paramref name="coalesceKey"/> are one undo step.
    /// </summary>
    public void SetCornerUvs(int id, IReadOnlyDictionary<(int Face, int Corner), Vector2> uvs, string name = "Edit UVs", string? coalesceKey = null)
    {
        if (!_objects.TryGetValue(id, out var o) || uvs.Count == 0)
            return;
        var faces = o.Mesh.Faces.ToArray();
        foreach (var group in uvs.GroupBy(kv => kv.Key.Face))
        {
            if (group.Key < 0 || group.Key >= faces.Length)
                continue;
            var uv = faces[group.Key].Uv.ToArray();
            foreach (var kv in group)
                if (kv.Key.Corner >= 0 && kv.Key.Corner < uv.Length)
                    uv[kv.Key.Corner] = kv.Value;
            faces[group.Key] = faces[group.Key].WithUv(uv);
        }
        var mesh = new PolyMesh(o.Mesh.Positions, faces);
        if (mesh.Equals(o.Mesh))
            return;
        Edit(name, coalesceKey, () => _objects[id] = o with { Mesh = mesh, Primitive = null });
    }

    // ---- rigging ----

    /// <summary>The skeleton of the scene, or null.</summary>
    public Rig? Rig => _rig;

    /// <summary>The skin weights by object ID. Do not modify; call <see cref="SetSkins"/>.</summary>
    public IReadOnlyDictionary<int, ObjectSkin> Skins => _skins;

    /// <summary>The skin of an object if it has one that still matches its topology.</summary>
    public ObjectSkin? ValidSkin(int objectId) =>
        _skins.TryGetValue(objectId, out var skin) && _objects.TryGetValue(objectId, out var o) && !skin.IsStale(o.Mesh) ? skin : null;

    /// <summary>Sets (or with null removes) the rig. Repeated calls with the same <paramref name="coalesceKey"/> are one undo step.</summary>
    public void SetRig(Rig? rig, string name = "Edit Rig", string? coalesceKey = null)
    {
        if (ReferenceEquals(rig, _rig))
            return;
        Edit(name, coalesceKey, () => _rig = rig);
    }

    /// <summary>Sets the skins of some objects (a null entry removes one), together with an optional new rig, as one undo step.</summary>
    public void SetSkins(IReadOnlyDictionary<int, ObjectSkin?> skins, Rig? rig = null, bool replaceRig = false, string name = "Skin", string? coalesceKey = null)
    {
        Edit(name, coalesceKey, () =>
        {
            if (replaceRig)
                _rig = rig;
            foreach (var (id, skin) in skins)
            {
                if (skin == null || !_objects.ContainsKey(id))
                    _skins.Remove(id);
                else
                    _skins[id] = skin;
            }
        });
    }

    // ---- ultimate trim ----

    /// <summary>The name of the material that holds the trim sheet texture.</summary>
    public const string TrimMaterialName = "Trim Sheet";

    /// <summary>The trim sheet polygons are mapped onto, or null. Do not modify it; call <see cref="SetTrimSheet"/>.</summary>
    public TrimSheet? TrimSheet => _trimSheet;

    /// <summary>The ID (1 based) of the trim sheet material, or 0 when there is no sheet.</summary>
    public int TrimMaterialId => _trimSheet == null ? 0 : _materials.FindIndex(m => m.Name == TrimMaterialName) + 1;

    /// <summary>Sets (or with null removes) the trim sheet. Creates the "Trim Sheet" material whose texture is the sheet's albedo.</summary>
    public void SetTrimSheet(TrimSheet? sheet)
    {
        Edit(sheet == null ? "Remove Trim Sheet" : "Set Trim Sheet", null, () =>
        {
            _trimSheet = sheet?.Clone();
            if (sheet == null)
                return;
            int index = _materials.FindIndex(m => m.Name == TrimMaterialName);
            var material = new DocMaterial(TrimMaterialName, new Vector4(1f, 1f, 1f, 1f), string.IsNullOrEmpty(sheet.Albedo) ? null : sheet.Albedo);
            if (index < 0)
                _materials.Add(material);
            else
                _materials[index] = material;
        });
    }

    // ---- materials ----

    /// <summary>Adds a material to the shared list and returns its ID (1 based).</summary>
    public int AddMaterial(string name, Vector4 color)
    {
        Edit("Add Material", null, () => _materials.Add(new DocMaterial(name, color)));
        return _materials.Count;
    }

    /// <summary>Renames or recolors a material. Repeated calls with the same <paramref name="coalesceKey"/> are one undo step.</summary>
    public void SetMaterial(int id, string? name = null, Vector4? color = null, string? coalesceKey = null)
    {
        if (id < 1 || id > _materials.Count)
            return;
        var current = _materials[id - 1];
        var changed = current with { Name = name ?? current.Name, Color = color ?? current.Color };
        if (changed == current)
            return;
        Edit("Modify Material", coalesceKey, () => _materials[id - 1] = changed);
    }

    /// <summary>
    /// Removes a material: its polygons use ID 1 afterwards and higher IDs move down by one, in every object. The last material cannot be removed.
    /// </summary>
    public bool RemoveMaterial(int id)
    {
        if (id < 1 || id > _materials.Count || _materials.Count < 2)
            return false;
        Edit("Remove Material", null, () =>
        {
            _materials.RemoveAt(id - 1);
            foreach (var o in _objects.Values.ToList())
            {
                var mesh = MaterialOps.AfterRemoval(o.Mesh, id);
                if (!ReferenceEquals(mesh, o.Mesh))
                    _objects[o.Id] = o with { Mesh = mesh };
            }
        });
        return true;
    }

    /// <summary>Replaces the meshes of several objects in one undo step (an editing operation applied to whole objects).</summary>
    public void ReplaceMeshes(IEnumerable<(int Id, PolyMesh Mesh)> changes, string name)
    {
        var list = changes.Where(c => _objects.ContainsKey(c.Id) && !_objects[c.Id].Mesh.Equals(c.Mesh)).ToList();
        if (list.Count == 0)
            return;
        Edit(name, null, () =>
        {
            foreach (var (id, mesh) in list)
                _objects[id] = _objects[id] with { Mesh = mesh, Primitive = null };
        });
        RaiseSubObjectIfChanged(ValidateSubObject);
    }

    /// <summary>
    /// Gives one object a new mesh and deletes the others (the result of a boolean operation); one undo step. The kept object is selected.
    /// </summary>
    public void Combine(int keepId, PolyMesh mesh, IEnumerable<int> removeIds, string name)
    {
        if (!_objects.TryGetValue(keepId, out var kept))
            return;
        var remove = removeIds.Where(id => id != keepId && _objects.ContainsKey(id)).Distinct().ToList();
        Edit(name, null, () =>
        {
            _objects[keepId] = kept with { Mesh = mesh, Primitive = null };
            foreach (var id in remove)
            {
                _objects.Remove(id);
                _order.Remove(id);
            }
            SetSelectionCore(new[] { keepId });
        });
        RaiseSubObjectIfChanged(ValidateSubObject);
    }

    /// <summary>Changes the parameters of a primitive object and rebuilds its mesh. Repeated changes of one object merge into one undo step.</summary>
    public void SetPrimitive(int id, PrimitiveParams primitive)
    {
        if (!_objects.TryGetValue(id, out var o) || o.Primitive == null || o.Primitive.Equals(primitive))
            return;
        Edit($"Modify {o.Name}", $"param:{id}", () => _objects[id] = o with { Primitive = primitive, Mesh = PrimitiveBuilder.Build(primitive) });
    }

    /// <summary>Drops the parameters: the mesh stays as it is and can be edited, but the primitive can no longer be re-parameterized.</summary>
    public void ConvertToPoly(IEnumerable<int> ids)
    {
        var list = ids.Where(id => _objects.TryGetValue(id, out var o) && o.Primitive != null).ToList();
        if (list.Count == 0)
            return;
        Edit("Convert to Editable Poly", null, () =>
        {
            foreach (var id in list)
                _objects[id] = _objects[id] with { Primitive = null };
        });
    }

    /// <summary>Replaces the whole document (opening a file) and clears the history.</summary>
    public void Load(IEnumerable<SceneObject> objects, IEnumerable<DocMaterial> materials, CoordinateConvention convention, string? filePath, TrimSheet? trimSheet = null, IReadOnlyDictionary<string, ViewBackdrop>? backdrops = null, Rig? rig = null, IReadOnlyDictionary<int, ObjectSkin>? skins = null)
    {
        _rig = rig;
        _skins.Clear();
        if (skins != null)
            foreach (var (id, skin) in skins)
                _skins[id] = skin;
        _backdrops.Clear();
        if (backdrops != null)
            foreach (var (view, backdrop) in backdrops)
                _backdrops[ViewBackdrop.KeyOf(view)] = backdrop;
        _backdropsDirty = false;
        _trimSheet = trimSheet?.Clone();
        _objects.Clear();
        _order.Clear();
        _selection.Clear();
        _materials.Clear();
        _materials.AddRange(materials);
        if (_materials.Count == 0)
            _materials.Add(new DocMaterial("Default", new Vector4(0.72f, 0.72f, 0.74f, 1f)));
        foreach (var o in objects)
        {
            _objects[o.Id] = o;
            _order.Add(o.Id);
        }
        _nextId = _order.Count == 0 ? 1 : _order.Max() + 1;
        _convention = convention;
        _conventionDirty = false;
        FilePath = filePath;
        _undo.Clear();
        _level = SubLevel.Object;
        _editObject = -1;
        _sub = SubSelection.Empty;
        BackdropsChanged?.Invoke();
        Changed?.Invoke();
        SelectionChanged?.Invoke();
        SubObjectChanged?.Invoke();
    }

    /// <summary>Starts over with an empty scene (File > New).</summary>
    public void Reset() => Load(Array.Empty<SceneObject>(), Array.Empty<DocMaterial>(), _convention, null);

    // ---- selection (not an undo step; undo restores the selection of the time before the edit) ----

    public void SetSelection(IEnumerable<int> ids)
    {
        var wanted = ids.Where(_objects.ContainsKey).ToHashSet();
        if (wanted.SetEquals(_selection))
            return;
        SetSelectionCore(wanted);
        _undo.BreakCoalescing();
        RaiseSubObjectIfChanged(ValidateSubObject);
        SelectionChanged?.Invoke();
    }

    // ---- sub-objects ----

    /// <summary>
    /// Starts editing the vertices, edges or polygons of the selected object (it must be the only one selected). A primitive is converted to
    /// an Editable Poly first (one undo step). Returns false and a reason when that is not possible. <see cref="SubLevel.Object"/> leaves.
    /// </summary>
    public bool EnterSubObject(SubLevel level, out string? message)
    {
        message = null;
        if (level == SubLevel.Object)
        {
            ExitSubObject();
            return true;
        }
        if (_selection.Count != 1)
        {
            message = "Select a single object to edit its vertices, edges and polygons.";
            return false;
        }
        int id = _selection.First();
        var o = _objects[id];
        if (o.Mesh.Faces.Count == 0)
        {
            message = $"{o.Name} has no polygons.";
            return false;
        }
        if (o.Primitive != null)
        {
            ConvertToPoly(new[] { id });
            message = $"{o.Name} was converted to an Editable Poly.";
        }
        RaiseSubObjectIfChanged(() =>
        {
            if (_editObject != id)
                _sub = SubSelection.Empty;
            _editObject = id;
            _level = level;
        });
        return true;
    }

    public void ExitSubObject() => RaiseSubObjectIfChanged(() =>
    {
        _level = SubLevel.Object;
        _editObject = -1;
        _sub = SubSelection.Empty;
    });

    /// <summary>Replaces the sub-object selection. Not an undo step, but it ends the merging of the edits before it.</summary>
    public void SetSubSelection(SubSelection selection)
    {
        if (_level == SubLevel.Object || !_objects.TryGetValue(_editObject, out var o))
            return;
        var clamped = selection.Clamp(o.Mesh);
        if (clamped.Equals(_sub))
            return;
        _sub = clamped;
        _undo.BreakCoalescing();
        SubObjectChanged?.Invoke();
    }

    /// <summary>
    /// Moves vertices of an object (local positions). Topology, UVs and materials stay. Repeated calls with the same
    /// <paramref name="coalesceKey"/> are one undo step.
    /// </summary>
    public void SetVertexPositions(int id, IReadOnlyDictionary<int, Vector3> positions, string name = "Move", string? coalesceKey = null)
    {
        if (!_objects.TryGetValue(id, out var o) || positions.Count == 0)
            return;
        var list = o.Mesh.Positions.ToArray();
        bool changed = false;
        foreach (var (v, p) in positions)
        {
            if (v >= 0 && v < list.Length && list[v] != p)
            {
                list[v] = p;
                changed = true;
            }
        }
        if (!changed)
            return;
        var mesh = new PolyMesh(list, o.Mesh.Faces);
        Edit(name, coalesceKey, () => _objects[id] = o with { Mesh = mesh, Primitive = null });
    }

    /// <summary>Ends the merging of the edits before this point, so the next edit with the same key is a new undo step.</summary>
    public void BreakCoalescing() => _undo.BreakCoalescing();

    /// <summary>
    /// Replaces the mesh of an object (the result of an editing operation) together with the sub-object selection to show afterwards.
    /// Repeated calls with the same <paramref name="coalesceKey"/> are one undo step; undo restores mesh and selection.
    /// </summary>
    public void ReplaceMesh(int id, PolyMesh mesh, SubSelection selection, string name, string? coalesceKey = null)
    {
        if (!_objects.TryGetValue(id, out var o))
            return;
        var sub = (_level != SubLevel.Object && _editObject == id) ? selection.Clamp(mesh) : _sub;
        var before = _sub;
        Edit(name, coalesceKey, () =>
        {
            _objects[id] = o with { Mesh = mesh, Primitive = null };
            _sub = sub;
        });
        if (!before.Equals(_sub))
            SubObjectChanged?.Invoke();
    }

    /// <summary>
    /// Moves polygons of an object into a new object with the same transform (one undo step). The new object is selected, the sub-object
    /// level ends. Returns null when nothing can be detached (no polygons, or all of them).
    /// </summary>
    public SceneObject? Detach(int id, IEnumerable<int> faces, string? newName = null)
    {
        if (!_objects.TryGetValue(id, out var o))
            return null;
        var picked = faces.Where(f => f >= 0 && f < o.Mesh.Faces.Count).Distinct().ToList();
        if (picked.Count == 0 || picked.Count == o.Mesh.Faces.Count)
            return null;
        var (extracted, remainder) = MeshMerge.Extract(o.Mesh, picked);
        SceneObject? created = null;
        Edit("Detach", null, () =>
        {
            _objects[id] = o with { Mesh = remainder, Primitive = null };
            created = Add(UniqueName(newName ?? "Object"), extracted, null, o.Position, o.Rotation, o.Scale);
            SetSelectionCore(new[] { created.Id });
        });
        RaiseSubObjectIfChanged(ValidateSubObject);
        SelectionChanged?.Invoke();
        return created;
    }

    /// <summary>Merges the other objects into the first one given (one undo step) and selects it. Returns null with fewer than two objects.</summary>
    public SceneObject? Attach(IEnumerable<int> ids)
    {
        var list = ids.Where(_objects.ContainsKey).Distinct().ToList();
        if (list.Count < 2)
            return null;
        var target = _objects[list[0]];
        if (!Matrix4x4.Invert(target.LocalToWorld, out var worldToTarget))
            return null;
        var mesh = target.Mesh;
        foreach (var other in list.Skip(1).Select(i => _objects[i]))
            mesh = MeshMerge.Attach(mesh, other.Mesh, other.LocalToWorld * worldToTarget);
        Edit("Attach", null, () =>
        {
            _objects[target.Id] = target with { Mesh = mesh, Primitive = null };
            foreach (var id in list.Skip(1))
            {
                _objects.Remove(id);
                _order.Remove(id);
            }
            SetSelectionCore(new[] { target.Id });
        });
        RaiseSubObjectIfChanged(ValidateSubObject);
        SelectionChanged?.Invoke();
        return _objects[target.Id];
    }

    /// <summary>Leaves the sub-object level when its object is gone or no longer the only selected one, and drops indices that no longer exist.</summary>
    private void ValidateSubObject()
    {
        if (_level == SubLevel.Object)
            return;
        if (!_objects.TryGetValue(_editObject, out var o) || _selection.Count != 1 || !_selection.Contains(_editObject))
        {
            _level = SubLevel.Object;
            _editObject = -1;
            _sub = SubSelection.Empty;
            return;
        }
        _sub = _sub.Clamp(o.Mesh);
    }

    private void RaiseSubObjectIfChanged(Action change)
    {
        var (level, id, sub) = (_level, _editObject, _sub);
        change();
        if (level != _level || id != _editObject || !sub.Equals(_sub))
            SubObjectChanged?.Invoke();
    }

    public void SelectAll() => SetSelection(_order);

    public void SelectNone() => SetSelection(Array.Empty<int>());

    // ---- internals ----

    private SceneObject Add(string name, PolyMesh mesh, PrimitiveParams? primitive, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        int id = _nextId++;
        var o = new SceneObject(id, name, position, rotation, scale, mesh, primitive, Palette[(id - 1) % Palette.Length]);
        _objects[id] = o;
        _order.Add(id);
        return o;
    }

    private void SetSelectionCore(IEnumerable<int> ids)
    {
        var list = ids.ToList();
        _selection.Clear();
        foreach (var id in list)
            _selection.Add(id);
    }

    /// <summary>A name like "Box001" that no object has yet.</summary>
    public string UniqueName(string baseName)
    {
        var pattern = new Regex("^" + Regex.Escape(baseName) + @"(\d+)$");
        int max = 0;
        foreach (var o in _objects.Values)
        {
            var m = pattern.Match(o.Name);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n))
                max = Math.Max(max, n);
        }
        return $"{baseName}{max + 1:000}";
    }

    private void Edit(string name, string? key, Action change)
    {
        var transaction = _undo.Begin(name, key);
        try
        {
            change();
            transaction.Commit();
        }
        catch
        {
            transaction.Cancel();
            throw;
        }
        if (!transaction.IsNested)
        {
            Changed?.Invoke();
            SelectionChanged?.Invoke();
        }
    }

    private bool Run(Func<bool> action)
    {
        var before = _selection.ToArray();
        var (level, editId, sub) = (_level, _editObject, _sub);
        if (!action())
            return false;
        ValidateSubObject();
        Changed?.Invoke();
        if (level != _level || editId != _editObject || !sub.Equals(_sub))
            SubObjectChanged?.Invoke();
        if (!before.AsSpan().SequenceEqual(_selection.ToArray()))
            SelectionChanged?.Invoke();
        return true;
    }

    private object Capture() => new State
    {
        Objects = _order.Select(id => _objects[id]).ToArray(),
        Materials = _materials.ToArray(),
        Selection = _selection.ToArray(),
        NextId = _nextId,
        Sub = _sub,
        Sheet = _trimSheet,
        Rig = _rig,
        Skins = new Dictionary<int, ObjectSkin>(_skins),
    };

    private void Restore(State state)
    {
        _objects.Clear();
        _order.Clear();
        foreach (var o in state.Objects)
        {
            _objects[o.Id] = o;
            _order.Add(o.Id);
        }
        _materials.Clear();
        _materials.AddRange(state.Materials);
        SetSelectionCore(state.Selection);
        _nextId = state.NextId;
        _sub = state.Sub;
        _trimSheet = state.Sheet;
        _rig = state.Rig;
        _skins.Clear();
        foreach (var (id, skin) in state.Skins)
            _skins[id] = skin;
    }

    private static bool SameContent(object a, object b)
    {
        var x = (State)a;
        var y = (State)b;
        return x.Objects.AsSpan().SequenceEqual(y.Objects) && x.Materials.AsSpan().SequenceEqual(y.Materials) && SameSheet(x.Sheet, y.Sheet)
            && ReferenceEquals(x.Rig, y.Rig) && x.Skins.Count == y.Skins.Count && x.Skins.All(p => y.Skins.TryGetValue(p.Key, out var other) && ReferenceEquals(p.Value, other));
    }

    private static bool SameSheet(TrimSheet? a, TrimSheet? b)
    {
        if (a == null || b == null)
            return a == null && b == null;
        return a.SameLayout(b) && a.Albedo == b.Albedo && a.Normal == b.Normal;
    }
}
