using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>A question with two answers.</summary>
internal sealed class YesNoWindow : Window
{
    private bool _yes;

    private YesNoWindow(string text, string yes, string no)
    {
        Title = "Poly Editor";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var yesButton = new Button { Content = yes, IsDefault = true, MinWidth = 90 };
        yesButton.Click += (_, _) =>
        {
            _yes = true;
            Close();
        };
        var noButton = new Button { Content = no, IsCancel = true, MinWidth = 90 };
        noButton.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 20,
            MinWidth = 320,
            Children =
            {
                new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 420 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yesButton, noButton } },
            },
        };
    }

    public static async Task<bool> Ask(Window owner, string text, string yes, string no)
    {
        var window = new YesNoWindow(text, yes, no);
        await window.ShowDialog(owner);
        return window._yes;
    }
}
