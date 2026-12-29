using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NoteleafMotion;

namespace NoteleafMotion
{
    // A spring described the physical way. The result is an easing curve that settles within the spring's own time.
    internal sealed class Spring : EasingFunctionBase
    {
        private readonly double stiffness, damping, mass, decay, swing;

        // When the distance left is about 1/1800 of the whole, which no eye can see.
        internal double Seconds { get; private set; }

        internal Spring(double stiffness, double damping, double mass = 1)
        {
            this.stiffness = stiffness;
            this.damping = damping;
            this.mass = mass;
            double rate = damping / (2 * mass);
            Seconds = 7.5 / rate;
            decay = rate * Seconds;
            // A spring without overshoot has no swing. A tiny one keeps a single formula for both kinds.
            swing = Math.Max(.05, Math.Sqrt(Math.Max(0, stiffness / mass - rate * rate)) * Seconds);
            // This mode uses the curve below as it is.
            EasingMode = EasingMode.EaseIn;
        }

        internal int Milliseconds { get { return (int)Math.Round(Seconds * 1000); } }

        // Distance still to go. Speed is measured over the whole run, so a new run can start as fast as the old one was moving.
        private double Raw(double time, double distance, double speed)
        {
            return Math.Exp(-decay * time) * (distance * Math.Cos(swing * time) + (speed + decay * distance) / swing * Math.Sin(swing * time));
        }

        internal double Left(double time, double distance, double speed)
        {
            return Raw(time, distance, speed) - time * Raw(1, distance, speed);
        }

        protected override double EaseInCore(double time) { return 1 - Left(time, 1, 0); }
        protected override Freezable CreateInstanceCore() { return new Spring(stiffness, damping, mass); }
    }

    // Rests at the start for a while, then goes. Used to stagger things and to fade at the end of a longer movement.
    internal sealed class After : EasingFunctionBase
    {
        private readonly double wait;
        internal After(double wait) { this.wait = wait; EasingMode = EasingMode.EaseIn; }
        protected override double EaseInCore(double time)
        {
            double part = Math.Max(0, (time - wait) / (1 - wait));
            return part * part * (3 - 2 * part);
        }
        protected override Freezable CreateInstanceCore() { return new After(wait); }
    }

    // One property on its way from one value to another.
    internal sealed class Movement : DoubleAnimationBase
    {
        private readonly double from, to, speed;
        private readonly IEasingFunction easing;

        internal Movement(double from, double to, double speed, IEasingFunction easing, int milliseconds)
        {
            this.from = from;
            this.to = to;
            this.speed = speed;
            this.easing = easing;
            Duration = TimeSpan.FromMilliseconds(milliseconds);
            FillBehavior = FillBehavior.Stop;
        }

        internal double Seconds { get { return Duration.TimeSpan.TotalSeconds; } }

        internal double At(double time)
        {
            var spring = easing as Spring;
            return spring != null ? to + spring.Left(time, from - to, speed) : from + (to - from) * easing.Ease(time);
        }

        internal double SpeedAt(double time)
        {
            const double step = .002;
            double early = Math.Max(0, time - step), late = Math.Min(1, time + step);
            return (At(late) - At(early)) / ((late - early) * Seconds);
        }

        protected override double GetCurrentValueCore(double origin, double destination, AnimationClock clock)
        {
            return clock.CurrentProgress.HasValue ? At(clock.CurrentProgress.Value) : to;
        }

        protected override Freezable CreateInstanceCore()
        {
            return new Movement(from, to, speed, easing, (int)Duration.TimeSpan.TotalMilliseconds);
        }
    }

    // Every movement goes through here, so an interrupted one hands its speed to the next, and nothing is left running.
    internal static class Mover
    {
        private sealed class Run
        {
            internal Movement Movement;
            internal AnimationClock Clock;
            internal Action Completed;
        }

        private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, Run>> Runs =
            new ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, Run>>();
        // WPF only holds a clock weakly. Without this, a movement of something just removed could vanish without ever ending.
        private static readonly HashSet<Run> Moving = new HashSet<Run>();
        internal static int Active { get { return Moving.Count; } }

        private static Run Take(DependencyObject target, DependencyProperty property)
        {
            Dictionary<DependencyProperty, Run> own;
            Run run;
            if (!Runs.TryGetValue(target, out own) || !own.TryGetValue(property, out run)) return null;
            own.Remove(property);
            Moving.Remove(run);
            return run;
        }

        // Units per second at this moment, or zero at rest.
        internal static double Speed(DependencyObject target, DependencyProperty property)
        {
            Dictionary<DependencyProperty, Run> own;
            Run run;
            if (!Runs.TryGetValue(target, out own) || !own.TryGetValue(property, out run)) return 0;
            return run.Clock.CurrentState == ClockState.Active && run.Clock.CurrentProgress.HasValue ? run.Movement.SpeedAt(run.Clock.CurrentProgress.Value) : 0;
        }

        // The property is free afterwards and shows the value it was given.
        internal static void Stop(DependencyObject target, DependencyProperty property)
        {
            var run = Take(target, property);
            ((IAnimatable)target).BeginAnimation(property, null);
            if (run != null && run.Clock.Controller != null) run.Clock.Controller.Remove();
        }

        // Jumps to the end of a movement and does what was planned for it.
        internal static void Finish(DependencyObject target, DependencyProperty property)
        {
            Dictionary<DependencyProperty, Run> own;
            Run run;
            if (target == null || !Runs.TryGetValue(target, out own) || !own.TryGetValue(property, out run)) return;
            Stop(target, property);
            if (run.Completed != null) run.Completed();
        }

        internal static void Start(DependencyObject target, DependencyProperty property, double from, double to, int milliseconds, IEasingFunction easing, Action completed)
        {
            Dictionary<DependencyProperty, Run> own;
            Run waiting;
            // A movement that has not drawn its first frame yet already reads as finished, but still shows where it came from.
            if (Runs.TryGetValue(target, out own) && own.TryGetValue(property, out waiting) && !waiting.Clock.CurrentProgress.HasValue &&
                from == waiting.Movement.At(1)) from = waiting.Movement.At(0);
            double seconds = milliseconds / 1000.0, speed = Speed(target, property) * seconds;
            Stop(target, property);
            // The final value is stored first, so later code can read and set the property normally.
            target.SetValue(property, to);
            var movement = new Movement(from, to, speed, easing, milliseconds);
            movement.Freeze();
            var run = new Run { Movement = movement, Clock = movement.CreateClock(), Completed = completed };
            run.Clock.Completed += delegate
            {
                Dictionary<DependencyProperty, Run> now;
                Run mine;
                // A replaced movement must not act for the one that replaced it.
                if (!Runs.TryGetValue(target, out now) || !now.TryGetValue(property, out mine) || mine != run) return;
                Stop(target, property);
                if (completed != null) completed();
            };
            Runs.GetOrCreateValue(target)[property] = run;
            Moving.Add(run);
            ((IAnimatable)target).ApplyAnimationClock(property, run.Clock, HandoffBehavior.SnapshotAndReplace);
        }
    }

    // Movement for control templates. A trigger sets the goal, and these carry the element there from wherever it is.
    public static class Feel
    {
        public static readonly DependencyProperty ShownProperty = Goal("Shown", 1, delegate(FrameworkElement element, double to, bool move)
        {
            Go(element, UIElement.OpacityProperty, element.Opacity, to, move, to > element.Opacity ? 90 : 150, null);
        });

        public static readonly DependencyProperty ZoomProperty = Goal("Zoom", 1, delegate(FrameworkElement element, double to, bool move)
        {
            var scale = Noteleaf.MotionTransform<ScaleTransform>(element);
            if (element.RenderTransformOrigin == new Point()) element.RenderTransformOrigin = new Point(.5, .5);
            // Down is quick, and letting go springs back.
            bool down = to < scale.ScaleX;
            Go(scale, ScaleTransform.ScaleXProperty, scale.ScaleX, to, move, down ? 100 : Ui.Snap, down ? null : Noteleaf.Snap);
            Go(scale, ScaleTransform.ScaleYProperty, scale.ScaleY, to, move, down ? 100 : Ui.Snap, down ? null : Noteleaf.Snap);
        });

        public static readonly DependencyProperty SlideProperty = Goal("Slide", 0, delegate(FrameworkElement element, double to, bool move)
        {
            var shift = Noteleaf.MotionTransform<TranslateTransform>(element);
            Go(shift, TranslateTransform.XProperty, shift.X, to, move, Ui.Glide, Noteleaf.Glide);
        });

        // Something that appears rises into place from this far below.
        public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached("Enter", typeof(double), typeof(Feel),
            new PropertyMetadata(0.0, delegate(DependencyObject target, DependencyPropertyChangedEventArgs e)
            {
                var element = target as FrameworkElement;
                if (element == null) return;
                element.Loaded -= Entered;
                element.Loaded += Entered;
            }));

        public static double GetShown(DependencyObject target) { return (double)target.GetValue(ShownProperty); }
        public static void SetShown(DependencyObject target, double value) { target.SetValue(ShownProperty, value); }
        public static double GetZoom(DependencyObject target) { return (double)target.GetValue(ZoomProperty); }
        public static void SetZoom(DependencyObject target, double value) { target.SetValue(ZoomProperty, value); }
        public static double GetSlide(DependencyObject target) { return (double)target.GetValue(SlideProperty); }
        public static void SetSlide(DependencyObject target, double value) { target.SetValue(SlideProperty, value); }
        public static double GetEnter(DependencyObject target) { return (double)target.GetValue(EnterProperty); }
        public static void SetEnter(DependencyObject target, double value) { target.SetValue(EnterProperty, value); }

        private static void Entered(object sender, RoutedEventArgs e)
        {
            var element = (FrameworkElement)sender;
            var shift = Noteleaf.MotionTransform<TranslateTransform>(element);
            Noteleaf.Animate(element, UIElement.OpacityProperty, 0, 1, Ui.Micro);
            Noteleaf.Animate(shift, TranslateTransform.YProperty, GetEnter(element), 0, Ui.Popover);
        }

        private static DependencyProperty Goal(string name, double rest, Action<FrameworkElement, double, bool> go)
        {
            // Not a number at first, so that a template naming its resting value still applies it.
            return DependencyProperty.RegisterAttached(name, typeof(double), typeof(Feel), new PropertyMetadata(double.NaN,
                delegate(DependencyObject target, DependencyPropertyChangedEventArgs e)
                {
                    var element = target as FrameworkElement;
                    double to = (double)e.NewValue;
                    // A control that is being built starts in its state instead of moving to it.
                    if (element != null) go(element, double.IsNaN(to) ? rest : to, element.IsLoaded && element.IsVisible);
                }));
        }

        private static void Go(DependencyObject target, DependencyProperty property, double from, double to, bool move, int milliseconds, IEasingFunction easing)
        {
            if (move) Noteleaf.Animate(target, property, from, to, milliseconds, easing);
            else
            {
                Mover.Stop(target, property);
                target.SetValue(property, to);
            }
        }
    }
}
