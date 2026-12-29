using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private static T FindPenControl<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        if (parent == null) return null;
        var control = parent as T;
        if (control != null && System.Windows.Automation.AutomationProperties.GetName(control) == name) return control;
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            var found = FindPenControl<T>(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private void PreparePenReview(string folder)
    {
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += delegate
        {
            var screen = FormsScreenBounds();
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = screen.Left / dpi.DpiScaleX;
            Top = screen.Top / dpi.DpiScaleY;
            Width = screen.Width / dpi.DpiScaleX;
            Height = screen.Height / dpi.DpiScaleY;
        };
        ContentRendered += delegate
        {
            var screens = new[] { "Ink", "Dynamics", "Advanced", "Library", "Pen types" };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(430) };
            int stage = 0;
            Action<Button> click = button => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Action<string> clickPopup = label =>
            {
                var button = FindPenControl<Button>(popover == null ? null : popover.Child, label);
                if (button == null) throw new InvalidOperationException("Could not find the pen control “" + label + "”.");
                click(button);
            };
            Action open = delegate
            {
                int view = stage % screens.Length;
                if (view == 0)
                {
                    UseAppearance(stage == 0 ? "Light" : "Dark");
                    if (stage != 0) ApplyPaperTone("Dark");
                    PenKind kind = stage == 0 ? PenKind.Fountain : PenKind.Brush;
                    ChangePen(book.Tools.Pens.FindIndex(pen => pen.Kind == kind));
                }
                if (view < 3)
                {
                    click(PenAnchor(ActivePreset));
                    if (view > 0) clickPopup(screens[view]);
                }
                else
                {
                    click(penLibraryButton);
                    if (view == 4) clickPopup("Create a pen preset");
                }
                if (popover == null || !popover.IsOpen) throw new InvalidOperationException("The " + screens[view] + " popup did not open.");
            };
            timer.Tick += delegate
            {
                timer.Stop();
                string name = (stage < screens.Length ? "Light " : "Dark ") + screens[stage % screens.Length];
                SavePng(CaptureMonitor(), Path.Combine(folder, name + ".png"));
                ClosePopover();
                stage++;
                if (stage == screens.Length || stage == screens.Length * 2)
                {
                    verificationPreviewFolder = Path.Combine(folder, stage == screens.Length ? "Light color dialog" : "Dark color dialog");
                    Directory.CreateDirectory(verificationPreviewFolder);
                    click(PenAnchor(ActivePreset));
                    clickPopup("Custom color…");
                    if (popover == null || !popover.IsOpen) throw new InvalidOperationException("The pen popup did not reopen after closing the color picker.");
                    ClosePopover();
                    verificationPreviewFolder = null;
                }
                if (stage == screens.Length * 2) { Close(); return; }
                open();
                timer.Start();
            };
            open();
            timer.Start();
        };
    }

    private void VerifyPens(string path, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(path), "pen-verification");
        Directory.CreateDirectory(folder);
        var swatches = new HashSet<string>();
        foreach (var kind in PenStyles.Types)
        {
            var pen = PenStyles.Create(kind);
            var stroke = PenSample(pen, "White");
            var attributes = stroke.DrawingAttributes;
            var geometry = stroke.GetGeometry();
            if (geometry.Bounds.IsEmpty || (attributes.IgnorePressure == pen.Pressure) ||
                !Near(attributes.Height / attributes.Width, pen.NibAspect) || attributes.Color.A != PenStyles.ColorOf(pen).A)
                throw new InvalidOperationException("The selectable pen type did not reach the renderer: " + kind);
            var normalized = PenStyles.Create(kind);
            normalized.Width = 10;
            normalized.Color = "#000000";
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, 332, 66));
                PenSample(normalized, "White").Draw(drawing);
            }
            byte[] png = PngBytes(RenderVisual(visual, new Size(332, 66), 2));
            if (!swatches.Add(Convert.ToBase64String(png)))
                throw new InvalidOperationException("Different pen types rendered identically at the same width and color: " + kind);
            File.WriteAllBytes(Path.Combine(folder, PenStyles.Name(kind) + ".png"), png);
        }
        var fountain = PenStyles.Create(PenKind.Fountain);
        var original = PenSample(fountain, "White");
        fountain.NibAngle = 0;
        fountain.NibAspect = .8;
        fountain.Chisel = true;
        fountain.Response.PressureY = .79;
        fountain.Response.Smoothing = .82;
        fountain.Response.Stabilization = .43;
        var adjusted = PenSample(fountain, "White");
        if (original.GetBounds() == adjusted.GetBounds() || adjusted.DrawingAttributes.StylusTip != StylusTip.Rectangle ||
            original.StylusPoints.SequenceEqual(adjusted.StylusPoints))
            throw new InvalidOperationException("Advanced nib and dynamics controls did not change stroke geometry.");
        report.Add("All seven pen types produced distinct real stroke samples at the same color and width. Nib shape, aspect, angle, pressure, smoothing, and stabilization reached the ink engine.");

        string data = Path.Combine(folder, "pen-notebook.xml");
        var sample = new Noteleaf(data);
        try
        {
            fountain.Name = "Custom fountain";
            fountain.Width = 7.25;
            fountain.Opacity = .5;
            fountain.Color = "#000000";
            fountain.Response.InputMinimum = .16;
            fountain.Response.InputMaximum = .89;
            fountain.Response.OutputMinimum = .21;
            fountain.Response.OutputMaximum = .83;
            fountain.Response.Taper = .52;
            var pen = sample.InsertPen(fountain.Name, fountain);
            var copy = sample.InsertPen("Fountain copy", pen);
            if (pen.Response == copy.Response || !Near(copy.Response.Stabilization, .43) || !Near(copy.Opacity, .5) ||
                !Near(copy.NibAspect, .8) || !Near(copy.Width, 7.25)) throw new InvalidOperationException("Duplicating omitted ink settings or shared mutable state.");
            copy.Response.Smoothing = .1;
            if (!Near(pen.Response.Smoothing, .82)) throw new InvalidOperationException("Changing the duplicate changed the original preset.");
            sample.ChangePen(sample.book.Tools.Pens.IndexOf(pen));
            sample.SetFavorite(copy);
            if (sample.penButtons.ContainsKey(copy) || !sample.penButtons.ContainsKey(pen)) throw new InvalidOperationException("Favorites did not control toolbar access.");
            int start = sample.book.Tools.Pens.IndexOf(pen);
            sample.MovePen(pen, -1);
            if (sample.book.Tools.Pens.IndexOf(pen) != start - 1 || sample.ActivePreset != pen)
                throw new InvalidOperationException("Reordering changed the active preset or missed the requested position.");
            sample.RemovePen(copy);
            if (sample.book.Tools.Pens.Contains(copy) || sample.ActivePreset != pen) throw new InvalidOperationException("Removing a duplicate disturbed the active pen.");

            sample.ApplyPaperTone("White");
            var stroke = new Stroke(new StylusPointCollection(new[] { new StylusPoint(106, 465), new StylusPoint(238, 465) }),
                PenStyles.Attributes(pen, sample.paperTone));
            sample.canvas.Strokes.Add(stroke);
            sample.Commit(stroke);
            var pixels = new byte[4];
            var preview = sample.CaptureArea(new Rect(130, 460, 50, 10), 1, showGrid: false);
            preview.CopyPixels(new Int32Rect(10, 5, 1, 1), pixels, 4, 0);
            if (pixels[0] < 118 || pixels[0] > 138 || pixels[3] != 255)
                throw new InvalidOperationException("50% opacity did not blend correctly in the actual note capture: " + pixels[0]);
            sample.ApplyPaperTone("Dark");
            if (PenStyles.Attributes(pen, "Dark").Color.A != 128 || sample.PrepareExport().Ink[0].Color.A != 128)
                throw new InvalidOperationException("Dark paper discarded pen opacity.");
            sample.ApplyPaperTone("White");
            sample.Commit();
            var export = sample.PrepareExport();
            var layout = sample.CanvasSheets();
            var file = Path.Combine(folder, "Translucent ink.pdf");
            NotebookFiles.Write(file, null, stream => PdfExport.Write(stream, export, layout, 0, 0, false));
            var pdf = Encoding.ASCII.GetString(File.ReadAllBytes(file));
            if (!pdf.Contains("/InkAlpha128") || !pdf.Contains("/ca 0.501961"))
                throw new InvalidOperationException("PDF vector export lost the stored stroke opacity.");
            if (!sample.Save()) throw new IOException("Could not save the edited pen preset.");
        }
        finally { sample.Close(); }

        var reopened = new Noteleaf(data);
        try
        {
            var restored = reopened.ActivePreset;
            if (restored.Name != fountain.Name || restored.Kind != PenKind.Fountain || !restored.Favorite || !restored.Chisel || !restored.Pressure ||
                !Near(restored.NibAspect, .8) || !Near(restored.Width, 7.25) || !Near(restored.Opacity, .5) || restored.Color != "#000000" ||
                !Near(restored.Response.Stabilization, .43) || !Near(restored.Response.Smoothing, .82) || !Near(restored.Response.Taper, .52) ||
                !Near(restored.Response.InputMinimum, .16) || !Near(restored.Response.InputMaximum, .89) ||
                !Near(restored.Response.OutputMinimum, .21) || !Near(restored.Response.OutputMaximum, .83) ||
                reopened.canvas.Strokes[0].DrawingAttributes.Color.A != 128)
                throw new InvalidOperationException("Reopening changed pen settings or the opacity of already drawn strokes.");
        }
        finally { reopened.Close(); RefreshAppearance(ResolveDark()); }

        var legacy = new InkOptions { Marker = new PenPreset { Width = 14, Chisel = true, Pressure = false, Color = "#E9BB43" } };
        legacy.Pens.Add(new PenPreset { Name = "My broad pen", Width = 6, Chisel = true });
        legacy.FillPresets();
        legacy.FillPresets();
        if (legacy.Pens.Count != 2 || legacy.Pens[0].Name != "My broad pen" || !Near(legacy.Pens[0].NibAngle, -30) ||
            legacy.Pens[1].Kind != PenKind.Highlighter || !Near(legacy.Pens[1].Opacity, .5))
            throw new InvalidOperationException("Legacy toolbar pens or the highlighter did not migrate cleanly.");
        report.Add("Preset creation, duplication, favorites, reordering, deletion, reload, legacy migration, ISF alpha, dark and light paper, and PDF opacity passed.");
    }
}
