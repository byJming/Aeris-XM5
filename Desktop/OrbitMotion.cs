using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Aeris
{
    // Drive shape and content separately. Text, artwork and controls are never
    // scaled. The two clocks run only during a transition and are detachable.
    internal sealed partial class OrbitWindow
    {
        static readonly DependencyProperty Aperture = Phase("Aperture");
        static readonly DependencyProperty Detail = Phase("Detail");

        static DependencyProperty Phase(string name) => DependencyProperty.Register(name, typeof(double),
            typeof(OrbitWindow), new PropertyMetadata(0d, (o,e) => ((OrbitWindow)o).DrawPose()));

        Border face, glint, shadow;
        Canvas header;
        Grid row;
        readonly RectangleGeometry headerClip = new RectangleGeometry();
        readonly RectangleGeometry rowClip = new RectangleGeometry();
        readonly TranslateTransform headerOffset = new TranslateTransform();
        readonly TranslateTransform rowOffset = new TranslateTransform();
        int entryRevision, mediaRevision;
        double widthNow, heightNow;
        bool reshaping;

        void PrepareMotion()
        {
            face = Element<Border>("Glass");
            glint = Element<Border>("Glint");
            header = Element<Canvas>("Header");
            row = Element<Grid>("Media");
            header.RenderTransform = headerOffset;
            row.RenderTransform = rowOffset;
            header.Clip = headerClip;
            row.Clip = rowClip;
        }

        static double Clamp(double t) => Math.Max(0, Math.Min(1, t));
        static double Smooth(double t)
        {
            t = Clamp(t);
            return t*t*(3-2*t);
        }

        internal static double Travel(double phase)
        {
            // A fast initial release with a small, well-damped settling motion.
            double t = Clamp(phase);
            return 1 - Math.Pow(1-t, 3.5) + .024 * Math.Sin(Math.PI*Clamp((t-.40)/.60));
        }

        void InitializePose()
        {
            if (!animate) SetValue(Aperture, 1d);
            DrawPose();
        }

        void DrawPose()
        {
            if (closed || face == null) return;
            double p = (double)GetValue(Aperture);
            double m = (double)GetValue(Detail);
            double shape = Clamp(1 - Math.Pow(1-p, 4.1));
            double rise = Travel((p-.035)/.965);
            double details = Smooth((m-.32)/.62);
            double intro = Smooth((p-.26)/.56);
            widthNow = docked ? 66 + 322*shape : 338 + 50*shape;
            heightNow = docked ? 5+(Compact-5+66*Smooth(m))*rise : (Compact+66*Smooth(m))*(.80+.20*rise);
            double top = docked ? 14*shape : 44;
            double bottom = docked ? 5 + 34*shape : 44;
            var radius = new CornerRadius(top,top,bottom,bottom);
            face.CornerRadius = radius;
            face.Width = widthNow;
            face.Height = heightNow;
            if (shadow != null)
            {
                shadow.Width = widthNow-2;
                shadow.Height = Math.Max(0,heightNow-2);
                shadow.CornerRadius = radius;
                shadow.Opacity = Smooth(p*2);
            }
            slide.Y = docked ? 0 : -24*(1-rise);
            Opacity = docked ? 1 : Smooth(p*2.7);
            glint.Width = 38 + 48*Math.Sin(Math.PI*p);
            glint.Opacity = docked ? 1-.52*Smooth(p) : 0;
            glint.Margin = new Thickness(0,1.4+2.4*shape,0,0);
            header.Opacity = intro;
            headerOffset.Y = -10*(1-rise);
            headerClip.Rect = new Rect((388-widthNow)/2,-headerOffset.Y,widthNow,heightNow);
            headerClip.RadiusX = headerClip.RadiusY = Math.Min(bottom, heightNow/2);
            header.IsHitTestVisible = !fading && p >= .52;
            rowOffset.Y = -6*(1-details);
            rowClip.Rect = new Rect(0,-rowOffset.Y,340,Math.Max(0,heightNow-82));
            // Let the rounded lower corners clear the transport buttons
            // before revealing them, even if metadata arrived mid-entrance.
            row.Opacity = intro * details * Smooth((heightNow-119)/29);
            row.IsHitTestVisible = !fading && expanded && row.Opacity > .8;
        }

        bool Interactive(Point pt)
        {
            if (explicitClose || (docked && pt.Y <= 4)) return false;
            double radius = pt.Y < heightNow/2 ? face.CornerRadius.TopLeft : face.CornerRadius.BottomLeft;
            double dx = Math.Max(0, Math.Abs(pt.X-194) - widthNow/2 + radius);
            double dy = Math.Max(0, Math.Abs(pt.Y-heightNow/2) - heightNow/2 + radius);
            return dx*dx + dy*dy <= radius*radius;
        }

        // A little acceleration as the lip lifts, then brake before docking.
        // The same easing is sampled by the offline motion preview.
        internal sealed class EdgeEase : IEasingFunction
        {
            readonly bool opening;
            internal EdgeEase(bool opening) { this.opening = opening; }
            public double Ease(double t)
            {
                if (!opening) return 1 - Math.Pow(1-t,1.72);
                const double lead = .14;
                return (t < lead ? t*t/(2*lead) : t-lead/2) / (1-lead/2);
            }
        }

        void MovePhase(DependencyProperty property, double target, int duration, Action complete)
        {
            var start = (double)GetValue(property);
            BeginAnimation(property,null);
            SetValue(property,target);
            if (!animate || Math.Abs(start-target)<.001) { complete(); return; }
            var motion = new DoubleAnimation(start, target, TimeSpan.FromMilliseconds(
                duration * Math.Max(.34, Math.Abs(start-target)))) { FillBehavior=FillBehavior.Stop };
            if (property==Aperture) motion.EasingFunction = new EdgeEase(target>start);
            motion.Completed += (_, __) => { if (!closed) complete(); };
            BeginAnimation(property, motion);
        }

        // SMTC reports transport state, not amplitude. Animate only while
        // the live signal is on screen. No timers or audio capture are needed.
        void StopSignal()
        {
            foreach (Border bar in Element<StackPanel>("Wave").Children)
                if (bar.RenderTransform is ScaleTransform scale)
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        }

        void AnimateSignal()
        {
            StopSignal();
            if (closed || !animate || !Element<Grid>("PlayingSignal").IsVisible) return;
            int i = 0;
            foreach (Border bar in Element<StackPanel>("Wave").Children)
            {
                var scale = new ScaleTransform();
                bar.RenderTransform = scale;
                double from = (i % 2 == 0) ? .56 : 1.28;
                double to = (i % 2 == 0) ? 1.05 : .46;
                var beat = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(310 + (i*83)%210))
                {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
                };
                Timeline.SetDesiredFrameRate(beat, 24);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, beat);
                ++i;
            }
        }

        void FinishMotion()
        {
            if (closed || fading || reshaping || (double)GetValue(Aperture)<.999) return;
            settled = true;
        }

        void Reveal()
        {
            int revision = ++entryRevision;
            MovePhase(Aperture,1,docked ? 395 : 335,() => {
                if (revision == entryRevision) FinishMotion();
            });
        }

        void Retract()
        {
            settled = false;
            int revision = ++entryRevision;
            MovePhase(Aperture,0,docked ? 280 : 220,() => {
                if (revision == entryRevision && fading) Close();
            });
        }

        void ResizeMedia(bool show)
        {
            int revision = ++mediaRevision;
            expanded = show;
            reshaping = true;
            settled = false;
            // Allocate the final HWND once. Only the face moves; the first
            // row stays anchored and never jumps when a player comes or goes.
            if (show)
            {
                Height = Expanded + 2*Pad;
                body.Height = Expanded;
                row.Visibility = Visibility.Visible;
            }
            MovePhase(Detail,show ? 1 : 0,show ? 280 : 220,() => {
                if (revision != mediaRevision) return;
                if (!show)
                {
                    row.Visibility = Visibility.Collapsed;
                    Element<TextBlock>("TrackTitle").Text = Element<TextBlock>("Artist").Text = "";
                    body.Height = Compact;
                    Height = Compact + 2*Pad;
                }
                reshaping = false;
                FinishMotion();
            });
        }

        void StopMotion()
        {
            ++entryRevision;
            ++mediaRevision;
            BeginAnimation(Aperture,null);
            BeginAnimation(Detail,null);
        }
    }
}
