using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Input.StylusPlugIns;

public sealed class HandwritingSettings
{
    public string Profile { get; set; }
    public double PressureX { get; set; }
    public double PressureY { get; set; }
    public double InputMinimum { get; set; }
    public double InputMaximum { get; set; }
    public double OutputMinimum { get; set; }
    public double OutputMaximum { get; set; }
    public double Smoothing { get; set; }
    public double Stabilization { get; set; }
    public double Taper { get; set; }
    public bool PenOnly { get; set; }

    public HandwritingSettings()
    {
        Profile = "Custom";
        PressureX = PressureY = .5;
        InputMaximum = OutputMaximum = 1;
        Smoothing = .18;
        Taper = .2;
    }

    internal HandwritingSettings Copy() { return (HandwritingSettings)MemberwiseClone(); }

    internal static readonly string[] Profiles = { "Natural", "Precise", "Smooth", "Technical mathematics", "Custom" };

    internal static HandwritingSettings Preset(string name)
    {
        switch (name)
        {
            case "Precise": return new HandwritingSettings { Profile = name, Smoothing = .08, Stabilization = .05, Taper = .12 };
            case "Smooth": return new HandwritingSettings { Profile = name, Smoothing = .64, Stabilization = .24, Taper = .44, PressureY = .59 };
            case "Technical mathematics": return new HandwritingSettings { Profile = name, Smoothing = .12, Stabilization = .12,
                Taper = .06, PressureY = .37, OutputMinimum = .19, OutputMaximum = .78 };
            default: return new HandwritingSettings { Profile = "Natural", Smoothing = .25, Stabilization = .08, Taper = .3, PressureY = .54 };
        }
    }
}

public sealed class SavedHandwritingPreset
{
    public string Name { get; set; }
    public HandwritingSettings Settings { get; set; }

    internal SavedHandwritingPreset Copy()
    {
        return new SavedHandwritingPreset { Name = Name, Settings = Settings.Copy() };
    }
}

internal sealed class InkResponse
{
    public readonly double X, Y, InputMin, InputMax, OutputMin, OutputMax, Smoothing, Stabilization, Taper, Nib;
    public readonly bool PressureEnabled, PressureChanges, PositionChanges, Enabled;
    private readonly double leftSlope, rightSlope, pivotSlope;

    internal InkResponse(HandwritingSettings settings, bool enabled, bool smoothing = true, bool pressure = true, double nib = 2)
    {
        X = Clamp(settings.PressureX, .12, .88);
        Y = Clamp(settings.PressureY, .07, .93);
        InputMin = Clamp(settings.InputMinimum, 0, .85);
        InputMax = Clamp(settings.InputMaximum, InputMin + .08, 1);
        OutputMin = Clamp(settings.OutputMinimum, 0, .85);
        OutputMax = Clamp(settings.OutputMaximum, OutputMin + .08, 1);
        Nib = Clamp(nib, .75, 56);
        PressureEnabled = enabled && pressure;
        Smoothing = enabled && smoothing ? Clamp(settings.Smoothing, 0, 1) : 0;
        Stabilization = enabled ? Clamp(settings.Stabilization, 0, .55) : 0;
        Taper = PressureEnabled ? Clamp(settings.Taper, 0, 1) : 0;
        PressureChanges = PressureEnabled && (X != Y || InputMin > 0 || InputMax < 1 || OutputMin > 0 || OutputMax < 1);
        PositionChanges = Smoothing > 0 || Stabilization > 0;
        Enabled = PressureChanges || PositionChanges;
        leftSlope = Y / X;
        rightSlope = (1 - Y) / (1 - X);
        pivotSlope = 2 / (1 / leftSlope + 1 / rightSlope);
    }

    public float Pressure(float raw)
    {
        if (!PressureChanges) return raw;
        double normalized = Clamp((raw - InputMin) / (InputMax - InputMin), 0, 1);
        double mapped = normalized <= X
            ? Segment(normalized / X, 0, Y, leftSlope * X, pivotSlope * X)
            : Segment((normalized - X) / (1 - X), Y, 1, pivotSlope * (1 - X), rightSlope * (1 - X));
        return (float)Clamp(OutputMin + mapped * (OutputMax - OutputMin), OutputMin, OutputMax);
    }

    private static double Segment(double t, double a, double b, double startSlope, double endSlope)
    {
        double t2 = t * t;
        double t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * startSlope +
            (-2 * t3 + 3 * t2) * b + (t3 - t2) * endSlope;
    }

    internal static double Clamp(double value, double low, double high)
    {
        return double.IsNaN(value) ? low : Math.Max(low, Math.Min(high, value));
    }
}

internal sealed class StudyInkCanvas : InkCanvas
{
    private readonly ResponseFilter filter = new ResponseFilter();
    private InkResponse contactProfile;
    private HandwritingSettings settings;
    private bool contactHasPressure, penOnly, smoothPen;

    public StudyInkCanvas()
    {
        StylusPlugIns.Insert(0, filter);
        ActiveEditingModeChanged += delegate
        {
            RefreshResponse();
            if (!wetInkHidden && ActiveEditingMode == InkCanvasEditingMode.Ink) DynamicRenderer.Enabled = true;
        };
    }

    // The live renderer runs on the pen thread, so it is switched off while a straight-line preview replaces it.
    private bool wetInkHidden;
    internal void HideWetInk(bool hidden)
    {
        if (wetInkHidden == hidden) return;
        wetInkHidden = hidden;
        if (hidden) DynamicRenderer.Enabled = false;
        else if (ActiveEditingMode == InkCanvasEditingMode.Ink) DynamicRenderer.Enabled = true;
    }

    internal void Configure(HandwritingSettings settings, bool smoothing)
    {
        this.settings = settings;
        smoothPen = smoothing;
        RefreshResponse();
    }

    private void RefreshResponse()
    {
        if (settings == null) return;
        penOnly = settings.PenOnly;
        bool isInk = ActiveEditingMode == InkCanvasEditingMode.Ink;
        var pen = DefaultDrawingAttributes;
        filter.Response = new InkResponse(settings, isInk && !pen.IsHighlighter, smoothPen, !pen.IgnorePressure, pen.Width);
        filter.SmoothMouse = isInk;
    }

    internal bool ObservePackets { set { filter.Observe = value; } }
    internal PacketReading Reading { get { return filter.Reading; } }
    internal int LastCollectedSampleCount { get; private set; }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (e.StylusDevice == null && e.ChangedButton == MouseButton.Left)
        {
            contactProfile = null;
            contactHasPressure = false;
            if (penOnly && EditingMode == InkCanvasEditingMode.Ink) e.Handled = true;
        }
        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewStylusDown(StylusDownEventArgs e)
    {
        var device = e.StylusDevice.TabletDevice;
        bool stylus = device.Type == TabletDeviceType.Stylus;
        contactProfile = e.Inverted || (!stylus && penOnly) ? null : filter.Response;
        contactHasPressure = stylus && SupportsPressure(device);
        if (penOnly && EditingMode == InkCanvasEditingMode.Ink && !stylus) e.Handled = true;
        base.OnPreviewStylusDown(e);
    }

    protected override void OnStrokeCollected(InkCanvasStrokeCollectedEventArgs e)
    {
        LastCollectedSampleCount = e.Stroke.StylusPoints.Count;
        var profile = contactProfile;
        contactProfile = null;
        var mouse = filter.TakeMouse();
        if (profile == null && mouse != null)
        {
            mouse.Finish(e.Stroke);
            LastCollectedSampleCount = e.Stroke.StylusPoints.Count;
        }
        if (profile != null) StrokeFinisher.Refine(e.Stroke, profile, contactHasPressure);
        base.OnStrokeCollected(e);
    }

    internal static bool SupportsPressure(TabletDevice device)
    {
        return (device.TabletHardwareCapabilities & TabletHardwareCapabilities.SupportsPressure) != 0;
    }

    internal void RefreshDevices()
    {
        var pressureless = new HashSet<int>();
        foreach (TabletDevice tablet in Tablet.TabletDevices)
            if (tablet.Type != TabletDeviceType.Stylus || !SupportsPressure(tablet)) pressureless.Add(tablet.Id);
        filter.PressurelessDevices = pressureless;
    }

    internal sealed class PacketReading
    {
        internal readonly float Raw, Mapped, Minimum, Maximum;
        internal readonly int Count, Rate, Time;
        internal readonly StylusPoint Point;

        internal PacketReading(float raw, float mapped, float minimum, float maximum, int count, int rate, int time, StylusPoint point)
        { Raw = raw; Mapped = mapped; Minimum = minimum; Maximum = maximum; Count = count; Rate = rate; Time = time; Point = point; }
    }

    private sealed class ResponseFilter : StylusPlugIn
    {
        public volatile InkResponse Response;
        public volatile HashSet<int> PressurelessDevices = new HashSet<int>();
        public volatile bool Observe, SmoothMouse;
        private MouseInk mouse, finished;
        internal MouseInk TakeMouse() { var last = finished ?? mouse; finished = mouse = null; return last; }
        public volatile PacketReading Reading;
        private readonly Dictionary<int, PacketFilter> active = new Dictionary<int, PacketFilter>();
        private int sampleCount, sampleStart, sampleRate;
        private float minimum, maximum;

        protected override void OnStylusDown(RawStylusInput input)
        {
            var profile = Response;
            bool observe = Observe;
            // Only the mouse has no tablet. It arrives on the interface thread.
            if (input.TabletDeviceId == 0 && Element.Dispatcher.CheckAccess())
            {
                finished = null;
                mouse = SmoothMouse ? new MouseInk(PixelSize(), profile == null ? 0 : profile.Smoothing) : null;
                if (mouse != null) mouse.Begin((Point)input.GetStylusPoints()[0], Element, input.Timestamp);
            }
            active.Remove(input.StylusDeviceId);
            if (!observe && (profile == null || !profile.Enabled)) return;
            if (observe) { sampleCount = 0; sampleRate = 0; sampleStart = Environment.TickCount; minimum = 1; maximum = 0; }
            var current = new PacketFilter(input.TabletDeviceId == 0 && mouse != null ? null : profile, !PressurelessDevices.Contains(input.TabletDeviceId));
            active[input.StylusDeviceId] = current;
            Process(input, current, false);
        }

        protected override void OnStylusMove(RawStylusInput input)
        {
            PacketFilter current;
            if (active.TryGetValue(input.StylusDeviceId, out current)) Process(input, current, false);
            if (input.TabletDeviceId == 0 && mouse != null) ShapeMouse(input, false);
        }

        protected override void OnStylusUp(RawStylusInput input)
        {
            PacketFilter current;
            if (active.TryGetValue(input.StylusDeviceId, out current))
            {
                active.Remove(input.StylusDeviceId);
                Process(input, current, true);
            }
            if (input.TabletDeviceId == 0 && mouse != null) { ShapeMouse(input, true); finished = mouse; mouse = null; }
        }

        protected override void OnRemoved() { active.Clear(); base.OnRemoved(); }

        private double PixelSize()
        {
            if (PresentationSource.FromVisual(Element) == null) return 1;
            return 100 / (Element.PointToScreen(new Point(100, 0)) - Element.PointToScreen(new Point())).Length;
        }

        private void ShapeMouse(RawStylusInput input, bool ending)
        {
            var points = input.GetStylusPoints();
            var point = points[points.Count - 1];
            var shaped = new List<Point>();
            if (ending) mouse.End((Point)point, shaped);
            else foreach (var at in mouse.Merged(Element, (Point)point, input.Timestamp)) mouse.Move(at, shaped);
            if (shaped.Count == 0) shaped.Add(mouse.Tip);
            var result = new StylusPointCollection(points.Description, shaped.Count);
            foreach (var at in shaped) { point.X = at.X; point.Y = at.Y; result.Add(point); }
            input.SetStylusPoints(result);
        }

        private void Process(RawStylusInput input, PacketFilter state, bool ending)
        {
            bool observe = Observe;
            if (!state.ChangesPackets && !observe) return;
            var points = input.GetStylusPoints();
            int count = points.Count;
            if (count == 0) return;
            var raw = points[count - 1];
            state.BeginBatch(input.Timestamp, count);
            for (int i = 0; i < count; i++)
            {
                var point = points[i];
                if (observe)
                {
                    minimum = Math.Min(minimum, point.PressureFactor);
                    maximum = Math.Max(maximum, point.PressureFactor);
                }
                if (state.ChangesPackets) points[i] = state.Apply(point, ending && i == count - 1);
            }
            if (state.ChangesPackets) input.SetStylusPoints(points);
            if (observe)
            {
                int now = Environment.TickCount;
                sampleCount += count;
                int elapsed = unchecked(now - sampleStart);
                var last = Reading;
                if (last == null || unchecked(now - last.Time) >= 110 || ending)
                {
                    if (elapsed >= 100) sampleRate = (int)(sampleCount * 1000.0 / elapsed);
                    Reading = new PacketReading(raw.PressureFactor, points[count - 1].PressureFactor, minimum, maximum, count, sampleRate, now, raw);
                    if (elapsed >= 600) { sampleStart = now; sampleCount = 0; }
                }
            }
        }
    }

    internal sealed class PacketFilter
    {
        private readonly InkResponse profile;
        private readonly bool usePressure;
        private double x, y, rawX, rawY, dx, dy, spacing = 4;
        private int batchTime;
        private bool initialized, timed;

        internal PacketFilter(InkResponse response, bool pressure = true)
        { profile = response; usePressure = pressure && response != null && response.PressureChanges; }

        internal bool ChangesPackets { get { return profile != null && (profile.PositionChanges || usePressure); } }

        internal void BeginBatch(int timestamp, int count)
        {
            int elapsed = unchecked(timestamp - batchTime);
            if (timed && elapsed > 0) spacing = InkResponse.Clamp(elapsed / (double)Math.Max(1, count), 1, 12);
            batchTime = timestamp;
            timed = true;
        }

        internal StylusPoint Apply(StylusPoint point, bool last)
        {
            double nextX = point.X, nextY = point.Y;
            double stepX = nextX - rawX, stepY = nextY - rawY;
            if (initialized && !last && profile.PositionChanges)
            {
                double distance2 = stepX * stepX + stepY * stepY;
                double previous2 = dx * dx + dy * dy;
                double coherence = 1;
                if (distance2 > .14 && previous2 > .14)
                    coherence = InkResponse.Clamp((stepX * dx + stepY * dy) / Math.Sqrt(distance2 * previous2), 0, 1);
                double speed2 = distance2 * 16 / (spacing * spacing);
                double speedGain = 1 / (1 + speed2 / 18);
                speedGain *= speedGain;
                double smoothing = profile.Smoothing * .37 * speedGain * coherence;
                double stabilization = profile.Stabilization * 4 / (spacing + 3) * speedGain * coherence;
                double correctionX = -stepX * smoothing + (x - nextX) * stabilization;
                double correctionY = -stepY * smoothing + (y - nextY) * stabilization;
                double limit = .25 + profile.Smoothing * .55 + profile.Stabilization * (1.6 + Math.Min(4, profile.Nib) * .24);
                double length2 = correctionX * correctionX + correctionY * correctionY;
                if (length2 > limit * limit)
                {
                    double factor = limit / Math.Sqrt(length2);
                    correctionX *= factor; correctionY *= factor;
                }
                point.X = nextX + correctionX;
                point.Y = nextY + correctionY;
            }
            if (usePressure) point.PressureFactor = profile.Pressure(point.PressureFactor);
            dx = initialized ? stepX : 0;
            dy = initialized ? stepY : 0;
            rawX = nextX; rawY = nextY;
            x = point.X; y = point.Y;
            initialized = true;
            return point;
        }
    }
}

internal static class StrokeFinisher
{
    internal static void Refine(Stroke stroke, InkResponse profile, bool hasPressure)
    {
        var source = stroke.StylusPoints;
        if (source.Count < 2 || stroke.DrawingAttributes.IsHighlighter) return;
        double taper = hasPressure && !stroke.DrawingAttributes.IgnorePressure ? profile.Taper : 0;
        if (taper <= 0 && profile.Smoothing <= 0) return;
        double[] distances = null;
        double length = 0;
        if (taper > 0)
        {
            distances = new double[source.Count];
            for (int i = 1; i < source.Count; i++) distances[i] = distances[i - 1] + (Position(source[i]) - Position(source[i - 1])).Length;
            length = distances[distances.Length - 1];
        }
        double cap = taper > 0 && length > Math.Max(7, profile.Nib * 2.5)
            ? Math.Min(length * .19, (3 + profile.Nib * 1.6) * (.45 + taper * .65)) : 0;
        StylusPointCollection points = null;
        if (cap > 0)
        {
            points = new StylusPointCollection(source.Description, source.Count);
            points.Add(Taper(source[0], 0, length, cap, profile));
        }
        for (int i = 1; i < source.Count; i++)
        {
            var from = source[i - 1];
            var to = source[i];
            Vector delta = Position(to) - Position(from);
            double start = distances == null ? 0 : distances[i - 1];
            double segment = distances == null ? delta.Length : distances[i] - start;
            double end = start + segment;
            Vector bend = CurveBend(source, i, delta, segment, profile.Smoothing);
            double capIn = cap > start + .005 && cap < end - .005 ? (cap - start) / segment : -1;
            double capOut = cap > 0 && length - cap > start + .005 && length - cap < end - .005 ? (length - cap - start) / segment : -1;
            double middle = bend.LengthSquared > .0009 ? .5 : -1;
            if (points == null)
            {
                if (middle < 0) continue;
                points = new StylusPointCollection(source.Description, source.Count);
                for (int j = 0; j < i; j++) points.Add(source[j]);
            }
            // Insert in document order, including the cap anchors on sparse, fast strokes.
            if (capIn > 0 && (middle < 0 || capIn < middle)) points.Add(Interpolate(from, to, delta, bend, capIn, start, segment, length, cap, profile));
            if (capOut > 0 && (middle < 0 || capOut < middle)) points.Add(Interpolate(from, to, delta, bend, capOut, start, segment, length, cap, profile));
            if (middle > 0) points.Add(Interpolate(from, to, delta, bend, middle, start, segment, length, cap, profile));
            if (capIn > middle && middle > 0) points.Add(Interpolate(from, to, delta, bend, capIn, start, segment, length, cap, profile));
            if (capOut > middle && middle > 0) points.Add(Interpolate(from, to, delta, bend, capOut, start, segment, length, cap, profile));
            points.Add(Taper(to, end, length, cap, profile));
        }
        if (points != null) stroke.StylusPoints = points;
    }

    private static Vector CurveBend(StylusPointCollection points, int index, Vector step, double length, double smoothing)
    {
        if (smoothing <= 0 || index < 2 || index + 1 >= points.Count || length < 1.5 || length > 24) return new Vector();
        var before = Position(points[index - 1]) - Position(points[index - 2]);
        var after = Position(points[index + 1]) - Position(points[index]);
        double beforeLength = before.Length, afterLength = after.Length;
        if (beforeLength < .8 || afterLength < .8) return new Vector();
        Vector direction = step / length;
        before /= beforeLength; after /= afterLength;
        if (Vector.Multiply(before, direction) < .68 || Vector.Multiply(after, direction) < .68) return new Vector();
        var normal = new Vector(-direction.Y, direction.X);
        double deviation = Vector.Multiply(before - after, normal) * (length / 8) * smoothing;
        return normal * InkResponse.Clamp(deviation, -.65 * smoothing, .65 * smoothing);
    }

    private static Point Position(StylusPoint point) { return new Point(point.X, point.Y); }

    private static StylusPoint Interpolate(StylusPoint from, StylusPoint to, Vector delta, Vector bend, double t,
        double start, double segment, double length, double cap, InkResponse profile)
    {
        var point = t < .5 ? from : to;
        var position = Position(from) + delta * t + bend * (4 * t * (1 - t));
        point.X = position.X; point.Y = position.Y;
        point.PressureFactor = (float)(from.PressureFactor + (to.PressureFactor - from.PressureFactor) * t);
        return Taper(point, start + segment * t, length, cap, profile);
    }

    private static StylusPoint Taper(StylusPoint point, double distance, double length, double cap, InkResponse profile)
    {
        if (cap <= 0) return point;
        double fromStart = Math.Min(1, distance / cap), fromEnd = Math.Min(1, (length - distance) / cap);
        double reduction = Math.Max((1 - fromStart) * (1 - fromStart) * .43, (1 - fromEnd) * (1 - fromEnd) * .81);
        point.PressureFactor = (float)Math.Max(profile.OutputMin, point.PressureFactor * (1 - reduction * profile.Taper));
        return point;
    }
}
