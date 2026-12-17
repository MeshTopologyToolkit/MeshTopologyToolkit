using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Camera;
using MeshTopologyToolkit.Viewer.Controls;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Viewport;

/// <summary>The 3D viewport with 3ds Max style navigation and, in its top-left corner, the labels that switch the view and the shading.</summary>
internal sealed class ViewportPanel : Grid
{
    private static readonly (ViewPreset View, string Name)[] Views =
    {
        (ViewPreset.Perspective, "Perspective"),
        (ViewPreset.User, "User"),
        (ViewPreset.Top, "Top"),
        (ViewPreset.Bottom, "Bottom"),
        (ViewPreset.Front, "Front"),
        (ViewPreset.Back, "Back"),
        (ViewPreset.Left, "Left"),
        (ViewPreset.Right, "Right"),
    };

    private static readonly ViewMode[] Shadings = { ViewMode.Shaded, ViewMode.Flat, ViewMode.ShadedNoTextures, ViewMode.Wireframe };

    private readonly Border _band = new()
    {
        IsVisible = false,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        BorderBrush = Brushes.White,
        BorderThickness = new Thickness(1),
        Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
    };

    private readonly Button _viewLabel = LabelButton();
    private readonly Button _shadeLabel = LabelButton();

    public ViewportPanel()
    {
        Viewer = new SceneViewerControl
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            AutoFrame = false,
            ShowAxes = true,
            ShowGrid = true,
            ClearColor = new Vector4(0.22f, 0.22f, 0.24f, 1f),
        };
        Viewer.Camera.Navigation = CameraNavigation.Max;
        // A three quarter view of a few meters around the origin, like a fresh Max perspective viewport.
        Viewer.Camera.FrameBounds(new BoundingBox3(new Vector3(-2.5f), new Vector3(2.5f)), 1.6f);
        Viewer.CameraViewChanged += RefreshLabels;
        Children.Add(Viewer);
        Children.Add(_band);

        _viewLabel.Flyout = new MenuFlyout { ItemsSource = Views.Select(v => (object)MenuEntry(v.Name, () => Viewer.SetView(v.View))).ToList() };
        _shadeLabel.Flyout = new MenuFlyout { ItemsSource = Shadings.Select(m => (object)MenuEntry(m.Describe(), () => SetShading(m))).ToList() };
        Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, 4),
            Children = { _viewLabel, _shadeLabel },
        });
        RefreshLabels();
        ApplyConvention(CoordinateConvention.Unity);
    }

    public SceneViewerControl Viewer { get; }

    /// <summary>Shows a floating panel (the operation caddy) over the lower left of the viewport.</summary>
    public void AddOverlay(Control overlay) => Children.Add(overlay);

    /// <summary>Shows the selection rectangle (control coordinates), or hides it for null.</summary>
    public void SetRubberBand(Rect? rect)
    {
        _band.IsVisible = rect != null;
        if (rect is not { } r)
            return;
        _band.Margin = new Thickness(r.X, r.Y, 0, 0);
        _band.Width = r.Width;
        _band.Height = r.Height;
    }

    /// <summary>Raised when the view or the shading changed, so that menus can update their check marks.</summary>
    public event Action? LabelsChanged;

    public void SetShading(ViewMode mode)
    {
        Viewer.ViewMode = mode;
        Viewer.RequestNextFrameRendering();
        RefreshLabels();
    }

    public void ToggleWireframe() => SetShading(Viewer.ViewMode == ViewMode.Wireframe ? ViewMode.Shaded : ViewMode.Wireframe);

    /// <summary>Labels the gizmo with the display axes of the convention: its X, Y and Z point along the canonical directions it maps to.</summary>
    public void ApplyConvention(CoordinateConvention convention)
    {
        var colors = AxisGizmo.DefaultAxes;
        Viewer.AxisGizmoAxes = new[]
        {
            new GizmoAxis(convention.AxisDirection(0), 'X', colors[0].Color),
            new GizmoAxis(convention.AxisDirection(1), 'Y', colors[1].Color),
            new GizmoAxis(convention.AxisDirection(2), 'Z', colors[2].Color),
        };
    }

    public void SetNavigation(CameraNavigation navigation)
    {
        Viewer.Camera.Navigation = navigation;
        Viewer.RequestNextFrameRendering();
    }

    private void RefreshLabels()
    {
        _viewLabel.Content = $"[ {Views.First(v => v.View == Viewer.Camera.CurrentView).Name} ]";
        _shadeLabel.Content = $"[ {Viewer.ViewMode.Describe()} ]";
        LabelsChanged?.Invoke();
    }

    private static Button LabelButton() => new()
    {
        Padding = new Thickness(6, 2),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Foreground = new SolidColorBrush(Color.FromRgb(230, 230, 230)),
        FontSize = 13,
    };

    private static MenuItem MenuEntry(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }
}
