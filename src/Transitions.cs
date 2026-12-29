using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NoteleafMotion;

// Larger connected movements between places. They use one picture of the page, and the page itself is never drawn again for them.
internal sealed partial class Noteleaf
{
    // A page on its way between its thumbnail and the workspace
    private sealed class FlyingPage : FrameworkElement
    {
        private readonly ImageSource picture;
        internal readonly ScaleTransform Size = new ScaleTransform();
        internal readonly TranslateTransform Place = new TranslateTransform();
        internal UIElement Landing;

        internal FlyingPage(ImageSource picture)
        {
            this.picture = picture;
            IsHitTestVisible = false;
            RenderTransform = new TransformGroup { Children = { Size, Place } };
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        }

        internal Rect Now { get { return new Rect(Place.X, Place.Y, Width * Size.ScaleX, Height * Size.ScaleY); } }

        protected override void OnRender(DrawingContext drawing)
        {
            var area = new Rect(RenderSize);
            drawing.DrawImage(picture, area);
            drawing.DrawRectangle(null, new Pen(PaperEdge, 1), area);
        }
    }

    private Canvas flightLayer;
    private FlyingPage flight;

    private void SetupTransitions()
    {
        flightLayer = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        Grid.SetRowSpan(flightLayer, 4);
        Panel.SetZIndex(flightLayer, 5);
        Place(workspace, flightLayer, 1);
        // The pen always wins: whatever is still moving over or under the page is finished before the first point of ink.
        scroller.PreviewStylusDown += delegate { SettleMotion(); };
        scroller.PreviewMouseDown += delegate { SettleMotion(); };
    }

    private void SettleMotion()
    {
        if (Mover.Active == 0) return;
        LandPage();
        var page = scroller.Content as UIElement;
        Mover.Finish(page, UIElement.OpacityProperty);
        var shift = scroller.RenderTransform as TranslateTransform;
        if (shift == null) return;
        Mover.Finish(shift, TranslateTransform.YProperty);
        Mover.Finish(shift, TranslateTransform.XProperty);
    }

    private void LandPage()
    {
        var landed = flight;
        flight = null;
        if (landed == null) return;
        flightLayer.Children.Remove(landed);
        if (landed.Landing != null) landed.Landing.Opacity = 1;
    }

    // Where the part of the page shown by its thumbnail is in the workspace
    private Rect PageInWorkspace(NoteContent content)
    {
        var part = ThumbnailRegion(content);
        return new Rect(canvas.TranslatePoint(part.TopLeft, flightLayer), canvas.TranslatePoint(part.BottomRight, flightLayer));
    }

    private Rect ThumbInWorkspace(PageThumb thumb)
    {
        var area = thumb.PictureArea;
        return new Rect(thumb.TranslatePoint(area.TopLeft, flightLayer), thumb.TranslatePoint(area.BottomRight, flightLayer));
    }

    // With a landing thumbnail the picture stays until it arrives. Otherwise it fades into the real page on its last stretch.
    private void FlyPage(ImageSource picture, Rect from, Rect to, UIElement landing)
    {
        // Turning around in mid-flight continues from there.
        if (flight != null) from = flight.Now;
        LandPage();
        if (!MotionEnabled || picture == null || from.Width < 4 || to.Width < 4 || from.Height < 4 || to.Height < 4) return;
        var big = from.Width > to.Width ? from : to;
        var page = new FlyingPage(picture) { Width = big.Width, Height = big.Height, Landing = landing };
        flight = page;
        flightLayer.Children.Add(page);
        if (landing != null) landing.Opacity = 0;
        int time = Ui.Flight;
        Animate(page.Size, ScaleTransform.ScaleXProperty, from.Width / big.Width, to.Width / big.Width, time, Carry);
        Animate(page.Size, ScaleTransform.ScaleYProperty, from.Height / big.Height, to.Height / big.Height, time, Carry);
        Animate(page.Place, TranslateTransform.XProperty, from.X, to.X, time, Carry);
        Animate(page.Place, TranslateTransform.YProperty, from.Y, to.Y, time, Carry, delegate { if (flight == page) LandPage(); });
        // The real page stays away while its picture travels, so there is never a second copy of it.
        var real = (UIElement)scroller.Content;
        if (landing == null)
        {
            Animate(real, UIElement.OpacityProperty, 0, 1, (int)(time * .62), new After(.4));
            Animate(page, UIElement.OpacityProperty, 1, 0, time, new After(.5));
        }
        else Animate(real, UIElement.OpacityProperty, 0, 1, time, new After(.9));
    }

    private Button LibraryItemOf(Note page)
    {
        return page == null ? null : libraryPages.Children.OfType<Button>().FirstOrDefault(item => item.Tag == page);
    }

    private static PageThumb ThumbIn(Button item)
    {
        var parts = item == null ? null : item.Content as Panel;
        return parts == null ? null : parts.Children.OfType<PageThumb>().FirstOrDefault();
    }

    // Only a thumbnail that can be seen takes part.
    private PageThumb SeenThumb(Note page)
    {
        var thumb = ThumbIn(LibraryItemOf(page));
        if (thumb == null || !thumb.IsVisible || thumb.ActualWidth < 1 || thumb.Picture == null) return null;
        double top = thumb.TranslatePoint(new Point(), libraryScroll).Y;
        return top + thumb.ActualHeight * .5 > 0 && top + thumb.ActualHeight * .5 < libraryScroll.ActualHeight ? thumb : null;
    }

    private bool CanFly { get { return MotionEnabled && IsLoaded && IsVisible && current != null && scroller.IsVisible && WindowState != WindowState.Minimized; } }

    private void OpenFromLibrary(Note page)
    {
        var thumb = libraryOpen && MotionEnabled ? SeenThumb(page) : null;
        var from = thumb == null ? new Rect() : ThumbInWorkspace(thumb);
        var picture = thumb == null ? null : thumb.Picture;
        OpenNote(page);
        if (picture == null || current != page || !CanFly) return;
        UpdateLayout();
        FlyPage(picture, from, PageInWorkspace(page.Content), null);
    }

    // Closes the library onto the page that is still open.
    private void ReturnFromLibrary()
    {
        if (!libraryOpen) return;
        var thumb = CanFly ? SeenThumb(current) : null;
        var from = thumb == null ? new Rect() : ThumbInWorkspace(thumb);
        CloseLibrary();
        if (thumb != null) FlyPage(thumb.Picture, from, PageInWorkspace(current.Content), null);
    }

    // The open page shrinks onto its own card.
    private void FlyToLibrary()
    {
        if (!CanFly) return;
        library.UpdateLayout();
        var thumb = SeenThumb(current);
        if (thumb != null) FlyPage(thumb.Picture, PageInWorkspace(current.Content), ThumbInWorkspace(thumb), thumb);
    }

    // Items appear one after another, quickly enough that the last visible one is never waited for.
    private static void Cascade(Panel panel)
    {
        if (!MotionEnabled || !panel.IsVisible) return;
        int index = 0;
        foreach (UIElement child in panel.Children)
        {
            if (index >= 24) break;
            int wait = index++ * 12, time = wait + Ui.Quick;
            Animate(child, UIElement.OpacityProperty, 0, 1, time, new After((double)wait / time));
        }
    }

    // A part of a panel whose content changes grows or shrinks to its new height instead of jumping.
    private static void ResizeSmoothly(ScrollViewer part, Action change)
    {
        if (!MotionEnabled || !part.IsVisible) { change(); return; }
        double from = part.ActualHeight;
        Mover.Stop(part, FrameworkElement.HeightProperty);
        part.Height = double.NaN;
        part.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        change();
        part.UpdateLayout();
        double to = part.ActualHeight;
        if (Math.Abs(from - to) < 1) return;
        // On the way the content can be taller than its window. A scrollbar must not flash up for that.
        if (part.ScrollableHeight < 1) part.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        Animate(part, FrameworkElement.HeightProperty, from, to, Ui.Popover, null, delegate
        {
            part.Height = double.NaN;
            part.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        });
    }

    // New content arrives from the side it was chosen on.
    private static void SlideIn(FrameworkElement content, int direction)
    {
        if (direction == 0) return;
        Animate(content, UIElement.OpacityProperty, 0, 1, Ui.Quick);
        Animate(MotionTransform<TranslateTransform>(content), TranslateTransform.XProperty, direction * 18, 0, Ui.Glide, Glide);
    }

    // A sample stroke is written from left to right when its panel opens.
    private static void DrawAlong(FrameworkElement sample)
    {
        if (!MotionEnabled) return;
        // Wider and higher than any panel, so the size need not be known yet.
        var part = new ScaleTransform();
        sample.Clip = new RectangleGeometry(new Rect(0, -20, 342, 200)) { Transform = part };
        Animate(part, ScaleTransform.ScaleXProperty, 0, 1, 460, null, delegate { sample.Clip = null; });
    }
}
