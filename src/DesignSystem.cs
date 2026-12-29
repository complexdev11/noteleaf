using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

// Shared measurements. DESIGN_SYSTEM.md explains when to use each one.
internal static class Ui
{
    internal const double Caption = 11, Small = 12, Body = 13, Title = 15, Heading = 20;
    internal const double RadiusSmall = 6, RadiusControl = 8, RadiusCard = 10, RadiusPanel = 14;
    internal const double ControlCompact = 26, ControlHeight = 30, ControlLarge = 34;
    internal const double TitleRow = 44, ToolbarRow = 62, FooterRow = 30, Sidebar = 232;
    internal const int Micro = 110, Quick = 160, Popover = 190, Page = 220, Layout = 240, Glide = 320, Snap = 360, Flight = 360;
}

internal sealed partial class Noteleaf
{
    private static readonly SolidColorBrush Well = Token("#E8EAED");
    private static readonly SolidColorBrush ButtonFill = Token("#E2E5E9");
    private static readonly SolidColorBrush Raised = Token("#FFFFFF");
    private static readonly SolidColorBrush Knob = Token("#FFFFFF");
    private static readonly SolidColorBrush Hairline = Token("#26000000");

    private const string PencilIcon = "M4,20 L5,15 L16,4 L20,8 L9,19 Z M13.5,6.5 L17.5,10.5";
    private const string GearIcon = "M10.1,5.2 L10.4,2.5 L13.6,2.5 L13.9,5.2 L15.5,5.8 L17.5,4.2 L19.8,6.5 L18.2,8.5 L18.8,10.1 L21.5,10.4 L21.5,13.6 L18.8,13.9 L18.2,15.5 L19.8,17.5 L17.5,19.8 L15.5,18.2 L13.9,18.8 L13.6,21.5 L10.4,21.5 L10.1,18.8 L8.5,18.2 L6.5,19.8 L4.2,17.5 L5.8,15.5 L5.2,13.9 L2.5,13.6 L2.5,10.4 L5.2,10.1 L5.8,8.5 L4.2,6.5 L6.5,4.2 L8.5,5.8 Z M12,9 A3,3 0 1 0 12,15 A3,3 0 1 0 12,9";
    private const string SidebarIcon = "M3,5 L21,5 L21,19 L3,19 Z M9,5 L9,19 M5.5,8.5 L6.5,8.5 M5.5,11.5 L6.5,11.5";
    private const string LibraryIcon = "M4,4 L8,4 L8,20 L4,20 Z M8,4 L12,4 L12,20 L8,20 Z M13.5,5 L17,4 L21,19 L17.4,20 Z";
    private const string StarIcon = "M12,3.5 L14.6,9 L20.5,9.7 L16.1,13.7 L17.3,19.6 L12,16.7 L6.7,19.6 L7.9,13.7 L3.5,9.7 L9.4,9 Z";
    private const string UpIcon = "M12,19 L12,5 M6,11 L12,5 L18,11";
    private const string DownIcon = "M12,5 L12,19 M6,13 L12,19 L18,13";
    private const string GridIcon = "M4,4 L10,4 L10,10 L4,10 Z M14,4 L20,4 L20,10 L14,10 Z M4,14 L10,14 L10,20 L4,20 Z M14,14 L20,14 L20,20 L14,20 Z";
    private const string ListIcon = "M4,6 L5,6 M9,6 L20,6 M4,12 L5,12 M9,12 L20,12 M4,18 L5,18 M9,18 L20,18";
    private const string ClockIcon = "M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 M12,7 L12,12 L15.5,14";
    private const string LockIcon = "M6,11 L18,11 L18,20 L6,20 Z M8.5,11 L8.5,8 A3.5,3.5 0 0 1 15.5,8 L15.5,11";
    private const string GroupIcon = "M4,4 L13,4 L13,13 L4,13 Z M10,10 L20,10 L20,20 L10,20 Z";
    private const string RotateLeftIcon = "M5,4 L5,9 L10,9 M5.4,9 A8,8 0 1 1 4,13.5";
    private const string RotateRightIcon = "M19,4 L19,9 L14,9 M18.6,9 A8,8 0 1 0 20,13.5";
    private const string TextIcon = "M5,7 L5,4 L19,4 L19,7 M12,4 L12,20 M9,20 L15,20";
    private const string RestoreIcon = "M4,5 L4,10 L9,10 M4.6,10 A8,8 0 1 1 5,16";
    private const string DropIcon = "M12,3 L12,14 M7.5,9.5 L12,14 L16.5,9.5 M4,16 L4,20 L20,20 L20,16";
    private const string PenIcon = "M12,3 L15.5,10 L13.5,16 L10.5,16 L8.5,10 Z M12,10 L12,16 M8,20 L16,20";
    private const string TabletIcon = "M3,5 L21,5 L21,19 L3,19 Z M7,15 C9,9 11,9 12,12 C13,15 15,14 17,9";
    private const string GestureIcon = "M4,15 C6,5 9,5 9,11 C9,17 12,17 13,11 C14,6 17,6 20,10 M17,10.5 L20,10 L20,7";
    private const string DiskIcon = "M4,13 L6,5 L18,5 L20,13 L20,19 L4,19 Z M4,13 L20,13 M16,16 L17,16";
    private const string PersonIcon = "M12,3.5 A2,2 0 1 0 12,7.5 A2,2 0 1 0 12,3.5 M4.5,9.5 L12,10.5 L19.5,9.5 M12,10.5 L12,15 M12,15 L8.5,21 M12,15 L15.5,21";
    private const string InfoIcon = "M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 M12,11 L12,16.5 M12,7.6 L12.1,7.6";

    private static readonly string[] InkShades = { "#27253C", "#1677CC", "#177F72", "#D04461", "#7656C5", "#E9BB43", "#F38B45", "#F4F4F6" };
    private static readonly string[] InkShadeNames = { "Graphite", "Blue", "Teal", "Coral", "Violet", "Gold", "Orange", "White" };

    // One shadow for things resting on the desk, one for things floating above it.
    private static Effect Elevation(int level)
    {
        var shadow = new DropShadowEffect { Color = Colors.Black, Direction = 270, BlurRadius = level == 1 ? 14 : 28,
            ShadowDepth = level == 1 ? 2 : 7, Opacity = level == 1 ? .14 : .22 };
        shadow.Freeze();
        return shadow;
    }

    // A row of choices with one raised indicator that slides to the selection.
    private sealed class Segmented : Border
    {
        private readonly Grid lane = new Grid();
        private readonly Border indicator;
        private readonly TranslateTransform slide = new TranslateTransform();
        private readonly List<Button> items = new List<Button>();
        private readonly Action<int> changed;
        internal int Index { get; private set; }

        internal Segmented(string name, string[] options, int index, Action<int> changed)
        {
            this.changed = changed;
            Index = Math.Max(0, Math.Min(options.Length - 1, index));
            Background = Well;
            CornerRadius = new CornerRadius(Ui.RadiusControl);
            Padding = new Thickness(2);
            Height = Ui.ControlHeight;
            System.Windows.Automation.AutomationProperties.SetName(this, name);
            indicator = new Border { Background = Raised, CornerRadius = new CornerRadius(Ui.RadiusSmall), BorderBrush = Hairline,
                BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = slide };
            lane.Children.Add(indicator);
            var row = new UniformGrid { Rows = 1, Columns = options.Length };
            lane.Children.Add(row);
            Child = lane;
            for (int i = 0; i < options.Length; i++)
            {
                int choice = i;
                var button = MakeButton(options[i], null, options[i], delegate { Select(choice, true); });
                button.ToolTip = null;
                button.Height = double.NaN;
                button.FontSize = Ui.Small;
                button.Padding = new Thickness(4, 0, 4, 0);
                button.Template = ButtonTemplate(radius: Ui.RadiusSmall);
                Swell.Content(button, .07);
                items.Add(button);
                row.Children.Add(button);
            }
            lane.SizeChanged += delegate
            {
                indicator.Width = lane.ActualWidth / items.Count;
                NoteleafMotion.Mover.Stop(slide, TranslateTransform.XProperty);
                slide.X = Index * indicator.Width;
            };
            Mark();
        }

        internal void Select(int index, bool notify)
        {
            if (index < 0 || index >= items.Count) return;
            bool moved = index != Index;
            Index = index;
            Mark();
            if (moved && indicator.ActualWidth > 0) Animate(slide, TranslateTransform.XProperty, slide.X, index * indicator.Width, Ui.Glide, Glide);
            if (notify && changed != null) changed(index);
        }

        private void Mark()
        {
            for (int i = 0; i < items.Count; i++)
            {
                items[i].Foreground = i == Index ? Ink : Muted;
                Swell.Choose(items[i], i == Index);
                System.Windows.Automation.AutomationProperties.SetItemStatus(items[i], i == Index ? "Selected" : "");
            }
        }
    }

    private static Button Swatch(string name, Color color, bool selected, Action action)
    {
        var button = DockButton(null, name, action);
        button.Width = button.Height = Ui.ControlHeight;
        button.Template = ButtonTemplate(radius: Ui.ControlHeight / 2);
        var face = new Grid { Width = 26, Height = 26 };
        face.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = AccentBorder, StrokeThickness = 2 });
        face.Children.Add(new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(color), Stroke = ScrollThumb, StrokeThickness = .75 });
        button.Content = face;
        Swell.Content(button, .2);
        MarkSwatch(button, selected);
        return button;
    }

    private static void MarkSwatch(Button button, bool selected)
    {
        var ring = ((Grid)button.Content).Children[0];
        double target = selected ? 1 : 0;
        if ((double)ring.GetAnimationBaseValue(OpacityProperty) != target)
        {
            NoteleafMotion.Feel.SetShown(ring, target);
            // The ring closes around the color when it is chosen and lets go of it again.
            NoteleafMotion.Feel.SetZoom(ring, selected ? 1 : 1.22);
        }
        Swell.Choose(button, selected);
        System.Windows.Automation.AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
    }

    // Square drawing surfaces need a clip; a parent's corner radius does not cut its children.
    private static void RoundCorners(FrameworkElement element, double radius)
    {
        element.SizeChanged += delegate { element.Clip = new RectangleGeometry(new Rect(element.RenderSize), radius, radius); };
    }

    // Saturation across, brightness down, and a hue strip underneath.
    private sealed class ColorField : FrameworkElement
    {
        private const double Strip = 14, Gap = 10;
        private double hue, saturation, brightness;
        private bool onStrip;
        internal Action<Color> Picked;
        private double FieldHeight { get { return ActualHeight - Strip - Gap; } }

        internal ColorField() { Focusable = true; Cursor = Cursors.Cross; }

        internal void Show(Color color)
        {
            if (FromHsv(hue, saturation, brightness) == color) return;
            double r = color.R / 255d, g = color.G / 255d, b = color.B / 255d;
            double high = Math.Max(r, Math.Max(g, b)), span = high - Math.Min(r, Math.Min(g, b));
            // Greys have no hue; keep the last one so the field does not jump to red.
            if (span > 0) hue = 60 * (high == r ? ((g - b) / span + 6) % 6 : high == g ? (b - r) / span + 2 : (r - g) / span + 4);
            saturation = high == 0 ? 0 : span / high;
            brightness = high;
            InvalidateVisual();
        }

        internal static Color FromHsv(double h, double s, double v)
        {
            Func<double, byte> part = n =>
            {
                double k = (n + h / 60) % 6;
                return (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1))));
            };
            return Color.FromRgb(part(5), part(3), part(1));
        }

        private void Pick(Point at)
        {
            double x = Math.Max(0, Math.Min(1, at.X / Math.Max(1, ActualWidth)));
            if (onStrip) hue = Math.Min(359.9, x * 360);
            else
            {
                saturation = x;
                brightness = 1 - Math.Max(0, Math.Min(1, at.Y / Math.Max(1, FieldHeight)));
            }
            Changed();
        }

        internal void Reemit() { Changed(); }

        private void Changed()
        {
            InvalidateVisual();
            if (Picked != null) Picked(FromHsv(hue, saturation, brightness));
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            var at = e.GetPosition(this);
            onStrip = at.Y > FieldHeight + Gap / 2;
            CaptureMouse();
            Pick(at);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Pick(e.GetPosition(this)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Left) saturation = Math.Max(0, saturation - .02);
            else if (e.Key == Key.Right) saturation = Math.Min(1, saturation + .02);
            else if (e.Key == Key.Down) brightness = Math.Max(0, brightness - .02);
            else if (e.Key == Key.Up) brightness = Math.Min(1, brightness + .02);
            else if (e.Key == Key.PageUp) hue = (hue + 5) % 360;
            else if (e.Key == Key.PageDown) hue = (hue + 355) % 360;
            else return;
            e.Handled = true;
            Changed();
        }

        protected override void OnRender(DrawingContext context)
        {
            if (FieldHeight < 1) return;
            var area = new Rect(0, 0, ActualWidth, FieldHeight);
            var strip = new Rect(0, area.Bottom + Gap, ActualWidth, Strip);
            context.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, FromHsv(hue, 1, 1), 0), null, area, Ui.RadiusControl, Ui.RadiusControl);
            context.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, area, Ui.RadiusControl, Ui.RadiusControl);
            var rainbow = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(FromHsv(i * 60 % 360, 1, 1), i / 6d));
            context.DrawRoundedRectangle(rainbow, null, strip, Strip / 2, Strip / 2);
            if (IsKeyboardFocused) context.DrawRoundedRectangle(null, new Pen(AccentBorder, 2), area, Ui.RadiusControl, Ui.RadiusControl);
            Knob(context, new Point(saturation * area.Width, (1 - brightness) * area.Height), 7, FromHsv(hue, saturation, brightness), area);
            Knob(context, new Point(hue / 360 * area.Width, strip.Top + Strip / 2), 7, FromHsv(hue, 1, 1), strip);
        }

        private static void Knob(DrawingContext context, Point at, double radius, Color color, Rect area)
        {
            at.X = Math.Max(area.Left + radius, Math.Min(area.Right - radius, at.X));
            at.Y = Math.Max(area.Top + radius, Math.Min(area.Bottom - radius, at.Y));
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), 1), at, radius + 1.5, radius + 1.5);
            context.DrawEllipse(new SolidColorBrush(color), new Pen(Brushes.White, 2), at, radius, radius);
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
    }

    private static StackPanel SettingGroup(Panel page, string title)
    {
        if (title != null) page.Children.Add(Label(title, Ui.Small, Muted, FontWeights.SemiBold, new Thickness(3, page.Children.Count < 2 ? 2 : 18, 0, 6)));
        var rows = new StackPanel();
        page.Children.Add(new Border { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Ui.RadiusCard), Padding = new Thickness(14, 3, 14, 3), Child = rows });
        return rows;
    }

    private static void SettingRow(Panel group, string title, string detail, FrameworkElement control)
    {
        if (group.Children.Count > 0) group.Children.Add(new Border { Height = 1, Background = Line });
        var row = new DockPanel { MinHeight = 40, Margin = new Thickness(0, 4, 0, 4) };
        if (control != null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(18, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
        }
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(Label(title, Ui.Body, Ink));
        if (detail != null)
        {
            var help = Label(detail, Ui.Small, Muted, FontWeights.Normal, new Thickness(0, 2, 0, 0));
            help.TextWrapping = TextWrapping.Wrap;
            words.Children.Add(help);
        }
        row.Children.Add(words);
        group.Children.Add(row);
    }

    private static CheckBox SettingSwitch(Panel group, string title, string detail, bool value, Action<bool> change)
    {
        var toggle = new CheckBox { IsChecked = value };
        System.Windows.Automation.AutomationProperties.SetName(toggle, title);
        toggle.Click += delegate { change(toggle.IsChecked == true); };
        SettingRow(group, title, detail, toggle);
        return toggle;
    }

    private static Button SettingButton(Panel group, string title, string detail, string label, Action action)
    {
        var button = QuietButton(label, null, action);
        SettingRow(group, title, detail, button);
        return button;
    }

    // The standard secondary button. Primary actions use Accent through ReviewAction.
    private static Button QuietButton(string label, string icon, Action action)
    {
        var button = MakeButton(label, icon, label, action);
        button.ToolTip = null;
        button.Height = Ui.ControlHeight;
        button.Background = ButtonFill;
        button.Foreground = Ink;
        button.Template = ButtonTemplate(tactile: true);
        button.Padding = new Thickness(12, 0, 12, 0);
        return button;
    }

    // Records where children are, applies a change, then lets each one travel from its old place.
    private static void SlideChildren(Panel panel, Action change)
    {
        if (!MotionEnabled || !panel.IsVisible) { change(); return; }
        var before = new Dictionary<object, Point>();
        foreach (FrameworkElement child in panel.Children) before[child.Tag ?? child] = child.TranslatePoint(new Point(), panel);
        change();
        foreach (FrameworkElement child in panel.Children) RestTransform(child);
        panel.UpdateLayout();
        foreach (FrameworkElement child in panel.Children)
        {
            Point old;
            if (!before.TryGetValue(child.Tag ?? child, out old)) { Animate(child, OpacityProperty, 0, 1, Ui.Quick); continue; }
            Travel(child, old - child.TranslatePoint(new Point(), panel), Ui.Quick);
        }
    }

    private static void RestTransform(FrameworkElement element)
    {
        var shift = element.RenderTransform as TranslateTransform;
        if (shift == null || shift.IsFrozen) return;
        NoteleafMotion.Mover.Stop(shift, TranslateTransform.XProperty);
        NoteleafMotion.Mover.Stop(shift, TranslateTransform.YProperty);
        shift.X = shift.Y = 0;
    }

    private static void Travel(FrameworkElement element, Vector from, int milliseconds, Action completed = null)
    {
        if (from.Length < .5) { if (completed != null) completed(); return; }
        var shift = MotionTransform<TranslateTransform>(element);
        Animate(shift, TranslateTransform.XProperty, from.X, 0, milliseconds, null, completed);
        Animate(shift, TranslateTransform.YProperty, from.Y, 0, milliseconds);
    }

    // Drag a child to a new place. The others make room while it moves, and Escape puts everything back.
    private sealed class ReorderDrag
    {
        private readonly Panel list;
        private readonly bool horizontal;
        private readonly Action<int, int> move;
        private FrameworkElement[] items;
        private double[] shifts;
        private double[] centers;
        private int from = -1, target;
        private Point start;
        private bool dragging;
        internal GliderHost Glider;
        internal Func<bool> Enabled = () => true;
        // Set when the list can be wider than its window, so holding an item at the edge scrolls it.
        internal ScrollViewer Scroller;
        private System.Windows.Threading.DispatcherTimer edge;
        // Returns true while the pointer is over somewhere else the item can be dropped.
        internal Func<object, Point, bool, bool> Elsewhere;

        internal ReorderDrag(Panel list, bool horizontal, Action<int, int> move)
        {
            this.list = list;
            this.horizontal = horizontal;
            this.move = move;
            list.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(Press), true);
            list.AddHandler(UIElement.PreviewMouseMoveEvent, new MouseEventHandler(Drag), true);
            list.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(Release), true);
            list.LostMouseCapture += delegate { if (dragging && !list.IsMouseCaptured) Cancel(); };
            list.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (dragging && e.Key == Key.Escape) { e.Handled = true; Cancel(); } };
        }

        private double Along(Point point) { return horizontal ? point.X : point.Y; }

        private void Press(object sender, MouseButtonEventArgs e)
        {
            from = -1;
            if (!Enabled()) return;
            items = list.Children.OfType<FrameworkElement>().ToArray();
            start = e.GetPosition(list);
            from = Array.FindIndex(items, item => new Rect(item.RenderSize).Contains(e.GetPosition(item)));
        }

        private void Drag(object sender, MouseEventArgs e)
        {
            if (from < 0) return;
            if (e.LeftButton != MouseButtonState.Pressed) { if (dragging) Cancel(); from = -1; return; }
            var at = e.GetPosition(list);
            if (!dragging)
            {
                if (items.Length < 2 && Elsewhere == null || (at - start).Length < 7) return;
                if (items.Length != list.Children.Count || !list.CaptureMouse()) { from = -1; return; }
                dragging = true;
                if (Glider != null) Glider.Hold(true);
                target = from;
                shifts = new double[items.Length];
                centers = items.Select(item => Along(item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), list))).ToArray();
                Panel.SetZIndex(items[from], 5);
                items[from].Opacity = .88;
                if (Scroller != null) WatchEdges();
            }
            MoveTo(at);
            e.Handled = true;
        }

        private void WatchEdges()
        {
            if (edge == null)
            {
                edge = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
                edge.Tick += delegate
                {
                    if (!dragging || Scroller.ScrollableWidth <= 0) return;
                    double x = Mouse.GetPosition(Scroller).X;
                    if (x < 22) Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - 14);
                    else if (x > Scroller.ActualWidth - 22) Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + 14);
                    else return;
                    MoveTo(Mouse.GetPosition(list));
                };
            }
            edge.Start();
        }

        internal bool Begin(int index)
        {
            items = list.Children.OfType<FrameworkElement>().ToArray();
            if (index < 0 || index >= items.Length) return false;
            from = target = index;
            dragging = true;
            if (Glider != null) Glider.Hold(true);
            shifts = new double[items.Length];
            centers = items.Select(item => Along(item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), list))).ToArray();
            start = new Point();
            return true;
        }

        internal void MoveTo(Point at)
        {
            var travel = at - start;
            var carried = MotionTransform<TranslateTransform>(items[from]);
            NoteleafMotion.Mover.Stop(carried, TranslateTransform.XProperty);
            NoteleafMotion.Mover.Stop(carried, TranslateTransform.YProperty);
            bool away = Elsewhere != null && Elsewhere(items[from].Tag, at, false);
            carried.X = horizontal ? travel.X : away ? 8 : 0;
            carried.Y = horizontal ? 0 : travel.Y;
            double center = centers[from] + (horizontal ? travel.X : travel.Y);
            target = away ? from : Enumerable.Range(0, items.Length).Count(i => i != from && centers[i] < center);
            var margin = items[from].Margin;
            double room = horizontal ? items[from].ActualWidth + margin.Left + margin.Right : items[from].ActualHeight + margin.Top + margin.Bottom;
            for (int i = 0; i < items.Length; i++)
            {
                if (i == from) continue;
                double shift = i > from && i <= target ? -room : i < from && i >= target ? room : 0;
                if (shift == shifts[i]) continue;
                shifts[i] = shift;
                var transform = MotionTransform<TranslateTransform>(items[i]);
                var property = horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty;
                Animate(transform, property, horizontal ? transform.X : transform.Y, shift, Ui.Quick);
            }
        }

        private void Release(object sender, MouseButtonEventArgs e)
        {
            if (!dragging) { from = -1; return; }
            e.Handled = true;
            Drop(e.GetPosition(list));
        }

        internal void Drop(Point at)
        {
            int source = from, place = target;
            object carried = items[from].Tag;
            bool elsewhere = Elsewhere != null && Elsewhere(carried, at, true);
            if (elsewhere || source == place) { Finish(true); return; }
            SlideChildren(list, delegate { Finish(false); move(source, place); });
        }

        internal bool Active { get { return dragging; } }

        internal void Cancel()
        {
            if (Elsewhere != null) Elsewhere(null, new Point(-1, -1), false);
            Finish(true);
        }

        private void Finish(bool animate)
        {
            dragging = false;
            from = -1;
            if (Glider != null) Glider.Hold(false);
            if (edge != null) edge.Stop();
            if (list.IsMouseCaptured) list.ReleaseMouseCapture();
            foreach (var item in items)
            {
                item.Opacity = 1;
                Panel.SetZIndex(item, 0);
                var shift = item.RenderTransform as TranslateTransform;
                if (shift == null || shift.IsFrozen) continue;
                var offset = new Vector(shift.X, shift.Y);
                RestTransform(item);
                if (animate) Travel(item, offset, Ui.Quick);
            }
        }
    }
}
