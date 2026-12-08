using System.IO;
using System.Windows;
using System.Windows.Controls;
using DiagnosticLabs.Wpf.ViewModels;

namespace UiHarness;

internal static partial class Program
{
    /// <summary>The Lab Results menu in the user's own order: moved, saved on this PC, kept after a reload, reset; other groups stay put.</summary>
    private static void MenuOrderChecks()
    {
        _main.WindowState = WindowState.Normal;
        _main.Width = 1366;
        _main.Height = 728;
        Pump(800);

        var file = MenuOrderFile;
        var lab = _mainVm.Menu.FirstOrDefault(g => g.CanReorder);
        Check("only Lab Results can be reordered", lab is not null && _mainVm.Menu.Count(g => g.CanReorder) == 1 && lab.Name == "Lab Results", lab?.Name ?? "none");
        if (lab is null || lab.Items.Count < 3)
            return;

        var defaultOrder = lab.Items.Select(i => i.ModuleId).ToList();
        Snapshot("menu-1-default.png");

        // the last item goes to the top (as a drag would), the first item one down (Move down)
        var last = lab.Items[^1];
        var first = lab.Items[0];
        Act(() => _mainVm.MoveMenuItem(last, 0), 400);
        Act(() => _mainVm.MoveMenuItemDownCommand.Execute(first), 400);
        var expected = new List<int> { last.ModuleId, defaultOrder[1], first.ModuleId };
        expected.AddRange(defaultOrder.Skip(2).Take(defaultOrder.Count - 3));
        Check("moving reorders the group on show", lab.Items.Select(i => i.ModuleId).SequenceEqual(expected), string.Join(",", lab.Items.Select(i => i.ModuleId)));
        Check("the order is saved in the file on this PC", File.Exists(file) && File.ReadAllText(file).Contains(string.Join(",", expected)), File.Exists(file) ? File.ReadAllText(file) : "no file");

        var otherBefore = _mainVm.Menu.Where(g => !g.CanReorder).SelectMany(g => g.Items).Select(i => i.ModuleId).ToList();
        Act(() => _mainVm.LoadMenuCommand.Execute(null), 1800);
        lab = _mainVm.Menu.First(g => g.CanReorder);
        Check("the saved order is kept after the menu loads again", lab.Items.Select(i => i.ModuleId).SequenceEqual(expected), string.Join(",", lab.Items.Select(i => i.ModuleId)));
        Check("the other groups keep the database order", _mainVm.Menu.Where(g => !g.CanReorder).SelectMany(g => g.Items).Select(i => i.ModuleId).SequenceEqual(otherBefore), "");

        Pump(500);
        var buttons = Descendants<Button>(_main).Where(b => b.DataContext is DiagnosticLabs.Application.Menu.MenuItem).ToList();
        var labIds = lab.Items.Select(i => i.ModuleId).ToHashSet();
        var labButtons = buttons.Where(b => labIds.Contains(((DiagnosticLabs.Application.Menu.MenuItem)b.DataContext).ModuleId)).ToList();
        Check("Lab Results items have Move up / Move down / Reset", labButtons.Count == lab.Items.Count && labButtons.All(b => b.ContextMenu?.Items.Count == 4), $"{labButtons.Count} buttons");
        Check("other menu items have no such menu", buttons.Except(labButtons).All(b => b.ContextMenu is null), "");
        var labTexts = labButtons.OrderBy(b => b.TranslatePoint(new Point(), _main).Y).Select(b => b.Content as string);
        Check("the screen shows the new order", labTexts.SequenceEqual(lab.Items.Select(i => i.Name)), string.Join(" | ", labTexts));
        Snapshot("menu-2-reordered.png");

        Act(() => _mainVm.MoveMenuItemUpCommand.Execute(lab.Items[0]), 400);
        Check("Move up on the first item does nothing", lab.Items[0].ModuleId == expected[0], "");

        Act(() => _mainVm.ResetMenuOrderCommand.Execute(null), 1800);
        lab = _mainVm.Menu.First(g => g.CanReorder);
        Check("Reset brings back the default order and forgets the file", lab.Items.Select(i => i.ModuleId).SequenceEqual(defaultOrder) && !File.Exists(file), string.Join(",", lab.Items.Select(i => i.ModuleId)));

        File.WriteAllText(file, "{ not json");
        Act(() => _mainVm.LoadMenuCommand.Execute(null), 1800);
        Check("a damaged file falls back to the default order", _mainVm.Menu.First(g => g.CanReorder).Items.Select(i => i.ModuleId).SequenceEqual(defaultOrder), "");
        File.Delete(file);
    }
}
