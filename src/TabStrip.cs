using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Lumen
{
    /// Одна вкладка на смузі
    public class TabView : Border
    {
        public readonly Tab Tab;
        public double X;                                   // куди вкладка має приїхати
        public readonly TranslateTransform Move = new TranslateTransform();
        readonly Image _icon = new Image { Width = 16, Height = 16, Stretch = Stretch.Uniform };
        readonly TextBlock _glyph = new TextBlock { FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Ellipse _spin = new Ellipse { Width = 15, Height = 15, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 11, 9 }, RenderTransformOrigin = new Point(.5, .5), StrokeDashCap = PenLineCap.Round };
        readonly TextBlock _title = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 1) };
        readonly Button _sound = new Button(), _close = new Button { Content = "\uE711" };
        readonly RotateTransform _angle = new RotateTransform();
        bool _spinning;

        public TabView(Tab t, TabStrip strip)
        {
            Tab = t;
            Height = 34; CornerRadius = new CornerRadius(10); Padding = new Thickness(11, 0, 5, 0);
            RenderTransform = Move; Background = Brushes.Transparent; ClipToBounds = true;
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
            _glyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            _glyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            _title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            _spin.SetResourceReference(Shape.StrokeProperty, "Accent"); _spin.RenderTransform = _angle;
            foreach (var b in new[] { _sound, _close }) { b.SetResourceReference(StyleProperty, "TinyButton"); }
            _close.ToolTip = "Закрити (Ctrl+W)";
            _close.Click += (s, e) => t.Window?.CloseTab(t);
            _sound.Click += (s, e) => t.ToggleMute();
            var g = new Grid();
            foreach (var w in new[] { new GridLength(16), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            foreach (var u in new UIElement[] { _icon, _glyph, _spin }) g.Children.Add(u);
            Grid.SetColumn(_title, 1); Grid.SetColumn(_sound, 2); Grid.SetColumn(_close, 3);
            g.Children.Add(_title); g.Children.Add(_sound); g.Children.Add(_close);
            Child = g;
            t.Changed += OnChanged;
            MouseEnter += (s, e) => Look(); MouseLeave += (s, e) => Look();
            SizeChanged += (s, e) => Look();
            PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (_close.IsMouseOver || _sound.IsMouseOver || t.Window == null) return;
                TabDrag.Begin(t, e.GetPosition(this)); t.Window.Select(t); e.Handled = true;
            };
            PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { t.Window?.CloseTab(t); e.Handled = true; } };
            MouseRightButtonUp += (s, e) => { t.Window?.TabMenu(t, this); e.Handled = true; };
            OnChanged(t);
        }

        public void Detach() { Tab.Changed -= OnChanged; Spin(false); }

        void OnChanged(Tab t)
        {
            _title.Text = t.Title;
            ToolTip = t.Internal ? null : t.Title + "\n" + Urls.Pretty(t.Url) + (t.Asleep ? "\nВкладка спить і не займає пам'ять" : "");
            Spin(t.Loading);
            _spin.Visibility = t.Loading ? Visibility.Visible : Visibility.Collapsed;
            _icon.Source = t.Icon;
            _icon.Visibility = !t.Loading && t.Icon != null ? Visibility.Visible : Visibility.Collapsed;
            _glyph.Visibility = !t.Loading && t.Icon == null ? Visibility.Visible : Visibility.Collapsed;
            _glyph.Text = t.Url == Urls.History ? "\uE81C" : t.Url == Urls.Bookmarks ? "\uE734" : t.Url == Urls.Downloads ? "\uE896" : t.Url == Urls.Settings ? "\uE713" : t.Url == Urls.Load ? "\uE9D9" : t.Internal ? "\uE710" : "\uE774";
            _sound.Content = t.Muted ? "\uE74F" : "\uE767";
            _sound.ToolTip = t.Muted ? "Увімкнути звук" : "Вимкнути звук";
            Look();
        }

        public void Look()
        {
            bool sel = Tab.Selected, wide = ActualWidth > 90;
            SetResourceReference(BackgroundProperty, sel ? "Surface" : IsMouseOver ? "Hover" : "Clear");
            Child.Opacity = sel ? 1 : Tab.Asleep ? .5 : .82;
            bool narrow = Tab.Pinned || ActualWidth < 60;
            Padding = narrow ? new Thickness(Math.Max(4, (ActualWidth - 16) / 2), 0, 0, 0) : new Thickness(11, 0, 5, 0);
            _title.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            _sound.Visibility = !narrow && (Tab.Audio || Tab.Muted) ? Visibility.Visible : Visibility.Collapsed;
            _close.Visibility = !narrow && (sel || wide && IsMouseOver) ? Visibility.Visible : Visibility.Collapsed;
        }

        void Spin(bool on)
        {
            if (on == _spinning) return;
            _spinning = on;
            var a = on ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(.9)) { RepeatBehavior = RepeatBehavior.Forever } : null;
            if (a != null) Timeline.SetDesiredFrameRate(a, 30);
            _angle.BeginAnimation(RotateTransform.AngleProperty, a);
        }
    }

    /// Смуга вкладок із плавним перетягуванням
    public class TabStrip : Canvas
    {
        const double Pin = 44, Gap = 3, Max = 236, Min = 30, Plus = 40;
        public MainWindow Owner;
        public readonly List<TabView> Items = new List<TabView>();
        public TabView Dragged;
        readonly Button _plus = new Button { Content = "\uE710", ToolTip = "Нова вкладка (Ctrl+T)", Width = 32, Height = 32 };
        readonly TranslateTransform _plusMove = new TranslateTransform();

        public TabStrip()
        {
            _plus.SetResourceReference(StyleProperty, "IconButton");
            _plus.RenderTransform = _plusMove; SetTop(_plus, 6);
            _plus.Click += (s, e) => Owner.OpenTab(Urls.NewTab, true);
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_plus, true);
            Children.Add(_plus);
            SizeChanged += (s, e) => Layout(false);
        }

        public TabView Of(Tab t) => Items.FirstOrDefault(i => i.Tab == t);

        public void Sync()
        {
            foreach (var i in Items.Where(i => !Owner.Tabs.Contains(i.Tab)).ToList()) { i.Detach(); Items.Remove(i); Children.Remove(i); if (Dragged == i) Dragged = null; }
            var fresh = new List<TabView>();
            foreach (var t in Owner.Tabs) if (Of(t) == null) { var v = new TabView(t, this); SetTop(v, 5); Items.Add(v); Children.Add(v); fresh.Add(v); }
            Items.Sort((a, b) => Owner.Tabs.IndexOf(a.Tab).CompareTo(Owner.Tabs.IndexOf(b.Tab)));
            Layout(true, fresh);
            foreach (var i in Items) i.Look();
        }

        double _rest;
        public void Layout(bool smooth, List<TabView> fresh = null)
        {
            if (Items.Count == 0 || ActualWidth <= 0) return;
            int pins = Items.Count(i => i.Tab.Pinned), rest = Items.Count - pins;
            double free = ActualWidth - Plus - pins * (Pin + Gap);
            _rest = rest == 0 ? Max : Math.Floor(Math.Min(Max, Math.Max(Min, free / rest - Gap)));
            double x = 0;
            foreach (var i in Items)
            {
                double w = i.Tab.Pinned ? Pin : _rest;
                bool isNew = fresh != null && fresh.Contains(i);
                Set(i, WidthProperty, w, smooth && !isNew && i.ActualWidth > 0);
                i.X = x;
                if (i != Dragged)
                {
                    if (isNew) { i.Move.X = x; if (smooth) i.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))); }
                    Slide(i.Move, x, smooth && !isNew);
                }
                SetZIndex(i, i == Dragged ? 9 : 0);
                x += w + Gap;
            }
            Slide(_plusMove, Math.Min(x + 2, Math.Max(0, ActualWidth - 34)), smooth);
        }

        static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        static void Slide(TranslateTransform t, double x, bool smooth)
        {
            if (!smooth || Math.Abs(t.X - x) < .5) { t.BeginAnimation(TranslateTransform.XProperty, null); t.X = x; return; }
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(190)) { EasingFunction = Ease });
        }
        static void Set(FrameworkElement e, DependencyProperty p, double v, bool smooth)
        {
            if (!smooth || Math.Abs(e.ActualWidth - v) < .5) { e.BeginAnimation(p, null); e.SetValue(p, v); return; }
            e.BeginAnimation(p, new DoubleAnimation(e.ActualWidth, v, TimeSpan.FromMilliseconds(190)) { EasingFunction = Ease });
        }

        /// Вкладка їде за курсором, сусіди розступаються
        public void DragTo(Tab t, double left)
        {
            var v = Of(t);
            if (v == null) return;
            if (Dragged != v) { Dragged = v; SetZIndex(v, 9); }
            double w = t.Pinned ? Pin : _rest;
            left = Math.Max(0, Math.Min(left, Items.Sum(i => (i.Tab.Pinned ? Pin : _rest) + Gap) - w));
            v.Move.BeginAnimation(TranslateTransform.XProperty, null); v.Move.X = left;
            int to = IndexAt(left + w / 2, t.Pinned);
            if (to != Owner.Tabs.IndexOf(t)) Owner.MoveTo(t, to);
        }

        public int IndexAt(double x, bool pinned)
        {
            int pins = Items.Count(i => i.Tab.Pinned);
            if (pinned) return Math.Max(0, Math.Min(pins - 1, (int)(x / (Pin + Gap))));
            int k = pins + (int)Math.Floor((x - pins * (Pin + Gap)) / (_rest + Gap));
            return Math.Max(pins, Math.Min(Items.Count - 1, k));
        }

        public void DropTab() { Dragged = null; Layout(true); }
    }

    /// Перетягування: усередині смуги, в окреме вікно й назад у будь-яке інше вікно.
    static class TabDrag
    {
        static Tab _tab; static Native.POINT _start; static Point _grab; static bool _moving, _floating;
        public static bool Busy => _tab != null;

        public static void Begin(Tab t, Point grab)
        {
            End();
            _tab = t; _grab = grab; _moving = _floating = false;
            Native.GetCursorPos(out _start);
            CompositionTarget.Rendering += Tick;
        }

        static void End()
        {
            if (_tab == null) return;
            CompositionTarget.Rendering -= Tick;
            var t = _tab; _tab = null;
            if (_moving) { t.Window?.Strip.DropTab(); t.Window?.SessionChanged(); }
        }

        static bool _inside;
        static void Tick(object s, EventArgs e)
        {
            // Показ нового вікна сам викликає малювання, тож захищаємось від повторного входу
            if (_inside || _tab == null) return;
            _inside = true;
            try { Step(); } finally { _inside = false; }
        }

        static void Step()
        {
            if (!Native.MainButtonDown || _tab.Window == null) { End(); return; }
            Native.GetCursorPos(out var p);
            var w = _tab.Window;
            if (!_moving)
            {
                double limit = 5 * w.Scale;
                if (Math.Abs(p.X - _start.X) < limit && Math.Abs(p.Y - _start.Y) < limit) return;
                _moving = true;
                _grab.X = Math.Min(_grab.X, 200);
                if (w.Tabs.Count == 1) Float(w);
            }
            if (_floating)
            {
                var target = MainWindow.All.FirstOrDefault(x => x != w && x.Private == w.Private && x.StripHas(p, 0));
                if (target != null)
                {
                    _floating = false;
                    target.Strip.UpdateLayout();
                    double x = target.Strip.PointFromScreen(new Point(p.X, p.Y)).X;
                    w.SendTab(_tab, target, target.Strip.IndexAt(x, _tab.Pinned) + 1);
                    target.Activate();
                    return;
                }
                var o = w.Strip.TranslatePoint(new Point(_grab.X, 5 + _grab.Y), w);
                Native.SetWindowPos(w.Handle, IntPtr.Zero, (int)(p.X - o.X * w.Scale), (int)(p.Y - o.Y * w.Scale), 0, 0, Native.NOSIZE | Native.NOZORDER | Native.NOACTIVATE);
                return;
            }
            if (!w.StripHas(p, 26))
            {
                if (w.Tabs.Count > 1)
                {
                    var n = new MainWindow(w.Private) { Width = w.RestoreBounds.Width, Height = w.RestoreBounds.Height, WindowStartupLocation = WindowStartupLocation.Manual };
                    n.Left = w.RestoreBounds.Left + 40; n.Top = w.RestoreBounds.Top + 40;
                    n.Show();
                    w.Strip.DropTab();
                    w.SendTab(_tab, n, 0);
                    n.UpdateLayout(); n.Activate();
                }
                Float(_tab.Window);
                return;
            }
            w.Strip.DragTo(_tab, w.Strip.PointFromScreen(new Point(p.X, p.Y)).X - _grab.X);
        }

        static void Float(MainWindow w) { _floating = true; if (w.WindowState == WindowState.Maximized) { w.WindowState = WindowState.Normal; w.UpdateLayout(); } }
    }
}
