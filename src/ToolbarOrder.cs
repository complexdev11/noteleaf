using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private readonly Dictionary<string, FrameworkElement> fixedToolbarItems = new Dictionary<string, FrameworkElement>();
    private readonly List<string> fixedToolbarOrder = new List<string>();
    private StackPanel toolbarItems;
    private ScrollViewer toolbarScroll;

    private void AddToolbarItem(string key, FrameworkElement element)
    {
        fixedToolbarItems.Add(key, element);
        fixedToolbarOrder.Add(key);
    }

    private static string PenToolbarKey(PenPreset pen) { return "pen-" + pen.ToolbarId; }

    private List<string> EffectiveToolbarOrder()
    {
        var defaults = new List<string>(fixedToolbarOrder);
        defaults.InsertRange(defaults.IndexOf("pen-library"), book.Tools.Pens.Select(PenToolbarKey));
        var existing = new HashSet<string>(defaults);
        var order = book.ToolbarOrder.Where(existing.Contains).Distinct().ToList();
        if (order.Count == 0) return defaults;
        // New presets join the pen area without resetting tools which were already placed.
        for (int i = 0; i < defaults.Count; i++)
        {
            string key = defaults[i];
            if (order.Contains(key)) continue;
            string next = defaults.Skip(i + 1).FirstOrDefault(order.Contains);
            if (next == null) order.Add(key);
            else order.Insert(order.IndexOf(next), key);
        }
        return order;
    }

    private void LayoutToolbar()
    {
        var entries = new Dictionary<string, FrameworkElement>(fixedToolbarItems);
        foreach (var item in penButtons) entries.Add(PenToolbarKey(item.Key), item.Value);
        toolbarItems.Children.Clear();
        foreach (var key in EffectiveToolbarOrder())
        {
            FrameworkElement element;
            if (!entries.TryGetValue(key, out element)) continue;
            element.Tag = key;
            toolbarItems.Children.Add(element);
        }
        if (toolGlider != null) toolGlider.InvalidateArrange();
    }

    private void MoveToolbarPen(PenPreset pen, int newPosition, int offset)
    {
        if (book.ToolbarOrder.Count == 0) return;
        int neighbor = newPosition - Math.Sign(offset);
        var order = EffectiveToolbarOrder();
        var key = PenToolbarKey(pen);
        var other = PenToolbarKey(book.Tools.Pens[neighbor]);
        order.Remove(key);
        order.Insert(order.IndexOf(other) + (offset > 0 ? 1 : 0), key);
        book.ToolbarOrder = order;
    }

    private FrameworkElement BuildToolbarReorderSurface()
    {
        toolGlider = new GliderHost(toolbarItems, Ui.RadiusControl);
        toolbarScroll = new ScrollViewer { Content = toolGlider, MaxWidth = 730, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalAlignment = VerticalAlignment.Center, PanningMode = PanningMode.None };
        toolbarScroll.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
        {
            if (toolbarScroll.ScrollableWidth <= 0) return;
            toolbarScroll.ScrollToHorizontalOffset(toolbarScroll.HorizontalOffset - Math.Sign(e.Delta) * 76);
            e.Handled = true;
        };
        toolbarDrag = new ReorderDrag(toolbarItems, true, MoveToolbarItem) { Scroller = toolbarScroll, Glider = toolGlider };
        return toolbarScroll;
    }

    private ReorderDrag toolbarDrag;
    private GliderHost toolGlider;

    private void MoveToolbarItem(int from, int to)
    {
        var keys = toolbarItems.Children.OfType<FrameworkElement>().Select(item => (string)item.Tag).ToList();
        string source = keys[from];
        keys.RemoveAt(from);
        ReorderToolbarItem(source, to < keys.Count ? keys[to] : null);
    }

    private void ReorderToolbarItem(string source, string before)
    {
        if (source == before) return;
        var order = EffectiveToolbarOrder();
        if (!order.Remove(source)) return;
        int index = before == null ? order.Count : order.IndexOf(before);
        if (index < 0) return;
        order.Insert(index, source);
        if (order.SequenceEqual(EffectiveToolbarOrder())) return;
        book.ToolbarOrder = order;
        LayoutToolbar();
        ScheduleSave();
    }
}
