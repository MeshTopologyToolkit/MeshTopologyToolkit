using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>
/// Three labeled text fields for an X, Y, Z value. A change is committed on Enter, or when focus leaves after the text was really edited
/// (see <see cref="VectorEditState"/>); Esc puts the shown values back. Merely clicking into a field never changes anything.
/// </summary>
internal sealed class VectorRow : StackPanel
{
    private readonly VectorEditState _state = new();
    private readonly TextBox[] _fields = new TextBox[3];
    private readonly TextBlock[] _labels = new TextBlock[3];
    private bool _setting;

    public VectorRow(double fieldWidth = 72)
    {
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        for (int i = 0; i < 3; ++i)
        {
            _labels[i] = new TextBlock { Text = "XYZ"[i] + ":", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0) };
            var box = new TextBox { Width = fieldWidth, MinHeight = 24, Padding = new Thickness(4, 2), IsEnabled = false };
            box.KeyDown += OnKeyDown;
            box.LostFocus += (_, _) =>
            {
                if (!_setting && IsAnyEdited())
                    Commit(false);
            };
            // Select the whole number on entering a field so typing replaces it.
            box.GotFocus += (_, _) => box.SelectAll();
            _fields[i] = box;
            Children.Add(_labels[i]);
            Children.Add(box);
        }
    }

    /// <summary>Raised with the parsed values when the user finished typing.</summary>
    public event Action<Vector3>? Committed;

    public void SetLabels(string x, string y, string z)
    {
        _labels[0].Text = x + ":";
        _labels[1].Text = y + ":";
        _labels[2].Text = z + ":";
    }

    /// <summary>Shows values. While the user is typing in a field, the texts are left alone.</summary>
    public void Set(Vector3 value, bool enabled)
    {
        _setting = true;
        try
        {
            foreach (var f in _fields)
                f.IsEnabled = enabled;
            if (_fields.Any(f => f.IsFocused) && IsAnyEdited())
                return;
            var texts = _state.Show(value);
            for (int i = 0; i < 3; ++i)
                if (_fields[i].Text != texts[i])
                    _fields[i].Text = texts[i];
        }
        finally
        {
            _setting = false;
        }
    }

    private bool IsAnyEdited() => Enumerable.Range(0, 3).Any(i => _state.IsEdited(i, _fields[i].Text));

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit(true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Revert();
            ReleaseFocus();
            e.Handled = true;
        }
    }

    private void Revert()
    {
        _setting = true;
        try
        {
            for (int i = 0; i < 3; ++i)
                _fields[i].Text = _state.Shown[i];
        }
        finally
        {
            _setting = false;
        }
    }

    private void Commit(bool release)
    {
        if (_state.TryCommit(_fields.Select(f => f.Text).ToArray(), out var v))
            Committed?.Invoke(v);
        else
            Revert();
        if (release)
            ReleaseFocus();
    }

    private void ReleaseFocus() => TopLevel.GetTopLevel(this)?.Focus();
}
