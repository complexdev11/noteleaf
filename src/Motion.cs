using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NoteleafMotion;

// Short, interruptible interface motion. Nothing here runs on the live ink path.
internal sealed partial class Noteleaf
{
    private static bool motionSuppressed, motionForced;
    private static string motionChoice;
    private ButtonBase lastPopoverAnchor;
    private int lastPopoverClosed;
    private string shownTool;

    private static bool MotionEnabled { get { return !motionSuppressed && (motionForced || motionChoice == "On" || motionChoice != "Off" && SystemParameters.ClientAreaAnimation); } }

    private static readonly IEasingFunction EaseOut = MakeEaseOut();

    private static IEasingFunction MakeEaseOut()
    {
        var curve = new CubicEase { EasingMode = EasingMode.EaseOut };
        curve.Freeze();
        return curve;
    }

    // The final value is stored first and the clock is released at the end, so later code can set the property normally.
    // Pass where the property is now, and an interrupted movement carries on from there. Springs keep their speed too.
    internal static void Animate(DependencyObject target, DependencyProperty property, double from, double to, int milliseconds,
        IEasingFunction easing = null, Action completed = null)
    {
        if (MotionEnabled)
        {
            Mover.Start(target, property, from, to, milliseconds, easing ?? EaseOut, completed);
            return;
        }
        Mover.Stop(target, property);
        target.SetValue(property, to);
        if (completed != null) completed();
    }

    internal static T MotionTransform<T>(UIElement element) where T : Transform, new()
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
        // Windows measures the panel to place it, so it must have its full size until it is open.
        popover.Opened += delegate
        {
            GrowFromAnchor(card, anchor, placement);
            Animate(card, UIElement.OpacityProperty, 0, 1, Ui.Micro);
            ScaleIn(card, .86, Ui.Snap, Snap);
        };
    }

    private static void AttachPressMotion(Button button)
    {
        Swell.Content(button, .28);
        button.PreviewMouseLeftButtonDown += delegate { Swell.Press(button, true); };
        button.PreviewMouseLeftButtonUp += delegate { Swell.Press(button, false); };
        button.MouseLeave += delegate { Swell.Press(button, false); };
        button.LostMouseCapture += delegate { Swell.Press(button, false); };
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
            if (!first && button != null) Swell.Pop(button);
        }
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

    // Pens stand in a tray. The chosen one is pulled out, and the pointer lifts and enlarges the ones it passes.
    private static void StandPen(Button button, Swell.Part part)
    {
        var nib = button.Content as FrameworkElement;
        if (nib == null) return;
        double chosen = part.ChosenNow.Value;
        nib.RenderTransformOrigin = new Point(.5, .25);
        Swell.Zoom(nib, 1 + .2 * part.Size, 0, PenResting + (PenRaised - PenResting) * chosen + (PenHover - PenResting) * part.Wave * (1 - chosen));
    }
}
