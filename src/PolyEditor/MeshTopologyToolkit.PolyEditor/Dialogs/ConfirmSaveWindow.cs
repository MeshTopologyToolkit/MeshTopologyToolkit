using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

internal enum SaveChoice { Save, DontSave, Cancel }

/// <summary>"Save changes to X?" with Save, Don't Save and Cancel.</summary>
internal sealed class ConfirmSaveWindow : Window
{
    private SaveChoice _choice = SaveChoice.Cancel;

    private ConfirmSaveWindow(string name)
    {
        Title = "Poly Editor";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Choice("_Save", SaveChoice.Save, isDefault: true));
        buttons.Children.Add(Choice("Do_n't Save", SaveChoice.DontSave));
        buttons.Children.Add(Choice("Cancel", SaveChoice.Cancel));
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            MinWidth = 320,
            Children = { new TextBlock { Text = $"Save changes to {name}?" }, buttons },
        };
    }

    public static async Task<SaveChoice> Ask(Window owner, string name)
    {
        var window = new ConfirmSaveWindow(name);
        await window.ShowDialog(owner);
        return window._choice;
    }

    private Button Choice(string text, SaveChoice choice, bool isDefault = false)
    {
        var button = new Button { Content = text, MinWidth = 90, IsDefault = isDefault, IsCancel = choice == SaveChoice.Cancel };
        button.Click += (_, _) =>
        {
            _choice = choice;
            Close();
        };
        return button;
    }
}
