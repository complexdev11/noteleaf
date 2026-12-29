using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

// Short, interruptible interface motion. Nothing here runs on the live ink path.
internal sealed partial class Noteleaf
{
    private static bool motionSuppressed, motionForced;
    private static string motionChoice;
    private ButtonBase lastPopoverAnchor;
    private int lastPopoverClosed;
    private string shownTool;

    private static bool MotionEnabled { get { return !motionSuppressed && (motionForced || motionChoice == "On" || motionChoice != "Off" && SystemParameters.ClientAreaAnimation); } }

    // The final value is stored first and the clock is released at the end, so later code can set the property normally.
    private static void Animate(DependencyObject target, DependencyProperty property, double from, double to, int milliseconds,
        IEasingFunction easing = null, Action completed = null)
    {
        var animated = (IAnimatable)target;
        animated.BeginAnimation(property, null);
        target.SetValue(property, to);
        if (!MotionEnabled)
        {
            if (completed != null) completed();
            return;
        }
        var motion = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = easing ?? new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };
        if (completed != null) motion.Completed += delegate { completed(); };
        animated.BeginAnimation(property, motion);
    }

    private static T MotionTransform<T>(UIElement element) where T : Transform, new()
    {
        var transform = element.RenderTransform as T;
        if (transform != null && !transform.IsFrozen) return transform;
        transform = new T();
        element.RenderTransform = transform;
        return transform;
    }

    private static void Reveal(UIElement element, double offset, int milliseconds, IEasingFunction easing = null)
    {
        Animate(element, UIElement.OpacityProperty, 0, 1, milliseconds);
        Animate(MotionTransform<TranslateTransform>(element), TranslateTransform.YProperty, offset, 0, easing == null ? milliseconds : Ui.Snap, easing);
    }

    private static void ScaleIn(FrameworkElement element, double from, int milliseconds, IEasingFunction easing = null)
    {
        var scale = MotionTransform<ScaleTransform>(element);
        Animate(scale, ScaleTransform.ScaleXProperty, from, 1, milliseconds, easing);
        Animate(scale, ScaleTransform.ScaleYProperty, from, 1, milliseconds, easing);
    }

    private void RevealPopover(Border card, ButtonBase anchor, PlacementMode placement)
    {
        bool replacing = lastPopoverAnchor == anchor && unchecked(Environment.TickCount - lastPopoverClosed) < 180;
        lastPopoverAnchor = anchor;
        if (replacing) return;
        card.RenderTransformOrigin = new Point(.5, placement == PlacementMode.Top ? 1 : 0);
        popover.Opened += delegate { GrowFromAnchor(card, anchor, placement); };
        Animate(card, UIElement.OpacityProperty, 0, 1, Ui.Micro);
        ScaleIn(card, .86, Ui.Snap, Snap);
    }

    private static void AttachPressMotion(Button button)
    {
        Action<double> scaleTo = target =>
        {
            var content = button.Content as FrameworkElement;
            // Pens use their transform to show which preset is selected.
            if (content == null || content.RenderTransform is TranslateTransform) return;
            var scale = MotionTransform<ScaleTransform>(content);
            content.RenderTransformOrigin = new Point(.5, .5);
            if ((double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty) == target) return;
            // Down is quick, and letting go springs back.
            int time = target < 1 ? 95 : Ui.Snap;
            var easing = target < 1 ? null : Snap;
            Animate(scale, ScaleTransform.ScaleXProperty, scale.ScaleX, target, time, easing);
            Animate(scale, ScaleTransform.ScaleYProperty, scale.ScaleY, target, time, easing);
        };
        button.PreviewMouseLeftButtonDown += delegate { scaleTo(.88); };
        button.PreviewMouseLeftButtonUp += delegate { scaleTo(1); };
        button.MouseLeave += delegate { scaleTo(1); };
        button.LostMouseCapture += delegate { scaleTo(1); };
    }

    private void ShowActiveToolMotion()
    {
        string active = imageMoveMode ? "Move" : tool;
        if (active != shownTool)
        {
            bool first = shownTool == null;
            shownTool = active;
            Button button = null;
            if (active == "Shape") button = shapeButton;
            else toolButtons.TryGetValue(active, out button);
            var content = button == null ? null : button.Content as FrameworkElement;
            if (!first && content != null)
            {
                content.RenderTransformOrigin = new Point(.5, .5);
                ScaleIn(content, .74, Ui.Snap, Snap);
            }
        }
        LiftPens();
    }

    // Theme changes cross-fade from a picture of the old look, so colors never flash and the page itself is not animated.
    private void FadeFromCurrentLook()
    {
        var content = Content as FrameworkElement;
        if (!MotionEnabled || !IsVisible || WindowState == WindowState.Minimized || content == null || content.ActualWidth < 1) return;
        var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(content);
        if (layer == null) return;
        var old = new FadingPicture(content, Render(content, 1));
        layer.Add(old);
        Animate(old, UIElement.OpacityProperty, 1, 0, Ui.Layout, null, delegate { layer.Remove(old); });
    }

    private sealed class FadingPicture : System.Windows.Documents.Adorner
    {
        private readonly ImageSource picture;
        internal FadingPicture(UIElement element, ImageSource picture) : base(element) { this.picture = picture; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext context) { context.DrawImage(picture, new Rect(AdornedElement.RenderSize)); }
    }

    private const double PenRaised = 3, PenHover = 9, PenResting = 14;

    private void LiftPens()
    {
        foreach (var entry in penButtons)
        {
            var nib = entry.Value.Content as FrameworkElement;
            if (nib == null) continue;
            double target = !imageMoveMode && tool == "Pen" && entry.Key == ActivePreset ? PenRaised : entry.Value.IsMouseOver ? PenHover : PenResting;
            var transform = nib.RenderTransform as TranslateTransform;
            if (transform == null || transform.IsFrozen) { nib.RenderTransform = new TranslateTransform(0, target); continue; }
            if ((double)transform.GetAnimationBaseValue(TranslateTransform.YProperty) == target) continue;
            Animate(transform, TranslateTransform.YProperty, transform.Y, target, Ui.Snap, Snap);
        }
    }
}
