using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>A titled group of controls that folds up. The open or closed state of a title is remembered while the editor runs.</summary>
internal static class Section
{
    private static readonly Dictionary<string, bool> State = new();

    /// <summary>Wraps <paramref name="content"/> in a collapsible section. The section is hidden whenever the content is.</summary>
    public static Expander Create(string title, Control content, bool expanded = true, TextBlock? header = null)
    {
        header ??= new TextBlock { Text = title, FontWeight = FontWeight.SemiBold };
        content.Margin = new Thickness(0, 2, 0, 0);
        var expander = new Expander
        {
            Header = header,
            Content = content,
            IsExpanded = State.TryGetValue(title, out var open) ? open : expanded,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 2),
            Margin = new Thickness(0, 2, 0, 0),
        };
        expander.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty)
                State[title] = expander.IsExpanded;
        };
        expander.Bind(Visual.IsVisibleProperty, content.GetObservable(Visual.IsVisibleProperty));
        return expander;
    }
}
