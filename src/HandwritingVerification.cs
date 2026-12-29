using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class Noteleaf
{
    private void VerifyHandwriting(string reportPath, List<string> report)
    {
        VerifyMouseInk(report);
        var custom = new HandwritingSettings { PressureX = .34, PressureY = .62, InputMinimum = .12, InputMaximum = .88,
            OutputMinimum = .16, OutputMaximum = .86, Smoothing = .73, Stabilization = .42, Taper = .8 };
        var profile = new InkResponse(custom, true);
        var neutral = new HandwritingSettings { Smoothing = 0, Stabilization = 0, Taper = 0 };
        var identity = new InkResponse(neutral, true);
        var ignored = new InkResponse(custom, true, true, false);
        if (identity.Enabled || !Near(profile.Pressure(0), .16) || !Near(profile.Pressure(1), .86) ||
            !Near(profile.Pressure((float)(.12 + .34 * .76)), .16 + .62 * .7) || ignored.Pressure(.42f) != .42f)
            throw new InvalidOperationException("Pressure limits, pivot or neutral bypass failed.");
        foreach (var settings in HandwritingSettings.Profiles.Take(4).Select(HandwritingSettings.Preset).Concat(new[] { custom }))
        {
            var response = new InkResponse(settings, true);
            float previous = -1;
            for (int i = 0; i <= 1024; i++)
            {
                float current = response.Pressure(i / 1024f);
                if (current < previous - .00001 || current < response.OutputMin - .00001 || current > response.OutputMax + .00001)
                    throw new InvalidOperationException("Non-monotone or out-of-range response for " + settings.Profile);
                previous = current;
            }
        }

        var mixed = Enumerable.Range(0, 120).Select(i => new StylusPoint(72 + i * 2.3, 402 + Math.Sin(i * .32) * .27, .55f)).ToArray();
        var smoothOnly = new InkResponse(new HandwritingSettings { Smoothing = .8, Stabilization = 0 }, true);
        var steadyOnly = new InkResponse(new HandwritingSettings { Smoothing = 0, Stabilization = .5 }, true);
        var smoothed = ReplayPackets(mixed, smoothOnly, 1);
        var steadied = ReplayPackets(mixed, steadyOnly, 1);
        var combined = ReplayPackets(mixed, profile, 1);
        var coalesced = ReplayPackets(mixed, profile, 8);
        for (int i = 0; i < mixed.Length; i++)
            if (Distance(combined[i], coalesced[i]) > .001 || Distance(mixed[i], combined[i]) > 1.9)
                throw new InvalidOperationException("Coalescing changed packet order or moved ink beyond its bounded correction.");
        if (Distance(smoothed[23], mixed[23]) <= 0 || Distance(steadied[23], mixed[23]) <= 0 ||
            Distance(smoothed[23], steadied[23]) < .005 || Distance(combined[0], mixed[0]) > 0 ||
            Distance(combined.Last(), mixed.Last()) > 0)
            throw new InvalidOperationException("Independent smoothing, stabilization or endpoints failed.");
        var rapid = new[] { new StylusPoint(112, 405), new StylusPoint(140, 405), new StylusPoint(165, 405), new StylusPoint(165, 438), new StylusPoint(165, 465) };
        var fast = ReplayPackets(rapid, profile, 1);
        if (Distance(fast[2], rapid[2]) > .12 || Distance(fast[3], rapid[3]) > .001)
            throw new InvalidOperationException("Fast strokes or right angles were pulled off their input path.");
        var pressureless = new StudyInkCanvas.PacketFilter(profile, false);
        if (pressureless.Apply(new StylusPoint(1, 1, .5f), false).PressureFactor != .5f)
            throw new InvalidOperationException("A pressureless device was remapped.");

        var input = Enumerable.Range(0, 26).Select(i => new StylusPoint(122 + i * 5.4,
            468 + 35 * Math.Sin(i * .12), .72f)).ToArray();
        var example = new Stroke(new StylusPointCollection(input), new DrawingAttributes { Width = 5, Height = 5, Color = Colors.Navy });
        StrokeFinisher.Refine(example, profile, true);
        var output = example.StylusPoints;
        if (output.Count <= input.Length || Distance(output[0], input[0]) > 0 || Distance(output.Last(), input.Last()) > 0 ||
            output.Last().PressureFactor >= output[0].PressureFactor || output[0].PressureFactor >= .72 ||
            !output.Any(point => Near(point.PressureFactor, .72)) || example.GetGeometry().Bounds.IsEmpty)
            throw new InvalidOperationException("Curve refinement or pressure taper changed endpoints or body width.");
        var dot = new Stroke(new StylusPointCollection(new[] { new StylusPoint(120, 450, .71f), new StylusPoint(121, 451, .71f) }));
        StrokeFinisher.Refine(dot, profile, true);
        if (dot.StylusPoints.Count != 2 || !Near(dot.StylusPoints[0].PressureFactor, .71))
            throw new InvalidOperationException("Taper erased punctuation or a short mark.");
        var marker = new Stroke(new StylusPointCollection(input), new DrawingAttributes { IsHighlighter = true, IgnorePressure = true });
        StrokeFinisher.Refine(marker, profile, true);
        if (marker.StylusPoints.Count != input.Length) throw new InvalidOperationException("Highlighter geometry was filtered.");

        var highRate = Enumerable.Range(0, 160000).Select(i => new StylusPoint(i % 2500 * .23, 17 + Math.Sin(i * .04) * 12, (i % 700) / 700f)).ToArray();
        ReplayPackets(mixed, profile, 8);
        var timer = Stopwatch.StartNew();
        var replay = ReplayPackets(highRate, profile, 8);
        timer.Stop();
        if (replay.Length != highRate.Length || Distance(replay.Last(), highRate.Last()) > 0)
            throw new InvalidOperationException("High-frequency replay lost samples.");
        report.Add("Replayed 160,000 samples in batches through the packet filter in " + timer.Elapsed.TotalMilliseconds.ToString("0.0") +
            " ms. This measures software processing only.");
        report.Add("Pressure calibration and monotonicity, preset differences, independent controls, fast corners, coalescing, dot retention, and pressure-sensitive taper passed.");

        string directory = Path.Combine(Path.GetDirectoryName(reportPath), "handwriting-verification");
        Directory.CreateDirectory(directory);
        string data = Path.Combine(directory, "notebook.xml");
        VerifyInkSnapshots(example);
        var sample = new Noteleaf(data);
        try
        {
            sample.book.Tools.Handwriting = custom.Copy();
            sample.book.Tools.CustomHandwriting = custom.Copy();
            sample.book.Tools.HandwritingPresets.Add(new SavedHandwritingPreset { Name = "Light equations", Settings = custom.Copy() });
            sample.book.Tools.HandwritingPresets.Add(new SavedHandwritingPreset { Name = "Fast lecture", Settings = HandwritingSettings.Preset("Precise") });
            sample.canvas.Strokes.Add(example);
            sample.Commit(example);
            if (sample.current.Content.StoredInk.Count != 1) throw new InvalidOperationException("Appending ink did not update the live document.");
            sample.Travel(sample.undo, sample.redo);
            if (sample.canvas.Strokes.Count != 0) throw new InvalidOperationException("Undo left the appended ink visible.");
            sample.Travel(sample.redo, sample.undo);
            if (sample.canvas.Strokes.Count != 1) throw new InvalidOperationException("Redo did not restore the appended ink.");
            var geometry = sample.canvas.Strokes[0].GetGeometry().Bounds;
            sample.ZoomTo(2, null, false);
            if (sample.canvas.Strokes[0].GetGeometry().Bounds != geometry) throw new InvalidOperationException("Zoom changed document ink geometry.");
            var page = sample.PrepareExport();
            if (page.Ink.Count != 1 || page.Ink[0].Outline.Figures.Count == 0) throw new InvalidOperationException("Handwriting did not reach vector export.");
            var layout = sample.CanvasSheets();
            NotebookFiles.Write(Path.Combine(directory, "Handwriting vector sample.pdf"), null,
                stream => PdfExport.Write(stream, page, layout, 0, 0, true));
            var area = new Rect(110, 451, 165, 67);
            SavePng(sample.CaptureArea(area, 4), Path.Combine(directory, "Ink detail.png"));
            if (!sample.Save()) throw new IOException("Saving the refined strokes or settings failed.");
        }
        finally { sample.Close(); }
        var reopened = new Noteleaf(data);
        try
        {
            var restored = reopened.canvas.Strokes[0].StylusPoints;
            if (reopened.canvas.Strokes.Count != 1 || restored.Count != output.Count ||
                Distance(restored.Last(), output.Last()) > .04 || Math.Abs(restored.Last().PressureFactor - output.Last().PressureFactor) > .01 ||
                !Near(reopened.book.Tools.Handwriting.InputMinimum, .12) || !Near(reopened.book.Tools.CustomHandwriting.Smoothing, .73) ||
                !reopened.book.Tools.HandwritingPresets.Select(item => item.Name).SequenceEqual(new[] { "Light equations", "Fast lecture" }))
                throw new InvalidOperationException("Reopening changed refined ink or custom settings.");
        }
        finally { reopened.Close(); RefreshAppearance(ResolveDark()); }
        report.Add("Incremental undo snapshots, stroke isolation, ISF pressure and geometry, zoom-independent ink, PDF vectors, and custom settings after reopening passed.");
        verificationPreviewFolder = directory;
        try { ShowHandwritingPanel(true); }
        finally { verificationPreviewFolder = null; }
    }

    private static void VerifyInkSnapshots(Stroke source)
    {
        var snapshots = new List<InkSnapshot>();
        InkSnapshot current = null;
        for (int i = 0; i < 800; i++)
        {
            current = InkSnapshot.Append(current, source);
            if (i % 200 == 0) snapshots.Add(current);
        }
        var temporary = current.Restore();
        temporary[0].DrawingAttributes.Color = Colors.Red;
        var bytes = current.Serialize();
        if (current.Count != 800 || !ReferenceEquals(bytes, current.Serialize()) || current.Restore()[0].DrawingAttributes.Color == Colors.Red ||
            !snapshots.Select(snapshot => snapshot.Restore().Count).SequenceEqual(new[] { 1, 201, 401, 601 }))
            throw new InvalidOperationException("Undo or duplicated-page snapshots lost isolation.");
    }

    private static StylusPoint[] ReplayPackets(StylusPoint[] points, InkResponse response, int batchSize)
    {
        var result = new StylusPoint[points.Length];
        var filter = new StudyInkCanvas.PacketFilter(response);
        for (int offset = 0; offset < points.Length; offset += batchSize)
        {
            int count = Math.Min(batchSize, points.Length - offset);
            filter.BeginBatch((offset + count - 1) * 4, count);
            for (int i = offset; i < offset + count; i++) result[i] = filter.Apply(points[i], i == points.Length - 1);
        }
        return result;
    }

    // Whole-pixel mouse positions with wide gaps, as Windows sends them while the app is busy
    private static void VerifyMouseInk(List<string> report)
    {
        Func<IEnumerable<Point>, double, Point[]> write = (path, unit) =>
        {
            var plain = path.Select(at => new StylusPoint(Math.Round(at.X / unit) * unit, Math.Round(at.Y / unit) * unit)).ToArray();
            var stroke = new System.Windows.Ink.Stroke(new StylusPointCollection(plain));
            var ink = new MouseInk(unit, .25);
            ink.Begin((Point)plain[0], new UIElement(), 0);
            var live = new List<Point>();
            foreach (var at in plain.Skip(1)) ink.Move((Point)at, live);
            ink.End((Point)plain[plain.Length - 1], live);
            ink.Finish(stroke);
            var result = stroke.StylusPoints.Select(at => (Point)at).ToArray();
            if (live.Count > 0 && !result.Skip(1).SequenceEqual(live)) throw new InvalidOperationException("A mouse stroke changed after it was drawn.");
            if (result[0] != (Point)plain[0] || (result[result.Length - 1] - (Point)plain[plain.Length - 1]).Length > .01 * unit)
                throw new InvalidOperationException("A mouse stroke lost its ends.");
            return result;
        };
        Func<Point[], double> sharpest = line => Enumerable.Range(1, line.Length - 2)
            .Where(i => (line[i] - line[i - 1]).Length > .01 && (line[i + 1] - line[i]).Length > .01)
            .Max(i => Math.Abs(Vector.AngleBetween(line[i] - line[i - 1], line[i + 1] - line[i])));
        foreach (double unit in new[] { 1, .25, 2 })
        {
            var center = new Point(200, 200);
            var circle = Enumerable.Range(0, 25).Select(i => center + new Vector(Math.Cos(i * .3), Math.Sin(i * .3)) * 40 * unit).ToArray();
            var smooth = write(circle, unit);
            if (sharpest(smooth) > 12 || smooth.Skip(12).Any(at => Math.Abs((at - center).Length - 40 * unit) > 2.5 * unit))
                throw new InvalidOperationException("A round mouse stroke still has corners or lost its shape.");
            var tip = new Point(260, 100);
            var corner = Enumerable.Range(0, 11).Select(i => new Point(200 + i * 6, 200 - i * 10)).Concat(Enumerable.Range(1, 10).Select(i => new Point(260 + i * 2, 100 + i * 10)));
            if (write(corner.Select(at => tip + (at - tip) * unit), unit).Min(at => (at - tip).Length) > 4 * unit)
                throw new InvalidOperationException("Mouse smoothing cut off a sharp corner.");
        }
        if (write(new[] { new Point(9, 9) }, 1).Length != 1) throw new InvalidOperationException("A mouse dot changed.");
        CheckScribble("mouse scribble", write(Scrub(5, 80, 20, 30), 1), 1, Enumerable.Range(0, 60).Select(i => new Point(110 + i * 1.4, 300 + 9 * Math.Sin(i * .5))).ToArray());
        report.Add("Mouse strokes drew smooth curves from sparse whole-pixel positions at three zoom levels, kept sharp corners, dots, ends and scribble-to-erase, and did not change after release.");
    }

    private static double Distance(StylusPoint a, StylusPoint b)
    {
        return (new Point(a.X, a.Y) - new Point(b.X, b.Y)).Length;
    }
}
