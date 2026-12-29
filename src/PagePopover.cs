using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

// Quick paper changes and the small live previews shared by popovers and Settings.
internal sealed partial class Noteleaf
{
    // Changes show on the page at once and become one undo step when the popover closes.
    private void PreviewPaper(Action<DocumentPaper> change)
    {
        if (current == null) return;
        string tone = paperTone;
        var next = paperOptions.Copy();
        change(next);
        paperOptions = next;
        if (tone != paperTone)
        {
            ClearPaperSelection();
            RebuildPageArt();
            UpdateTools();
        }
        RefreshPaper();
        pendingGesture = true;
    }

    private void ShowPaperPopover(Button anchor)
    {
        if (current == null) return;
        FinishGesture();
        var panel = PopoverPanel("Paper", 362);
        var thumbnails = new List<PaperPreview>();
        var cards = new Dictionary<string, Button>();
        Slider spacing = null;
        bool syncing = false;
        Action refresh = delegate
        {
            foreach (var thumbnail in thumbnails) thumbnail.InvalidateVisual();
            foreach (var card in cards)
            {
                bool selected = card.Key == paperOptions.Template;
                card.Value.Background = selected ? AccentLight : Brushes.Transparent;
                System.Windows.Automation.AutomationProperties.SetItemStatus(card.Value, selected ? "Selected" : "");
            }
        };
        var tiles = new UniformGrid { Columns = 5 };
        panel.Children.Add(tiles);
        foreach (var template in PaperTemplate.All)
        {
            var item = template;
            var thumbnail = new PaperPreview { Width = 58, Height = 66 };
            thumbnail.Paint = (drawing, size) =>
            {
                drawing.PushClip(new RectangleGeometry(new Rect(size), 4, 4));
                drawing.PushTransform(new ScaleTransform(1.7, 1.7));
                DrawPaperThumbnail(drawing, new Size(size.Width / 1.7 * 1.7, size.Height), paperOptions, item);
                drawing.Pop();
                drawing.Pop();
                drawing.DrawRoundedRectangle(null, new Pen(PaperEdge, 1), new Rect(.5, .5, size.Width - 1, size.Height - 1), 4, 4);
            };
            thumbnails.Add(thumbnail);
            var card = PreviewTile(thumbnail, item.Name == "Engineering grid" ? "Engineering" : item.Name == "Isometric grid" ? "Isometric" : item.Name == "Cornell notes" ? "Cornell" : item.Name, false, null);
            System.Windows.Automation.AutomationProperties.SetName(card, item.Name + " paper");
            card.Height = 94;
            card.Margin = new Thickness(1);
            card.Click += delegate
            {
                PreviewPaper(paper => { paper.Template = item.Name; paper.Spacing = item.Spacing; });
                syncing = true;
                spacing.Value = item.Spacing;
                syncing = false;
                refresh();
            };
            cards.Add(item.Name, card);
            tiles.Children.Add(card);
        }

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 6, 0, 0) };
        var swatches = new List<Button>();
        foreach (string option in PaperAppearance.Options)
        {
            string name = option;
            Button swatch = null;
            swatch = Swatch(name + " paper color", PaperAppearance.Background(name), paperTone == name, delegate
            {
                PreviewPaper(paper => paper.Color = name);
                foreach (var item in swatches) MarkSwatch(item, item == swatch);
                refresh();
            });
            swatches.Add(swatch);
            colors.Children.Add(swatch);
        }
        var custom = DockButton(PlusIcon, "Custom paper color", delegate
        {
            ClosePopover();
            var color = ChooseColor("Paper color", PaperAppearance.Background(paperTone));
            if (!color.HasValue) return;
            PreviewPaper(paper => paper.Color = AppearanceMath.Hex(color.Value));
            FinishGesture();
        });
        custom.Width = custom.Height = Ui.ControlHeight;
        colors.Children.Add(custom);
        panel.Children.Add(colors);

        var sliders = new StackPanel { Margin = new Thickness(8, 2, 8, 6) };
        spacing = PaperSlider(sliders, "Spacing", 8, 120, paperOptions.Spacing, 1, " px", value =>
        {
            if (syncing) return;
            PreviewPaper(paper => paper.Spacing = value);
            refresh();
        });
        PaperSlider(sliders, "Line strength", 0, 100, Math.Round(paperOptions.Opacity * 100), 1, "%", value => { PreviewPaper(paper => paper.Opacity = value / 100); refresh(); });
        PaperSlider(sliders, "Line thickness", .25, 6, paperOptions.Thickness, .25, " px", value => { PreviewPaper(paper => paper.Thickness = value); refresh(); });
        panel.Children.Add(sliders);
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Page size, margins and layout…", PageIcon, delegate { ShowPaperPicker(1); }));
        refresh();
        ShowPopover(anchor, panel, PlacementMode.Top);
        if (popover != null) popover.Closed += delegate { FinishGesture(); };
    }

    // A real ink surface with the same packet filter as the page, for trying a pen in place.
    private sealed class InkTestPad : Border
    {
        private readonly Noteleaf owner;
        private readonly StudyInkCanvas pad = new StudyInkCanvas { EditingMode = InkCanvasEditingMode.Ink, ClipToBounds = true };

        internal InkTestPad(Noteleaf owner, double height)
        {
            this.owner = owner;
            Height = height;
            CornerRadius = new CornerRadius(Ui.RadiusControl);
            BorderBrush = Line;
            BorderThickness = new Thickness(1);
            var layers = new Grid();
            layers.Children.Add(pad);
            var prompt = Label("Try the pen here", Ui.Small, new SolidColorBrush(AppearanceMath.Legible(Colors.Gray, PaperAppearance.Background(owner.paperTone), 4.5)));
            prompt.HorizontalAlignment = HorizontalAlignment.Center;
            prompt.IsHitTestVisible = false;
            layers.Children.Add(prompt);
            var clear = DockButton(RestoreIcon, "Clear test area", delegate { pad.Strokes.Clear(); });
            clear.Width = clear.Height = 26;
            clear.HorizontalAlignment = HorizontalAlignment.Right;
            clear.VerticalAlignment = VerticalAlignment.Top;
            clear.Margin = new Thickness(0, 3, 3, 0);
            clear.Foreground = prompt.Foreground;
            clear.Visibility = Visibility.Collapsed;
            layers.Children.Add(clear);
            Child = layers;
            pad.StrokeCollected += delegate { prompt.Visibility = Visibility.Collapsed; clear.Visibility = Visibility.Visible; };
            clear.Click += delegate { prompt.Visibility = Visibility.Visible; clear.Visibility = Visibility.Collapsed; };
            pad.Loaded += delegate { pad.RefreshDevices(); };
            System.Windows.Automation.AutomationProperties.SetName(pad, "Handwriting test area");
        }

        internal void Use(PenPreset pen)
        {
            // The frame paints the paper so its corners stay round.
            pad.Background = Brushes.Transparent;
            Background = new SolidColorBrush(PaperAppearance.Background(owner.paperTone));
            var response = pen.Response.Copy();
            response.PenOnly = false;
            pad.Configure(response, pen.Smooth);
            pad.DefaultDrawingAttributes = PenStyles.Attributes(pen, owner.paperTone);
        }
    }

    // Shows what the chosen eraser would really leave behind, using the same erase calls as the page.
    private sealed class EraserSample : FrameworkElement
    {
        private readonly Noteleaf owner;
        private readonly EraserMode? mode;
        internal EraserSample(Noteleaf owner, EraserMode? mode = null) { this.owner = owner; this.mode = mode; ClipToBounds = true; }

        private static Stroke Wave(double start, double end, double y, double size, Color color, double thickness, bool highlight)
        {
            var points = new StylusPointCollection();
            for (double x = start; x <= end; x += 3)
                points.Add(new StylusPoint(x, y + (highlight ? 0 : Math.Sin(x * .16) * size * (.65 + .35 * Math.Sin(x * .051))), .5f));
            return new Stroke(points, new DrawingAttributes { Color = color, Width = thickness, Height = thickness, IsHighlighter = highlight, FitToCurve = !highlight });
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 24 || h < 16) return;
            var kind = mode ?? owner.Gestures.Eraser;
            double diameter = EraserDiameter(owner.book.Tools.EraserSize, kind);
            if (mode.HasValue) diameter = Math.Min(diameter, h * .6);
            double middle = h * .5, size = h * .16;
            // Two strokes with a highlight over the second. The eraser passes through the second one.
            var marker = Wave(w * .46, w - 12, middle, size, Color.FromRgb(245, 204, 82), h * .34, true);
            var ink = Wave(w * .46, w - 10, middle, size, Ink.Color, mode.HasValue ? 1.8 : 2.4, false);
            var untouched = Wave(8, w * .38, middle, size, Ink.Color, mode.HasValue ? 1.8 : 2.4, false);
            double at = w * .7;
            var path = new[] { new Point(at, middle - h * .3), new Point(at, middle), new Point(at, middle + h * .3) };
            drawing.DrawGeometry(Ink, null, untouched.GetGeometry());
            foreach (var stroke in new[] { marker, ink })
            {
                var brush = new SolidColorBrush(stroke.DrawingAttributes.Color) { Opacity = stroke == marker ? .55 : 1 };
                if (!CanErase(stroke, kind)) { drawing.DrawGeometry(brush, null, stroke.GetGeometry()); continue; }
                if (kind == EraserMode.Partial || kind == EraserMode.Precision)
                {
                    foreach (var rest in stroke.GetEraseResult(path, new EllipseStylusShape(diameter, diameter))) drawing.DrawGeometry(brush, null, rest.GetGeometry());
                    continue;
                }
                brush.Opacity = .13;
                drawing.DrawGeometry(brush, null, stroke.GetGeometry());
            }
            drawing.DrawEllipse(null, new Pen(AccentBorder, 1.4), path[1], diameter / 2, diameter / 2);
        }
    }
}