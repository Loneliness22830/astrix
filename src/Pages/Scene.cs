using System;
using System.Windows;
using System.Windows.Media;

namespace Lumen
{
    /// Фон нової вкладки: світло з-за темного диска, як на іконці. Малюється один раз, без картинок.
    class Scene : FrameworkElement
    {
        public Scene() { ClipToBounds = true; IsHitTestVisible = false; }
        static Color A(Color c, double a) => Color.FromArgb((byte)(255 * Math.Max(0, Math.Min(1, a))), c.R, c.G, c.B);

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 2 || h < 2) return;
            Color sky = Theme.Get(this, "SkyTop"), low = Theme.Get(this, "SkyLow"), glow = Theme.Get(this, "SkyGlow"), disc = Theme.Get(this, "SkyDisc");
            var all = new Rect(0, 0, w, h);
            d.PushClip(new RectangleGeometry(all, 12, 12));
            d.DrawRectangle(new LinearGradientBrush(sky, low, 90), null, all);
            double r = Math.Max(w * .95, h), cx = w * .5, cy = h * .70 + r;
            RadialGradientBrush Ring(params (double at, double a)[] s)
            {
                var g = new RadialGradientBrush(); foreach (var (at, a) in s) g.GradientStops.Add(new GradientStop(A(glow, a), at)); return g;
            }
            double o = r * 1.42; double e = r / o;                                     // світіння назовні від краю диска
            d.DrawEllipse(Ring((0, 0), (e - .002, 0), (e, .85), (e + .02, .40), (e + .07, .17), (e + .16, .06), (1, 0)), null, new Point(cx, cy), o, o);
            // найяскравіше місце ліворуч, як на іконці
            double ang = -Math.PI / 2 - .24, hx = cx + Math.Cos(ang) * r, hy = cy + Math.Sin(ang) * r;
            var hot = new RadialGradientBrush(); hot.GradientStops.Add(new GradientStop(A(glow, .75), 0)); hot.GradientStops.Add(new GradientStop(A(glow, .20), .35)); hot.GradientStops.Add(new GradientStop(A(glow, 0), 1));
            d.DrawEllipse(hot, null, new Point(hx, hy), w * .36, h * .24);
            var body = new RadialGradientBrush(); body.GradientStops.Add(new GradientStop(disc, .9)); body.GradientStops.Add(new GradientStop(disc, .985)); body.GradientStops.Add(new GradientStop(Mix(disc, glow, .22), 1));
            d.DrawEllipse(body, null, new Point(cx, cy), r, r);
            var rim = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            foreach (var (at, a) in new[] { (0.0, .0), (.22, .5), (.38, 1.0), (.55, .55), (.85, .0) }) rim.GradientStops.Add(new GradientStop(A(Mix(glow, Colors.White, .55), a), at));
            d.DrawEllipse(null, new Pen(rim, 2.2), new Point(cx, cy), r, r);
            d.Pop();
        }
        static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }
}
