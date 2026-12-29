using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class Noteleaf
{
    private Button penLibraryButton;
    private PenPreset lastWritingPen;
    private PenPreset lastHighlighter;

    private void RebuildPenTray()
    {
        penButtons.Clear();
        foreach (var entry in book.Tools.Pens.Where(pen => pen.Favorite || pen == ActivePreset))
        {
            var pen = entry;
            var button = DockButton(null, PenTooltip(pen), null);
            button.Height = 52;
            button.Width = 36;
            button.ClipToBounds = true;
            button.VerticalContentAlignment = VerticalAlignment.Top;
            button.Template = ButtonTemplate(radius: Ui.RadiusControl);
            button.Content = DrawPenNib(pen, 28, 62);
            button.Click += delegate
            {
                if (!imageMoveMode && tool == "Pen" && ActivePreset == pen) ShowPenDetails(button, pen);
                else ChangePen(book.Tools.Pens.IndexOf(pen));
            };
            Action edit = delegate
            {
                ChangePen(book.Tools.Pens.IndexOf(pen));
                ShowPenDetails(PenAnchor(pen), pen);
            };
            button.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; edit(); };
            button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.F4) return;
                e.Handled = true;
                edit();
            };
            Swell.Add(button, delegate(Swell.Part part) { StandPen(button, part); });
            penButtons.Add(pen, button);
        }
        // Pens that stay slide to their new places when one joins or leaves.
        SlideChildren(toolbarItems, LayoutToolbar);
    }

    private string PenTooltip(PenPreset pen)
    {
        int number = book.Tools.Pens.IndexOf(pen) + 1;
        return pen.Name + (number > 0 && number < 10 ? " (" + number + ")" : "") + " · click again for settings";
    }

    private Button PenAnchor(PenPreset pen)
    {
        Button button;
        return penButtons.TryGetValue(pen, out button) ? button : penLibraryButton;
    }

    private void UpdatePenButton(PenPreset pen)
    {
        Button button;
        if (!penButtons.TryGetValue(pen, out button)) return;
        button.ToolTip = PenTooltip(pen);
        System.Windows.Automation.AutomationProperties.SetName(button, PenTooltip(pen));
        button.Content = DrawPenNib(pen, 28, 62);
        Swell.Reshape(button);
    }

    private void ChangePen(int index)
    {
        var previous = ActivePreset;
        book.Tools.ActivePen = index;
        var pen = ActivePreset;
        if (pen.Kind == PenKind.Highlighter) lastHighlighter = pen;
        else lastWritingPen = pen;
        if (pen != previous && (!previous.Favorite || !pen.Favorite)) RebuildPenTray();
        SetTool("Pen");
        RevealPen(pen);
        ScheduleSave();
    }

    private void RevealPen(PenPreset pen)
    {
        PenAnchor(pen).BringIntoView();
    }

    private void ChooseWritingPen()
    {
        var pen = ActivePreset.Kind != PenKind.Highlighter ? ActivePreset : lastWritingPen;
        if (pen == null || !book.Tools.Pens.Contains(pen) || pen.Kind == PenKind.Highlighter)
            pen = book.Tools.Pens.FirstOrDefault(item => item.Kind != PenKind.Highlighter) ?? ActivePreset;
        ChangePen(book.Tools.Pens.IndexOf(pen));
    }

    private void ChooseHighlighter()
    {
        var pen = lastHighlighter;
        if (pen == null || !book.Tools.Pens.Contains(pen) || pen.Kind != PenKind.Highlighter)
            pen = book.Tools.Pens.FirstOrDefault(item => item.Kind == PenKind.Highlighter);
        if (pen != null) ChangePen(book.Tools.Pens.IndexOf(pen));
        else SetStatus("Add a highlighter from the pen library.");
    }

    private PenPreset InsertPen(string name, PenPreset copy)
    {
        var pen = copy == null ? PenStyles.Create(PenKind.Ballpoint) : copy.Copy();
        pen.ToolbarId = Guid.NewGuid().ToString("N");
        pen.Name = name;
        book.Tools.Pens.Add(pen);
        RebuildPenTray();
        ChangePen(book.Tools.Pens.Count - 1);
        return pen;
    }

    private void MovePen(PenPreset pen, int offset)
    {
        int index = book.Tools.Pens.IndexOf(pen);
        int target = index + offset;
        if (index < 0 || target < 0 || target >= book.Tools.Pens.Count) return;
        var active = ActivePreset;
        book.Tools.Pens.RemoveAt(index);
        book.Tools.Pens.Insert(target, pen);
        book.Tools.ActivePen = book.Tools.Pens.IndexOf(active);
        MoveToolbarPen(pen, target, offset);
        RebuildPenTray();
        UpdateTools();
        RevealPen(active);
        ScheduleSave();
    }

    private void RemovePen(PenPreset pen)
    {
        int index = book.Tools.Pens.IndexOf(pen);
        if (index < 0 || book.Tools.Pens.Count < 2) return;
        var active = ActivePreset;
        book.Tools.Pens.RemoveAt(index);
        book.Tools.ActivePen = active == pen ? Math.Min(index, book.Tools.Pens.Count - 1) : book.Tools.Pens.IndexOf(active);
        RebuildPenTray();
        ChangePen(book.Tools.ActivePen);
    }

    private void SetFavorite(PenPreset pen)
    {
        pen.Favorite = !pen.Favorite;
        RebuildPenTray();
        UpdateTools();
        RevealPen(ActivePreset);
        ScheduleSave();
    }

    private void ShowPenLibrary()
    {
        var panel = PopoverPanel("Pen library", 322);
        var add = MakeButton("New preset", PlusIcon, "Create a pen preset", delegate
        {
            ShowPenTypes(penLibraryButton, "New preset", type =>
            {
                var preset = InsertPen(PenStyles.Name(type), PenStyles.Create(type));
                ShowPenDetails(PenAnchor(preset), preset);
            }, ShowPenLibrary);
        });
        add.Background = Accent;
        add.Template = ButtonTemplate(tactile: true);
        add.Foreground = OnAccent;
        add.Height = Ui.ControlHeight;
        add.Margin = new Thickness(2, 0, 2, 0);
        panel.Children.Add(add);
        var rows = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        var scroll = new ScrollViewer { Content = rows, MaxHeight = Math.Min(390, SystemParameters.WorkArea.Height * .52),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        panel.Children.Add(scroll);
        foreach (var entry in book.Tools.Pens)
        {
            var pen = entry;
            var row = new DockPanel { Margin = new Thickness(0, 1, 3, 1) };
            var favorite = DockButton(null, pen.Favorite ? "Unpin " + pen.Name + " from toolbar" : "Pin " + pen.Name + " to toolbar", delegate
            {
                SetFavorite(pen);
                ShowPenLibrary();
            });
            favorite.Content = PinMark(pen.Favorite);
            DockPanel.SetDock(favorite, Dock.Right);
            row.Children.Add(favorite);
            string type = PenStyles.Name(pen.Kind);
            string detail = (pen.Name == type ? "" : type + " · ") + pen.Width.ToString("0.##") + " px · " + pen.Opacity.ToString("P0");
            var open = PenTypeRow(pen, pen.Name, detail, delegate
            {
                ChangePen(book.Tools.Pens.IndexOf(pen));
                ShowPenDetails(PenAnchor(pen), pen);
            });
            if (ActivePreset == pen) open.Background = AccentLight;
            row.Children.Add(open);
            rows.Children.Add(row);
        }
        ShowPopover(penLibraryButton, panel);
    }

    private void ShowPenTypes(Button anchor, string title, Action<PenKind> choose, Action back)
    {
        var panel = PopoverPanel(title, 318);
        if (title == "Change pen type") panel.Children.Add(Label("Applies the type’s default nib and dynamics.", 12, Muted,
            FontWeights.Normal, new Thickness(5, 0, 0, 5)));
        foreach (var type in PenStyles.Types)
        {
            var kind = type;
            panel.Children.Add(PenTypeRow(PenStyles.Create(kind), PenStyles.Name(kind), PenDescription(kind), delegate { choose(kind); }));
        }
        panel.Children.Add(MakeButton("Back", null, "Return to the previous pen panel", back));
        ShowPopover(anchor, panel);
    }

    private static string PenDescription(PenKind kind)
    {
        switch (kind)
        {
            case PenKind.Ballpoint: return "Round tip with restrained pressure variation";
            case PenKind.Fountain: return "Angled oval nib with varied stroke width";
            case PenKind.FineLiner: return "Fine, fixed-width line";
            case PenKind.Pencil: return "Translucent, lightly tapered lead";
            case PenKind.Brush: return "Flexible width and tapered ends";
            case PenKind.Marker: return "Broad, angled chisel tip";
            default: return "Wide, transparent color for highlighting";
        }
    }

    private static Button PenTypeRow(PenPreset pen, string title, string detail, Action action)
    {
        var button = MakeButton(null, null, title, action);
        button.Height = 48;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var row = new DockPanel();
        var icon = DrawPenNib(pen, 26, 34);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Label(title, 13, Ink, FontWeights.SemiBold);
        var caption = Label(detail, 11, Muted);
        name.TextTrimming = caption.TextTrimming = TextTrimming.CharacterEllipsis;
        labels.Children.Add(name);
        labels.Children.Add(caption);
        row.Children.Add(labels);
        button.Content = row;
        SwellRow(button, icon, labels, 48, 0);
        return button;
    }

    private static readonly Dictionary<string, ImageSource> penDrawings = new Dictionary<string, ImageSource>();

    // Each instrument has its own barrel, collar and tip. The nib points up and the barrel runs off the bottom edge.
    private static Image DrawPenNib(PenPreset pen, double width, double height)
    {
        double length = 30 * height / width;
        string key = pen.Kind + pen.Color + length.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        ImageSource source;
        if (!penDrawings.TryGetValue(key, out source))
        {
            if (penDrawings.Count > 200) penDrawings.Clear();
            penDrawings[key] = source = PaintPen(pen, length);
        }
        return new Image { Source = source, Width = width, Height = height, IsHitTestVisible = false };
    }

    private static Brush Barrel(Color color)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        // Light from the upper left: a narrow bright band, a core shadow, and a little light back from the desk at the far edge.
        brush.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.Black, .22), 0));
        brush.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.White, .1), .14));
        brush.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.White, .52), .27));
        brush.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.White, .14), .38));
        brush.GradientStops.Add(new GradientStop(color, .56));
        brush.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.Black, .3), .87));
        brush.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.Black, .16), 1));
        return brush;
    }

    private static ImageSource PaintPen(PenPreset pen, double length)
    {
        var color = (Color)ColorConverter.ConvertFromString(pen.Color);
        color.A = 255;
        Brush pigment = new SolidColorBrush(color), glossy = Barrel(color);
        Color white = Color.FromRgb(240, 241, 243), metal = Color.FromRgb(176, 182, 190), dark = Color.FromRgb(58, 62, 69), wood = Color.FromRgb(222, 184, 135);
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(132, 78, 84, 94)), .6);
        var group = new DrawingGroup();
        using (var draw = group.Open())
        {
            draw.PushClip(new RectangleGeometry(new Rect(0, 0, 30, length)));
            draw.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 30, length));
            Action<Brush, double, double, double> tube = (brush, left, top, bottom) =>
                draw.DrawRectangle(brush, edge, new Rect(left, top, 30 - left * 2, Math.Max(1, bottom - top)));
            double end = length + 4;
            switch (pen.Kind)
            {
                case PenKind.Fountain:
                    draw.DrawGeometry(Barrel(Color.FromRgb(214, 178, 96)), edge, Geometry.Parse("M15,2 C16.6,7 20,11 20,16 L18.6,22 L11.4,22 L10,16 C10,11 13.4,7 15,2 Z"));
                    draw.DrawLine(new Pen(ColorBrush("#6B5423"), .9), new Point(15, 3), new Point(15, 13));
                    draw.DrawEllipse(ColorBrush("#6B5423"), null, new Point(15, 14), 1.2, 1.2);
                    draw.DrawGeometry(Barrel(dark), edge, Geometry.Parse("M11,22 L19,22 L20.5,33 L9.5,33 Z"));
                    tube(glossy, 8.5, 33, 37);
                    tube(Barrel(dark), 8, 37, end);
                    break;
                case PenKind.FineLiner:
                    draw.DrawRectangle(pigment, null, new Rect(14.2, 2, 1.6, 5));
                    draw.DrawGeometry(Barrel(metal), edge, Geometry.Parse("M13.4,6 L16.6,6 L17.4,13 L12.6,13 Z"));
                    draw.DrawGeometry(Barrel(dark), edge, Geometry.Parse("M12.4,13 L17.6,13 L20,24 L10,24 Z"));
                    tube(Barrel(white), 10, 24, end);
                    tube(glossy, 10, 34, 38);
                    break;
                case PenKind.Pencil:
                    draw.DrawGeometry(new SolidColorBrush(wood), edge, Geometry.Parse("M15,2 L21,23 L9,23 Z"));
                    draw.DrawGeometry(pigment, null, Geometry.Parse("M15,2 L17.1,9.4 L12.9,9.4 Z"));
                    draw.DrawRectangle(new SolidColorBrush(AppearanceMath.Mix(color, Colors.White, .3)), null, new Rect(9, 22, 4, end));
                    draw.DrawRectangle(pigment, null, new Rect(13, 22, 4.4, end));
                    draw.DrawRectangle(new SolidColorBrush(AppearanceMath.Mix(color, Colors.Black, .26)), null, new Rect(17.4, 22, 3.6, end));
                    draw.DrawGeometry(new SolidColorBrush(wood), null, Geometry.Parse("M9,20 L21,20 L21,23 Q19.2,26 17.4,23 Q15.2,26.5 13,23 Q11,26 9,23 Z"));
                    draw.DrawLine(edge, new Point(9, 23), new Point(9, end));
                    draw.DrawLine(edge, new Point(21, 23), new Point(21, end));
                    break;
                case PenKind.Brush:
                    draw.DrawGeometry(pigment, edge, Geometry.Parse("M16.5,1.5 C15.5,8 21,11 19.4,20 L10.6,20 C8.6,11 14,8 16.5,1.5 Z"));
                    draw.DrawGeometry(Barrel(metal), edge, Geometry.Parse("M10.6,20 L19.4,20 L20,31 L10,31 Z"));
                    draw.DrawLine(new Pen(ColorBrush("#7C838C"), .8), new Point(10.2, 27), new Point(19.8, 27));
                    draw.DrawGeometry(Barrel(Color.FromRgb(122, 84, 62)), edge, Geometry.Parse("M10,31 L20,31 C21.5,40 20.5,50 20,70 L10,70 C9.5,50 8.5,40 10,31 Z"));
                    break;
                case PenKind.Marker:
                    draw.DrawGeometry(pigment, edge, Geometry.Parse("M10.5,8 L19.5,2.5 L20.5,14 L9.5,14 Z"));
                    draw.DrawGeometry(Barrel(dark), edge, Geometry.Parse("M9,14 L21,14 L23.5,24 L6.5,24 Z"));
                    tube(glossy, 6, 24, end);
                    draw.DrawRectangle(new SolidColorBrush(white), null, new Rect(6.4, 32, 17.2, 7));
                    break;
                case PenKind.Highlighter:
                    draw.DrawGeometry(pigment, edge, Geometry.Parse("M8.5,7 L21.5,2.5 L21.5,13 L8.5,13 Z"));
                    draw.DrawGeometry(Barrel(white), edge, Geometry.Parse("M7.5,13 L22.5,13 L25,22 L5,22 Z"));
                    tube(glossy, 5, 22, end);
                    draw.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), null, new Rect(8, 27, 3, end));
                    break;
                default:
                    draw.DrawGeometry(pigment, null, Geometry.Parse("M14,4 A1,1.6 0 0 1 16,4 L16,7 L14,7 Z"));
                    draw.DrawGeometry(Barrel(metal), edge, Geometry.Parse("M13.8,6.5 L16.2,6.5 L19.6,20 L10.4,20 Z"));
                    tube(glossy, 9.6, 20, 36);
                    for (double y = 24; y < 34; y += 3) draw.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), .9), new Point(10.4, y), new Point(19.6, y));
                    tube(Barrel(white), 9.6, 36, end);
                    break;
            }
            draw.Pop();
        }
        group.Freeze();
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    internal static Stroke PenSample(PenPreset pen, string tone)
    {
        var attr = PenStyles.Attributes(pen, tone);
        var profile = new InkResponse(pen.Response, true, pen.Smooth, pen.Pressure, attr.Width);
        var packet = new StudyInkCanvas.PacketFilter(profile);
        var points = new StylusPointCollection();
        for (int i = 0; i <= 112; i++)
        {
            double t = i / 112.0;
            double y = 32 + Math.Sin(t * 3 * Math.PI) * (19 - attr.Width * .20) - 7 * t;
            float pressure = (float)(.21 + .70 * Math.Pow(Math.Sin(Math.PI * t), .7));
            points.Add(packet.Apply(new StylusPoint(31 + t * 270, y, pressure), i == 112));
        }
        var stroke = new Stroke(points, attr);
        StrokeFinisher.Refine(stroke, profile, pen.Pressure);
        return stroke;
    }

    private DrawingImage PenSampleImage(PenPreset pen)
    {
        var group = new DrawingGroup();
        using (var drawing = group.Open())
        {
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 332, 66));
            PenSample(pen, paperTone).Draw(drawing);
        }
        group.Freeze();
        return new DrawingImage(group);
    }

    private static FrameworkElement PinMark(bool pinned)
    {
        var star = IconGlyph(StarIcon, pinned ? AccentBorder : Muted, 16);
        if (pinned) star.Fill = AccentBorder;
        return star;
    }

    private Button SolidPenAction(string label, Action action)
    {
        var button = MakeButton(label, null, label, action);
        button.ToolTip = null;
        button.Foreground = Ink;
        button.FontSize = Ui.Small;
        button.Height = Ui.ControlHeight;
        button.Margin = new Thickness(1);
        return button;
    }

    private void ShowPenDetails(Button anchor, PenPreset pen, int initialTab = 0)
    {
        var panel = PopoverPanel(null, 342);
        var header = new DockPanel { Margin = new Thickness(6, 2, 2, 8) };
        panel.Children.Add(header);
        var favorite = DockButton(null, pen.Favorite ? "Unpin from toolbar" : "Pin to toolbar", delegate
        {
            ClosePopover();
            SetFavorite(pen);
            ShowPenDetails(PenAnchor(pen), pen, initialTab);
        });
        favorite.Content = PinMark(pen.Favorite);
        DockPanel.SetDock(favorite, Dock.Right);
        header.Children.Add(favorite);
        var icon = DrawPenNib(pen, 31, 42);
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.Add(icon);
        var heading = new StackPanel { Margin = new Thickness(7, 1, 3, 0) };
        var name = Label(pen.Name, Ui.Title, Ink, FontWeights.SemiBold);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.Children.Add(name);
        string typeName = PenStyles.Name(pen.Kind);
        var typeButton = MakeButton(pen.Name == typeName ? "Change type" : typeName, null, "Change pen type", delegate
        {
            ShowPenTypes(anchor, "Change pen type", kind =>
            {
                if (kind != pen.Kind) ChangeInk(delegate { PenStyles.ChangeKind(pen, kind); });
                UpdatePenButton(pen);
                ShowPenDetails(anchor, pen, initialTab);
            }, delegate { ShowPenDetails(anchor, pen, initialTab); });
        });
        typeButton.Height = 22;
        typeButton.FontSize = 11;
        typeButton.Padding = new Thickness(0);
        typeButton.HorizontalAlignment = HorizontalAlignment.Left;
        var typeArrow = IconGlyph(ChevronIcon, Muted, 8);
        typeArrow.Margin = new Thickness(5, 1, 0, 0);
        ((StackPanel)typeButton.Content).Children.Add(typeArrow);
        heading.Children.Add(typeButton);
        header.Children.Add(heading);

        var sample = new Image { Source = PenSampleImage(pen), Height = 66, Stretch = Stretch.Uniform };
        panel.Children.Add(new Border { Child = sample, Background = new SolidColorBrush(PaperAppearance.Background(paperTone)),
            BorderBrush = PaperEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Ui.RadiusControl),
            Margin = new Thickness(2, 0, 2, 8), ClipToBounds = true });
        var pages = Enumerable.Range(0, 3).Select(i => new StackPanel { Margin = new Thickness(8, 0, 10, 8) }).ToArray();
        var inspector = new ScrollViewer { MaxHeight = Math.Min(408, Math.Max(180, SystemParameters.WorkArea.Height * .47)),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        string[] sections = { "Ink", "Dynamics", "Advanced" };
        Action<int> select = index =>
        {
            int direction = Math.Sign(index - initialTab);
            initialTab = index;
            ResizeSmoothly(inspector, delegate
            {
                inspector.Content = pages[index];
                inspector.ScrollToTop();
            });
            SlideIn(pages[index], direction);
        };
        panel.Children.Add(new Segmented("Pen settings", sections, initialTab, select) { Margin = new Thickness(2, 0, 2, 2) });
        panel.Children.Add(inspector);
        var pad = new InkTestPad(this, 78) { Margin = new Thickness(2, 2, 2, 4) };
        panel.Children.Add(pad);

        var ink = pages[0];
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-4, 0, 0, 0) };
        var colorButtons = new List<Button>();
        var curve = new PressureEditor { Height = 118, Focusable = true, Margin = new Thickness(0, 2, 0, 2) };
        System.Windows.Automation.AutomationProperties.SetName(curve, "Pen pressure curve. Drag the point or use arrow keys.");
        var curveLabel = Label("", 11, Muted, FontWeights.Normal, new Thickness(0, 3, 0, 4));
        var chipButtons = new List<Button>();
        Slider angle = null, taper = null;
        Panel limits = null;
        double[] widths = ThicknessPresets(pen.Kind);
        Action refresh = delegate
        {
            sample.Source = PenSampleImage(pen);
            UpdatePenButton(pen);
            var current = AppearanceMath.Hex((Color)ColorConverter.ConvertFromString(pen.Color));
            for (int i = 0; i < colorButtons.Count; i++) MarkSwatch(colorButtons[i], current == InkShades[i]);
            pad.Use(pen);
            for (int i = 0; i < chipButtons.Count; i++) chipButtons[i].Background = Math.Abs(pen.Width - widths[i]) < .01 ? AccentLight : Brushes.Transparent;
            curve.Response = new InkResponse(pen.Response, true);
            curve.IsEnabled = pen.Pressure;
            curve.Opacity = pen.Pressure ? 1 : .52;
            if (taper != null) taper.IsEnabled = pen.Pressure;
            if (limits != null) { limits.IsEnabled = pen.Pressure; limits.Opacity = pen.Pressure ? 1 : .52; }
            if (angle != null) angle.IsEnabled = pen.Chisel || pen.NibAspect < .995;
            curveLabel.Text = string.Format("Curve point · {0:P0} input → {1:P0} output", curve.RawPivot, curve.OutputPivot);
            curve.InvalidateVisual();
        };
        Action<Action> update = action => { ChangeInk(action); refresh(); };
        Action<Action> updateResponse = action => update(delegate { pen.Response.Profile = "Custom"; action(); });
        ink.Children.Add(new Border { Height = 6 });
        ink.Children.Add(swatches);
        for (int i = 0; i < InkShades.Length; i++)
        {
            string value = InkShades[i];
            var button = Swatch(InkShadeNames[i], (Color)ColorConverter.ConvertFromString(value), false, delegate { update(delegate { pen.Color = value; RememberInk(value); }); });
            swatches.Children.Add(button);
            colorButtons.Add(button);
        }
        var customInk = DockButton(PlusIcon, "Custom color…", delegate
        {
            ClosePopover();
            var chosen = ChooseColor("Custom ink color", (Color)ColorConverter.ConvertFromString(pen.Color));
            if (chosen.HasValue) update(delegate { pen.Color = AppearanceMath.Hex(chosen.Value); RememberInk(pen.Color); });
            ShowPenDetails(anchor, pen, initialTab);
        });
        customInk.Width = customInk.Height = Ui.ControlHeight;
        swatches.Children.Add(customInk);
        var chips = new UniformGrid { Columns = 4 };
        var thickness = PaperSlider(ink, "Thickness", .75, 56, pen.Width, .25, " px", value => update(delegate { pen.Width = value; }));
        foreach (double width in widths)
        {
            double selected = width;
            var chip = SolidPenAction(width.ToString("0.##") + " px", delegate { thickness.Value = selected; });
            var mark = new StackPanel { Orientation = Orientation.Horizontal };
            double dot = Math.Max(1.5, Math.Min(15, width * (widths[3] > 15 ? 15 / widths[3] : 1.6)));
            mark.Children.Add(new System.Windows.Shapes.Ellipse { Width = dot, Height = dot, Fill = Ink, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            mark.Children.Add(new TextBlock { Text = width.ToString("0.##"), VerticalAlignment = VerticalAlignment.Center });
            chip.Content = mark;
            chips.Children.Add(chip);
            chipButtons.Add(chip);
        }
        ink.Children.Add(chips);
        PaperSlider(ink, "Opacity", 5, 100, pen.Opacity * 100, 1, "%", value => update(delegate { pen.Opacity = value / 100; }));

        var dynamics = pages[1];
        var pressure = Check(dynamics, "Use tablet pressure", pen.Pressure);
        pressure.Click += delegate { update(delegate { pen.Pressure = pressure.IsChecked == true; }); };
        Field(dynamics, "Pressure curve");
        dynamics.Children.Add(PaperCard(Side, curve));
        dynamics.Children.Add(curveLabel);
        curve.Adjust = (x, y) => updateResponse(delegate
        {
            var range = curve.Response;
            pen.Response.PressureX = InkResponse.Clamp((x - range.InputMin) / (range.InputMax - range.InputMin), .12, .88);
            pen.Response.PressureY = InkResponse.Clamp((y - range.OutputMin) / (range.OutputMax - range.OutputMin), .07, .93);
        });
        PaperSlider(dynamics, "Smoothing", 0, 100, pen.Smooth ? pen.Response.Smoothing * 100 : 0, 1, "%", value => updateResponse(delegate
        { pen.Smooth = value > 0; pen.Response.Smoothing = value / 100; }));
        PaperSlider(dynamics, "Stabilization", 0, 55, pen.Response.Stabilization * 100, 1, "%", value =>
            updateResponse(delegate { pen.Response.Stabilization = value / 100; }));
        taper = PaperSlider(dynamics, "Endpoint taper", 0, 100, pen.Response.Taper * 100, 1, "%", value => updateResponse(delegate { pen.Response.Taper = value / 100; }));

        var advanced = pages[2];
        var chisel = Check(advanced, "Chisel nib", pen.Chisel);
        chisel.Click += delegate { update(delegate { pen.Chisel = chisel.IsChecked == true; }); };
        PaperSlider(advanced, "Nib height", 24, 100, pen.NibAspect * 100, 1, "%", value => update(delegate { pen.NibAspect = value / 100; }));
        angle = PaperSlider(advanced, "Nib angle", -90, 90, pen.NibAngle, 1, "°", value => update(delegate { pen.NibAngle = value; }));
        Field(advanced, "Preset order");
        var order = new UniformGrid { Columns = 2 };
        advanced.Children.Add(order);
        var earlier = SolidPenAction("Move earlier", delegate { ClosePopover(); MovePen(pen, -1); ShowPenDetails(PenAnchor(pen), pen, 2); });
        var later = SolidPenAction("Move later", delegate { ClosePopover(); MovePen(pen, 1); ShowPenDetails(PenAnchor(pen), pen, 2); });
        earlier.IsEnabled = book.Tools.Pens.IndexOf(pen) > 0;
        later.IsEnabled = book.Tools.Pens.IndexOf(pen) < book.Tools.Pens.Count - 1;
        order.Children.Add(earlier);
        order.Children.Add(later);
        limits = new StackPanel();
        advanced.Children.Add(limits);
        AddPenPressureLimits(limits, pen, updateResponse);

        panel.Children.Add(MenuLine());
        var actions = new UniformGrid { Columns = 4 };
        panel.Children.Add(actions);
        actions.Children.Add(SolidPenAction("Library", ShowPenLibrary));
        actions.Children.Add(SolidPenAction("Rename", delegate
        {
            ClosePopover();
            var renamed = EnterName("Rename preset", "Preset name", pen.Name);
            if (renamed != null) update(delegate { pen.Name = renamed; });
            ShowPenDetails(anchor, pen, initialTab);
        }));
        actions.Children.Add(SolidPenAction("Duplicate", delegate
        {
            ClosePopover();
            var clone = InsertPen(pen.Name.Substring(0, Math.Min(65, pen.Name.Length)) + " copy", pen);
            ShowPenDetails(PenAnchor(clone), clone, initialTab);
        }));
        var remove = SolidPenAction("Delete", delegate
        {
            ClosePopover();
            if (ShowNotice("Delete pen preset?", "Remove “" + pen.Name + "” from your pen library.", "Delete preset", "Cancel"))
            {
                RemovePen(pen);
                ShowPenLibrary();
            }
            else ShowPenDetails(anchor, pen, initialTab);
        });
        remove.Foreground = Danger;
        remove.IsEnabled = book.Tools.Pens.Count > 1;
        actions.Children.Add(remove);
        select(initialTab);
        refresh();
        ShowPopover(anchor, panel);
        if (popover != null) DrawAlong(sample);
    }

    private static double[] ThicknessPresets(PenKind kind)
    {
        switch (kind)
        {
            case PenKind.FineLiner: return new[] { .75, 1.25, 1.75, 2.5 };
            case PenKind.Brush: return new[] { 3.0, 6, 10, 16 };
            case PenKind.Marker: return new[] { 6.0, 9, 12, 18 };
            case PenKind.Highlighter: return new[] { 12.0, 18, 24, 36 };
            default: return new[] { 1.0, 2, 4, 6 };
        }
    }

    private static void AddPenPressureLimits(Panel parent, PenPreset pen, Action<Action> update)
    {
        var settings = pen.Response;
        var controls = new List<Slider>();
        var values = new List<Func<double>>();
        bool setting = false;
        Action<string, double, double, Func<double>, Action<double>> add = (name, min, max, get, set) =>
        {
            controls.Add(PaperSlider(parent, name, min, max, get() * 100, 1, "%", value =>
            {
                if (setting) return;
                update(delegate { set(value / 100); });
                setting = true;
                for (int i = 0; i < controls.Count; i++) controls[i].Value = values[i]() * 100;
                setting = false;
            }));
            values.Add(get);
        };
        Field(parent, "Pressure calibration");
        add("Light-contact threshold", 0, 85, () => settings.InputMinimum, value => settings.InputMinimum = Math.Min(value, settings.InputMaximum - .08));
        add("Firm-pressure threshold", 8, 100, () => settings.InputMaximum, value => settings.InputMaximum = Math.Max(value, settings.InputMinimum + .08));
        add("Minimum output pressure", 0, 85, () => settings.OutputMinimum, value => settings.OutputMinimum = Math.Min(value, settings.OutputMaximum - .08));
        add("Maximum output pressure", 8, 100, () => settings.OutputMaximum, value => settings.OutputMaximum = Math.Max(value, settings.OutputMinimum + .08));
    }
}
