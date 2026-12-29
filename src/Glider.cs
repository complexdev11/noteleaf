using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NoteleafMotion;

// Springs, and the one highlight that glides between choices. Nothing here runs on the live ink path.
internal sealed partial class Noteleaf
{
    // Snap passes its goal slightly and settles. Glide arrives with barely any overshoot. Carry never passes it, for large things.
    internal static readonly IEasingFunction Snap = MakeSpring(790, 41.7), Glide = MakeSpring(775, 46.9), Carry = MakeSpring(480, 43.8);

    private static IEasingFunction MakeSpring(double stiffness, double damping)
    {
        var spring = new Spring(stiffness, damping);
        spring.Freeze();
        return spring;
    }

    // Holds a list and draws one highlight behind the chosen item. The list keeps its own layout and buttons.
    private sealed class GliderHost : Grid
    {
        // How far the highlight still is from its item
        private Smooth x, y, wide, high;
        private readonly Func<double, bool> step;
        private static readonly DependencyProperty TintProperty = DependencyProperty.Register("Tint", typeof(Color), typeof(GliderHost),
            new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));
        private readonly double radius;
        private Control target;
        private object shownKey;
        private Rect shown = Rect.Empty, drawn;
        private bool held;

        private readonly bool card;

        // A card is raised like the open tab. Otherwise the highlight is a flat tint.
        internal GliderHost(UIElement list, double radius, bool card = false)
        {
            this.radius = radius;
            this.card = card;
            Children.Add(list);
            step = Step;
        }

        internal Control Target { get { return target; } }
        internal Rect Goal { get { return shown; } }
        internal Rect Now
        {
            get
            {
                if (shown.IsEmpty) return new Rect();
                var item = Live();
                return new Rect(item.X + x.Value, item.Y + y.Value, Math.Max(0, item.Width + wide.Value), Math.Max(0, item.Height + high.Value));
            }
        }

        // Where the item is drawn at this moment. It may be sliding to a new place or growing.
        private Rect Live()
        {
            var area = shown;
            if (target == null) return area;
            var shift = target.RenderTransform as TranslateTransform;
            if (shift != null) area.Offset(shift.X, shift.Y);
            var part = Swell.PartOf(target);
            if (part != null && part.Taller > 0) area = new Rect(area.X, area.Y + part.Lag, area.Width, Math.Max(0, area.Height + part.Growing));
            return area;
        }

        internal void Mark(Control item, Color? tint = null)
        {
            target = item;
            // Rows on their way to a new height take the highlight along.
            if (item != null && item.Parent is Panel && Swell.PartOf(item) != null) Swell.Watch((Panel)item.Parent, item, InvalidateVisual);
            Color to = tint ?? Colors.Transparent, from = (Color)GetValue(TintProperty);
            if ((Color)GetAnimationBaseValue(TintProperty) != to)
            {
                BeginAnimation(TintProperty, null);
                SetValue(TintProperty, to);
                if (MotionEnabled) BeginAnimation(TintProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(Ui.Quick)) { FillBehavior = FillBehavior.Stop });
            }
            InvalidateArrange();
        }

        // While an item is dragged it carries its own highlight.
        internal void Hold(bool hold)
        {
            if (held == hold) return;
            held = hold;
            if (target != null) target.Background = hold ? (card ? Raised : AccentLight) : Brushes.Transparent;
            InvalidateVisual();
        }

        protected override Size ArrangeOverride(Size size)
        {
            var result = base.ArrangeOverride(size);
            var goal = Place();
            if (goal == shown) return result;
            object key = target == null ? null : target.Tag ?? target;
            bool moving = MotionEnabled && IsVisible && !shown.IsEmpty && !goal.IsEmpty;
            var old = drawn;
            bool other = !Equals(key, shownKey);
            shown = goal;
            shownKey = key;
            if (!moving) { x.Set(0); y.Set(0); wide.Set(0); high.Set(0); }
            else if (other)
            {
                // The way still to go is measured from where the highlight was drawn last. Its speed carries on.
                var now = Live();
                x.Value = old.X - now.X;
                y.Value = old.Y - now.Y;
                wide.Value = old.Width - now.Width;
                high.Value = old.Height - now.Height;
            }
            InvalidateVisual();
            // The same item only moves with its row, so the highlight simply stays on it.
            if (moving) Frames.Run(step);
            return result;
        }

        private bool Step(double seconds)
        {
            x.Step(0, 24, seconds);
            y.Step(0, 24, seconds);
            wide.Step(0, 24, seconds);
            high.Step(0, 24, seconds);
            bool rests = Math.Abs(x.Value) + Math.Abs(y.Value) + Math.Abs(wide.Value) + Math.Abs(high.Value) < .04;
            if (rests || !MotionEnabled) { x.Set(0); y.Set(0); wide.Set(0); high.Set(0); }
            InvalidateVisual();
            var shift = target == null ? null : target.RenderTransform as TranslateTransform;
            return !rests || shift != null && shift.HasAnimatedProperties;
        }

        // Layout positions only, so an item that is still sliding does not pull the highlight along.
        private Rect Place()
        {
            if (target == null || !target.IsVisible && IsVisible) return Rect.Empty;
            var at = new Vector();
            DependencyObject step = target;
            while (step != this)
            {
                var visual = step as Visual;
                if (visual == null) return Rect.Empty;
                at += VisualTreeHelper.GetOffset(visual);
                step = VisualTreeHelper.GetParent(step);
            }
            return new Rect(new Point(at.X, at.Y), target.RenderSize);
        }

        protected override void OnRender(DrawingContext context)
        {
            base.OnRender(context);
            var area = drawn = Now;
            if (held || area.Width < 1 || area.Height < 1) return;
            if (card)
            {
                // A soft edge below, then the card with a hairline around it.
                context.DrawRoundedRectangle(HoverFill, null, new Rect(area.X, area.Y + 1.5, area.Width, area.Height), radius, radius);
                area.Inflate(-.5, -.5);
                context.DrawRoundedRectangle(Raised, new Pen(Hairline, 1), area, radius, radius);
                return;
            }
            context.DrawRoundedRectangle(AccentLight, null, area, radius, radius);
            var tint = (Color)GetValue(TintProperty);
            if (tint.A > 0) context.DrawRoundedRectangle(new SolidColorBrush(tint), null, area, radius, radius);
        }
    }

    // The highlight under a pen takes a little of its ink. Near-black and grey inks keep the neutral highlight.
    private static Color? InkTint(Color ink)
    {
        double high = Math.Max(ink.R, Math.Max(ink.G, ink.B)), low = Math.Min(ink.R, Math.Min(ink.G, ink.B));
        if (high < 90 || (high - low) / high < .25) return null;
        return Color.FromArgb(54, ink.R, ink.G, ink.B);
    }

    // Panels grow from the control that opened them, wherever the screen edge pushed them.
    private static void GrowFromAnchor(FrameworkElement card, ButtonBase anchor, PlacementMode placement)
    {
        if (placement == PlacementMode.MousePoint || placement == PlacementMode.Mouse) { card.RenderTransformOrigin = new Point(); return; }
        var host = VisualTreeHelper.GetParent(card) as Visual;
        if (host == null || card.ActualWidth < 1 || card.ActualHeight < 1 || PresentationSource.FromVisual(host) == null || PresentationSource.FromVisual(anchor) == null) return;
        var at = host.PointFromScreen(anchor.PointToScreen(new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2))) - VisualTreeHelper.GetOffset(card);
        card.RenderTransformOrigin = new Point(Math.Max(0, Math.Min(1, at.X / card.ActualWidth)), Math.Max(0, Math.Min(1, at.Y / card.ActualHeight)));
    }
}
