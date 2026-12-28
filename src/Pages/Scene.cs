using System;
using System.Windows;
using System.Windows.Media;

namespace Lumen
{
    /// Фон нової вкладки: світло за горами. Малюється один раз, без картинок і без навантаження.
    class Scene : FrameworkElement
    {
        public Scene() { ClipToBounds = true; IsHitTestVisible = false; }
        Color C(string k) => Theme.Get(this, k);
        static Color A(Color c, double a) => Color.FromArgb((byte)(255 * a), c.R, c.G, c.B);

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 2 || h < 2) return;
            var all = new Rect(0, 0, w, h);
            d.PushClip(new RectangleGeometry(all, 12, 12));
            var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            Color top = C("SkyTop"), low = C("SkyLow"), glow = C("SkyGlow");
            sky.GradientStops.Add(new GradientStop(top, 0)); sky.GradientStops.Add(new GradientStop(Mix(top, low, .28), .42)); sky.GradientStops.Add(new GradientStop(low, .82));
            d.DrawRectangle(sky, null, all);

            var rnd = new Random(7);
            if (top.R + top.G + top.B < 200)
                for (int i = 0; i < 150; i++)
                {
                    double y = Math.Pow(rnd.NextDouble(), 1.5) * h * .62, r = .5 + rnd.NextDouble() * .8;
                    d.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(40 + rnd.Next(150) * (1 - y / h)), 220, 232, 255)), null, new Point(rnd.NextDouble() * w, y), r, r);
                }

            double gx = w * .69, gy = h * .80;
            foreach (var (rx, ry, a) in new[] { (.62, .62, .34), (.30, .36, .42), (.11, .15, .75) })
            {
                var g = new RadialGradientBrush();
                g.GradientStops.Add(new GradientStop(A(glow, a), 0)); g.GradientStops.Add(new GradientStop(A(glow, a * .34), .42)); g.GradientStops.Add(new GradientStop(A(glow, 0), 1));
                d.DrawEllipse(g, null, new Point(gx, gy), w * rx, h * ry);
            }
            Ridge(d, w, h, .775, .085, 2.1, 11, "Ridge1"); Ridge(d, w, h, .855, .10, 1.5, 5, "Ridge2"); Ridge(d, w, h, .945, .075, 1.1, 23, "Ridge3");
            d.Pop();
        }

        static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

        void Ridge(DrawingContext d, double w, double h, double level, double amp, double freq, int seed, string color)
        {
            var r = new Random(seed); var ph = new double[7]; for (int i = 0; i < 7; i++) ph[i] = r.NextDouble() * 7;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, h), true, true);
                for (double x = 0; x <= w + 4; x += 4)
                {
                    double t = x / Math.Max(w, 1) * 6.28 * freq, y = 0, k = 1;
                    for (int i = 0; i < 7; i++) { y += (1 - Math.Abs(Math.Sin(t * .5 * Math.Pow(1.9, i) + ph[i])) * 1.6) * k; k *= .47; }
                    c.LineTo(new Point(x, (level - y * amp * .62) * h), false, false);
                }
                c.LineTo(new Point(w, h), false, false);
            }
            g.Freeze();
            var col = C(color);
            var b = new LinearGradientBrush(Mix(col, C("SkyLow"), .22), col, new Point(0, 0), new Point(0, .55));
            d.DrawGeometry(b, null, g);
        }
    }
}
