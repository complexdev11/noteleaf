using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

// Springs, and the one highlight that glides between choices. Nothing here runs on the live ink path.
internal sealed partial class Noteleaf
{
    // Snap passes its goal slightly and settles. Glide arrives with barely any overshoot.
    private static readonly IEasingFunction Snap = MakeSpring(7.5, 6.8), Glide = MakeSpring(7.2, 4.8);

    private static IEasingFunction MakeSpring(double damping, double speed)
    {
        var spring = new Spring(damping, speed);
        spring.Freeze();
        return spring;
    }

    private sealed class Spring : EasingFunctionBase
    {
        private readonly double damping, speed;

        internal Spring(double damping, double speed)
        {
            this.damping = damping;
            this.speed = speed;
            // This mode uses the curve below as it is.
            EasingMode = EasingMode.EaseIn;
        }

        private double At(double time)
        {
            return 1 - Math.Exp(-damping * time) * (Math.Cos(speed * time) + damping / speed * Math.Sin(speed * time));
        }

        protected override double EaseInCore(double time) { return At(time) / At(1); }
        protected override Freezable CreateInstanceCore() { return new Spring(damping, speed); }
    }

    // Holds a list and draws one highlight behind the chosen item. The list keeps its own layout and buttons.
    private sealed class GliderHost : Grid
    {
        private static readonly DependencyProperty XProperty = Part("X"), YProperty = Part("Y"), WideProperty = Part("Wide"), HighProperty = Part("High");
        private static readonly DependencyProperty TintProperty = DependencyProperty.Register("Tint", typeof(Color), typeof(GliderHost),
            new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));
        private readonly double radius;
        private Control target;
        private object shownKey;
        private Rect shown = Rect.Empty;
        private bool held;

        private readonly bool card;

        // A card is raised like the open tab. Otherwise the highlight is a flat tint.
        internal GliderHost(UIElement list, double radius, bool card = false)
        {
            this.radius = radius;
            this.card = card;
            Children.Add(list);
        }

        internal Control Target { get { return target; } }
        internal Rect Goal { get { return shown; } }
        internal Rect Now { get { return new Rect((double)GetValue(XProperty), (double)GetValue(YProperty), (double)GetValue(WideProperty), (double)GetValue(HighProperty)); } }

        private static DependencyProperty Part(string name)
        {
            return DependencyProperty.Register(name, typeof(double), typeof(GliderHost),
                new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        }

        internal void Mark(Control item, Color? tint = null)
        {
            target = item;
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
            bool moving = IsVisible && !shown.IsEmpty && !goal.IsEmpty;
            // The same item only moves when its list was rearranged, so it keeps pace with the other rows.
            bool same = Equals(key, shownKey);
            shown = goal;
            shownKey = key;
            Go(XProperty, goal.IsEmpty ? 0 : goal.X, moving, same);
            Go(YProperty, goal.IsEmpty ? 0 : goal.Y, moving, same);
            Go(WideProperty, goal.IsEmpty ? 0 : goal.Width, moving, same);
            Go(HighProperty, goal.IsEmpty ? 0 : goal.Height, moving, same);
            return result;
        }

        private void Go(DependencyProperty part, double to, bool moving, bool same)
        {
            double from = (double)GetValue(part);
            if (moving && Math.Abs(from - to) > .1) Animate(this, part, from, to, same ? Ui.Quick : Ui.Glide, same ? null : Glide);
            else
            {
                BeginAnimation(part, null);
                SetValue(part, to);
            }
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
            var area = Now;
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

    // Cards rise a little under the pointer.
    private static void LiftOnHover(Button button)
    {
        Action<double> lift = to =>
        {
            var content = button.Content as FrameworkElement;
            if (content == null) return;
            var shift = MotionTransform<TranslateTransform>(content);
            if ((double)shift.GetAnimationBaseValue(TranslateTransform.YProperty) == to) return;
            Animate(shift, TranslateTransform.YProperty, shift.Y, to, Ui.Glide, Snap);
        };
        button.MouseEnter += delegate { lift(-4); };
        button.MouseLeave += delegate { lift(0); };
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
