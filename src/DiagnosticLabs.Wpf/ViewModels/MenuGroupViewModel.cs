using System.Collections.ObjectModel;
using DiagnosticLabs.Application.Menu;

namespace DiagnosticLabs.Wpf.ViewModels;

/// <summary>A group of the left menu as shown; the items of a group that can be reordered (Lab Results) move in place.</summary>
public sealed class MenuGroupViewModel(string name, bool canReorder, IEnumerable<MenuItem> items)
{
    public string Name { get; } = name;

    public bool CanReorder { get; } = canReorder;

    public ObservableCollection<MenuItem> Items { get; } = [.. items];
}
