using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// Settings, Color ring. The preview is the real ring, drawn from the same choices.
internal sealed partial class Noteleaf
{
    private const string RingIcon = "M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 M12,7 L12.1,7 M16.5,10 L16.6,10 M15,15.5 L15.1,15.5 M9,15.5 L9.1,15.5 M7.5,10 L7.6,10";
    private static readonly string[] RingSizeNames = { "Small", "Medium", "Large" };
    private static readonly double[] RingScales = { .85, 1, 1.25 };

    private double RingScale { get { return RingScales[Math.Max(0, Math.Min(book.Tools.RingSize, RingScales.Length - 1))]; } }

    private List<PenPreset> PensOnRing()
    {
        var chosen = book.Tools.RingPensChosen ? book.Tools.RingPenIds ?? new List<string>() : null;
        return book.Tools.Pens.Where(pen => chosen == null ? pen.Favorite : chosen.Contains(pen.ToolbarId)).Take(RingPens).ToList();
    }

    // Choosing colors by hand stops new pen colors from replacing them.
    private void SetRingColors(IEnumerable<string> colors)
    {
        book.Tools.RecentColors = colors.Select(InkHex).Distinct().Take(RingColors).ToList();
        book.Tools.RingKeepsColors = true;
        ScheduleSave();
    }

    // Returns false when the ring has no room for another pen.
    private bool SetRingPen(PenPreset pen, bool on)
    {
        var pens = PensOnRing();
        if (on && !pens.Contains(pen) && pens.Count >= RingPens) return false;
        book.Tools.RingPenIds = pens.Where(item => item != pen).Concat(on ? new[] { pen } : new PenPreset[0]).Select(item => item.ToolbarId).ToList();
        book.Tools.RingPensChosen = true;
        ScheduleSave();
        return true;
    }

    private void RingSettings(StackPanel page)
    {
        var preview = new ColorRing { Scale = RingScale, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        page.Children.Add(new Border { Height = ColorRing.Size * RingScales[2] + 34, Child = preview });

        int slot = 0;
        CheckBox follow = null;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal };
        var change = QuietButton("Change…", null, null);
        var left = DockButton("M15,5 L8,12 L15,19", "Move color left", null);
        var right = DockButton("M9,5 L16,12 L9,19", "Move color right", null);
        var remove = DockButton(TrashIcon, "Remove color", null);
        Action refresh = null;
        refresh = delegate
        {
            preview.Scale = RingScale;
            preview.Choices = RingChoices();
            preview.Hovered = null;
            preview.InvalidateVisual();
            var colors = RecentInk;
            slot = Math.Max(0, Math.Min(slot, colors.Count - 1));
            swatches.Children.Clear();
            for (int i = 0; i < colors.Count; i++)
            {
                int index = i;
                swatches.Children.Add(Swatch(InkName(colors[i]), (Color)ColorConverter.ConvertFromString(colors[i]), i == slot, delegate { slot = index; refresh(); }));
            }
            if (colors.Count < RingColors)
            {
                var add = DockButton(PlusIcon, "Add color…", delegate
                {
                    var picked = ChooseColor("Add a color to the ring", (Color)ColorConverter.ConvertFromString(colors[slot]), settingsWindow);
                    if (!picked.HasValue) return;
                    SetRingColors(colors.Concat(new[] { AppearanceMath.Hex(picked.Value) }));
                    slot = RecentInk.IndexOf(AppearanceMath.Hex(picked.Value));
                    refresh();
                });
                add.Width = add.Height = Ui.ControlHeight;
                swatches.Children.Add(add);
            }
            left.IsEnabled = slot > 0;
            right.IsEnabled = slot < colors.Count - 1;
            remove.IsEnabled = colors.Count > 1;
            if (follow != null) follow.IsChecked = !book.Tools.RingKeepsColors;
        };
        Action<int> move = step =>
        {
            var colors = RecentInk;
            string color = colors[slot];
            colors.RemoveAt(slot);
            slot += step;
            colors.Insert(slot, color);
            SetRingColors(colors);
            refresh();
        };
        change.Click += delegate
        {
            var colors = RecentInk;
            var picked = ChooseColor("Change ring color", (Color)ColorConverter.ConvertFromString(colors[slot]), settingsWindow);
            if (!picked.HasValue) return;
            string color = AppearanceMath.Hex(picked.Value);
            int same = colors.IndexOf(color);
            // Two equal colors would waste a place, so picking one that is there swaps them.
            if (same >= 0) colors[same] = colors[slot];
            colors[slot] = color;
            SetRingColors(colors);
            refresh();
        };
        left.Click += delegate { move(-1); };
        right.Click += delegate { move(1); };
        remove.Click += delegate
        {
            var colors = RecentInk;
            colors.RemoveAt(slot);
            SetRingColors(colors);
            refresh();
        };

        var palette = SettingGroup(page, "Colors");
        SettingRow(palette, "Colors in the ring", "Click one, then change, move or remove it.", swatches);
        var edit = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { change, left, right, remove })
        {
            button.Height = Ui.ControlHeight;
            button.Margin = new Thickness(4, 0, 0, 0);
            edit.Children.Add(button);
        }
        SettingRow(palette, "Selected color", null, edit);
        follow = SettingSwitch(palette, "Add new pen colors", "A color you pick in a pen’s panel takes a place in the ring.", !book.Tools.RingKeepsColors, delegate(bool on)
        {
            SaveSetting(delegate { book.Tools.RecentColors = RecentInk; book.Tools.RingKeepsColors = !on; });
            refresh();
        });

        var pens = SettingGroup(page, "Pens");
        var list = new StackPanel();
        Action showPens = null;
        showPens = delegate
        {
            list.Children.Clear();
            if (!book.Tools.RingPensChosen) return;
            foreach (var item in book.Tools.Pens)
            {
                var pen = item;
                CheckBox toggle = null;
                toggle = SettingSwitch(list, pen.Name, null, PensOnRing().Contains(pen), delegate(bool on)
                {
                    if (!SetRingPen(pen, on)) toggle.IsChecked = false;
                    showPens();
                    refresh();
                });
                toggle.IsEnabled = toggle.IsChecked == true || PensOnRing().Count < RingPens;
            }
        };
        SettingSwitch(pens, "Same pens as the toolbar", "Turn this off to choose up to " + RingPens + " pens.", !book.Tools.RingPensChosen, delegate(bool on)
        {
            SaveSetting(delegate
            {
                book.Tools.RingPenIds = PensOnRing().Select(pen => pen.ToolbarId).ToList();
                book.Tools.RingPensChosen = !on;
            });
            showPens();
            refresh();
        });
        pens.Children.Add(list);
        showPens();

        var tools = SettingGroup(page, "Tools");
        SettingSwitch(tools, "Eraser", null, !book.Tools.RingHidesEraser, delegate(bool on) { SaveSetting(delegate { book.Tools.RingHidesEraser = !on; }); refresh(); });
        SettingSwitch(tools, "Select", "The lasso button from the toolbar.", !book.Tools.RingHidesSelect, delegate(bool on) { SaveSetting(delegate { book.Tools.RingHidesSelect = !on; }); refresh(); });

        var look = SettingGroup(page, "Ring");
        SettingRow(look, "Size", null, new Segmented("Color ring size", RingSizeNames, Array.IndexOf(RingScales, RingScale), delegate(int index)
        {
            SaveSetting(delegate { book.Tools.RingSize = index; });
            refresh();
        }) { Width = 230 });
        refresh();
    }
}
