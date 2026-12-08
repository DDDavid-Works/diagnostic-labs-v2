using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using DiagnosticLabs.Wpf.ViewModels;
using MenuItem = DiagnosticLabs.Application.Menu.MenuItem;

namespace DiagnosticLabs.Wpf.Views;

/// <summary>
/// Dragging a Lab Results menu item to another place in its group. A drag starts only once the mouse has moved a little, so a plain click
/// still opens the module; a line shows where the item will land, and the view model saves the order on this PC.
/// </summary>
public partial class MainWindow
{
    private const string MenuItemFormat = "DiagnosticLabs.MenuItem";

    private Point _dragStart;
    private MenuItem? _dragItem;
    private InsertionLineAdorner? _insertionLine;


    private static Button? ButtonUnder(DependencyObject? element)
    {
        while (element is not null and not Button)
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);

        return element as Button;
    }

    private static MenuGroupViewModel? ReorderableGroup(object sender) =>
        sender is ItemsControl { Tag: MenuGroupViewModel { CanReorder: true } group } ? group : null;

    private void MenuItems_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Take the item from the button, not from what was hit: the name's text holds only the name string as its data, so a press on
        // the text (rather than the space around it) would not start a drag.
        _dragItem = ReorderableGroup(sender) is not null && ButtonUnder(e.OriginalSource as DependencyObject)?.DataContext is MenuItem item ? item : null;
        _dragStart = e.GetPosition(this);
    }

    private void MenuItems_OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        // a press that ended without a drag (a plain click) must not start one later
        if (e.LeftButton != MouseButtonState.Pressed)
            _dragItem = null;

        if (_dragItem is null || sender is not ItemsControl list)
            return;

        var moved = e.GetPosition(this) - _dragStart;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var item = _dragItem;
        _dragItem = null;

        // The button holds the mouse while pressed; let it go so it neither stays pressed nor opens the module when the item is dropped.
        Mouse.Capture(null);
        try
        {
            DragDrop.DoDragDrop(list, new DataObject(MenuItemFormat, item), DragDropEffects.Move);
        }
        finally
        {
            RemoveInsertionLine();
        }
    }

    private void MenuItems_OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (sender is not ItemsControl list || DraggedItem(sender, e) is not { } item || ReorderableGroup(sender) is not { } group
            || DropTarget(list, e, group.Items.IndexOf(item)) is not { } target)
        {
            e.Effects = DragDropEffects.None;
            RemoveInsertionLine();
            return;
        }

        e.Effects = DragDropEffects.Move;
        if (target.LineY is not { } lineY)
        {
            // over its own place: nothing would move
            RemoveInsertionLine();
            return;
        }

        if (_insertionLine is null || _insertionLine.AdornedElement != list)
        {
            RemoveInsertionLine();
            _insertionLine = new InsertionLineAdorner(list);
            AdornerLayer.GetAdornerLayer(list)?.Add(_insertionLine);
        }

        _insertionLine.Y = lineY;
    }

    private void MenuItems_OnDragLeave(object sender, DragEventArgs e) => RemoveInsertionLine();

    private void MenuItems_OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        RemoveInsertionLine();
        if (sender is not ItemsControl list || DraggedItem(sender, e) is not { } item || ReorderableGroup(sender) is not { } group
            || DropTarget(list, e, group.Items.IndexOf(item)) is not { } target)
            return;

        _viewModel.MoveMenuItem(item, target.NewIndex);
    }

    /// <summary>The item being dragged, when it belongs to the group under the mouse (items do not move between groups).</summary>
    private static MenuItem? DraggedItem(object sender, DragEventArgs e) =>
        ReorderableGroup(sender) is { } group && e.Data.GetData(MenuItemFormat) is MenuItem item && group.Items.Contains(item) ? item : null;

    /// <summary>
    /// Where the dragged item would land. Dropped anywhere on another row it takes that row's place: below it when dragged down, above it
    /// when dragged up, so a short drag onto the next row is enough. Past the last row it goes last. <c>LineY</c> is where the line is drawn,
    /// <c>null</c> over the item's own row (nothing moves).
    /// </summary>
    private static (int NewIndex, double? LineY)? DropTarget(ItemsControl list, DragEventArgs e, int oldIndex)
    {
        var y = e.GetPosition(list).Y;
        double bottom = 0;
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement row)
                return null;

            var top = row.TranslatePoint(new Point(), list).Y;
            bottom = top + row.ActualHeight;
            if (y < top && i == 0)
                return oldIndex == 0 ? (0, null) : (0, top);

            if (y < bottom)
                return i == oldIndex ? (i, null) : (i, i < oldIndex ? top : bottom);
        }

        var last = list.Items.Count - 1;
        return last == oldIndex ? (last, null) : (last, bottom);
    }

    private void RemoveInsertionLine()
    {
        if (_insertionLine is null)
            return;

        AdornerLayer.GetAdornerLayer(_insertionLine.AdornedElement)?.Remove(_insertionLine);
        _insertionLine = null;
    }

    /// <summary>A short accent line across the menu group where a dragged item will be dropped.</summary>
    private sealed class InsertionLineAdorner : Adorner
    {
        private static readonly Pen Line = CreatePen();

        // The line must not take the drag events from the list under it.
        public InsertionLineAdorner(UIElement list) : base(list) => IsHitTestVisible = false;

        private double _y;

        public double Y
        {
            get => _y;
            set
            {
                if (_y.Equals(value))
                    return;

                _y = value;
                InvalidateVisual();
            }
        }

        private static Pen CreatePen()
        {
            var pen = new Pen((Brush)System.Windows.Application.Current.FindResource("AccentBrush"), 2);
            pen.Freeze();
            return pen;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var width = AdornedElement.RenderSize.Width;
            drawingContext.DrawLine(Line, new Point(12, Y), new Point(width - 8, Y));
            drawingContext.DrawEllipse(Line.Brush, null, new Point(12, Y), 3, 3);
        }
    }
}
