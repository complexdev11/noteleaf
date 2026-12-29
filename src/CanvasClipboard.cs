using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

public sealed class CapturePreferences
{
    public int Resolution { get; set; }
    public bool PaperPattern { get; set; }
    public bool PageGuides { get; set; }
    public string VisibleShortcut { get; set; }
    public string PageShortcut { get; set; }

    public CapturePreferences()
    {
        Resolution = 192;
        PaperPattern = true;
        VisibleShortcut = "Ctrl+Shift+C";
        PageShortcut = "Ctrl+Shift+Alt+C";
    }

    internal CapturePreferences Copy() { return (CapturePreferences)MemberwiseClone(); }
}

internal sealed class CanvasCapture
{
    internal const int MaxSide = 8192;
    internal const int MaxPixels = 20000000;
    internal readonly Rect Region;
    internal readonly Size Pixels;
    internal readonly double Scale;
    internal readonly bool Reduced;
    internal bool FineDetailsOmitted { get; private set; }
    private readonly Drawing[] artwork;
    private readonly SheetLayout layout;
    private readonly PagePrintSettings print;
    private readonly DocumentPaper paper;
    private readonly CapturePreferences settings;
    private readonly double zoom;

    internal CanvasCapture(Rect region, Drawing[] artwork, SheetLayout layout, PagePrintSettings print,
        DocumentPaper paper, CapturePreferences settings, double zoom, bool visible)
    {
        Region = region;
        this.artwork = artwork;
        this.layout = layout;
        this.print = print;
        this.paper = paper;
        this.settings = settings;
        this.zoom = visible ? zoom : 1;
        double requested = Math.Max(96, Math.Min(600, settings.Resolution)) / 96.0 * (visible ? Math.Max(1, zoom) : 1);
        double scale = Math.Min(requested, Math.Min(MaxSide / Math.Max(region.Width, region.Height),
            Math.Sqrt(MaxPixels / region.Width / region.Height)));
        double w = Math.Max(1, Math.Min(MaxSide, Math.Ceiling(region.Width * scale)));
        double h = Math.Max(1, Math.Min(MaxSide, Math.Ceiling(region.Height * scale)));
        if (w * h > MaxPixels)
        {
            scale *= Math.Sqrt((MaxPixels - MaxSide * 2.0) / (w * h));
            w = Math.Max(1, Math.Ceiling(region.Width * scale));
            h = Math.Max(1, Math.Ceiling(region.Height * scale));
        }
        Scale = scale;
        Pixels = new Size(w, h);
        Reduced = scale < requested - .00001;
    }

    internal BitmapSource Render()
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            var background = PaperAppearance.Background(paper.Color);
            var brush = new SolidColorBrush(background);
            draw.DrawRectangle(brush, null, new Rect(new Size(Pixels.Width / Scale, Pixels.Height / Scale)));
            draw.PushTransform(new TranslateTransform(-Region.X, -Region.Y));
            draw.PushClip(new RectangleGeometry(Region));
            bool patterned = settings.PaperPattern && paper.Template != "Blank" && paper.Opacity > 0;
            // Extremely zoomed-out or tall notes can have more grid marks than
            // pixels. Skip those unresolved marks as a group to keep capture bounded.
            int[] sheets = patterned || settings.PageGuides ? layout.InRegion(Region).Take(2501).ToArray() : new int[0];
            double step = Math.Max(8, paper.Spacing);
            double marks = paper.Template == "Dot grid" ? Region.Width / step * (Region.Height / step) :
                (Region.Width + Region.Height) / step * Math.Max(1, Math.Sqrt(sheets.Length));
            if (patterned && Scale * step >= 1.5 && marks <= 350000 && sheets.Length <= 2500)
            {
                foreach (int index in sheets) PaperRenderer.DrawSheet(draw, paper, layout.Sheet(index), Region);
            }
            else if (patterned) FineDetailsOmitted = true;
            foreach (var drawing in artwork) draw.DrawDrawing(drawing);
            if (settings.PageGuides && sheets.Length <= 2500)
            {
                print.Guides = true;
                PaperRenderer.DrawGuides(draw, Region, layout, print, background, zoom);
            }
            else if (settings.PageGuides && sheets.Length > 2500) FineDetailsOmitted = true;
            draw.Pop();
            draw.Pop();
        }
        var result = new RenderTargetBitmap((int)Pixels.Width, (int)Pixels.Height, Scale * 96, Scale * 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}

internal sealed partial class Noteleaf
{
    private const string VisibleCaptureIcon = "M3,9 L3,4 L8,4 M16,4 L21,4 L21,9 M21,15 L21,20 L16,20 M8,20 L3,20 L3,15 M8,9 L16,9 L16,15 L8,15 Z";
    private const string PageCaptureIcon = "M6,3 L14,3 L19,8 L19,21 L6,21 Z M14,3 L14,8 L19,8 M9,12 L16,12 M9,16 L16,16";
    private Button visibleCaptureButton, pageCaptureButton;
    private Border clipboardNotice;
    private TextBlock clipboardNoticeText;
    private DispatcherTimer clipboardNoticeTimer;
    private bool captureWorking, captureWindowClosed;

    private static KeyGesture ReadCaptureShortcut(string value)
    {
        try { return (KeyGesture)new KeyGestureConverter().ConvertFromInvariantString(value ?? ""); }
        catch (NotSupportedException) { return null; }
        catch (ArgumentException) { return null; }
        catch (FormatException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    private static bool IsCaptureShortcutAvailable(KeyGesture shortcut)
    {
        if (shortcut == null || (shortcut.Modifiers & ModifierKeys.Control) == 0 ||
            (shortcut.Modifiers & ModifierKeys.Windows) != 0) return false;
        Key key = shortcut.Key;
        if (!(key >= Key.A && key <= Key.Z) && !(key >= Key.D0 && key <= Key.D9) &&
            !(key >= Key.F1 && key <= Key.F12)) return false;
        // Ctrl alone is reserved for common editing, tab, or navigation commands.
        if (shortcut.Modifiers == ModifierKeys.Control)
            return key >= Key.F1 && key <= Key.F12;
        if (key == Key.S && (shortcut.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) ||
            shortcut.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt))) return false;
        if (key == Key.Z && shortcut.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) return false;
        return !(key == Key.F4 && (shortcut.Modifiers & ModifierKeys.Alt) != 0);
    }

    private static bool SameCaptureShortcut(KeyGesture first, KeyGesture second)
    {
        return first != null && second != null && first.Key == second.Key && first.Modifiers == second.Modifiers;
    }

    private bool TryCaptureShortcut(KeyEventArgs e, ModifierKeys modifiers)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return false;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        var visible = ReadCaptureShortcut(book.Capture.VisibleShortcut);
        var page = ReadCaptureShortcut(book.Capture.PageShortcut);
        bool whole = page != null && page.Key == key && page.Modifiers == modifiers;
        if (!whole && (visible == null || visible.Key != key || visible.Modifiers != modifiers)) return false;
        if (!e.IsRepeat) CopyCanvas(whole);
        return true;
    }

    private void UpdateCaptureTooltips()
    {
        visibleCaptureButton.ToolTip = "Copy visible canvas" + Environment.NewLine + book.Capture.VisibleShortcut;
        pageCaptureButton.ToolTip = "Copy entire page" + Environment.NewLine + book.Capture.PageShortcut;
    }

    private void BuildClipboardNotice()
    {
        captureFlash = new Border { Background = Brushes.White, Opacity = 0, IsHitTestVisible = false };
        Panel.SetZIndex(captureFlash, 1);
        Place(workspace, captureFlash, 2);
        clipboardNoticeText = Label("", 13, Ink, FontWeights.SemiBold);
        clipboardNoticeDetail = Label("", 11, Muted, FontWeights.Normal, new Thickness(0, 2, 0, 0));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(clipboardNoticeText);
        words.Children.Add(clipboardNoticeDetail);
        clipboardThumbnail = new Border { Width = 62, Height = 44, CornerRadius = new CornerRadius(7), BorderBrush = Line,
            BorderThickness = new Thickness(1), Margin = new Thickness(-5, 0, 11, 0) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(clipboardThumbnail);
        row.Children.Add(words);
        clipboardNotice = new Border { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
            Padding = new Thickness(13, 8, 15, 8), CornerRadius = new CornerRadius(Ui.RadiusPanel), Child = row, Effect = Elevation(2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false, Margin = new Thickness(0, 0, 0, 15), Visibility = Visibility.Collapsed };
        Panel.SetZIndex(clipboardNotice, 4);
        Place(workspace, clipboardNotice, 2);
        clipboardNoticeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        clipboardNoticeTimer.Tick += delegate
        {
            clipboardNoticeTimer.Stop();
            Animate(clipboardNotice, UIElement.OpacityProperty, 1, 0, 180, null, delegate
            {
                if (!clipboardNoticeTimer.IsEnabled) clipboardNotice.Visibility = Visibility.Collapsed;
            });
        };
        Closed += delegate { captureWindowClosed = true; clipboardNoticeTimer.Stop(); };
    }

    private Border captureFlash, clipboardThumbnail;
    private TextBlock clipboardNoticeDetail;

    // Keep a small copy so the notice does not hold a full-resolution capture in memory.
    private static BitmapSource CaptureThumbnail(BitmapSource source)
    {
        double scale = Math.Min(1, Math.Max(124.0 / source.PixelWidth, 88.0 / source.PixelHeight));
        var small = new WriteableBitmap(new TransformedBitmap(source, new ScaleTransform(scale, scale)));
        small.Freeze();
        return small;
    }

    private void ShowClipboardNotice(string message, string detail = null, BitmapSource thumbnail = null)
    {
        clipboardNoticeText.Text = message;
        clipboardNoticeDetail.Text = detail ?? "";
        clipboardNoticeDetail.Visibility = detail == null ? Visibility.Collapsed : Visibility.Visible;
        clipboardThumbnail.Visibility = thumbnail == null ? Visibility.Collapsed : Visibility.Visible;
        clipboardThumbnail.Background = thumbnail == null ? null : new ImageBrush(thumbnail)
            { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
        clipboardNotice.Visibility = Visibility.Visible;
        if (thumbnail != null) Animate(captureFlash, UIElement.OpacityProperty, .42, 0, 260);
        Reveal(clipboardNotice, 22, 160, Snap);
        clipboardNoticeTimer.Stop();
        clipboardNoticeTimer.Start();
        SetStatus(detail == null ? message : message + " \u00B7 " + detail);
    }

    private CanvasCapture PlanCanvasCapture(bool entire)
    {
        var area = new Rect(canvas.RenderSize);
        var layout = CanvasSheets();
        if (!entire) area = VisiblePageBounds();
        else if (IsInfinitePaper)
        {
            var occupied = Rect.Intersect(pageArt.OccupiedBounds, area);
            if (occupied.IsEmpty) area.Intersect(layout.Sheet(0));
            else
            {
                occupied.Inflate(24, 24);
                area.Intersect(occupied);
            }
        }
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
            throw new InvalidOperationException("Scroll to a visible part of the page.");
        return new CanvasCapture(area, pageArt.Snapshot(area), layout, printSettings.Copy(),
            paperOptions.Copy(), book.Capture.Copy(), pageScale.ScaleX, !entire);
    }

    private async void CopyCanvas(bool entire)
    {
        if (captureWorking || current == null) return;
        if (canvas.IsMouseCaptureWithin || canvas.IsStylusCaptureWithin)
        {
            ShowClipboardNotice("Finish writing before copying the canvas.");
            return;
        }
        captureWorking = true;
        visibleCaptureButton.IsEnabled = pageCaptureButton.IsEnabled = false;
        try
        {
            FinishGesture();
            var capture = PlanCanvasCapture(entire);
            var owner = new WindowInteropHelper(this).Handle;
            BitmapSource thumbnail = null;
            await ExportSurfaces.OnExportThread(() =>
            {
                var bitmap = capture.Render();
                ScreenshotClipboard.Publish(owner, bitmap, PngBytes(bitmap));
                thumbnail = CaptureThumbnail(bitmap);
            });
            if (!captureWindowClosed)
            {
                string detail = capture.Reduced ? string.Format(CultureInfo.CurrentCulture,
                    "Sized to {0:N0} × {1:N0} px.", capture.Pixels.Width, capture.Pixels.Height) : "Press Ctrl+V to paste.";
                if (capture.FineDetailsOmitted) detail += " Fine paper details were simplified.";
                ShowClipboardNotice(entire ? "Entire page copied" : "Visible canvas copied", detail, thumbnail);
            }
        }
        catch (Exception error)
        {
            if (!captureWindowClosed) ShowClipboardNotice("Could not copy the canvas.", error.Message);
        }
        finally
        {
            captureWorking = false;
            if (!captureWindowClosed) visibleCaptureButton.IsEnabled = pageCaptureButton.IsEnabled = true;
        }
    }

    private void ShowCaptureSettings() { ShowSettings("Screenshots and export"); }
}
