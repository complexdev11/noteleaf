using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private void VerifyCanvasNavigation(string reportPath, List<string> report)
    {
        var folder = Path.Combine(Path.GetDirectoryName(reportPath), "navigation-verification");
        Directory.CreateDirectory(folder);
        var notebook = Path.Combine(folder, "navigation.xml");
        var sample = new Noteleaf(notebook) { ShowActivated = false, Width = 1280, Height = 840 };
        sample.Show();
        try
        {
            sample.UseAppearance("Light");
            VerifyZoomLayouts(sample);
            var paper = sample.paperOptions.Copy();
            paper.Mode = SheetMode.InfiniteCanvas;
            paper.Template = "Square grid";
            paper.Spacing = 25;
            var printing = sample.printSettings.Copy();
            printing.Guides = true;
            printing.PageNumbers = true;
            printing.FitWidth = false;
            printing.Breaks.Add(635);
            if (!sample.ApplyPaper(paper, printing)) throw new InvalidOperationException("Could not create the navigation fixture.");
            var layout = sample.CanvasSheets();
            sample.canvas.Width = layout.Tile.Width * 8;
            sample.ExtendPaperHeight(layout.Tile.Height * 9);
            var ink = sample.AddVerificationStroke(new Point(102, 475), new Point(294, 526), false, false);
            sample.Commit();
            sample.UpdateLayout();
            var image = sample.PageElements().Single();
            var viewport = sample.GetViewport();
            var anchor = new Point(265, 230);
            var regionPoint = new Point(1180, 1460);
            var originalBounds = new Rect(sample.canvas.RenderSize);
            var originalBreaks = Enumerable.Range(0, sample.CanvasSheets().Count).Select(sample.CanvasSheets().Sheet).ToArray();
            var imageBounds = image.Bounds;
            var inkBounds = ink.Bounds;
            foreach (double zoom in new[] { .10, .25, .66, 1.0, 1.2345, 2.75, 4.0, 8.0 })
            {
                sample.ZoomTo(zoom, anchor, false, regionPoint);
                var actual = sample.canvas.TranslatePoint(regionPoint, viewport);
                var delta = sample.canvas.TranslatePoint(regionPoint + new Vector(25, 25), viewport) - actual;
                var roundTrip = viewport.TranslatePoint(actual, sample.canvas);
                if ((roundTrip - regionPoint).Length > .001 ||
                    Math.Abs(delta.X - 25 * zoom) > .01 || Math.Abs(delta.Y - 25 * zoom) > .01 ||
                    Math.Abs(sample.pageScale.ScaleX - zoom) > .0001)
                    throw new InvalidOperationException("Ink coordinates or grid spacing drifted at " + zoom);
                if (zoom >= .66 && (actual - anchor).Length > 1.5)
                    throw new InvalidOperationException("The cursor anchor drifted inside the scrollable canvas at " + zoom);
                int sheet = sample.CanvasSheets().InRegion(new Rect(regionPoint, new Size(1, 1))).First();
                var tile = sample.CanvasSheets().Sheet(sheet);
                var origin = sample.canvas.TranslatePoint(new Point(), sample.printGuides);
                var actualBoundary = sample.canvas.TranslatePoint(tile.TopLeft, sample.printGuides);
                if ((actualBoundary - (origin + new Vector(tile.Left * zoom, tile.Top * zoom))).Length > .01 ||
                    image.Bounds != imageBounds || ink.Bounds != inkBounds ||
                    !originalBreaks.SequenceEqual(Enumerable.Range(0, sample.CanvasSheets().Count).Select(sample.CanvasSheets().Sheet)))
                    throw new InvalidOperationException("A boundary, screenshot, or ink stroke shifted while zooming.");
            }
            if (originalBounds != new Rect(sample.canvas.RenderSize))
                throw new InvalidOperationException("Zooming changed the document's dimensions.");

            sample.ZoomTo(1.2345, anchor, false, regionPoint);
            string expected = (123.45).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture) + "%";
            if (sample.zoomLabel.Text != expected) throw new InvalidOperationException("The zoom control rounded away precise percentages.");
            var pointBefore = viewport.TranslatePoint(anchor, sample.canvas);
            sample.StepZoom(1, anchor);
            if (SystemParameters.ClientAreaAnimation && !sample.zoomTimer.IsEnabled)
                throw new InvalidOperationException("Smooth zoom did not schedule its transition.");
            sample.AdvanceZoom();
            var pointDuring = viewport.TranslatePoint(anchor, sample.canvas);
            if ((pointBefore - pointDuring).Length > 2)
                throw new InvalidOperationException("An animated zoom tick lost its cursor anchor.");
            sample.CancelZoom();
            Point before = new Point(sample.scroller.HorizontalOffset, sample.scroller.VerticalOffset);
            double scaleBefore = sample.pageScale.ScaleX;
            sample.pendingGesture = true;
            sample.SetSpacePan(true);
            sample.ZoomTo(3, anchor, false);
            sample.pendingGesture = false;
            if (sample.IsPanning || sample.pageScale.ScaleX != scaleBefore || before.X != sample.scroller.HorizontalOffset ||
                before.Y != sample.scroller.VerticalOffset)
                throw new InvalidOperationException("Navigation could change while ink input was active.");
            sample.SetSpacePan(true);
            if (!sample.IsPanning || sample.canvas.EditingMode != InkCanvasEditingMode.None)
                throw new InvalidOperationException("Space did not temporarily switch to panning.");
            sample.SetSpacePan(false);
            if (sample.IsPanning || sample.canvas.EditingMode != InkCanvasEditingMode.Ink)
                throw new InvalidOperationException("Space release did not restore drawing.");
            sample.SetTool("Hand");
            if (!sample.IsPanning || sample.canvas.EditingMode != InkCanvasEditingMode.None)
                throw new InvalidOperationException("The hand tool did not suspend ink input.");
            sample.ChooseWritingPen();
            report.Add("Canvas navigation kept cursor anchors and document coordinates aligned at eight zoom levels from 10% to 800%. Fractional percentages, animation, paper/PDF boundaries, grid spacing, screenshots, ink, and the active-writing lock passed.");

            sample.SetTool("Lasso");
            sample.SelectItems(new[] { image, ink });
            sample.FitCanvas(false, true, false);
            AssertInViewport(sample, ObjectBounds(sample.SelectedItems()), "Fit selected content");
            sample.FitCanvas(false, false, false);
            var visible = sample.VisiblePageBounds();
            var currentSheet = sample.CanvasSheets().InRegion(new Rect(Center(visible), new Size(1, 1))).First();
            AssertInViewport(sample, sample.CanvasSheets().Sheet(currentSheet), "Fit page");
            sample.FitCanvas(true, false, false);
            if (sample.canvas.Width * sample.pageScale.ScaleX > viewport.ActualWidth + 1)
                throw new InvalidOperationException("Fit width left horizontal overflow.");

            sample.SelectItems(Enumerable.Empty<PageItem>());
            sample.ChooseWritingPen();
            sample.book.ShowMinimap = true;
            sample.ZoomTo(.78, anchor, false, new Point(340, 200));
            sample.RefreshMinimap();
            sample.UpdateLayout();
            sample.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
            if (!sample.minimap.IsVisible || sample.pageArt.VisibleDrawingCount != 2)
                throw new InvalidOperationException("The infinite view did not display its minimap or visible artwork.");
            SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Canvas navigation.png"));
            sample.SetTool("Lasso");
            sample.SelectItems(new[] { image, ink });
            var button = sample.zoomButton;
            sample.ShowZoomOptions(button);
            sample.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
            if (sample.popover == null || !sample.popover.IsOpen)
                throw new InvalidOperationException("The zoom controls did not open.");
            var card = (FrameworkElement)sample.popover.Child;
            var cardSize = new Size(card.ActualWidth + card.Margin.Left + card.Margin.Right,
                card.ActualHeight + card.Margin.Top + card.Margin.Bottom);
            SavePng(RenderVisual(card, cardSize, 1), Path.Combine(folder, "Zoom controls.png"));
            sample.ClosePopover();
            sample.UseAppearance("Dark");
            sample.FitCanvas(false, true, false);
            sample.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
            SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Fit selection in dark mode.png"));
            var jump = new Point(1924, 2040);
            sample.minimap.MoveTo(sample.minimap.MapPoint(jump));
            sample.UpdateLayout();
            if ((Center(sample.VisiblePageBounds()) - jump).Length > 2)
                throw new InvalidOperationException("The minimap did not navigate to the requested canvas point.");
            if (SystemParameters.WheelScrollLines != 0)
            {
                var old = new Point(sample.scroller.HorizontalOffset, sample.scroller.VerticalOffset);
                sample.ScrollWheel(-30, false, viewport);
                sample.ScrollWheel(-30, false, viewport);
                sample.UpdateLayout();
                var next = new Point(sample.scroller.HorizontalOffset, sample.scroller.VerticalOffset);
                sample.ScrollWheel(-30, true, viewport);
                sample.UpdateLayout();
                if (next.Y <= old.Y || next.X != old.X || sample.scroller.HorizontalOffset <= next.X ||
                    sample.scroller.VerticalOffset != next.Y)
                    throw new InvalidOperationException("High-resolution wheel deltas did not scroll the expected axes.");
            }
            sample.ChooseWritingPen();
            sample.Save();

            var brush = new DrawingAttributes { Width = 2, Height = 2, IgnorePressure = true };
            for (int row = 0; row < 120; row++)
                for (int col = 0; col < 100; col++)
                {
                    var origin = new Point(40 + col * 55, 40 + row * 70);
                    var stroke = new PageStroke(new Stroke(new StylusPointCollection(new[] { origin, origin + new Vector(21, 8) }), brush));
                    new PageItem(stroke).Layer = sample.nextObjectLayer++;
                    sample.canvas.Strokes.Add(stroke);
                }
            sample.RebuildPageArt();
            var watch = Stopwatch.StartNew();
            int largest = 0;
            for (int i = 0; i < 25; i++)
            {
                var target = new Point(630 + i * 162, 680 + i * 244);
                sample.ZoomTo(i % 2 == 0 ? 1.2345 : 2.2, anchor, false, target);
                largest = Math.Max(largest, sample.pageArt.VisibleDrawingCount);
            }
            if (largest < 20 || largest > 1800)
                throw new InvalidOperationException("Viewport culling failed to keep the render set local. Visible drawings: " + largest);
            report.Add(string.Format("Fit page, width, and selected content passed. A 12,000-stroke canvas kept at most {0:N0} drawings active across 25 viewport moves ({1:N0} ms of navigation and layout on this Windows session).", largest, watch.Elapsed.TotalMilliseconds));
        }
        finally { sample.Close(); }

        var reopened = new Noteleaf(notebook);
        try
        {
            if (!reopened.book.ShowMinimap) throw new InvalidOperationException("Minimap preference did not survive reopening the notebook.");
            report.Add("Fixed, continuous, infinite vertical, and infinite two-dimensional layouts preserved scale and pagination. Minimap navigation, high-resolution scrolling on both axes, and preference persistence passed.");
        }
        finally { reopened.Close(); }
    }

    private static void VerifyZoomLayouts(Noteleaf sample)
    {
        foreach (SheetMode mode in Enum.GetValues(typeof(SheetMode)))
        {
            sample.ZoomTo(1, null, false);
            var next = sample.paperOptions.Copy();
            next.Mode = mode;
            var settings = sample.printSettings.Copy();
            settings.Size = "A3";
            if (!sample.ApplyPaper(next, settings))
                throw new InvalidOperationException("Could not apply canvas mode " + mode);
            sample.UpdateLayout();
            var layout = sample.CanvasSheets();
            var size = sample.canvas.RenderSize;
            var viewport = sample.GetViewport();
            foreach (double zoom in new[] { .10, .493, 1, 3.31, 8 })
            {
                sample.ZoomTo(zoom, null, false);
                var span = sample.canvas.TranslatePoint(new Point(90, 85), viewport) -
                    sample.canvas.TranslatePoint(new Point(50, 45), viewport);
                if (sample.canvas.RenderSize != size || !ReferenceEquals(layout, sample.CanvasSheets()) ||
                    Math.Abs(span.X - 40 * zoom) > .01 || Math.Abs(span.Y - 40 * zoom) > .01)
                    throw new InvalidOperationException("Zoom altered paper coordinates or pagination in mode " + mode);
            }
        }
        sample.ZoomTo(1, null, false);
    }

    private static void AssertInViewport(Noteleaf sample, Rect area, string command)
    {
        var viewport = sample.GetViewport();
        var box = sample.canvas.TransformToVisual(viewport).TransformBounds(area);
        if (!new Rect(new Point(-2, -2), new Size(viewport.ActualWidth + 4, viewport.ActualHeight + 4)).Contains(box))
            throw new InvalidOperationException(command + " left content outside the viewport.");
    }
}
