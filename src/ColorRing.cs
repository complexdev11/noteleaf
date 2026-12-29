using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NoteleafMotion;
using System.Windows.Threading;

// What the pen's side button does on the page. The names are saved, so add new ones at the end and never rename them.
public enum PenButtonAction { Ring, Eraser, Undo, Select, Nothing }

// The pen's side button and the color ring. Everything here starts from a button press. Nothing listens to pen movement
// while writing, and a press during a stroke is ignored.
internal sealed partial class Noteleaf
{
    private static readonly string[] PenButtonNames = { "Color ring", "Eraser", "Undo", "Select", "Nothing" };
    private const int RingColors = 6, RingPens = 6;

    private sealed class RingChoice
    {
        // How far it has grown under the pointer, as in Swell
        internal Smooth Grown;
        internal double Goal;
        internal double Size { get { return Grown.Value; } }
        internal string Name;
        internal bool Selected;
        internal double Angle;
        internal PenPreset Pen;
        internal string Color;
        // Set for the eraser and Select, with the icon to draw.
        internal string Tool, Icon;
    }

    // Pens lie across the top, colors across the bottom, the eraser at the left and Select at the right.
    // Places stay put, so a direction can be learned.
    private sealed class ColorRing : FrameworkElement
    {
        internal const double Size = 246, Orbit = 90, DeadZone = 26, Step = 30;
        internal List<RingChoice> Choices = new List<RingChoice>();
        internal RingChoice Hovered;
        private double scale = 1;

        internal double Scale { get { return scale; } set { scale = value; Width = Height = Size * value; } }
        internal double Radius { get { return Size * scale / 2; } }

        internal ColorRing()
        {
            Width = Height = Size;
            IsHitTestVisible = false;
            RenderTransformOrigin = new Point(.5, .5);
            Effect = Elevation(2);
        }

        internal RingChoice Find(Vector from)
        {
            if (from.Length < DeadZone * scale) return null;
            double angle = Math.Atan2(from.Y, from.X) * 180 / Math.PI;
            var nearest = Choices.OrderBy(choice => Apart(choice.Angle, angle)).FirstOrDefault();
            return nearest != null && Apart(nearest.Angle, angle) <= Step * .75 ? nearest : null;
        }

        internal void Point(RingChoice pointed)
        {
            Hovered = pointed;
            foreach (var choice in Choices)
            {
                double near = pointed == null ? 0 : Math.Max(0, 1 - Apart(choice.Angle, pointed.Angle) / (Step * 1.4));
                choice.Goal = Math.Max(choice.Selected ? .3 : 0, choice == pointed ? 1 : MotionEnabled ? near : 0);
                if (!MotionEnabled) choice.Grown.Set(choice.Goal);
            }
            if (MotionEnabled) Frames.Run(grow ?? (grow = Grow));
            InvalidateVisual();
        }

        private Func<double, bool> grow;

        private bool Grow(double seconds)
        {
            bool moving = false;
            foreach (var choice in Choices)
            {
                choice.Grown.Step(choice.Goal, 24, seconds);
                if (choice.Grown.Rests(choice.Goal)) choice.Grown.Set(choice.Goal); else moving = true;
            }
            InvalidateVisual();
            return moving && IsVisible;
        }

        private static double Apart(double first, double second)
        {
            double turn = Math.Abs(first - second) % 360;
            return Math.Min(turn, 360 - turn);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            drawing.PushTransform(new ScaleTransform(scale, scale));
            Paint(drawing);
            drawing.Pop();
        }

        private void Paint(DrawingContext drawing)
        {
            var center = new Point(Size / 2, Size / 2);
            drawing.DrawEllipse(White, new Pen(Line, 1), center, Size / 2 - .5, Size / 2 - .5);
            foreach (var choice in Choices)
            {
                double turn = choice.Angle * Math.PI / 180;
                var at = center + new Vector(Math.Cos(turn), Math.Sin(turn)) * Orbit;
                bool hovered = choice == Hovered;
                double size = choice.Size;
                if (choice.Color == null)
                {
                    if (hovered || choice.Selected)
                        drawing.DrawEllipse(hovered ? PressFill : AccentLight, choice.Selected ? new Pen(AccentBorder, 1.5) : null, at, 20 + 2 * size, 20 + 2 * size);
                    if (choice.Tool != null)
                    {
                        double zoom = .85 * (1 + .2 * size);
                        drawing.PushTransform(new MatrixTransform(zoom, 0, 0, zoom, at.X - 12 * zoom, at.Y - 12 * zoom));
                        drawing.DrawGeometry(null, new Pen(hovered || choice.Selected ? AccentText : Muted, 1.7)
                            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Geometry.Parse(choice.Icon));
                        drawing.Pop();
                        continue;
                    }
                    drawing.DrawImage(DrawPenNib(choice.Pen, 22, 32).Source, new Rect(at.X - 11 * (1 + .2 * size), at.Y - 16 * (1 + .2 * size), 22 * (1 + .2 * size), 32 * (1 + .2 * size)));
                    continue;
                }
                var ink = (Color)ColorConverter.ConvertFromString(choice.Color);
                if (choice.Selected) drawing.DrawEllipse(null, new Pen(AccentBorder, 2), at, 17 + 4 * size, 17 + 4 * size);
                double radius = 13 + 4 * size;
                drawing.DrawEllipse(new SolidColorBrush(ink), new Pen(ScrollThumb, .75), at, radius, radius);
            }
            var shown = Hovered ?? Choices.FirstOrDefault(choice => choice.Color == null && choice.Selected);
            if (shown == null) return;
            var text = new FormattedText(shown.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface((FontFamily)GetValue(System.Windows.Documents.TextElement.FontFamilyProperty), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                Ui.Small, Hovered == null ? Muted : Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip)
                { MaxTextWidth = 84, MaxLineCount = 2, TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis };
            drawing.DrawText(text, new Point(center.X - 42, center.Y - text.Height / 2));
        }
    }

    private Canvas ringLayer;
    private ColorRing ring;
    private Point ringCenter, ringPress;
    // Set once the pointer has left the press point. Until then letting go keeps the ring open for a tap.
    private bool ringMoved, ringHeld;

    private bool RingOpen { get { return ringLayer != null && ringLayer.Visibility == Visibility.Visible; } }

    private static string InkName(string color)
    {
        int index = Array.IndexOf(InkShades, color);
        return index < 0 ? color : InkShadeNames[index];
    }

    private static string InkHex(string color) { return AppearanceMath.Hex((Color)ColorConverter.ConvertFromString(color)); }

    private List<string> RecentInk
    {
        get
        {
            var colors = (book.Tools.RecentColors ?? new List<string>()).Take(RingColors).ToList();
            if (book.Tools.RingKeepsColors && colors.Count > 0) return colors;
            colors.AddRange(InkShades.Where(shade => !colors.Contains(shade)).Take(RingColors - colors.Count));
            return colors;
        }
    }

    // A new color takes one place and the others stay where they are.
    private void RememberInk(string color)
    {
        if (book.Tools.RingKeepsColors) return;
        color = InkHex(color);
        var colors = RecentInk;
        if (colors.Contains(color)) return;
        int place = Math.Max(0, Math.Min(book.Tools.RecentPlace, RingColors - 1));
        colors[RingColors - 1 - place] = color;
        book.Tools.RecentPlace = (place + 1) % RingColors;
        book.Tools.RecentColors = colors;
    }

    private List<RingChoice> RingChoices()
    {
        var choices = new List<RingChoice>();
        var pens = PensOnRing();
        // Six pens or colors move a little closer together, so they stay clear of the tools at the sides.
        Func<int, double> step = count => Math.Min(ColorRing.Step, 180.0 / (count + 1));
        bool usesTool = !imageMoveMode && (tool == "Eraser" || tool == "Lasso");
        if (!book.Tools.RingHidesEraser)
            choices.Add(new RingChoice { Tool = "Eraser", Icon = EraserIcon, Name = "Eraser", Selected = usesTool && tool == "Eraser", Angle = -180 });
        for (int i = 0; i < pens.Count; i++)
            choices.Add(new RingChoice { Pen = pens[i], Name = pens[i].Name, Selected = pens[i] == ActivePreset && !usesTool, Angle = -90 + (i - (pens.Count - 1) / 2.0) * step(pens.Count) });
        if (!book.Tools.RingHidesSelect)
            choices.Add(new RingChoice { Tool = "Lasso", Icon = LassoIcon, Name = "Select", Selected = usesTool && tool == "Lasso", Angle = 0 });
        var colors = RecentInk;
        string active = InkHex(ActivePreset.Color);
        // Clockwise order runs right to left along the bottom, so the first color is at the left.
        for (int i = colors.Count - 1; i >= 0; i--)
            choices.Add(new RingChoice { Color = colors[i], Name = InkName(colors[i]), Selected = colors[i] == active, Angle = 90 - (i - (colors.Count - 1) / 2.0) * step(colors.Count) });
        return choices;
    }

    private void SetupPenButton()
    {
        scroller.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            // Pens and touch report their own button. This is the mouse, or a tablet driver that acts as one.
            if (e.StylusDevice != null || !canvas.IsMouseOver || e.LeftButton == MouseButtonState.Pressed) return;
            if (!PressPenButton(e.GetPosition(scroller))) return;
            e.Handled = true;
            if (RingOpen) ringLayer.CaptureMouse();
        };
        PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.StylusDevice == null) ReleasePenButton(e.GetPosition(scroller));
        };
        scroller.PreviewStylusButtonDown += delegate(object sender, StylusButtonEventArgs e)
        {
            if (!IsBarrel(e.StylusButton) || !e.StylusDevice.InAir || !canvas.IsStylusOver) return;
            if (PressPenButton(e.GetPosition(scroller))) e.Handled = true;
        };
        PreviewStylusButtonUp += delegate(object sender, StylusButtonEventArgs e)
        {
            if (IsBarrel(e.StylusButton)) ReleasePenButton(e.GetPosition(scroller));
        };
        // Some tablets only report the button once the pen touches. That touch opens the ring instead of leaving a dot.
        scroller.PreviewStylusDown += delegate(object sender, StylusDownEventArgs e)
        {
            if (e.Inverted || RingOpen || penButtonDown || !canvas.IsStylusOver || e.StylusDevice.TabletDevice.Type != TabletDeviceType.Stylus) return;
            var barrel = e.StylusDevice.StylusButtons.GetStylusButtonByGuid(StylusPointProperties.BarrelButton.Id);
            if (barrel == null || barrel.StylusButtonState != StylusButtonState.Down) return;
            if (!PressPenButton(e.GetPosition(scroller)) || !RingOpen) return;
            e.StylusDevice.Capture(ringLayer);
            e.Handled = true;
        };
        // A pen that leaves the tablet never reports letting go of its button.
        PreviewStylusOutOfRange += delegate
        {
            if (!penButtonDown) return;
            penButtonDown = false;
            if (ringHeld) CloseColorRing();
            ReturnFromPenButton();
        };
        // A temporary tool goes back once the stroke that uses it has ended.
        canvas.LostStylusCapture += delegate { ReturnFromPenButton(); };
        canvas.LostMouseCapture += delegate { ReturnFromPenButton(); };
        PreviewMouseDown += delegate { if (RingOpen && !ringLayer.IsMouseOver) CloseColorRing(); };
        Deactivated += delegate { penButtonDown = false; CloseColorRing(); ReturnFromPenButton(); };
    }

    private static bool IsBarrel(StylusButton button) { return button.Guid == StylusPointProperties.BarrelButton.Id; }

    private bool penButtonDown, penButtonReturns;
    private int penButtonTime;
    private string toolBeforeButton;

    // Returns whether the press was used.
    private bool PressPenButton(Point at)
    {
        var action = book.Tools.PenButton;
        if (action == PenButtonAction.Nothing || current == null || LibraryOpen || JumpOpen || IsPanning || inkStart.HasValue || NavigationBlocked) return false;
        ClosePopover();
        CloseColorRing();
        penButtonDown = true;
        penButtonTime = Environment.TickCount;
        if (action == PenButtonAction.Ring) OpenColorRing(at, true);
        else if (action == PenButtonAction.Undo) Travel(undo, redo);
        else
        {
            string wanted = action == PenButtonAction.Eraser ? "Eraser" : "Lasso";
            bool back = tool == wanted && !imageMoveMode;
            if (!back) toolBeforeButton = tool;
            SetTool(back ? toolBeforeButton ?? "Pen" : wanted);
            // Only the eraser is worth holding. Letting go of Select would drop what was just selected.
            penButtonReturns = !back && wanted == "Eraser";
        }
        return true;
    }

    private void ReleasePenButton(Point at)
    {
        if (!penButtonDown) return;
        penButtonDown = false;
        if (RingOpen && ringHeld)
        {
            MoveOnRing(at);
            ringHeld = false;
            if (ringMoved) ChooseOnRing();
            else if (ringLayer.IsMouseCaptured) ringLayer.ReleaseMouseCapture();
        }
        // A short click switches the tool. Holding the button only borrows it.
        if (penButtonReturns && unchecked(Environment.TickCount - penButtonTime) < 280) penButtonReturns = false;
        ReturnFromPenButton();
    }

    private void ReturnFromPenButton()
    {
        if (!penButtonReturns || penButtonDown || canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin) return;
        penButtonReturns = false;
        string back = toolBeforeButton ?? "Pen";
        // The stroke finishes erasing first.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { if (tool == "Eraser") SetTool(back); }));
    }

    private void BuildColorRing()
    {
        ring = new ColorRing();
        // The layer covers the page while the ring is open, so nothing can be written under it.
        ringLayer = new Canvas { Background = Brushes.Transparent, Visibility = Visibility.Collapsed, ClipToBounds = true, Cursor = Cursors.Arrow };
        ringLayer.Children.Add(ring);
        System.Windows.Automation.AutomationProperties.SetName(ringLayer, "Color ring");
        ringLayer.MouseMove += delegate(object sender, MouseEventArgs e) { MoveOnRing(e.GetPosition(scroller)); };
        ringLayer.StylusInAirMove += delegate(object sender, StylusEventArgs e) { MoveOnRing(e.GetPosition(scroller)); };
        ringLayer.StylusMove += delegate(object sender, StylusEventArgs e) { MoveOnRing(e.GetPosition(scroller)); };
        // The pen can be lifted while the button is still down, or the other way round. Either ends the choice.
        ringLayer.StylusUp += delegate(object sender, StylusEventArgs e)
        {
            if (ringHeld) ReleasePenButton(e.GetPosition(scroller));
        };
        ringLayer.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (ringHeld) return;
            ringLayer.CaptureMouse();
            ringMoved = true;
            MoveOnRing(e.GetPosition(scroller));
        };
        ringLayer.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (!ringLayer.IsMouseCaptured || ringHeld) return;
            e.Handled = true;
            MoveOnRing(e.GetPosition(scroller));
            ChooseOnRing();
        };
        Panel.SetZIndex(ringLayer, 6);
        Place(workspace, ringLayer, 2);
    }

    private void OpenColorRing(Point at, bool held)
    {
        if (ring == null) BuildColorRing();
        ResetHold();
        ClearEraserPointer();
        ringPress = at;
        ringMoved = false;
        ringHeld = held;
        ring.Choices = RingChoices();
        ring.Point(null);
        ring.Scale = RingScale;
        double half = ring.Radius, room = 8;
        ringCenter = new Point(Math.Max(half + room, Math.Min(scroller.ActualWidth - half - room, at.X)), Math.Max(half + room, Math.Min(scroller.ActualHeight - half - room, at.Y)));
        Canvas.SetLeft(ring, ringCenter.X - half);
        Canvas.SetTop(ring, ringCenter.Y - half);
        canvas.HideWetInk(true);
        ringLayer.Visibility = Visibility.Visible;
        ring.InvalidateVisual();
        // The choice depends on the pointer and the center only, so it works before the ring has finished appearing.
        Animate(ring, UIElement.OpacityProperty, 0, 1, 70);
        ScaleIn(ring, .86, Ui.Micro);
    }

    private void ShowColorRingFromKeys()
    {
        if (current == null || NavigationBlocked) return;
        if (RingOpen) { CloseColorRing(); return; }
        ClosePopover();
        var at = Mouse.GetPosition(scroller);
        if (!new Rect(scroller.RenderSize).Contains(at)) at = new Point(scroller.ActualWidth / 2, scroller.ActualHeight / 2);
        OpenColorRing(at, false);
    }

    private void MoveOnRing(Point at)
    {
        if (!RingOpen) return;
        if (!ringMoved && (at - ringPress).Length < 8) return;
        ringMoved = true;
        // While the button is held only the direction counts. Afterwards the ring is an ordinary target.
        var from = at - ringCenter;
        HoverOnRing(ringHeld || from.Length < ring.Radius + 10 ? ring.Find(from) : null);
    }

    private void HoverOnRing(RingChoice choice)
    {
        if (ring.Hovered == choice) return;
        ring.Point(choice);
    }

    private void ChooseOnRing()
    {
        var choice = ring.Hovered;
        CloseColorRing();
        if (choice == null) return;
        if (choice.Tool != null) { SetTool(choice.Tool); return; }
        if (choice.Pen != null)
        {
            int index = book.Tools.Pens.IndexOf(choice.Pen);
            if (index >= 0) ChangePen(index);
            return;
        }
        var pen = ActivePreset;
        ChangeInk(delegate { pen.Color = choice.Color; });
        UpdatePenButton(pen);
        if (imageMoveMode || tool != "Pen" && tool != "Ruler" && tool != "Shape") SetTool("Pen");
    }

    private void CloseColorRing()
    {
        if (!RingOpen) return;
        ringHeld = false;
        ringLayer.Visibility = Visibility.Collapsed;
        if (ringLayer.IsMouseCaptured) ringLayer.ReleaseMouseCapture();
        if (ringLayer.IsStylusCaptured) ringLayer.ReleaseStylusCapture();
        canvas.HideWetInk(false);
    }

    // Arrow keys walk around the ring, Enter chooses. Any other key closes it and then does its usual job.
    private bool HandleRingKey(Key key)
    {
        bool forward = key == Key.Right || key == Key.Down;
        if (forward || key == Key.Left || key == Key.Up)
        {
            int count = ring.Choices.Count, at = ring.Choices.IndexOf(ring.Hovered ?? ring.Choices.FirstOrDefault(choice => choice.Selected));
            HoverOnRing(ring.Choices[at < 0 ? 0 : (at + (forward ? 1 : count - 1)) % count]);
            return true;
        }
        if (key == Key.Enter) { ChooseOnRing(); return true; }
        if (key == Key.LeftShift || key == Key.RightShift || key == Key.LeftCtrl || key == Key.RightCtrl) return false;
        CloseColorRing();
        return key == Key.Escape || key == Key.C;
    }
}
