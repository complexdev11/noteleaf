using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;

// A mouse reports whole pixels, several apart. Joining them with straight lines looks jagged, so the ink follows a curve instead.
// It draws while the mouse moves and changes nothing afterwards. Pen and touch never come here.
internal sealed class MouseInk
{
    private readonly double unit, ease;
    private Point raw, eased, joint;
    private MovePoint last;
    private bool known;
    private readonly List<Point> drawn = new List<Point>();
    private Point first;

    // unit is one screen pixel in page units, so writing feels the same at every zoom.
    internal MouseInk(double unit, double smoothing)
    {
        this.unit = unit > 0 && !double.IsInfinity(unit) ? unit : 1;
        ease = (1.5 + 5 * InkResponse.Clamp(smoothing, 0, 1)) * this.unit;
    }

    internal Point Tip { get { return joint; } }

    internal void Begin(Point at, UIElement element, int time)
    {
        Restart(at);
        int here;
        var history = Look(element, at, time, out here);
        known = here >= 0;
        if (known) last = history[here];
    }

    private void Restart(Point at) { first = raw = eased = joint = at; drawn.Clear(); }

    // Windows merges mouse moves while the app is busy and keeps the skipped positions in a history. This returns them, oldest first.
    // The history also holds movement from before the press, so only positions after the previous event count.
    internal List<Point> Merged(UIElement element, Point at, int time)
    {
        var found = new List<Point>();
        int here;
        var history = Look(element, at, time, out here);
        if (here >= 0)
        {
            int before = here + 1;
            while (before < history.Length && !Same(history[before], last) && unchecked(history[before].Time - last.Time) >= 0) before++;
            if (known && before < history.Length && Same(history[before], last))
                for (int i = before - 1; i > here; i--) found.Add(element.PointFromScreen(new Point((short)history[i].X, (short)history[i].Y)));
            last = history[here];
        }
        known = here >= 0;
        // Display scaling can report the history in other units. Positions far from this movement are not used.
        double reach = (at - raw).Length * 2 + 24 * unit;
        if (found.Any(point => (point - at).Length > reach)) found.Clear();
        found.Add(at);
        return found;
    }

    // Finds this event in the history. The app can be behind, so a later visit to the same pixel is skipped.
    // The history clock runs up to one tick behind the event clock.
    private static MovePoint[] Look(UIElement element, Point at, int time, out int here)
    {
        here = -1;
        if (PresentationSource.FromVisual(element) == null) return null;
        var screen = element.PointToScreen(at);
        var current = new MovePoint { X = (int)Math.Round(screen.X) & 0xFFFF, Y = (int)Math.Round(screen.Y) & 0xFFFF };
        var history = new MovePoint[64];
        int count = GetMouseMovePointsEx(Marshal.SizeOf(typeof(MovePoint)), ref current, history, history.Length, 1);
        if (count <= 0) return null;
        Array.Resize(ref history, count);
        here = Array.FindIndex(history, point => point.X == current.X && point.Y == current.Y && unchecked(point.Time - time) <= 0);
        return history;
    }

    private static bool Same(MovePoint a, MovePoint b) { return a.X == b.X && a.Y == b.Y && a.Time == b.Time; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MovePoint { public int X, Y, Time; public IntPtr Extra; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMouseMovePointsEx(int size, ref MovePoint current, [Out] MovePoint[] history, int count, int resolution);

    internal void Move(Point at, List<Point> output)
    {
        double distance = (at - raw).Length;
        if (distance < .01 * unit) return;
        raw = at;
        // Slow movement is mostly pixel steps and is eased most. Fast movement stays close to the pointer.
        var next = eased + (at - eased) * (distance / (distance + ease));
        Vector before = eased - joint, after = next - eased;
        if (before.Length > 1.5 * unit && after.Length > 1.5 * unit && Vector.Multiply(before, after) < -.2 * before.Length * after.Length)
        {
            // A sharp turn is a corner the writer meant.
            Emit(eased, output);
            joint = eased;
        }
        Curve(eased, eased + after * .5, output);
        eased = next;
    }

    internal void End(Point at, List<Point> output)
    {
        Move(at, output);
        if ((at - joint).Length > .01 * unit) Curve(eased, at, output);
    }

    private void Emit(Point point, List<Point> output) { drawn.Add(point); output.Add(point); }

    // InkCanvas keeps its own copy of the plain mouse positions. The finished stroke gets the line that was drawn instead.
    internal void Finish(Stroke stroke)
    {
        var source = stroke.StylusPoints;
        var start = (Point)source[0];
        var end = (Point)source[source.Count - 1];
        if ((start - first).Length > 2 * unit || (end - raw).Length > 2 * unit)
        {
            // Part of the movement was not seen here, for example outside the window. Shape what was collected.
            Restart(start);
            var unused = new List<Point>();
            for (int i = 1; i < source.Count; i++) Move((Point)source[i], unused);
            End(end, unused);
        }
        if (drawn.Count == 0) return;
        var points = new StylusPointCollection(source.Description, drawn.Count + 1);
        points.Add(source[0]);
        foreach (var at in drawn)
        {
            var point = source[0];
            point.X = at.X; point.Y = at.Y;
            points.Add(point);
        }
        stroke.StylusPoints = points;
    }

    private void Curve(Point control, Point end, List<Point> output)
    {
        double length = (control - joint).Length + (end - control).Length;
        int steps = (int)Math.Max(1, Math.Min(48, Math.Ceiling(length / (2 * unit))));
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps, s = 1 - t;
            Emit(new Point(s * s * joint.X + 2 * s * t * control.X + t * t * end.X, s * s * joint.Y + 2 * s * t * control.Y + t * t * end.Y), output);
        }
        joint = end;
    }
}
