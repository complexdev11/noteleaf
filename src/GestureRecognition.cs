using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Ink;

public enum EraserMode { Whole, Partial, Precision, Highlighter }

public sealed class GestureSettings
{
    public EraserMode Eraser { get; set; }
    public bool ReturnToPen { get; set; }
    public int ScribbleSensitivity { get; set; }
    public bool HoldLines { get; set; }
    public bool HoldShapes { get; set; }
    public int HoldMilliseconds { get; set; }

    public GestureSettings() { ScribbleSensitivity = 35; HoldMilliseconds = 520; }
    internal GestureSettings Copy() { return (GestureSettings)MemberwiseClone(); }
}

internal static class GestureRecognition
{
    // The choices in Settings, stored as sensitivity so older notebooks keep working.
    internal static readonly string[] ScribbleEfforts = { "Light, about 3 strokes", "Normal, about 4 strokes", "Firm, about 6 strokes", "Very firm, about 8 strokes" };
    internal static readonly int[] ScribbleLevels = { 80, 35, 15, 5 };

    internal static int ScribbleStrokes(int level) { return level < 10 ? 8 : level < 24 ? 6 : level < 70 ? 4 : 3; }

    internal static int ScribbleEffort(int level)
    {
        return Array.FindIndex(ScribbleLevels, choice => ScribbleStrokes(choice) == ScribbleStrokes(level));
    }

    // Returns what a scribble removes, or nothing when the trace is ordinary ink. The prototype's app.js follows the same rule.
    internal static List<Stroke> ScribbleTargets(IList<Point> trace, IEnumerable<Stroke> strokes, int sensitivity)
    {
        var removed = new List<Stroke>();
        bool graph;
        var passes = ScribblePasses(trace, sensitivity, out graph);
        if (passes.Count == 0) return removed;
        Rect area = Bounds(trace);
        area.Inflate(10, 10);
        var contact = new EllipseStylusShape(8, 8);
        bool marks = false;
        foreach (var stroke in strokes)
        {
            Rect bounds = stroke.GetBounds();
            if (!area.IntersectsWith(bounds)) continue;
            var line = stroke.StylusPoints.Select(point => new Point(point.X, point.Y)).ToArray();
            Rect extent = Bounds(line);
            double size = Math.Sqrt(extent.Width * extent.Width + extent.Height * extent.Height), length = 0;
            for (int i = 1; i < line.Length; i++) length += (line[i] - line[i - 1]).Length;
            int needed = size > 30 ? 2 : 1;
            if (passes.Where(pass => stroke.HitTest(pass, contact)).Take(needed).Count() < needed || Covered(line, trace, 10) < .6) continue;
            removed.Add(stroke);
            if (size <= 50 || length >= size * 1.5) marks = true;
        }
        // A graph drawn over an axis or another curve must not erase it.
        if (graph && !marks) removed.Clear();
        return removed;
    }

    // Share of the line that lies within reach of the scribble.
    private static double Covered(Point[] line, IList<Point> trace, double reach)
    {
        int near = 0, total = 0;
        for (int i = 0; i < line.Length; i++)
        {
            Vector step = i == 0 ? new Vector() : line[i] - line[i - 1];
            int parts = Math.Max(1, (int)Math.Ceiling(step.Length / 4));
            for (int part = 1; part <= parts; part++)
            {
                var point = i == 0 ? line[0] : line[i - 1] + step * ((double)part / parts);
                total++;
                for (int k = 1; k < trace.Count; k++)
                {
                    Vector side = trace[k] - trace[k - 1], from = point - trace[k - 1];
                    double along = side.LengthSquared < .0001 ? 0 : Math.Max(0, Math.Min(1, from * side / side.LengthSquared));
                    if ((from - side * along).LengthSquared > reach * reach) continue;
                    near++;
                    break;
                }
            }
        }
        return total == 0 ? 0 : (double)near / total;
    }

    // The angle of the direction in which the points spread most.
    private static double MainAngle(IList<Point> points)
    {
        double x = points.Average(point => point.X), y = points.Average(point => point.Y), xx = 0, yy = 0, xy = 0;
        foreach (var point in points)
        {
            double dx = point.X - x, dy = point.Y - y;
            xx += dx * dx; yy += dy * dy; xy += dx * dy;
        }
        return Math.Atan2(2 * xy, xx - yy) / 2;
    }

    // Cuts the trace at its sharp turns, in any direction, so scrubbing in place and zigzagging across a word both count.
    internal static List<Point[]> ScribblePasses(IList<Point> path, int sensitivity, out bool graph)
    {
        graph = false;
        var none = new List<Point[]>();
        if (path.Count < 8) return none;
        int level = Math.Max(0, Math.Min(100, sensitivity));
        var cuts = new List<int> { 0 };
        int from = 0, tip = 0;
        for (int i = 1; i < path.Count; i++)
        {
            Vector pass = path[from] - path[tip], retreat = path[i] - path[tip];
            double far = pass.Length, back = retreat.Length;
            if ((path[i] - path[from]).Length >= far) { tip = i; continue; }
            if (far < 10 || back < Math.Max(6, far * .35) || pass * retreat / (far * back) < .34) continue;
            cuts.Add(tip);
            from = tip;
            for (int k = from; k <= i; k++) if ((path[k] - path[from]).Length >= (path[tip] - path[from]).Length) tip = k;
        }
        if ((path[tip] - path[from]).Length >= 10) cuts.Add(tip);

        var passes = new List<Point[]>();
        var middles = new List<Point>();
        var lengths = new List<double>();
        double turning = 0, bend = 0;
        for (int c = 1; c < cuts.Count; c++)
        {
            Point first = path[cuts[c - 1]];
            Vector chord = path[cuts[c]] - first;
            double bulge = 0, sweep = 0;
            for (int k = cuts[c - 1] + 1; k <= cuts[c]; k++)
            {
                bulge = Math.Max(bulge, Math.Abs(Vector.CrossProduct(chord, path[k] - first)) / chord.LengthSquared);
                sweep += Vector.CrossProduct(path[k - 1] - first, path[k] - first) / 2 / chord.LengthSquared;
            }
            if (bulge > .25) continue;
            passes.Add(path.Skip(cuts[c - 1]).Take(cuts[c] - cuts[c - 1] + 1).ToArray());
            middles.Add(first + chord / 2);
            lengths.Add(chord.Length);
            turning += sweep;
            bend += Math.Abs(sweep);
        }
        int count = passes.Count;
        if (count < 3) return none;
        double size = lengths.OrderBy(length => length).ElementAt(count / 2);
        Rect drift = Bounds(middles);
        bool moving = Math.Sqrt(drift.Width * drift.Width + drift.Height * drift.Height) > size * .5;
        if (count < ScribbleStrokes(level) + (moving ? 1 : 0)) return none;
        // Rounds that keep turning the same way are a circle around something, unless there are many.
        if (count < 6 && bend / count > .05 && Math.Abs(turning) > bend * .7) return none;

        double angle = MainAngle(moving ? middles : path), cos = Math.Cos(angle), sin = Math.Sin(angle);
        if (!moving)
        {
            // Going over a line again to thicken it stays nearly flat.
            var across = path.Select(point => point.Y * cos - point.X * sin).ToArray();
            return across.Max() - across.Min() < Math.Max(5, size * .06) ? none : passes;
        }
        // A graph such as a sine wave never runs backward. A slanted scribble does with every second pass.
        Vector travel = middles[count - 1] - middles[0];
        double sign = travel.X * cos + travel.Y * sin < 0 ? -1 : 1, backward = 0;
        var along = path.Select(point => (point.X * cos + point.Y * sin) * sign).ToArray();
        for (int k = 1; k < along.Length; k++) backward += Math.Max(0, along[k - 1] - along[k]);
        graph = backward < (along.Max() - along.Min()) * .25;
        return passes;
    }
    internal static bool Recognize(IList<Point> path, bool lines, bool shapes, out string kind, out Point[] fit)
    {
        kind = null;
        fit = null;
        if (path.Count < 3) return false;
        var first = path[0];
        var last = path[path.Count - 1];
        Vector axis = last - first;
        double length = axis.Length;
        if (lines && length >= 33)
        {
            double trace = 0, farthest = 0, squares = 0;
            for (int i = 1; i < path.Count; i++)
            {
                trace += (path[i] - path[i - 1]).Length;
                double error = Math.Abs(Vector.CrossProduct(axis, path[i] - first)) / length;
                farthest = Math.Max(farthest, error);
                squares += error * error;
            }
            if (length / Math.Max(1, trace) >= .93 && farthest <= Math.Min(12, Math.Max(3, length * .085)) &&
                Math.Sqrt(squares / path.Count) <= Math.Min(6, Math.Max(2.6, length * .04)))
            {
                kind = "Line";
                fit = new[] { first, last };
                return true;
            }
        }
        if (!shapes || path.Count < 8) return false;
        Rect bounds = Bounds(path);
        double span = Math.Max(bounds.Width, bounds.Height);
        if (bounds.Width < 28 || bounds.Height < 28 || length > Math.Min(31, Math.Max(9, span * .16))) return false;

        var closed = path.ToList();
        closed[closed.Count - 1] = first;
        var vertices = Simplify(closed, Math.Max(3, span * .065));
        if (vertices.Count > 1 && vertices[0] == vertices[vertices.Count - 1]) vertices.RemoveAt(vertices.Count - 1);
        RemoveStraightVertices(vertices, span);
        if (vertices.Count == 3 && PolygonArea(vertices) >= bounds.Width * bounds.Height * .27)
        {
            kind = "Triangle";
            fit = vertices.Concat(vertices.Take(1)).ToArray();
            return true;
        }
        if (vertices.Count == 4 && TryRectangle(vertices, bounds, out fit)) { kind = "Rectangle"; return true; }

        var middlePoint = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        double[] ellipseDeviation = path.Select(point =>
        {
            double x = (point.X - middlePoint.X) * 2 / bounds.Width, y = (point.Y - middlePoint.Y) * 2 / bounds.Height;
            return Math.Abs(Math.Sqrt(x * x + y * y) - 1);
        }).ToArray();
        if (vertices.Count < 5 || ellipseDeviation.Average() > .15 || ellipseDeviation.Max() > .39) return false;
        kind = "Ellipse";
        fit = Enumerable.Range(0, 81).Select(i =>
        {
            double angle = i * Math.PI / 40;
            return new Point(middlePoint.X + Math.Cos(angle) * bounds.Width / 2, middlePoint.Y + Math.Sin(angle) * bounds.Height / 2);
        }).ToArray();
        return true;
    }

    private static Rect Bounds(IEnumerable<Point> path)
    {
        Rect bounds = Rect.Empty;
        foreach (var point in path) bounds.Union(point);
        return bounds;
    }

    private static List<Point> Simplify(IList<Point> path, double tolerance)
    {
        var take = new bool[path.Count];
        take[0] = take[path.Count - 1] = true;
        var pending = new Stack<Tuple<int, int>>();
        pending.Push(Tuple.Create(0, path.Count - 1));
        while (pending.Count > 0)
        {
            var range = pending.Pop();
            int first = range.Item1, last = range.Item2, split = -1;
            Vector line = path[last] - path[first];
            double longest = tolerance;
            for (int i = first + 1; i < last; i++)
            {
                Vector to = path[i] - path[first];
                double fraction = line.LengthSquared == 0 ? 0 : Math.Max(0, Math.Min(1, Vector.Multiply(to, line) / line.LengthSquared));
                double distance = (to - fraction * line).Length;
                if (distance > longest) { split = i; longest = distance; }
            }
            if (split < 0) continue;
            take[split] = true;
            pending.Push(Tuple.Create(first, split));
            pending.Push(Tuple.Create(split, last));
        }
        return path.Where((point, index) => take[index]).ToList();
    }

    private static void RemoveStraightVertices(List<Point> vertices, double span)
    {
        for (int index = vertices.Count - 1; index >= 0 && vertices.Count > 3; index--)
        {
            int count = vertices.Count;
            var incoming = vertices[index] - vertices[(index + count - 1) % count];
            var outgoing = vertices[(index + 1) % count] - vertices[index];
            if (incoming.Length < span * .08 || outgoing.Length < span * .08 ||
                Vector.Multiply(incoming, outgoing) > incoming.Length * outgoing.Length * .91) vertices.RemoveAt(index);
        }
    }

    private static double PolygonArea(IList<Point> points)
    {
        double sum = 0;
        for (int i = 0; i < points.Count; i++)
        {
            var next = points[(i + 1) % points.Count];
            sum += points[i].X * next.Y - points[i].Y * next.X;
        }
        return Math.Abs(sum) / 2;
    }

    private static bool TryRectangle(List<Point> vertices, Rect bounds, out Point[] result)
    {
        result = null;
        var sides = Enumerable.Range(0, 4).Select(i => vertices[(i + 1) % 4] - vertices[i]).ToArray();
        if (PolygonArea(vertices) < bounds.Width * bounds.Height * .49 || sides.Any(vector => vector.Length < 14)) return false;
        for (int i = 0; i < 4; i++)
            if (Math.Abs(Vector.Multiply(sides[i], sides[(i + 1) % 4])) > sides[i].Length * sides[(i + 1) % 4].Length * .32) return false;
        Vector x = sides[0] - sides[2];
        x.Normalize();
        Vector y = new Vector(-x.Y, x.X);
        if (Vector.Multiply(sides[1], y) < 0) y = -y;
        var center = new Point(vertices.Average(point => point.X), vertices.Average(point => point.Y));
        x *= (sides[0].Length + sides[2].Length) / 4;
        y *= (sides[1].Length + sides[3].Length) / 4;
        Point corner = center - x - y;
        result = new[] { corner, center + x - y, center + x + y, center - x + y, corner };
        return true;
    }
}
