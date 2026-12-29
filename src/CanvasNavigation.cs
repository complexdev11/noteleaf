using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private const double MinimumZoom = .10;
    private const double MaximumZoom = 8;
    private const double FitPadding = 64;
    private ZoomSurface zoomSurface;
    private CanvasPaper paperSurface;
    private CanvasMinimap minimap;
    private Button zoomButton;
    private DispatcherTimer zoomTimer;
    private readonly Stopwatch zoomClock = new Stopwatch();
    private double zoomFrom, zoomTarget;
    private Point zoomAnchor, zoomDocumentPoint;
    private Point? panStart;
    private Point panOrigin;
    private Point? wheelTarget;
    private bool NavigationBlocked
    {
        get { return canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin || pendingGesture; }
    }

    private void SetupNavigationInput()
    {
        zoomTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        zoomTimer.Tick += delegate { AdvanceZoom(); };
        scroller.PreviewStylusDown += delegate { CancelZoom(); };
        scroller.PreviewMouseLeftButtonDown += BeginPan;
        scroller.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (!panStart.HasValue) return;
            var delta = e.GetPosition(scroller) - panStart.Value;
            ScrollCanvas(panOrigin - delta);
            e.Handled = true;
        };
        scroller.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (!panStart.HasValue) return;
            StopPan();
            e.Handled = true;
        };
        scroller.LostMouseCapture += delegate { if (!scroller.IsMouseCaptured) panStart = null; };
        scroller.PreviewMouseWheel += NavigateWheel;
        scroller.ScrollChanged += delegate { if (!adjustingZoom) wheelTarget = null; };
        SourceInitialized += delegate
        {
            var source = PresentationSource.FromVisual(this) as HwndSource;
            if (source != null) source.AddHook(NavigateHorizontalWheel);
        };
        Deactivated += delegate { StopPan(); CancelZoom(); };
        Closed += delegate { CancelZoom(); };
    }

    private void BeginPan(object sender, MouseButtonEventArgs e)
    {
        CancelZoom();
        if (!IsPanning || current == null || NavigationBlocked) return;
        var viewport = GetViewport();
        if (viewport == null || !new Rect(viewport.RenderSize).Contains(e.GetPosition(viewport))) return;
        if (!scroller.CaptureMouse()) return;
        panStart = e.GetPosition(scroller);
        panOrigin = new Point(scroller.HorizontalOffset, scroller.VerticalOffset);
        e.Handled = true;
    }

    private void StopPan()
    {
        panStart = null;
        if (scroller.IsMouseCaptured) scroller.ReleaseMouseCapture();
    }

    private void ScrollCanvas(Point offsets)
    {
        scroller.ScrollToHorizontalOffset(Math.Max(0, offsets.X));
        scroller.ScrollToVerticalOffset(Math.Max(0, offsets.Y));
    }

    private void NavigateWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (current == null || NavigationBlocked || panStart.HasValue) return;
        var viewport = GetViewport();
        if (viewport == null) return;
        var modifiers = Keyboard.Modifiers;
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            StepZoom(e.Delta / 120.0, e.GetPosition(viewport));
            return;
        }
        ScrollWheel(e.Delta, (modifiers & ModifierKeys.Shift) != 0, viewport);
    }

    private IntPtr NavigateHorizontalWheel(IntPtr handle, int message, IntPtr parameters, IntPtr screenPoint, ref bool handled)
    {
        const int horizontalWheel = 0x020E;
        if (message != horizontalWheel || current == null || !scroller.IsMouseOver) return IntPtr.Zero;
        handled = true;
        var viewport = GetViewport();
        if (!NavigationBlocked && !panStart.HasValue && viewport != null)
        {
            // Windows reports positive horizontal wheel deltas for rightward motion.
            int delta = unchecked((short)(parameters.ToInt64() >> 16));
            ScrollWheel(-delta, true, viewport);
        }
        return IntPtr.Zero;
    }

    private void ScrollWheel(int delta, bool horizontal, FrameworkElement viewport)
    {
        if (NavigationBlocked || panStart.HasValue) return;
        CancelZoom();
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0) return;
        double distance = delta / 120.0 * (lines < 0 ? (horizontal ? viewport.ActualWidth : viewport.ActualHeight) : 28.0 * lines);
        var target = wheelTarget ?? new Point(scroller.HorizontalOffset, scroller.VerticalOffset);
        if (horizontal) target.X -= distance;
        else target.Y -= distance;
        // A zoomed-out infinite surface can fit entirely inside the viewport. An outward
        // wheel gesture still has to grow it before the ScrollViewer can move.
        if (distance < 0 && (horizontal
            ? paperOptions.Mode == SheetMode.InfiniteCanvas && scroller.ScrollableWidth == 0
            : IsInfinitePaper && scroller.ScrollableHeight == 0))
        {
            var extent = new Size(canvas.Width, canvas.Height);
            EnsureInfiniteViewport();
            if (extent.Width != canvas.Width || extent.Height != canvas.Height) SavePaperExtent();
            scroller.UpdateLayout();
        }
        target.X = Math.Max(0, Math.Min(scroller.ScrollableWidth, target.X));
        target.Y = Math.Max(0, Math.Min(scroller.ScrollableHeight, target.Y));
        wheelTarget = target;
        ScrollCanvas(target);
    }

    private void CancelZoom()
    {
        if (zoomTimer != null) zoomTimer.Stop();
        zoomClock.Reset();
    }

    private static double LimitZoom(double zoom)
    {
        return Math.Max(MinimumZoom, Math.Min(MaximumZoom, zoom));
    }

    private void SetPageScale(double scale)
    {
        pageScale.ScaleX = pageScale.ScaleY = scale;
        zoomSurface.InvalidateMeasure();
        zoomLabel.Text = (scale * 100).ToString("0.##", CultureInfo.CurrentCulture) + "%";
    }

    private void StepZoom(double steps, Point? anchor)
    {
        double start = zoomTimer.IsEnabled ? zoomTarget : pageScale.ScaleX;
        ZoomTo(start * Math.Pow(1.14, steps), anchor, true);
    }

    private void ZoomTo(double scale, Point? anchor, bool animate, Point? documentPoint = null)
    {
        if (current == null || NavigationBlocked || panStart.HasValue) return;
        var viewport = GetViewport();
        if (viewport == null || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0) return;
        zoomAnchor = anchor ?? new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
        zoomDocumentPoint = documentPoint ?? viewport.TranslatePoint(zoomAnchor, canvas);
        zoomFrom = pageScale.ScaleX;
        zoomTarget = LimitZoom(scale);
        if (animate && motionChoice != "Off" && (motionChoice == "On" || SystemParameters.ClientAreaAnimation) && Math.Abs(zoomTarget - zoomFrom) > .00001)
        {
            zoomClock.Restart();
            zoomTimer.Start();
            return;
        }
        CancelZoom();
        ApplyZoom(zoomTarget);
    }

    private void AdvanceZoom()
    {
        if (NavigationBlocked || current == null)
        {
            CancelZoom();
            return;
        }
        double time = Math.Min(1, zoomClock.Elapsed.TotalMilliseconds / 145);
        double progress = 1 - Math.Pow(1 - time, 3);
        ApplyZoom(time >= 1 ? zoomTarget : zoomFrom * Math.Pow(zoomTarget / zoomFrom, progress));
        if (time >= 1) CancelZoom();
    }

    private void ApplyZoom(double scale)
    {
        var viewport = GetViewport();
        if (viewport == null) return;
        adjustingZoom = true;
        wheelTarget = null;
        try
        {
            if (Math.Abs(pageScale.ScaleX - scale) > .000001)
            {
                SetPageScale(scale);
                scroller.UpdateLayout();
            }
            var relocated = canvas.TranslatePoint(zoomDocumentPoint, viewport);
            ScrollCanvas(new Point(scroller.HorizontalOffset, scroller.VerticalOffset) + (relocated - zoomAnchor));
            scroller.UpdateLayout();
            RefreshSelection();
            UpdateCanvasViewport();
            if (printGuides != null) printGuides.InvalidateVisual();
        }
        finally { adjustingZoom = false; }
    }

    private void FitCanvas(bool widthOnly, bool selected, bool animate = true)
    {
        if (current == null || NavigationBlocked) return;
        var viewport = GetViewport();
        if (viewport == null) return;
        Rect visible = VisiblePageBounds();
        var center = visible.IsEmpty ? new Point() : new Point(visible.Left + visible.Width / 2, visible.Top + visible.Height / 2);
        int sheet = CanvasSheets().InRegion(new Rect(center, new Size(1, 1))).FirstOrDefault();
        Rect area = selected ? ObjectBounds(SelectedItems()) : CanvasSheets().Sheet(sheet);
        area.Intersect(new Rect(canvas.RenderSize));
        if (area.IsEmpty) return;
        double scale = Math.Max(1, viewport.ActualWidth - FitPadding) / Math.Max(1, widthOnly ? canvas.Width : area.Width);
        if (!widthOnly) scale = Math.Min(scale, Math.Max(1, viewport.ActualHeight - FitPadding) / Math.Max(1, area.Height));
        Point target = widthOnly ? new Point(canvas.Width / 2, center.Y) : new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
        ZoomTo(scale, null, animate, target);
    }

    private void ShowZoomOptions(Button anchor)
    {
        CancelZoom();
        StopPan();
        var panel = PopoverPanel("Zoom", 230);
        var entry = new StackPanel { Margin = new Thickness(8, 0, 8, 5) };
        var percentage = Input(entry, "Zoom percentage", (pageScale.ScaleX * 100).ToString("0.##", CultureInfo.CurrentCulture));
        entry.Children.RemoveAt(0);
        percentage.ToolTip = "Type a percentage and press Enter";
        panel.Children.Add(entry);
        var message = Label("Type a percentage and press Enter.", Ui.Caption, Muted, FontWeights.Normal, new Thickness(1, 5, 0, 0));
        Action apply = delegate
        {
            double value;
            string input = percentage.Text.Trim().TrimEnd('%').Trim();
            if (!double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
                double.IsNaN(value) || value < MinimumZoom * 100 || value > MaximumZoom * 100)
            {
                message.Text = "Enter a value from 10% to 800%.";
                return;
            }
            ClosePopover();
            ZoomTo(value / 100, null, true);
        };
        percentage.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            apply();
        };
        entry.Children.Add(message);
        panel.Children.Add(PopoverAction("Actual size", null, delegate { ZoomTo(1, null, true); }, "Ctrl+0"));
        panel.Children.Add(PopoverAction("Fit page", null, delegate { FitCanvas(false, false); }));
        panel.Children.Add(PopoverAction("Fit width", null, delegate { FitCanvas(true, false); }));
        var selection = PopoverAction("Fit selection", null, delegate { FitCanvas(false, true); });
        selection.IsEnabled = SelectedItems().Any();
        panel.Children.Add(selection);
        panel.Children.Add(MenuLine());
        var options = new StackPanel { Margin = new Thickness(8, 0, 8, 6) };
        var map = Check(options, "Minimap on infinite pages", book.ShowMinimap);
        map.Click += delegate { book.ShowMinimap = map.IsChecked == true; RefreshMinimap(); ScheduleSave(); };
        panel.Children.Add(options);
        ShowPopover(anchor, panel, PlacementMode.Top);
    }

    private void UpdateCanvasViewport()
    {
        var region = VisiblePageBounds();
        if (paperSurface != null) paperSurface.ShowRegion(region);
        if (pageArt != null) pageArt.ShowRegion(region);
        RefreshMinimap();
    }

    private void BuildMinimap()
    {
        minimap = new CanvasMinimap(this) { Width = 163, Height = 115, Focusable = false };
        System.Windows.Automation.AutomationProperties.SetName(minimap, "Canvas minimap");
        var frame = new Border { Child = minimap, Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
            Padding = new Thickness(7), CornerRadius = new CornerRadius(Ui.RadiusPanel), Effect = Elevation(1), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 19, 19), Visibility = Visibility.Collapsed,
            ToolTip = "Minimap · click or drag to move around the canvas" };
        Panel.SetZIndex(frame, 3);
        Place(workspace, frame, 2);
    }

    private void RefreshMinimap()
    {
        if (minimap == null) return;
        var frame = (Border)minimap.Parent;
        frame.Visibility = current != null && IsInfinitePaper && book.ShowMinimap ? Visibility.Visible : Visibility.Collapsed;
        if (frame.IsVisible) minimap.InvalidateVisual();
    }

    private sealed class ZoomSurface : Decorator
    {
        private readonly ScaleTransform scale;
        internal ZoomSurface(UIElement child, ScaleTransform scale) { Child = child; this.scale = scale; }

        protected override Size MeasureOverride(Size availableSize)
        {
            Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = Child.DesiredSize;
            return new Size(size.Width * scale.ScaleX, size.Height * scale.ScaleY);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Child.Arrange(new Rect(Child.DesiredSize));
            return finalSize;
        }
    }

    private sealed class CanvasPaper : FrameworkElement
    {
        private readonly Noteleaf owner;
        private Rect covered = Rect.Empty;
        private double drawnZoom = 1;

        internal CanvasPaper(Noteleaf owner) { this.owner = owner; IsHitTestVisible = false; }

        internal void Refresh() { covered = Rect.Empty; InvalidateVisual(); }

        internal void ShowRegion(Rect region)
        {
            if (region.IsEmpty) return;
            double change = owner.pageScale.ScaleX / drawnZoom;
            // The page edges stay one pixel wide at any zoom.
            if (!covered.Contains(region) || owner.PagesHaveGaps && (change > 1.6 || change < .6)) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext context)
        {
            if (owner.current == null) return;
            covered = owner.VisiblePageBounds();
            if (covered.IsEmpty) return;
            covered.Inflate(Math.Min(640, covered.Width / 3), Math.Min(640, covered.Height / 3));
            covered.Intersect(new Rect(RenderSize));
            var sheets = owner.CanvasSheets();
            PaperRenderer.Draw(context, owner.paperOptions, covered, sheets, true);
            drawnZoom = owner.pageScale.ScaleX;
            if (!owner.PagesHaveGaps) return;
            // The gap is only drawn, under the ink. Positions, copies and exports know nothing about it.
            var edge = new Pen(PaperEdge, 1 / drawnZoom);
            foreach (int index in sheets.InRegion(covered))
            {
                var sheet = sheets.Sheet(index);
                bool last = index == sheets.Count - 1;
                double top = index == 0 ? 0 : sheet.Top + PageGap / 2, bottom = last ? RenderSize.Height : sheet.Bottom - PageGap / 2;
                if (!last) context.DrawRectangle(Workspace, null, new Rect(0, bottom, RenderSize.Width, PageGap));
                double half = edge.Thickness / 2;
                context.DrawRectangle(null, edge, new Rect(new Point(half, top + half), new Point(RenderSize.Width - half, Math.Max(top + half, bottom - half))));
            }
        }
    }

    private sealed class CanvasMinimap : FrameworkElement
    {
        private readonly Noteleaf owner;
        private Rect paper;
        private double scale;
        internal CanvasMinimap(Noteleaf owner) { this.owner = owner; Cursor = Cursors.Hand; }

        protected override void OnRender(DrawingContext context)
        {
            context.DrawRoundedRectangle(Workspace, null, new Rect(RenderSize), 5, 5);
            var canvas = owner.canvas;
            scale = Math.Min((ActualWidth - 8) / canvas.Width, (ActualHeight - 8) / canvas.Height);
            if (!(scale > 0) || double.IsInfinity(scale)) return;
            var size = new Size(canvas.Width * scale, canvas.Height * scale);
            paper = new Rect(new Point((ActualWidth - size.Width) / 2, (ActualHeight - size.Height) / 2), size);
            context.DrawRectangle(new SolidColorBrush(PaperAppearance.Background(owner.paperTone)), null, paper);
            context.PushClip(new RectangleGeometry(paper));
            Color tone = PaperAppearance.Background(owner.paperTone);
            var overviewInk = new SolidColorBrush(PaperAppearance.IsDark(tone) ? Colors.LightGray : Colors.DimGray);
            owner.pageArt.DrawOverview(context, paper, scale, overviewInk);
            var visible = owner.VisiblePageBounds();
            if (!visible.IsEmpty)
            {
                var frame = new Rect(paper.X + visible.X * scale, paper.Y + visible.Y * scale,
                    Math.Max(1.5, visible.Width * scale), Math.Max(1.5, visible.Height * scale));
                Color outline = AppearanceMath.Legible(Accent.Color, tone, 3.2);
                var fill = new SolidColorBrush(Color.FromArgb(32, outline.R, outline.G, outline.B));
                context.DrawRectangle(fill, new Pen(new SolidColorBrush(outline), 1.5), frame);
            }
            context.Pop();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (owner.NavigationBlocked || !paper.Contains(e.GetPosition(this)) || !CaptureMouse()) return;
            owner.CancelZoom();
            MoveTo(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured) MoveTo(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        internal void MoveTo(Point position)
        {
            if (owner.NavigationBlocked || !(scale > 0)) return;
            var viewport = owner.GetViewport();
            if (viewport == null) return;
            var target = new Point(Math.Max(0, Math.Min(owner.canvas.Width, (position.X - paper.X) / scale)),
                Math.Max(0, Math.Min(owner.canvas.Height, (position.Y - paper.Y) / scale)));
            var delta = owner.canvas.TranslatePoint(target, viewport) - new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
            owner.ScrollCanvas(new Point(owner.scroller.HorizontalOffset, owner.scroller.VerticalOffset) + delta);
        }

        internal Point MapPoint(Point documentPoint)
        {
            return paper.TopLeft + (Vector)documentPoint * scale;
        }
    }
}
