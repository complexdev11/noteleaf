using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NoteleafMotion;

namespace NoteleafMotion
{
    // A value that is always on its way to a goal, fast at first and without ever passing it.
    // The goal may change on every frame, because position and speed simply carry on.
    internal struct Smooth
    {
        internal double Value, Speed;

        // Rate is how eager it is: most of the way is covered in 3 / rate seconds.
        internal void Step(double goal, double rate, double seconds)
        {
            double away = Value - goal, pull = Speed + rate * away, fade = Math.Exp(-rate * seconds), left = away + pull * seconds;
            Value = goal + left * fade;
            Speed = (pull - rate * left) * fade;
        }

        internal bool Rests(double goal) { return Math.Abs(Value - goal) < .0008 && Math.Abs(Speed) < .02; }
        internal void Set(double value) { Value = value; Speed = 0; }
    }

    // Calls each mover once per frame until it reports that it is done. Costs nothing when everything rests.
    internal static class Frames
    {
        private static readonly List<Func<double, bool>> movers = new List<Func<double, bool>>();
        private static TimeSpan last;
        internal static int Active { get { return movers.Count; } }

        internal static void Run(Func<double, bool> mover)
        {
            if (movers.Contains(mover)) return;
            if (movers.Count == 0) { last = TimeSpan.Zero; CompositionTarget.Rendering += Tick; }
            movers.Add(mover);
        }

        private static void Tick(object sender, EventArgs e)
        {
            // WPF may ask more than once for the same frame.
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == last) return;
            // The first frame counts as an ordinary one, and a hiccup does not turn into a leap.
            double seconds = last == TimeSpan.Zero ? 1 / 120.0 : Math.Min(1 / 30.0, (now - last).TotalSeconds);
            last = now;
            foreach (var mover in movers.ToArray()) if (!mover(seconds)) movers.Remove(mover);
            if (movers.Count == 0) CompositionTarget.Rendering -= Tick;
        }
    }
}

// A wave of size follows the pointer over a list, as smoothly as the pointer moves. The chosen item stays larger than the rest.
// Nothing here causes layout while it moves, because layout works in whole pixels and makes slow movement shake.
internal sealed partial class Noteleaf
{
    private static class Swell
    {
        // The size a chosen item keeps when the pointer is elsewhere
        internal const double Current = .6;
        // How far the wave reaches, in items
        private const double Reach = 1.7;

        internal sealed class Part
        {
            internal Smooth ChosenNow, PressNow;
            internal double Chosen, Press, Wave, Taller, Lag;
            internal Action<Part> Shape;
            internal double Size { get { return ChosenNow.Value * Current + (1 - ChosenNow.Value * Current) * Wave; } }
            internal double Pressed { get { return PressNow.Value; } }
            // How much taller the item still looks than its place in the list
            internal double Growing { get { return Taller * (ChosenNow.Value - Chosen); } }
        }

        // One list, or a single item that stands alone
        private sealed class Wave
        {
            internal readonly FrameworkElement Host;
            internal Action Changed;
            private readonly Func<double, bool> step;
            private Smooth here, x, y;
            private Point pointer;
            private bool inside;

            internal Wave(FrameworkElement host)
            {
                Host = host;
                step = Step;
                host.MouseMove += delegate(object sender, MouseEventArgs e) { if (host.IsMouseCaptured) Leave(); else Move(e.GetPosition(host)); };
                host.MouseLeave += delegate { Leave(); };
            }

            internal IEnumerable<FrameworkElement> Items
            {
                get { return Host.GetValue(PartProperty) != null ? new[] { Host } : ((Panel)Host).Children.OfType<FrameworkElement>().Where(item => item.GetValue(PartProperty) != null); }
            }

            internal void Move(Point at)
            {
                // Growing under the pointer is movement, so it goes away with the rest of the motion.
                if (!MotionEnabled) return;
                pointer = at;
                inside = true;
                // The wave rises where the pointer comes in instead of travelling there.
                if (here.Value < .02) { x.Set(at.X); y.Set(at.Y); }
                Frames.Run(step);
            }

            internal void Leave()
            {
                if (!inside) return;
                inside = false;
                Start();
            }

            internal void Start()
            {
                // New heights are set at once, so that the layout and the highlight never see a half-changed list.
                if (MotionEnabled && Host.IsLoaded && Host.IsVisible) { Draw(); Frames.Run(step); return; }
                here.Set(0);
                foreach (var item in Items) { var part = PartOf(item); part.ChosenNow.Set(part.Chosen); part.PressNow.Set(0); }
                Draw();
            }

            private bool Step(double seconds)
            {
                if (!MotionEnabled || !Host.IsVisible) { inside = false; here.Set(0); }
                here.Step(inside ? 1 : 0, inside ? 20 : 15, seconds);
                x.Step(pointer.X, 55, seconds);
                y.Step(pointer.Y, 55, seconds);
                bool moving = !here.Rests(inside ? 1 : 0) || inside && (Math.Abs(x.Value - pointer.X) > .05 || Math.Abs(y.Value - pointer.Y) > .05);
                foreach (var item in Items)
                {
                    var part = PartOf(item);
                    part.ChosenNow.Step(part.Chosen, 17, seconds);
                    part.PressNow.Step(part.Press, part.Press > 0 ? 60 : 26, seconds);
                    if (part.ChosenNow.Rests(part.Chosen)) part.ChosenNow.Set(part.Chosen); else moving = true;
                    if (part.PressNow.Rests(part.Press)) part.PressNow.Set(part.Press); else moving = true;
                }
                if (!moving) here.Set(inside ? 1 : 0);
                Draw();
                return moving;
            }

            private void Draw()
            {
                var items = Items.Where(item => item.Visibility == Visibility.Visible).ToList();
                var places = items.Select(item => Host == item ? new Rect(item.RenderSize) : new Rect((Point)VisualTreeHelper.GetOffset(item), item.RenderSize)).ToList();
                // In a single row only the way across counts, and in a single column only the way down.
                bool column = places.All(place => Math.Abs(place.X + place.Width / 2 - places[0].X - places[0].Width / 2) < 1), row = places.All(place => Math.Abs(place.Y + place.Height / 2 - places[0].Y - places[0].Height / 2) < 1);
                double lag = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    var part = PartOf(items[i]);
                    var place = places[i];
                    double wave = 0;
                    if (here.Value > .0005 && place.Width > 0 && place.Height > 0)
                    {
                        double across = column ? 0 : (x.Value - place.X - place.Width / 2) / place.Width, down = row ? 0 : (y.Value - place.Y - place.Height / 2) / place.Height;
                        double far = Math.Sqrt(across * across + down * down) / Reach;
                        if (far < 1) { double height = Math.Cos(far * Math.PI / 2); wave = height * height * here.Value; }
                    }
                    part.Wave = wave;
                    part.Lag = lag;
                    lag += part.Growing;
                    part.Shape(part);
                }
                if (Changed != null) Changed();
            }
        }

        private static readonly DependencyProperty PartProperty = DependencyProperty.RegisterAttached("Part", typeof(Part), typeof(Swell));
        private static readonly DependencyProperty WaveProperty = DependencyProperty.RegisterAttached("Wave", typeof(Wave), typeof(Swell));

        internal static Part PartOf(DependencyObject item) { return (Part)item.GetValue(PartProperty); }

        private static Wave WaveOf(FrameworkElement item)
        {
            FrameworkElement host = item.Parent as Panel ?? item;
            var wave = (Wave)host.GetValue(WaveProperty);
            if (wave == null) host.SetValue(WaveProperty, wave = new Wave(host));
            return wave;
        }

        internal static void Add(FrameworkElement item, Action<Part> shape, double taller = 0)
        {
            var part = PartOf(item);
            if (part != null) { part.Shape = shape; part.Taller = taller; shape(part); return; }
            item.SetValue(PartProperty, new Part { Shape = shape, Taller = taller });
            item.Loaded += delegate { WaveOf(item); };
        }

        // The usual shape: the content grows around its middle.
        internal static void Content(ContentControl item, double grow, double lift = 0)
        {
            Add(item, delegate(Part part)
            {
                var content = item.Content as FrameworkElement;
                if (content == null) return;
                content.RenderTransformOrigin = new Point(.5, .5);
                Zoom(content, (1 + grow * part.Size) * (1 - .12 * part.Pressed), 0, -lift * part.Size);
            });
        }

        internal static void Zoom(FrameworkElement element, double scale, double x = 0, double y = 0)
        {
            var transform = element.RenderTransform as MatrixTransform;
            if (transform == null || transform.IsFrozen)
            {
                if (scale == 1 && x == 0 && y == 0) return;
                element.RenderTransform = transform = new MatrixTransform();
            }
            var matrix = new Matrix(scale, 0, 0, scale, x, y);
            if (transform.Matrix != matrix) transform.Matrix = matrix;
        }

        // Text and pictures that grow must not stick to whole pixels on the way.
        internal static void Loosen(FrameworkElement element)
        {
            element.SnapsToDevicePixels = false;
            TextOptions.SetTextHintingMode(element, TextHintingMode.Animated);
        }

        internal static double Size(DependencyObject item) { return PartOf(item).Size; }
        internal static void Watch(Panel list, FrameworkElement item, Action changed) { WaveOf(item).Changed = changed; }

        // For buttons whose pointer Windows handles itself, and for checks
        internal static void Point(FrameworkElement item, double below = 0)
        {
            var wave = WaveOf(item);
            wave.Move(wave.Host == item ? new Point() : (Point)VisualTreeHelper.GetOffset(item) + new Vector(item.ActualWidth / 2, item.ActualHeight / 2 + below));
        }

        internal static void Leave(FrameworkElement item) { WaveOf(item).Leave(); }

        internal static void Choose(FrameworkElement item, bool chosen)
        {
            var part = PartOf(item);
            part.Chosen = chosen ? 1 : 0;
            if (item.Parent is Panel) { WaveOf(item).Start(); return; }
            part.ChosenNow.Set(part.Chosen);
            part.Shape(part);
        }

        internal static void Press(FrameworkElement item, bool down)
        {
            var part = PartOf(item);
            if (part.Press == (down ? 1 : 0)) return;
            part.Press = down ? 1 : 0;
            WaveOf(item).Start();
        }

        // Springs up from small, for something that was just chosen
        internal static void Pop(FrameworkElement item)
        {
            if (!MotionEnabled) return;
            PartOf(item).PressNow.Set(2);
            WaveOf(item).Start();
        }

        internal static void Reshape(FrameworkElement item) { var part = PartOf(item); part.Shape(part); }

        // Rebuilt lists have new items. They start at the size the old ones had, so nothing jumps.
        internal static Dictionary<object, Smooth> Remember(Panel panel)
        {
            var sizes = new Dictionary<object, Smooth>();
            foreach (var item in panel.Children.OfType<FrameworkElement>()) if (item.Tag != null && PartOf(item) != null) sizes[item.Tag] = PartOf(item).ChosenNow;
            return sizes;
        }

        internal static void Recall(Panel panel, Dictionary<object, Smooth> sizes)
        {
            Smooth size;
            foreach (var item in panel.Children.OfType<FrameworkElement>())
                if (item.Tag != null && PartOf(item) != null && sizes.TryGetValue(item.Tag, out size)) PartOf(item).ChosenNow = size;
        }
    }

    // In a row the picture and the name grow, and what stands at the right edge stays where it is. The chosen row is a little taller.
    // Its place in the list changes at once, and the rows are drawn on their way there.
    private static void SwellRow(Button row, FrameworkElement glyph, FrameworkElement label, double height, double taller)
    {
        glyph.RenderTransformOrigin = new Point(.5, .5);
        label.RenderTransformOrigin = new Point(0, .5);
        // Room for the name to grow into
        label.Margin = new Thickness(label.Margin.Left, label.Margin.Top, 8, label.Margin.Bottom);
        Swell.Loosen(glyph);
        Swell.Loosen(label);
        double wide = double.IsNaN(glyph.Width) ? 15 : glyph.Width;
        Swell.Add(row, delegate(Swell.Part part)
        {
            if (taller > 0)
            {
                double goal = height + taller * part.Chosen;
                if (row.Height != goal) row.Height = goal;
                var face = VisualTreeHelper.GetChildrenCount(row) == 0 ? null : VisualTreeHelper.GetChild(row, 0) as FrameworkElement;
                if (face != null) Swell.Zoom(face, 1, 0, part.Lag + part.Growing / 2);
            }
            Swell.Zoom(glyph, 1 + .2 * part.Size);
            Swell.Zoom(label, 1 + .09 * part.Size, wide * .13 * part.Size);
        }, taller);
    }
}
