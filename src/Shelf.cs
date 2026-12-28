using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace Lumen
{
    public class TabGroup
    {
        public string Name; public bool Collapsed; public int Color;
        public static readonly string[] Names = { "Синій", "Зелений", "Фіолетовий", "Помаранчевий", "Рожевий", "Бірюзовий", "Жовтий", "Сірий" };
        public static readonly string[] Paints = { "#5B8CFF", "#2FB67C", "#9B6BFF", "#F0883E", "#EF5B87", "#2BB3C9", "#E0B02E", "#8A97B8" };
        public static Color Tint(int i) => (Color)ColorConverter.ConvertFromString(Paints[Math.Abs(i) % Paints.Length]);
        public static Brush Paint(int i) { var b = new SolidColorBrush(Tint(i)); b.Freeze(); return b; }
    }

    /// Щось, що стоїть на полиці й плавно переїжджає
    public abstract class ShelfItem : Border
    {
        public double X, Y;
        public readonly TranslateTransform Move = new TranslateTransform();
        protected ShelfItem() { RenderTransform = Move; Background = Brushes.Transparent; WindowChrome.SetIsHitTestVisibleInChrome(this, true); }
    }

    /// Вкладка: плитка (закріплена) або рядок. Світлова риска показує, скільки пам'яті вона бере; у вкладки, яка спить, світло згасло.
    public class TabView : ShelfItem
    {
        public readonly Tab Tab; readonly Shelf _shelf;
        readonly Border _light = new Border { Width = 4, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        readonly Image _icon = new Image { Width = 18, Height = 18, Stretch = Stretch.Uniform };
        readonly Border _tile = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6) };
        readonly TextBlock _letter = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White };
        readonly TextBlock _glyph = Ui.Glyph("", 15, "Accent");
        readonly Ellipse _spin = new Ellipse { Width = 17, Height = 17, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 12, 11 }, RenderTransformOrigin = new Point(.5, .5), StrokeDashCap = PenLineCap.Round };
        readonly RotateTransform _angle = new RotateTransform();
        readonly TextBlock _title = Ui.Text("", 13.5), _note = Ui.Text("", 12);
        readonly Button _sound = new Button { FontSize = 12 }, _close = new Button { Content = "\uE711", ToolTip = "Закрити (Ctrl+W)" };
        readonly Grid _g = new Grid(), _face = new Grid { Width = 20, Height = 20 };
        readonly TextBlock _news = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Bold, Margin = new Thickness(5, 0, 5, 1) }; readonly Border _badge = new Border { CornerRadius = new CornerRadius(8), Height = 16, MinWidth = 16, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 7, 0), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        bool _spinning;

        public TabView(Tab t, Shelf shelf)
        {
            Tab = t; _shelf = shelf; CornerRadius = new CornerRadius(12); ClipToBounds = false;
            _tile.Child = _letter; _spin.RenderTransform = _angle; _spin.SetResourceReference(Shape.StrokeProperty, "Accent");
            _title.TextWrapping = TextWrapping.NoWrap; _title.TextTrimming = TextTrimming.CharacterEllipsis; _title.Margin = new Thickness(11, 0, 6, 0);
            _note.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); _note.Margin = new Thickness(0, 0, 8, 0); _glyph.HorizontalAlignment = HorizontalAlignment.Center;
            foreach (var b in new[] { _sound, _close }) b.SetResourceReference(StyleProperty, "TinyButton");
            foreach (var w in new[] { new GridLength(14), new GridLength(20), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto }) _g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            foreach (var u in new UIElement[] { _tile, _icon, _glyph, _spin }) _face.Children.Add(u);
            void Put(UIElement e, int c) { Grid.SetColumn(e, c); _g.Children.Add(e); }
            Put(_light, 0); Put(_face, 1); Put(_title, 2); Put(_note, 3); Put(_sound, 4); Put(_close, 5);
            _news.HorizontalAlignment = HorizontalAlignment.Center; _news.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent"); _badge.SetResourceReference(BackgroundProperty, "Accent"); _badge.Child = _news; Grid.SetColumnSpan(_badge, 6); _g.Children.Add(_badge);
            Child = _g;
            _close.Click += (s, e) => t.Window?.CloseTab(t); _sound.Click += (s, e) => t.ToggleMute();
            t.Changed += OnChanged;
            MouseEnter += (s, e) => { Look(); t.Window?.PeekOver(this); }; MouseLeave += (s, e) => { Look(); t.Window?.PeekOut(); };
            PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (_close.IsMouseOver || _sound.IsMouseOver || t.Window == null) return;
                t.Window.PeekOut();
                if (Keyboard.Modifiers == ModifierKeys.Control || Keyboard.Modifiers == ModifierKeys.Shift) { t.Window.Mark(t, Keyboard.Modifiers == ModifierKeys.Shift); e.Handled = true; return; }
                t.Window.Unmark();
                TabDrag.Begin(t, e.GetPosition(this)); t.Window.Select(t); e.Handled = true;
            };
            PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { t.Window?.CloseTab(t); e.Handled = true; } };
            MouseRightButtonUp += (s, e) => { t.Window?.PeekOut(); t.Window?.TabMenu(t, this); e.Handled = true; };
            OnChanged(t);
        }
        public void Detach() { Tab.Changed -= OnChanged; Spin(false); }
        public void Renew() => OnChanged(Tab);

        static readonly Color[] Paints = { Color.FromRgb(47, 107, 255), Color.FromRgb(31, 138, 91), Color.FromRgb(122, 79, 224), Color.FromRgb(184, 90, 18), Color.FromRgb(196, 50, 94), Color.FromRgb(20, 128, 150) };
        // Свої кольори для сайтів, у яких іконки ще не завантажено
        static readonly Dictionary<string, string> Known = new Dictionary<string, string> { { "youtube.com", "#D92D2D" }, { "google.com", "#2F6BFF" }, { "web.telegram.org", "#2A93D5" }, { "tiktok.com", "#30364A" }, { "mail.google.com", "#C5422F" }, { "github.com", "#3A4252" }, { "facebook.com", "#1F66D6" }, { "instagram.com", "#C13584" } };
        public static Brush Paint(string host)
        {
            if (Known.TryGetValue(host ?? "", out var k)) { var kb = new SolidColorBrush((Color)ColorConverter.ConvertFromString(k)); kb.Freeze(); return kb; }
            int h = 17; foreach (var c in host ?? "") h = h * 31 + c; var b = new SolidColorBrush(Paints[(h & 0x7fffffff) % Paints.Length]); b.Freeze(); return b;
        }

        void OnChanged(Tab t)
        {
            _title.Text = t.Shown; int news = t.Pinned || _shelf.Compact ? t.Unread : 0; _news.Text = news > 99 ? "99+" : news.ToString(); _badge.Visibility = news > 0 ? Visibility.Visible : Visibility.Collapsed;
            ToolTip = Store.Settings.Peek ? null : t.Internal ? (_shelf.Compact || _shelf.Flat || t.Pinned ? t.Shown : null) : t.Shown + "\n" + Urls.Pretty(t.Url) + (t.Asleep ? "\nСпить і не займає пам'ять" : "");
            Spin(t.Loading);
            Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
            _spin.Visibility = V(t.Loading); _icon.Source = t.Icon; _icon.Visibility = V(!t.Loading && t.Icon != null);
            _glyph.Visibility = V(!t.Loading && t.Internal); _tile.Visibility = V(!t.Loading && t.Icon == null && !t.Internal);
            var h = Urls.Host(t.Url); _letter.Text = h == "" ? "?" : h.Substring(0, 1).ToUpper(); _tile.Background = Paint(h);
            _glyph.Text = t.Url == Urls.History ? "\uE81C" : t.Url == Urls.Bookmarks ? "\uE734" : t.Url == Urls.Downloads ? "\uE896" : t.Url == Urls.Settings ? "\uE713" : t.Url == Urls.Load ? "\uE9D9" : "\uE721";
            _sound.Content = t.Quiet ? "\uE74F" : "\uE767"; _sound.ToolTip = t.Quiet ? "Увімкнути звук" : "Вимкнути звук";
            Look();
        }

        public void Look()
        {
            var t = Tab; bool sel = t.Selected, tile = t.Pinned, flat = _shelf.Flat, small = !tile && (_shelf.Compact || flat && Width < 74), icon = tile || small;
            SetResourceReference(BackgroundProperty, sel || t.Marked ? "Selected" : IsMouseOver ? "Hover" : tile ? "Tile" : "Clear");
            CornerRadius = new CornerRadius(flat ? 11 : tile ? 14 : 12);
            _g.ColumnDefinitions[0].Width = new GridLength(icon ? 0 : 14); _g.ColumnDefinitions[1].Width = icon ? new GridLength(1, GridUnitType.Star) : new GridLength(20); _g.ColumnDefinitions[2].Width = icon ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            Padding = icon ? new Thickness(0) : new Thickness(8, 0, 6, 0);
            _face.HorizontalAlignment = HorizontalAlignment.Center;
            bool awake = t.View != null && !t.Internal; double mb = t.Mb;
            _title.Opacity = t.Asleep ? .72 : 1; _face.Opacity = t.Asleep ? .55 : 1;
            _light.Visibility = icon || t.Internal ? Visibility.Collapsed : Visibility.Visible;
            _light.Height = awake ? Math.Min(26, 9 + mb / 11) : 5;
            var tint = t.Group == null ? Theme.Get(_shelf, "Accent") : TabGroup.Tint(t.Group.Color); if (awake && t.Group != null) _light.Background = TabGroup.Paint(t.Group.Color); else _light.SetResourceReference(BackgroundProperty, awake ? "Accent" : "Line");
            BorderThickness = new Thickness(t.Marked ? 1.5 : 0); if (t.Marked) SetResourceReference(BorderBrushProperty, "Accent");
            _light.Effect = awake ? new DropShadowEffect { ShadowDepth = 0, BlurRadius = Math.Min(18, 6 + mb / 16), Color = tint, Opacity = .9 } : null;
            bool hot = !icon && (IsMouseOver && (!flat || Width > 104) || flat && sel);
            _note.Text = t.Asleep ? "спить" : awake && mb > 0 ? Math.Max(1, mb).ToString("0") + " МБ" : "";
            _note.Visibility = icon || hot || flat && Width < 170 || t.Audio || t.Quiet ? Visibility.Collapsed : Visibility.Visible;
            _sound.Visibility = !icon && (t.Audio || t.Muted || t.Quiet && t.View != null) ? Visibility.Visible : Visibility.Collapsed;
            _close.Visibility = hot ? Visibility.Visible : Visibility.Collapsed;
            _title.Visibility = icon ? Visibility.Collapsed : Visibility.Visible;
        }

        void Spin(bool on)
        {
            if (on == _spinning) return;
            _spinning = on;
            var a = on ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(.9)) { RepeatBehavior = RepeatBehavior.Forever } : null;
            if (a != null) Timeline.SetDesiredFrameRate(a, 30);
            _angle.BeginAnimation(RotateTransform.AngleProperty, a);
        }

        // Щоб вкладки бачив екранний диктор
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
        class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            public Peer(TabView v) : base(v) { }
            Tab T => ((TabView)Owner).Tab;
            protected override string GetNameCore() => "Вкладка: " + T.Shown + (T.Asleep ? ", спить" : "") + (T.Audio ? ", грає звук" : "");
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
            protected override string GetClassNameCore() => "TabView";
            public override object GetPattern(PatternInterface p) => p == PatternInterface.Invoke ? this : base.GetPattern(p);
            public void Invoke() => Owner.Dispatcher.BeginInvoke(new Action(() => T.Window?.Select(T)));
        }
    }

    public class GroupHead : ShelfItem
    {
        public readonly TabGroup Group;           // null: вкладки без групи
        readonly TextBlock _name = Ui.Text("", 13, true), _count = Ui.Text("", 12.5), _arrow = Ui.Glyph("\uE70D", 9); readonly Ellipse _dot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(1, 1, 9, 0), VerticalAlignment = VerticalAlignment.Center };
        public GroupHead(TabGroup g, Shelf shelf)
        {
            Group = g; CornerRadius = new CornerRadius(9); Padding = new Thickness(10, 0, 10, 0);
            foreach (var t in new[] { _name, _count }) t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _name.TextWrapping = TextWrapping.NoWrap; _name.TextTrimming = TextTrimming.CharacterEllipsis;
            var d = new DockPanel(); DockPanel.SetDock(_count, Dock.Right); d.Children.Add(_count);
            if (g != null) { _arrow.Margin = new Thickness(8, 1, 0, 0); DockPanel.SetDock(_arrow, Dock.Right); d.Children.Insert(0, _arrow); d.Children.Add(_dot); }
            d.Children.Add(_name); Child = d;
            if (g == null) return;
            MouseEnter += (s, e) => SetResourceReference(BackgroundProperty, "Hover"); MouseLeave += (s, e) => Background = Brushes.Transparent;
            MouseLeftButtonUp += (s, e) => { g.Collapsed = !g.Collapsed; shelf.Owner.GroupsChanged(); };
            MouseRightButtonUp += (s, e) => { shelf.Owner.GroupMenu(g, this); e.Handled = true; };
        }
        public void Update(int n, bool compact)
        {
            _name.Text = Group?.Name ?? "Без групи"; if (Group != null) _dot.Fill = TabGroup.Paint(Group.Color); _count.Text = compact ? "" : n.ToString(); _arrow.Text = Group?.Collapsed == true ? "\uE76C" : "\uE70D";
            _name.Visibility = compact ? Visibility.Collapsed : Visibility.Visible; ToolTip = compact ? _name.Text : null;
        }
    }

    /// Полиця з вкладками
    public class Shelf : Canvas
    {
        const double RowH = 40, Gap = 3, HeadH = 30, PinH = 48, PinGap = 8;
        public MainWindow Owner;
        public readonly List<TabView> Items = new List<TabView>();
        readonly List<GroupHead> _heads = new List<GroupHead>();
        readonly Button _plus = new Button { ToolTip = "Нова вкладка (Ctrl+T). Середній клац відкриє скопійоване посилання, правий покаже закриті вкладки", HorizontalContentAlignment = HorizontalAlignment.Left };
        readonly TranslateTransform _plusMove = new TranslateTransform(); readonly TextBlock _plusText = Ui.Text("Нова вкладка", 13.5);
        public TabView Dragged; public bool Compact, Flat;       // Flat: вкладки в один рядок, зверху чи знизу

        public Shelf()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal }; var g = Ui.Glyph("\uE710", 14, "Text"); g.Margin = new Thickness(14, 0, 14, 0); p.Children.Add(g); p.Children.Add(_plusText);
            _plus.Content = p; _plus.SetResourceReference(StyleProperty, "BaseButton"); _plus.Height = RowH; _plus.RenderTransform = _plusMove;
            _plus.Click += (s, e) => Owner.OpenTab(Urls.NewTab, true);
            _plus.PreviewMouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; Owner.OpenCopied(); } }; _plus.PreviewMouseRightButtonUp += (s, e) => { e.Handled = true; Owner.ClosedMenu(_plus); };
            WindowChrome.SetIsHitTestVisibleInChrome(_plus, true); Children.Add(_plus);
            SizeChanged += (s, e) => { if (e.WidthChanged) { Layout(false); foreach (var i in Items) i.Look(); } };
        }
        public TabView Of(Tab t) => Items.FirstOrDefault(i => i.Tab == t);

        public void Sync()
        {
            foreach (var i in Items.Where(i => !Owner.Tabs.Contains(i.Tab)).ToList()) { i.Detach(); Items.Remove(i); Children.Remove(i); if (Dragged == i) Dragged = null; }
            var fresh = new List<ShelfItem>();
            foreach (var t in Owner.Tabs) if (Of(t) == null) { var v = new TabView(t, this); Items.Add(v); Children.Add(v); fresh.Add(v); }
            Items.Sort((a, b) => Owner.Tabs.IndexOf(a.Tab).CompareTo(Owner.Tabs.IndexOf(b.Tab)));
            var want = new List<TabGroup>(); if (Owner.Groups.Count > 0 && Owner.Tabs.Any(t => !t.Pinned && t.Group == null)) want.Add(null); want.AddRange(Owner.Groups);
            foreach (var h in _heads.Where(h => !want.Contains(h.Group)).ToList()) { _heads.Remove(h); Children.Remove(h); }
            foreach (var g in want) if (_heads.All(h => h.Group != g)) { var h = new GroupHead(g, this); _heads.Add(h); Children.Add(h); fresh.Add(h); }
            Layout(true, fresh);
            foreach (var i in Items) i.Look();
        }

        int Cols => Compact ? 1 : 4;
        double PinW => (ActualWidth - (Cols - 1) * PinGap) / Cols;

        public void Layout(bool smooth, List<ShelfItem> fresh = null)
        {
            double w = ActualWidth;
            if (w <= 0 || Owner == null) return;
            if (Flat) { Line(smooth, fresh); return; }
            Width = double.NaN;
            _plusText.Visibility = Compact ? Visibility.Collapsed : Visibility.Visible;
            void Put(ShelfItem i, double x, double y, double iw, double ih, bool show = true) => Set(i, x, y, iw, ih, show, smooth, fresh);
            double top = 0; int n = 0;
            foreach (var i in Items.Where(i => i.Tab.Pinned)) { Put(i, n % Cols * (PinW + PinGap), n / Cols * (PinH + PinGap), PinW, PinH); n++; }
            if (n > 0) top = ((n - 1) / Cols + 1) * (PinH + PinGap) + 6;
            void Section(TabGroup g, GroupHead h)
            {
                var mine = Items.Where(i => !i.Tab.Pinned && i.Tab.Group == g).ToList();
                if (h != null) { h.Update(mine.Count, Compact); Put(h, 0, top, w, HeadH); top += HeadH + 2; }
                bool shut = g?.Collapsed == true;
                foreach (var i in mine) { bool show = !shut || i.Tab.Selected || i == Dragged; Put(i, 0, show ? top : Math.Max(0, top - RowH), w, RowH, show); if (show) top += RowH + Gap; }
                if (h != null) top += 6;
            }
            Section(null, _heads.FirstOrDefault(h => h.Group == null));
            foreach (var g in Owner.Groups) Section(g, _heads.First(h => h.Group == g));
            _plus.Width = w; _plus.Height = RowH; Slide(_plusMove, TranslateTransform.XProperty, 0, false); Slide(_plusMove, TranslateTransform.YProperty, top, smooth);
            Height = top + RowH + 4;
        }

        const double LineH = 34;
        double _tab = 200;
        void Line(bool smooth, List<ShelfItem> fresh)
        {
            double w = ActualWidth, gap = 4; Height = LineH + 2;
            var pins = Items.Where(i => i.Tab.Pinned).ToList(); var live = Items.Where(i => !i.Tab.Pinned && (i.Tab.Group?.Collapsed != true || i.Tab.Selected || i == Dragged)).ToList();
            var named = _heads.Where(h => h.Group != null).ToList(); double HeadW(GroupHead h) => Math.Min(130, 48 + h.Group.Name.Length * 7.5);
            double free = w - 40 - pins.Count * (44 + gap) - named.Sum(h => HeadW(h) + gap);
            _tab = live.Count == 0 ? 220 : Math.Floor(Math.Max(34, Math.Min(224, free / live.Count - gap)));
            double x = 0;
            foreach (var p in pins) { Set(p, x, 1, 44, LineH, true, smooth, fresh); x += 44 + gap; }
            var none = _heads.FirstOrDefault(h => h.Group == null); if (none != null) Set(none, x, 1, 10, LineH, false, false, fresh);
            void Row(TabGroup g) { foreach (var i in Items.Where(i => !i.Tab.Pinned && i.Tab.Group == g)) { bool show = live.Contains(i); Set(i, x, 1, _tab, LineH, show, smooth, fresh); if (show) x += _tab + gap; } }
            Row(null);
            foreach (var g in Owner.Groups) { var h = _heads.First(y => y.Group == g); h.Update(Items.Count(i => i.Tab.Group == g), false); Set(h, x, 1, HeadW(h), LineH, true, smooth, fresh); x += HeadW(h) + gap; Row(g); }
            foreach (var i in Items) i.Look();
            _plusText.Visibility = Visibility.Collapsed; _plus.Width = 38; _plus.Height = LineH; Slide(_plusMove, TranslateTransform.XProperty, Math.Min(x, Math.Max(0, w - 38)), smooth); Slide(_plusMove, TranslateTransform.YProperty, 1, false);
        }

        void Set(ShelfItem i, double x, double y, double iw, double ih, bool show, bool smooth, List<ShelfItem> fresh)
        {
                i.X = x; i.Y = y; i.Width = iw; i.Height = ih; i.IsHitTestVisible = show; bool isNew = fresh != null && fresh.Contains(i);
                double o = show ? 1 : 0;
                if (isNew && smooth) i.BeginAnimation(OpacityProperty, new DoubleAnimation(0, o, TimeSpan.FromMilliseconds(170))); else i.BeginAnimation(OpacityProperty, new DoubleAnimation(o, TimeSpan.FromMilliseconds(smooth ? 130 : 0)));
                Panel.SetZIndex(i, i == Dragged ? 9 : show ? 1 : 0);
                if (i == Dragged) return;
                Slide(i.Move, TranslateTransform.XProperty, x, smooth && !isNew); Slide(i.Move, TranslateTransform.YProperty, y, smooth && !isNew);
            }

        static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        static void Slide(TranslateTransform t, DependencyProperty p, double v, bool smooth)
        {
            if (!smooth || Math.Abs((double)t.GetValue(p) - v) < .5) { t.BeginAnimation(p, null); t.SetValue(p, v); return; }
            t.BeginAnimation(p, new DoubleAnimation(v, TimeSpan.FromMilliseconds(200)) { EasingFunction = Ease });
        }

        /// Вкладка їде за курсором, сусіди розступаються. p: куди став її лівий верхній кут.
        public void DragTo(Tab t, Point p)
        {
            var v = Of(t);
            if (v == null) return;
            if (Dragged != v) { Dragged = v; Panel.SetZIndex(v, 9); }
            foreach (var d in new[] { TranslateTransform.XProperty, TranslateTransform.YProperty }) v.Move.BeginAnimation(d, null);
            if (Flat)
            {
                v.Move.Y = 1; v.Move.X = Math.Max(0, Math.Min(p.X, Math.Max(0, ActualWidth - v.Width)));
                if (t.Pinned) { int at = Math.Max(0, Math.Min(Items.Count(i => i.Tab.Pinned) - 1, (int)Math.Round(v.Move.X / 48))); if (at != Owner.Tabs.IndexOf(t)) Owner.MoveTo(t, at, null); return; }
                Move(t, v.Move.X + v.Width / 2); return;
            }
            v.Move.Y = Math.Max(0, Math.Min(p.Y, Math.Max(0, Height - RowH))); v.Move.X = t.Pinned ? Math.Max(0, Math.Min(p.X, ActualWidth - v.Width)) : Math.Max(-6, Math.Min(6, p.X));
            if (t.Pinned)
            {
                int pins = Items.Count(i => i.Tab.Pinned), c = (int)Math.Round(v.Move.X / (PinW + PinGap)), r = (int)Math.Round(v.Move.Y / (PinH + PinGap));
                int to = Math.Max(0, Math.Min(pins - 1, r * Cols + Math.Max(0, Math.Min(Cols - 1, c))));
                if (to != Owner.Tabs.IndexOf(t)) Owner.MoveTo(t, to, null);
                return;
            }
            Move(t, v.Move.Y + RowH / 2);
        }
        void Move(Tab t, double at)
        {
            var (g, before) = Place(at, t);
            var next = Owner.Tabs.SkipWhile(x => x != t).Skip(1).FirstOrDefault(x => x.Group == t.Group);
            if (g != t.Group || before != next) Owner.MoveTo(t, before, g);
        }

        /// Група й сусід знизу для точки y
        public (TabGroup, Tab) Place(double y, Tab moving)
        {
            TabGroup g = null;
            foreach (var i in _heads.Cast<ShelfItem>().Concat(Items.Where(i => !i.Tab.Pinned && i.Tab != moving && i.IsHitTestVisible)).Where(i => !(Flat && i is GroupHead gh && gh.Group == null)).OrderBy(i => Flat ? i.X : i.Y))
            {
                if (Flat) { if (i is GroupHead f) { if (y < f.X + f.Width / 2) return (g, null); g = f.Group; continue; } g = ((TabView)i).Tab.Group; if (y < i.X + i.Width / 2) return (g, ((TabView)i).Tab); continue; }
                if (i is GroupHead h) { if (y < h.Y + HeadH / 2 && h.Y > 1) return (g, null); g = h.Group; continue; }
                var t = ((TabView)i).Tab; g = t.Group;
                if (y < i.Y + RowH / 2) return (g, t);
            }
            return (g, null);
        }
        public (TabGroup, Tab) PlaceAt(Point p) => Place(Flat ? p.X : p.Y, null);
        public void DropTab() { Dragged = null; Layout(true); }
    }

    /// Перетягування: на полиці, в окреме вікно й назад у будь-яке інше вікно.
    static class TabDrag
    {
        static Tab _tab; static Native.POINT _start; static Point _grab; static bool _moving, _floating, _inside;
        public static bool Busy => _tab != null;

        public static void Begin(Tab t, Point grab)
        {
            End();
            _tab = t; _grab = new Point(Math.Min(grab.X, 150), grab.Y); _moving = _floating = false;
            Native.GetCursorPos(out _start);
            CompositionTarget.Rendering += Tick;
        }
        static void End()
        {
            if (_tab == null) return;
            CompositionTarget.Rendering -= Tick;
            var t = _tab; _tab = null;
            if (_moving) { t.Window?.Shelf.DropTab(); t.Window?.SessionChanged(); }
        }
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
                if (w.Tabs.Count == 1) Float(w);
            }
            if (_floating)
            {
                var target = MainWindow.All.FirstOrDefault(x => x != w && x.Private == w.Private && x.ShelfHas(p, 0));
                if (target != null)
                {
                    _floating = false; target.UpdateLayout();
                    var (g, before) = target.Shelf.PlaceAt(target.Shelf.PointFromScreen(new Point(p.X, p.Y)));
                    w.SendTab(_tab, target, g, before); target.Activate();
                    return;
                }
                var row = w.Shelf.Of(_tab); var o = w.Shelf.TranslatePoint(new Point(row.X + _grab.X, row.Y + _grab.Y), w);
                Native.SetWindowPos(w.Handle, IntPtr.Zero, (int)(p.X - o.X * w.Scale), (int)(p.Y - o.Y * w.Scale), 0, 0, Native.NOSIZE | Native.NOZORDER | Native.NOACTIVATE);
                return;
            }
            if (!w.ShelfHas(p, 30))
            {
                if (w.Tabs.Count > 1)
                {
                    var n = new MainWindow(w.Private) { Width = w.RestoreBounds.Width, Height = w.RestoreBounds.Height, WindowStartupLocation = WindowStartupLocation.Manual, Left = w.RestoreBounds.Left + 40, Top = w.RestoreBounds.Top + 40 };
                    n.Show(); w.Shelf.DropTab(); w.SendTab(_tab, n, null, null); n.UpdateLayout(); n.Activate();
                }
                Float(_tab.Window);
                return;
            }
            var c = w.Shelf.PointFromScreen(new Point(p.X, p.Y));
            w.Shelf.DragTo(_tab, new Point(c.X - _grab.X, c.Y - _grab.Y));
        }
        static void Float(MainWindow w) { _floating = true; if (w.WindowState == WindowState.Maximized) { w.WindowState = WindowState.Normal; w.UpdateLayout(); } }
    }
}
