using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.EditablePoly.Input;
using MeshTopologyToolkit.PolyEditor.Commands;
using MeshTopologyToolkit.PolyEditor.CommandPanel;
using MeshTopologyToolkit.PolyEditor.Dialogs;
using MeshTopologyToolkit.PolyEditor.DocumentView;
using MeshTopologyToolkit.PolyEditor.Settings;
using MeshTopologyToolkit.PolyEditor.Tools;
using MeshTopologyToolkit.PolyEditor.Input;
using MeshTopologyToolkit.PolyEditor.Viewport;
using MeshTopologyToolkit.Viewer.Camera;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor;

/// <summary>Main window: menu, main toolbar, the viewport with the command panel on its right, and the status bar, arranged like 3ds Max.</summary>
internal sealed class MainWindow : Window
{
    private const string BaseTitle = "Poly Editor";

    private readonly EditorState _state = new();
    private readonly PolyDocument _document = new();
    private readonly AppSettings _settings = new();
    private ViewportHost _host = null!;
    private DocumentViewBridge? _bridge => _host?.Active.Bridge;
    private ViewportTools? _tools => _host?.Active.Tools;
    private readonly TypeInController _typeIn;
    private readonly OperationCaddy _caddy;
    private TransformTypeInWindow? _typeInWindow;
    private bool _closeConfirmed;
    private readonly MenuItem _recentMenu = new() { Header = "Recent _Files" };
    private readonly MenuItem _historyMenu = new() { Header = "Undo _History" };
    private readonly CommandRegistry _commands = new();
    private readonly KeyMapService _keys = new();
    private ViewportPanel _viewport => _host.Active.Panel;
    private readonly StatusBar _status = new();
    private readonly List<(MenuItem Item, EditorCommand Command)> _menuItems = new();
    private readonly List<(ToggleButton Button, EditorCommand Command)> _toggles = new();
    private readonly List<(Button Button, EditorCommand Command, string Tip)> _buttons = new();
    private readonly ComboBox _refCoords = new() { ItemsSource = Enum.GetValues<RefCoordSystem>(), MinWidth = 90 };
    private readonly ComboBox _pivot = new() { ItemsSource = new[] { "Pivot", "Selection Center", "Transform Center" }, MinWidth = 140 };
    private readonly ComboBox _convention = new() { ItemsSource = CoordinateConvention.Presets, MinWidth = 110 };
    private readonly List<(MenuItem Item, CoordinateConvention Convention)> _conventionItems = new();
    private readonly List<(MenuItem Item, CameraNavigation Navigation)> _navigationItems = new();
    private bool _updating;

    public MainWindow(string? startFile = null)
    {
        Title = BaseTitle;
        _typeIn = new TypeInController(_document, () => _state.DisplayConvention);
        _caddy = new OperationCaddy(_document);
        if (Environment.GetEnvironmentVariable("POLYEDIT_TRACE") == "1")
        {
            var log = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeshTopologyToolkit", "PolyEditor", "trace.log");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(log)!);
            void Log(string text) => System.IO.File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} {text}\n");
            _document.SelectionChanged += () => Log($"selection = [{string.Join(",", _document.Selection)}]\n{Environment.StackTrace}\n");
            string Chain(object? source)
            {
                var names = new List<string>();
                for (var v = source as Avalonia.Visual; v != null && names.Count < 8; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
                    names.Add(v.GetType().Name + (v is Avalonia.Controls.Control { Name: { Length: > 0 } n } ? $"#{n}" : string.Empty));
                return string.Join(" < ", names);
            }
            string Rect(Avalonia.Visual v)
            {
                var o = v.TranslatePoint(default, this) ?? default;
                return $"({o.X:0},{o.Y:0} {v.Bounds.Width:0}x{v.Bounds.Height:0})";
            }
            AddHandler(PointerPressedEvent, (_, e) => Log($"pointer pressed {e.GetCurrentPoint(this).Properties.PointerUpdateKind} at window {e.GetPosition(this)} source: {Chain(e.Source)} | window {Bounds.Width:0}x{Bounds.Height:0} viewer {Rect(_viewport.Viewer)} viewport {Rect(_viewport)} status {Rect(_status)} fields {Rect(_status.Fields)} fieldsEnabled {_status.Fields.Children.OfType<Avalonia.Controls.TextBox>().Select(t => t.IsEnabled).FirstOrDefault()} | captured: {e.Pointer.Captured?.GetType().Name ?? "none"} hit: {Chain(this.InputHitTest(e.GetPosition(this)))}"), RoutingStrategies.Tunnel, true);
            AddHandler(PointerReleasedEvent, (_, e) => Log($"pointer released {e.InitialPressMouseButton} source: {Chain(e.Source)} | captured: {e.Pointer.Captured?.GetType().Name ?? "none"}"), RoutingStrategies.Tunnel, true);
            AddHandler(PointerCaptureLostEvent, (_, e) => Log($"capture lost: {Chain(e.Source)}"), RoutingStrategies.Bubble, true);
            AddHandler(GotFocusEvent, (_, e) => Log($"got focus: {Chain(e.Source)}"), RoutingStrategies.Bubble, true);
            AddHandler(LostFocusEvent, (_, e) => Log($"lost focus: {Chain(e.Source)}"), RoutingStrategies.Bubble, true);
            Opened += (_, _) =>
            {
                var probe = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                probe.Tick += (_, _) =>
                {
                    probe.Stop();
                    double statusY = (_status.TranslatePoint(default, this)?.Y ?? 0) + _status.Bounds.Height / 2;
                    foreach (var (name, point) in new[] { ("status left", new Avalonia.Point(400, statusY)), ("status field", new Avalonia.Point(1400, statusY)), ("status just below viewer", new Avalonia.Point(900, (_status.TranslatePoint(default, this)?.Y ?? 0) + 3)), ("viewer", new Avalonia.Point(900, 500)) })
                        Log($"hit probe {name} {point}: {Chain(this.InputHitTest(point))}");
                };
                probe.Start();
                _viewport.Viewer.Clicked += (pt, m) => Log($"viewer Clicked at {pt} modifiers {m}");
                _viewport.Viewer.HostDragEnded += (pt, m) => Log($"viewer HostDragEnded at {pt}");
            };
        }
        _settings.Load();
        ApplySettingsToState();
        _keys.Load();
        _backdrops = new BackdropController(_document, _state, _status.ShowPrompt);
        _host = new ViewportHost(_document, _state, ConfigureCell, _settings.QuadLayout || Environment.GetEnvironmentVariable("POLYEDIT_QUAD") == "1");
        _host.AddOverlay(new OperationCaddyPanel(_caddy, _state));
        _creationPanel = new CreationPanel(_document);
        _host.AddOverlay(_creationPanel);
        _host.ActiveChanged += OnActiveViewportChanged;
        _host.LayoutChanged += () =>
        {
            _settings.QuadLayout = _host.IsQuad;
            _settings.Save();
            RefreshUi();
        };
        RegisterCommands();
        Content = BuildLayout();
        _caddy.Message += _status.ShowPrompt;
        _caddy.StateChanged += () =>
        {
            // The slice plane is dragged with a gizmo: open it with Move when no transform tool is chosen.
            if (_caddy.IsOpen && _caddy.Operation?.Id == "slice" && _state.Tool == ToolMode.Select)
                _state.Tool = ToolMode.Move;
        };
        var orbitMenu = new StackPanel { Spacing = 0 };
        foreach (var (id, mode) in new[] { (CommandIds.OrbitViewport, OrbitMode.Viewport), (CommandIds.OrbitSelected, OrbitMode.Selected), (CommandIds.OrbitSubObject, OrbitMode.SubObject) })
        {
            var command = _commands.Get(id);
            var item = new RadioButton { Content = command.Header.Replace("_", string.Empty), GroupName = "orbit", Margin = new Thickness(6, 2) };
            item.IsCheckedChanged += (_, _) =>
            {
                if (item.IsChecked == true && _state.OrbitMode != mode)
                    command.Execute();
            };
            _state.Changed += () => item.IsChecked = _state.OrbitMode == mode;
            item.IsChecked = _state.OrbitMode == mode;
            orbitMenu.Children.Add(item);
        }
        _status.SetNavigation(new Tools.NavigationBar(_state, () => _commands.Run(CommandIds.ViewZoomExtents), () => _commands.Run(CommandIds.ViewMaximize), orbitMenu));
        _status.Fields.Committed += v => _typeIn.Apply(CurrentKind, !_status.OffsetMode, v);
        _status.ModeChanged += RefreshTypeIn;

        _state.Changed += OnStateChanged;
        _document.Changed += OnDocumentChanged;
        _document.SelectionChanged += OnDocumentChanged;
        _document.SubObjectChanged += OnSubObjectChanged;
        _document.SubObjectChanged += SyncUvSelection;
        _document.HistoryChanged += OnDocumentChanged;
        _keys.Reloaded += RefreshUi;
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        Opened += (_, _) =>
        {
            _viewport.Viewer.Focus();
            if (_keys.Problems.Count > 0)
                _status.ShowPrompt(_keys.Problems[0]);
            if (startFile != null)
                RunAsync(() => OpenFile(startFile));
            else
                RunAsync(OfferAutosaveRestore);
            StartAutosave();
        };
        OnStateChanged();
        OnDocumentChanged();
    }

    private void ApplyPivot(string name, Func<SceneObject, PivotResult?> make)
    {
        var changes = new List<(int, System.Numerics.Vector3, System.Numerics.Quaternion, System.Numerics.Vector3, PolyMesh)>();
        foreach (var o in _document.SelectedObjects)
            if (make(o) is { } r)
                changes.Add((o.Id, r.Position, r.Rotation, r.Scale, r.Mesh));
        _document.SetPivots(changes, name);
        _status.ShowPrompt(name + " done.");
    }

    /// <summary>Align: the selected object is the source, the next click on an object picks the target.</summary>
    private void StartAlign()
    {
        if (_document.SelectedObjects.Count != 1)
            return;
        int sourceId = _document.SelectedObjects[0].Id;
        _status.ShowPrompt("Align: click the target object (right click or Esc cancels).");
        _tools!.PickObjectOnce = async targetId =>
        {
            if (targetId == sourceId)
            {
                _status.ShowPrompt("Pick another object.");
                _tools!.PickObjectOnce = null;
                return;
            }
            await AlignWindow.Show(this, _document, _state.Convention, sourceId, targetId);
            RefreshUi();
        };
    }

    /// <summary>Hooks the editor's handlers up to a viewport cell.</summary>
    private void ConfigureCell(ViewportCell cell)
    {
        cell.Tools.CommitOperation = _caddy.Commit;
        cell.Tools.Caddy = _caddy;
        _caddy.StateChanged += cell.Tools.Invalidate;
        _caddy.PreviewChanged += cell.Tools.Invalidate;
        cell.Tools.Prompt = _status.ShowPrompt;
        cell.Tools.ModeChanged += RefreshUi;
        cell.Panel.Viewer.Camera.Navigation = _state.Navigation;
        cell.Panel.Viewer.GridSpacing = _settings.GridSpacing;
        cell.Panel.Viewer.ShowAxes = _settings.ShowAxes;
        cell.Bridge.EdgedFaces = _settings.EdgedFaces;
        void SyncRig()
        {
            cell.Bridge.Posed = _state.PoseMode;
            cell.Bridge.WeightBone = _state.ViewWeights ? _state.SelectedBone : -1;
        }
        _state.Changed += SyncRig;
        SyncRig();
        cell.Panel.Viewer.RightClicked += (_, _) =>
        {
            if (cell.Tools.RightClick())
                RefreshUi();
        };
        cell.Panel.LabelsChanged += RefreshUi;
        _backdrops.Attach(cell);
        cell.Tools.PrimitiveCreated += id => _creationPanel?.Show(id);
        cell.Tools.CreationStarted += () => _creationPanel?.Hide();
    }

    /// <summary>Edit modes and drags belong to one viewport: leaving it ends them.</summary>
    private void OnActiveViewportChanged(ViewportCell previous, ViewportCell current)
    {
        previous.Tools.CancelDrag();
        if (previous.Tools.Mode != EditMode.None)
            previous.Tools.SetMode(EditMode.None);
        previous.Tools.PickVertexOnce = null;
        RefreshUi();
    }

    // ---- commands ----

    private void RegisterCommands()
    {
        void Tool(string id, string header, ToolMode tool) =>
            _commands.Add(new EditorCommand(id, header, () =>
            {
                _state.CreateKind = null;
                _state.Tool = tool;
            }) { IsChecked = () => _state.Tool == tool });
        Tool(CommandIds.ToolSelect, "_Select", ToolMode.Select);
        Tool(CommandIds.ToolMove, "Select and _Move", ToolMode.Move);
        Tool(CommandIds.ToolRotate, "Select and _Rotate", ToolMode.Rotate);
        Tool(CommandIds.ToolScale, "Select and S_cale", ToolMode.Scale);

        void View(string id, string header, ViewPreset view) =>
            _commands.Add(new EditorCommand(id, header, () => _viewport.Viewer.SetView(view)) { IsChecked = () => _viewport.Viewer.Camera.CurrentView == view });
        View(CommandIds.ViewPerspective, "_Perspective", ViewPreset.Perspective);
        View(CommandIds.ViewUser, "_User", ViewPreset.User);
        View(CommandIds.ViewTop, "_Top", ViewPreset.Top);
        View(CommandIds.ViewBottom, "_Bottom", ViewPreset.Bottom);
        View(CommandIds.ViewFront, "_Front", ViewPreset.Front);
        View(CommandIds.ViewBack, "Bac_k", ViewPreset.Back);
        View(CommandIds.ViewLeft, "_Left", ViewPreset.Left);
        View(CommandIds.ViewRight, "_Right", ViewPreset.Right);
        _commands.Add(new EditorCommand(CommandIds.ViewZoomExtents, "_Zoom Extents", ZoomToSelectionOrScene));
        _commands.Add(new EditorCommand(CommandIds.ViewWireframe, "_Wireframe", _viewport.ToggleWireframe)
        {
            IsChecked = () => _viewport.Viewer.ViewMode == Viewer.Rendering.ViewMode.Wireframe,
        });
        _commands.Add(new EditorCommand(CommandIds.ViewEdgedFaces, "_Edged Faces", () =>
        {
            bool on = !(_bridge?.EdgedFaces == true);
            _host.ForEach(c => c.Bridge.EdgedFaces = on);
            RefreshUi();
        })
        {
            IsChecked = () => _bridge?.EdgedFaces == true,
        });
        _commands.Add(new EditorCommand(CommandIds.ViewChecker, "_Checker Texture", () =>
        {
            bool on = !(_bridge?.ShowChecker == true);
            _host.ForEach(c => c.Bridge.ShowChecker = on);
            RefreshUi();
        })
        {
            IsChecked = () => _bridge?.ShowChecker == true,
        });
        _commands.Add(new EditorCommand(CommandIds.EditUvEditor, "_UV Editor", ShowUvEditor));
        _commands.Add(new EditorCommand(CommandIds.TrimAuto, "_Auto Trim", () => RunTrim("Auto Trim", (m, faces, sheet, s) => TrimOps.Auto(m, faces, sheet, null, s))));
        _commands.Add(new EditorCommand(CommandIds.TrimRefit, "_Refit Trim", () => RunTrim("Refit Trim", (m, faces, sheet, s) => TrimOps.Refit(m, faces, sheet, s))));
        _commands.Add(new EditorCommand(CommandIds.TrimCutBevels, "_Cut at Bevels", () => RunTrim("Cut at Bevels", (m, faces, sheet, s) => TrimOps.CutBevels(m, faces, sheet, s))));
        _commands.Add(new EditorCommand(CommandIds.TrimClear, "C_lear Trim", () => RunTrim("Clear Trim", (m, faces, sheet, s) => TrimOps.Clear(m, faces, s), giveTrimMaterial: false)));
        _commands.Add(new EditorCommand(CommandIds.TrimDefaultSheet, "_Default Trim Sheet", () =>
        {
            _document.SetTrimSheet(TrimActions.DefaultSheet());
            _status.ShowPrompt("Default trim sheet set.");
        }));
        _commands.Add(new EditorCommand(CommandIds.TrimLoadSheet, "_Load Trim Sheet...", () => _ = LoadTrimSheet()));
        void Orbit(string id, string header, OrbitMode mode) =>
            _commands.Add(new EditorCommand(id, header, () =>
            {
                _state.OrbitMode = mode;
                _settings.OrbitMode = mode.ToString();
                _settings.Save();
            }) { IsChecked = () => _state.OrbitMode == mode });
        Orbit(CommandIds.OrbitViewport, "_Orbit", OrbitMode.Viewport);
        Orbit(CommandIds.OrbitSelected, "Orbit S_elected", OrbitMode.Selected);
        Orbit(CommandIds.OrbitSubObject, "Orbit Sub-_Object", OrbitMode.SubObject);
        _commands.Add(new EditorCommand(CommandIds.ViewExplorer, "_Scene Panel", () => _explorer.IsCollapsed = !_explorer.IsCollapsed) { IsChecked = () => !_explorer.IsCollapsed });
        _commands.Add(new EditorCommand(CommandIds.ViewMaximize, "_Quad View", _host.ToggleMaximize) { IsChecked = () => _host.IsQuad });
        _commands.Add(new EditorCommand(CommandIds.ViewBackground, "Viewport _Background...", ShowBackgroundWindow));
        _commands.Add(new EditorCommand(CommandIds.ViewShowBackgrounds, "Show Back_grounds", () => _state.ShowBackgrounds = !_state.ShowBackgrounds) { IsChecked = () => _state.ShowBackgrounds });
        _commands.Add(new EditorCommand(CommandIds.RigAutoRig, "_Auto Rig Selected", () => _commandPanel!.ShowRig()?.AutoRig()));
        _commands.Add(new EditorCommand(CommandIds.RigSkin, "_Skin Selected", () => _commandPanel!.ShowRig()?.SkinSelected()) { CanExecute = () => _document.Rig != null });
        _commands.Add(new EditorCommand(CommandIds.RigShowBones, "Show _Bones", () => _state.ShowBones = !_state.ShowBones) { IsChecked = () => _state.ShowBones });
        _commands.Add(new EditorCommand(CommandIds.RigEditBones, "_Edit Bones", () => _state.EditBones = !_state.EditBones) { IsChecked = () => _state.EditBones, CanExecute = () => _document.Rig != null });
        _commands.Add(new EditorCommand(CommandIds.RigPoseMode, "_Pose Mode", () => _state.PoseMode = !_state.PoseMode) { IsChecked = () => _state.PoseMode, CanExecute = () => _document.Rig != null });
        _commands.Add(new EditorCommand(CommandIds.ViewGrid, "Show _Grid", () => _state.ShowGrid = !_state.ShowGrid) { IsChecked = () => _state.ShowGrid });

        _commands.Add(new EditorCommand(CommandIds.SnapToggle3D, "_3D Snap", () => _state.Snap3D = !_state.Snap3D) { IsChecked = () => _state.Snap3D });
        _commands.Add(new EditorCommand(CommandIds.SnapToggleAngle, "_Angle Snap", () => _state.SnapAngle = !_state.SnapAngle) { IsChecked = () => _state.SnapAngle });
        _commands.Add(new EditorCommand(CommandIds.SnapTogglePercent, "_Percent Snap", () => _state.SnapPercent = !_state.SnapPercent) { IsChecked = () => _state.SnapPercent });

        _commands.Add(new EditorCommand(CommandIds.EditUndo, "_Undo", () => _document.Undo())
        {
            CanExecute = () => _document.CanUndo,
            DynamicHeader = () => _document.CanUndo ? "_Undo " + _document.UndoNames[0] : "_Undo",
        });
        _commands.Add(new EditorCommand(CommandIds.EditRedo, "_Redo", () => _document.Redo())
        {
            CanExecute = () => _document.CanRedo,
            DynamicHeader = () => _document.CanRedo ? "_Redo " + _document.RedoNames[0] : "_Redo",
        });
        _commands.Add(new EditorCommand(CommandIds.EditDelete, "_Delete", () =>
        {
            if (_document.Level == SubLevel.Object)
                _document.Remove(_document.Selection.ToList());
            else
                _caddy.Run(EditOperations.Find("delete")!);
        })
        {
            CanExecute = () => _document.Level == SubLevel.Object ? _document.Selection.Count > 0 : _document.SubSelection.Count(_document.Level) > 0,
        });
        _commands.Add(new EditorCommand(CommandIds.EditSelectAll, "Select _All", () =>
        {
            if (_document.Level == SubLevel.Object)
                _document.SelectAll();
            else
                SubObjectActions.SelectAll(_document);
        }));
        _commands.Add(new EditorCommand(CommandIds.EditSelectNone, "Select _None", () =>
        {
            if (_document.Level == SubLevel.Object)
                _document.SelectNone();
            else
                SubObjectActions.SelectNone(_document);
        }));
        _commands.Add(new EditorCommand(CommandIds.EditCancel, "_Cancel", () =>
        {
            if (_state.NavTool != NavTool.None)
                _state.NavTool = NavTool.None;
            else if (_caddy.IsOpen)
                _caddy.Cancel();
            else if (_tools?.Mode != null && _tools.Mode != EditMode.None)
                _tools.SetMode(EditMode.None);
            else if (_tools?.IsPicking == true)
            {
                _tools.PickVertexOnce = null;
                _status.ShowPrompt("Cancelled.");
            }
            else if (_tools?.CancelDrag() != true)
                _state.CreateKind = null;
        })
        {
            CanExecute = () => _state.NavTool != NavTool.None || _state.CreateKind != null || _tools?.IsDragging == true || _caddy.IsOpen || _tools?.IsPicking == true || (_tools != null && _tools.Mode != EditMode.None),
        });
        _commands.Add(new EditorCommand(CommandIds.EditClone, "C_lone", () => _document.Clone(_document.Selection.ToList())) { CanExecute = () => _document.Selection.Count > 0 && _document.Level == SubLevel.Object });
        _commands.Add(new EditorCommand(CommandIds.EditSelectInvert, "Select _Invert", () =>
        {
            if (_document.Level == SubLevel.Object)
                _document.SetSelection(_document.Objects.Select(o => o.Id).Where(id => !_document.Selection.Contains(id)).ToList());
            else
                SubObjectActions.Invert(_document);
        }));
        _commands.Add(new EditorCommand(CommandIds.EditTypeIn, "_Transform Type-In...", ShowTypeInWindow) { CanExecute = () => _document.Selection.Count > 0 });
        _commands.Add(new EditorCommand(CommandIds.EditResetPosition, "Reset _Position", () => _document.ResetTransform(_document.Selection.ToList(), true, false, false)) { CanExecute = () => _document.Selection.Count > 0 && _document.Level == SubLevel.Object });
        _commands.Add(new EditorCommand(CommandIds.EditResetRotation, "Reset R_otation", () => _document.ResetTransform(_document.Selection.ToList(), false, true, false)) { CanExecute = () => _document.Selection.Count > 0 && _document.Level == SubLevel.Object });
        _commands.Add(new EditorCommand(CommandIds.EditResetScale, "Reset _Scale", () => _document.ResetTransform(_document.Selection.ToList(), false, false, true)) { CanExecute = () => _document.Selection.Count > 0 && _document.Level == SubLevel.Object });

        RegisterSubObjectCommands();

        _commands.Add(new EditorCommand(CommandIds.FileNew, "_New", () => RunAsync(NewScene)));
        _commands.Add(new EditorCommand(CommandIds.FileOpen, "_Open...", () => RunAsync(OpenScene)));
        _commands.Add(new EditorCommand(CommandIds.FileSave, "_Save", () => RunAsync(() => Save(false))));
        _commands.Add(new EditorCommand(CommandIds.FileSaveAs, "Save _As...", () => RunAsync(() => Save(true))));
        _commands.Add(new EditorCommand(CommandIds.FileImport, "_Import...", () => RunAsync(ImportModel)));
        _commands.Add(new EditorCommand(CommandIds.FileExport, "_Export...", () => RunAsync(() => ExportModel(false))) { CanExecute = () => _document.ObjectCount > 0 });
        _commands.Add(new EditorCommand(CommandIds.FileExportAgain, "Export A_gain", () => RunAsync(() => ExportModel(true))) { CanExecute = () => _document.ObjectCount > 0 && _settings.LastExportPath != null });
        _commands.Add(new EditorCommand(CommandIds.EditPreferences, "_Preferences...", () => RunAsync(ShowPreferences)));
        _commands.Add(new EditorCommand(CommandIds.BooleanUnion, "_Union", () => _status.ShowPrompt(ModelingActions.Boolean(_document, BooleanKind.Union, false))) { CanExecute = () => _document.SelectedObjects.Count >= 2 });
        _commands.Add(new EditorCommand(CommandIds.BooleanSubtract, "_Subtract", () => _status.ShowPrompt(ModelingActions.Boolean(_document, BooleanKind.Subtract, false))) { CanExecute = () => _document.SelectedObjects.Count >= 2 });
        _commands.Add(new EditorCommand(CommandIds.BooleanIntersect, "_Intersect", () => _status.ShowPrompt(ModelingActions.Boolean(_document, BooleanKind.Intersect, false))) { CanExecute = () => _document.SelectedObjects.Count >= 2 });
        void PivotCommand(string id, string header, Func<SceneObject, PivotResult?> make) => _commands.Add(new EditorCommand(id, header, () => ApplyPivot(header.Replace("_", string.Empty), make))
        {
            CanExecute = () => _document.Level == SubLevel.Object && _document.Selection.Count > 0,
        });
        PivotCommand(CommandIds.PivotCenter, "_Center Pivot to Object", PivotOps.CenterToObject);
        PivotCommand(CommandIds.PivotBottom, "Pivot to _Bottom Center", o => PivotOps.BottomCenter(o, _state.Convention));
        PivotCommand(CommandIds.PivotAlignWorld, "_Align Pivot to World", PivotOps.AlignToWorld);
        PivotCommand(CommandIds.PivotResetXForm, "_Reset XForm", PivotOps.ResetXForm);
        _commands.Add(new EditorCommand(CommandIds.PivotAffectOnly, "Affect _Pivot Only", () => _state.AffectPivotOnly = !_state.AffectPivotOnly) { IsChecked = () => _state.AffectPivotOnly });
        _commands.Add(new EditorCommand(CommandIds.ToolAlign, "A_lign...", StartAlign) { CanExecute = () => _document.Level == SubLevel.Object && _document.Selection.Count == 1 && _document.ObjectCount > 1 });
        _commands.Add(new EditorCommand(CommandIds.HelpAxisTest, "Add _Axis Test Object", () =>
        {
            _document.Import(AxisTestObject.Build(_state.Convention));
            _status.ShowPrompt("Added the axis test object: red = X, green = Y, blue = Z, yellow cube on the X bar. Export it and import it into your engine.");
        }));
    }

    private void RegisterSubObjectCommands()
    {
        void Level(string id, string header, SubLevel level) => _commands.Add(new EditorCommand(id, header, () =>
        {
            // Like the buttons of the Modify tab: the key of the current level turns it off, and any level lives on the Modify tab.
            if (level != SubLevel.Object && _document.Level == level)
                EnterLevel(SubLevel.Object);
            else
            {
                if (level != SubLevel.Object)
                    _state.CreateKind = null;
                    _commandPanel?.ShowModify();
                EnterLevel(level);
            }
        })
        {
            CanExecute = () => level == SubLevel.Object || _document.Selection.Count == 1,
            IsChecked = () => _document.Level == level,
        });
        Level(CommandIds.SubVertex, "_Vertex", SubLevel.Vertex);
        Level(CommandIds.SubEdge, "_Edge", SubLevel.Edge);
        Level(CommandIds.SubBorder, "_Border", SubLevel.Border);
        Level(CommandIds.SubPolygon, "_Polygon", SubLevel.Polygon);
        Level(CommandIds.SubElement, "E_lement", SubLevel.Element);
        Level(CommandIds.SubObject, "_Object Level", SubLevel.Object);

        void Convert(string id, string header, SubLevel level) => _commands.Add(new EditorCommand(id, header, () => SubObjectActions.ConvertTo(_document, level))
        {
            CanExecute = () => _document.Level != SubLevel.Object,
        });
        Convert(CommandIds.SubConvertVertex, "To V_ertex", SubLevel.Vertex);
        Convert(CommandIds.SubConvertEdge, "To E_dge", SubLevel.Edge);
        Convert(CommandIds.SubConvertBorder, "To B_order", SubLevel.Border);
        Convert(CommandIds.SubConvertPolygon, "To P_olygon", SubLevel.Polygon);
        Convert(CommandIds.SubConvertElement, "To El_ement", SubLevel.Element);

        _commands.Add(new EditorCommand(CommandIds.SubGrow, "_Grow", () => SubObjectActions.Grow(_document)) { CanExecute = () => _document.Level != SubLevel.Object });
        _commands.Add(new EditorCommand(CommandIds.SubShrink, "_Shrink", () => SubObjectActions.Shrink(_document)) { CanExecute = () => _document.Level != SubLevel.Object });
        _commands.Add(new EditorCommand(CommandIds.SubLoop, "_Loop", () => SubObjectActions.Loop(_document)) { CanExecute = () => _document.Level == SubLevel.Edge });
        _commands.Add(new EditorCommand(CommandIds.SubRing, "_Ring", () => SubObjectActions.Ring(_document)) { CanExecute = () => _document.Level == SubLevel.Edge });
        foreach (var op in EditOperations.All)
        {
            var captured = op;
            _commands.Add(new EditorCommand(EditOperations.CommandId(op.Id), "_" + op.Name, () => _caddy.Run(captured))
            {
                CanExecute = () => _document.Level != SubLevel.Object && captured.AppliesTo(_document.Level),
            });
        }
        void Mode(string id, string header, EditMode mode, Func<bool> can) => _commands.Add(new EditorCommand(id, header, () =>
        {
            _caddy.Ok();
            _tools?.SetMode(mode);
        })
        {
            CanExecute = can,
            IsChecked = () => _tools?.Mode == mode,
        });
        Mode(CommandIds.SubCut, "_Cut", EditMode.Cut, () => _document.Level != SubLevel.Object);
        Mode(CommandIds.SubQuickSlice, "_QuickSlice", EditMode.QuickSlice, () => _document.Level != SubLevel.Object);
        Mode(CommandIds.SubTargetWeld, "_Target Weld", EditMode.TargetWeld, () => _document.Level is SubLevel.Vertex or SubLevel.Edge);
        _commands.Add(new EditorCommand(CommandIds.SubWeldTarget, "Weld To _Target...", StartWeldTarget)
        {
            CanExecute = () => _document.Level == SubLevel.Vertex && _document.SubSelection.Vertices.Count > 0,
        });
        _commands.Add(new EditorCommand(CommandIds.SubDetach, "_Detach", DetachSelection)
        {
            CanExecute = () => _document.Level is SubLevel.Polygon or SubLevel.Element && _document.SubSelection.Faces.Count > 0,
        });
        _commands.Add(new EditorCommand(CommandIds.EditAttach, "_Attach", AttachSelection)
        {
            CanExecute = () => _document.Level == SubLevel.Object && _document.Selection.Count >= 2,
        });
        _commands.Add(new EditorCommand(CommandIds.SubIgnoreBackfacing, "_Ignore Backfacing", () => _state.IgnoreBackfacing = !_state.IgnoreBackfacing)
        {
            IsChecked = () => _state.IgnoreBackfacing,
        });
    }

    private void StartWeldTarget()
    {
        if (_tools == null)
            return;
        _caddy.Ok();
        _status.ShowPrompt("Click the vertex to weld the selected vertices to (Esc cancels).");
        _tools.PickVertexOnce = target => _caddy.Commit("Weld", (mesh, level, selection) => WeldOps.WeldTo(mesh, selection, target));
    }

    private void DetachSelection()
    {
        if (_document.EditObject is not { } o)
            return;
        _caddy.Ok();
        var created = _document.Detach(o.Id, _document.SubSelection.Faces, o.Name);
        _status.ShowPrompt(created == null ? "Nothing to detach: select some, but not all, of the polygons." : $"Detached into {created.Name}.");
    }

    private void AttachSelection()
    {
        var merged = _document.Attach(_document.SelectedObjects.Select(o => o.Id).ToList());
        _status.ShowPrompt(merged == null ? "Select two or more objects to attach." : $"Attached into {merged.Name}.");
    }

    /// <summary>Enters a sub-object level and tells the user when the object had to be converted or cannot be edited.</summary>
    private void EnterLevel(SubLevel level)
    {
        bool ok = _document.EnterSubObject(level, out var message);
        if (message != null)
            _status.ShowPrompt(message);
        else if (!ok)
            _status.ShowPrompt("Cannot edit sub-objects now.");
    }

    private void OnSubObjectChanged()
    {
        RefreshTypeIn();
        var level = _document.Level;
        _status.ShowPrompt(level == SubLevel.Object ? "Object level." : $"{level} level: {_document.SubSelection.Count(level)} selected.");
        RefreshUi();
    }

    private TransformKind CurrentKind => _state.Tool switch { ToolMode.Rotate => TransformKind.Rotate, ToolMode.Scale => TransformKind.Scale, _ => TransformKind.Move };

    /// <summary>Frames the selection, or the whole scene when nothing is selected.</summary>
    private void ZoomToSelectionOrScene()
    {
        var selected = _document.SelectedObjects.Where(o => !o.WorldBounds.IsEmpty).ToList();
        if (selected.Count == 0)
        {
            _viewport.Viewer.ZoomExtents();
            return;
        }
        var box = selected[0].WorldBounds;
        foreach (var o in selected.Skip(1))
            box = box.Merge(o.WorldBounds);
        _viewport.Viewer.ZoomExtents(box);
    }

    private UvEditor.UvEditorWindow? _uvEditor;

    /// <summary>At the Vertex level the viewport selection selects the matching corners in the UV editor.</summary>
    private void SyncUvSelection()
    {
        if (_uvEditor != null && _document.Level == SubLevel.Vertex && _document.EditObjectId == _uvEditor.Canvas.ObjectId)
            _uvEditor.Canvas.SelectVertices(_document.SubSelection.Vertices);
    }

    /// <summary>Draws the UV editor's selected corners in every viewport.</summary>
    private void ShowUvHighlight()
    {
        if (_uvEditor == null)
            return;
        var canvas = _uvEditor.Canvas;
        var o = _document.Find(canvas.ObjectId);
        _host.ForEach(c => c.Bridge.SetUvHighlight(o, canvas.Mesh, canvas.Selection));
    }

    private void ShowUvEditor()
    {
        if (_uvEditor == null)
        {
            _uvEditor = new UvEditor.UvEditorWindow(_document);
            _uvEditor.Canvas.StateChanged += ShowUvHighlight;
            _uvEditor.Closed += (_, _) =>
            {
                _uvEditor = null;
                _host.ForEach(c => c.Bridge.SetUvHighlight(null, null, null));
            };
            _uvEditor.Show(this);
            ShowUvHighlight();
        }
        else
        {
            _uvEditor.Activate();
        }
    }

    private void RunTrim(string name, Func<PolyMesh, IEnumerable<int>?, UltimateTrim.TrimSheet, SubSelection, OpResult> operation, bool giveTrimMaterial = true) =>
        _status.ShowPrompt(TrimActions.Run(_document, _caddy, name, operation, giveTrimMaterial) ?? name + " done.");

    private async Task LoadTrimSheet()
    {
        var path = await FileDialogs.OpenTrimSheet(this, _settings.LastFolder);
        if (path == null)
            return;
        try
        {
            _document.SetTrimSheet(UltimateTrim.TrimSheet.Load(path));
            _status.ShowPrompt("Trim sheet loaded.");
        }
        catch (Exception e)
        {
            _status.ShowPrompt("Could not load the trim sheet: " + e.Message);
        }
    }

    private void ShowTypeInWindow()
    {
        if (_typeInWindow == null)
        {
            _typeInWindow = new TransformTypeInWindow(_document, _typeIn);
            _typeInWindow.Closed += (_, _) => _typeInWindow = null;
            _typeInWindow.Show(this);
        }
        else
        {
            _typeInWindow.Activate();
        }
    }

    /// <summary>Shows the type-in fields of the active tool: labels, values and whether they can be edited.</summary>
    private void RefreshTypeIn()
    {
        var kind = CurrentKind;
        bool absolute = !_status.OffsetMode;
        _status.Fields.SetLabels("X", "Y", "Z");
        _status.Fields.Set(_typeIn.Current(kind, absolute), _typeIn.CanApply(kind, absolute));
    }

    // ---- files ----

    /// <summary>Runs a file operation; errors become a message in the status bar instead of an unhandled exception.</summary>
    private async void RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidOperationException)
        {
            _status.ShowPrompt(e.Message);
        }
    }

    private string DisplayName => _document.FilePath == null ? "Untitled" : Path.GetFileName(_document.FilePath);

    /// <summary>Asks what to do with unsaved changes. True when it is fine to go on.</summary>
    private async Task<bool> ConfirmDiscard()
    {
        if (!_document.IsDirty)
            return true;
        switch (await ConfirmSaveWindow.Ask(this, DisplayName))
        {
            case SaveChoice.Save:
                return await Save(false);
            case SaveChoice.DontSave:
                return true;
            default:
                return false;
        }
    }

    private async Task NewScene()
    {
        if (!await ConfirmDiscard())
            return;
        _state.CreateKind = null;
        _document.Reset();
        _status.ShowPrompt("New scene.");
    }

    private async Task OpenScene()
    {
        if (!await ConfirmDiscard())
            return;
        var path = await FileDialogs.OpenScene(this, _settings.LastFolder);
        if (path != null)
            await OpenFile(path);
    }

    /// <summary>Opens a scene file, or a model of any readable format as a new scene.</summary>
    private Task OpenFile(string path)
    {
        _state.CreateKind = null;
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            var loaded = PolySceneSerializer.Load(path);
            _document.Load(loaded.Objects, loaded.Materials, loaded.Convention, path, loaded.TrimSheet, loaded.Backdrops, loaded.Rig, loaded.Skins);
            _settings.AddRecent(path);
        }
        else
        {
            if (!ModelFiles.TryRead(path, out var container))
                throw new FormatException($"Could not read {Path.GetFileName(path)}.");
            _document.Reset();
            var imported = SceneBuilder.FromContainer(container, _settings.MergeImportedTriangles);
            if (imported.Objects.Count == 0)
                throw new FormatException($"{Path.GetFileName(path)} has no meshes the editor can use.");
            _document.Import(imported);
            _settings.LastFolder = Path.GetDirectoryName(path);
        }
        _viewport.Viewer.ZoomExtents();
        _status.ShowPrompt($"Opened {Path.GetFileName(path)}.");
        return Task.CompletedTask;
    }

    private async Task<bool> Save(bool saveAs)
    {
        var path = _document.FilePath;
        if (saveAs || path == null)
        {
            var suggested = path == null ? "Untitled" + PolySceneSerializer.Extension : Path.GetFileName(path);
            path = await FileDialogs.SaveScene(this, path == null ? _settings.LastFolder : Path.GetDirectoryName(path), suggested);
            if (path == null)
                return false;
        }
        PolySceneSerializer.Save(_document, path);
        _document.FilePath = path;
        _document.MarkSaved();
        DeleteAutosave();
        _settings.AddRecent(path);
        _status.ShowPrompt($"Saved {Path.GetFileName(path)}.");
        return true;
    }

    private async Task ImportModel()
    {
        var path = await FileDialogs.ImportModel(this, _settings.LastFolder);
        if (path == null)
            return;
        if (!ModelFiles.TryRead(path, out var container))
            throw new FormatException($"Could not read {Path.GetFileName(path)}.");
        var imported = SceneBuilder.FromContainer(container, _settings.MergeImportedTriangles);
        if (imported.Objects.Count == 0)
            throw new FormatException($"{Path.GetFileName(path)} has no meshes the editor can use.");
        _document.Import(imported);
        _settings.LastFolder = Path.GetDirectoryName(path);
        _settings.Save();
        _viewport.Viewer.ZoomExtents();
        _status.ShowPrompt($"Imported {imported.Objects.Count} object(s) from {Path.GetFileName(path)}.");
    }

    private async Task ExportModel(bool again)
    {
        string? path;
        ExportOptions options;
        if (again && _settings.LastExportPath != null)
        {
            path = _settings.LastExportPath;
            options = _settings.Export with { SelectedOnly = _settings.Export.SelectedOnly && _document.Selection.Count > 0 };
        }
        else
        {
            var suggested = _settings.LastExportPath != null
                ? Path.Combine(Path.GetDirectoryName(_settings.LastExportPath) ?? string.Empty, Path.GetFileNameWithoutExtension(_document.FilePath ?? "Untitled").Replace(".polyscene", string.Empty) + Path.GetExtension(_settings.LastExportPath))
                : Path.Combine(_settings.LastFolder ?? string.Empty, Path.GetFileNameWithoutExtension(_document.FilePath ?? "Untitled").Replace(".polyscene", string.Empty) + ".glb");
            var chosen = await ExportWindow.Show(this, _document, _settings.Export, suggested);
            if (chosen == null)
                return;
            (path, options) = chosen.Value;
        }
        var container = SceneBuilder.ToExportContainer(_document, options);
        if (!ModelFiles.TryWrite(container, path, _document.Convention))
            throw new IOException($"Could not write {Path.GetFileName(path)}.");
        _settings.Export = options;
        _settings.LastExportPath = path;
        _settings.LastFolder = Path.GetDirectoryName(path);
        _settings.Save();
        var rigNotes = SceneBuilder.RigExportWarnings(_document, options);
        _status.ShowPrompt($"Exported {Path.GetFileName(path)}." + (rigNotes.Count > 0 ? " " + rigNotes[0] : string.Empty));
    }

    // ---- preferences and autosave ----

    private void ApplySettingsToState()
    {
        if (CoordinateConvention.Presets.FirstOrDefault(c => c.Name == _settings.DefaultConvention) is { } convention)
            _state.Convention = convention;
        if (Enum.TryParse<CameraNavigation>(_settings.DefaultNavigation, out var navigation))
            _state.Navigation = navigation;
        if (Enum.TryParse<OrbitMode>(_settings.OrbitMode, out var orbit))
            _state.OrbitMode = orbit;
        _state.ShowGrid = _settings.ShowGrid;
        _state.IgnoreBackfacing = _settings.IgnoreBackfacing;
        _state.DisplayUnitScale = _settings.DisplayUnitScale;
        _document.UndoDepth = _settings.UndoDepth;
    }

    private async Task ShowPreferences()
    {
        if (!await PreferencesWindow.Show(this, _settings))
            return;
        ApplySettingsToState();
        _host.ForEach(c =>
        {
            c.Panel.Viewer.GridSpacing = _settings.GridSpacing;
            c.Panel.Viewer.ShowAxes = _settings.ShowAxes;
            c.Bridge.EdgedFaces = _settings.EdgedFaces;
        });
        StartAutosave();
        OnStateChanged();
    }

    private Avalonia.Threading.DispatcherTimer? _autosave;

    private void StartAutosave()
    {
        _autosave?.Stop();
        _autosave = null;
        if (_settings.AutosaveMinutes <= 0)
            return;
        _autosave = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(_settings.AutosaveMinutes) };
        _autosave.Tick += (_, _) =>
        {
            if (!_document.IsDirty)
                return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AppSettings.AutosavePath)!);
                File.WriteAllText(AppSettings.AutosavePath, PolySceneSerializer.Serialize(_document, _document.FilePath == null ? null : Path.GetDirectoryName(Path.GetFullPath(_document.FilePath))));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Autosave is best effort.
            }
        };
        _autosave.Start();
    }

    private static void DeleteAutosave()
    {
        try
        {
            File.Delete(AppSettings.AutosavePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task OfferAutosaveRestore()
    {
        var file = AppSettings.AutosavePath;
        if (!File.Exists(file))
            return;
        if (!await YesNoWindow.Ask(this, $"An autosaved scene from {File.GetLastWriteTime(file):g} was found. Restore it?", "Restore", "Discard"))
        {
            DeleteAutosave();
            return;
        }
        var loaded = PolySceneSerializer.Deserialize(File.ReadAllText(file));
        _document.Load(loaded.Objects, loaded.Materials, loaded.Convention, null, loaded.TrimSheet, loaded.Backdrops, loaded.Rig, loaded.Skins);
        _viewport.Viewer.ZoomExtents();
        DeleteAutosave();
        _status.ShowPrompt("Restored the autosaved scene. Use Save As to keep it.");
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !_document.IsDirty)
        {
            DeleteAutosave();
            base.OnClosing(e);
            return;
        }
        e.Cancel = true;
        RunAsync(async () =>
        {
            if (await ConfirmDiscard())
            {
                _closeConfirmed = true;
                Close();
            }
        });
    }

    // ---- creating ----

    private void OnDocumentChanged()
    {
        // The document owns the convention, so that it is saved with the file.
        _state.Convention = _document.Convention;
        Title = $"{DisplayName}{(_document.IsDirty ? "*" : string.Empty)} - {BaseTitle}";
        var selected = _document.SelectedObjects;
        RefreshTypeIn();
        _status.ShowSelection(selected.Count == 0 ? "None selected" : selected.Count == 1 ? selected[0].Name : $"{selected.Count} objects selected", _document.ObjectCount);
        RefreshUi();
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_keys.Handle(this, e, _commands))
            e.Handled = true;
    }

    // ---- layout ----

    private CommandPanel.CommandPanel? _commandPanel;
    private CreationPanel? _creationPanel;
    private readonly BackdropController _backdrops;
    private BackgroundWindow? _backgroundWindow;

    private void ShowBackgroundWindow()
    {
        if (_backgroundWindow != null)
        {
            _backgroundWindow.Activate();
            return;
        }
        _backgroundWindow = new BackgroundWindow(_document, _state, _backdrops, () => BackdropController.KeyOf(_host.Active), () => FileDialogs.OpenImage(this, _settings.LastFolder));
        _backgroundWindow.Closed += (_, _) => _backgroundWindow = null;
        _backgroundWindow.Show(this);
    }
    private Explorer.SceneExplorerPanel _explorer = null!;
    private GridSplitter _explorerSplitter = null!;
    private ColumnDefinition _explorerColumn = null!;

    /// <summary>A folded explorer is a narrow strip with no splitter; an open one has its remembered width.</summary>
    private void ApplyExplorerLayout()
    {
        if (_explorer.IsCollapsed)
        {
            if (_explorerColumn.Width.IsAbsolute && _explorerColumn.Width.Value > 40)
                _settings.ExplorerWidth = _explorerColumn.Width.Value;
            _explorerColumn.Width = new GridLength(34);
            _explorerSplitter.IsVisible = false;
        }
        else
        {
            _explorerColumn.Width = new GridLength(Math.Clamp(_settings.ExplorerWidth, 120, 600));
            _explorerSplitter.IsVisible = true;
        }
    }

    private Control BuildLayout()
    {
        var root = new DockPanel();

        var top = new StackPanel { Orientation = Orientation.Vertical, Children = { BuildMenu(), BuildToolbar() } };
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,280") };
        _explorer = new Explorer.SceneExplorerPanel(_document, _settings.ExplorerCollapsed);
        _explorerSplitter = new GridSplitter { Width = 4, ResizeDirection = GridResizeDirection.Columns };
        var splitter = new GridSplitter { Width = 4, ResizeDirection = GridResizeDirection.Columns };
        var panel = _commandPanel = new CommandPanel.CommandPanel(_document, _state, _typeIn, EnterLevel, id => _commands.Run(id), _caddy, _status.ShowPrompt);
        _explorerColumn = main.ColumnDefinitions[0];
        _explorerColumn.MinWidth = 0;
        ApplyExplorerLayout();
        _explorer.CollapsedChanged += () =>
        {
            _settings.ExplorerCollapsed = _explorer.IsCollapsed;
            ApplyExplorerLayout();
            _settings.Save();
            RefreshUi();
        };
        Grid.SetColumn(_explorer, 0);
        Grid.SetColumn(_explorerSplitter, 1);
        Grid.SetColumn(_host, 2);
        Grid.SetColumn(splitter, 3);
        Grid.SetColumn(panel, 4);
        main.Children.Add(_explorer);
        main.Children.Add(_explorerSplitter);
        main.Children.Add(_host);
        main.Children.Add(splitter);
        main.Children.Add(panel);
        root.Children.Add(main);
        return root;
    }

    private Menu BuildMenu()
    {
        var exit = new MenuItem { Header = "E_xit" };
        exit.Click += (_, _) => Close();
        _recentMenu.SubmenuOpened += (_, _) => RebuildRecent();
        _historyMenu.SubmenuOpened += (_, _) => RebuildHistory();
        RebuildRecent();
        RebuildHistory();
        var file = new MenuItem
        {
            Header = "_File",
            ItemsSource = new object[]
            {
                Entry(CommandIds.FileNew), Entry(CommandIds.FileOpen), _recentMenu, new Separator(),
                Entry(CommandIds.FileSave), Entry(CommandIds.FileSaveAs), new Separator(),
                Entry(CommandIds.FileImport), Entry(CommandIds.FileExport), Entry(CommandIds.FileExportAgain), new Separator(), exit,
            },
        };

        var edit = new MenuItem
        {
            Header = "_Edit",
            ItemsSource = new object[]
            {
                Entry(CommandIds.EditUndo), Entry(CommandIds.EditRedo), _historyMenu, new Separator(),
                Entry(CommandIds.EditClone), Entry(CommandIds.EditDelete), new Separator(),
                Entry(CommandIds.EditSelectAll), Entry(CommandIds.EditSelectNone), Entry(CommandIds.EditSelectInvert), new Separator(),
                Entry(CommandIds.EditTypeIn), Entry(CommandIds.EditResetPosition), Entry(CommandIds.EditResetRotation), Entry(CommandIds.EditResetScale),
                new Separator(),
                new MenuItem { Header = "_Boolean", ItemsSource = new object[] { Entry(CommandIds.BooleanUnion), Entry(CommandIds.BooleanSubtract), Entry(CommandIds.BooleanIntersect) } },
                Entry(CommandIds.EditPreferences),
                new Separator(),
                new MenuItem
                {
                    Header = "Sub-_Object",
                    ItemsSource = new object[]
                    {
                        Entry(CommandIds.SubVertex), Entry(CommandIds.SubEdge), Entry(CommandIds.SubBorder), Entry(CommandIds.SubPolygon), Entry(CommandIds.SubElement),
                        Entry(CommandIds.SubObject), new Separator(),
                        Entry(CommandIds.SubConvertVertex), Entry(CommandIds.SubConvertEdge), Entry(CommandIds.SubConvertBorder),
                        Entry(CommandIds.SubConvertPolygon), Entry(CommandIds.SubConvertElement), new Separator(),
                        Entry(CommandIds.SubGrow), Entry(CommandIds.SubShrink), Entry(CommandIds.SubLoop), Entry(CommandIds.SubRing), new Separator(),
                        Entry(CommandIds.SubIgnoreBackfacing),
                    },
                },
                new MenuItem
                {
                    Header = "Edit _Geometry",
                    ItemsSource = EditOperations.All.Select(o => (object)Entry(EditOperations.CommandId(o.Id)))
                        .Concat(new object[] { Entry(CommandIds.SubCut), Entry(CommandIds.SubQuickSlice), Entry(CommandIds.SubTargetWeld), Entry(CommandIds.SubWeldTarget), Entry(CommandIds.SubDetach), new Separator(), Entry(CommandIds.EditAttach) }).ToList(),
                },
                new Separator(),
                Entry(CommandIds.EditUvEditor),
                new MenuItem
                {
                    Header = "Ultimate _Trim",
                    ItemsSource = new object[] { Entry(CommandIds.TrimAuto), Entry(CommandIds.TrimRefit), Entry(CommandIds.TrimCutBevels), Entry(CommandIds.TrimClear), new Separator(), Entry(CommandIds.TrimLoadSheet), Entry(CommandIds.TrimDefaultSheet) },
                },
            },
        };

        var tools = new MenuItem
        {
            Header = "_Tools",
            ItemsSource = new object[]
            {
                Entry(CommandIds.ToolSelect), Entry(CommandIds.ToolMove), Entry(CommandIds.ToolRotate), Entry(CommandIds.ToolScale),
                new Separator(), Entry(CommandIds.ToolAlign), Entry(CommandIds.PivotAffectOnly),
                new MenuItem { Header = "_Pivot", ItemsSource = new object[] { Entry(CommandIds.PivotCenter), Entry(CommandIds.PivotBottom), Entry(CommandIds.PivotAlignWorld), Entry(CommandIds.PivotResetXForm) } },
                new Separator(), Entry(CommandIds.SnapToggle3D), Entry(CommandIds.SnapToggleAngle), Entry(CommandIds.SnapTogglePercent),
            },
        };

        var showAxes = new MenuItem { Header = "Show _Axis Gizmo", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _settings.ShowAxes };
        showAxes.Click += (_, _) =>
        {
            _host.ForEach(c =>
            {
                c.Panel.Viewer.ShowAxes = showAxes.IsChecked;
                c.Panel.Viewer.RequestNextFrameRendering();
            });
        };
        var views = new MenuItem
        {
            Header = "_Views",
            ItemsSource = new object[]
            {
                Entry(CommandIds.ViewPerspective), Entry(CommandIds.ViewTop), Entry(CommandIds.ViewBottom), Entry(CommandIds.ViewFront),
                Entry(CommandIds.ViewBack), Entry(CommandIds.ViewLeft), Entry(CommandIds.ViewRight), Entry(CommandIds.ViewUser),
                new Separator(), Entry(CommandIds.ViewZoomExtents),
                new Separator(), Entry(CommandIds.ViewWireframe), Entry(CommandIds.ViewEdgedFaces), Entry(CommandIds.ViewChecker), Entry(CommandIds.ViewMaximize), Entry(CommandIds.ViewExplorer), Entry(CommandIds.ViewGrid), showAxes, Entry(CommandIds.ViewBackground), Entry(CommandIds.ViewShowBackgrounds),
            },
        };

        var rigMenu = new MenuItem
        {
            Header = "_Rig",
            ItemsSource = new object[] { Entry(CommandIds.RigAutoRig), Entry(CommandIds.RigSkin), new Separator(), Entry(CommandIds.RigShowBones), Entry(CommandIds.RigEditBones), Entry(CommandIds.RigPoseMode) },
        };

        var conventions = new MenuItem { Header = "_Display Convention" };
        var conventionEntries = new List<object>();
        foreach (var convention in CoordinateConvention.Presets)
        {
            var item = new MenuItem { Header = convention.Name, ToggleType = MenuItemToggleType.Radio, GroupName = "convention" };
            var chosen = convention;
            item.Click += (_, _) => _state.Convention = chosen;
            _conventionItems.Add((item, convention));
            conventionEntries.Add(item);
        }
        conventions.ItemsSource = conventionEntries;

        var navigation = new MenuItem { Header = "_Navigation" };
        var navigationEntries = new List<object>();
        foreach (var (mode, header) in new[] { (CameraNavigation.Max, "3ds Max"), (CameraNavigation.Unity, "Unity (right button flies)") })
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, GroupName = "navigation" };
            var chosen = mode;
            item.Click += (_, _) => _state.Navigation = chosen;
            _navigationItems.Add((item, mode));
            navigationEntries.Add(item);
        }
        navigation.ItemsSource = navigationEntries;

        var openKeys = new MenuItem { Header = "_Open Hotkeys File" };
        openKeys.Click += (_, _) => Process.Start(new ProcessStartInfo(_keys.Path) { UseShellExecute = true });
        var reloadKeys = new MenuItem { Header = "_Reload Hotkeys" };
        reloadKeys.Click += (_, _) =>
        {
            _keys.Load();
            _status.ShowPrompt(_keys.Problems.Count == 0 ? "Hotkeys reloaded." : _keys.Problems[0]);
        };
        var editKeys = new MenuItem { Header = "_Hotkeys..." };
        editKeys.Click += async (_, _) =>
        {
            if (await HotkeyWindow.Show(this, _keys, _commands))
                _status.ShowPrompt(_keys.Problems.Count == 0 ? "Hotkeys saved." : _keys.Problems[0]);
        };
        var customize = new MenuItem { Header = "_Customize", ItemsSource = new object[] { conventions, navigation, new Separator(), editKeys, openKeys, reloadKeys } };

        var shortcuts = new MenuItem { Header = "_Keyboard Shortcuts..." };
        shortcuts.Click += async (_, _) => await new ShortcutsWindow(_commands, _keys).ShowDialog(this);
        var help = new MenuItem { Header = "_Help", ItemsSource = new object[] { Entry(CommandIds.HelpAxisTest), new Separator(), shortcuts } };

        return new Menu { ItemsSource = new[] { file, edit, tools, views, rigMenu, customize, help } };
    }

    private void RebuildRecent()
    {
        var items = new List<object>();
        foreach (var file in _settings.RecentFiles)
        {
            var path = file;
            var item = new MenuItem { Header = path.Replace("_", "__") };
            item.Click += (_, _) => RunAsync(async () =>
            {
                if (await ConfirmDiscard())
                    await OpenFile(path);
            });
            items.Add(item);
        }
        if (items.Count == 0)
            items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        _recentMenu.ItemsSource = items;
    }

    private void RebuildHistory()
    {
        var items = new List<object>();
        var names = _document.UndoNames;
        for (int i = 0; i < names.Count; ++i)
        {
            int steps = i + 1;
            var item = new MenuItem { Header = names[i].Replace("_", "__") };
            item.Click += (_, _) => _document.Undo(steps);
            items.Add(item);
        }
        if (items.Count == 0)
            items.Add(new MenuItem { Header = "(nothing to undo)", IsEnabled = false });
        _historyMenu.ItemsSource = items;
    }

    private MenuItem Entry(string commandId)
    {
        var command = _commands.Get(commandId);
        var item = new MenuItem { Header = command.Header };
        if (command.IsChecked != null)
            item.ToggleType = MenuItemToggleType.CheckBox;
        item.Click += (_, _) => command.Execute();
        _menuItems.Add((item, command));
        return item;
    }

    private Control BuildToolbar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 3) };

        bar.Children.Add(PlainButton(CommandIds.EditUndo, "Undo"));
        bar.Children.Add(PlainButton(CommandIds.EditRedo, "Redo"));
        bar.Children.Add(Separator());
        bar.Children.Add(Toggle(CommandIds.ToolSelect, "Select"));
        bar.Children.Add(Toggle(CommandIds.ToolMove, "Move"));
        bar.Children.Add(Toggle(CommandIds.ToolRotate, "Rotate"));
        bar.Children.Add(Toggle(CommandIds.ToolScale, "Scale"));
        bar.Children.Add(Separator());

        _refCoords.SelectionChanged += (_, _) =>
        {
            if (!_updating && _refCoords.SelectedItem is RefCoordSystem value)
                _state.RefCoordSystem = value;
        };
        ToolTip.SetTip(_refCoords, "Reference coordinate system");
        bar.Children.Add(_refCoords);
        _pivot.SelectionChanged += (_, _) =>
        {
            if (!_updating && _pivot.SelectedIndex >= 0)
                _state.Pivot = (PivotMode)_pivot.SelectedIndex;
        };
        ToolTip.SetTip(_pivot, "Transform pivot");
        bar.Children.Add(_pivot);
        bar.Children.Add(Separator());
        bar.Children.Add(Toggle(CommandIds.SnapToggle3D, "3D Snap"));
        bar.Children.Add(Toggle(CommandIds.SnapToggleAngle, "Angle Snap"));
        bar.Children.Add(Toggle(CommandIds.SnapTogglePercent, "% Snap"));
        bar.Children.Add(Separator());

        _convention.SelectionChanged += (_, _) =>
        {
            if (!_updating && _convention.SelectedItem is CoordinateConvention value)
                _state.Convention = value;
        };
        ToolTip.SetTip(_convention, "Display convention: how coordinates and angles are shown, typed and exported");
        bar.Children.Add(_convention);
        return bar;
    }

    private static Control Separator() => new Border { Width = 1, Background = Avalonia.Media.Brushes.Gray, Opacity = 0.5, Margin = new Thickness(4, 2) };

    private ToggleButton Toggle(string commandId, string text)
    {
        var command = _commands.Get(commandId);
        var button = new ToggleButton { Content = text, Padding = new Thickness(8, 4) };
        button.Click += (_, _) =>
        {
            command.Execute();
            RefreshUi();
        };
        _toggles.Add((button, command));
        return button;
    }

    private Button PlainButton(string commandId, string text)
    {
        var command = _commands.Get(commandId);
        var button = new Button { Content = text, Padding = new Thickness(8, 4) };
        button.Click += (_, _) => command.Execute();
        _buttons.Add((button, command, text));
        return button;
    }

    // ---- keeping the UI in step ----

    private void OnStateChanged()
    {
        RefreshTypeIn();
        _document.Convention = _state.Convention;
        if (_state.CreateKind != null && PrimitiveParams.CreateDefault(_state.CreateKind) is { } creating)
            _status.ShowPrompt($"Drag in the viewport to create a {creating.DisplayName} (click to confirm the height). Right click or Esc finishes.");
        _host.ForEach(c =>
        {
            c.Panel.Viewer.ShowGrid = _state.ShowGrid;
            c.Panel.Viewer.RequestNextFrameRendering();
            c.Panel.ApplyConvention(_state.Convention);
            c.Panel.SetNavigation(_state.Navigation);
        });
        _status.ShowConvention(_state.DisplayConvention, _viewport.Viewer.GridSpacing);
        RefreshUi();
    }

    private void RefreshUi()
    {
        _updating = true;
        try
        {
            foreach (var (item, command) in _menuItems)
            {
                item.IsEnabled = command.Enabled;
                item.Header = command.Header;
                if (command.IsChecked != null)
                    item.IsChecked = command.IsChecked();
                item.InputGesture = _keys.GestureOf(command.Id);
            }
            foreach (var (button, command) in _toggles)
            {
                button.IsChecked = command.IsChecked?.Invoke() ?? false;
                button.IsEnabled = command.Enabled;
                SetTip(button, command);
            }
            foreach (var (button, command, _) in _buttons)
            {
                button.IsEnabled = command.Enabled;
                SetTip(button, command);
            }
            foreach (var (item, convention) in _conventionItems)
                item.IsChecked = convention.Equals(_state.Convention);
            foreach (var (item, navigation) in _navigationItems)
                item.IsChecked = navigation == _state.Navigation;
            _refCoords.SelectedItem = _state.RefCoordSystem;
            _pivot.SelectedIndex = (int)_state.Pivot;
            _convention.SelectedItem = _state.Convention;
        }
        finally
        {
            _updating = false;
        }
    }

    private void SetTip(Control control, EditorCommand command)
    {
        var gesture = _keys.Bindings.Primary(command.Id);
        ToolTip.SetTip(control, gesture == null ? command.Header.Replace("_", string.Empty) : $"{command.Header.Replace("_", string.Empty)} ({gesture})");
    }
}
