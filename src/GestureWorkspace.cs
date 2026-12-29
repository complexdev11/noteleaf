using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private static readonly EraserMode[] EraserModes = { EraserMode.Whole, EraserMode.Partial, EraserMode.Precision, EraserMode.Highlighter };
    private readonly List<Point> holdPath = new List<Point>();
    private DispatcherTimer holdTimer;
    private Point holdAnchor;
    private Point[] holdPreview;
    private string holdKind;
    private int holdGeneration;
    private bool holdTracking;
    private bool refreshErasedInk;
    private Point? eraserPointer;

    private GestureSettings Gestures { get { return book.Tools.Gestures; } }
    private bool IsPointEraser { get { return Gestures.Eraser == EraserMode.Partial || Gestures.Eraser == EraserMode.Precision; } }
    private double EffectiveEraserSize { get { return EraserDiameter(book.Tools.EraserSize, Gestures.Eraser); } }

    internal static double EraserDiameter(int size, EraserMode mode)
    {
        size = Math.Max(2, Math.Min(72, size));
        return mode == EraserMode.Precision ? Math.Max(1.5, size * .32) : size;
    }

    internal static string EraserModeLabel(EraserMode mode)
    {
        switch (mode)
        {
            case EraserMode.Partial: return "Partial stroke";
            case EraserMode.Precision: return "Precision eraser";
            case EraserMode.Highlighter: return "Highlighter only";
            default: return "Whole stroke";
        }
    }

    private void ChangeEraserMode(EraserMode mode)
    {
        Gestures.Eraser = mode;
        book.Tools.PointEraser = IsPointEraser;
        SetTool("Eraser");
        ScheduleSave();
    }

    private void ShowEraserDetails(Button anchor)
    {
        SetTool("Eraser");
        var panel = PopoverPanel("Eraser", 296);
        var sample = new EraserSample(this) { Height = 84 };
        panel.Children.Add(new Border { Background = Well, CornerRadius = new CornerRadius(Ui.RadiusControl), Child = sample, Margin = new Thickness(2, 0, 2, 6) });
        var modes = new UniformGrid { Columns = 4 };
        panel.Children.Add(modes);
        var tiles = new List<Button>();
        foreach (var item in EraserModes)
        {
            var mode = item;
            string[] names = { "Whole", "Partial", "Precision", "Highlighter" };
            var tile = PreviewTile(new EraserSample(this, mode) { Width = 58, Height = 32 }, names[Array.IndexOf(EraserModes, mode)], mode == Gestures.Eraser, null);
            System.Windows.Automation.AutomationProperties.SetName(tile, EraserModeLabel(mode));
            tile.Height = 62;
            tile.Margin = new Thickness(1);
            tile.Click += delegate
            {
                ChangeEraserMode(mode);
                foreach (var other in tiles) other.Background = other == tile ? AccentLight : Brushes.Transparent;
                sample.InvalidateVisual();
            };
            tiles.Add(tile);
            modes.Children.Add(tile);
        }
        var options = new StackPanel { Margin = new Thickness(8, 0, 8, 8) };
        PaperSlider(options, "Eraser size", 2, 72, book.Tools.EraserSize, 1, " px", value =>
        {
            ChangeInk(delegate { book.Tools.EraserSize = (int)value; });
            sample.InvalidateVisual();
            foreach (var tile in tiles) ((UIElement)((StackPanel)tile.Content).Children[0]).InvalidateVisual();
        });
        var returnToPen = Check(options, "Return to the pen after erasing", Gestures.ReturnToPen);
        returnToPen.Click += delegate { Gestures.ReturnToPen = returnToPen.IsChecked == true; ScheduleSave(); };
        panel.Children.Add(options);
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Scribble to erase…", GestureIcon, delegate { ShowSettings("Gestures"); }));
        ShowPopover(anchor, panel);
    }

    private void ShowGestureSettings() { ShowSettings("Gestures"); }

    private void SetupGestureInput()
    {
        holdTimer = new DispatcherTimer(DispatcherPriority.Background);
        holdTimer.Tick += delegate
        {
            holdTimer.Stop();
            if (holdTracking && GestureRecognition.Recognize(holdPath, Gestures.HoldLines, Gestures.HoldShapes, out holdKind, out holdPreview))
                RefreshSelection();
        };
        canvas.StrokeErasing += delegate(object sender, InkCanvasStrokeErasingEventArgs e)
        {
            if (!CanErase(e.Stroke, Gestures.Eraser)) e.Cancel = true;
        };
        canvas.StrokeErased += delegate
        {
            pendingGesture = true;
            if (refreshErasedInk) return;
            refreshErasedInk = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
            {
                refreshErasedInk = false;
                if (pendingGesture) pageArt.ReconcileErasure(PageItems(), paperTone);
            }));
        };
        canvas.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.StylusDevice == null && !book.Tools.Handwriting.PenOnly) BeginHold(e.GetPosition(canvas));
        }), true);
        canvas.AddHandler(PreviewMouseMoveEvent, new MouseEventHandler(delegate(object sender, MouseEventArgs e)
        {
            var point = e.GetPosition(canvas);
            if (e.StylusDevice == null && e.LeftButton == MouseButtonState.Pressed) TrackHold(point);
            if (canvas.ActiveEditingMode == InkCanvasEditingMode.EraseByPoint || canvas.ActiveEditingMode == InkCanvasEditingMode.EraseByStroke)
            {
                eraserPointer = point;
                selectionSurface.InvalidateVisual();
            }
            else if (eraserPointer.HasValue) ClearEraserPointer();
        }), true);
        canvas.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e)
        { if (e.StylusDevice == null) EndHold(); }), true);
        canvas.AddHandler(Stylus.PreviewStylusDownEvent, new StylusDownEventHandler(delegate(object sender, StylusDownEventArgs e)
        { if (!e.Inverted && e.StylusDevice.TabletDevice.Type == TabletDeviceType.Stylus) BeginHold(e.GetPosition(canvas)); }), true);
        canvas.AddHandler(Stylus.PreviewStylusMoveEvent, new StylusEventHandler(delegate(object sender, StylusEventArgs e)
        {
            if (!holdTracking) return;
            foreach (var packet in e.GetStylusPoints(canvas)) TrackHold(new Point(packet.X, packet.Y));
        }), true);
        canvas.AddHandler(Stylus.PreviewStylusUpEvent, new StylusEventHandler(delegate { EndHold(); }), true);
        canvas.LostStylusCapture += delegate { EndHold(); };
        canvas.LostMouseCapture += delegate { EndHold(); };
        canvas.MouseLeave += delegate { ClearEraserPointer(); };
        Deactivated += delegate { ResetHold(); ClearEraserPointer(); };
    }

    private static bool CanErase(Stroke stroke, EraserMode mode)
    {
        var item = new PageItem(stroke);
        return !item.Locked && (mode != EraserMode.Highlighter || item.Kind == ObjectFilter.Highlight);
    }

    private void ClearEraserPointer()
    {
        eraserPointer = null;
        if (selectionSurface != null) selectionSurface.InvalidateVisual();
    }

    private void BeginHold(Point point)
    {
        if (tool != "Pen" || IsPanning || imageMoveMode || RingOpen || quickDrag != QuickDrag.None || (!Gestures.HoldLines && !Gestures.HoldShapes)) return;
        ResetHold();
        holdTracking = true;
        holdAnchor = point;
        holdPath.Add(point);
    }

    private void TrackHold(Point point)
    {
        if (!holdTracking) return;
        if ((point - holdPath.Last()).Length >= 1.1) holdPath.Add(point);
        double tolerance = Math.Max(1.5, Math.Min(7, 3.2 / pageScale.ScaleX));
        if ((point - holdAnchor).Length <= tolerance) return;
        holdAnchor = point;
        if (holdPreview != null) { holdPreview = null; holdKind = null; RefreshSelection(); }
        holdTimer.Stop();
        holdTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(300, Math.Min(1100, Gestures.HoldMilliseconds)));
        holdTimer.Start();
    }

    private void EndHold()
    {
        if (!holdTracking) return;
        holdTimer.Stop();
        int ended = holdGeneration;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        { if (holdGeneration == ended) ResetHold(); }));
    }

    private void ResetHold()
    {
        holdGeneration++;
        holdTracking = false;
        if (holdTimer != null) holdTimer.Stop();
        holdPath.Clear();
        if (holdPreview != null)
        {
            holdPreview = null;
            holdKind = null;
            RefreshSelection();
        }
    }

    private void CollectPageStroke(object sender, InkCanvasStrokeCollectedEventArgs e)
    {
        var source = e.Stroke;
        if (PaperAppearance.IsDark(PaperAppearance.Background(paperTone)))
            source.DrawingAttributes.Color = PenStyles.OriginalColor(source.DrawingAttributes);
        bool erased = false;
        string recognized = null;
        if (TakeShiftLine(source)) { }
        else if (tool == "Pen" && holdPreview != null)
        {
            recognized = holdKind;
            source.StylusPoints = new StylusPointCollection(holdPreview);
            source.DrawingAttributes.IgnorePressure = true;
        }
        else if (tool == "Pen" && book.Tools.Scribble && canvas.LastCollectedSampleCount >= 12 && !PenStyles.IsHighlighter(source.DrawingAttributes))
            erased = ApplyScribble(source);
        ResetHold();
        var appended = erased ? null : ReplaceWithPageStroke(source, recognized);
        Commit(!pendingGesture ? appended : null);
        pendingGesture = false;
    }

    private bool ApplyScribble(Stroke gesture)
    {
        var trail = gesture.StylusPoints.Select(point => new Point(point.X, point.Y)).ToArray();
        var candidates = canvas.Strokes.Where(stroke => stroke != gesture && stroke != shapePreview)
            .Where(stroke => { var item = new PageItem(stroke); return !item.Locked && item.Kind != ObjectFilter.Shape; });
        var erased = GestureRecognition.ScribbleTargets(trail, candidates, Gestures.ScribbleSensitivity);
        if (erased.Count == 0) return false;        canvas.Strokes.Remove(gesture);
        foreach (var stroke in erased) canvas.Strokes.Remove(stroke);
        return true;
    }
}
