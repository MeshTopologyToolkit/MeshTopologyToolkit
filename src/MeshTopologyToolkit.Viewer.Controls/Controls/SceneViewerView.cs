using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using MeshTopologyToolkit.Viewer.Playback;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Viewer.Controls;

/// <summary>
/// A <see cref="SceneViewerControl"/> with a slim control bar: animation clip, play/pause, time scrubber, loop, speed,
/// the render mode, and toggles for the bone overlay, axes and back-face culling.
/// </summary>
public class SceneViewerView : UserControl
{
    private readonly SceneViewerControl _viewer = new() { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
    private readonly ComboBox _clips = new() { MinWidth = 160, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _playPause = new() { Content = "Play", MinWidth = 64, VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _time = new() { Minimum = 0, Maximum = 1, MinWidth = 240, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _timeText = new() { MinWidth = 90, VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox _loop = new() { Content = "Loop", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _speed = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _animationBar = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly TextBlock _status = new() { Opacity = 0.8, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    private bool _updatingUi;

    private static readonly double[] Speeds = { 0.25, 0.5, 1, 2 };
    private static readonly ViewMode[] ViewModeList = Enum.GetValues<ViewMode>();
    private readonly ComboBox _renderMode = new() { VerticalAlignment = VerticalAlignment.Center };

    public SceneViewerView()
    {
        _renderMode.ItemsSource = ViewModeList.Select(m => m.Describe()).ToList();
        _renderMode.SelectedIndex = Array.IndexOf(ViewModeList, _viewer.ViewMode);
        _renderMode.SelectionChanged += (_, _) =>
        {
            if (_renderMode.SelectedIndex < 0) return;
            _viewer.ViewMode = ViewModeList[_renderMode.SelectedIndex];
            _viewer.RequestNextFrameRendering();
        };
        var renderLabel = new TextBlock { Text = "Render:", VerticalAlignment = VerticalAlignment.Center };
        var renderPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        renderPanel.Children.Add(renderLabel);
        renderPanel.Children.Add(_renderMode);
        var bones = new CheckBox { Content = "Bones", IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        bones.IsCheckedChanged += (_, _) => { _viewer.ShowBones = bones.IsChecked == true; _viewer.RequestNextFrameRendering(); };
        var axes = new CheckBox { Content = "Axes", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
        axes.IsCheckedChanged += (_, _) => { _viewer.ShowAxes = axes.IsChecked == true; _viewer.RequestNextFrameRendering(); };
        var cull = new CheckBox { Content = "Cull back faces", IsChecked = false, VerticalAlignment = VerticalAlignment.Center };
        cull.IsCheckedChanged += (_, _) => { _viewer.BackfaceCulling = cull.IsChecked == true; _viewer.RequestNextFrameRendering(); };

        _speed.ItemsSource = Speeds.Select(s => $"{s}x").ToList();
        _speed.SelectedIndex = Array.IndexOf(Speeds, 1.0);
        _speed.SelectionChanged += (_, _) =>
        {
            if (_updatingUi || _viewer.AnimationPlayer == null || _speed.SelectedIndex < 0) return;
            _viewer.AnimationPlayer.Speed = (float)Speeds[_speed.SelectedIndex];
        };
        _loop.IsCheckedChanged += (_, _) =>
        {
            if (_updatingUi || _viewer.AnimationPlayer == null) return;
            _viewer.AnimationPlayer.Loop = _loop.IsChecked == true;
        };
        _clips.SelectionChanged += (_, _) =>
        {
            var player = _viewer.AnimationPlayer;
            if (_updatingUi || player == null || _clips.SelectedIndex < 0) return;
            player.Play(_clips.SelectedIndex);
            _viewer.RequestNextFrameRendering();
        };
        _playPause.Click += (_, _) =>
        {
            var player = _viewer.AnimationPlayer;
            if (player == null) return;
            if (player.CurrentIndex < 0)
                player.Play(Math.Max(0, _clips.SelectedIndex));
            else if (player.IsPlaying)
                player.Pause();
            else
                player.Resume();
            RefreshUi();
            _viewer.RequestNextFrameRendering();
        };
        _time.PropertyChanged += (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || _updatingUi) return;
            var player = _viewer.AnimationPlayer;
            if (player == null || player.CurrentIndex < 0) return;
            player.Seek((float)_time.Value);
            _viewer.RequestNextFrameRendering();
        };

        _animationBar.Children.Add(_clips);
        _animationBar.Children.Add(_playPause);
        _animationBar.Children.Add(_time);
        _animationBar.Children.Add(_timeText);
        _animationBar.Children.Add(_loop);
        _animationBar.Children.Add(_speed);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(8, 4) };
        bar.Children.Add(_animationBar);
        bar.Children.Add(renderPanel);
        bar.Children.Add(bones);
        bar.Children.Add(axes);
        bar.Children.Add(cull);

        var status = new Border { Padding = new Thickness(8, 2), Child = _status };
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        Grid.SetRow(_viewer, 0);
        Grid.SetRow(bar, 1);
        Grid.SetRow(status, 2);
        grid.Children.Add(_viewer);
        grid.Children.Add(bar);
        grid.Children.Add(status);
        Content = grid;

        _viewer.ContentChanged += OnContentChanged;
        _timer.Tick += (_, _) => RefreshUi();
        _timer.Start();
        OnContentChanged();
    }

    /// <summary>The viewport, for camera, lighting and content access.</summary>
    public SceneViewerControl Viewer => _viewer;

    /// <summary>How meshes are drawn; keeps the selection in the control bar in step.</summary>
    public ViewMode ViewMode
    {
        get => _viewer.ViewMode;
        set
        {
            _viewer.ViewMode = value;
            _renderMode.SelectedIndex = Array.IndexOf(ViewModeList, value);
            _viewer.RequestNextFrameRendering();
        }
    }

    private void OnContentChanged()
    {
        var player = _viewer.AnimationPlayer;
        _updatingUi = true;
        try
        {
            _animationBar.IsVisible = player != null;
            if (player != null)
            {
                _clips.ItemsSource = player.Clips.Select((c, i) => string.IsNullOrEmpty(c.Name) ? $"Clip {i}" : c.Name).ToList();
                _clips.SelectedIndex = player.Clips.Count > 0 ? 0 : -1;
                player.Loop = _loop.IsChecked == true;
                player.Speed = (float)Speeds[Math.Max(0, _speed.SelectedIndex)];
            }
        }
        finally
        {
            _updatingUi = false;
        }
        RefreshUi();
    }

    /// <summary>Shows a message in the status line below the control bar.</summary>
    public void ShowStatus(string text) => _status.Text = text;

    /// <summary>Starts a clip by index (e.g. from a command line option).</summary>
    public void PlayClip(int index)
    {
        var player = _viewer.AnimationPlayer;
        if (player == null || index < 0 || index >= player.Clips.Count)
            return;
        player.Play(index);
        RefreshUi();
        _viewer.RequestNextFrameRendering();
    }

    private void RefreshUi()
    {
        var player = _viewer.AnimationPlayer;
        if (player == null)
            return;

        _updatingUi = true;
        try
        {
            if (player.CurrentIndex >= 0 && _clips.SelectedIndex != player.CurrentIndex)
                _clips.SelectedIndex = player.CurrentIndex;
            _playPause.Content = player.IsPlaying ? "Pause" : "Play";
            double duration = Math.Max(player.Duration, 1e-4f);
            _time.Maximum = duration;
            _time.Value = player.Time;
            _timeText.Text = $"{player.Time:0.00} / {player.Duration:0.00} s";
        }
        finally
        {
            _updatingUi = false;
        }
    }
}
