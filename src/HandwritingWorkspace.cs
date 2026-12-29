using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private void ShowHandwriting() { ShowHandwritingPanel(false); }

    private void ShowHandwritingPanel(bool showStroke)
    {
        var instrument = ActivePreset;
        var pending = instrument.Response.Copy();
        pending.PenOnly = book.Tools.Handwriting.PenOnly;
        var saved = book.Tools.HandwritingPresets.Where(item => item.Settings != null && !string.IsNullOrWhiteSpace(item.Name))
            .Select(item => item.Copy()).ToList();
        Func<string[]> presetNames = () => HandwritingSettings.Profiles.Concat(saved.Select(item => item.Name)).ToArray();
        var custom = book.Tools.CustomHandwriting == null ? pending.Copy() : book.Tools.CustomHandwriting.Copy();
        if (pending.Profile == "Custom") custom = pending.Copy();
        custom.Profile = "Custom";
        var pad = new StudyInkCanvas { Background = MakePaper("Ruled", paperTone), EditingMode = InkCanvasEditingMode.Ink,
            ClipToBounds = true, DefaultDrawingAttributes = PenStyles.Attributes(instrument, paperTone), ObservePackets = true };
        var root = new Grid { Margin = new Thickness(19, 16, 19, 14) };
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(354) });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var window = ToolWindow("Handwriting and tablet", root, 1055, 755);

        var left = new DockPanel { Margin = new Thickness(0, 0, 13, 0) };
        root.Children.Add(left);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
        var clear = DockButton(TrashIcon, "Clear test pad", delegate { pad.Strokes.Clear(); });
        DockPanel.SetDock(clear, Dock.Right);
        header.Children.Add(clear);
        RoundCorners(pad, Ui.RadiusCard);
        header.Children.Add(Label("Handwriting test area", Ui.Title, Ink, FontWeights.SemiBold));
        DockPanel.SetDock(header, Dock.Top);
        left.Children.Add(header);
        var monitor = new StackPanel { Margin = new Thickness(11, 9, 11, 9) };
        var deviceLine = Label("Tablet diagnostics", 13, Ink, FontWeights.SemiBold);
        var pressureLine = Label("Write in the test area to read pen pressure and input.", 12, Muted);
        var packetLine = Label("", 12, Muted);
        var propertyLine = Label("", 12, Muted);
        foreach (var row in new[] { deviceLine, pressureLine, packetLine, propertyLine })
        {
            row.TextWrapping = TextWrapping.Wrap;
            monitor.Children.Add(row);
        }
        var monitorFrame = PaperCard(White, monitor);
        monitorFrame.Margin = new Thickness(0, 9, 0, 0);
        DockPanel.SetDock(monitorFrame, Dock.Bottom);
        left.Children.Add(monitorFrame);
        left.Children.Add(PaperCard(Line, pad));
        pad.Loaded += delegate
        {
            pad.RefreshDevices();
            var tablets = Tablet.TabletDevices.Cast<TabletDevice>().Where(device => device.Type == TabletDeviceType.Stylus).ToArray();
            if (tablets.Length > 0) propertyLine.Text = "Detected · " + string.Join(", ", tablets.Select(device => device.Name));
        };

        var options = new DockPanel { Margin = new Thickness(13, 9, 13, 10) };
        var card = PaperCard(White, options);
        Grid.SetColumn(card, 1);
        root.Children.Add(card);
        var presetRow = new StackPanel();
        DockPanel.SetDock(presetRow, Dock.Top);
        options.Children.Add(presetRow);
        int selected = Array.IndexOf(presetNames(), pending.Profile);
        if (selected < 0) { selected = 4; pending.Profile = "Custom"; }
        var preset = Choices(presetRow, "Handwriting preset", presetNames(), selected);
        var description = Label("", 12, Muted, FontWeights.Normal, new Thickness(0, 5, 0, 9));
        description.TextWrapping = TextWrapping.Wrap;
        presetRow.Children.Add(description);
        var presetActions = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 9) };
        presetRow.Children.Add(presetActions);
        var savePreset = ReviewAction(presetActions, "Save preset…", false);
        var removePreset = ReviewAction(presetActions, "Remove preset", false);
        savePreset.Margin = new Thickness(0, 0, 4, 0);
        removePreset.Margin = new Thickness(4, 0, 0, 0);
        savePreset.Height = removePreset.Height = 29;
        savePreset.Background = removePreset.Background = ButtonFill;

        var pressurePanel = new StackPanel { Margin = new Thickness(0, 0, 5, 3) };
        var strokePanel = new StackPanel { Margin = pressurePanel.Margin };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        options.Children.Add(scroll);
        Action<bool> selectTab = stroke =>
        {
            scroll.Content = stroke ? strokePanel : pressurePanel;
            scroll.ScrollToTop();
        };
        var tabs = new Segmented("Handwriting settings", new[] { "Pressure", "Stroke" }, 0, choice => selectTab(choice == 1)) { Margin = new Thickness(0, 6, 0, 6) };
        DockPanel.SetDock(tabs, Dock.Top);
        options.Children.Insert(options.Children.IndexOf(scroll), tabs);

        var graph = new PressureEditor { Height = 168, Focusable = true, Margin = new Thickness(0, 3, 0, 3) };
        System.Windows.Automation.AutomationProperties.SetName(graph, "Pressure curve. Drag the control point or use the arrow keys.");
        Field(pressurePanel, "Pressure response");
        pressurePanel.Children.Add(PaperCard(Side, graph));
        var graphReadout = Label("", 11, Muted, FontWeights.Normal, new Thickness(0, 5, 0, 3));
        pressurePanel.Children.Add(graphReadout);
        var calibration = Label("Calibrate light contact and firm pressure to the range your tablet reports.", 12, Muted);
        calibration.TextWrapping = TextWrapping.Wrap;
        pressurePanel.Children.Add(calibration);
        var smoothing = Check(strokePanel, "Smooth strokes for " + instrument.Name, instrument.Smooth);
        var penOnly = Check(strokePanel, "Pen-only handwriting", pending.PenOnly);
        var strokeHelp = Label("Smoothing eases curves. Stabilization reduces hand jitter. Taper softens the ends of pressure-sensitive strokes.",
            12, Muted, FontWeights.Normal, new Thickness(0, 10, 0, 0));
        strokeHelp.TextWrapping = TextWrapping.Wrap;
        strokePanel.Children.Add(strokeHelp);

        bool syncing = false;
        var sliders = new List<Slider>();
        var sliderValues = new List<Func<double>>();
        Action refresh = delegate
        {
            pad.Configure(pending, smoothing.IsChecked == true);
            var response = new InkResponse(pending, true);
            graph.Response = response;
            graph.InvalidateVisual();
            graphReadout.Text = string.Format("Curve point · {0:P0} input → {1:P0} output", graph.RawPivot, graph.OutputPivot);
            string[] descriptions = { "Balanced response for everyday handwriting.", "Minimal correction for small marks and sharp corners.",
                "More smoothing and steadier curves for flowing handwriting.", "A narrower pressure range for consistent symbols and diagrams.",
                "Your saved pressure curve and stroke settings." };
            int index = preset.SelectedIndex;
            description.Text = index < 0 ? "" : index < descriptions.Length ? descriptions[index] : "Saved pressure curve and stroke settings.";
            removePreset.IsEnabled = index >= HandwritingSettings.Profiles.Length;
        };
        Action markCustom = delegate
        {
            pending.Profile = "Custom";
            custom = pending.Copy();
            syncing = true;
            preset.SelectedIndex = 4;
            for (int i = 0; i < sliders.Count; i++) sliders[i].Value = sliderValues[i]() * 100;
            syncing = false;
            refresh();
        };
        Action<Panel, string, double, double, Func<double>, Action<double>> addSlider = (panel, name, minimum, maximum, get, set) =>
        {
            sliders.Add(PaperSlider(panel, name, minimum, maximum, get() * 100, 1, "%", value =>
            {
                if (syncing) return;
                set(value / 100);
                markCustom();
            }));
            sliderValues.Add(get);
        };
        addSlider(pressurePanel, "Light-contact threshold", 0, 85, () => pending.InputMinimum, value => pending.InputMinimum = Math.Min(value, pending.InputMaximum - .08));
        addSlider(pressurePanel, "Firm-pressure threshold", 8, 100, () => pending.InputMaximum, value => pending.InputMaximum = Math.Max(value, pending.InputMinimum + .08));
        addSlider(pressurePanel, "Minimum output pressure", 0, 85, () => pending.OutputMinimum, value => pending.OutputMinimum = Math.Min(value, pending.OutputMaximum - .08));
        addSlider(pressurePanel, "Maximum output pressure", 8, 100, () => pending.OutputMaximum, value => pending.OutputMaximum = Math.Max(value, pending.OutputMinimum + .08));
        addSlider(strokePanel, "Smoothing", 0, 100, () => pending.Smoothing, value => pending.Smoothing = value);
        addSlider(strokePanel, "Stabilization", 0, 55, () => pending.Stabilization, value => pending.Stabilization = value);
        addSlider(strokePanel, "Endpoint taper", 0, 100, () => pending.Taper, value => pending.Taper = value);
        graph.Adjust = (x, y) =>
        {
            var response = graph.Response;
            pending.PressureX = InkResponse.Clamp((x - response.InputMin) / (response.InputMax - response.InputMin), .12, .88);
            pending.PressureY = InkResponse.Clamp((y - response.OutputMin) / (response.OutputMax - response.OutputMin), .07, .93);
            markCustom();
        };
        preset.SelectionChanged += delegate
        {
            if (syncing || preset.SelectedIndex < 0) return;
            bool onlyPen = pending.PenOnly;
            if (preset.SelectedIndex == 4) pending = custom.Copy();
            else if (preset.SelectedIndex > 4) pending = saved[preset.SelectedIndex - 5].Settings.Copy();
            else pending = HandwritingSettings.Preset((string)preset.SelectedItem);
            pending.PenOnly = onlyPen;
            syncing = true;
            for (int i = 0; i < sliders.Count; i++) sliders[i].Value = sliderValues[i]() * 100;
            syncing = false;
            refresh();
        };
        Action refreshPresets = delegate
        {
            syncing = true;
            string[] names = presetNames();
            preset.ItemsSource = names;
            preset.SelectedIndex = Array.IndexOf(names, pending.Profile);
            syncing = false;
            refresh();
        };
        savePreset.Click += delegate
        {
            string name = EnterName("Save handwriting preset", "Preset name", removePreset.IsEnabled ? pending.Profile : "", window);
            if (name == null) return;
            if (HandwritingSettings.Profiles.Contains(name, StringComparer.OrdinalIgnoreCase))
            { description.Text = "Choose a name other than a built-in preset name."; return; }
            var match = saved.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (match == null) { match = new SavedHandwritingPreset(); saved.Add(match); }
            match.Name = name;
            pending.Profile = name;
            match.Settings = pending.Copy();
            refreshPresets();
        };
        removePreset.Click += delegate
        {
            int index = preset.SelectedIndex - HandwritingSettings.Profiles.Length;
            if (index < 0 || index >= saved.Count) return;
            saved.RemoveAt(index);
            pending.Profile = "Custom";
            custom = pending.Copy();
            refreshPresets();
        };
        smoothing.Click += delegate { refresh(); };
        penOnly.Click += delegate { pending.PenOnly = penOnly.IsChecked == true; refresh(); };

        bool showingMouse = false;
        StylusDevice stylus = null;
        pad.AddHandler(Stylus.StylusDownEvent, new StylusDownEventHandler(delegate(object sender, StylusDownEventArgs e)
        {
            showingMouse = false;
            stylus = e.StylusDevice;
            deviceLine.Text = "Tablet diagnostics · " + stylus.TabletDevice.Name;
            bool supported = StudyInkCanvas.SupportsPressure(stylus.TabletDevice);
            pressureLine.Text = stylus.TabletDevice.Type + (supported ? " · pressure supported" : " · pressure unavailable");
            propertyLine.Text = e.Inverted ? "Eraser tip" : "Pen tip";
        }), true);
        pad.AddHandler(Mouse.PreviewMouseMoveEvent, new MouseEventHandler(delegate(object sender, MouseEventArgs e)
        {
            if (e.StylusDevice != null || showingMouse) return;
            showingMouse = true;
            deviceLine.Text = "Tablet diagnostics · Mouse";
            pressureLine.Text = "Mouse input has no pressure or tilt data.";
            packetLine.Text = propertyLine.Text = "";
            graph.LivePressure = null;
            graph.InvalidateVisual();
        }), true);
        StudyInkCanvas.PacketReading lastReading = null;
        var diagnostics = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(145) };
        diagnostics.Tick += delegate
        {
            var reading = pad.Reading;
            if (showingMouse || stylus == null || reading == null || reading == lastReading) return;
            lastReading = reading;
            bool supported = StudyInkCanvas.SupportsPressure(stylus.TabletDevice);
            graph.LivePressure = supported ? (double?)reading.Raw : null;
            graph.InvalidateVisual();
            pressureLine.Text = supported
                ? string.Format("Raw {0:P0} → output {1:P0}  ·  observed {2:P0}–{3:P0}{4}",
                    reading.Raw, reading.Mapped, reading.Minimum, reading.Maximum, instrument.Pressure ? "" : "  ·  pressure off for this pen")
                : "This device does not report pen pressure.";
            packetLine.Text = reading.Count + " samples in the latest packet batch" + (reading.Rate > 0 ? "  ·  ~" + reading.Rate + " samples/s received" : "");
            propertyLine.Text = TabletProperties(reading.Point, supported, stylus.Inverted);
        };
        window.Closed += delegate { diagnostics.Stop(); pad.ObservePackets = false; };
        diagnostics.Start();

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        Grid.SetRow(footer, 1);
        Grid.SetColumnSpan(footer, 2);
        root.Children.Add(footer);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        footer.Children.Add(Label(instrument.Name + " · " + instrument.Width.ToString("0.##") + " px", 12, Muted));
        var cancel = ReviewAction(actions, "Cancel", false, window.Close);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 8, 0);
        var apply = ReviewAction(actions, "Apply handwriting settings", true, delegate
        {
            book.Tools.Handwriting = pending.Copy();
            instrument.Response = pending.Copy();
            book.Tools.CustomHandwriting = custom.Copy();
            book.Tools.HandwritingPresets = saved.Select(item => item.Copy()).ToList();
            instrument.Smooth = smoothing.IsChecked == true;
            UpdateTools();
            ScheduleSave();
            SetStatus("Handwriting settings applied.");
            window.Close();
        });
        apply.Margin = new Thickness(0);
        selectTab(showStroke);
        refresh();
        window.ShowDialog();
    }

    private static string TabletProperties(StylusPoint point, bool pressure, bool inverted)
    {
        var parts = new List<string> { inverted ? "Eraser tip" : "Pen tip" };
        if (pressure)
        {
            var info = point.Description.GetPropertyInfo(StylusPointProperties.NormalPressure);
            parts.Add("declared pressure " + info.Minimum + "–" + info.Maximum);
        }
        var x = StylusPointProperties.XTiltOrientation;
        var y = StylusPointProperties.YTiltOrientation;
        if (point.HasProperty(x) && point.HasProperty(y)) parts.Add("tilt packets " + point.GetPropertyValue(x) + ", " + point.GetPropertyValue(y));
        else parts.Add("tilt unavailable");
        if (point.HasProperty(StylusPointProperties.TwistOrientation))
            parts.Add("twist " + point.GetPropertyValue(StylusPointProperties.TwistOrientation));
        return string.Join("  ·  ", parts);
    }

    private sealed class PressureEditor : FrameworkElement
    {
        internal InkResponse Response;
        internal double? LivePressure;
        internal Action<double, double> Adjust;
        internal double RawPivot { get { return Response.InputMin + Response.X * (Response.InputMax - Response.InputMin); } }
        internal double OutputPivot { get { return Response.OutputMin + Response.Y * (Response.OutputMax - Response.OutputMin); } }

        private Rect Plot { get { return new Rect(23, 12, Math.Max(1, ActualWidth - 37), Math.Max(1, ActualHeight - 35)); } }

        protected override void OnRender(DrawingContext drawing)
        {
            if (Response == null) return;
            var plot = Plot;
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var rule = new Pen(Line, 1);
            for (int i = 0; i <= 4; i++)
            {
                double x = plot.Left + plot.Width * i / 4, y = plot.Top + plot.Height * i / 4;
                drawing.DrawLine(rule, new Point(x, plot.Top), new Point(x, plot.Bottom));
                drawing.DrawLine(rule, new Point(plot.Left, y), new Point(plot.Right, y));
            }
            drawing.DrawLine(new Pen(Muted, .6), plot.BottomLeft, plot.TopRight);
            var path = new StreamGeometry();
            using (var figure = path.Open())
            {
                figure.BeginFigure(ToPlot(0, Response.Pressure(0)), false, false);
                for (int i = 1; i <= 64; i++) figure.LineTo(ToPlot(i / 64.0, Response.Pressure(i / 64f)), true, false);
            }
            drawing.DrawGeometry(null, new Pen(AccentBorder, 2.2), path);
            if (LivePressure.HasValue)
            {
                double raw = LivePressure.Value;
                var sample = ToPlot(raw, Response.Pressure((float)raw));
                drawing.DrawLine(new Pen(Muted, .8), new Point(sample.X, plot.Bottom), sample);
                drawing.DrawEllipse(White, new Pen(AccentText, 1.3), sample, 4, 4);
            }
            drawing.DrawEllipse(AccentBorder, new Pen(White, 1.4), ToPlot(RawPivot, OutputPivot), 6, 6);
            Axis(drawing, "Output", new Point(plot.Left + 3, plot.Top + 3));
            Axis(drawing, "Input pressure", new Point(plot.Right - 71, plot.Bottom + 5));
            if (IsKeyboardFocused) drawing.DrawRoundedRectangle(null, new Pen(AccentBorder, 1), new Rect(.5, .5, ActualWidth - 1, ActualHeight - 1), 5, 5);
        }

        private static void Axis(DrawingContext drawing, string label, Point at)
        {
            drawing.DrawText(new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(WorkspaceFont.Source), 10, Muted, 1), at);
        }

        private Point ToPlot(double x, double y) { var plot = Plot; return new Point(plot.Left + x * plot.Width, plot.Bottom - y * plot.Height); }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            if (CaptureMouse()) MovePoint(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) MovePoint(e.GetPosition(this));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? .005 : .02;
            if (e.Key == Key.Left) Adjust(RawPivot - step, OutputPivot);
            else if (e.Key == Key.Right) Adjust(RawPivot + step, OutputPivot);
            else if (e.Key == Key.Up) Adjust(RawPivot, OutputPivot + step);
            else if (e.Key == Key.Down) Adjust(RawPivot, OutputPivot - step);
            else { base.OnKeyDown(e); return; }
            e.Handled = true;
        }

        private void MovePoint(Point position)
        {
            var plot = Plot;
            Adjust((position.X - plot.Left) / plot.Width, (plot.Bottom - position.Y) / plot.Height);
        }
    }
}
