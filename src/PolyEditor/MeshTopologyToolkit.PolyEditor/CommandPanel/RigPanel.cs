using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Rigging.Fitting;
using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The Rig tab: auto rig, the skeleton (bone list and editing), skinning and posing.</summary>
internal sealed class RigPanel : StackPanel
{
    private readonly PolyDocument _document;
    private readonly EditorState _state;
    private readonly Action<string> _prompt;
    private readonly ComboBox _template = new() { ItemsSource = RigOps.Templates.Select(t => t == SkeletonType.Human ? "Human (auto fit)" : t.ToString()).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _fingers = new() { ItemsSource = new[] { "Fingers: auto", "Fingers: full", "Fingers: none" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _head = new() { Content = "Head weight correction (chibi)" };
    private readonly ListBox _bones = new() { MaxHeight = 260, MinHeight = 80 };
    private readonly TextBox _name = new() { Watermark = "Bone name", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _skinStatus = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.8 };
    private readonly ToggleButton _edit = new() { Content = "Edit Bones", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ToggleButton _pose = new() { Content = "Pose Mode", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _show = new() { Content = "Show bones" };
    private readonly CheckBox _paint = new() { Content = "Paint weights (drag in the viewport)" };
    private readonly ComboBox _brush = new() { ItemsSource = Enum.GetNames<WeightPaintMode>(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _radius = new() { Value = 40, Minimum = 5, Maximum = 400, Increment = 5, FormatString = "0", ShowButtonSpinner = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _strength = new() { Value = 0.25m, Minimum = 0.01m, Maximum = 1, Increment = 0.05m, FormatString = "0.##", ShowButtonSpinner = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown _prune = new() { Value = 0.05m, Minimum = 0, Maximum = 0.5m, Increment = 0.01m, FormatString = "0.##", ShowButtonSpinner = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _weights = new() { Content = "Show weights of the selected bone" };
    private bool _refreshing;
    private List<int> _listed = new();

    public RigPanel(PolyDocument document, EditorState state, Action<string> prompt)
    {
        _document = document;
        _state = state;
        _prompt = prompt;
        Spacing = 4;
        Margin = new Thickness(6);

        var auto = new StackPanel { Spacing = 4 };
        auto.Children.Add(new TextBlock { Text = "Fits a skeleton to the selected meshes (or all, when nothing is selected) and skins them. Human fits itself; the other templates are placed on the bounds, then adjust the bones and press Skin.", Opacity = 0.6, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        auto.Children.Add(_template);
        auto.Children.Add(_fingers);
        auto.Children.Add(_head);
        auto.Children.Add(Button("Auto Rig", AutoRig));
        Children.Add(Section.Create("Auto Rig", auto));

        var skeleton = new StackPanel { Spacing = 4 };
        skeleton.Children.Add(_show);
        skeleton.Children.Add(_edit);
        skeleton.Children.Add(new TextBlock { Text = "Click a bone in the viewport or the list; Move drags its joint.", Opacity = 0.6, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        skeleton.Children.Add(_bones);
        skeleton.Children.Add(_name);
        var row = new WrapPanel();
        row.Children.Add(Button("Add Child", AddBone));
        row.Children.Add(Button("Delete", DeleteBone));
        row.Children.Add(Button("Mirror", MirrorBone));
        row.Children.Add(Button("Remove Rig", RemoveRig));
        skeleton.Children.Add(row);
        Children.Add(Section.Create("Skeleton", skeleton));

        var skin = new StackPanel { Spacing = 4 };
        skin.Children.Add(_skinStatus);
        skin.Children.Add(_weights);
        var skinRow = new WrapPanel();
        skinRow.Children.Add(Button("Skin Selected", SkinSelected));
        skinRow.Children.Add(Button("Unbind", Unbind));
        skin.Children.Add(skinRow);
        Children.Add(Section.Create("Skin", skin));

        var tools = new StackPanel { Spacing = 4 };
        tools.Children.Add(new TextBlock { Text = "Select a bone and a skinned object. Weights stay normalized with at most four influences per vertex.", Opacity = 0.6, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        tools.Children.Add(_paint);
        tools.Children.Add(_brush);
        tools.Children.Add(Labeled("Radius (px)", _radius));
        tools.Children.Add(Labeled("Strength", _strength));
        tools.Children.Add(Labeled("Prune below", _prune));
        var toolRow = new WrapPanel();
        toolRow.Children.Add(Button("Normalize", () => EditSkins("Normalize", SkinOps.Normalize)));
        toolRow.Children.Add(Button("Prune", () => EditSkins("Prune", s => SkinOps.Prune(s, (float)(_prune.Value ?? 0.05m)))));
        toolRow.Children.Add(Button("Limit to 2", () => EditSkins("Limit Influences", s => SkinOps.Limit(s, 2))));
        toolRow.Children.Add(Button("Mirror +X to -X", MirrorWeights));
        tools.Children.Add(toolRow);
        Children.Add(Section.Create("Weight Tools", tools));

        var pose = new StackPanel { Spacing = 4 };
        pose.Children.Add(_pose);
        pose.Children.Add(new TextBlock { Text = "In pose mode the Rotate tool turns the selected bone and the skinned meshes follow.", Opacity = 0.6, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var poseRow = new WrapPanel();
        poseRow.Children.Add(Button("Reset Bone", ResetBonePose));
        poseRow.Children.Add(Button("Reset Pose", ResetPose));
        pose.Children.Add(poseRow);
        Children.Add(Section.Create("Pose", pose));

        _show.IsCheckedChanged += (_, _) => { if (!_refreshing) _state.ShowBones = _show.IsChecked == true; };
        _edit.IsCheckedChanged += (_, _) => { if (!_refreshing) _state.EditBones = _edit.IsChecked == true; };
        _paint.IsCheckedChanged += (_, _) => { if (!_refreshing) _state.PaintWeights = _paint.IsChecked == true; };
        _brush.SelectionChanged += (_, _) => { if (!_refreshing && _brush.SelectedIndex >= 0) _state.BrushMode = (WeightPaintMode)_brush.SelectedIndex; };
        _radius.ValueChanged += (_, _) => { if (!_refreshing) _state.BrushRadius = (float)(_radius.Value ?? 40m); };
        _strength.ValueChanged += (_, _) => { if (!_refreshing) _state.BrushStrength = (float)(_strength.Value ?? 0.25m); };
        _weights.IsCheckedChanged += (_, _) => { if (!_refreshing) _state.ViewWeights = _weights.IsChecked == true; };
        _pose.IsCheckedChanged += (_, _) => { if (!_refreshing) _state.PoseMode = _pose.IsChecked == true; };
        _bones.SelectionChanged += (_, _) =>
        {
            if (_refreshing)
                return;
            int index = _bones.SelectedIndex;
            _state.SelectedBone = index >= 0 && index < _listed.Count ? _listed[index] : -1;
        };
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitName(); };
        _name.LostFocus += (_, _) => CommitName();

        document.Changed += Refresh;
        state.Changed += Refresh;
        Refresh();
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4) };
        button.Click += (_, _) => click();
        return button;
    }

    private IReadOnlyList<SceneObject> Targets()
    {
        var selected = _document.SelectedObjects;
        return selected.Count > 0 ? selected : _document.Objects.ToList();
    }

    public void AutoRig()
    {
        var targets = Targets().Where(o => o.Mesh.Faces.Count > 0).ToList();
        if (targets.Count == 0)
        {
            _prompt("Select the meshes of the character first.");
            return;
        }
        var type = RigOps.Templates[Math.Max(0, _template.SelectedIndex)];
        try
        {
            if (type == SkeletonType.Human)
            {
                var fit = new FitOptions { Fingers = _fingers.SelectedIndex switch { 1 => FingerMode.Full, 2 => FingerMode.None, _ => FingerMode.Auto } };
                var result = RigOps.AutoRigHuman(targets, fit, new SkinningOptions { HeadWeightCorrection = _head.IsChecked == true });
                _document.SetSkins(result.Skins.ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), result.Rig, true, "Auto Rig");
                _state.SelectedBone = -1;
                _prompt(result.Warnings.Count == 0 ? $"Auto rig done: {result.Rig.Bones.Count} bones." : $"Auto rig done with {result.Warnings.Count} warning(s): {result.Warnings[0]}");
            }
            else
            {
                var bounds = new BoundingBox3(targets.SelectMany(o => o.Mesh.Positions.Select(p => Vector3.Transform(p, o.LocalToWorld))));
                var rig = RigOps.PlaceTemplate(type, bounds);
                _document.SetSkins(new Dictionary<int, ObjectSkin?>(), rig, true, "Place Skeleton");
                _state.EditBones = true;
                _state.SelectedBone = -1;
                _prompt($"{type} skeleton placed on the meshes. Adjust the bones, then press Skin Selected.");
            }
        }
        catch (Exception e)
        {
            _prompt("Auto rig failed: " + e.Message);
        }
    }

    public void SkinSelected()
    {
        if (_document.Rig is not { } rig)
        {
            _prompt("There is no skeleton: run Auto Rig first.");
            return;
        }
        var targets = Targets().Where(o => o.Mesh.Faces.Count > 0).ToList();
        try
        {
            var skins = RigOps.Skin(targets, rig.ClearPose(), new SkinningOptions { HeadWeightCorrection = _head.IsChecked == true });
            _document.SetSkins(skins.ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), name: "Skin");
            _prompt($"Skinned {skins.Count} object(s).");
        }
        catch (Exception e)
        {
            _prompt("Skinning failed: " + e.Message);
        }
    }

    private static Control Labeled(string label, Control field)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(field, 1);
        grid.Children.Add(field);
        return grid;
    }

    private void EditSkins(string name, Func<ObjectSkin, ObjectSkin> edit)
    {
        var changes = new Dictionary<int, ObjectSkin?>();
        foreach (var o in Targets())
            if (_document.ValidSkin(o.Id) is { } skin)
                changes[o.Id] = edit(skin);
        if (changes.Count == 0)
        {
            _prompt("No skinned objects: run Auto Rig or Skin Selected first.");
            return;
        }
        _document.SetSkins(changes, name: name);
        _prompt(name + " done.");
    }

    private void MirrorWeights()
    {
        if (_document.Rig is not { } rig)
            return;
        var changes = new Dictionary<int, ObjectSkin?>();
        foreach (var o in Targets())
            if (_document.ValidSkin(o.Id) is { } skin)
                changes[o.Id] = SkinOps.MirrorPositiveToNegative(skin, o.Mesh, o.LocalToWorld, rig);
        if (changes.Count == 0)
            _prompt("No skinned objects to mirror.");
        else
        {
            _document.SetSkins(changes, name: "Mirror Weights");
            _prompt("Weights of the +X side copied to the -X side.");
        }
    }

    private void Unbind()
    {
        var ids = Targets().Where(o => _document.Skins.ContainsKey(o.Id)).Select(o => o.Id).ToList();
        if (ids.Count == 0)
            return;
        _document.SetSkins(ids.ToDictionary(id => id, id => (ObjectSkin?)null), name: "Unbind");
        _prompt($"Unbound {ids.Count} object(s).");
    }

    private void RemoveRig()
    {
        if (_document.Rig == null)
            return;
        _document.SetSkins(_document.Skins.Keys.ToDictionary(id => id, id => (ObjectSkin?)null), null, true, "Remove Rig");
        _state.SelectedBone = -1;
        _state.PoseMode = false;
        _state.EditBones = false;
        _prompt("Rig removed.");
    }

    private void AddBone()
    {
        var rig = _document.Rig ?? new Rig(Array.Empty<RigBone>());
        int parent = rig.Find(_state.SelectedBone) != null ? _state.SelectedBone : -1;
        var position = parent >= 0 ? rig.WorldRestPosition(parent) + new Vector3(0f, 0.15f, 0f) : Targets().Count > 0 ? Targets()[0].Position : Vector3.Zero;
        var added = rig.AddBone(parent >= 0 ? "bone" + rig.NextId : "root", parent, position, out var id);
        _document.SetRig(added, "Add Bone");
        _state.SelectedBone = id;
        _state.EditBones = true;
    }

    private void DeleteBone()
    {
        if (_document.Rig is { } rig && rig.Find(_state.SelectedBone) != null)
        {
            _document.SetRig(rig.RemoveBone(_state.SelectedBone), "Delete Bone");
            _state.SelectedBone = -1;
            _prompt("Bone deleted. Press Skin Selected to rebuild the weights.");
        }
    }

    private void MirrorBone()
    {
        if (_document.Rig is not { } rig || rig.Find(_state.SelectedBone) == null)
            return;
        var mirrored = RigOps.MirrorBone(rig, _state.SelectedBone);
        if (ReferenceEquals(mirrored, rig))
            _prompt("This bone has no left/right counterpart.");
        else
            _document.SetRig(mirrored, "Mirror Bone");
    }

    private void ResetBonePose()
    {
        if (_document.Rig is { } rig && rig.IsPosed)
            _document.SetRig(rig.WithBonePose(_state.SelectedBone, Quaternion.Identity), "Reset Bone");
    }

    private void ResetPose()
    {
        if (_document.Rig is { IsPosed: true } rig)
            _document.SetRig(rig.ClearPose(), "Reset Pose");
    }

    private void CommitName()
    {
        if (_refreshing || _document.Rig is not { } rig || rig.Find(_state.SelectedBone) is not { } bone)
            return;
        var text = _name.Text?.Trim();
        if (!string.IsNullOrEmpty(text) && text != bone.Name)
            _document.SetRig(rig.Rename(bone.Id, text), "Rename Bone");
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            var rig = _document.Rig;
            _show.IsChecked = _state.ShowBones;
            _edit.IsChecked = _state.EditBones;
            _pose.IsChecked = _state.PoseMode;
            _weights.IsChecked = _state.ViewWeights;
            _paint.IsChecked = _state.PaintWeights;
            _brush.SelectedIndex = (int)_state.BrushMode;
            var items = new List<string>();
            var ids = new List<int>();
            if (rig != null)
            {
                int Depth(RigBone b)
                {
                    int d = 0;
                    for (var p = b; p.Parent >= 0 && rig.Find(p.Parent) is { } parent; p = parent)
                        ++d;
                    return d;
                }
                foreach (var b in rig.Bones)
                {
                    items.Add(new string(' ', Depth(b) * 2) + b.Name);
                    ids.Add(b.Id);
                }
            }
            if (!items.SequenceEqual(_bones.Items.OfType<string>()))
                _bones.ItemsSource = items;
            _listed = ids;
            _bones.SelectedIndex = ids.IndexOf(_state.SelectedBone);
            _name.Text = rig?.Find(_state.SelectedBone)?.Name ?? string.Empty;

            if (rig == null)
                _skinStatus.Text = "No skeleton.";
            else
            {
                int skinned = _document.Skins.Count(p => _document.ValidSkin(p.Key) != null);
                int stale = _document.Skins.Count - skinned;
                _skinStatus.Text = $"{rig.Bones.Count} bones. {skinned} skinned object(s)" + (stale > 0 ? $", {stale} stale (topology changed: Skin Selected again)." : ".");
            }
        }
        finally
        {
            _refreshing = false;
        }
    }
}
